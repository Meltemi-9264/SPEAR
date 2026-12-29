#nullable disable
using System;
using System.Collections.Generic;
using DynamicRcsMod.Bridges;
using DynamicRcsMod.Core;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace DynamicRcsMod.UI
{
    /// <summary>
    /// Live diagnostic overlay accessible via F10 -> SPEAR and <c>Ctrl+Shift+F9</c>.
    /// </summary>
    public class DynamicRcsOverlay : MonoBehaviour
    {
        public static DynamicRcsOverlay Instance { get; private set; }
        public static bool IsOpen;

        private const int OverlayWindowId = OverlayWindowIds.RcsDebug;
        private const float PreferredWidth = 520f;
        private const float PreferredHeight = 620f;

        private static Rect _windowRect = new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight);
        private static Vector2 _scrollPos = Vector2.zero;
        private static bool _positioned;
        private static int _bringToFrontFrames;
        private static ObjectBase _pinnedUnit;
        private static int _quickPickTab; // 0 = Air, 1 = Ships, 2 = Missiles
        private static readonly ObjectBase[] _quickPickBuffer = new ObjectBase[4];
        private static readonly string[] _quickPickLabelBuffer = new string[4];

        internal static void EnsureHostExists()
        {
            if (Instance != null)
                return;

            var go = new GameObject("DynamicRcsOverlayHost")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            DontDestroyOnLoad(go);
            go.AddComponent<DynamicRcsOverlay>();
        }

        internal static void ToggleOpen()
        {
            IsOpen = !IsOpen;
            if (IsOpen)
            {
                if (!_positioned)
                {
                    _windowRect = SpearOverlayUi.PlaceClearOfF10(
                        new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight),
                        minWidth: 360f,
                        minHeight: 260f);
                    _positioned = true;
                }
                _bringToFrontFrames = 2;
                EnsureHostExists();
            }
            else
            {
                SpearOverlayUi.UnregisterWindow(OverlayWindowId);
            }
        }

        private void Awake()
        {
            Instance = this;
            try
            {
                DM._allowDMHotkey = true;
            }
            catch
            {
                // Ignore if DM static ctor not ready.
            }
        }

        private void OnDisable()
        {
            SpearOverlayUi.UnregisterWindow(OverlayWindowId);
        }

        private void OnDestroy()
        {
            SpearOverlayUi.UnregisterWindow(OverlayWindowId);
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            // Only the active built-in RCS creates this host. Poll once per press,
            // independently of the order in which IMGUI windows consume events.
            if (DynamicRcsConfig.EnableF10Overlay?.Value != false && Input.GetKeyDown(KeyCode.F9)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                ToggleOpen();
            }

            if (!DM._allowDMHotkey)
            {
                DM._allowDMHotkey = true;
            }
        }

        private void OnGUI()
        {
            if (!IsOpen || SpearOverlayUi.ShouldHideDebugOverlay())
            {
                SpearOverlayUi.UnregisterWindow(OverlayWindowId);
                return;
            }

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 360f, 260f);
            _windowRect = GUI.Window(
                OverlayWindowId,
                _windowRect,
                DrawWindowStatic,
                DiagText.Get("SPEAR RCS Diagnostics (Ctrl+Shift+F9)"));
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 360f, 260f);

            SpearOverlayUi.ApplyBringToFront(OverlayWindowId, ref _bringToFrontFrames);
            SpearOverlayUi.RegisterWindow(OverlayWindowId, _windowRect);
        }

        private static void DrawWindowStatic(int windowId)
        {
            if (SpearOverlayUi.DrawTitleBarCloseButton(_windowRect))
            {
                IsOpen = false;
                SpearOverlayUi.UnregisterWindow(OverlayWindowId);
                return;
            }

            bool areaStarted = false;
            bool scrollStarted = false;
            try
            {
                GUILayout.BeginArea(new Rect(10f, 25f, _windowRect.width - 24f, _windowRect.height - 35f));
                areaStarted = true;
                _scrollPos = GUILayout.BeginScrollView(_scrollPos);
                scrollStarted = true;

                if (DynamicRcsPlugin.PatchErrors.Count > 0)
                {
                    GUILayout.Label(DiagText.Get("<color=red><b>=== HARMONY PATCH ERRORS ===</b></color>"));
                    for (int i = 0; i < DynamicRcsPlugin.PatchErrors.Count; i++)
                    {
                        GUILayout.Label($"<color=orange>• {DynamicRcsPlugin.PatchErrors[i]}</color>");
                    }
                    GUILayout.Space(6f);
                }

                DrawUnitInspector();
                GUILayout.Space(8f);
                DrawConfigToggles();
            }
            catch (Exception ex)
            {
                GUILayout.Label(string.Format(DiagText.Get("<color=red>Overlay error: {0}</color>"), ex.Message));
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                if (areaStarted)
                    GUILayout.EndArea();
            }

            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static bool IsSupportedUnit(ObjectBase obj)
        {
            return obj is Aircraft || obj is Helicopter || obj is Missile || obj is Vessel;
        }

        private static void DrawUnitInspector()
        {
            ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                ? Singleton<RenderPosition>.Instance.getSelectedObject()
                : null;

            ObjectBase targetUnit = IsSupportedUnit(selected) ? selected : _pinnedUnit;
            if (targetUnit != null && targetUnit.IsDestroyed)
            {
                targetUnit = null;
                _pinnedUnit = null;
            }

            if (targetUnit is Missile)
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== MISSILE RCS & PLUME TELEMETRY ===</b></color>"));
            else if (targetUnit is Vessel)
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== SURFACE VESSEL RCS & DAMAGE TELEMETRY ===</b></color>"));
            else
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== AIRCRAFT / HELICOPTER RCS TELEMETRY ===</b></color>"));

            if (selected != null && !IsSupportedUnit(selected))
            {
                GUILayout.Label(string.Format(DiagText.Get("<color=silver>Selected unit '{0}' is {1}.</color>"), selected.FullIDData(), selected._type));
            }

            if (targetUnit == null)
            {
                GUILayout.Label(DiagText.Get("<color=grey>Select an Aircraft, Helicopter, Missile, or Vessel, or pick one below:</color>"));
            }
            else
            {
                UnitRcsProfile p = DynamicRcsManager.GetOrCreateProfile(targetUnit);
                if (p == null)
                {
                    GUILayout.Label(DiagText.Get("<color=orange>Profile unavailable (unit has no SensorData/Parameters).</color>"));
                }
                else
                {
                    if (p.Domain == ProfileDomain.Missile)
                        DrawMissileTelemetry(p);
                    else if (p.Domain == ProfileDomain.Vessel)
                        DrawVesselTelemetry(p);
                    else
                        DrawAircraftTelemetry(p);

                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(DiagText.Get("Force Recompute"), GUILayout.Width(135f)))
                    {
                        DynamicRcsManager.RecomputeUnitProfile(targetUnit);
                    }
                    if (_pinnedUnit != targetUnit && GUILayout.Button(DiagText.Get("Pin Unit"), GUILayout.Width(90f)))
                    {
                        _pinnedUnit = targetUnit;
                    }
                    else if (_pinnedUnit != null && GUILayout.Button(DiagText.Get("Unpin"), GUILayout.Width(75f)))
                    {
                        _pinnedUnit = null;
                    }
                    GUILayout.EndHorizontal();
                }
            }

            // Quick-select Air / Ships / Missiles in flight
            if (Singleton<ObjectsManager>.InstanceExists() && Singleton<ObjectsManager>.Instance._listOfAllObjects != null)
            {
                List<ObjectBase> all = Singleton<ObjectsManager>.Instance._listOfAllObjects;
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                GUILayout.Label(DiagText.Get("<b>Quick-Pick:</b>"), GUILayout.Width(75f));
                if (GUILayout.Button(_quickPickTab == 0 ? DiagText.Get("<color=lime>Air</color>") : DiagText.Get("Air"), GUILayout.Width(65f)))
                    _quickPickTab = 0;
                if (GUILayout.Button(_quickPickTab == 1 ? DiagText.Get("<color=lime>Ships</color>") : DiagText.Get("Ships"), GUILayout.Width(65f)))
                    _quickPickTab = 1;
                if (GUILayout.Button(_quickPickTab == 2 ? DiagText.Get("<color=lime>Missiles</color>") : DiagText.Get("Missiles"), GUILayout.Width(75f)))
                    _quickPickTab = 2;
                GUILayout.EndHorizontal();

                int shown = 0;
                GUILayout.BeginHorizontal();
                for (int i = 0; i < all.Count && shown < 4; i++)
                {
                    ObjectBase obj = all[i];
                    if (obj == null || obj.IsDestroyed)
                        continue;

                    bool match = (_quickPickTab == 0 && (obj is Aircraft || obj is Helicopter)) ||
                                 (_quickPickTab == 1 && obj is Vessel) ||
                                 (_quickPickTab == 2 && obj is Missile);
                    if (!match)
                        continue;

                    string btnLabel = obj._obp?._objectIniName ?? (obj as WeaponBase)?._ap?._ammunitionFileName ?? obj.getName();
                    if (_quickPickTab == 2)
                    {
                        bool duplicate = false;
                        for (int k = 0; k < shown; k++)
                        {
                            if (_quickPickBuffer[k] != null &&
                                _quickPickBuffer[k]._taskforce == obj._taskforce &&
                                string.Equals(_quickPickLabelBuffer[k], btnLabel, StringComparison.OrdinalIgnoreCase))
                            {
                                duplicate = true;
                                break;
                            }
                        }
                        if (duplicate)
                            continue;
                    }

                    _quickPickBuffer[shown] = obj;
                    _quickPickLabelBuffer[shown] = btnLabel;
                    if (GUILayout.Button(btnLabel, GUILayout.MaxWidth(118f)))
                    {
                        _pinnedUnit = obj;
                    }
                    shown++;
                }
                if (shown == 0)
                {
                    string emptyMsg = _quickPickTab == 2 ? DiagText.Get("No missiles in flight.") : (_quickPickTab == 1 ? DiagText.Get("No surface vessels in scene.") : DiagText.Get("No airborne units in scene."));
                    GUILayout.Label($"<color=grey>{emptyMsg}</color>");
                }
                GUILayout.EndHorizontal();
            }
        }

        private static void DrawAircraftTelemetry(UnitRcsProfile p)
        {
            string stealthTag = p.IsStealthAirframe
                ? (p.StealthShape == StealthShapeClass.TaillessVlo
                    ? DiagText.Get("<color=lime>STEALTH (Tailless)</color>")
                    : DiagText.Get("<color=lime>STEALTH (Tailed)</color>"))
                : (p.StealthShape == StealthShapeClass.ReducedLo
                    ? DiagText.Get("<color=cyan>REDUCED-LO</color>")
                    : DiagText.Get("<color=yellow>NON-STEALTH</color>"));
            string baselineSource = p.UsedCuratedBaseline ? DiagText.Get("Curated Table") : DiagText.Get("Heuristic Fallback");

            GUILayout.Label(string.Format(DiagText.Get("<b>Unit:</b> {0} (<color=silver>{1}</color>)"), p.DisplayName, p.IniName));
            GUILayout.Label(string.Format(DiagText.Get("<b>Loadout:</b> {0}  |  <b>Class:</b> {1} ({2})"), p.LoadoutVariant, stealthTag, baselineSource));
            GUILayout.Label(string.Format(DiagText.Get("<b>Vanilla INI RCS:</b> Min={0} m²  |  Max={1} m²"), FormatRcs(p.VanillaMinRcs), FormatRcs(p.VanillaMaxRcs)));
            GUILayout.Label(string.Format(DiagText.Get("<b>Clean Baseline:</b> Nose={0} m²  |  Broad={1} m²  |  Tail×{2:0.##}"), FormatRcs(p.CleanNoseRcs), FormatRcs(p.CleanBroadsideRcs), p.TailAspectMultiplier));
            string extTag = (p.SidewinderStealthExceptionActive && p.MountedExternalWeaponCount > 0)
                ? DiagText.Get(" <color=lime>(F-35B/C Sidewinder Stealth Compromise active)</color>")
                : string.Empty;
            GUILayout.Label(string.Format(DiagText.Get("<b>External Stores ({0} wpn, {1} pod/rack):</b> Nose={2} m²  |  Broad={3} m²{4}"), p.MountedExternalWeaponCount, p.MountedExternalContainerCount, FormatRcs(p.ExternalStoresNoseRcs), FormatRcs(p.ExternalStoresBroadsideRcs), extTag));
            GUILayout.Label(string.Format(DiagText.Get("<b>Visible Pylons ({0}):</b> Empty Floor Nose={1} m²  |  Broad={2} m²"), p.VisibleExternalPylonCount, FormatRcs(p.EmptyPylonFloorNoseRcs), FormatRcs(p.EmptyPylonFloorBroadsideRcs)));

            string bayStatus;
            if (p.InternalBaySystems.Length == 0)
            {
                bayStatus = DiagText.Get("<color=grey>No Internal Bays</color>");
            }
            else if (p.LastBayPhysicallyOpen)
            {
                bayStatus = string.Format(DiagText.Get("<color=red><b>OPEN / BLOOMING</b></color> (doors open, {0} internal wpns)"), p.InternalWeaponCount);
            }
            else if (p.LastBayOpen)
            {
                bayStatus = string.Format(DiagText.Get("<color=red><b>OPEN / BLOOMING</b></color> ({0:0.0}s hold, {1} internal wpns)"), p.LastBayHoldRemaining, p.InternalWeaponCount);
            }
            else
            {
                bayStatus = string.Format(DiagText.Get("<color=lime>CLOSED</color> ({0} bay(s), {1} internal wpns)"), p.InternalBaySystems.Length, p.InternalWeaponCount);
            }
            GUILayout.Label(string.Format(DiagText.Get("<b>Weapon Bays:</b> {0}"), bayStatus));

            DrawLastRadarHitBlock(p, isShip: false);

            if (p.DiagnosticStoreLines.Count > 0)
            {
                GUILayout.Label(DiagText.Get("<b>Mounted External Items:</b>"));
                int maxLines = Math.Min(10, p.DiagnosticStoreLines.Count);
                for (int i = 0; i < maxLines; i++)
                {
                    GUILayout.Label($"  • {p.DiagnosticStoreLines[i]}");
                }
                if (p.DiagnosticStoreLines.Count > maxLines)
                {
                    GUILayout.Label(string.Format(DiagText.Get("  <i>... +{0} more</i>"), p.DiagnosticStoreLines.Count - maxLines));
                }
            }
        }

        private static void DrawMissileTelemetry(UnitRcsProfile p)
        {
            string ruleSource = p.UsedCuratedBaseline ? DiagText.Get("Curated Table") : DiagText.Get("Default Rule");
            GUILayout.Label(string.Format(DiagText.Get("<b>Missile:</b> {0} (<color=silver>{1}</color>)"), p.DisplayName, p.IniName));
            GUILayout.Label(string.Format(DiagText.Get("<b>Propulsion:</b> {0} ({1})"), p.MissilePropulsion, ruleSource));
            GUILayout.Label(string.Format(DiagText.Get("<b>Vanilla INI RCS:</b> Min={0} m²  |  Max={1} m²"), FormatRcs(p.VanillaMinRcs), FormatRcs(p.VanillaMaxRcs)));

            string motorState = p.LastMissileBurning
                ? (p.LastMissileInBoost
                    ? string.Format(DiagText.Get("<color=red><b>BOOSTING</b></color> (Plume ×{0:0.##})"), p.LastMissilePlumeMult)
                    : string.Format(DiagText.Get("<color=orange><b>SUSTAINER</b></color> (Plume ×{0:0.##})"), p.LastMissilePlumeMult))
                : DiagText.Get("<color=lime>COASTING / UNPLUMED</color> (Plume ×1.00)");
            GUILayout.Label(string.Format(DiagText.Get("<b>Motor Plume:</b> {0}"), motorState));

            DrawLastRadarHitBlock(p, isShip: false);
        }

        private static void DrawVesselTelemetry(UnitRcsProfile p)
        {
            string tierColor = p.VesselTier == VesselStealthTier.Stealth
                ? DiagText.Get("<color=lime>STEALTH</color>")
                : (p.VesselTier == VesselStealthTier.ReducedLO ? DiagText.Get("<color=cyan>REDUCED-LO</color>") : DiagText.Get("<color=yellow>CONVENTIONAL</color>"));
            string ruleSource = p.UsedCuratedBaseline ? DiagText.Get("Curated Table") : DiagText.Get("Heuristic");

            GUILayout.Label(string.Format(DiagText.Get("<b>Vessel:</b> {0} (<color=silver>{1}</color>)"), p.DisplayName, p.IniName));
            GUILayout.Label(string.Format(DiagText.Get("<b>Tier:</b> {0} ({1})  |  <b>Displacement:</b> {2:0} t"), tierColor, ruleSource, p.VesselDisplacement));
            GUILayout.Label(string.Format(DiagText.Get("<b>Vanilla INI RCS:</b> Min={0} m²  |  Max={1} m²"), FormatRcs(p.VanillaMinRcs), FormatRcs(p.VanillaMaxRcs)));
            string bowTag = p.VesselBowFixApplied ? DiagText.Get(" <color=lime>(2:1 Workshop fix)</color>") : string.Empty;
            GUILayout.Label(string.Format(DiagText.Get("<b>Hull Envelope:</b> Bow={0} m²{1}  |  Stern×{2:0.##}  |  Broad={3} m²"), FormatRcs(p.VesselBowRcs), bowTag, p.VesselSternMult, FormatRcs(p.VesselBroadsideRcs)));

            string sinkTag = p.LastVesselSinking ? DiagText.Get(" <color=red><b>[SINKING]</b></color>") : string.Empty;
            string dmgColor = p.LastVesselDamageMult > 1.25f ? "red" : (p.LastVesselDamageMult > 1.02f ? "orange" : "lime");
            GUILayout.Label(
                string.Format(DiagText.Get("<b>Hull Integrity:</b> {0:0.#}%  |  <b>Fires:</b> {1} (sev {2:0.##}){3}"), p.LastVesselIntegrityPct, p.LastVesselFiresCount, p.LastVesselFireSeverity, sinkTag));
            GUILayout.Label(
                string.Format(DiagText.Get("<b>Damage/Fire Degradation:</b> <color={0}><b>×{1:0.##}</b></color> (Max ×{2:0.##})"), dmgColor, p.LastVesselDamageMult, p.VesselMaxDamageMult));

            DrawLastRadarHitBlock(p, isShip: true);
        }

        private static void DrawLastRadarHitBlock(UnitRcsProfile p, bool isShip)
        {
            if (p.LastEvalTime >= 0.0)
            {
                float vanillaRef = p.LastVanillaAspectRcs > 1e-6f ? p.LastVanillaAspectRcs : p.VanillaMaxRcs;
                float rangeMult = vanillaRef > 1e-6f
                    ? Mathf.Pow(Mathf.Max(1e-6f, p.LastFinalRcs) / vanillaRef, 0.25f)
                    : 1f;
                string aspectLabel = isShip
                    ? (p.LastAzimuthDeg > 60f ? DiagText.Get("Beam") : (p.LastHitWasRear ? DiagText.Get("Stern") : DiagText.Get("Bow")))
                    : (p.LastHitWasRear ? DiagText.Get("Tail") : DiagText.Get("Nose"));
                float hitAge = Mathf.Max(0f, (float)(GameTime.missionElapsedTime - p.LastEvalTime));
                string observerName = p.LastObserverUnit != null
                    ? (!p.LastObserverUnit.IsDestroyed ? p.LastObserverUnit.getUIDAndName() : DiagText.Get("Destroyed Unit"))
                    : null;
                string friendlyTag = p.LastHitWasFriendly ? DiagText.Get(" <color=yellow>[Friendly]</color>") : string.Empty;
                string observerPrefix = observerName != null ? $"{observerName}{friendlyTag}  |  " : string.Empty;

                string bandLabel = RcsBandMath.FormatBandLabel(p.LastRadarBand);
                string bandTag = p.LastBandUsedUpstream
                    ? string.Format(DiagText.Get("{0} ×{1:0.##} <color=yellow>(Upstream)</color>"), bandLabel, p.LastBandFactor)
                    : $"{bandLabel} ×{p.LastBandFactor:0.##}";
                GUILayout.Label(string.Format(DiagText.Get("<b>Last Radar Hit ({0}):</b> {1}{2:0.0}s ago"), p.LastEvalSource, observerPrefix, hitAge));
                if (isShip)
                {
                    GUILayout.Label(string.Format(DiagText.Get("<b>Horizontal Aspect:</b> {0} {1:0.#}°  |  <b>Band:</b> {2}"), aspectLabel, p.LastAzimuthDeg, bandTag));
                }
                else
                {
                    GUILayout.Label(string.Format(DiagText.Get("<b>Aspect:</b> {0} {1:0.#}°  |  Bank/El={2:0.#}°  |  <b>Band:</b> {3}"), aspectLabel, p.LastAzimuthDeg, p.LastBankOrElevDeg, bandTag));
                }
                GUILayout.Label(string.Format(DiagText.Get("<b>Final Echo RCS:</b> <color=cyan><b>{0} m²</b></color>  (vs Vanilla {1} m²: {2:0.##}× range)"), FormatRcs(p.LastFinalRcs), FormatRcs(vanillaRef), rangeMult));
            }
            else
            {
                GUILayout.Label(DiagText.Get("<color=grey>Awaiting first radar sweep on this unit...</color>"));
            }
        }

        private static string FormatRcs(float rcs)
        {
            if (rcs <= 0f)
                return "0";
            if (rcs < 0.001f)
                return rcs.ToString("0.######");
            if (rcs < 0.01f)
                return rcs.ToString("0.####");
            if (rcs < 10f)
                return rcs.ToString("0.###");
            return rcs.ToString("0.##");
        }

        private static void DrawConfigToggles()
        {
            GUILayout.Label(DiagText.Get("<color=cyan><b>=== LIVE SETTINGS & BRIDGES ===</b></color>"));

            string egStatus;
            if (!EgBridge.IsActive)
                egStatus = DiagText.Get("<color=grey>Not Loaded</color>");
            else if (!string.IsNullOrEmpty(EgBridge.LastError))
                egStatus = string.Format(DiagText.Get("<color=red>ERROR: {0}</color>"), EgBridge.LastError);
            else if (EgBridge.IsHooked)
                egStatus = string.Format(DiagText.Get("<color=lime>ACTIVE (Hooked, {0} hits)</color>"), EgBridge.MakeEchoHits);
            else
                egStatus = DiagText.Get("<color=yellow>Detected (Pending)</color>");

            GUILayout.Label(string.Format(DiagText.Get("<b>ExtendedGuidance Bridge:</b> {0}"), egStatus));

            bool changed = false;
            changed |= DrawToggle(DynamicRcsConfig.EnableMod, DiagText.Get("Enable RCS (restart to remove hooks)"));
            bool baselineChanged = DrawToggle(DynamicRcsConfig.EnableCuratedCleanBaselines, DiagText.Get("Curated Clean Airframe Baselines"));
            if (baselineChanged)
            {
                DynamicRcsManager.RecomputeAllProfiles();
                changed = true;
            }
            changed |= DrawToggle(DynamicRcsConfig.EnableExternalStoresRcs, DiagText.Get("External Stores RCS"));
            changed |= DrawToggle(DynamicRcsConfig.EnablePylonFloorRcs, DiagText.Get("Residual Empty Pylon Floor"));
            bool sidewinderChanged = DrawToggle(DynamicRcsConfig.F35WingtipSidewinderStealthException, DiagText.Get("F-35B/C Sidewinder-Only Stealth Compromise"));
            if (sidewinderChanged)
            {
                DynamicRcsManager.RecomputeAllProfiles();
                changed = true;
            }
            changed |= DrawToggle(DynamicRcsConfig.EnableBayDoorBloom, DiagText.Get("Internal Bay-Door Bloom (5s min)"));
            changed |= DrawToggle(DynamicRcsConfig.Enable3DAspectAndBankGlint, DiagText.Get("3D Wing-Bank Glint & Tail Exhaust"));
            changed |= DrawToggle(DynamicRcsConfig.EnableFcrAspectRealism, DiagText.Get("FCR & AESA Launch Aspect Realism"));
            changed |= DrawToggle(DynamicRcsConfig.EnableFrequencyBandRcs, DiagText.Get("Radar Frequency-Band RCS (VHF/UHF/L vs X)"));
            changed |= DrawToggle(DynamicRcsConfig.EnableMissilePlumeRcs, DiagText.Get("Missile Rocket Motor Plume RCS"));
            bool vesselAspectChanged = DrawToggle(DynamicRcsConfig.EnableVesselAspectRealism, DiagText.Get("Surface Ship Horizontal Aspect & Bow Fix"));
            if (vesselAspectChanged)
            {
                DynamicRcsManager.RecomputeAllProfiles();
                changed = true;
            }
            changed |= DrawToggle(DynamicRcsConfig.EnableVesselDamageAndFireRcs, DiagText.Get("Surface Ship Battle Damage & Fire Degradation"));
            changed |= DrawToggle(DynamicRcsConfig.EnableExtendedGuidanceBridge, DiagText.Get("ExtendedGuidance Seeker Bridge"));
            changed |= DrawToggle(DynamicRcsConfig.DebugLogging, DiagText.Get("Verbose Debug Logging"));

            if (changed)
            {
                DynamicRcsConfig.Save();
            }
        }

        private static bool DrawToggle(BepInEx.Configuration.ConfigEntry<bool> entry, string label)
        {
            if (entry == null)
                return false;

            bool next = GUILayout.Toggle(entry.Value, " " + label);
            if (next != entry.Value)
            {
                entry.Value = next;
                return true;
            }
            return false;
        }
    }
}
