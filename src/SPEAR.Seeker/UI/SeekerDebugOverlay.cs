#nullable disable
using System.Collections.Generic;
using SPEAR.Core;
using SPEAR.Game;
using SPEAR.Game.Chaff;
using SPEAR.Seeker.Data;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.UI
{
    internal sealed class SeekerDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.SeekerDebug;
        private const float PreferredWidth = 1160f;
        private const float PreferredHeight = 640f;

        private static SeekerDebugOverlay _instance;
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
                            new Rect(40f, 80f, PreferredWidth, PreferredHeight),
                            minWidth: 520f,
                            minHeight: 320f);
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

        private Rect _windowRect = new Rect(40f, 80f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<SeekerTelemetryRecord> _activeBuffer = new List<SeekerTelemetryRecord>(32);
        private readonly List<SeekerStateManager.IrMissileRecord> _activeIrBuffer = new List<SeekerStateManager.IrMissileRecord>(32);
        private readonly List<SeekerStateManager.OpticalWeaponRecord> _activeOpticalBuffer = new List<SeekerStateManager.OpticalWeaponRecord>(32);
        private readonly List<SeekerStateManager.WaveHazardRecord> _activeWaveBuffer = new List<SeekerStateManager.WaveHazardRecord>(32);
        private readonly List<SeekerStateManager.LandAttackNavRecord> _activeLandNavBuffer = new List<SeekerStateManager.LandAttackNavRecord>(16);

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
            if (Input.GetKeyDown(KeyCode.F7)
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

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 320f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, DiagText.Get("SPEAR Seeker Diagnostics (Ctrl+Shift+F7)"));
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 320f);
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
                _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
                scrollStarted = true;
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot(forceRefresh: true);
            GUILayout.Label(
                string.Format(DiagText.Get("Status: {0} | "), (SeekerPlugin.IsActive ? DiagText.Get("Active") : DiagText.Get("Inactive"))) +
                string.Format(DiagText.Get("SeaState {0} (Hs={1:F2}m, Tp={2:F1}s) | "), env.SeaState, env.SignificantWaveHeightMeters, env.WavePeriodSeconds) +
                string.Format(DiagText.Get("Wind: {0:F0}kt | Clouds: {1} | Classified RF: {2}"), env.WindSpeedKnots, env.Clouds, SeekerStateManager.TotalClassifiedCount));

            GUILayout.Label(
                string.Format(DiagText.Get("Active RF: {0} | "), SeekerStateManager.ActiveTrackedCount) +
                string.Format(DiagText.Get("Look-Down: {0} | "), SeekerStateManager.LookdownEvents) +
                string.Format(DiagText.Get("Notch: {0} | "), SeekerStateManager.DopplerNotchEvents) +
                string.Format(DiagText.Get("Multipath: {0} | "), SeekerStateManager.MultipathEvents) +
                string.Format(DiagText.Get("Wave Shadow: {0} | "), SeekerStateManager.WaveShadowEvents) +
                string.Format(DiagText.Get("LowAlt Replaced: {0}"), SeekerStateManager.StaticLowAltReplacements));

            GUILayout.Label(
                string.Format(DiagText.Get("Kinematics & Salvo — Gimbal Lim: {0} | "), SeekerStateManager.GimbalLimitEvents) +
                string.Format(DiagText.Get("AESA Scan Loss: {0} | "), SeekerStateManager.AesaScanLossEvents) +
                string.Format(DiagText.Get("INS Coast: {0} | "), SeekerStateManager.InsCoastEvents) +
                string.Format(DiagText.Get("DL Cue: {0} | "), SeekerStateManager.DatalinkCueEvents) +
                string.Format(DiagText.Get("Reacq: {0} | "), SeekerStateManager.ReacquireSuccessEvents) +
                string.Format(DiagText.Get("BOL/Swarm Gate: {0}"), SeekerStateManager.BolGateEvents));

            GUILayout.Label(
                string.Format(DiagText.Get("Physical Chaff — Active Clouds: {0} (passive={1}) | "), ChaffCloudManager.ActiveCloudCount, ChaffCloudRegistry.PassiveSnapshotCount) +
                string.Format(DiagText.Get("Chaff Cap: {0} | "), SeekerStateManager.ChaffCaptureEvents) +
                string.Format(DiagText.Get("RF Decoy Cap: {0} | "), SeekerStateManager.ActiveRepeaterCaptureEvents) +
                string.Format(DiagText.Get("EW+Chaff: {0} | "), SeekerStateManager.EwAssistedChaffEvents) +
                string.Format(DiagText.Get("Centroid Pull: {0} | "), SeekerStateManager.CentroidPullEvents) +
                string.Format(DiagText.Get("ACB Norm: {0}"), SeekerStateManager.NormalizedAntiChaffCount));

            GUILayout.Label(
                string.Format(DiagText.Get("IR / IIR — Tracked: {0} | "), SeekerStateManager.ActiveIrTrackedCount) +
                string.Format(DiagText.Get("Flares: {0} | "), SeekerStateManager.FlareCaptureEvents) +
                string.Format(DiagText.Get("Ship Decoys: {0} | "), SeekerStateManager.AsuwDecoyCaptureEvents) +
                string.Format(DiagText.Get("Centroid: {0} | "), SeekerStateManager.IrCentroidPullEvents) +
                string.Format(DiagText.Get("DIRCM: {0} | "), SeekerStateManager.DircmBreakEvents) +
                string.Format(DiagText.Get("Sun: {0} | "), SeekerStateManager.SunSpoofEvents) +
                string.Format(DiagText.Get("AntiCM Norm: {0} | "), SeekerStateManager.IrNormalizedAntiCmCount) +
                string.Format(DiagText.Get("Excluded: {0}"), SeekerStateManager.IrExcludedNonThermalCount));

            GUILayout.Label(
                string.Format(DiagText.Get("Optical / Laser & TV — Tracked: {0} | "), SeekerStateManager.ActiveOpticalTrackedCount) +
                string.Format(DiagText.Get("Laser Cloud: {0} | "), SeekerStateManager.LaserCloudBlockedEvents) +
                string.Format(DiagText.Get("Laser Wx: {0} | "), SeekerStateManager.LaserWeatherBlockedEvents) +
                string.Format(DiagText.Get("Masked: {0} | "), SeekerStateManager.LaserPodMaskedEvents) +
                string.Format(DiagText.Get("Day-Only: {0} (Aud {1}) | "), SeekerStateManager.LaserDayOnlyBlockedEvents, SeekerStateManager.LaserDayOnlyPodAuditedCount) +
                string.Format(DiagText.Get("TV Cloud: {0} | "), SeekerStateManager.TvCloudBlockedEvents) +
                string.Format(DiagText.Get("Glare: {0} | "), SeekerStateManager.TvSunGlareEvents) +
                string.Format(DiagText.Get("LowCtrl: {0} | "), SeekerStateManager.TvLowContrastEvents) +
                string.Format(DiagText.Get("Gimbal: {0} | "), SeekerStateManager.OpticalGimbalLimitEvents) +
                string.Format(DiagText.Get("Coast: {0} | "), SeekerStateManager.OpticalCoastEvents) +
                string.Format(DiagText.Get("Reacq: {0}"), SeekerStateManager.OpticalReacquireEvents));

            GUILayout.Label(
                string.Format(DiagText.Get("Wave-Crest Risk — Active: {0} | "), SeekerStateManager.ActiveWaveHazardCount) +
                string.Format(DiagText.Get("At Risk: {0} | "), SeekerStateManager.WaveCrestRiskEvents) +
                string.Format(DiagText.Get("Strikes: {0} | "), SeekerStateManager.WaveCrestStrikeEvents) +
                string.Format(DiagText.Get("RADALT Lifts: {0}"), SeekerStateManager.AdaptiveRadaltLiftEvents));

            GUILayout.Label(
                string.Format(DiagText.Get("Land-Attack Nav — Active: {0} | "), SeekerStateManager.ActiveLandNavCount) +
                string.Format(DiagText.Get("GNSS Jam: {0} | "), SeekerStateManager.GnssJammedEvents) +
                string.Format(DiagText.Get("TERCOM Fix: {0} (Flat: {1}) | "), SeekerStateManager.TercomFixEvents, SeekerStateManager.TercomFlatDeniedEvents) +
                string.Format(DiagText.Get("DSMAC Lock: {0} (Wx: {1})"), SeekerStateManager.DsmacLockEvents, SeekerStateManager.DsmacWeatherDegradedEvents));

            GUILayout.BeginHorizontal();
            GUILayout.Label(SeekerExternalProfileLoader.Status);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(DiagText.Get("Reload Profiles"), GUILayout.Width(120f)))
                SeekerExternalProfileLoader.Reload();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawToggle(SeekerConfig.EnableNativeSeekerUiBadgesEntry, DiagText.Get("Native Badges"));
            DrawToggle(SeekerConfig.VerboseLoggingEntry, DiagText.Get("Verbose Logging"));
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            SeekerStateManager.CopyActiveRecords(_activeBuffer);

            GUILayout.BeginHorizontal();
            GUILayout.Label(DiagText.Get("Missile"), GUILayout.Width(125f));
            GUILayout.Label(DiagText.Get("Mode/Tier"), GUILayout.Width(120f));
            GUILayout.Label(DiagText.Get("Gimbal/IMU"), GUILayout.Width(120f));
            GUILayout.Label(DiagText.Get("Kin/State"), GUILayout.Width(125f));
            GUILayout.Label(DiagText.Get("Target"), GUILayout.Width(100f));
            GUILayout.Label(DiagText.Get("Rng/Alt"), GUILayout.Width(90f));
            GUILayout.Label(DiagText.Get("LD/Notch"), GUILayout.Width(135f));
            GUILayout.Label(DiagText.Get("MP/Glint"), GUILayout.Width(145f));
            GUILayout.Label(DiagText.Get("Retain"), GUILayout.Width(65f));
            GUILayout.EndHorizontal();

            if (_activeBuffer.Count == 0)
            {
                GUILayout.Label(DiagText.Get("No active RF missiles currently tracked."));
            }
            else
            {
                for (int i = 0; i < _activeBuffer.Count; i++)
                {
                    SeekerTelemetryRecord rec = _activeBuffer[i];
                    var eval = rec.LastEval;
                    float notchGateKt = rec.Profile.NotchHalfWidthKt;
                    float liveVrKt = rec.LastEvalTime > 0.0 && eval.Lookdown.RadialVelocityKt > 0.01f
                        ? eval.Lookdown.RadialVelocityKt
                        : rec.LiveRadialVelocityKt;
                    string ldText;
                    if (eval.Lookdown.IsNotched)
                    {
                        ldText = notchGateKt > 0.1f
                            ? string.Format(DiagText.Get("NOTCH {0:F0}/{1:F0}kt"), liveVrKt, notchGateKt)
                            : string.Format(DiagText.Get("NOTCH {0:F0}kt"), liveVrKt);
                    }
                    else if (rec.TargetIsAirborne && rec.Profile.HasDoppler && notchGateKt > 0.1f)
                    {
                        if (eval.Lookdown.InLookdown)
                            ldText = string.Format(DiagText.Get("LD x{0:F2} {1:F0}/{2:F0}kt"), eval.Lookdown.RangeMultiplier, liveVrKt, notchGateKt);
                        else if (liveVrKt <= notchGateKt)
                            ldText = string.Format(DiagText.Get("BEAM {0:F0}/{1:F0}kt"), liveVrKt, notchGateKt);
                        else
                            ldText = string.Format(DiagText.Get("Up {0:F0}/{1:F0}kt"), liveVrKt, notchGateKt);
                    }
                    else
                    {
                        ldText = eval.Lookdown.InLookdown
                            ? string.Format(DiagText.Get("LD x{0:F2}"), eval.Lookdown.RangeMultiplier)
                            : DiagText.Get("Look-Up");
                    }
                    string mpText = rec.ActiveLockBlocked
                        ? DiagText.Get("WAVE SHADOW")
                        : (eval.Multipath.IsMultipathDegraded
                            ? $"x{eval.Multipath.SignalFadeMultiplier:F2} {eval.Multipath.ElevationGlintMeters:F1}m"
                            : DiagText.Get("Clear"));
                    if (rec.IllumChaffAttenDb > 0.05f)
                        mpText = !rec.ActiveLockBlocked && !eval.Multipath.IsMultipathDegraded
                            ? string.Format(DiagText.Get("Illum -{0:F1}dB"), rec.IllumChaffAttenDb)
                            : $"{mpText} -{rec.IllumChaffAttenDb:F1}dB";

                    string kinText;
                    if (rec.BallisticAbortActive)
                        kinText = DiagText.Get("BALLISTIC");
                    else if (rec.LockedCountermeasureActive)
                        kinText = rec.LockedCountermeasureEwAssisted
                            ? DiagText.Get("JAM+CHAFF")
                            : (rec.LockedCountermeasureIsRepeater ? DiagText.Get("DECOY") : DiagText.Get("CHAFF"));
                    else if (rec.CentroidActive)
                        kinText = DiagText.Get("CENTROID");
                    else if (rec.IsEwJammed)
                        kinText = string.Format(DiagText.Get("EW JAM {0:F0}°"), rec.LastOffBoresightDeg);
                    else if (rec.IsGimbalLimited)
                        kinText = string.Format(DiagText.Get("GIMBAL {0:F0}°"), rec.LastOffBoresightDeg);
                    else if (rec.Coast.IsCoasting && rec.Coast.DatalinkCued)
                        kinText = DiagText.Get("DL CUE");
                    else if (rec.Coast.IsCoasting)
                        kinText = string.Format(DiagText.Get("COAST {0:F1}s"), rec.Coast.LastCoastElapsedSec);
                    else if (!rec.IsSeekerActive)
                        kinText = rec.Coast.MidCourseFrozen ? DiagText.Get("MC INS") : DiagText.Get("MIDCOURSE");
                    else if (rec.Profile.Antenna == AntennaKind.ElectronicallySteered && rec.LastAesaScanLossMult < 0.99f)
                        kinText = $"AESA x{rec.LastAesaScanLossMult:F2}";
                    else if (rec.BolGateApplied)
                        kinText = rec.Profile.HasCollaborativeSwarm ? DiagText.Get("SWARM") : $"BOL #{rec.SalvoSlotIndex % 5}";
                    else
                        kinText = string.Format(DiagText.Get("OffBore {0:F0}°"), rec.LastOffBoresightDeg);

                    string gimbalImuText =
                        $"±{rec.Profile.EffectiveGimbalHalfDeg:F0}°{SeekerStateManager.ShortSourceLabel(rec.Profile.GimbalProvenance)}/{SeekerStateManager.ShortSourceLabel(rec.Profile.ImuProvenance)}";

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(rec.AmmoName, GUILayout.Width(125f));
                    GUILayout.Label($"{rec.GuidanceLabel}/{DiagText.Get(RfSeekerProfile.ToShortBadge(in rec.Profile))}", GUILayout.Width(120f));
                    GUILayout.Label(gimbalImuText, GUILayout.Width(120f));
                    GUILayout.Label(kinText, GUILayout.Width(125f));
                    GUILayout.Label(rec.TargetName, GUILayout.Width(100f));
                    GUILayout.Label(string.Format(DiagText.Get("{0:F1}nm/{1:F0}m"), rec.SlantRangeNm, rec.TargetAltMeters), GUILayout.Width(90f));
                    GUILayout.Label(ldText, GUILayout.Width(135f));
                    GUILayout.Label(mpText, GUILayout.Width(145f));
                    GUILayout.Label($"{(eval.EffectiveHitRetention > 0f ? eval.EffectiveHitRetention : 1f) * 100f:F0}%", GUILayout.Width(65f));
                    GUILayout.EndHorizontal();
                }
            }

            SeekerStateManager.CopyActiveIrRecords(_activeIrBuffer);
            GUILayout.Space(4f);
            GUILayout.Label(string.Format(DiagText.Get("Active IR / IIR Seekers ({0}):"), _activeIrBuffer.Count));
            GUILayout.BeginHorizontal();
            GUILayout.Label(DiagText.Get("Missile"), GUILayout.Width(130f));
            GUILayout.Label(DiagText.Get("Gen/Role"), GUILayout.Width(115f));
            GUILayout.Label(DiagText.Get("Band"), GUILayout.Width(85f));
            GUILayout.Label(DiagText.Get("State/CM"), GUILayout.Width(135f));
            GUILayout.Label(DiagText.Get("Target"), GUILayout.Width(110f));
            GUILayout.Label(DiagText.Get("DIRCM"), GUILayout.Width(120f));
            GUILayout.Label(DiagText.Get("Sun°"), GUILayout.Width(75f));
            GUILayout.Label(DiagText.Get("Wx/Sea"), GUILayout.Width(105f));
            GUILayout.Label(DiagText.Get("Rng/OffB"), GUILayout.Width(105f));
            GUILayout.EndHorizontal();

            if (_activeIrBuffer.Count == 0)
            {
                GUILayout.Label(DiagText.Get("No active IR/IIR missiles currently tracked."));
            }
            else
            {
                for (int i = 0; i < _activeIrBuffer.Count; i++)
                {
                    var ir = _activeIrBuffer[i];
                    string stateTxt;
                    if (ir.Profile.IsExcludedNonThermal) stateTxt = DiagText.Get("EXCLUDED");
                    else if (ir.IsDircmBroken) stateTxt = DiagText.Get("DIRCM BREAK");
                    else if (ir.IsChasingSun) stateTxt = DiagText.Get("SUN LOCK");
                    else if (ir.DecoyCaptured) stateTxt = ir.DecoyIsShip ? DiagText.Get("IR DECOY") : DiagText.Get("FLARE");
                    else if (ir.CentroidActive) stateTxt = string.Format(DiagText.Get("CENT {0:F0}%"), ir.CentroidWeight * 100f);
                    else if (ir.GimbalLimited) stateTxt = DiagText.Get("GIMBAL LIM");
                    else if (ir.Coast.IsCoasting) stateTxt = string.Format(DiagText.Get("INS {0:F1}s"), ir.Coast.LastCoastElapsedSec);
                    else if (ir.BallisticCoastActive) stateTxt = DiagText.Get("BALLISTIC");
                    else stateTxt = DiagText.Get("TRACK");

                    string dircmTxt = string.IsNullOrEmpty(ir.ActiveDircmSuite)
                        ? "-"
                        : (ir.DircmSaturated ? DiagText.Get("SATURATED") : $"{ir.DircmProgress * 100f:F0}%");
                    string sunTxt = ir.Profile.SunCaptureConeDeg <= 0.01f
                        ? DiagText.Get("Immune")
                        : $"{ir.LastSunOffLookDeg:F0}°";
                    string wxTxt = ir.UsingPassiveRfMode
                        ? DiagText.Get("ESM")
                        : string.Format(DiagText.Get("w{0:F2}/s{1:F2}"), ir.WeatherFactor, ir.SeaClutterFactor);

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(ir.AmmoName, GUILayout.Width(130f));
                    GUILayout.Label(DiagText.Get(IrSeekerProfile.ToShortBadge(in ir.Profile)), GUILayout.Width(115f));
                    GUILayout.Label(IrSeekerProfile.ToBandLabel(in ir.Profile), GUILayout.Width(85f));
                    GUILayout.Label(stateTxt, GUILayout.Width(135f));
                    GUILayout.Label(ir.TargetName, GUILayout.Width(110f));
                    GUILayout.Label(dircmTxt, GUILayout.Width(120f));
                    GUILayout.Label(sunTxt, GUILayout.Width(75f));
                    GUILayout.Label(wxTxt, GUILayout.Width(105f));
                    GUILayout.Label(string.Format(DiagText.Get("{0:F1}nm/{1:F0}°"), ir.SlantRangeNm, ir.OffBoresightDeg), GUILayout.Width(105f));
                    GUILayout.EndHorizontal();
                }
            }

            SeekerStateManager.CopyActiveOpticalRecords(_activeOpticalBuffer);
            GUILayout.Space(4f);
            GUILayout.Label(string.Format(DiagText.Get("Active Optical / Laser Seekers ({0}):"), _activeOpticalBuffer.Count));
            if (_activeOpticalBuffer.Count == 0)
            {
                GUILayout.Label(DiagText.Get("No active optical/laser seekers currently tracked."));
            }
            else
            {
                for (int i = 0; i < _activeOpticalBuffer.Count; i++)
                {
                    var opt = _activeOpticalBuffer[i];
                    string state = opt.Coasting
                        ? DiagText.Get("COASTING")
                        : (opt.LastBlocked ? DiagText.Get("BLOCKED") : DiagText.Get("LOCKED"));
                    string badge = DiagText.Get(OpticalSeekerPhysicsMath.FormatStatusBadge(opt.Flags)).Trim();
                    string sunInfo = opt.HasSunTelemetry
                        ? string.Format(DiagText.Get(" | sun={0:F0}° glint={1:F0}° light={2:F2}"), opt.LastSunAngleDeg, opt.LastGlintAngleDeg, opt.LastSunlight)
                        : string.Empty;
                    GUILayout.Label(
                        $"{opt.AmmoName} ({DiagText.Get(OpticalSeekerProfile.ToShortBadge(in opt.Profile))}) | " +
                        string.Format(DiagText.Get("Src: {0} -> {1} | "), opt.SourceName, opt.TargetName) +
                        string.Format(DiagText.Get("{0:F1}nm OffB {1:F0}° | T={2:F2}{3} | {4} {5}"), opt.SlantRangeNm, opt.OffBoresightDeg, opt.Transmittance, sunInfo, state, badge));
                }
            }

            SeekerStateManager.CopyActiveWaveHazardRecords(_activeWaveBuffer);
            if (_activeWaveBuffer.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label(string.Format(DiagText.Get("Active Sea-Skimmers ({0}):"), _activeWaveBuffer.Count));
                for (int i = 0; i < _activeWaveBuffer.Count; i++)
                {
                    var w = _activeWaveBuffer[i];
                    GUILayout.Label(
                        string.Format(DiagText.Get("{0} ({1}) | Alt {2:F1}m | "), w.AmmoName, w.RadaltTier, w.LastAltMeters) +
                        string.Format(DiagText.Get("Hs {0:F2}m | P10s={1:F1}% | "), w.LastEval.SignificantWaveHeightMeters, w.LastEval.TenSecStrikeProb * 100f) +
                        string.Format(DiagText.Get("Acc={0:F2}/{1:F2}"), w.State.HazardAccum, w.State.SurvivalBudget) +
                        (w.State.AdaptiveFloorApplied ? string.Format(DiagText.Get(" | Lift>={0:F1}m"), w.LastEval.AdaptiveFloorMeters) : string.Empty));
                }
            }

            SeekerStateManager.CopyActiveLandNavRecords(_activeLandNavBuffer);
            if (_activeLandNavBuffer.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label(string.Format(DiagText.Get("Active Land-Attack Nav ({0}):"), _activeLandNavBuffer.Count));
                for (int i = 0; i < _activeLandNavBuffer.Count; i++)
                {
                    var n = _activeLandNavBuffer[i];
                    string navBadge = DiagText.NavigationStatus(LandAttackNavMath.FormatStatusBadge(n.State.Flags, n.State.PositionErrorMeters), n.State.PositionErrorMeters).Trim();
                    GUILayout.Label(
                        $"{n.AmmoName} ({DiagText.NavigationProfile(LandAttackNavProfile.ToShortBadge(in n.Profile))}) -> {n.TargetName} | " +
                        string.Format(DiagText.Get("CEP={0:F0}m Off={1:F0}m | "), n.State.PositionErrorMeters, n.State.AppliedOffsetMeters) +
                        string.Format(DiagText.Get("Relief={0:F0}m | DSMAC={1:F2} | {2}"), n.State.TercomReliefMeters, n.State.DsmacQuality, navBadge));
                }
            }

            GUILayout.EndScrollView();
            scrollStarted = false;

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(DiagText.Get("Reset Counters"), GUILayout.Width(120f)))
                SeekerStateManager.ClearAll();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(DiagText.Get("Close"), GUILayout.Width(80f)))
                IsOpen = false;
            GUILayout.EndHorizontal();
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static void DrawToggle(BepInEx.Configuration.ConfigEntry<bool> entry, string label)
        {
            if (entry == null) return;
            bool next = GUILayout.Toggle(entry.Value, label);
            if (next != entry.Value)
                entry.Value = next;
        }
    }
}
