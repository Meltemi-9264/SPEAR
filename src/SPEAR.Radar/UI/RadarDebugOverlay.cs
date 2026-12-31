#nullable disable
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using SPEAR.Game.Chaff;
using SPEAR.Radar.Data;
using SPEAR.Radar.Patches;
using SPEAR.Radar.State;
using UnityEngine;

namespace SPEAR.Radar.UI
{
    internal sealed class RadarDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.RadarDebug;
        private const float PreferredWidth = 1360f;
        private const float PreferredHeight = 560f;

        private static RadarDebugOverlay _instance;
        private static bool _isOpen;
        private static bool _positioned;
        private static int _bringToFrontFrames;

        internal static bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_isOpen == value)
                    return;
                _isOpen = value;
                if (_isOpen)
                {
                    if (_instance != null && !_positioned)
                    {
                        _instance._windowRect = SpearOverlayUi.PlaceClearOfF10(
                            new Rect(30f, 90f, PreferredWidth, PreferredHeight),
                            minWidth: 520f,
                            minHeight: 300f);
                        _positioned = true;
                    }
                    _bringToFrontFrames = 2;
                }
                else
                {
                    SpearOverlayUi.UnregisterWindow(WindowId);
                }
            }
        }

        private Rect _windowRect = new Rect(30f, 90f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<RadarContactRecord> _contactBuffer = new List<RadarContactRecord>(64);

        internal static void ToggleOpen() => IsOpen = !IsOpen;

        private void Awake()
        {
            _instance = this;
        }

        private void OnDisable()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
        }

        private void OnDestroy()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
            if (_instance == this)
                _instance = null;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F6)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                ToggleOpen();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen || SpearOverlayUi.ShouldHideDebugOverlay())
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 300f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, DiagText.Get("SPEAR Radar Diagnostics (Ctrl+Shift+F6)"));
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 300f);
            SpearOverlayUi.ApplyBringToFront(WindowId, ref _bringToFrontFrames);
            SpearOverlayUi.RegisterWindow(WindowId, _windowRect);
        }

        private void DrawWindow(int id)
        {
            if (SpearOverlayUi.DrawTitleBarCloseButton(_windowRect))
            {
                IsOpen = false;
                return;
            }

            GUILayout.BeginArea(new Rect(10f, 24f, _windowRect.width - 20f, _windowRect.height - 32f));
            bool scrollStarted = false;
            try
            {
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot(forceRefresh: true);
            GUILayout.Label(
                string.Format(DiagText.Get("Status: {0} | "), (RadarPlugin.IsActive ? DiagText.Get("Active") : DiagText.Get("Inactive"))) +
                string.Format(DiagText.Get("SeaState {0} (Hs={1:F2}m, Tp={2:F1}s) | "), env.SeaState, env.SignificantWaveHeightMeters, env.WavePeriodSeconds) +
                string.Format(DiagText.Get("Rain={0} Snow={1} Fog={2} Clouds={3} Top={4:F0}m | "), env.IsRaining, env.IsSnowing, env.IsFog, env.Clouds, env.CloudTopMeters) +
                string.Format(DiagText.Get("Catalog: {0} | Registered: {1}"), RadarStateManager.Catalog.BaseCount, RadarStateManager.RegisteredRadarCount));

            GUILayout.Label(
                string.Format(DiagText.Get("Look-Down: {0} | "), RadarStateManager.LookdownEvents) +
                string.Format(DiagText.Get("Notch: {0} | "), RadarStateManager.DopplerNotchEvents) +
                string.Format(DiagText.Get("Multipath: {0} | "), RadarStateManager.MultipathEvents) +
                string.Format(DiagText.Get("Wave Shadow: {0} | "), RadarStateManager.WaveShadowEvents) +
                string.Format(DiagText.Get("Surface Clutter: {0} | "), RadarStateManager.SurfaceSeaClutterEvents) +
                string.Format(DiagText.Get("Weather: {0} | "), RadarStateManager.WeatherAttenEvents) +
                string.Format(DiagText.Get("Chaff: {0} (clouds={1}) | "), (ChaffCloudRegistry.EnableChaffClutter ? RadarStateManager.ChaffClutterEvents.ToString() : DiagText.Get("OFF")), ChaffCloudRegistry.PassiveSnapshotCount) +
                string.Format(DiagText.Get("Scan Loss: {0} | "), RadarStateManager.ScanLossEvents) +
                string.Format(DiagText.Get("Zenith Blind: {0} | "), RadarStateManager.ZenithBlindEvents) +
                string.Format(DiagText.Get("FCR Coast: {0} | Break: {1} | "), RadarStateManager.FcrCoastEvents, RadarStateManager.FcrBreakEvents) +
                string.Format(DiagText.Get("2D Alt: {0} | Tight: {1} | DL Cue: {2}"), RadarStateManager.Altitude2DMaskedEvents, RadarStateManager.FcrTightLockEvents, RadarStateManager.DatalinkCueUncertaintyEvents));

            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format(DiagText.Get("External Profiles: {0}"), RadarExternalProfileLoader.Status), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(DiagText.Get("Reload Profiles"), GUILayout.Width(130f)))
                RadarExternalProfileLoader.Reload();
            if (GUILayout.Button(DiagText.Get("Close"), GUILayout.Width(80f)))
                IsOpen = false;
            GUILayout.EndHorizontal();

            ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                ? Singleton<RenderPosition>.Instance.getSelectedObject()
                : null;

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
            scrollStarted = true;

            if (selected?._obp?._sensorSystems != null)
            {
                GUILayout.Label(string.Format(DiagText.Get("Selected Unit: {0} — Equipped Radars:"), selected.DisplayNameShort));
                for (int i = 0; i < selected._obp._sensorSystems.Count; i++)
                {
                    if (selected._obp._sensorSystems[i] is SensorSystemRadar ssr && ssr._radar?._rp != null)
                    {
                        RadarProfile p = RadarStateManager.ResolveProfile(ssr);
                        if (!p.IsSlavedIlluminator && RadarPropagationPatch.ShouldBypassRadar(ssr, in p))
                            continue;
                        bool isDir = ssr._type == SensorSystemRadar.RadarType.DirectedSearch;
                        bool obs = ReactionTime.ObserveActive(selected);
                        float scale = obs ? ReactionTime.ScaleFor(selected) : 1f;
                        float sweepSec = RadarAntennaMath.ResolveEffectiveSweepPeriod(in p, isDir, ssr.ScanPeriodSeconds, obs, scale);
                        bool twoSweep = RadarAntennaMath.RequiresTwoSweepConfirm(in p, isDir, obs);
                        GUILayout.BeginHorizontal();
                        GUILayout.Label($"  {Trim(ssr._systemName, 22)}", GUILayout.Width(175f));
                        GUILayout.Label(p.ToShortBadge(), GUILayout.Width(160f));
                        GUILayout.Label(string.Format(DiagText.Get("Topo={0}"), DiagText.Get(p.ToShortTopologyLabel())), GUILayout.Width(90f));
                        GUILayout.Label(ssr._type == SensorSystemRadar.RadarType.Targeting ? DiagText.Get("FCR") : string.Format(DiagText.Get("Sweep={0:F1}s/{1}"), sweepSec, (twoSweep ? DiagText.Get("2h") : DiagText.Get("1h"))), GUILayout.Width(115f));
                        GUILayout.Label(string.Format(DiagText.Get("Band={0}"), p.Band), GUILayout.Width(82f));
                        GUILayout.Label(string.Format(DiagText.Get("wl={0:F3}m"), p.WavelengthMeters), GUILayout.Width(86f));
                        GUILayout.Label(string.Format(DiagText.Get("Notch={0:F0}kt"), p.NotchHalfWidthKt), GUILayout.Width(90f));
                        GUILayout.Label(string.Format(DiagText.Get("Coast={0:F1}s"), p.FcrCoastSeconds), GUILayout.Width(80f));
                        GUILayout.Label(string.Format(DiagText.Get("On={0}"), DiagText.Flag(ssr.IsOn.Value)), GUILayout.Width(68f));
                        GUILayout.Label(string.Format(DiagText.Get("Src={0}"), p.Provenance), GUILayout.ExpandWidth(true));
                        GUILayout.EndHorizontal();
                    }
                }
            }
            else
            {
                GUILayout.Label(DiagText.Get("Select a unit to inspect its radar profiles and live per-contact propagation."));
            }

            GUILayout.Space(8f);
            int selectedUid = selected != null ? selected.UniqueID : 0;
            RadarStateManager.CopySelectedContacts(selectedUid, _contactBuffer);
            GUILayout.Label(string.Format(DiagText.Get("Recent Contact Evaluations ({0}):"), _contactBuffer.Count));

            GUILayout.BeginHorizontal();
            GUILayout.Label(DiagText.Get("Radar"), GUILayout.Width(140f));
            GUILayout.Label(DiagText.Get("Target"), GUILayout.Width(165f));
            GUILayout.Label(DiagText.Get("Domain"), GUILayout.Width(76f));
            GUILayout.Label(DiagText.Get("Dist"), GUILayout.Width(48f));
            GUILayout.Label(DiagText.Get("R0"), GUILayout.Width(52f));
            GUILayout.Label(DiagText.Get("Rjam"), GUILayout.Width(52f));
            GUILayout.Label(DiagText.Get("Clut"), GUILayout.Width(44f));
            GUILayout.Label(DiagText.Get("MP"), GUILayout.Width(42f));
            GUILayout.Label(DiagText.Get("Rain"), GUILayout.Width(44f));
            GUILayout.Label(DiagText.Get("Wave"), GUILayout.Width(44f));
            GUILayout.Label(DiagText.Get("Scan"), GUILayout.Width(54f));
            GUILayout.Label(DiagText.Get("El°"), GUILayout.Width(48f));
            GUILayout.Label(DiagText.Get("Vr(kt)"), GUILayout.Width(48f));
            GUILayout.Label(DiagText.Get("σBrg/Rng"), GUILayout.Width(86f));
            GUILayout.Label(DiagText.Get("Alt"), GUILayout.Width(32f));
            GUILayout.Label(DiagText.Get("Final"), GUILayout.Width(52f));
            GUILayout.Label(DiagText.Get("Flags"), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            for (int i = 0; i < _contactBuffer.Count; i++)
            {
                RadarContactRecord r = _contactBuffer[i];
                string flags = string.Empty;
                if (r.IsNotched) flags += DiagText.Get("[NOTCH]");
                if (r.IsWaveShadowed) flags += DiagText.Get("[WAVE]");
                if (r.IsFcrCoasting) flags += DiagText.Get("[COAST]");
                if (r.IsZenithBlind) flags += DiagText.Get("[ZENITH]");
                else if (r.IsForeAftBlind) flags += DiagText.Get("[BLIND]");
                else if (r.IsScanLossDegraded) flags += DiagText.Get("[SCAN]");
                if (r.IsChaffDegraded)
                {
                    bool hasClut = r.ChaffClutterMult < 0.985f;
                    bool hasAtt = r.ChaffAttenDb > 0.05f;
                    if (hasClut && hasAtt)
                        flags += string.Format(DiagText.Get("[CHAFF x{0:F2} -{1:F1}dB]"), r.ChaffClutterMult, r.ChaffAttenDb);
                    else if (hasClut)
                        flags += string.Format(DiagText.Get("[CHAFF x{0:F2}]"), r.ChaffClutterMult);
                    else if (hasAtt)
                        flags += string.Format(DiagText.Get("[CHAFF -{0:F1}dB]"), r.ChaffAttenDb);
                    else
                        flags += DiagText.Get("[CHAFF]");
                }
                string targetLabel = r.Domain == RadarTargetDomain.Airborne
                    ? string.Format(DiagText.Get("{0} ({1}ft)"), Trim(r.TargetName, 12), r.TargetAltFt)
                    : $"{Trim(r.TargetName, 12)} #{r.TargetUid}";
                string domainLabel = r.Domain switch
                {
                    RadarTargetDomain.SurfaceVessel => DiagText.Get("Surface"),
                    RadarTargetDomain.SubmarinePeriscope => DiagText.Get("Periscope"),
                    RadarTargetDomain.LandUnit => DiagText.Get("Land"),
                    _ => DiagText.Get("Airborne")
                };
                string scanLabel = (r.IsZenithBlind || r.IsForeAftBlind) ? DiagText.Get("BLIND") : $"{r.ScanMult:F2}";

                GUILayout.BeginHorizontal();
                GUILayout.Label(Trim(r.RadarName, 18), GUILayout.Width(140f));
                GUILayout.Label(targetLabel, GUILayout.Width(165f));
                GUILayout.Label(domainLabel, GUILayout.Width(76f));
                GUILayout.Label($"{r.DistNm:F1}", GUILayout.Width(48f));
                GUILayout.Label($"{r.R0Nm:F1}", GUILayout.Width(52f));
                GUILayout.Label($"{r.RJamNm:F1}", GUILayout.Width(52f));
                GUILayout.Label($"{r.ClutterMult:F2}", GUILayout.Width(44f));
                GUILayout.Label($"{r.MultipathMult:F2}", GUILayout.Width(42f));
                GUILayout.Label($"{r.WeatherMult:F2}", GUILayout.Width(44f));
                GUILayout.Label($"{r.WaveFactor:F2}", GUILayout.Width(44f));
                GUILayout.Label(scanLabel, GUILayout.Width(54f));
                GUILayout.Label($"{r.ElevationDeg:+0;-0;0}°", GUILayout.Width(48f));
                GUILayout.Label($"{r.RadialKt:F0}", GUILayout.Width(48f));
                GUILayout.Label(r.SigmaBrgDeg > 0f ? $"{r.SigmaBrgDeg:F2}°/{r.SigmaRngM:F0}m" : "—", GUILayout.Width(86f));
                GUILayout.Label(r.Domain == RadarTargetDomain.Airborne ? (r.Has3DAltitude ? "3D" : "2D") : "—", GUILayout.Width(32f));
                GUILayout.Label($"{r.FinalNm:F1}", GUILayout.Width(52f));
                GUILayout.Label(flags, GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
            scrollStarted = false;
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
