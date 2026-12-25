using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Skybreak
{
    // The presentation and the listen server share this clock. Clients never decide hits.
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed partial class Relay : MonoBehaviour
    {
        enum Phase { Home, Connect, Match, Podium }
        enum Panel { Main, Room, Join, Controls, Settings, Maps, Campaign }
        const float RoundLength = 300, Intermission = 9;
        const int Capacity = 8;
        static readonly string[] Callsigns = { "ROOK", "KITE", "JUNO", "EMBER", "ONYX", "AXIS", "SWIFT", "ECHO" };
        const int Weapons = 8, PrimaryCount = 5, StageCount = 5;
        const int WeaponSniper = 4, WeaponPistol = 5, WeaponKnife = 6, WeaponGrenade = 7;
        static bool IsPrimary(int w) => (uint)w < PrimaryCount;
        static bool IsMelee(int w) => w == WeaponKnife;
        static bool IsGrenade(int w) => w == WeaponGrenade;
        static bool IsSemiAuto(int w) => w == 3 || w == WeaponSniper || w == WeaponPistol;
        static readonly string[] Models = { "AX-30", "SG-7", "VX-45", "MR-12", "SR-9", "P-19", "BF-1", "HE-1" };
        static readonly string[] Classes = { "自动步枪", "霰弹枪", "冲锋枪", "精确步枪", "栓动狙击枪", "战术手枪", "蝴蝶刀", "破片手雷" };
        static readonly string[] Maps = { "中继站", "锻造厂", "临港码头", "穹顶花园", "深层仓库" };
        internal const int MaxDifficulty = 3;
        internal static readonly string[] DifficultyNames = { "简单", "中等", "困难", "噩梦" };
        internal static readonly string[] ModeNames = { "自由大乱斗", "团队分队" };
        internal static readonly string[] FfaEquipNames = { "全装备（主/副/刀/雷）", "仅主武器" };
        internal static readonly string[] FfaSwitchNames = { "死后可换（一条命一枪）", "局内随时切主枪（1-5）" };
        internal static readonly string[] TeamChoiceNames = { "自动分配", "蓝队", "橙队" };
        internal static readonly string[] SniperModeNames = { "左键开火（默认）", "右键松手开火" };
        internal static readonly string[] CrouchModeNames = { "长按下蹲（默认）", "切换下蹲" };
        static readonly string[] Sectors = { "RELAY 09", "FOUNDRY 17", "HARBOR 24", "EDEN 31", "VAULT 05" };
        internal const string DefaultWeaponSkin = "GunFinish";
        internal static readonly string[] WeaponSkinKeys = {
            "GunFinish",
            "GunFinish_ForgeSignal",
            "GunFinish_Saltline",
            "GunFinish_Nightfall",
            "GunFinish_Skybreak",
            "GunFinish_ObsidianGold",
            "GunFinish_ArcticCyan",
            "GunFinish_CrimsonCarbon"
        };
        internal static readonly string[] WeaponSkinNames = {
            "默认涂装",
            "锻炉警戒",
            "盐线陶瓷",
            "夜幕守卫",
            "断空酸橙",
            "黑金曜石",
            "极光冰蓝",
            "绯红碳纤"
        };
        internal static string NormalizeWeaponSkinKey(string key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                for (int i = 0; i < WeaponSkinKeys.Length; i++)
                    if (string.Equals(WeaponSkinKeys[i], key, StringComparison.Ordinal)) return WeaponSkinKeys[i];
            }
            return DefaultWeaponSkin;
        }
        internal static int WeaponSkinIndexOf(string key)
        {
            string normalized = NormalizeWeaponSkinKey(key);
            for (int i = 0; i < WeaponSkinKeys.Length; i++)
                if (WeaponSkinKeys[i] == normalized) return i;
            return 0;
        }
        static readonly int[] Mag = { 30, 7, 40, 12, 5, 12, 1, 2 };
        static readonly float[] Delay = { .108f, .78f, .075f, .31f, 1.38f, .16f, .42f, .85f };
        static readonly float[] ReloadTime = { 1.55f, 2.12f, 1.38f, 1.88f, 2.35f, 1.35f, 1f, 1f };
        const float StandHeight = 1.80f, CrouchHeight = 1.22f, StandEye = 1.59f, CrouchEye = 1.10f;
        int choice, stage;
        bool navReady;
        void SelectStage(int index)
        {
            index = Mathf.Clamp(index, 0, StageCount - 1);
            if (stage == index && starts != null && starts.Length >= 2) return;
            LoadStage(index);
            stage = index;
            navReady = false;
        }
        partial void LoadStage(int index);
        partial void StageCamera();
        partial void MapShortcut();
        public struct Intent
        {
            public Vector2 axis;
            public float yaw, pitch;
            public bool sprint, crouch, jump, attack, focus, reload;
            public int gun;
        }

        internal struct PoseSample { public float time; public Vector3 pos; public float yaw, crouchBlend; }
        internal const int HistoryCapacity = 16;
        internal struct AssistEntry { public int attackerId, damage; public float lastHitTime; }
        sealed class Pilot
        {
            public int id, peer, life, kills, deaths, assists, hp, gun, primaryGun, queuedPrimary = -1, streak, faction;
            public int shotsFired, shotsHit, headKills, bestStreak, damageDealt;
            public int[] clip = new int[Weapons], stock = new int[Weapons];
            public float[] weaponCool = new float[Weapons];
            public readonly PoseSample[] history = new PoseSample[HistoryCapacity];
            public readonly AssistEntry[] assistLedger = new AssistEntry[Capacity];
            public int historyHead, historyCount;
            public float lastHistoryTime = -1f, rttEstimate;
            public bool held, heldAlt;
            public float yaw, pitch, fall, cool, shield, respawn, reload, sinceHurt, pace, steps, lastPacket, crouchBlend, mapRevealUntil;
            public Vector3 move, targetPos, correction;
            public float targetYaw, targetPitch;
            public string name;
            public bool tap, bot, sprint, crouch, focus, grounded, received;
            public Intent command, press;
            public JumpAssist jump;
            public SlideAssist slide;
            public float slideBoostGrace;
            public CharacterController motor;
            public OperatorRig rig;
            public Brain brain;
            public Transform body;
            public Vector3 Pos => body.position;
            public Vector3 Eye => Pos + Vector3.up * Mathf.Lerp(StandEye, CrouchEye, crouchBlend);
            public Vector3 Aim => Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            public bool Alive => hp > 0;
            public void ClearAssists() => Array.Clear(assistLedger, 0, assistLedger.Length);
            public void Place(Vector3 at)
            {
                motor.enabled = false; body.position = at; targetPos = at;
                if (Alive) motor.enabled = true;
                correction = Vector3.zero;
                historyHead = historyCount = 0; lastHistoryTime = -1f;
            }
        }

        readonly List<Pilot> roster = new List<Pilot>(Capacity);
        readonly CombatFeedback combatFeedback = new CombatFeedback();
        readonly FeelSpring feel = new FeelSpring();
        Pilot me;
        Phase phase;
        Panel panel;
        bool pause, hosting, client, firstRunIntro, mapOpen;
        int firstRunStep;
        bool playing => phase == Phase.Match || phase == Phase.Podium;
        int botCount = 3, practiceBots = 3, goal = 12, tdmGoal = 25, difficulty = 1, matchDifficulty, round, nextId, selected, lastWeapon = WeaponKnife, campaignStage = -1, campaignLastStars;
        int campaignIndex => campaignStage;
        bool ShowingArmoryPreview => (phase == Phase.Home || pause) && panel == Panel.Settings && (page == 3 || page == 4);
        int matchMode = 0, preferredMode = 0, matchFfaRule = 0, ffaPrimaryOnly = 0, ffaFreeSwitch = 0, teamChoice = 0, sniperFireMode = 0, crouchMode = 0, preferredPrimary = 0;
        const float TeamIntroSeconds = 5f;
        float teamIntro;
        bool InTeamIntro => phase == Phase.Match && matchMode == 1 && teamIntro > 0f && !testing;
        int VisualFaction(Pilot p) => matchMode == 1 ? (p.faction & 1) : 2;
        bool IsFfaPrimaryOnly => matchMode == 0 && (matchFfaRule & 1) != 0;
        bool IsFfaFreeSwitch => matchMode == 0 && (matchFfaRule & 2) != 0;
        int CurrentFfaRuleBits => (Mathf.Clamp(ffaPrimaryOnly, 0, 1)) | (Mathf.Clamp(ffaFreeSwitch, 0, 1) << 1);
        readonly int[] teamScore = new int[2];
        bool sniperReleaseArmed, sniperFiredThisScope, aimingTeammate, crouchToggled, grenadeCharging, grenadeLob;
        float grenadeCharge, lastThrowCharge;
        Material grenadeMat;
        int killerId = -1, killerWeapon = 0;
        HitZone killerZone = HitZone.Chest;
        float killerDist, killcamYaw, killcamPitch, killcamZoom;
        Vector3 killerLastPos;
        float remaining, ad, swapDelay, lastNet, packetTimer, mouseGuard, inspectRemain;
        const float GunInspectDuration = 1.45f, KnifeInspectDuration = 1.35f;
        internal bool IsInspecting => inspectRemain > 0f;
        void CancelInspect()
        {
            if (inspectRemain <= 0f) return;
            inspectRemain = 0f;
            gun?.CancelInspect();
        }
        int cachedSummaryKills = -1, cachedSummaryShots = -1, cachedSummaryHits = -1, cachedSummaryHead = -1, cachedSummaryStreak = -1, cachedSummaryDmg = -1;
        string cachedMatchSummary = "";
        void ResetPodiumSummaryCache()
        {
            cachedSummaryKills = -1;
            cachedMatchSummary = "";
        }
        internal string GetPodiumSummaryText()
        {
            if (me == null) return "命中率 0% · 爆头率 0% · 最高连杀 0 · 总伤害 0";
            if (cachedSummaryKills == me.kills && cachedSummaryShots == me.shotsFired &&
                cachedSummaryHits == me.shotsHit && cachedSummaryHead == me.headKills &&
                cachedSummaryStreak == me.bestStreak && cachedSummaryDmg == me.damageDealt &&
                !string.IsNullOrEmpty(cachedMatchSummary))
                return cachedMatchSummary;
            int acc = me.shotsFired > 0 ? Mathf.Clamp(Mathf.RoundToInt(me.shotsHit * 100f / me.shotsFired), 0, 100) : 0;
            int hs = me.kills > 0 ? Mathf.Clamp(Mathf.RoundToInt(me.headKills * 100f / me.kills), 0, 100) : 0;
            cachedSummaryKills = me.kills;
            cachedSummaryShots = me.shotsFired;
            cachedSummaryHits = me.shotsHit;
            cachedSummaryHead = me.headKills;
            cachedSummaryStreak = me.bestStreak;
            cachedSummaryDmg = me.damageDealt;
            cachedMatchSummary = "命中率 " + acc + "% · 爆头率 " + hs + "% · 最高连杀 " + me.bestStreak + " · 总伤害 " + me.damageDealt;
            return cachedMatchSummary;
        }
        float adsMultiplier = .70f, zoomAmount = 15, weaponMotion = .4f, flashLevel = .32f;
        internal float FlashLevel => flashLevel;
        float focusPhase, respawnFade;
        float damageFx, fragFx, hitFx, hurtAngle, sensitivity, volume, baseFov, readyNotice;
        string winner = "", killer = "", fragLabel = "", notice = "", playerName, address, localAddress, customRelay = "";
        bool headFx, killFx;
        Camera view, gunCam;
        ViewGun gun;
        Soundscape sound;
        ImpactFX effects;
        GrenadeArc grenadeArc;
        ArenaNav nav;
        Vector3[] starts;
        Transform map;
        System.Random rng = new System.Random();
        float Rand(float low, float high) => Mathf.Lerp(low, high, (float)rng.NextDouble());
        InputActionMap actions;
        InputAction walk, look, jump, fire, scope, run, crouchAction, reload, primary, second, third, fourth, fifth, sixth, seventh, eighth, quickSwitch, inspect, wheel, escape, scores, enter;
        Vector2 mouseTurn;
        float Dt => Mathf.Min(.055f, Time.deltaTime);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Load() => new GameObject("SKYBREAK // Relay 09").AddComponent<Relay>();
        void Start()
        {
            Application.runInBackground = true;
#if UNITY_ANDROID || UNITY_IOS
            if (Application.isMobilePlatform)
            {
                Application.targetFrameRate = 60;
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
                Screen.autorotateToLandscapeLeft = true;
                Screen.autorotateToLandscapeRight = true;
                Screen.autorotateToPortrait = false;
                Screen.autorotateToPortraitUpsideDown = false;
                Screen.orientation = ScreenOrientation.AutoRotation;
            }
            TouchControls.EnsureEnabled();
#endif
            ConfigureVideo();
            LoadAccessibilitySettings();
            Physics.IgnoreLayerCollision(9, 9);
            difficulty = Mathf.Clamp(PlayerPrefs.GetInt("skill", 1), 0, MaxDifficulty);
            practiceBots = Mathf.Clamp(PlayerPrefs.GetInt("opponents", 3), 1, 7);
            preferredMode = Mathf.Clamp(PlayerPrefs.GetInt("matchMode", 0), 0, 1);
            ffaPrimaryOnly = Mathf.Clamp(PlayerPrefs.GetInt("ffaPrimaryOnly", 0), 0, 1);
            ffaFreeSwitch = Mathf.Clamp(PlayerPrefs.GetInt("ffaFreeSwitch", 0), 0, 1);
            teamChoice = Mathf.Clamp(PlayerPrefs.GetInt("teamChoice", 0), 0, 2);
            tdmGoal = Mathf.Clamp(PlayerPrefs.GetInt("tdmGoal", 25), 15, 50);
            sniperFireMode = Mathf.Clamp(PlayerPrefs.GetInt("sniperFireMode", 0), 0, 1);
            crouchMode = Mathf.Clamp(PlayerPrefs.GetInt("crouchMode", 0), 0, 1);
            preferredPrimary = Mathf.Clamp(PlayerPrefs.GetInt("primaryGun", 0), 0, PrimaryCount - 1);
            sensitivity = SafePreference(PlayerPrefs.GetFloat("sens", .105f), .105f, .025f, .30f);
            baseFov = SafePreference(PlayerPrefs.GetFloat("fov", 68), 68, 58, 85);
            volume = SafePreference(PlayerPrefs.GetFloat("gain", .62f), .62f, 0, 1);
            AudioListener.volume = volume;
            playerName = CleanName(PlayerPrefs.GetString("callsign", "PILOT-" + rng.Next(100, 1000)));
            address = SafeAddress(PlayerPrefs.GetString("address", "127.0.0.1"));
            customRelay = (PlayerPrefs.GetString("customRelay", "") ?? "").Trim();
            EasyTierBridge.CustomRelay = customRelay;
            localAddress = Addresses();
            map = new GameObject("Relay 09").transform;
            view = new GameObject("Pilot Camera").AddComponent<Camera>(); view.tag = "MainCamera";
            view.gameObject.AddComponent<AudioListener>();
            view.nearClipPlane = .125f; view.farClipPlane = 550;
            view.cullingMask = ~(1 << 8);
            var worldData = view.GetUniversalAdditionalCameraData();
            worldData.renderPostProcessing = false;
#if UNITY_ANDROID || UNITY_IOS
            firstRunIntro = false;
#else
            firstRunIntro = PlayerPrefs.GetInt("introSeen", 0) == 0;
#endif
            choice = Mathf.Clamp(PlayerPrefs.GetInt("stage", 0), 0, StageCount - 1);
            if (Option("-skyProbe") != "" || Option("-skyTrack") != "")
            {
                if (!int.TryParse(Option("-stage"), out choice)) choice = 0;
                choice = Mathf.Clamp(choice, 0, StageCount - 1);
            }
            Skyline.Build(map, view);
            SelectStage(choice);
            Physics.SyncTransforms();
            nav = new ArenaNav();
            gunCam = new GameObject("View model").AddComponent<Camera>();
            gunCam.transform.SetParent(view.transform, false); gunCam.cullingMask = 1 << 8;
            gunCam.nearClipPlane = .025f; gunCam.farClipPlane = 6;
            var gunData = gunCam.GetUniversalAdditionalCameraData();
            gunData.renderType = CameraRenderType.Overlay;
            worldData.cameraStack.Add(gunCam);
            var holder = new GameObject("Loadout"); holder.transform.SetParent(view.transform, false);
            gun = holder.AddComponent<ViewGun>(); ApplyWeaponSkin(); gun.Init(view);
            effects = gameObject.AddComponent<ImpactFX>(); effects.Init();
            grenadeArc = gameObject.AddComponent<GrenadeArc>(); grenadeArc.Init();
            sound = gameObject.AddComponent<Soundscape>(); sound.Init(); ApplyAudioSettings();
            Bind();
            ConfigureCameras();
            Home();
            StartupOptions();
            StartTrack();
        }
        partial void ConfigureVideo();
        partial void ConfigureCameras();
        partial void SaveVideo();
        partial void UpdateVideo();
        partial void FocusVideo(bool focused);
        partial void ReleaseVideo();
        partial void LoadAccessibilitySettings();
        partial void SaveAccessibilitySettings();
        partial void ConfigureAccessibilityBindings();
        partial void ApplyAccessibilityVideo();
        partial void ApplyAudioSettings();
        partial void ApplyWeaponSkin();
        partial void ReleaseAccessibility();
        partial void ResetMenuRebind();
        partial void ConsumeRebindEscape(ref bool consumed);
        partial void StartTrack();
        partial void StopTrack();
        partial void ReleaseHud();
        partial void CheckBoardExit();
        void Bind()
        {
            actions = new InputActionMap("Relay");
            walk = actions.AddAction("Move", InputActionType.Value);
            walk.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            look = actions.AddAction("Look", InputActionType.PassThrough, "<Mouse>/delta");
            InputAction Key(string path) => actions.AddAction(path, InputActionType.Button, "<Keyboard>/" + path);
            jump = Key("space"); run = Key("leftShift"); crouchAction = Key("leftCtrl"); reload = Key("r"); escape = Key("escape");
            primary = Key("1"); second = Key("2"); third = Key("3"); fourth = Key("4");
            fifth = Key("5"); sixth = Key("6"); seventh = Key("7"); eighth = Key("8");
            quickSwitch = Key("q"); inspect = Key("f");
            scores = Key("tab"); enter = Key("enter");
            fire = actions.AddAction("Fire", InputActionType.Button, "<Mouse>/leftButton");
            scope = actions.AddAction("Aim", InputActionType.Button, "<Mouse>/rightButton");
            wheel = actions.AddAction("Cycle", InputActionType.PassThrough, "<Mouse>/scroll/y");
            ConfigureAccessibilityBindings();
            actions.Enable();
        }
        void OnDestroy()
        {
            StopBattleRecord("destroyed");
            ClearGrenades(true);
            if (grenadeMat != null) { Destroy(grenadeMat); grenadeMat = null; }
            ReleaseVideo(); ReleaseAccessibility(); StopTrack(); ReleaseHud(); Disconnect(); actions?.Dispose(); Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }
        void OnApplicationQuit()
        {
            EasyTierBridge.Stop();
            if (actions != null && !testing) Save();
        }
        void OnApplicationFocus(bool focused)
        {
            if (actions != null && !testing) FocusVideo(focused);
            if (!focused && actions != null && !testing) Save();
            if (!focused && phase == Phase.Match && !testing && !pause) Pause(true);
        }
        void CursorMode(bool aim)
        {
#if UNITY_ANDROID || UNITY_IOS
            bool hasMouse = Mouse.current != null && !TouchControls.HasActiveTouch;
            Cursor.lockState = aim && !testing && hasMouse ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !aim && !testing && hasMouse;
#else
            Cursor.lockState = aim && !testing ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !aim && !testing;
#endif
            mouseGuard = Time.unscaledTime + .17f;
        }
        void Pause(bool on)
        {
            pause = on; mouseTurn = Vector2.zero;
            if (on) { mapOpen = false; CancelInspect(); grenadeArc?.Hide(); }
            sniperReleaseArmed = sniperFiredThisScope = grenadeCharging = false;
            grenadeCharge = 0f; gun?.ThrowPrep(0f);
            if (on && me != null)
            {
                me.focus = false; me.command.focus = false; me.press.focus = false; focusPhase = 0;
            }
            ResetMenuRebind();
            CursorMode(!on && phase == Phase.Match); panel = Panel.Main;
            sound.Cue("click");
        }
        void Save()
        {
            if (testing) return;
            choice = Mathf.Clamp(choice, 0, StageCount - 1);
            difficulty = Mathf.Clamp(difficulty, 0, MaxDifficulty);
            practiceBots = Mathf.Clamp(practiceBots, 1, 7);
            preferredMode = Mathf.Clamp(preferredMode, 0, 1);
            ffaPrimaryOnly = Mathf.Clamp(ffaPrimaryOnly, 0, 1);
            ffaFreeSwitch = Mathf.Clamp(ffaFreeSwitch, 0, 1);
            teamChoice = Mathf.Clamp(teamChoice, 0, 2);
            tdmGoal = Mathf.Clamp(tdmGoal, 15, 50);
            sniperFireMode = Mathf.Clamp(sniperFireMode, 0, 1);
            crouchMode = Mathf.Clamp(crouchMode, 0, 1);
            preferredPrimary = Mathf.Clamp(preferredPrimary, 0, PrimaryCount - 1);
            sensitivity = SafePreference(sensitivity, .105f, .025f, .30f);
            baseFov = SafePreference(baseFov, 68, 58, 85);
            volume = SafePreference(volume, .62f, 0, 1);
            playerName = CleanName(playerName);
            address = SafeAddress(address);
            customRelay = (customRelay ?? "").Trim();
            EasyTierBridge.CustomRelay = customRelay;
            PlayerPrefs.SetInt("stage", choice);
            PlayerPrefs.SetInt("skill", difficulty);
            PlayerPrefs.SetInt("opponents", practiceBots);
            PlayerPrefs.SetInt("matchMode", preferredMode);
            PlayerPrefs.SetInt("ffaPrimaryOnly", ffaPrimaryOnly);
            PlayerPrefs.SetInt("ffaFreeSwitch", ffaFreeSwitch);
            PlayerPrefs.SetInt("teamChoice", teamChoice);
            PlayerPrefs.SetInt("tdmGoal", tdmGoal);
            PlayerPrefs.SetInt("sniperFireMode", sniperFireMode);
            PlayerPrefs.SetInt("crouchMode", crouchMode);
            PlayerPrefs.SetInt("primaryGun", preferredPrimary);
            PlayerPrefs.SetString("callsign", playerName);
            PlayerPrefs.SetString("address", address);
            PlayerPrefs.SetString("customRelay", customRelay);
            PlayerPrefs.SetFloat("sens", sensitivity);
            PlayerPrefs.SetFloat("gain", volume);
            PlayerPrefs.SetFloat("fov", baseFov);
            SaveVideo();
            SaveAccessibilitySettings();
            try { PlayerPrefs.Save(); }
            catch (Exception) { Debug.LogWarning("[Skybreak] Settings save skipped"); }
        }
        void CompleteFirstRun(bool begin)
        {
            firstRunIntro = false;
            firstRunStep = 0;
            if (!testing) { PlayerPrefs.SetInt("introSeen", 1); PlayerPrefs.Save(); }
            if (begin) Begin(false);
        }
        void ReplayFirstRun()
        {
            firstRunStep = 0;
            firstRunIntro = true;
            panel = Panel.Main;
            sound?.Cue("click");
        }
        void Home(string reason = "")
        {
            StopBattleRecord(string.IsNullOrEmpty(reason) ? "home" : reason);
            Disconnect();
            foreach (var p in roster) { nav.Forget(p.id); Destroy(p.body.gameObject); }
            roster.Clear(); me = null; feed.Clear(); combatFeedback.ResetAll();
            ClearGrenades(); effects.ClearAll(); grenadeArc?.Hide();
            teamScore[0] = teamScore[1] = 0;
            if (client || campaignStage >= 0) goal = 12;
            campaignStage = -1;
            matchMode = preferredMode;
            SelectStage(choice);
            phase = Phase.Home; panel = Panel.Main; pause = false; mapOpen = false; client = hosting = false;
            streakBannerUntil = 0f; streakBannerCount = 0;
            assistUntil = 0f; shutdownUntil = 0f; assistVictim = ""; shutdownVictim = ""; lastKillShutdown = false;
            sniperReleaseArmed = sniperFiredThisScope = aimingTeammate = grenadeCharging = false;
            grenadeCharge = lastThrowCharge = 0f; gun?.ThrowPrep(0f);
            CancelInspect();
            killerId = -1;
            ResetMenuRebind();
            mouseTurn = Vector2.zero; feel.Reset();
            notice = reason;
            gun.gameObject.SetActive(false); gunCam.enabled = false;
            CursorMode(false); sound.Menu(true);
            MenuCamera();
        }
        void MenuCamera()
        {
            Vector3 eye = new Vector3(17.6f, 9.18f, -16);
            view.transform.position = eye;
            view.transform.LookAt(new Vector3(-4, 3.55f, -1));
            view.fieldOfView = 52;
            if (stage != 0 || scenario == "detail") StageCamera();
        }
        int PickFaction(int preference)
        {
            if (matchMode == 0) return nextId & 1;
            if (preference == 1) return 0;
            if (preference == 2) return 1;
            int blue = 0, orange = 0;
            foreach (var p in roster)
            {
                if (p.faction == 0) blue++; else orange++;
            }
            return blue <= orange ? 0 : 1;
        }
        void BeginCampaign(int stageIndex)
        {
            stageIndex = Mathf.Clamp(stageIndex, 0, Campaign.Stages.Length - 1);
            var cfg = Campaign.Stages[stageIndex];
            Home(); Save();
            campaignStage = stageIndex;
            matchMode = 0;
            matchFfaRule = 0;
            choice = cfg.mapIndex;
            SelectStage(choice);
            if (starts == null || starts.Length < 2) { Home("场地资源不完整，请重新选择关卡"); return; }
            if (!navReady) { nav.Bake(starts); navReady = true; }
            matchDifficulty = cfg.difficulty;
            goal = cfg.killGoal;
            hosting = false;
            sound.Menu(false);
            nextId = 0; round = 0;
            me = AddPilot(++nextId, playerName, false, -1, 0);
            for (int i = 0; i < cfg.botCount; i++) AddPilot(++nextId, FreeCallsign(), true, -1, 1);
            Restart();
            Debug.Log("[Skybreak] Campaign stage=" + stageIndex + " map=" + cfg.mapIndex + " bots=" + cfg.botCount + " diff=" + cfg.difficulty + " goal=" + cfg.killGoal);
        }
        void Begin(bool host)
        {
            Home(); Save(); hosting = host;
            if (starts == null || starts.Length < 2) { Home("场地资源不完整，请重新选择战场"); return; }
            if (!navReady) { nav.Bake(starts); navReady = true; }
            int opponents = host ? botCount : practiceBots;
            matchMode = preferredMode;
            matchFfaRule = matchMode == 0 ? CurrentFfaRuleBits : 0;
            if (campaignStage < 0)
            {
                goal = matchMode == 1 ? tdmGoal : 12;
                matchDifficulty = difficulty;
            }
            if (host && !OpenHost()) return;
            sound.Menu(false);
            nextId = 0; round = 0;
            me = AddPilot(++nextId, playerName, false, -1, PickFaction(teamChoice));
            for (int i = 0; i < opponents; i++) AddPilot(++nextId, FreeCallsign(), true, -1, PickFaction(0));
            if (hosting) StartBattleRecord();
            Restart();
            Debug.Log("[Skybreak] " + (host ? "Hosting" : "Practice") + " mode=" + matchMode + " bots=" + opponents + " map starts=" + starts.Length + " stage=" + stage);
        }
        string FreeCallsign()
        {
            foreach (string code in Callsigns)
                if (!roster.Exists(p => p.name == code)) return code;
            return "BOT-" + (nextId + 1);
        }
        Pilot AddPilot(int id, string name, bool bot, int peer, int faction = -1)
        {
            int assigned = faction >= 0 ? (faction & 1) : PickFaction(0);
            var obj = new GameObject(name); obj.layer = 9;
            var p = new Pilot { id = id, name = name, bot = bot, peer = peer, faction = assigned, body = obj.transform, brain = new Brain() };
            p.motor = obj.AddComponent<CharacterController>();
            p.motor.radius = .36f; p.motor.height = 1.8f; p.motor.center = new Vector3(0, .90f, 0);
            p.motor.stepOffset = .32f; p.motor.skinWidth = .045f; p.motor.slopeLimit = 46;
            p.motor.minMoveDistance = 0; p.motor.enabled = false;
            if (peer != -1 || bot)
            {
                var outfit = new GameObject("Armor"); outfit.transform.SetParent(p.body, false);
                p.rig = outfit.AddComponent<OperatorRig>(); p.rig.Init(id, VisualFaction(p));
                p.rig.SetFaction(VisualFaction(p), visionMode);
            }
            roster.Add(p);
            return p;
        }
        void Respawn(Pilot p)
        {
            float best = -1e8f; Vector3 pos = starts[0];
            int startBegin = 0, startEnd = starts.Length;
            // 团队模式：将 10 个安全点分为蓝端(0..4)与橙端(5..9)，优先本方出生区并叠加敌我距离权重防止堵门背刺
            bool useTeamZone = matchMode == 1 && starts.Length >= 10;
            for (int idx = startBegin; idx < startEnd; idx++)
            {
                var candidate = starts[idx];
                float value = Rand(0, 2.2f), nearestEnemy = 48f, nearestAlly = 48f;
                if (useTeamZone)
                {
                    bool inHomeZone = (p.faction == 0 && idx < 5) || (p.faction == 1 && idx >= 5);
                    value += inHomeZone ? 10.5f : -6.0f;
                }
                foreach (var other in roster)
                {
                    if (other == p || !other.Alive) continue;
                    float d = Vector3.Distance(other.Pos, candidate);
                    if (IsTeammate(p, other))
                    {
                        nearestAlly = Mathf.Min(nearestAlly, d);
                        if (d < 2.2f) value -= 4f; // 避免与队友完全重叠
                    }
                    else
                    {
                        nearestEnemy = Mathf.Min(nearestEnemy, d);
                        if (d < 20f && !Physics.Linecast(other.Eye, candidate + Vector3.up * 1.55f, 1, QueryTriggerInteraction.Ignore))
                            value -= 9f;
                    }
                }
                value += nearestEnemy + (useTeamZone ? Mathf.Min(nearestAlly, 10f) * 0.15f : 0f);
                if (value > best) { pos = candidate; best = value; }
            }
            p.held = p.heldAlt = p.tap = p.grounded = false; p.jump.Reset(); p.slide.Reset(); p.life++; p.hp = 100;
            p.crouch = false; p.crouchBlend = 0f;
            p.motor.height = StandHeight; p.motor.center = new Vector3(0, StandHeight * .5f, 0);
            for (int w = 0; w < Weapons; w++)
            {
                p.clip[w] = IsGrenade(w) ? (IsFfaPrimaryOnly ? 0 : 1) : Mag[w];
                p.stock[w] = (IsMelee(w) || IsGrenade(w)) ? 0 : Mag[w] * (w == 1 ? 5 : 4);
                p.weaponCool[w] = 0f;
            }
            if (p.bot)
            {
                if (campaignStage >= 0)
                {
                    var pool = Campaign.Stages[campaignStage].botLoadout;
                    p.primaryGun = Mathf.Clamp(pool[(p.id - 2 + pool.Length) % pool.Length], 0, PrimaryCount - 1);
                }
                else
                {
                    p.primaryGun = (p.id + 2) % PrimaryCount; // 一条命锁定一把主枪（0..4 轮换），不空手出生
                }
            }
            else if (p == me)
            {
                p.primaryGun = Mathf.Clamp(preferredPrimary, 0, PrimaryCount - 1);
            }
            else
            {
                if (p.queuedPrimary >= 0) { p.primaryGun = Mathf.Clamp(p.queuedPrimary, 0, PrimaryCount - 1); p.queuedPrimary = -1; }
                else p.primaryGun = Mathf.Clamp(p.primaryGun, 0, PrimaryCount - 1);
            }
            p.gun = p.primaryGun;
            p.shield = 2.1f; p.respawn = p.reload = p.fall = p.sinceHurt = p.streak = 0;
            p.ClearAssists();
            p.cool = .28f; p.move = Vector3.zero; p.pace = 0; p.sprint = p.focus = false;
            if (p == me && p.life == 1 && round == 1 && starts.Length >= 7 && !useTeamZone) pos = starts[6];
            p.Place(pos + Vector3.up * .08f);
            p.yaw = Mathf.Atan2(-pos.x, -pos.z) * Mathf.Rad2Deg; p.pitch = 0;
            p.command = new Intent { yaw = p.yaw, gun = p.gun };
            p.brain = new Brain(); nav.Forget(p.id);
            effects.Spawn(pos);
            if (hosting) RecordSpawn(p);
            if (p == me) FreshLife(p);
        }
        void FreshLife(Pilot p)
        {
            selected = p.gun; lastWeapon = selected == WeaponKnife ? p.primaryGun : WeaponKnife;
            ad = focusPhase = swapDelay = damageFx = hitFx = fragFx = 0;
            killer = ""; killerId = -1; mapOpen = false;
            streakBannerUntil = 0f; streakBannerCount = 0;
            assistUntil = 0f; shutdownUntil = 0f; assistVictim = ""; shutdownVictim = ""; lastKillShutdown = false;
            grenadeArc?.Hide();
            sniperReleaseArmed = sniperFiredThisScope = aimingTeammate = crouchToggled = false;
            CancelInspect();
            combatFeedback.ResetAll();
            respawnFade = p.life > 1 ? .22f : 0;
            predictedShot = aimBloom = 0; p.jump.Reset(); p.slide.Reset(); feel.Reset(); ResetInputClock();
            mouseGuard = Time.unscaledTime + .16f; sound.Cue("spawn");
        }
        void Restart()
        {
            phase = Phase.Match; remaining = RoundLength; winner = ""; round++; feed.Clear(); combatFeedback.ResetAll();
            mapOpen = false; streakBannerUntil = 0f; streakBannerCount = 0;
            assistUntil = 0f; shutdownUntil = 0f; assistVictim = ""; shutdownVictim = ""; lastKillShutdown = false;
            teamScore[0] = teamScore[1] = 0;
            teamIntro = (matchMode == 1 && !testing) ? TeamIntroSeconds : 0f;
            ClearGrenades(); effects.ClearAll(); grenadeArc?.Hide();
            foreach (var p in roster)
            {
                p.hp = p.kills = p.deaths = p.assists = 0;
                p.shotsFired = p.shotsHit = p.headKills = p.bestStreak = p.damageDealt = 0;
                p.ClearAssists();
            }
            CancelInspect();
            ResetPodiumSummaryCache();
            RecordRoundStart();
            foreach (var p in roster) Respawn(p);
            RefreshTeamVisuals();
            // The podium and menu paths can return before the normal end-of-frame Present.
            // Publish spawn poses to both cameras in the same frame as the round change.
            mouseTurn = Vector2.zero;
            Present(0);
            CursorMode(!pause); readyNotice = 4; packetTimer = MatchSnapshotPeriod;
            SendSnapshot();
        }
        static bool TiedForFirst(List<Pilot> ordered) =>
            ordered.Count > 1 && ordered[0].kills == ordered[1].kills && ordered[0].deaths == ordered[1].deaths;
        void Finish()
        {
            var ordered = Ranks(); var first = ordered[0];
            bool tie = TiedForFirst(ordered);
            if (campaignStage >= 0)
            {
                var cfg = Campaign.Stages[campaignStage];
                bool overDeaths = cfg.maxDeaths > 0 && me != null && me.deaths > cfg.maxDeaths;
                bool cleared = !overDeaths && !tie && first == me;
                if (overDeaths)
                {
                    campaignLastStars = 0;
                    winner = "挑战失败（阵亡超限）";
                }
                else if (cleared)
                {
                    int stars = Campaign.RecordClear(campaignStage, me.deaths, RoundLength - remaining, RoundLength);
                    campaignLastStars = stars;
                    winner = me.name + " · 通关 " + new string('★', stars) + new string('☆', 3 - stars);
                }
                else
                {
                    campaignLastStars = 0;
                    winner = tie ? "平局（未通关）" : "挑战失败";
                }
                phase = Phase.Podium; remaining = Intermission; pause = false; mapOpen = false; panel = Panel.Main; packetTimer = .45f;
                CursorMode(false); sound.Cue(cleared ? "victory" : "down");
                RecordRoundEnd();
                Debug.Log("[Skybreak] Campaign " + campaignStage + " cleared=" + cleared + " winner=" + winner);
                SendSnapshot();
                return;
            }
            if (matchMode == 1)
            {
                bool teamTie = teamScore[0] == teamScore[1];
                int winTeam = teamScore[0] > teamScore[1] ? 0 : 1;
                winner = teamTie ? "平局" : (winTeam == 0 ? "蓝队获胜" : "橙队获胜");
                phase = Phase.Podium; remaining = Intermission; pause = false; mapOpen = false; panel = Panel.Main; packetTimer = .45f;
                CursorMode(false); if (!teamTie && me != null) sound.Cue(me.faction == winTeam ? "victory" : "down");
                RecordRoundEnd();
                Debug.Log("[Skybreak] TDM Round " + round + " blue=" + teamScore[0] + " orange=" + teamScore[1]);
                SendSnapshot();
                return;
            }
            winner = tie ? "平局" : first.name;
            phase = Phase.Podium; remaining = Intermission; pause = false; mapOpen = false; panel = Panel.Main; packetTimer = .45f;
            CursorMode(false); if (!tie) sound.Cue(first == me ? "victory" : "down");
            RecordRoundEnd();
            Debug.Log("[Skybreak] Round " + round + " winnerSlot=" + first.id + " kills=" + first.kills);
            SendSnapshot();
        }
        List<Pilot> Ranks() => roster.OrderByDescending(p => p.kills).ThenBy(p => p.deaths).ThenBy(p => p.id).ToList();
        void SelectWeapon(int next)
        {
            next = Mathf.Clamp(next, 0, Weapons - 1);
            if (me != null)
            {
                if (IsFfaPrimaryOnly && !IsPrimary(next)) return;
                if (IsPrimary(next) && !IsFfaFreeSwitch) next = Mathf.Clamp(me.primaryGun, 0, PrimaryCount - 1);
                if (IsGrenade(next) && me.clip[WeaponGrenade] <= 0) return;
            }
            if (next == selected) return;
            CancelInspect();
            lastWeapon = selected;
            selected = next;
            sniperReleaseArmed = sniperFiredThisScope = grenadeCharging = false;
            grenadeCharge = 0f; gun?.ThrowPrep(0f);
            ApplyWeaponSkin();
        }
        int SlotIndexOf(Pilot p, int weapon)
        {
            if (IsFfaFreeSwitch)
            {
                if (IsPrimary(weapon)) return Mathf.Clamp(weapon, 0, PrimaryCount - 1);
                if (weapon == WeaponPistol) return 5;
                if (weapon == WeaponKnife) return 6;
                return 7;
            }
            if (IsPrimary(weapon)) return 0;
            if (weapon == WeaponPistol) return 1;
            if (weapon == WeaponKnife) return 2;
            return 3;
        }
        int WeaponOfSlot(Pilot p, int slot)
        {
            if (IsFfaFreeSwitch) return Mathf.Clamp(slot, 0, Weapons - 1);
            if (slot == 0) return Mathf.Clamp(p.primaryGun, 0, PrimaryCount - 1);
            if (slot == 1) return WeaponPistol;
            if (slot == 2) return WeaponKnife;
            return WeaponGrenade;
        }
        Intent ReadControls(Pilot p)
        {
            var c = new Intent { yaw = p.yaw, pitch = p.pitch, gun = selected };
            mouseTurn = Vector2.zero;
            if (pause || !p.Alive)
            {
                sniperReleaseArmed = false;
#if UNITY_ANDROID || UNITY_IOS
                if (pause) TouchControls.Reset();
#endif
                return c;
            }
#if !UNITY_ANDROID && !UNITY_IOS
            if (Time.unscaledTime < mouseGuard) { sniperReleaseArmed = false; return c; }
#endif
            if (driver) return Drive(p);
#if UNITY_ANDROID || UNITY_IOS
            TouchControls.Sample(true);
            if (TouchControls.PausePressed) { Pause(true); return c; }
            if (TouchControls.GrenadePressed && !IsFfaPrimaryOnly && p.clip[WeaponGrenade] > 0)
            {
                SelectWeapon(WeaponGrenade);
                swapDelay = .12f;
            }
            if (TouchControls.SwapPressed && swapDelay <= 0)
            {
                int slotCount = IsFfaFreeSwitch ? (IsFfaPrimaryOnly ? PrimaryCount : (p.clip[WeaponGrenade] > 0 ? 8 : 7)) : (IsFfaPrimaryOnly ? 1 : (p.clip[WeaponGrenade] > 0 ? 4 : 3));
                if (slotCount > 1)
                {
                    int curSlot = Mathf.Clamp(SlotIndexOf(p, selected), 0, slotCount - 1);
                    int nextSlot = (curSlot + 1) % slotCount;
                    SelectWeapon(WeaponOfSlot(p, nextSlot));
                    swapDelay = .12f;
                }
            }
#endif
            if (IsFfaFreeSwitch)
            {
                if (primary.WasPressedThisFrame()) SelectWeapon(0);
                if (second.WasPressedThisFrame()) SelectWeapon(1);
                if (third.WasPressedThisFrame()) SelectWeapon(2);
                if (fourth.WasPressedThisFrame()) SelectWeapon(3);
                if (fifth != null && fifth.WasPressedThisFrame()) SelectWeapon(4);
                if (!IsFfaPrimaryOnly)
                {
                    if (sixth != null && sixth.WasPressedThisFrame()) SelectWeapon(WeaponPistol);
                    if (seventh != null && seventh.WasPressedThisFrame()) SelectWeapon(WeaponKnife);
                    if (eighth != null && eighth.WasPressedThisFrame()) SelectWeapon(WeaponGrenade);
                }
            }
            else
            {
                if (primary.WasPressedThisFrame()) SelectWeapon(p.primaryGun);
                if (!IsFfaPrimaryOnly)
                {
                    if (second.WasPressedThisFrame()) SelectWeapon(WeaponPistol);
                    if (third.WasPressedThisFrame()) SelectWeapon(WeaponKnife);
                    if (fourth.WasPressedThisFrame()) SelectWeapon(WeaponGrenade);
                }
            }
            if (quickSwitch.WasPressedThisFrame())
            {
                if (IsFfaPrimaryOnly && !IsFfaFreeSwitch) { }
                else if (IsFfaPrimaryOnly)
                {
                    int target = IsPrimary(lastWeapon) && lastWeapon != selected ? lastWeapon : (selected + 1) % PrimaryCount;
                    SelectWeapon(target);
                }
                else
                {
                    int target = lastWeapon == selected ? (selected == WeaponKnife ? p.primaryGun : WeaponKnife) : lastWeapon;
                    if (IsGrenade(target) && p.clip[WeaponGrenade] <= 0) target = selected == p.primaryGun ? WeaponKnife : p.primaryGun;
                    SelectWeapon(target);
                }
            }
            float scroll = wheel.ReadValue<float>();
            if (Mathf.Abs(scroll) > .01f && swapDelay <= 0)
            {
                int slotCount = IsFfaFreeSwitch ? (IsFfaPrimaryOnly ? PrimaryCount : (p.clip[WeaponGrenade] > 0 ? 8 : 7)) : (IsFfaPrimaryOnly ? 1 : (p.clip[WeaponGrenade] > 0 ? 4 : 3));
                if (slotCount > 1)
                {
                    int curSlot = Mathf.Clamp(SlotIndexOf(p, selected), 0, slotCount - 1);
                    int nextSlot = (curSlot + slotCount + (scroll > 0 ? -1 : 1)) % slotCount;
                    SelectWeapon(WeaponOfSlot(p, nextSlot));
                    swapDelay = .12f;
                }
            }
            float currentFov = FeelSpring.AdsFov(baseFov, zoomAmount, ad, p.gun, WeaponOpticOf(p.gun));
            float adsScale = FeelSpring.AdsSensitivityScale(baseFov, currentFov, adsMultiplier, ad);
#if UNITY_ANDROID || UNITY_IOS
            var lookDev = look.activeControl?.device;
            if (lookDev is Gamepad)
                mouseTurn = look.ReadValue<Vector2>() * (210f * Dt) * adsScale;
            else if (lookDev is Mouse && !TouchControls.HasActiveTouch)
                mouseTurn = look.ReadValue<Vector2>() * sensitivity * adsScale;
            else
                mouseTurn = Vector2.zero;
            if (TouchControls.IsActive) mouseTurn += TouchControls.LookDelta * sensitivity * adsScale;
#else
            float lookScale = look.activeControl?.device is Gamepad ? 210f * Dt : sensitivity;
            mouseTurn = look.ReadValue<Vector2>() * lookScale * adsScale;
#endif
            c.yaw = Mathf.Repeat(p.yaw + mouseTurn.x, 360);
            c.pitch = Mathf.Clamp(p.pitch - mouseTurn.y, -85, 85);
            c.axis = Vector2.ClampMagnitude(walk.ReadValue<Vector2>(), 1);
#if UNITY_ANDROID || UNITY_IOS
            if (TouchControls.IsActive) c.axis = Vector2.ClampMagnitude(c.axis + TouchControls.Axis, 1f);
#endif
            c.gun = selected; c.jump = jump.WasPressedThisFrame();
#if UNITY_ANDROID || UNITY_IOS
            c.jump |= TouchControls.JumpPressed;
#endif
            if (crouchMode == 1)
            {
                if (crouchAction != null && crouchAction.WasPressedThisFrame()) crouchToggled = !crouchToggled;
                if (c.jump || (run.WasPressedThisFrame() && c.axis.y > .1f)) crouchToggled = false;
                c.crouch = crouchToggled;
            }
            else
            {
                c.crouch = crouchAction != null && crouchAction.IsPressed();
            }
#if UNITY_ANDROID || UNITY_IOS
            c.crouch |= TouchControls.Crouch;
#endif
#if UNITY_ANDROID || UNITY_IOS
            bool allowExtFire = fire.activeControl?.device is Gamepad || (fire.activeControl?.device is Mouse && !TouchControls.HasActiveTouch);
            bool allowExtScope = scope.activeControl?.device is Gamepad || (scope.activeControl?.device is Mouse && !TouchControls.HasActiveTouch);
            bool rawFire = (allowExtFire && (fire.IsPressed() || fire.WasPressedThisFrame())) || TouchControls.Fire;
            bool rawScope = (allowExtScope && scope.IsPressed()) || TouchControls.Scope;
            bool rawReload = reload.WasPressedThisFrame() || TouchControls.ReloadPressed;
#else
            bool rawFire = fire.IsPressed() || fire.WasPressedThisFrame();
            bool rawScope = scope.IsPressed();
            bool rawReload = reload.WasPressedThisFrame();
#endif
            c.reload = !IsMelee(c.gun) && !IsGrenade(c.gun) && rawReload;

            // SR-9 狙击开火模式：「右键松手开火」安全状态机
            if (c.gun == WeaponSniper && p.gun == WeaponSniper && sniperFireMode == 1)
            {
                if (c.reload || p.reload > 0)
                {
                    sniperReleaseArmed = sniperFiredThisScope = false;
                }
                else if (rawScope)
                {
                    if (!sniperReleaseArmed && !sniperFiredThisScope && p.cool <= .15f)
                        sniperReleaseArmed = true;
                    if (fire.WasPressedThisFrame())
                    {
                        c.attack = true;
                        sniperFiredThisScope = true;
                        sniperReleaseArmed = false;
                    }
                    c.focus = true;
                }
                else
                {
                    if (sniperReleaseArmed && !sniperFiredThisScope && p.cool <= .05f && p.clip[WeaponSniper] > 0)
                    {
                        // 松开右键当帧以开镜零散布精度自动开火
                        c.attack = true;
                        c.focus = true;
                    }
                    else
                    {
                        c.attack = rawFire;
                        c.focus = false;
                    }
                    sniperReleaseArmed = sniperFiredThisScope = false;
                }
            }
            else if (IsGrenade(c.gun) && p.gun == WeaponGrenade && !testing)
            {
                sniperReleaseArmed = sniperFiredThisScope = false;
                bool holding = (rawFire || rawScope) && p.cool <= 0f && p.clip[WeaponGrenade] > 0;
                if (holding)
                {
                    if (!grenadeCharging)
                    {
                        grenadeCharging = true;
                        grenadeLob = rawScope && !rawFire;
                        grenadeCharge = 0f;
                    }
                    grenadeCharge = Mathf.MoveTowards(grenadeCharge, 1f, Dt * 1.45f);
                    gun?.ThrowPrep(grenadeCharge);
                    c.attack = false;
                    c.focus = false;
                }
                else if (grenadeCharging)
                {
                    lastThrowCharge = grenadeCharge;
                    c.attack = !grenadeLob;
                    c.focus = grenadeLob;
                    grenadeCharging = false;
                    grenadeCharge = 0f;
                    gun?.ThrowPrep(0f);
                }
                else
                {
                    c.attack = false;
                    c.focus = false;
                }
            }
            else
            {
                sniperReleaseArmed = sniperFiredThisScope = false;
                if (grenadeCharging) { grenadeCharging = false; grenadeCharge = 0f; gun?.ThrowPrep(0f); }
                c.attack = rawFire;
                c.focus = rawScope;
            }
            c.sprint = !c.crouch && (run.IsPressed()
#if UNITY_ANDROID || UNITY_IOS
                || TouchControls.Sprint
#endif
                ) && c.axis.y > 0 && (IsMelee(c.gun) || IsGrenade(c.gun) || (!c.focus && !c.attack));
            // 武器检视触发与即刻打断：开火/开镜/换弹/蓄雷均立即归零检视，绝不延迟射击
            if (c.attack || c.focus || c.reload || rawFire || rawScope || rawReload || p.reload > 0f || grenadeCharging)
            {
                CancelInspect();
            }
            else if (inspect.WasPressedThisFrame() && swapDelay <= 0f && focusPhase <= .05f)
            {
                inspectRemain = IsMelee(p.gun) ? KnifeInspectDuration : GunInspectDuration;
                gun.Inspect();
                if (IsMelee(p.gun)) sound.Cue("butterfly");
            }
            return c;
        }
        void Update()
        {
            if (actions == null) return;
            UpdateVideo();
#if UNITY_ANDROID || UNITY_IOS
            if (!playing || pause || phase == Phase.Podium)
            {
                TouchControls.Reset();
                SampleMenuTouch();
            }
            else
            {
                ResetMenuTouch();
            }
#endif
            if (phase == Phase.Home && !pause && (!firstRunIntro || testing)) MapShortcut();
            if (phase == Phase.Home && panel == Panel.Main && firstRunIntro && !testing)
            {
                if (escape.WasPressedThisFrame()) { CompleteFirstRun(false); return; }
                if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
                {
                    sound?.Cue("click");
                    if (firstRunStep < 5) firstRunStep++; else CompleteFirstRun(false);
                    return;
                }
                if (enter.WasPressedThisFrame())
                {
                    sound?.Cue("click");
                    if (firstRunStep < 5) firstRunStep++; else CompleteFirstRun(true);
                    return;
                }
            }
            if (escape.WasPressedThisFrame())
            {
                bool consumed = false;
                ConsumeRebindEscape(ref consumed);
                if (!consumed)
                {
                    if (phase == Phase.Match && mapOpen) { mapOpen = false; sound?.Cue("click"); }
                    else if (phase == Phase.Match && panel == Panel.Main) Pause(!pause);
                    else if (panel != Panel.Main) { if (panel == Panel.Settings) Save(); ResetMenuRebind(); panel = Panel.Main; }
                    else if (phase != Phase.Home) Home();
                }
            }
            if (phase == Phase.Match && !pause && me != null && me.Alive && !InTeamIntro &&
                Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
            {
                mapOpen = !mapOpen;
                sound?.Cue("click");
            }
            if (phase == Phase.Home && (panel == Panel.Main || panel == Panel.Maps) && enter.WasPressedThisFrame() && Keyboard.current?.altKey.isPressed != true) Begin(false);
            if (wire != null) NetworkTick();
            ProofTick();
            if (!playing)
            {
                if (phase == Phase.Home) SelectStage(choice);
                MenuCamera();
                UpdateArmoryPreview();
                return;
            }
            if (pause && !hosting && !client)
            {
                UpdateArmoryPreview();
                return;
            }
            float dt = Dt;
            respawnFade = Mathf.Max(0, respawnFade - dt);
            if (inspectRemain > 0f) inspectRemain = Mathf.Max(0f, inspectRemain - dt);
            swapDelay -= dt; aimBloom = Mathf.Max(0, aimBloom - dt * 3); damageFx -= dt; fragFx -= dt; hitFx -= dt; readyNotice -= dt; combatFeedback.Tick(dt);
            if (!InTeamIntro) remaining = Mathf.Max(0, remaining - Time.deltaTime);
            if (phase == Phase.Podium)
            {
                CheckBoardExit();
                if (phase != Phase.Podium) return;
                if (!client && remaining <= 0) Restart();
                else if (hosting && (packetTimer -= Time.unscaledDeltaTime) <= 0) { packetTimer = .5f; SendSnapshot(); }
                return;
            }
            if (InTeamIntro)
            {
                teamIntro = Mathf.Max(0f, teamIntro - dt);
                if (!pause)
                {
                    var kb = Keyboard.current;
                    int pick = kb == null ? -1 : kb.digit1Key.wasPressedThisFrame ? 0 : kb.digit2Key.wasPressedThisFrame ? 1 : kb.digit3Key.wasPressedThisFrame ? 2 : kb.digit4Key.wasPressedThisFrame ? 3 : kb.digit5Key.wasPressedThisFrame ? 4 : -1;
#if UNITY_ANDROID || UNITY_IOS
                    TouchControls.Sample(true);
                    if (TouchControls.PausePressed) { Pause(true); return; }
                    if (pick < 0 && TouchControls.SwapPressed && swapDelay <= 0)
                    {
                        pick = (me.primaryGun + 1) % PrimaryCount;
                        swapDelay = .12f;
                    }
#endif
                    if (pick < 0 && swapDelay <= 0)
                    {
                        float scroll = wheel.ReadValue<float>();
                        if (Mathf.Abs(scroll) > .01f)
                        {
                            pick = (me.primaryGun + PrimaryCount + (scroll > 0 ? -1 : 1)) % PrimaryCount;
                            swapDelay = .12f;
                        }
                    }
                    if (pick >= 0 && pick != me.primaryGun)
                    {
                        preferredPrimary = pick;
                        me.primaryGun = pick;
                        me.gun = pick;
                        selected = pick;
                        me.clip[pick] = Mag[pick];
                        me.stock[pick] = Mag[pick] * 4;
                        Save();
                        if (client) SendLoadout(pick);
                        sound.Cue("click");
                    }
                }
                me.shield = Mathf.Max(me.shield, 2.1f);
                if (hosting && (packetTimer -= dt) <= 0f) { packetTimer = MatchSnapshotPeriod; SendSnapshot(); }
                if (teamIntro <= 0f) sound.Cue("spawn");
                Present(dt);
                return;
            }
            if (!me.Alive && !pause && !testing)
            {
                var kb = Keyboard.current;
                int pick = kb == null ? -1 : kb.digit1Key.wasPressedThisFrame ? 0 : kb.digit2Key.wasPressedThisFrame ? 1 : kb.digit3Key.wasPressedThisFrame ? 2 : kb.digit4Key.wasPressedThisFrame ? 3 : kb.digit5Key.wasPressedThisFrame ? 4 : -1;
#if UNITY_ANDROID || UNITY_IOS
                TouchControls.Sample(true);
                if (TouchControls.PausePressed) { Pause(true); return; }
                if (pick < 0 && TouchControls.SwapPressed && swapDelay <= 0)
                {
                    pick = (preferredPrimary + 1) % PrimaryCount;
                    swapDelay = .12f;
                }
#endif
                if (pick < 0 && swapDelay <= 0)
                {
                    float scroll = wheel.ReadValue<float>();
                    if (Mathf.Abs(scroll) > .01f)
                    {
                        pick = (preferredPrimary + PrimaryCount + (scroll > 0 ? -1 : 1)) % PrimaryCount;
                        swapDelay = .12f;
                    }
                }
                if (pick >= 0 && pick != preferredPrimary)
                {
                    preferredPrimary = pick;
                    Save();
                    if (client) SendLoadout(preferredPrimary);
                    sound.Cue("click");
                }
            }
            var input = ReadControls(me);
            if (client)
            {
                if (me.Alive) { Move(me, input, dt); PredictEffects(me, input, dt); }
                Submit(input);
                TickGrenades(dt);
                foreach (var p in roster) if (p != me)
                    {
                        p.body.position = Vector3.Lerp(p.Pos, p.targetPos, 1 - Mathf.Exp(-dt * 21));
                        p.yaw = Mathf.LerpAngle(p.yaw, p.targetYaw, 1 - Mathf.Exp(-dt * 21));
                        p.pitch = Mathf.LerpAngle(p.pitch, p.targetPitch, 1 - Mathf.Exp(-dt * 21));
                    }
            }
            else
            {
                me.command = input;
                foreach (var p in roster)
                {
                    if (!p.Alive) { p.respawn -= dt; if (p.respawn <= 0) Respawn(p); continue; }
                    if (p.bot) p.command = Think(p, dt);
                    if (p.peer >= 0 && Time.unscaledTime - p.lastPacket > .32f)
                        p.command = new Intent { yaw = p.yaw, pitch = p.pitch, gun = p.gun };
                    var active = p.command;
                    int life = p.life;
                    Move(p, active, dt);
                    if (life != p.life) continue;
                    RecordPoseHistory(p, Time.time);
                    active.attack |= p.tap && p.press.gun == active.gun && p.press.attack;
                    if (IsMelee(active.gun) || IsGrenade(active.gun)) active.focus |= p.tap && p.press.gun == active.gun && p.press.focus;
                    Simulate(p, active, dt);
                    p.tap = false;
                    p.command.jump = false; p.command.reload = false;
                    if (phase != Phase.Match) break;
                }
                TickGrenades(dt);
                if (phase == Phase.Match && remaining <= 0) Finish();
                if (hosting && phase == Phase.Match && (packetTimer -= dt) <= .000001f)
                {
                    packetTimer += MatchSnapshotPeriod;
                    if (packetTimer <= 0) packetTimer = MatchSnapshotPeriod;
                    SendSnapshot();
                }
            }
            Present(dt);
        }

        void Move(Pilot p, Intent input, float dt)
        {
            bool melee = IsMelee(p.gun), utility = IsGrenade(p.gun);
            bool jumped = p.jump.Step(p.grounded, input.jump, dt);
            bool startedSlide = p.slide.Step(p.grounded, input.crouch, jumped, p.move.x, p.move.z, dt, out float slideSpeed);
            if (startedSlide && p == me)
            {
                sound.Cue("slide");
                feel.AddSlideKick();
            }
            if (p.slide.JustSlideJumped)
            {
                p.move = new Vector3(p.slide.DirX, 0f, p.slide.DirZ) * p.slide.JumpBoostSpeed;
                p.slideBoostGrace = 0.28f;
            }
            else if (p.slideBoostGrace > 0f)
            {
                p.slideBoostGrace = Mathf.Max(0f, p.slideBoostGrace - dt);
            }
            bool wantCrouch = input.crouch || p.slide.Active;
            if (!wantCrouch && p.crouch)
            {
                // 起身头顶净空检测：球心 0.50m + 半径 0.30m + 距离 (StandHeight-0.80m) 恰好扫到 StandHeight(1.80m)
                if (Physics.SphereCast(p.Pos + Vector3.up * .50f, .30f, Vector3.up, out _, StandHeight - .80f, 1, QueryTriggerInteraction.Ignore))
                    wantCrouch = true;
            }
            p.crouch = wantCrouch;
            p.crouchBlend = Mathf.MoveTowards(p.crouchBlend, p.crouch ? 1f : 0f, dt * 10f);
            float h = Mathf.Lerp(StandHeight, CrouchHeight, p.crouchBlend);
            if (Mathf.Abs(p.motor.height - h) > .001f)
            {
                p.motor.height = h;
                p.motor.center = new Vector3(0f, h * .5f, 0f);
            }
            p.yaw = input.yaw; p.pitch = input.pitch; p.focus = !melee && !utility && input.focus;
            p.sprint = !p.crouch && input.sprint && (melee || utility || (!input.attack && !input.focus)) && input.axis.y > .1f;
            float speed = p.crouch ? 3.25f : p.sprint ? 8.5f : p.focus ? 3.6f : 5.95f;
            // 持蝴蝶刀或手雷小幅提升移速（+10%），人类与 AI 同等适用，零数值偏袒
            if (melee || utility) speed *= 1.10f;
            Vector3 target;
            float acceleration;
            if (p.slide.Active)
            {
                Vector3 slideDir = new Vector3(p.slide.DirX, 0f, p.slide.DirZ);
                Vector3 steer = Quaternion.Euler(0, p.yaw, 0) * new Vector3(input.axis.x, 0, 0) * 1.45f;
                target = slideDir * slideSpeed + steer;
                acceleration = 65f;
            }
            else
            {
                target = Quaternion.Euler(0, p.yaw, 0) * new Vector3(input.axis.x, 0, input.axis.y) * speed;
                if (p.slideBoostGrace > 0f)
                {
                    acceleration = p.slide.JustSlideJumped ? 0.001f : 4.5f;
                    float curHoriz = p.move.magnitude;
                    if (curHoriz > target.magnitude && target.sqrMagnitude > 0.01f)
                        target = target.normalized * curHoriz;
                }
                else
                {
                    acceleration = p.grounded ? 46f : 19f;
                }
            }
            // Integrate the accelerating segment, then coast if target speed was
            // reached partway through the frame. Keep a single controller sweep.
            var initial = p.move;
            var delta = target - initial;
            float gap = delta.magnitude;
            float ramp = Mathf.Min(dt, gap / acceleration);
            p.move = gap > acceleration * dt ? initial + delta * (acceleration * dt / gap) : target;
            var travel = p.move * dt + (initial - p.move) * (.5f * ramp);
            p.pace = p.move.magnitude / 8.5f;
            bool wasGrounded = p.grounded;
            if (p.grounded && p.fall < 0) p.fall = -2.6f;
            if (jumped) { p.fall = 7.25f; if (p == me) sound.Cue("jump"); }
            const float gravity = 23f;
            travel.y += (p.fall - .5f * gravity * dt) * dt;
            p.fall -= gravity * dt;
            var adj = p.correction * (1 - Mathf.Exp(-dt * 8)); p.correction -= adj;
            var flags = p.motor.Move(travel + adj);
            if ((flags & CollisionFlags.Above) != 0) p.fall = Mathf.Min(p.fall, 0);
            p.grounded = (flags & CollisionFlags.Below) != 0;
            if (!wasGrounded && p.grounded)
            {
                p.slideBoostGrace = 0f;
                if (p == me) feel.AddLanding(-p.fall);
            }
            if (p.Pos.y < -6 && !client) Respawn(p);
        }

        void UpdateTeammateAimCheck()
        {
            aimingTeammate = false;
            if (matchMode != 1 || me == null || !me.Alive) return;
            Vector3 origin = me.Eye, ray = me.Aim;
            float dist = 95f;
            if (Physics.Raycast(origin, ray, out var wall, 95f, 1, QueryTriggerInteraction.Ignore)) dist = wall.distance;
            for (int k = 0; k < roster.Count; k++)
            {
                var other = roster[k];
                if (!other.Alive || !IsTeammate(me, other)) continue;
                if (TestHitZones(origin, ray, other.Pos, other.yaw, dist, out _, out _, other.crouchBlend))
                {
                    aimingTeammate = true;
                    return;
                }
            }
        }

        partial void SetArmoryBackdrop(bool visible);

        void UpdateArmoryPreview()
        {
            if (gun == null || gunCam == null) return;
            if (ShowingArmoryPreview)
            {
                int w = page == 4 ? armoryWeapon : (me != null ? me.gun : armoryWeapon);
                if (!gun.gameObject.activeSelf) gun.gameObject.SetActive(true);
                if (!gunCam.enabled) gunCam.enabled = true;
                gunCam.fieldOfView = 46f;
                SetArmoryBackdrop(true);
                gun.SetSkin(WeaponSkinKeyOf(w));
                gun.SetOptic(w, WeaponOpticOf(w));
                if (!previewDragging) previewYaw = Mathf.Repeat(previewYaw + Time.unscaledDeltaTime * 9f, 360f);
                gun.Showcase(w, previewYaw, previewPitch, previewZoom);
            }
            else
            {
                SetArmoryBackdrop(false);
                if (phase == Phase.Home)
                {
                    previewDragging = false;
                    if (gun.gameObject.activeSelf) gun.gameObject.SetActive(false);
                    if (gunCam.enabled) gunCam.enabled = false;
                }
            }
        }
        void Present(float dt)
        {
            foreach (var p in roster)
            {
                p.body.rotation = Quaternion.Euler(0, p.yaw, 0);
                if (p.rig != null) p.rig.Pose(p.pitch, p.pace, p.Alive, p.gun, p.shield > 0, p.crouch);
                if (p.Alive && (!p.crouch || p.pace > .26f) && p.pace > .18f && (p.grounded || (client && p != me)) && (p.steps -= dt) <= 0)
                {
                    p.steps = p.crouch ? Mathf.Lerp(.70f, .44f, p.pace) : Mathf.Lerp(.52f, .26f, p.pace); sound.Step(p.Pos, p == me, p.crouch);
                }
            }
            if (ShowingArmoryPreview) { grenadeArc?.Hide(); UpdateArmoryPreview(); return; }
            SetArmoryBackdrop(false);
            if (InTeamIntro && me != null)
            {
                grenadeArc?.Hide();
                gun.gameObject.SetActive(false); gunCam.enabled = false;
                if (me.rig == null)
                {
                    var outfit = new GameObject("Armor"); outfit.transform.SetParent(me.body, false);
                    me.rig = outfit.AddComponent<OperatorRig>(); me.rig.Init(me.id, VisualFaction(me));
                }
                if (!me.rig.gameObject.activeSelf) me.rig.gameObject.SetActive(true);
                me.rig.SetFaction(VisualFaction(me), visionMode);
                me.rig.Pose(0f, 0f, true, me.gun, false, false);
                float orbit = me.yaw + 180f + Mathf.Sin((TeamIntroSeconds - teamIntro) * .55f) * 24f;
                Vector3 focus = me.Pos + Vector3.up * 1.24f;
                Vector3 dir = Quaternion.Euler(8f, orbit, 0f) * -Vector3.forward;
                Vector3 camPos = focus + dir * 2.55f;
                if (Physics.Raycast(focus, dir, out var hit, 2.55f, 1, QueryTriggerInteraction.Ignore))
                    camPos = focus + dir * Mathf.Max(.45f, hit.distance - .24f);
                view.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((focus - camPos).normalized));
                view.fieldOfView = baseFov;
                return;
            }
            if (me != null && me.rig != null && me.rig.gameObject.activeSelf) me.rig.gameObject.SetActive(false);
            gun.gameObject.SetActive(me.Alive); gunCam.enabled = me.Alive;
            if (!me.Alive)
            {
                grenadeArc?.Hide();
                // 死亡后视角平滑阻尼拉向击杀者并轻微推焦，始终保持水平无滚转（服从极简动态设置）
                if (killerId > 0)
                {
                    var k = ById(killerId);
                    if (k != null && k.Alive) killerLastPos = k.Eye;
                    Vector3 deathEye = me.Pos + Vector3.up * 1.18f;
                    Vector3 toKiller = killerLastPos - deathEye;
                    if (toKiller.sqrMagnitude > .01f)
                    {
                        var desired = Quaternion.LookRotation(toKiller.normalized).eulerAngles;
                        float damp = 1f - Mathf.Exp(-dt * 6.5f);
                        killcamYaw = Mathf.LerpAngle(killcamYaw, desired.y, damp);
                        killcamPitch = Mathf.Clamp(Mathf.LerpAngle(killcamPitch, Mathf.DeltaAngle(0, desired.x), damp), -75f, 75f);
                    }
                    view.transform.SetPositionAndRotation(deathEye, Quaternion.Euler(killcamPitch, killcamYaw, 0f));
                    if (zoomAmount > 0f && weaponMotion > 0f)
                    {
                        killcamZoom = Mathf.MoveTowards(killcamZoom, 1f, dt * 1.2f);
                        view.fieldOfView = Mathf.Lerp(baseFov, Mathf.Max(42f, baseFov - 10f), killcamZoom * killcamZoom * (3f - 2f * killcamZoom));
                    }
                    else
                    {
                        view.fieldOfView = baseFov;
                    }
                }
                return;
            }
            UpdateTeammateAimCheck();
            bool wantScope = !IsMelee(me.gun) && !IsGrenade(me.gun) && me.focus && me.reload <= 0 && !(me.gun == WeaponSniper && me.cool > .15f);
            focusPhase = Mathf.MoveTowards(focusPhase, wantScope ? 1 : 0, dt * (me.gun == WeaponSniper ? 6.8f : 5.8f));
            ad = focusPhase * focusPhase * (3 - 2 * focusPhase);
            feel.Step(dt);
            float slideLateral = me.slide.Active ? Vector3.Dot(me.move, Quaternion.Euler(0, me.yaw, 0) * Vector3.right) : 0f;
            feel.StepSlideVisuals(me.slide.Active, slideLateral, dt);
            Vector3 eye = me.Eye + Vector3.up * feel.HeightOffset(weaponMotion);
            float viewPitch = Mathf.Clamp(me.pitch + feel.PitchOffset(weaponMotion), -89f, 89f);
            float slideRoll = feel.SlideRollOffset(weaponMotion, ad);
            view.transform.SetPositionAndRotation(eye, Quaternion.Euler(viewPitch, me.yaw + feel.YawOffset(weaponMotion), slideRoll));
            float targetFov = FeelSpring.AdsFov(baseFov, zoomAmount, ad, me.gun, WeaponOpticOf(me.gun)) + feel.SlideFovOffset(weaponMotion, ad);
            view.fieldOfView = Mathf.Clamp(targetFov, 18f, 120f);
            gunCam.fieldOfView = Mathf.Lerp(68, 48, ad);
            gun.SetSkin(WeaponSkinKeyOf(me.gun));
            gun.SetOptic(me.gun, WeaponOpticOf(me.gun));
            float progress = !IsMelee(me.gun) && !IsGrenade(me.gun) && me.reload > 0 ? 1 - Mathf.Clamp01(me.reload / ReloadTime[me.gun]) : -1;
            gun.Pose(me.gun, ad, me.pace, progress, mouseTurn.x, mouseTurn.y, me.sprint, feel.SlideBlend);
            if (grenadeArc != null)
            {
                bool showArc = !pause && IsGrenade(me.gun) && me.clip[WeaponGrenade] > 0;
                if (showArc)
                {
                    bool lob = grenadeCharging && grenadeLob;
                    float charge = grenadeCharging ? grenadeCharge : 0.5f;
                    Vector3 arcStart = ComputeGrenadeStart(me.Eye, me.Aim);
                    Vector3 arcVel = ComputeGrenadeVelocity(me.Aim, me.move, lob, charge);
                    grenadeArc.UpdatePreview(true, arcStart, arcVel);
                }
                else
                {
                    grenadeArc.Hide();
                }
            }
        }
    }
}
