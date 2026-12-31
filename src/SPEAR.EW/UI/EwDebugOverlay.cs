#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal sealed class EwDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.EwDebug;
        private const float PreferredWidth = 540f;
        private const float PreferredHeight = 560f;

        private static EwDebugOverlay _instance;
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
                            new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight),
                            minWidth: 380f,
                            minHeight: 280f);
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

        internal static void ToggleOpen() => IsOpen = !IsOpen;

        private Rect _windowRect = new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<TerminalMissileRecord> _terminalScratch = new List<TerminalMissileRecord>(16);
        private readonly List<DefensiveEcmAutoState> _autoEcmScratch = new List<DefensiveEcmAutoState>(16);
        private readonly List<UnitPodAndSurgeState> _podSurgeScratch = new List<UnitPodAndSurgeState>(16);
        private readonly List<ActiveJammedUplinkRecord> _uplinkScratch = new List<ActiveJammedUplinkRecord>(10);
        private readonly List<ActiveJammedPeerRecord> _peerJamScratch = new List<ActiveJammedPeerRecord>(10);
        private readonly List<TriangulatedFixRecord> _triFixScratch = new List<TriangulatedFixRecord>(10);
        private readonly List<RacetrackOverlaySummary> _racetrackScratch = new List<RacetrackOverlaySummary>(10);
        private readonly List<ShotCallerOverlaySummary> _shotCallerScratch = new List<ShotCallerOverlaySummary>(10);
        private readonly List<C2OverlayVictimEntry> _c2VictimScratch = new List<C2OverlayVictimEntry>(16);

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
            if (Globals._mainGameViewModel == null || !Singleton<ObjectsManager>.InstanceExists())
                return;

            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                Input.GetKeyDown(KeyCode.F12))
            {
                ToggleOpen();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen)
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            if (EwGuiStyles.ShouldHideGui(respectHudHidden: false, out bool leftMission))
            {
                if (leftMission)
                    IsOpen = false;
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            EwGuiStyles.EnsureInitialized();
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, string.Format(DiagText.Get("SP_DynamicEW — Debug & Telemetry (v{0})"), EwPlugin.PluginVersion));
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);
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

            GUILayout.BeginArea(new Rect(8f, 24f, _windowRect.width - 16f, _windowRect.height - 30f));
            bool scrollStarted = false;
            try
            {
                GUILayout.BeginVertical();

            // Suite status
            GUILayout.Label(
                string.Format(DiagText.Get("Tables: {0} ESM | {1} Radars | {2} ECMs | {3} RF Missiles | Patch Errors: {4}"), EwTableDatabase.ReceiverCount, EwTableDatabase.RadarEntryCount, EwTableDatabase.EcmEntryCount, EwTableDatabase.MissileEntryCount, EwPlugin.PatchErrors.Count),
                EwGuiStyles.LabelAmber);

            GUILayout.Label(
                string.Format(DiagText.Get("Fixes: Bands={0} | Missing-AJB={1} | Outliers={2} | SoftKills={3} (EG:{4}) | ChaffSyn={5} | AutoOff={6}"), EwTableDatabase.NormalizedBandFixCount, EwTerminalState.NormalizedMissileBonusCount, EwTerminalState.ClampedMissileBonusCount, EwTerminalState.TotalSoftKillsWideMiss, EwTerminalState.TotalEgHybridSoftKills, EwTerminalState.TotalChaffSynergySpoofs, EwTerminalState.TotalDefensiveAutoShutoffs),
                EwGuiStyles.LabelMuted);

            GUILayout.Label(
                string.Format(DiagText.Get("Networked EW: DL-Drops={0} | PeerJam={1} | TriFixes={2}"), EwDatalinkManager.TotalMissileUplinkDrops, EwDatalinkManager.TotalPeerLinksJammed, EwTriangulationManager.TotalTriangulatedFixesEmitted),
                EwGuiStyles.LabelMuted);

            string egBridgeLabel;
            if (!ModCompat.HasExtendedGuidanceAssembly)
            {
                egBridgeLabel = DiagText.Get("Not Installed");
            }
            else if (Compat.EgEwBridge.IsEgRuntimeFaulted)
            {
                egBridgeLabel = DiagText.Get("Faulted (Vanilla Fallback)");
            }
            else if (!Compat.EgEwBridge.IsEgRuntimeActive)
            {
                egBridgeLabel = DiagText.Get("Disabled (DLL Loaded)");
            }
            else if (Compat.EgEwBridge.IsHybridBridgeActive)
            {
                egBridgeLabel = string.Format(DiagText.Get("Active (Chaff={0}, HOJ={1}, DL={2})"), YesNo(Compat.EgEwBridge.HasChaffSynergyHook), YesNo(Compat.EgEwBridge.HasHojStateAccessor), YesNo(Compat.EgEwBridge.HasRadioPathHook));
            }
            else
            {
                egBridgeLabel = DiagText.Get("Standby (Bridge Off)");
            }
            string cecBridgeLabel = ModCompat.HasCecMod
                ? (Compat.CecEwBridge.IsActive ? string.Format(DiagText.Get("Active (Reach={0})"), YesNo(Compat.CecEwBridge.HasReachPatch)) : DiagText.Get("Standby"))
                : DiagText.Get("Vanilla Fallback");
            GUILayout.Label(
                string.Format(DiagText.Get("Compat: CEC={0} | DynRCS={1} | DynIR={2} | DCM={3} | EG={4}"), cecBridgeLabel, YesNo(ModCompat.HasDynamicRcs), YesNo(ModCompat.HasDynamicIr), Compat.DcmEwBridge.GetDiagnosticsSummary(), egBridgeLabel),
                EwGuiStyles.LabelMuted);

            GUILayout.Space(4f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
            scrollStarted = true;

            // Global feature toggles
            GUILayout.Label(DiagText.Get("Global Feature Toggles (Debug / Config)"), EwGuiStyles.LabelHeader);
            bool prevMod = EwConfig.EnableMod;
            bool prevDir = EwConfig.EnableDirectionalJamming;
            bool prevBand = EwConfig.EnableFiniteBandPower;
            bool prevSsj = EwConfig.EnableSearchRadarSelfScreening;
            bool prevEmi = EwConfig.EnableFriendlyCoBandEmi;
            bool prevDl = EwConfig.EnableDatalinkJamming;
            bool prevTri = EwConfig.EnableStrobeTriangulation;
            bool prevTriLines = EwConfig.MapShowTriangulationStrobes;
            bool prevMap = EwConfig.EnableMapOverlay;

            EwConfig.EnableMod = GUILayout.Toggle(EwConfig.EnableMod, DiagText.Get(" Master Enable SP_DynamicEW"));
            bool c2 = EwConfig.EnableC2Attack;
            bool external = EwConfig.EnableExternalEwProfiles;
            bool overrides = EwConfig.AllowExternalEwOverrides;
            EwConfig.EnableC2Attack = GUILayout.Toggle(c2, DiagText.Get(" C2 Attack"));
            EwConfig.EnableExternalEwProfiles = GUILayout.Toggle(external, DiagText.Get(" External EW Profiles"));
            EwConfig.AllowExternalEwOverrides = GUILayout.Toggle(overrides, DiagText.Get(" Allow external EW overrides of built-ins"));
            if (c2 != EwConfig.EnableC2Attack) EwUnitStateManager.NotifyMapOverlayChanged();
            if (GUILayout.Button(DiagText.Get("Reload External Profiles")) || external != EwConfig.EnableExternalEwProfiles ||
                overrides != EwConfig.AllowExternalEwOverrides) EwExternalProfileLoader.Reload();
            var profiles = EwExternalProfileLoader.Summary;
            GUILayout.Label(profiles.ToString(), EwGuiStyles.LabelMuted);
            for (int i = 0; i < profiles.Warnings.Count; i++)
                GUILayout.Label(profiles.Warnings[i], EwGuiStyles.LabelText);
            GUILayout.Label(string.Format(DiagText.Get("Comms Relay · {0} hubs · {1} peers · {2} uplinks · {3} C2 reliefs · {4} ESM hits · {5}"), EwDatalinkRelayManager.ActiveRelayNodeCount, EwDatalinkRelayManager.ActiveRelayedPeerCount, EwDatalinkRelayManager.ActiveRelayedUplinkCount, EwDatalinkRelayManager.TotalC2IsolationReliefs, EwDatalinkRelayManager.TotalRelayEsmDetections, EwConfig.MapRelayOverlayMode), EwGuiStyles.LabelMuted);
            GUILayout.Label(string.Format(DiagText.Get("C2 Attack · {0} jammers · {1} disrupted · {2} isolated · {3} off-board blocks · {4} launch delays · {5} deferred alerts"), EwC2AttackManager.ActiveC2JammerCount, EwC2AttackManager.TotalDisruptedUnits, EwC2AttackManager.TotalIsolatedUnits, EwC2AttackManager.TotalBlockedOffboardTargets, EwC2AttackManager.TotalDelayedAiLaunches, EwC2AttackManager.TotalDeferredAlerts), EwGuiStyles.LabelMuted);
            EwConfig.EnableDirectionalJamming = GUILayout.Toggle(EwConfig.EnableDirectionalJamming, DiagText.Get(" Directional Mainlobe vs. Sidelobe Attenuation"));
            EwConfig.EnableFiniteBandPower = GUILayout.Toggle(EwConfig.EnableFiniteBandPower, DiagText.Get(" Finite Jammer Band Power Dilution"));
            EwConfig.EnableSearchRadarSelfScreening = GUILayout.Toggle(EwConfig.EnableSearchRadarSelfScreening, DiagText.Get(" Search Radar Self-Screening (R^2 Burn-Through)"));
            EwConfig.EnableFriendlyCoBandEmi = GUILayout.Toggle(EwConfig.EnableFriendlyCoBandEmi, DiagText.Get(" Friendly Co-Band EMI (ON by default)"));
            EwConfig.EnableMissileBonusNormalization = GUILayout.Toggle(EwConfig.EnableMissileBonusNormalization, DiagText.Get(" Terminal: Normalize Missing AntiJammerBonus (RF/Cmd)"));
            EwConfig.EnableTerminalMissileOverhaul = GUILayout.Toggle(EwConfig.EnableTerminalMissileOverhaul, DiagText.Get(" Terminal: Continuous Burn-Through & Wide-Miss Soft-Kill"));
            EwConfig.EnableChaffJammerSynergy = GUILayout.Toggle(EwConfig.EnableChaffJammerSynergy, DiagText.Get(" Terminal: Jammer + Chaff/Decoy Seduction Synergy"));
            EwConfig.EnableSloppyHoj = GUILayout.Toggle(EwConfig.EnableSloppyHoj, DiagText.Get(" Terminal: RTS-Friendly Sloppy HOJ Fallback"));
            EwConfig.EnableStrictDefensiveEmcon = GUILayout.Toggle(EwConfig.EnableStrictDefensiveEmcon, DiagText.Get(" Terminal: Strict EMCON & Defensive ECM Auto-Shutoff"));
            EwConfig.EnableEscortCoverBubbles = GUILayout.Toggle(EwConfig.EnableEscortCoverBubbles, DiagText.Get(" Escort: Escort Cover Bubbles (_coverRange)"));
            EwConfig.EnableSmartMultiPodFocusing = GUILayout.Toggle(EwConfig.EnableSmartMultiPodFocusing, DiagText.Get(" Escort: Smart Multi-Pod & Threat-Band Focusing"));
            EwConfig.EnableJammerSurge = GUILayout.Toggle(EwConfig.EnableJammerSurge, DiagText.Get(" Escort: Jammer Surge Thermal Cooldown"));
            EwConfig.EnableDatalinkJamming = GUILayout.Toggle(EwConfig.EnableDatalinkJamming, DiagText.Get(" Networked: Datalink & Command-Uplink Jamming"));
            EwConfig.EnableStrobeTriangulation = GUILayout.Toggle(EwConfig.EnableStrobeTriangulation, DiagText.Get(" Networked: Strobe Triangulation"));
            EwConfig.MapShowTriangulationStrobes = GUILayout.Toggle(EwConfig.MapShowTriangulationStrobes, DiagText.Get(" Networked: Map Triangulation Strobe Lines"));
            EwConfig.EnableAirbornePowerManagement = GUILayout.Toggle(EwConfig.EnableAirbornePowerManagement, DiagText.Get(" Airborne 3D: RAT, Fuel Drag, Shared Bus & Alt Cooling"));
            EwConfig.Enable3DJammingVectors = GUILayout.Toggle(EwConfig.Enable3DJammingVectors, DiagText.Get(" Airborne 3D: Elevation Cones, 2D-vs-3D Separation & Bank Mask"));
            EwConfig.EnableMultiBeamAndSalvoSaturation = GUILayout.Toggle(EwConfig.EnableMultiBeamAndSalvoSaturation, DiagText.Get(" Airborne 3D: MultiBeamAESA Splitting & DECM Salvo Saturation"));
            EwConfig.EnableWorkshopErpClamping = GUILayout.Toggle(EwConfig.EnableWorkshopErpClamping, DiagText.Get(" Airborne 3D: Soft Workshop Jammer ERP Outlier Clamping"));
            EwConfig.EnableRacetrackOrbit = GUILayout.Toggle(EwConfig.EnableRacetrackOrbit, DiagText.Get(" Tactical EW: Configurable Last-Waypoint Racetrack Orbit"));
            EwConfig.EnableCooperativeShotCaller = GUILayout.Toggle(EwConfig.EnableCooperativeShotCaller, DiagText.Get(" Tactical EW: Cooperative Shot Caller (Air & Ship Groups)"));
            EwConfig.EnableShipBacklobeEmiMitigation = GUILayout.Toggle(EwConfig.EnableShipBacklobeEmiMitigation, DiagText.Get(" Tactical EW: Ship Backlobe EMI Band-Split Mitigation"));
            EwConfig.EnableOutOfPanelEmiWarnings = GUILayout.Toggle(EwConfig.EnableOutOfPanelEmiWarnings, DiagText.Get(" Tactical EW: Out-of-Panel Tight Formation EMI Alerts"));
            EwConfig.EnableEnemyAiEwRacetrack = GUILayout.Toggle(EwConfig.EnableEnemyAiEwRacetrack, DiagText.Get(" Tactical EW: Enemy AI Stand-Off EW Racetrack"));
            EwConfig.EnableCounterArmDoctrine = GUILayout.Toggle(EwConfig.EnableCounterArmDoctrine, DiagText.Get(" Counter-ARM: Land SAM/Radar Counter-ARM & Triage"));
            EwConfig.EnableThreeGenArmSeeker = GUILayout.Toggle(EwConfig.EnableThreeGenArmSeeker, DiagText.Get(" Counter-ARM: 3-Gen ARM Seekers (No-Mem / INS / MMW)"));
            EwConfig.EnableAiCounterArm = GUILayout.Toggle(EwConfig.EnableAiCounterArm, DiagText.Get(" Counter-ARM: AI Land SAM/Radar Counter-ARM & Blinking"));
            EwConfig.EnableBandNormalization = GUILayout.Toggle(EwConfig.EnableBandNormalization, DiagText.Get(" Workshop Unrecognized Band Normalization"));
            EwConfig.ShowLegacyBottomBar = GUILayout.Toggle(EwConfig.ShowLegacyBottomBar, DiagText.Get(" Show Legacy Floating Bottom Bar (Optional)"));
            EwConfig.EnableMapOverlay = GUILayout.Toggle(EwConfig.EnableMapOverlay, DiagText.Get(" Tactical Map EW Overlay (Alt+E)"));
            EwConfig.ShowMapToggleShortcut = GUILayout.Toggle(EwConfig.ShowMapToggleShortcut, DiagText.Get(" Show Bottom-Right EW MAP Shortcut Button"));
            EwConfig.EnableEgBridge = GUILayout.Toggle(EwConfig.EnableEgBridge, DiagText.Get(" ExtendedGuidance Bridge"));
            EwConfig.VerboseLogging = GUILayout.Toggle(EwConfig.VerboseLogging, DiagText.Get(" Verbose Diagnostics"));

            if (prevMod != EwConfig.EnableMod ||
                prevDir != EwConfig.EnableDirectionalJamming ||
                prevBand != EwConfig.EnableFiniteBandPower ||
                prevSsj != EwConfig.EnableSearchRadarSelfScreening ||
                prevEmi != EwConfig.EnableFriendlyCoBandEmi ||
                prevDl != EwConfig.EnableDatalinkJamming ||
                prevTri != EwConfig.EnableStrobeTriangulation ||
                prevTriLines != EwConfig.MapShowTriangulationStrobes ||
                prevMap != EwConfig.EnableMapOverlay)
            {
                EwUnitStateManager.NotifyMapOverlayChanged();
            }

            GUILayout.Space(6f);
            GUILayout.Label(string.Format(DiagText.Get("EW Drawer: {0}"), EwDrawerShell.DiagnosticStatus), EwGuiStyles.LabelMuted);
            if (GUILayout.Button(DiagText.Get("Reset EW Rail Position"), GUILayout.Width(180f)))
            {
                EwDrawerShell.ResetRailPosition();
            }
            GUILayout.Label(string.Format(DiagText.Get("Active Registry Jammers: {0} | Macro Radar: {1} | Macro Jam: {2}"), EwJammerRegistry.ActiveJammers.Count, EwUnitStateManager.MacroRadarMode, EwUnitStateManager.MacroJammerMode), EwGuiStyles.LabelText);
            GUILayout.Label(string.Format(DiagText.Get("Racetrack AimClick={0} | TightEmiAlert={1}"), EwRacetrackManager.IsAwaitingAimPointClick, EwShotCallerManager.HasActivePlayerTightFormationEmi), EwGuiStyles.LabelMuted);
            GUILayout.Label(string.Format(DiagText.Get("Counter-ARM: Shutoffs={0} | Blinks={1} | TriageHolds={2} | Umbrella={3} | Gen1Miss={4} | BlinkSeduce={5} | Gen3MMW={6}"), EwCounterArmManager.TotalCounterArmShutoffs, EwCounterArmManager.TotalBlinkHandoffs, EwCounterArmManager.TotalTriageHolds, EwCounterArmManager.TotalUmbrellaHolds, EwCounterArmManager.TotalGen1LockLossMisses, EwCounterArmManager.TotalBlinkSeductions, EwCounterArmManager.TotalGen3MmwAcquisitions), EwGuiStyles.LabelMuted);

            GUILayout.Label(string.Format(DiagText.Get("Auto-EW Crew  Active={0}  Posture={1}  Bands={2}  Pods={3}  Quiet={4}  Surge={5}  Thermal cuts={6}"), EwAutoCrewManager.TotalActiveAutoCrewUnits, EwAutoCrewManager.TotalPostureShifts, EwAutoCrewManager.TotalBandShifts, EwAutoCrewManager.TotalPodShifts, EwAutoCrewManager.TotalQuietJamToggles, EwAutoCrewManager.TotalSurgeActivations, EwAutoCrewManager.TotalSurgeThermalCutoffs), EwGuiStyles.LabelMuted);

            // Selected unit diagnostics
            ObjectBase sel = GetSelectedUnit();
            if (sel != null && !sel.IsDestroyed)
            {
                GUILayout.Space(6f);
                GUILayout.Label(string.Format(DiagText.Get("Selected Unit: {0} (UID {1})"), sel.DisplayNameShort, sel.UniqueID), EwGuiStyles.LabelHeader);
                if (EwAutoCrewManager.TryGetUnitView(sel, out var crew))
                    GUILayout.Label(string.Format(DiagText.Get("  • Auto-EW {0}  Next={1:0.0}s  C2 slowed={2}  Locks={3}  Last={4}"), (crew.Enabled ? DiagText.Get("ON") : DiagText.Get("OFF")), crew.SecondsToNextEval, YesNo(crew.C2Slowed), EwText.FormatLocks(crew.LockedKnobs), EwText.Translate(crew.LastAction)), EwGuiStyles.LabelText);
                if (sel._obp?._searchRadarSystems != null)
                {
                    for (int i = 0; i < sel._obp._searchRadarSystems.Count; i++)
                    {
                        DrawRadarDiag(sel, sel._obp._searchRadarSystems[i]);
                    }
                }
                if (sel._obp?._targetingRadarSystems != null)
                {
                    for (int i = 0; i < sel._obp._targetingRadarSystems.Count; i++)
                    {
                        DrawRadarDiag(sel, sel._obp._targetingRadarSystems[i]);
                    }
                }

                if (sel._obp?._ecmSystems != null)
                {
                    for (int i = 0; i < sel._obp._ecmSystems.Count; i++)
                    {
                        SensorSystemECM decm = sel._obp._ecmSystems[i];
                        ECMParameters dep = decm?._ecm?._ep;
                        if (dep == null) continue;
                        if (dep._type == ECMParameters.ECMType.Defensive || (dep._type == ECMParameters.ECMType.Universal && dep._jamChance > 0f))
                        {
                            CachedEcmMeta dMeta = EwUnitStateManager.GetOrCreateEcmMeta(dep);
                            EcmArchitecture dArch = dMeta != null ? dMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                            int dSim = dMeta != null ? dMeta.Profile.SimultaneousBands : 1;
                            int defaultCap = Physics.AirborneAnd3DEwMath.ComputeDecmChannelCapacity(dArch, dSim);
                            EwTerminalState.GetUnitDecmChannelStatus(sel.UniqueID, GameTime.missionElapsedTime, out int activeM, out int cap, out bool sat);
                            int showCap = activeM > 0 ? cap : defaultCap;
                            string stStr = sat ? DiagText.Get("SATURATED") : (activeM > 0 ? DiagText.Get("Tracking") : DiagText.Get("Ready"));
                            GUILayout.Label(string.Format(DiagText.Get("  • DECM Channels ({0}): {1}/{2} ({3})"), decm.DisplayName.Value, activeM, showCap, stStr), EwGuiStyles.LabelText);
                            break;
                        }
                    }
                }

                if (EwUnitStateManager.HasUnitC2AttackCapability(sel))
                {
                    AirborneEaMode selEaMode = EwUnitStateManager.GetEffectiveEaMode(sel);
                    bool selManual = EwUnitStateManager.HasManualEaModeOverride(sel);
                    EwC2AttackManager.GetJammerDisruptedSummary(sel, out int c2Tot, out int c2Iso);
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • EA Mission: {0} (Manual={1}) | Disrupting {2} ({3} isolated)"), selEaMode, YesNo(selManual), c2Tot, c2Iso),
                        EwGuiStyles.LabelText);

                    var ecmSlots = sel._obp?._ecmSystems;
                    if (ecmSlots != null)
                    {
                        for (int i = 0; i < ecmSlots.Count; i++)
                        {
                            SensorSystemECM slot = ecmSlots[i];
                            if (slot == null || slot.IsDestroyed || slot.Inoperable.Value || !slot.Jams.Value ||
                                slot._ecm?._ep == null || slot._ecm._ep._type == ECMParameters.ECMType.Defensive ||
                                !EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(slot, sel))
                                continue;

                            ObjectBase assoc = slot._associatedTarget;
                            if (assoc != null && !assoc.IsDestroyed)
                            {
                                Vector3 tgtPos = assoc.transform.position;
                                float tgtRangeNm = (tgtPos - sel.transform.position).magnitude / Physics.EscortAndSurgeMath.UnityPerNmi;
                                if (EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(slot, sel, tgtPos,
                                    out SensorSystemECM activeFace, out ECMParameters faceEp, out _, out _))
                                {
                                    float faceRangeNm = faceEp._maxRange / Physics.EscortAndSurgeMath.UnityPerNmi;
                                    GUILayout.Label(
                                        string.Format(DiagText.Get("  • Active Face -> {0} ({1:0.0}nm): {2} (P={3:0}kW G={4:0} R={5:0}nm)"), assoc.DisplayNameShort, tgtRangeNm, faceEp._systemName, faceEp._peakPower, faceEp._gainFactor, faceRangeNm),
                                        EwGuiStyles.LabelText);
                                }
                                else
                                {
                                    GUILayout.Label(
                                        string.Format(DiagText.Get("  • Active Face -> {0} ({1:0.0}nm): OUT OF SECTOR/RANGE"), assoc.DisplayNameShort, tgtRangeNm),
                                        EwGuiStyles.LabelAmber);
                                }
                            }
                            break;
                        }
                    }
                }

                if (EwC2AttackManager.TryGetVictimState(sel, out C2VictimSnapshot selC2))
                {
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • C2 Disrupted: {0} (Load={1:0.00}, Orient=x{2:0.00}, LocalPlot={3})"), selC2.Level, selC2.C2Load, selC2.OrientMult, YesNo(selC2.LocalPlotOnly)),
                        selC2.LocalPlotOnly ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }

                if (EwCounterArmManager.TryGetUnitView(sel, GameTime.missionElapsedTime, out CounterArmUnitView caView))
                {
                    GUILayout.Label(string.Format(DiagText.Get("  • Counter-ARM: Mode={0} | Phase={1} | Triage={2} ({3:0.0}s)"), caView.Mode, caView.Phase, caView.Triage, caView.RemainingSeconds), EwGuiStyles.LabelText);
                }

                if (sel._ECMSystemsTryingToJamMe != null && sel._ECMSystemsTryingToJamMe.Count > 0)
                {
                    GUILayout.Label(string.Format(DiagText.Get("Attacking Jammers ({0}):"), sel._ECMSystemsTryingToJamMe.Count), EwGuiStyles.LabelAmber);
                    for (int i = 0; i < sel._ECMSystemsTryingToJamMe.Count; i++)
                    {
                        SensorSystemECM j = sel._ECMSystemsTryingToJamMe[i];
                        if (j == null) continue;
                        string jHost = j._baseObject != null ? j._baseObject.DisplayNameShort : "?";
                        GUILayout.Label(string.Format(DiagText.Get("  • {0} [{1}] On={2}"), jHost, j.DisplayName.Value, DiagText.Flag(j.IsOn.Value)), EwGuiStyles.LabelText);
                    }
                }
            }

            // Telemetry summary (Live evaluation works even while paused x0)
            GUILayout.Space(6f);
            GUILayout.Label(DiagText.Get("Live EW Telemetry (Jammed / EMI Units):"), EwGuiStyles.LabelHeader);
            int shown = 0;
            var playerUnits = Singleton<ObjectsManager>.Instance?._listOfAllPlayerObjects;
            if (playerUnits != null)
            {
                int limit = Mathf.Min(playerUnits.Count, 16);
                for (int i = 0; i < limit; i++)
                {
                    ObjectBase u = playerUnits[i];
                    if (u == null || u.IsDestroyed || (!(u is Vessel) && !(u is Aircraft)))
                        continue;

                    SensorSystemRadar primary = null;
                    Data.RadarEwProfile prof = Data.RadarEwProfile.FromTier(Data.RadarEccmTier.Monopulse, 0f);
                    var sList = u._obp?._searchRadarSystems;
                    if (sList != null)
                    {
                        float best = -1f;
                        for (int k = 0; k < sList.Count; k++)
                        {
                            var sr = sList[k];
                            if (sr != null && EwUnitStateManager.IsSensorEffectivelyOn(sr) && !EwUnitStateManager.IsPointDefenseRadar(u, sr) && sr._radar?._rp != null)
                            {
                                if (sr._radar._rp._maxRange > best)
                                {
                                    best = sr._radar._rp._maxRange;
                                    primary = sr;
                                    var meta = EwUnitStateManager.GetOrCreateRadarMeta(sr._radar._rp, false);
                                    if (meta != null) prof = meta.Profile;
                                }
                            }
                        }
                    }

                    bool jammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                        u, primary, in prof, out int jCount, out _, out float jBrg, out _, out float jLoss);
                    bool emi = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                        u, out string eSrc, out string eRad, out _, out _, out float eLoss);

                    if (!jammed && !emi)
                        continue;

                    shown++;
                    string msg = $"  • {u.DisplayNameShort}: ";
                    if (jammed)
                    {
                        int trueJamBrg = Mathf.RoundToInt(EwUnitStateManager.UnityYawToDisplayTrueBearing(jBrg, u.Position.Value)) % 360;
                        msg += string.Format(DiagText.Get("JAM -{0:0}% ({1}x @ {2:000}°) "), jLoss, jCount, trueJamBrg);
                    }
                    if (emi)
                        msg += string.Format(DiagText.Get("EMI -{0:0}% ({1} -> {2})"), eLoss, eSrc, eRad);
                    GUILayout.Label(msg, EwGuiStyles.LabelText);
                }
            }
            if (shown == 0)
            {
                GUILayout.Label(DiagText.Get("  (None currently jammed or experiencing EMI)"), EwGuiStyles.LabelMuted);
            }

            // Phase 2 Live Terminal Missile EW Telemetry
            GUILayout.Space(6f);
            GUILayout.Label(string.Format(DiagText.Get("Live Terminal Missile EW ({0} tracked | {1} auto-DECM):"), EwTerminalState.ActiveTrackedMissileCount, EwTerminalState.AutoTriggeredEcmCount), EwGuiStyles.LabelHeader);
            EwTerminalState.CopyActiveRecordsForOverlay(_terminalScratch, 10);
            if (_terminalScratch.Count == 0)
            {
                GUILayout.Label(DiagText.Get("  (No active RF missiles in terminal EW engagement)"), EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _terminalScratch.Count; i++)
                {
                    TerminalMissileRecord r = _terminalScratch[i];
                    string hojTag = r.InHojFallback ? DiagText.Get(" [HOJ]") : string.Empty;
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • {0} [{1}] {2} Pull={3:0}% Noise={4:0}%{5}"), r.AmmoName, r.Tier, r.Stage, r.DeceptionPullLevel * 100f, r.NoiseDegradationLevel * 100f, hojTag),
                        EwGuiStyles.LabelText);
                }
            }

            EwTerminalState.CopyAutoEcmStatesForOverlay(_autoEcmScratch, 8);
            if (_autoEcmScratch.Count > 0)
            {
                double now = GameTime.missionElapsedTime;
                float delay = EwConfig.DefensiveEcmShutoffDelaySeconds;
                for (int i = 0; i < _autoEcmScratch.Count; i++)
                {
                    DefensiveEcmAutoState st = _autoEcmScratch[i];
                    if (st.HostUnit == null || st.Ecm == null)
                        continue;
                    float rem = Mathf.Max(0f, delay - (float)(now - st.LastThreatTime));
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • Auto-DECM: {0} [{1}] shutoff in {2:0.0}s"), st.HostUnit.DisplayNameShort, st.Ecm.DisplayName.Value, rem),
                        EwGuiStyles.LabelMuted);
                }
            }

            // Phase 3 Live Escort, Multi-Pod & Surge Telemetry
            GUILayout.Space(6f);
            EwMultiPodAndSurgeManager.CopyActiveStatesForOverlay(_podSurgeScratch, 10);
            GUILayout.Label(string.Format(DiagText.Get("Live Escort & Surge ({0} active):"), _podSurgeScratch.Count), EwGuiStyles.LabelHeader);
            if (_podSurgeScratch.Count == 0)
            {
                GUILayout.Label(DiagText.Get("  (No active escort jammers or thermal load)"), EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _podSurgeScratch.Count; i++)
                {
                    UnitPodAndSurgeState st = _podSurgeScratch[i];
                    if (st.UnitRef == null) continue;
                    string surgeStr = st.IsOverheated ? DiagText.Get("COOLING") : (st.IsSurging ? DiagText.Get("SURGE") : DiagText.Get("Norm"));
                    string p5Tag = st.UnitRef is Aircraft
                        ? string.Format(DiagText.Get(" RAT={0:0}% Fuel={1:0.00}x Bank={2:0}°({3:0}%)"), st.LiveRatPowerMult * 100f, st.LiveFuelDragMult, st.LiveBankRollDeg, st.LiveBankMaskMult * 100f)
                        : string.Empty;
                    string beamTag = st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA && st.ActiveVirtualBeamCount > 0
                        ? string.Format(DiagText.Get(" Beams={0}/3{1}"), st.ActiveVirtualBeamCount, (st.UncoveredThreatBearingCount > 0 ? DiagText.Get("(SAT)") : string.Empty))
                        : string.Empty;
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • {0}: Cov={1:0.0}nm (Scr={2}) Pods={3}+{4}/{5} {6} H={7:0}%{8}{9}"), st.UnitRef.DisplayNameShort, st.EffectiveCoverRangeNm, st.ScreenedFriendlyCount, st.CorridorPodCount, st.SecondaryPodCount, st.TotalOffensivePods, surgeStr, st.Heat * 100f, p5Tag, beamTag),
                        EwGuiStyles.LabelText);
                }
            }

            // Live C2 Attack Telemetry
            GUILayout.Space(6f);
            EwC2AttackManager.CopyOverlayVictims(_c2VictimScratch, 16);
            GUILayout.Label(
                string.Format(DiagText.Get("Live C2 Attack Targets ({0} jammers | {1} disrupted | {2} isolated):"), EwC2AttackManager.ActiveC2JammerCount, EwC2AttackManager.TotalDisruptedUnits, EwC2AttackManager.TotalIsolatedUnits),
                EwGuiStyles.LabelHeader);
            if (_c2VictimScratch.Count == 0)
            {
                GUILayout.Label(DiagText.Get("  (No units currently under C2 Attack disruption)"), EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _c2VictimScratch.Count; i++)
                {
                    C2OverlayVictimEntry v = _c2VictimScratch[i];
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • {0}: {1} (Load={2:0.00}) @ {3:0.0}nm via {4}[{5}] ({6})"), v.VictimName, v.Level, v.C2Load, v.RangeNm, v.DominantJammerName, v.DominantFaceName, v.JammerMode),
                        v.Level == C2DisruptionLevel.Severe ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }
            }

            // Phase 4 Networked EW & Triangulation Telemetry
            GUILayout.Space(6f);
            EwDatalinkManager.CopyOverlayTelemetry(_uplinkScratch, _peerJamScratch, 8);
            EwTriangulationManager.CopyPlayerTelemetry(_triFixScratch, null, 8, 0);
            GUILayout.Label(string.Format(DiagText.Get("Live Networked EW (Uplinks={0}, Peers={1}, Fixes={2}):"), _uplinkScratch.Count, _peerJamScratch.Count, _triFixScratch.Count), EwGuiStyles.LabelHeader);
            if (_uplinkScratch.Count == 0 && _peerJamScratch.Count == 0 && _triFixScratch.Count == 0)
            {
                GUILayout.Label(DiagText.Get("  (No active datalink jamming or triangulated jammer fixes)"), EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _uplinkScratch.Count; i++)
                {
                    var u = _uplinkScratch[i];
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • Uplink: {0} ({1}) [{2}] Load={3:0.00} {4}"), u.AmmoName, u.GuiderName, u.Tier, u.JamLoad, (u.Dropped ? DiagText.Get("DROPPED") : u.Relayed ? DiagText.Get("RELAYED") : DiagText.Get("STRESSED"))),
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _peerJamScratch.Count; i++)
                {
                    var p = _peerJamScratch[i];
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • PeerLink: {0} [{1}] Load={2:0.00} JAMMED"), p.PairLabel, p.Tier, p.JamLoad),
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _triFixScratch.Count; i++)
                {
                    var f = _triFixScratch[i];
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • TriFix: {0} ({1}x Rx, Cross={2:0}°, GDOP={3:0.0}, ±{4:0.0}nm)"), f.JamHostName, f.ReceiverCount, f.MaxCrossAngleDeg, f.Gdop, f.RangeErrorNm),
                        EwGuiStyles.LabelText);
                }
            }

            // Phase 6 Live Racetrack Orbits & Cooperative Shot Caller Telemetry
            GUILayout.Space(6f);
            EwRacetrackManager.CopyActiveRacetracksForOverlay(_racetrackScratch, 8);
            EwShotCallerManager.CopyActiveGroupsForOverlay(_shotCallerScratch, 8);
            GUILayout.Label(string.Format(DiagText.Get("Live Racetrack ({0}) & Shot Caller ({1}):"), _racetrackScratch.Count, _shotCallerScratch.Count), EwGuiStyles.LabelHeader);
            if (_racetrackScratch.Count == 0 && _shotCallerScratch.Count == 0)
            {
                GUILayout.Label(DiagText.Get("  (No active racetrack orbits or coordinated EW groups)"), EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _racetrackScratch.Count; i++)
                {
                    var rt = _racetrackScratch[i];
                    string stateStr = rt.IsActive ? DiagText.Get("ACTIVE") : DiagText.Get("ARMED");
                    string anchorStr = rt.AnchorMode == RacetrackAnchorMode.FollowCarrier
                        ? string.Format(DiagText.Get("Follow({0})"), rt.FollowStation)
                        : (rt.AnchorMode == RacetrackAnchorMode.Standoff ? DiagText.Get("Standoff") : DiagText.Get("Fixed"));
                    string altStr = rt.StaggerAlt ? DiagText.Get("+AltStag") : string.Empty;
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • Orbit [{0}]: {1} ({2} ac / {3} slots) {4} {5} {6} {7}"), stateStr, rt.LeaderName, rt.MemberCount, rt.SlotCount, rt.Preset, rt.Pattern, anchorStr, altStr),
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _shotCallerScratch.Count; i++)
                {
                    var sc = _shotCallerScratch[i];
                    string kind = sc.IsShipGroup ? DiagText.Get("Ships") : DiagText.Get("Air");
                    string emiStr = sc.HasTightEmi ? string.Format(DiagText.Get(" [TIGHT EMI -{0:0}%]"), sc.MaxRealEmiLossPct) : string.Empty;
                    GUILayout.Label(
                        string.Format(DiagText.Get("  • ShotCaller ({0}): {1} ({2}/{3} coord){4}"), kind, sc.GroupName, sc.ActiveJammers, sc.MemberCount, emiStr),
                        sc.HasTightEmi ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }
            }

            GUILayout.EndScrollView();
            scrollStarted = false;

            GUILayout.Space(4f);
            if (GUILayout.Button(DiagText.Get("Close (Ctrl+Shift+F12)"), EwGuiStyles.BtnNormal))
            {
                IsOpen = false;
            }

            GUILayout.EndVertical();
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static void DrawRadarDiag(ObjectBase unit, SensorSystemRadar r)
        {
            if (r == null || r._radar?._rp == null)
                return;

            RadarParameters rp = r._radar._rp;
            CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, r._type == SensorSystemRadar.RadarType.Targeting);
            RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb));
            RadarEnergyMode mode = EwUnitStateManager.GetEffectiveRadarMode(unit, r, in prof);
            string steer = prof.CanElectronicSteer ? mode.ToString() : DiagText.Get("FIXED");
            string beamGeom = prof.Is3DPencilBeam ? $"3D({prof.VerticalBeamWidthDeg:0.#}°)" : $"2D({prof.VerticalBeamWidthDeg:0}°)";
            GUILayout.Label(
                string.Format(DiagText.Get("  • {0} [{1}] Tier={2} {3} JR={4:0.00} Mode={5} On={6}"), r.DisplayName.Value, rp._frequency, prof.Tier, beamGeom, prof.BaseJamResistance, steer, DiagText.Flag(r.IsOn.Value)),
                EwGuiStyles.LabelText);
        }

        private static ObjectBase GetSelectedUnit()
        {
            var sel = Globals._mainGameViewModel?.SelectedObject?.Value;
            return (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
        }

        private static string YesNo(bool v) => v ? DiagText.Get("YES") : DiagText.Get("NO");
    }
}
