#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.CEC
{
    /// <summary>
    /// Interactive real-time diagnostic overlay and developer debug functions integrated
    /// with Sea Power's F10 Developer Menu (<see cref="SeaPower.DM"/>).
    /// </summary>
    public class CecDebugOverlay : MonoBehaviour
    {
        public static CecDebugOverlay Instance { get; private set; }

        public static bool IsOpen = false;
        private static bool _showEquipment;
        private static bool _showGameConfiguration;

        private const int OverlayWindowId = OverlayWindowIds.CecDebug;
        private const float PreferredWidth = 540f;
        private const float PreferredHeight = 620f;

        private static Rect _windowRect = new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight);
        private static Vector2 _scrollPos = Vector2.zero;
        private static bool _positioned;
        private static int _bringToFrontFrames;
        private static float _lastOverlayErrorLogTime = -10f;
        private static bool _showExternalWarnings = true;
        private static string _lastReloadStatus = string.Empty;

        private static Type _attackingStateType;
        private static System.Reflection.FieldInfo _attackingTargetItemField;
        private static System.Reflection.PropertyInfo _attackingAmmoProp;
        private static System.Reflection.PropertyInfo _attackingAmmoNameProp;

        private static ObjectBase _lastHoveredShooter;
        private static ObjectBase _lastHoveredTarget;
        private static Ammunition _lastHoveredAmmo;

        internal static void RecordAttackHover(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            _lastHoveredShooter = shooter;
            _lastHoveredTarget = target;
            _lastHoveredAmmo = ammo;
        }

        private static object GetActiveAttackingState()
        {
            object cur = Globals._mainGameViewModel?.StateManager?.CurrentState?.Value;
            if (cur == null)
                return null;

            Type curType = cur.GetType();
            if (_attackingStateType == null)
            {
                if (curType.Name != "AttackingState")
                    return null;
                _attackingStateType = curType;
                _attackingTargetItemField = AccessTools.Field(curType, "_targetItem");
                _attackingAmmoProp = AccessTools.Property(curType, "Ammo");
                _attackingAmmoNameProp = AccessTools.Property(curType, "Ammunition");
            }

            return curType == _attackingStateType ? cur : null;
        }

        internal static void EnsureHostExists()
        {
            if (Instance != null)
                return;

            var go = new GameObject("CecDebugHost")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<CecDebugOverlay>();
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
                        minWidth: 380f,
                        minHeight: 280f);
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
                // Ensure Sea Power's F10 Developer Menu hotkey is enabled
                DM._allowDMHotkey = true;
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] Could not set DM._allowDMHotkey: {ex.Message}");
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
            // Keep F10 hotkey enabled in developer mode
            if (!DM._allowDMHotkey)
            {
                DM._allowDMHotkey = true;
            }

            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if ((alt || ctrl) && Input.GetKeyDown(KeyCode.F10))
            {
                ToggleOpen();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen || SpearOverlayUi.ShouldHideDebugOverlay())
            {
                SpearOverlayUi.UnregisterWindow(OverlayWindowId);
                return;
            }

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);
            _windowRect = GUI.Window(OverlayWindowId, _windowRect, DrawWindowStatic, DiagText.Get("CEC Datalink & Engagement Diagnostics (Alt+F10 / Ctrl+F10)"));
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);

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
                GUILayout.BeginArea(new Rect(10f, 25f, _windowRect.width - 20f, _windowRect.height - 35f));
                areaStarted = true;
                _scrollPos = GUILayout.BeginScrollView(_scrollPos);
                scrollStarted = true;

                if (CecPlugin.PatchErrors.Count > 0)
                {
                    GUILayout.Label(DiagText.Get("<color=red><b>=== HARMONY PATCH ERRORS ===</b></color>"));
                    for (int i = 0; i < CecPlugin.PatchErrors.Count; i++)
                    {
                        GUILayout.Label($"<color=orange>• {CecPlugin.PatchErrors[i]}</color>");
                    }
                    GUILayout.Space(8f);
                }

                DrawExternalProfilesStatus();

                ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                    ? Singleton<RenderPosition>.Instance.getSelectedObject()
                    : null;

                // 1. Shooter Platform Telemetry
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== SHOOTER (SELECTED PLATFORM) ===</b></color>"));
                if (selected != null)
                {
                    string iniName = selected._obp?._objectIniName ?? DiagText.Get("Unknown");
                    var profile = CecCapability.GetPlatformProfile(selected);
                    var profileSource = CecCapability.GetPlatformProfileSource(selected);
                    var network = CecCapability.GetPlatformNetwork(selected);

                    GUILayout.Label(string.Format(DiagText.Get("<b>Unit:</b> {0} ({1})"), selected.FullIDData(), iniName));
                    var status = ObserveEquipment(selected);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(string.Format(DiagText.Get("<b>Configured</b>\n{0}\n{1}\n{2}"), FormatProfileSource(profileSource), FormatTier(profile.CecTier), FormatDatalinks(profile.Datalinks)), GUILayout.Width(240f));
                    GUILayout.Label(string.Format(DiagText.Get("<b>Observed</b>\n{0}\nNative link health unknown"), status.Summary()), GUILayout.Width(240f));
                    GUILayout.EndHorizontal();
                    GUILayout.Label(string.Format(DiagText.Get("<b>Network:</b> {0}  |  <b>Gateway:</b> {1}"), network, (profile.IsGateway ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("No"))));
                    DrawModuleSimulation(selected);
                    DrawGameConfiguration(selected);
                    if (status.Known > 0)
                    {
                        if (GUILayout.Button(_showEquipment ? DiagText.Get("Hide sensor details") : DiagText.Get("Show sensor details")))
                            _showEquipment = !_showEquipment;
                        if (_showEquipment) DrawEquipment(selected);
                    }
                    
                    // Radars list
                    DrawRadarSummary(selected);
                }
                else
                {
                    GUILayout.Label(DiagText.Get("<color=grey>No platform currently selected.</color>"));
                }

                GUILayout.Space(10f);

                // 2. Aimed / Hovered Target Telemetry
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== TARGET EVALUATION ===</b></color>"));
                ObjectBase target = GetAimedOrHoveredTarget(selected, out bool isFallbackContact);
                if (selected != null && target != null)
                {
                    float distNm = CecCapability.HorizontalDistance(selected.transform.position, target.transform.position) * 0.036285132f;
                    float altFt = target.transform.position.y * 220.47266f;
                    float mastY = CecCapability.DatalinkMastHeight(selected, requireRadarOn: false);
                    float horizonNm = RadarCalculator.getRadarHorizon(Mathf.Max(mastY, CecCapability.MinDatalinkMastUnity), target.VisibleAltitude, visual: false, 0f) * 0.036285132f;
                    
                    bool spottedLocally = selected._spottedObjects != null && selected._spottedObjects.Contains(target);
                    bool localSight = CecCapability.HasLocalRadarSight(selected, target);

                    GUILayout.Label(string.Format(DiagText.Get("<b>Target:</b> {0}{1}"), target.FullIDData(), (isFallbackContact ? DiagText.Get(" <color=grey>(Fallback: Nearest Air Contact)</color>") : "")));
                    GUILayout.Label(string.Format(DiagText.Get("<b>Distance:</b> {0:F1} nmi  |  <b>Alt:</b> {1:F0} ft"), distNm, altFt));
                    GUILayout.Label(mastY < 0f ? DiagText.Get("<b>Radar Horizon:</b> Unknown (no mast data)")
                        : string.Format(DiagText.Get("<b>Radar Horizon:</b> {0:F1} nmi (Fallback estimate, mast {1:F0} ft)"), horizonNm, Mathf.Max(mastY, CecCapability.MinDatalinkMastUnity) * 220.47266f));
                    GUILayout.Label(string.Format(DiagText.Get("<b>Organic Spot:</b> {0}"), (spottedLocally ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=yellow>NO (Consort Sighted)</color>"))));
                    GUILayout.Label(string.Format(DiagText.Get("<b>Local Radar Sight:</b> {0}"), (localSight ? DiagText.Get("<color=lime>TRUE</color>") : DiagText.Get("<color=yellow>FALSE (Cooperative Track Required)</color>"))));

                    GUILayout.Space(5f);

                    // 3. Best Cooperative Consort
                    GUILayout.Label(DiagText.Get("<color=cyan><b>=== COOPERATIVE CONSORT ===</b></color>"));
                    ObjectBase consort = CecCapability.FindBestTrackingCooperator(selected, target, enforceReach: false);
                    if (consort != null)
                    {
                        var consortProf = CecCapability.GetPlatformProfile(consort);
                        var consortSource = CecCapability.GetPlatformProfileSource(consort);
                        var interaction = CecCapability.ResolveRoute(selected, consort, out _, out _, out _, out var relay);
                        float linkDist = CecCapability.HorizontalDistance(selected.transform.position, consort.transform.position);
                        float consortDistNm = linkDist * 0.036285132f;
                        bool inReach = CecConfig.RealisticDatalinkHorizon ? interaction != InteractionTier.Incompatible
                            : CecCapability.ArePlatformsInDatalinkReach(selected, consort, linkDist);
                        float maxReachNm = CecCapability.GetDatalinkMaxReachNm(selected, consort);
                        string maxReachStr = CecEquipmentStatus.ReachLabel(maxReachNm);
                        if (inReach && relay != null)
                            GUILayout.Label(string.Format(DiagText.Get("Relayed via {0} (OTH)"), relay.DisplayNameShort));

                        GUILayout.Label(string.Format(DiagText.Get("<b>Consort:</b> {0} ({1})"), consort.FullIDData(), consort._obp?._objectIniName));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Consort Source:</b> {0}"), FormatProfileSource(consortSource)));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Consort Tier:</b> {0}  |  <b>Link:</b> {1}"), FormatTier(consortProf.CecTier), FormatDatalinks(consortProf.Datalinks)));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Consort Range:</b> {0:F1} nmi (Max: {1})  |  <b>Horizon Reach:</b> {2}"), consortDistNm, maxReachStr, (inReach ? DiagText.Get("<color=lime>IN REACH</color>") : DiagText.Get("<color=red>OUT OF REACH</color>"))));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Interaction:</b> <color=lime>{0}</color>"), interaction));
                    }
                    else
                    {
                        GUILayout.Label(DiagText.Get("<color=red>No cooperative consort currently tracking this target.</color>"));
                    }

                    GUILayout.Space(5f);

                    // 4. Weapon & Telemetry Tag
                    GUILayout.Label(DiagText.Get("<color=cyan><b>=== WEAPON GATING & HOVER TELEMETRY ===</b></color>"));
                    Ammunition ammo = GetCurrentAmmunition(selected);
                    if (ammo?._ap != null)
                    {
                        var missileProf = CecCapability.GetMissileProfile(ammo._ap);
                        var missileSource = CecCapability.GetMissileProfileSource(ammo._ap);
                        bool canLaunchRemote = CecCapability.CanPerformLaunchOnRemote(selected, ammo._ap, target);
                        string hoverTag = CecCapability.GetHoverTelemetryTag(selected, ammo._ap, target);

                        GUILayout.Label(string.Format(DiagText.Get("<b>Ammo:</b> {0} ({1})  |  <b>Source:</b> {2}"), ammo._ap._ammunitionFileName, missileProf.GuidanceFamily, FormatProfileSource(missileSource)));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Launch on Remote:</b> {0}"), (canLaunchRemote ? DiagText.Get("<color=lime>ALLOWED</color>") : DiagText.Get("<color=red>BLOCKED</color>"))));
                        GUILayout.Label(string.Format(DiagText.Get("<b>Tooltip Tag:</b> {0}"), CleanTagForDisplay(hoverTag)));
                    }
                    else
                    {
                        GUILayout.Label(DiagText.Get("<color=grey>No attack ammunition currently selected.</color>"));
                    }

                    DrawWeaponStateSummary(selected, target, ammo);
                }
                else
                {
                    GUILayout.Label(DiagText.Get("<color=grey>Hover or select a contact in AttackingState to evaluate telemetry.</color>"));
                    if (selected != null && FindDiagnosticWeaponSystem(selected, null, null) != null)
                    {
                        DrawWeaponStateSummary(selected, null, GetCurrentAmmunition(selected));
                    }
                }

                if (selected != null)
                {
                    GUILayout.Space(5f);
                    Ammunition diagAmmo = GetBestAawAmmoForDiagnostics(selected, target);
                    DrawAutoEngageDiagnostics(selected, target, diagAmmo);
                }

                GUILayout.Space(15f);

                // 5. Interactive Action Buttons
                GUILayout.Label(DiagText.Get("<color=cyan><b>=== ACTIONS ===</b></color>"));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(DiagText.Get("Log Snapshot to F10 Event Log")))
                {
                    SendSnapshotToDmLog(selected, target);
                }
                if (selected != null && GUILayout.Button(DiagText.Get("Toggle Ship EMCON")))
                {
                    ToggleShipEmcon(selected);
                }
                GUILayout.EndHorizontal();
                if (GUILayout.Button(DiagText.Get("Reload External Profiles")))
                {
                    ReloadExternalProfilesFromUi();
                }
                if (!string.IsNullOrEmpty(_lastReloadStatus))
                {
                    GUILayout.Label($"<color=grey>{_lastReloadStatus}</color>");
                }
            }
            catch (Exception ex)
            {
                if (areaStarted)
                {
                    GUILayout.Label(string.Format(DiagText.Get("<color=red><b>Overlay Error:</b> {0}: {1}</color>"), ex.GetType().Name, ex.Message));
                }
                float now = Time.realtimeSinceStartup;
                if (now - _lastOverlayErrorLogTime >= 5f)
                {
                    _lastOverlayErrorLogTime = now;
                    CecPlugin.Log?.LogWarning($"[CEC] Overlay DrawWindow error: {ex}");
                }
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

        private static void DrawModuleSimulation(ObjectBase unit)
        {
            var state = CecModuleSimulation.GetState(unit);
            if (!state.Known)
            {
                GUILayout.Label(CecConfig.SimulateRadarDamage
                    ? DiagText.Get("<b>SPEAR simulation</b> · Air-search availability Unknown (unchanged)")
                    : DiagText.Get("<b>SPEAR simulation</b> · Disabled"));
                return;
            }
            var tier = CecCapability.GetPlatformProfile(unit).CecTier;
            var role = state.Role(tier);
            string label = role == CecRole.ReceiveOnly ? DiagText.Get("Receive-Only") : role.ToString();
            GUILayout.Label(string.Format(DiagText.Get("<b>SPEAR simulation</b> · Air-search availability {0:P1} ({1}/{2})"), state.Factor, state.Intact, state.Total));
            GUILayout.Label(string.Format(DiagText.Get("Configured {0} → Effective {1}"), tier, label));
            if (role != CecRole.Offline)
                GUILayout.Label(string.Format(DiagText.Get("Peer resistance / range ×{0:0.###} · Track refresh +{1}s"), state.Factor, state.Delay));
        }

        // Use the game's merged records, including Workshop overrides. These are
        // configuration values only. Never infer a connection from inherited system state.
        private static void DrawGameConfiguration(ObjectBase platform)
        {
            var data = platform._obp;
            var systems = data?._combatSystems;
            GUILayout.Label(CecEquipmentStatus.GameSummary(systems?.Count, data?._datalinkTier));
            if (systems == null || systems.Count == 0) return;

            if (GUILayout.Button(_showGameConfiguration ? DiagText.Get("Hide game configuration") : DiagText.Get("Show game configuration")))
                _showGameConfiguration = !_showGameConfiguration;
            if (!_showGameConfiguration) return;

            GUILayout.Label(DiagText.Get("Game tiers and SPEAR tiers use different scales. These entries describe configuration only."));
            for (int i = 0; i < systems.Count; i++)
            {
                var system = systems[i];
                string key = system?._systemName;
                string label = string.IsNullOrEmpty(key) ? DiagText.Get("Unnamed") : key.Replace('<', '‹').Replace('>', '›');
                var record = string.IsNullOrEmpty(key) ? null : SystemLibraries.CombatSystems.Get(key);
                if (record == null)
                {
                    GUILayout.Label(string.Format(DiagText.Get("#{0}   {1}   |   Record unknown"), i + 1, label));
                    continue;
                }

                string tier = record.IsAuthored("DatalinkTier") && record.DatalinkTier >= 0
                    ? record.DatalinkTier.ToString() : DiagText.Get("Not specified");
                string source = record.IsAuthored("DatalinkSource")
                    ? (record.DatalinkSource ? DiagText.Get("Yes") : DiagText.Get("No")) : DiagText.Get("Default (not specified)");
                GUILayout.Label(string.Format(DiagText.Get("#{0}   {1}   |   Game tier: {2}   |   Source flag: {3}"), i + 1, label, tier, source));
            }
        }

        private static CecEquipmentStatus ObserveEquipment(ObjectBase platform)
        {
            var status = new CecEquipmentStatus();
            var sensors = platform._obp?._sensorSystems;
            if (sensors == null) return status;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor == null) { status.Unknown++; continue; }
                status.Add(CecEquipmentStatus.Classify(sensor.IsOn.Value, sensor.Inoperable.Value, sensor.IsDestroyed));
            }
            return status;
        }

        private static void DrawEquipment(ObjectBase platform)
        {
            var sensors = platform._obp?._sensorSystems;
            if (sensors == null) return;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor == null) { GUILayout.Label(string.Format(DiagText.Get("#{0}   Unknown"), i + 1)); continue; }
                var state = CecEquipmentStatus.Classify(sensor.IsOn.Value, sensor.Inoperable.Value, sensor.IsDestroyed);
                string name = string.IsNullOrEmpty(sensor._systemName) ? DiagText.Get("Unnamed") : sensor._systemName.Replace('<', '‹').Replace('>', '›');
                GUILayout.Label($"#{i + 1}   {name}   |   {state}");
            }
        }

        private static void DrawRadarSummary(ObjectBase platform)
        {
            var obp = platform?._obp;
            if (obp == null) return;

            int airOn = 0;
            if (obp._airSearchRadars != null)
            {
                for (int i = 0; i < obp._airSearchRadars.Count; i++)
                {
                    var r = obp._airSearchRadars[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) airOn++;
                }
            }

            int surfOn = 0;
            if (obp._surfaceSearchRadars != null)
            {
                for (int i = 0; i < obp._surfaceSearchRadars.Count; i++)
                {
                    var r = obp._surfaceSearchRadars[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) surfOn++;
                }
            }

            int fcrTotal = 0, fcrOn = 0;
            if (obp._sensorSystems != null)
            {
                for (int i = 0; i < obp._sensorSystems.Count; i++)
                {
                    if (obp._sensorSystems[i] is SensorSystemRadar r)
                    {
                        if (r._type == SensorSystemRadar.RadarType.Targeting || CecCapability.IsPureCwDishIlluminator(r._systemName))
                        {
                            fcrTotal++;
                            if (r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) fcrOn++;
                        }
                    }
                }
            }

            string airState = CecEquipmentStatus.ActivityLabel(obp._airSearchRadars?.Count, airOn);
            string surfaceState = CecEquipmentStatus.ActivityLabel(obp._surfaceSearchRadars?.Count, surfOn);
            string fcrState = CecEquipmentStatus.ActivityLabel(obp._sensorSystems == null ? (int?)null : fcrTotal, fcrOn);
            GUILayout.Label(string.Format(DiagText.Get("<b>Air Search:</b> {0}  |  <b>Surface:</b> {1}  |  <b>FCR:</b> {2}"), airState, surfaceState, fcrState));

            if (obp._sensorSystems != null && obp._sensorSystems.Count > 0)
            {
                int builtInRadars = 0;
                int externalRadars = 0;
                int defaultRadars = 0;
                StringBuilder notable = null;
                HashSet<string> seenNames = null;

                for (int i = 0; i < obp._sensorSystems.Count; i++)
                {
                    if (!(obp._sensorSystems[i] is SensorSystemRadar r) || string.IsNullOrEmpty(r._systemName))
                        continue;

                    if (seenNames == null)
                        seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!seenNames.Add(r._systemName))
                        continue;

                    ProfileSourceInfo src = CecCapability.GetRadarProfileSource(r);
                    switch (src.Kind)
                    {
                        case ProfileSourceKind.External:
                            externalRadars++;
                            if (notable == null) notable = new StringBuilder();
                            if (notable.Length > 0) notable.Append(", ");
                            notable.Append($"{r._systemName} [{src.DisplayTag}]");
                            break;
                        case ProfileSourceKind.BuiltIn:
                            builtInRadars++;
                            break;
                        default:
                            defaultRadars++;
                            break;
                    }
                }

                if (builtInRadars + externalRadars + defaultRadars > 0)
                {
                    string summary = string.Format(DiagText.Get("<b>Radar Profiles:</b> {0} Built-in"), builtInRadars);
                    if (externalRadars > 0)
                        summary += string.Format(DiagText.Get("  |  <color=#4FC3F7>{0} External</color>"), externalRadars);
                    if (defaultRadars > 0)
                        summary += string.Format(DiagText.Get("  |  <color=orange>{0} Fallback (Default Tier 3)</color>"), defaultRadars);
                    GUILayout.Label(summary);

                    if (notable != null && notable.Length > 0)
                    {
                        GUILayout.Label(string.Format(DiagText.Get("<color=#4FC3F7><b>External Radars:</b> {0}</color>"), notable));
                    }
                }
            }

            DrawMissileSummary(platform);
        }

        private static void DrawMissileSummary(ObjectBase platform)
        {
            var weaponSystems = platform?._obp?._weaponSystems;
            if (weaponSystems == null || weaponSystems.Count == 0) return;

            int builtInMissiles = 0;
            int externalMissiles = 0;
            int defaultMissiles = 0;
            StringBuilder notable = null;
            HashSet<string> seenIds = null;

            void InspectAmmo(AmmunitionParameters ap)
            {
                if (ap == null || ap._type != Ammunition.Type.Missile || string.IsNullOrEmpty(ap._ammunitionFileName))
                    return;

                if (seenIds == null)
                    seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!seenIds.Add(ap._ammunitionFileName))
                    return;

                ProfileSourceInfo src = CecCapability.GetMissileProfileSource(ap);
                switch (src.Kind)
                {
                    case ProfileSourceKind.External:
                        externalMissiles++;
                        if (notable == null) notable = new StringBuilder();
                        if (notable.Length > 0) notable.Append(", ");
                        notable.Append(ap._ammunitionFileName);
                        break;
                    case ProfileSourceKind.BuiltIn:
                        builtInMissiles++;
                        break;
                    default:
                        defaultMissiles++;
                        break;
                }
            }

            for (int i = 0; i < weaponSystems.Count; i++)
            {
                var ws = weaponSystems[i];
                if (ws == null) continue;
                InspectAmmo(ws._ammoForEngage?._ap);
                InspectAmmo(ws._ammunitionOnWeapon?._ap);

                var magList = ws._vwp?._associatedMagazine?._ammunitionList;
                if (magList != null)
                {
                    for (int j = 0; j < magList.Count; j++)
                        InspectAmmo(magList[j]?._ap);
                }

                if (ws is WeaponSystemHardpoint hp && hp._weapons != null)
                {
                    for (int j = 0; j < hp._weapons.Count; j++)
                        InspectAmmo(hp._weapons[j]?._ap);
                }
            }

            if (builtInMissiles + externalMissiles + defaultMissiles > 0)
            {
                string summary = string.Format(DiagText.Get("<b>Missile Profiles:</b> {0} Built-in"), builtInMissiles);
                if (externalMissiles > 0)
                    summary += string.Format(DiagText.Get("  |  <color=#4FC3F7>{0} External</color>"), externalMissiles);
                if (defaultMissiles > 0)
                    summary += string.Format(DiagText.Get("  |  <color=orange>{0} Fallback (Default Tier 3)</color>"), defaultMissiles);
                GUILayout.Label(summary);

                if (notable != null && notable.Length > 0)
                {
                    GUILayout.Label(string.Format(DiagText.Get("<color=#4FC3F7><b>External Missiles:</b> {0}</color>"), notable));
                }
            }
        }

        private static void DrawExternalProfilesStatus()
        {
            ExternalProfileLoadSummary summary = CecExternalProfileLoader.GetSummary();
            string overridesStr = summary.AllowExternalOverrides ? DiagText.Get("<color=yellow>Allowed</color>") : DiagText.Get("<color=lime>Protected</color>");

            if (!summary.Enabled)
            {
                GUILayout.Label(DiagText.Get("<color=grey><b>External Profiles:</b> Disabled (EnableExternalProfiles=false)</color>"));
                GUILayout.Space(4f);
                return;
            }

            int totalExt = summary.PlatformCount + summary.RadarCount + summary.MissileCount;
            string statusLine = !summary.Loaded
                ? DiagText.Get("<color=yellow>Pending FileManager init</color>")
                : (totalExt > 0
                    ? string.Format(DiagText.Get("<color=#4FC3F7>{0}P / {1}R / {2}M</color> ({3} file(s), {4} mod(s))"), summary.PlatformCount, summary.RadarCount, summary.MissileCount, summary.LoadedFileCount, summary.LoadedModCount)
                    : string.Format(DiagText.Get("<color=grey>0 loaded ({0} mod(s) scanned)</color>"), summary.ScannedModCount));

            GUILayout.Label(string.Format(DiagText.Get("<b>External Profiles:</b> {0}  |  <b>Built-ins:</b> {1}"), statusLine, overridesStr));

            if (summary.Warnings.Count > 0)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format(DiagText.Get("<color=orange><b>External Load Warnings ({0}):</b></color>"), summary.Warnings.Count));
                if (GUILayout.Button(_showExternalWarnings ? DiagText.Get("Hide") : DiagText.Get("Show"), GUILayout.Width(55f)))
                {
                    _showExternalWarnings = !_showExternalWarnings;
                }
                GUILayout.EndHorizontal();

                if (_showExternalWarnings)
                {
                    int maxDisplay = Math.Min(summary.Warnings.Count, 12);
                    for (int i = 0; i < maxDisplay; i++)
                    {
                        GUILayout.Label($"<color=orange>• {summary.Warnings[i]}</color>");
                    }
                    if (summary.Warnings.Count > maxDisplay)
                    {
                        GUILayout.Label(string.Format(DiagText.Get("<color=grey>... and {0} more (see BepInEx/LogOutput.log)</color>"), summary.Warnings.Count - maxDisplay));
                    }
                }
            }

            GUILayout.Space(6f);
        }

        private static void ReloadExternalProfilesFromUi()
        {
            try
            {
                ExternalProfileLoadSummary s = CecExternalProfileLoader.Reload(reloadConfig: true);
                string msg = s.Enabled
                    ? $"Reloaded external profiles: {s.PlatformCount}P / {s.RadarCount}R / {s.MissileCount}M from {s.LoadedFileCount} file(s), {s.Warnings.Count} warning(s) (AllowExternalOverrides={s.AllowExternalOverrides})."
                    : "Reloaded config: External profiles are disabled (EnableExternalProfiles=false).";
                _lastReloadStatus = s.Enabled
                    ? string.Format(DiagText.Get("Reloaded external profiles: {0}P / {1}R / {2}M from {3} file(s), {4} warning(s) (AllowExternalOverrides={5})."), s.PlatformCount, s.RadarCount, s.MissileCount, s.LoadedFileCount, s.Warnings.Count, s.AllowExternalOverrides)
                    : DiagText.Get("Reloaded config: External profiles are disabled (EnableExternalProfiles=false).");
                LogToDm($"[CEC] {msg}", s.Warnings.Count > 0 ? "yellow" : "cyan");
            }
            catch (Exception ex)
            {
                _lastReloadStatus = string.Format(DiagText.Get("Reload failed: {0}"), ex.Message);
                LogToDm($"[CEC] Reload External Profiles failed: {ex.Message}", "red");
                CecPlugin.Log?.LogWarning($"[CEC] ReloadExternalProfilesFromUi error: {ex}");
            }
        }

        private static string FormatProfileSource(ProfileSourceInfo source)
        {
            switch (source.Kind)
            {
                case ProfileSourceKind.BuiltIn:
                    return DiagText.Get("<color=lime>Built-in</color>");
                case ProfileSourceKind.External:
                    return $"<color=#4FC3F7>{source.DisplayTag}</color>";
                default:
                    return DiagText.Get("<color=orange>Fallback (Default Tier 3)</color>");
            }
        }

        private static void ToggleShipEmcon(ObjectBase platform)
        {
            try
            {
                bool newEmcon = !platform.Emcon.Value;
                platform.setEMCON(newEmcon, message: true);
                LogToDm($"[CEC] Toggled EMCON for {platform.FullIDData()} -> {(newEmcon ? "ACTIVE (Radars Off)" : "INACTIVE (Radars On)")}", "yellow");
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] ToggleShipEmcon error: {ex.Message}");
            }
        }

        private static ObjectBase GetAimedOrHoveredTarget(ObjectBase selected, out bool isFallbackContact)
        {
            isFallbackContact = false;
            try
            {
                object att = GetActiveAttackingState();
                if (att != null)
                {
                    object targetItem = _attackingTargetItemField?.GetValue(att);
                    if (targetItem is SeapowerUI.MapUnitViewModel muvm
                        && muvm.Unit?.BaseObject != null
                        && !muvm.Unit.BaseObject.IsDestroyed)
                    {
                        return muvm.Unit.BaseObject;
                    }

                    if (_lastHoveredShooter == selected
                        && _lastHoveredTarget != null
                        && !_lastHoveredTarget.IsDestroyed)
                    {
                        return _lastHoveredTarget;
                    }
                }
            }
            catch {}

            var tasks = selected?._currentEngageTasks;
            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    ObjectBase t = tasks[i]?._targetObject;
                    if (t != null && !t.IsDestroyed)
                        return t;
                }
            }

            var weaponSystems = selected?._obp?._weaponSystems;
            if (weaponSystems != null)
            {
                for (int i = 0; i < weaponSystems.Count; i++)
                {
                    WeaponSystem ws = weaponSystems[i];
                    if (ws != null && ws._executingEngageTask && ws._targetObject != null && !ws._targetObject.IsDestroyed)
                        return ws._targetObject;
                }
            }

            if (selected?._ai?._objectToAttack != null && !selected._ai._objectToAttack.IsDestroyed)
                return selected._ai._objectToAttack;

            var localVehicles = selected?._taskforce?.PlottingTable?.LocalVehicles;
            if (localVehicles != null)
            {
                ObjectBase bestHostile = null;
                float bestHostileDistSq = float.MaxValue;
                ObjectBase bestAny = null;
                float bestAnyDistSq = float.MaxValue;
                Vector3 shooterPos = selected.transform.position;

                foreach (var kvp in localVehicles)
                {
                    ObjectBase obj = kvp.Key;
                    Vehicle veh = kvp.Value;
                    if (obj == null || !obj || obj.transform == null || obj.IsDestroyed || !obj.isAirTarget() || obj._taskforce == selected._taskforce)
                        continue;

                    float distSq = (obj.transform.position - shooterPos).sqrMagnitude;
                    if (veh != null && veh.CurrentRelationship() == RelationsState.Hostile)
                    {
                        if (distSq < bestHostileDistSq)
                        {
                            bestHostileDistSq = distSq;
                            bestHostile = obj;
                        }
                    }
                    else if (distSq < bestAnyDistSq)
                    {
                        bestAnyDistSq = distSq;
                        bestAny = obj;
                    }
                }

                ObjectBase fallback = bestHostile ?? bestAny;
                if (fallback != null)
                {
                    isFallbackContact = true;
                    return fallback;
                }
            }

            return null;
        }

        private static Ammunition GetBestAawAmmoForDiagnostics(ObjectBase shooter, ObjectBase target)
        {
            Ammunition current = GetCurrentAmmunition(shooter);
            if (current?._ap != null)
                return current;

            if (shooter?.AmmunitionAmountDictionary == null || target == null || !target.isAirTarget())
                return null;

            float targetAlt = target.AltitudeOverClutter;
            Ammunition best = null;
            float bestRange = -1f;

            foreach (var kvp in shooter.AmmunitionAmountDictionary)
            {
                if (kvp.Value < 1)
                    continue;

                Ammunition ammo = shooter.getAmmunitionByName(kvp.Key);
                AmmunitionParameters ap = ammo?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;
                if (ap._targetType != Ammunition.Target.AAW && ap._secondaryTargetType != Ammunition.Target.AAW)
                    continue;
                if (!ap._autoAttackOutsideAltitudes && targetAlt < ap._attackAltitudesInUnity.x)
                    continue;

                if (ap._launchRangesInUnity.y > bestRange)
                {
                    bestRange = ap._launchRangesInUnity.y;
                    best = ammo;
                }
            }

            return best;
        }

        private static string FormatRangeNm(float unityRange)
        {
            if (float.IsNaN(unityRange) || float.IsInfinity(unityRange) || unityRange >= 1e6f)
                return "Inf";
            if (unityRange < 0f)
                return $"{unityRange * 0.036285132f:F1}";
            return $"{unityRange * 0.036285132f:F1}";
        }

        private static bool IsTargetBeingProcessed(AI ai, ObjectBase target)
        {
            if (ai?._objectsBeingProcessed == null || target == null)
                return false;

            for (int i = 0; i < ai._objectsBeingProcessed.Count; i++)
            {
                if (ai._objectsBeingProcessed[i].obj == target)
                    return true;
            }
            return false;
        }

        private static void DrawAutoEngageDiagnostics(ObjectBase shooter, ObjectBase target, Ammunition diagAmmo)
        {
            GUILayout.Label(DiagText.Get("<color=cyan><b>=== AUTONOMOUS AI (WEAPONS FREE) ===</b></color>"));
            if (shooter == null)
                return;

            try
            {
                AI ai = shooter._ai;
                string forceEmconStr = ai != null ? (ai._excludeFromAIRadarRoutine ? DiagText.Get("<color=yellow>YES</color>") : DiagText.Get("No")) : "?";
                string ctrlStr = shooter.IsControllable ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>");
                string visMode = Singleton<OptionsManager>.InstanceExists()
                    ? Singleton<OptionsManager>.Instance.RequireVisionToEngage.ToString()
                    : "?";

                GUILayout.Label(string.Format(DiagText.Get("<b>WeaponStatus:</b> {0}  |  <b>ForceEMCON:</b> {1}  |  <b>Ctrl:</b> {2}  |  <b>VisionMode:</b> {3}"), shooter._weaponStatus, forceEmconStr, ctrlStr, visMode));

                if (target == null)
                {
                    GUILayout.Label(string.Format(DiagText.Get("<b>Tasks:</b> {0}  |  <color=grey>No hostile/unknown air contact on taskforce plot.</color>"), shooter._currentEngageTasks?.Count ?? 0));
                    return;
                }

                Vehicle veh = target.GetMapVehicle(shooter._taskforce);
                string relStr = veh != null ? veh.CurrentRelationship().ToString() : DiagText.Get("None");
                string idStr = veh != null ? (veh.Identified.Value ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=yellow>NO</color>")) : "?";
                string liveStr = veh != null ? (veh.HasLiveTrack ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=yellow>NO</color>")) : "?";
                string tfRelStr = shooter._taskforce != null && target._taskforce != null
                    ? shooter._taskforce.RelationshipTo(target._taskforce).ToString()
                    : "?";
                GUILayout.Label(string.Format(DiagText.Get("<b>Contact Rel:</b> {0}  |  <b>ID:</b> {1}  |  <b>LiveTrack:</b> {2}  |  <b>TF Rel:</b> {3}"), relStr, idStr, liveStr, tfRelStr));

                if (ai != null)
                {
                    bool processed = ai._processedObjects != null && ai._processedObjects.Contains(target);
                    bool orienting = IsTargetBeingProcessed(ai, target);
                    bool possible = ai._possibleTargetsWithPriorities != null && ai._possibleTargetsWithPriorities.ContainsKey(target);
                    int taskCount = shooter._currentEngageTasks?.Count ?? 0;

                    GUILayout.Label(
                        string.Format(DiagText.Get("<b>AI Processed:</b> {0}  |  "), (processed ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>"))) +
                        string.Format(DiagText.Get("<b>Orienting:</b> {0}  |  "), (orienting ? DiagText.Get("<color=yellow>YES</color>") : DiagText.Get("No"))) +
                        string.Format(DiagText.Get("<b>In PossibleTargets:</b> {0}  |  "), (possible ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>"))) +
                        string.Format(DiagText.Get("<b>Tasks:</b> {0}"), taskCount));
                }

                if (diagAmmo?._ap != null)
                {
                    bool match = shooter.DoesAmmoMatchTarget(diagAmmo._ap, target, out _);
                    var ranges = shooter.GetMaxEngagementRanges(target, diagAmmo, requireOpenSensorChannel: false);
                    float distUnity = CecCapability.HorizontalDistance(shooter.transform.position, target.transform.position);

                    WeaponSystem ws = FindDiagnosticWeaponSystem(shooter, target, diagAmmo);
                    string freeGuideStr = "?";
                    string visMetStr = "?";
                    if (ws != null)
                    {
                        bool freeSensor = ws.HasFreeGuidingSensors(diagAmmo, target, canTurnOnSensor: false);
                        var opts = ObjectBase.HomeOnJamOptions(shooter, target, diagAmmo._ap);
                        bool visMet = ws.IsVisionRequirementMet(target, out _, opts, diagAmmo._ap);
                        freeGuideStr = freeSensor ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>");
                        visMetStr = visMet ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>");
                    }

                    GUILayout.Label(
                        string.Format(DiagText.Get("<b>Ammo:</b> {0}  |  "), diagAmmo._ap._ammunitionFileName) +
                        string.Format(DiagText.Get("<b>Match:</b> {0}  |  "), (match ? DiagText.Get("<color=lime>YES</color>") : DiagText.Get("<color=red>NO</color>"))) +
                        string.Format(DiagText.Get("<b>FreeGuide:</b> {0}  |  "), freeGuideStr) +
                        string.Format(DiagText.Get("<b>VisionMet:</b> {0}"), visMetStr));
                    GUILayout.Label(
                        string.Format(DiagText.Get("<b>Ranges (nmi):</b> Dist={0:F1}  |  Kin={1}  |  Sens={2}  |  Terr={3}"), distUnity * 0.036285132f, FormatRangeNm(ranges.KinematicRange), FormatRangeNm(ranges.SensorRange), FormatRangeNm(ranges.TerrainRange)));
                }
            }
            catch (Exception ex)
            {
                GUILayout.Label(string.Format(DiagText.Get("<color=red>AI Diagnostics error: {0}</color>"), ex.Message));
            }
        }

        private static Ammunition GetCurrentAmmunition(ObjectBase selected)
        {
            if (selected == null) return null;
            try
            {
                object att = GetActiveAttackingState();
                if (att != null)
                {
                    if (_attackingAmmoProp?.GetValue(att) is Ammunition directAmmo && directAmmo._ap != null)
                        return directAmmo;

                    string ammoName = _attackingAmmoNameProp?.GetValue(att) as string;
                    if (!string.IsNullOrEmpty(ammoName))
                    {
                        Ammunition byName = selected.getAmmunitionByName(ammoName);
                        if (byName != null)
                            return byName;
                    }

                    if (_lastHoveredShooter == selected && _lastHoveredAmmo != null)
                        return _lastHoveredAmmo;
                }
            }
            catch {}

            var tasks = selected._currentEngageTasks;
            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    Ammunition taskAmmo = tasks[i]?._ammunition;
                    if (taskAmmo?._ap != null)
                        return taskAmmo;
                }
            }

            var weaponSystems = selected._obp?._weaponSystems;
            if (weaponSystems != null)
            {
                for (int i = 0; i < weaponSystems.Count; i++)
                {
                    WeaponSystem ws = weaponSystems[i];
                    if (ws != null && ws._executingEngageTask && ws._ammoForEngage?._ap != null)
                        return ws._ammoForEngage;
                }
            }

            return null;
        }

        private static void DrawWeaponStateSummary(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            WeaponSystem ws = FindDiagnosticWeaponSystem(shooter, target, ammo);
            if (ws == null)
                return;

            string section = ws._sectionName ?? ws._name ?? DiagText.Get("Weapon");
            string sysName = ws._systemName ?? "?";
            GUILayout.Label(string.Format(DiagText.Get("<b>Weapon State:</b> {0} ({1}) -> {2}  |  <b>Exec:</b> {3}  |  <b>Aligned:</b> {4}"), section, sysName, FormatEngageState(ws), (ws._executingEngageTask ? DiagText.Get("YES") : DiagText.Get("No")), (ws._sensorPreLaunchAligned ? DiagText.Get("YES") : DiagText.Get("No"))));

            if (target != null && !target.IsDestroyed)
            {
                try
                {
                    float relDeg = ComputeRelativeBearingDeg(shooter, target.transform.position);
                    bool inArc = ws.targetIsInFiringArc(target.transform.position);
                    string arcStr = FormatFiringArcs(ws._vwp);
                    GUILayout.Label(string.Format(DiagText.Get("<b>Target Bearing:</b> {0:+0.0;-0.0;0.0}°  |  <b>Firing Arc:</b> {1} ({2})"), relDeg, arcStr, (inArc ? DiagText.Get("<color=lime>IN ARC</color>") : DiagText.Get("<color=red>OUT OF ARC</color>"))));
                }
                catch (Exception ex)
                {
                    CecPlugin.Log?.LogDebug($"[CEC] DrawWeaponStateSummary arc check failed: {ex.Message}");
                }
            }
        }

        private static WeaponSystem FindDiagnosticWeaponSystem(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            var weaponSystems = shooter?._obp?._weaponSystems;
            if (weaponSystems == null)
                return null;

            WeaponSystem firstExecuting = null;
            for (int i = 0; i < weaponSystems.Count; i++)
            {
                WeaponSystem ws = weaponSystems[i];
                if (ws == null || !ws._executingEngageTask)
                    continue;

                if (target == null || ws._targetObject == target)
                    return ws;

                if (firstExecuting == null)
                    firstExecuting = ws;
            }

            if (firstExecuting != null)
                return firstExecuting;

            string ammoName = ammo?._ap?._ammunitionFileName;
            if (string.IsNullOrEmpty(ammoName))
                return null;

            for (int i = 0; i < weaponSystems.Count; i++)
            {
                WeaponSystem ws = weaponSystems[i];
                if (ws == null || ws.Inoperable.Value || ws._isOffline || ws._isEmpty)
                    continue;

                if (ws.getLoadedAmmoCount(ammoName) > 0 || ws.getMagazineAmmoCount(ammoName) > 0)
                    return ws;
            }

            return null;
        }

        private static float ComputeRelativeBearingDeg(ObjectBase shooter, Vector3 targetPos)
        {
            if (shooter.IsAirUnit)
            {
                Transform frame = shooter._obp?._visibleObjectsParent != null
                    ? shooter._obp._visibleObjectsParent.transform
                    : shooter.transform;
                Vector3 local = frame.InverseTransformDirection(targetPos - frame.position);
                return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            }

            Vector3 delta = targetPos - shooter.transform.position;
            return Mathf.DeltaAngle(shooter.transform.eulerAngles.y, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
        }

        private static string FormatFiringArcs(WeaponParameters vwp)
        {
            var arcs = vwp?._firingArcs;
            if (arcs == null || arcs.Count == 0 || arcs[0] == Vector2.zero)
                return "360°";

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < arcs.Count; i++)
            {
                if (arcs[i] == Vector2.zero)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append($"{arcs[i].x:0.#}°..{arcs[i].y:0.#}°");
            }
            return sb.Length > 0 ? sb.ToString() : "360°";
        }

        private static string FormatEngageState(WeaponSystem ws)
        {
            WeaponSystem.EngageState state = ws._engageState;
            if (!ws._executingEngageTask)
                return $"<color=grey>{state}</color>";

            switch (state)
            {
                case WeaponSystem.EngageState.Launch:
                case WeaponSystem.EngageState.LaunchingSalvo:
                case WeaponSystem.EngageState.Firing:
                    return $"<color=lime>{state}</color>";

                case WeaponSystem.EngageState.TargetIsNotInFiringArcs:
                case WeaponSystem.EngageState.TargetIsNotInVerticalArc:
                case WeaponSystem.EngageState.TargetTooFar:
                case WeaponSystem.EngageState.TargetTooFarToOpenSystem:
                case WeaponSystem.EngageState.NoLOSToTarget:
                case WeaponSystem.EngageState.TargetIsBeyondFCRHorizon:
                case WeaponSystem.EngageState.TargetIsNotDetectableByFCR:
                case WeaponSystem.EngageState.TargetIsNotDetectableBySearchSensor:
                case WeaponSystem.EngageState.MissileCanNotReachTarget:
                case WeaponSystem.EngageState.PrelaunchSensorAlignment:
                case WeaponSystem.EngageState.PrelaunchSensorCheck:
                case WeaponSystem.EngageState.LauncherTooLow:
                case WeaponSystem.EngageState.LauncherTooHigh:
                case WeaponSystem.EngageState.TargetTooClose:
                case WeaponSystem.EngageState.EngagementNotAllowed:
                case WeaponSystem.EngageState.NotInRearAspect:
                    return $"<color=red>{state}</color>";

                default:
                    return $"<color=yellow>{state}</color>";
            }
        }

        public static void LogToDm(string message, string color = "lime")
        {
            try
            {
                DM.Log(message, DM.EventLogFilters.General, color);
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] DM.Log error: {ex.Message}");
            }
        }

        private static void SendSnapshotToDmLog(ObjectBase shooter, ObjectBase target)
        {
            if (shooter == null)
            {
                LogToDm("[CEC] Snapshot: No shooter selected.", "red");
                return;
            }

            StringBuilder sb = new StringBuilder();
            var shooterProf = CecCapability.GetPlatformProfile(shooter);
            var shooterSrc = CecCapability.GetPlatformProfileSource(shooter);
            sb.Append($"[CEC Diagnostic] Shooter: {shooter.FullIDData()} | Tier: {shooterProf.CecTier} | Source: {shooterSrc.DisplayTag}");
            if (target != null)
            {
                bool localSight = CecCapability.HasLocalRadarSight(shooter, target);
                var consort = CecCapability.FindBestTrackingCooperator(shooter, target, enforceReach: false);
                sb.Append($" | Target: {target.FullIDData()} | LocalSight: {localSight}");
                if (consort != null)
                {
                    bool inReach = CecConfig.RealisticDatalinkHorizon
                        ? CecCapability.EvaluateInteraction(shooter, consort) != InteractionTier.Incompatible
                        : CecCapability.ArePlatformsInDatalinkReach(shooter, consort,
                            CecCapability.HorizontalDistance(shooter.transform.position, consort.transform.position));
                    sb.Append($" | Consort: {consort.FullIDData()} (InReach: {inReach})");
                }
                else
                {
                    sb.Append(" | Consort: None");
                }
            }

            var wpnAmmo = GetCurrentAmmunition(shooter);
            var ws = FindDiagnosticWeaponSystem(shooter, target, wpnAmmo);
            if (ws != null)
            {
                sb.Append($" | Wpn: {ws._sectionName ?? ws._name}={ws._engageState} (Exec:{ws._executingEngageTask}, Aligned:{ws._sensorPreLaunchAligned}");
                if (target != null && !target.IsDestroyed)
                {
                    try
                    {
                        bool inArc = ws.targetIsInFiringArc(target.transform.position);
                        sb.Append($", InArc:{inArc}");
                    }
                    catch {}
                }
                sb.Append(")");
            }

            try
            {
                AI ai = shooter._ai;
                sb.Append($" | AI[WS={shooter._weaponStatus}, ForceEMCON={(ai != null ? ai._excludeFromAIRadarRoutine.ToString() : "?")}");
                if (target != null && !target.IsDestroyed)
                {
                    Vehicle veh = target.GetMapVehicle(shooter._taskforce);
                    string rel = veh != null ? veh.CurrentRelationship().ToString() : "None";
                    string id = veh != null ? veh.Identified.Value.ToString() : "?";
                    string live = veh != null ? veh.HasLiveTrack.ToString() : "?";
                    bool proc = ai?._processedObjects != null && ai._processedObjects.Contains(target);
                    bool poss = ai?._possibleTargetsWithPriorities != null && ai._possibleTargetsWithPriorities.ContainsKey(target);
                    sb.Append($", Rel={rel}, ID={id}, Live={live}, Proc={proc}, Poss={poss}");

                    Ammunition diagAmmo = GetBestAawAmmoForDiagnostics(shooter, target);
                    if (diagAmmo?._ap != null)
                    {
                        bool match = shooter.DoesAmmoMatchTarget(diagAmmo._ap, target, out _);
                        var ranges = shooter.GetMaxEngagementRanges(target, diagAmmo, requireOpenSensorChannel: false);
                        sb.Append($", Ammo={diagAmmo._ap._ammunitionFileName}, Match={match}, Kin={FormatRangeNm(ranges.KinematicRange)}, Sens={FormatRangeNm(ranges.SensorRange)}");

                        WeaponSystem diagWs = FindDiagnosticWeaponSystem(shooter, target, diagAmmo);
                        if (diagWs != null)
                        {
                            bool freeGuide = diagWs.HasFreeGuidingSensors(diagAmmo, target, canTurnOnSensor: false);
                            var opts = ObjectBase.HomeOnJamOptions(shooter, target, diagAmmo._ap);
                            bool visMet = diagWs.IsVisionRequirementMet(target, out _, opts, diagAmmo._ap);
                            sb.Append($", Vis={visMet}, FreeGuide={freeGuide}");
                        }
                    }
                }
                sb.Append("]");
            }
            catch (Exception ex)
            {
                sb.Append($" | AI[Err:{ex.Message}]");
            }

            string logLine = sb.ToString();
            LogToDm(logLine, "cyan");
            CecPlugin.Log?.LogInfo(logLine);
        }

        private static string FormatTier(CecTier tier)
        {
            switch (tier)
            {
                case CecTier.Tier1: return DiagText.Get("<color=lime>Tier 1 (Full CEC / NIFC-CA)</color>");
                case CecTier.Tier2: return DiagText.Get("<color=yellow>Tier 2 (Cue Only / Handoff)</color>");
                case CecTier.Tier3: return DiagText.Get("<color=orange>Tier 3 (Organic Only / Standalone)</color>");
                default: return DiagText.Get("<color=grey>Tier 0 (No Datalink)</color>");
            }
        }

        private static string FormatDatalinks(DatalinkStandard links)
        {
            if (links == DatalinkStandard.None) return DiagText.Get("None");
            List<string> names = new List<string>();
            foreach (DatalinkStandard s in CecDataTables.GetIndividualStandards(links))
            {
                names.Add(s.ToString());
            }
            return string.Join(", ", names);
        }

        private static string CleanTagForDisplay(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return DiagText.Get("None");
            return tag.Replace("<LineBreak/>", " ")
                .Replace("<Run Foreground=\"#81C784\">", "[")
                .Replace("<Run Foreground=\"#FFF176\">", "[")
                .Replace("<Run Foreground=\"#4FC3F7\">", "[")
                .Replace("</Run>", "]");
        }
    }
}
