using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PuckUltimateFrisbeeMod
{
    public enum UltimateBodyBuild : byte
    {
        AthleticMasculine = 0,
        AthleticFeminine = 1,
        HeavyDadBod = 2,
        StockyPowerhouse = 3,
        LeanSprinter = 4
    }

    public enum UltimateHairStyle : byte
    {
        None = 0,
        ShortFlow = 1,
        Ponytail = 2,
        LongFlow = 3,
        AfroCrown = 4,
        TopBun = 5,
        Mohawk = 6,
        TwinBraids = 7
    }

    public enum UltimateFacialHair : byte
    {
        None = 0,
        Mustache = 1,
        Goatee = 2,
        FullBeard = 3,
        MuttonChops = 4,
        Chinstrap = 5
    }

    public enum UltimateHeadGear : byte
    {
        None = 0,
        BackwardCap = 1,
        ForwardCap = 2,
        SunVisor = 3,
        Headband = 4,
        Beanie = 5,
        BucketHat = 6
    }

    [Serializable]
    public struct PlayerAppearanceData : IEquatable<PlayerAppearanceData>
    {
        public byte BodyBuild;
        public byte HairStyle;
        public byte FacialHair;
        public byte HeadGear;
        public byte SkinToneIndex;
        public byte HairColorIndex;

        public static PlayerAppearanceData Default => new PlayerAppearanceData
        {
            BodyBuild = (byte)UltimateBodyBuild.AthleticMasculine,
            HairStyle = (byte)UltimateHairStyle.ShortFlow,
            FacialHair = (byte)UltimateFacialHair.None,
            HeadGear = (byte)UltimateHeadGear.BackwardCap,
            SkinToneIndex = 0,
            HairColorIndex = 0
        };

        public bool Equals(PlayerAppearanceData other) =>
            BodyBuild == other.BodyBuild &&
            HairStyle == other.HairStyle &&
            FacialHair == other.FacialHair &&
            HeadGear == other.HeadGear &&
            SkinToneIndex == other.SkinToneIndex &&
            HairColorIndex == other.HairColorIndex;
    }

    public static class UltimateAppearanceManager
    {
        public const string ClientToServerMsg = "ULTIMATE/AppearanceReq";
        public const string ServerToAllMsg    = "ULTIMATE/AppearanceSync";

        private static CustomMessagingManager _registeredCmm;
        private static string _configPath;
        private static float _lastClientCheckTime;
        private static bool _hasSentInitialLocalAppearance;

        public static PlayerAppearanceData LocalAppearance = PlayerAppearanceData.Default;
        public static readonly Dictionary<ulong, PlayerAppearanceData> SyncedAppearances = new Dictionary<ulong, PlayerAppearanceData>();

        public static readonly string[] BuildNames = { "Masculine", "Feminine", "Heavy / Dad-Bod", "Stocky / Buff", "Lean Sprinter" };
        public static readonly string[] HairNames  = { "Bald / None", "Short Flow", "Ponytail", "Long Flow", "Afro Crown", "Top Bun", "Mohawk", "Twin Braids" };
        public static readonly string[] BeardNames = { "Clean Shaven", "Mustache", "Goatee", "Full Beard", "Mutton Chops", "Chinstrap" };
        public static readonly string[] GearNames  = { "None", "Backward Cap", "Forward Cap", "Sun Visor", "Sweatband", "Knit Beanie", "Bucket Hat" };

        public static readonly string[] SkinToneNames = { "Game Default", "Fair", "Warm Peach", "Light Olive", "Golden Tan", "Caramel", "Rich Umber", "Deep Espresso" };
        public static readonly Color[] SkinTonePalette =
        {
            new Color(0.92f, 0.74f, 0.60f, 1f),
            new Color(0.97f, 0.84f, 0.76f, 1f),
            new Color(0.92f, 0.74f, 0.60f, 1f),
            new Color(0.87f, 0.69f, 0.53f, 1f),
            new Color(0.78f, 0.57f, 0.41f, 1f),
            new Color(0.64f, 0.43f, 0.29f, 1f),
            new Color(0.46f, 0.29f, 0.19f, 1f),
            new Color(0.28f, 0.18f, 0.13f, 1f),
        };

        public static readonly string[] HairColorNames = { "Game Default", "Espresso", "Jet Black", "Chestnut Brown", "Golden Blonde", "Platinum", "Copper Auburn", "Silver Grey", "Electric Blue" };
        public static readonly Color[] HairColorPalette =
        {
            new Color(0.18f, 0.12f, 0.08f, 1f),
            new Color(0.18f, 0.12f, 0.08f, 1f),
            new Color(0.07f, 0.07f, 0.09f, 1f),
            new Color(0.36f, 0.21f, 0.12f, 1f),
            new Color(0.82f, 0.66f, 0.34f, 1f),
            new Color(0.92f, 0.89f, 0.82f, 1f),
            new Color(0.62f, 0.22f, 0.11f, 1f),
            new Color(0.60f, 0.62f, 0.65f, 1f),
            new Color(0.18f, 0.58f, 0.95f, 1f),
        };

        public static void ServerSendAllAppearancesToClient(ulong targetClientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;
            if (targetClientId == NetworkManager.ServerClientId) return;
            if (UltimateBotIdentity.IsBotClientId(targetClientId)) return;
            if (SyncedAppearances.Count == 0) return;

            using (var writer = new FastBufferWriter(16 + SyncedAppearances.Count * 16, Allocator.Temp))
            {
                writer.WriteValueSafe((ushort)SyncedAppearances.Count);
                foreach (var kvp in SyncedAppearances)
                {
                    writer.WriteValueSafe(kvp.Key);
                    WriteAppearance(writer, kvp.Value);
                }
                nm.CustomMessagingManager.SendNamedMessage(ServerToAllMsg, targetClientId, writer, NetworkDelivery.Reliable);
            }
        }

        public static void Initialize(string pluginDirectory)
        {
            _configPath = Path.Combine(pluginDirectory ?? "", "ultimate_appearance.json");
            LoadLocalConfig();
            UltimateCustomizationUI.Initialize();
        }

        public static void Dispose()
        {
            UnregisterNetwork();
            UltimateCustomizationUI.Shutdown();
            SyncedAppearances.Clear();
        }

        /// <summary>The end of frisbee, but not of the mod: the menu can still be opened outside a game.</summary>
        public static void LeaveGame()
        {
            UnregisterNetwork();
            SyncedAppearances.Clear();
            if (UltimateCustomizationUI.Instance != null) UltimateCustomizationUI.Instance.Hide();
        }

        public static void LoadLocalConfig()
        {
            try
            {
                if (!string.IsNullOrEmpty(_configPath) && File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath);
                    LocalAppearance = JsonUtility.FromJson<PlayerAppearanceData>(json);
                }
            }
            catch
            {
                LocalAppearance = PlayerAppearanceData.Default;
            }
        }

        public static void SaveLocalConfig()
        {
            try
            {
                if (!string.IsNullOrEmpty(_configPath))
                {
                    string json = JsonUtility.ToJson(LocalAppearance, true);
                    File.WriteAllText(_configPath, json);
                }
            }
            catch { }
        }

        public static void EnsureNetworkRegistered()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.CustomMessagingManager == null) return;
            if (_registeredCmm == nm.CustomMessagingManager) return;

            nm.CustomMessagingManager.UnregisterNamedMessageHandler(ClientToServerMsg);
            nm.CustomMessagingManager.UnregisterNamedMessageHandler(ServerToAllMsg);

            nm.CustomMessagingManager.RegisterNamedMessageHandler(ClientToServerMsg, OnServerReceiveClientAppearance);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(ServerToAllMsg, OnClientReceiveAppearanceSync);

            _registeredCmm = nm.CustomMessagingManager;
            _hasSentInitialLocalAppearance = false;
        }

        public static void UnregisterNetwork()
        {
            if (_registeredCmm != null)
            {
                _registeredCmm.UnregisterNamedMessageHandler(ClientToServerMsg);
                _registeredCmm.UnregisterNamedMessageHandler(ServerToAllMsg);
                _registeredCmm = null;
            }
            _hasSentInitialLocalAppearance = false;
        }

        public static void TickClientSyncCheck()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient)
            {
                _hasSentInitialLocalAppearance = false;
                return;
            }

            if (!_hasSentInitialLocalAppearance && Time.unscaledTime - _lastClientCheckTime > 1.0f)
            {
                _lastClientCheckTime = Time.unscaledTime;
                _hasSentInitialLocalAppearance = true;
                ClientSendAppearanceToServer(LocalAppearance);
            }
        }

        public static PlayerAppearanceData GetAppearance(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsClient && clientId == nm.LocalClientId)
                return LocalAppearance;

            return SyncedAppearances.TryGetValue(clientId, out var data) ? data : PlayerAppearanceData.Default;
        }

        public static void SetAndBroadcastLocalAppearance(PlayerAppearanceData newData)
        {
            LocalAppearance = newData;
            SaveLocalConfig();

            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsClient)
            {
                SyncedAppearances[nm.LocalClientId] = newData;
                RefreshPlayerVisualsByClientId(nm.LocalClientId);
                ClientSendAppearanceToServer(newData);
            }
        }

        public static void ClientSendAppearanceToServer(PlayerAppearanceData data)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient || nm.CustomMessagingManager == null) return;

            SyncedAppearances[nm.LocalClientId] = data;

            if (nm.IsServer)
            {
                ServerBroadcastAllAppearances();
                RefreshPlayerVisualsByClientId(nm.LocalClientId);
                return;
            }

            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                WriteAppearance(writer, data);
                nm.CustomMessagingManager.SendNamedMessage(ClientToServerMsg, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
            }
        }

        private static void OnServerReceiveClientAppearance(ulong senderClientId, FastBufferReader reader)
        {
            if (!NetworkRoles.IsServer) return;
            try
            {
                PlayerAppearanceData data = ReadAppearance(reader);
                SyncedAppearances[senderClientId] = data;
                RefreshPlayerVisualsByClientId(senderClientId);
                ServerBroadcastAllAppearances();
            }
            catch { }
        }

        public static void ServerBroadcastAllAppearances()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;
            if (nm.ConnectedClientsIds == null || nm.ConnectedClientsIds.Count == 0) return;

            using (var writer = new FastBufferWriter(16 + SyncedAppearances.Count * 16, Allocator.Temp))
            {
                writer.WriteValueSafe((ushort)SyncedAppearances.Count);
                foreach (var kvp in SyncedAppearances)
                {
                    writer.WriteValueSafe(kvp.Key);
                    WriteAppearance(writer, kvp.Value);
                }
                nm.CustomMessagingManager.SendNamedMessageToAll(ServerToAllMsg, writer, NetworkDelivery.Reliable);
            }
        }

        private static void OnClientReceiveAppearanceSync(ulong senderClientId, FastBufferReader reader)
        {
            if (NetworkRoles.IsServer) return;
            try
            {
                reader.ReadValueSafe(out ushort count);
                for (int i = 0; i < count; i++)
                {
                    reader.ReadValueSafe(out ulong clientId);
                    PlayerAppearanceData data = ReadAppearance(reader);

                    bool changed = !SyncedAppearances.TryGetValue(clientId, out var prev) || !prev.Equals(data);
                    SyncedAppearances[clientId] = data;
                    if (changed)
                    {
                        RefreshPlayerVisualsByClientId(clientId);
                    }
                }
            }
            catch { }
        }

        public static void RefreshPlayerVisualsByClientId(ulong clientId)
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer) return;
            Player player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player == null || player.PlayerBody == null) return;

            var syncComp = player.PlayerBody.GetComponentInChildren<UltimateSkinAndTeamSync>(true);
            if (syncComp != null)
            {
                syncComp.ApplyCustomization(force: true);
            }
        }

        private static void WriteAppearance(FastBufferWriter writer, PlayerAppearanceData d)
        {
            writer.WriteValueSafe(d.BodyBuild);
            writer.WriteValueSafe(d.HairStyle);
            writer.WriteValueSafe(d.FacialHair);
            writer.WriteValueSafe(d.HeadGear);
            writer.WriteValueSafe(d.SkinToneIndex);
            writer.WriteValueSafe(d.HairColorIndex);
        }

        private static PlayerAppearanceData ReadAppearance(FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte build);
            reader.ReadValueSafe(out byte hair);
            reader.ReadValueSafe(out byte beard);
            reader.ReadValueSafe(out byte gear);
            reader.ReadValueSafe(out byte skinIdx);
            reader.ReadValueSafe(out byte hairColIdx);
            return new PlayerAppearanceData
            {
                BodyBuild = build,
                HairStyle = hair,
                FacialHair = beard,
                HeadGear = gear,
                SkinToneIndex = skinIdx,
                HairColorIndex = hairColIdx
            };
        }
    }

    // =========================================================================
    // MAPHACK-STYLED CUSTOMIZATION WINDOW (Zero Extra DLL Dependencies!)
    // =========================================================================
    [HarmonyPatch(typeof(UIChat), "StartInput")]
    internal static class BlockChatWhileCustomizationOpen_Patch
    {
        [HarmonyPrefix]
        public static bool Prefix() => !UltimateCustomizationUI.PanelOpen;
    }

    [HarmonyPatch(typeof(UIManager), "RefreshUIState")]
    internal static class KeepMouseRequiredWhileCustomizationOpen_Patch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (UltimateCustomizationUI.PanelOpen)
            {
                UltimateCustomizationUI.ApplyCustomizationUIState(true);
            }
        }
    }

    public sealed class UltimateCustomizationUI : MonoBehaviour
    {
        private enum MenuTab
        {
            Appearance = 0,
            Keybinds = 1
        }

        private struct KeybindRowInfo
        {
            public UltimateBindAction Action;
            public string Title;
            public string Description;
        }

        private static readonly KeybindRowInfo[] ModMechanicRows =
        {
            new KeybindRowInfo { Action = UltimateBindAction.Throw,       Title = "Throw (Hold & Release)", Description = "Hold to arm & whip, release to throw disc." },
            new KeybindRowInfo { Action = UltimateBindAction.CancelThrow, Title = "Cancel Throw / Fake",    Description = "Cancel an armed throw mid-windup." },
            new KeybindRowInfo { Action = UltimateBindAction.Dive,        Title = "Layout Dive",            Description = "Dive horizontally to catch or block." },
            new KeybindRowInfo { Action = UltimateBindAction.StrafeLeft,  Title = "Strafe / Pivot Left",    Description = "Strafe left (FPS) or lunge left around pivot." },
            new KeybindRowInfo { Action = UltimateBindAction.StrafeRight, Title = "Strafe / Pivot Right",   Description = "Strafe right (FPS) or lunge right around pivot." },
            new KeybindRowInfo { Action = UltimateBindAction.TurnLeft,    Title = "Turn Body Left",         Description = "Rotate torso left (useful while holding disc)." },
            new KeybindRowInfo { Action = UltimateBindAction.TurnRight,   Title = "Turn Body Right",        Description = "Rotate torso right (useful while holding disc)." },
            new KeybindRowInfo { Action = UltimateBindAction.ToggleHud,   Title = "Toggle Controls HUD",    Description = "Show or hide the bottom-right controls overlay." },
            new KeybindRowInfo { Action = UltimateBindAction.ToggleMenu,  Title = "Open / Close Mod Menu",  Description = "Toggle this Athlete & Keybinds window." }
        };

        private static readonly KeybindRowInfo[] WarmupRows =
        {
            new KeybindRowInfo { Action = UltimateBindAction.RecallDisc,     Title = "Recall Disc / Lie", Description = "Snap idle disc to hand (or warp to golf lie)." },
            new KeybindRowInfo { Action = UltimateBindAction.AutoPass,       Title = "Auto-Passer",       Description = "Launch a practice pass." },
            new KeybindRowInfo { Action = UltimateBindAction.CyclePassMode,  Title = "Auto-Pass Mode",    Description = "Choose between cuts, layouts and skies." },
            new KeybindRowInfo { Action = UltimateBindAction.ToggleDiscGolf, Title = "Disc Golf",         Description = "Choose a course, or leave the round." },
            new KeybindRowInfo { Action = UltimateBindAction.GolfScorecard,  Title = "Golf Scorecard",    Description = "Show or hide the scores on every hole." },
            new KeybindRowInfo { Action = UltimateBindAction.ToggleJackpot,  Title = "Jackpot 500",       Description = "Join or leave the Jackpot arena." }
        };

        private static readonly KeybindRowInfo[] BaseOverrideRows =
        {
            new KeybindRowInfo { Action = UltimateBindAction.DiscTrack, Title = "Disc Track",     Description = "Hold to lock camera onto the disc." },
            new KeybindRowInfo { Action = UltimateBindAction.Jump,      Title = "Jump",           Description = "Jump, or combine with Crouch for Sky Jump." },
            new KeybindRowInfo { Action = UltimateBindAction.Crouch,    Title = "Crouch / Slide", Description = "Crouch/slide; combine with Jump for Sky Jump." },
            new KeybindRowInfo { Action = UltimateBindAction.Sprint,    Title = "Sprint",         Description = "Sprint while running without the disc." }
        };

        public static UltimateCustomizationUI Instance { get; private set; }
        public static bool PanelOpen => Instance != null && Instance._isVisible;
        public static bool IsCapturingKeybind => Instance != null && Instance._isVisible && Instance._listeningAction.HasValue;
        public static Key ToggleKey = Key.F6;

        private bool _isVisible;
        private MenuTab _activeTab = MenuTab.Appearance;
        private bool _savedCursorState;
        private CursorLockMode _prevLockState = CursorLockMode.None;
        private bool _prevCursorVisible;
        private bool _savedMouseRequired;
        private bool _prevIsMouseRequired;

        // Keybind Capture State
        private UltimateBindAction? _listeningAction = null;
        private bool _waitForLmbRelease = false;
        private int _listenStartFrame = -1;
        private float _listenStartTime = 0f;
        private int _suppressToggleUntilFrame = -1;
        private float _swallowGuiMouseUntilTime = -1f;

        private Texture2D _whiteTex;
        private GUIStyle _titleStyle, _subStyle, _secStyle, _rowLabelStyle, _rowDescStyle, _valStyle, _hintOverlayStyle;
        private GUIStyle _bindTitleStyle, _bindDescStyle, _infoBodyStyle;

        // --- 3D PREVIEW BOOTH OBJECTS ---
        private GameObject _boothRoot;
        private Camera _previewCam;
        private Light _previewKeyLight, _previewFillLight;
        private RenderTexture _previewRT;
        private GameObject _previewAvatar;
        private UltimatePlayerMarker _previewMarker;
        private float _previewYaw = 155f;
        private float _previewZoom = 0f;
        private bool _isDraggingPreview = false;
        private PlayerTeam _previewTeam = PlayerTeam.Blue;

        // MapHack Dark Slate & Blue Accent Palette
        private static readonly Color BackdropCol  = new Color32(0, 0, 0, 145);
        private static readonly Color PanelBg      = new Color32(20, 20, 24, 248);
        private static readonly Color PanelBorder  = new Color32(48, 48, 56, 255);
        private static readonly Color SectionBg    = new Color32(26, 26, 32, 255);
        private static readonly Color RowBg        = new Color32(34, 34, 40, 255);
        private static readonly Color ButtonBg     = new Color32(48, 48, 56, 255);
        private static readonly Color Accent       = new Color32(74, 158, 255, 255);
        private static readonly Color ListenAccent = new Color32(235, 165, 45, 255);
        private static readonly Color OverrideCol  = new Color32(46, 204, 113, 255);
        private static readonly Color TextPrimary  = new Color32(240, 240, 245, 255);
        private static readonly Color TextMuted    = new Color32(155, 155, 165, 255);

        public static void Initialize()
        {
            if (Instance != null || UltimateFrisbeePlugin.IsHeadlessServer) return;
            var go = new GameObject("__UltimateCustomizationUI__");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<UltimateCustomizationUI>();
        }

        public static void Shutdown()
        {
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }
        }

        private void Awake()
        {
            Instance = this;
            _whiteTex = new Texture2D(1, 1);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_isVisible) Hide();
            DestroyPreviewBooth();
        }

        private void StartListeningForBind(UltimateBindAction action)
        {
            _listeningAction = action;
            _waitForLmbRelease = Mouse.current != null && Mouse.current.leftButton.isPressed;
            _listenStartFrame = Time.frameCount;
            _listenStartTime = Time.unscaledTime;
        }

        private void CancelListening()
        {
            _listeningAction = null;
            _waitForLmbRelease = false;
        }

        private void Update()
        {
            if (UltimateMode.Active)
            {
                UltimateAppearanceManager.TickClientSyncCheck();
                UltimateKeybindManager.TickBaseGameOverrideSync(null);
            }

            var kb = Keyboard.current;
            if (IsChatOpen()) return;

            // --- 1. ACTIVE KEYBIND CAPTURE ---
            if (_isVisible && _listeningAction.HasValue)
            {
                if (_waitForLmbRelease)
                {
                    if (Mouse.current == null || !Mouse.current.leftButton.isPressed)
                        _waitForLmbRelease = false;
                    return;
                }

                if (Time.frameCount <= _listenStartFrame || (Time.unscaledTime - _listenStartTime) < 0.06f)
                    return;

                if (kb != null && kb.escapeKey.wasPressedThisFrame)
                {
                    CancelListening();
                    _suppressToggleUntilFrame = Time.frameCount + 1;
                    return;
                }

                UltimateBindAction targetAction = _listeningAction.Value;

                if (UltimateKeybindManager.IsBaseGameOverrideAction(targetAction) &&
                    kb != null && (kb.backspaceKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame))
                {
                    UltimateKeybindManager.SetBinding(targetAction, "");
                    CancelListening();
                    _suppressToggleUntilFrame = Time.frameCount + 1;
                    return;
                }

                bool allowMouse = (targetAction != UltimateBindAction.ToggleMenu);
                if (UltimateKeybindManager.TryCapturePressedBinding(allowMouse, out string capturedPath))
                {
                    UltimateKeybindManager.SetBinding(targetAction, capturedPath);
                    CancelListening();
                    _suppressToggleUntilFrame = Time.frameCount + 2;
                    _swallowGuiMouseUntilTime = Time.unscaledTime + 0.22f;
                }
                return;
            }

            // --- 2. MENU TOGGLE & ESCAPE ---
            if (Time.frameCount > _suppressToggleUntilFrame)
            {
                if (UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.ToggleMenu))
                {
                    if (_isVisible) Hide();
                    else if (MayOpen) Show();
                }
                else if (_isVisible && kb != null && kb.escapeKey.wasPressedThisFrame)
                {
                    Hide();
                }
            }

            // --- 3. 3D PREVIEW BOOTH ANIMATION ---
            if (_isVisible && _activeTab == MenuTab.Appearance && _previewAvatar != null)
            {
                if (!_isDraggingPreview)
                {
                    _previewYaw = (_previewYaw + Time.unscaledDeltaTime * 14f) % 360f;
                }
                _previewAvatar.transform.localRotation = Quaternion.Euler(0f, _previewYaw, 0f);

                if (_previewCam != null)
                {
                    Vector3 fullBodyCamPos = new Vector3(0f, 0.96f, -3.45f);
                    Vector3 closeupCamPos  = new Vector3(0f, 1.58f, -1.35f);
                    _previewCam.transform.localPosition = Vector3.Lerp(fullBodyCamPos, closeupCamPos, _previewZoom);

                    Vector3 lookTarget = _boothRoot.transform.position + new Vector3(0f, Mathf.Lerp(0.94f, 1.55f, _previewZoom), 0f);
                    _previewCam.transform.LookAt(lookTarget, Vector3.up);
                }
            }
        }

        /// <summary>Every frame, because Competitive Adjustments moves all the lamps there are when it resizes the hockey arena.</summary>
        private void LateUpdate()
        {
            if (_isVisible && _previewKeyLight != null) SetUpPreviewLights();
        }

        private void SetUpPreviewLights()
        {
            _previewKeyLight.transform.localPosition = new Vector3(1.5f, 2.6f, -2.2f);
            _previewKeyLight.range = 12f;
            _previewKeyLight.intensity = 2.2f;
            _previewFillLight.transform.localPosition = new Vector3(-1.8f, 1.5f, -1.5f);
            _previewFillLight.range = 10f;
            _previewFillLight.intensity = 1.1f;
        }

        /// <summary>Not in the middle of another game: its server doesn't know this menu, and the key may be somebody else's there.</summary>
        private static bool MayOpen
        {
            get
            {
                NetworkManager nm = NetworkManager.Singleton;
                return UltimateMode.Active || nm == null || !nm.IsListening;
            }
        }

        private static UIChat _cachedUIChat;
        private static UIScoreboard _cachedUIScoreboard;
        private static readonly MethodInfo _uiViewHideViewMethod = AccessTools.Method(typeof(UIView), "HideView");
        private static readonly PropertyInfo _uiStateIsMouseRequiredProp = AccessTools.Property(typeof(UIState), "IsMouseRequired");
        private static readonly PropertyInfo _uiStateIsGameInputBlockedProp = AccessTools.Property(typeof(UIState), "IsGameInputBlocked");

        internal static void ApplyCustomizationUIState(bool mouseRequired)
        {
            try
            {
                object boxed = GlobalStateManager.UIState;
                _uiStateIsMouseRequiredProp?.SetValue(boxed, mouseRequired);
                if (mouseRequired)
                {
                    _uiStateIsGameInputBlockedProp?.SetValue(boxed, true);
                }
                GlobalStateManager.UIState = (UIState)boxed;
            }
            catch { }
        }

        private static bool IsChatOpen()
        {
            try
            {
                if (_cachedUIChat == null)
                    _cachedUIChat = UnityEngine.Object.FindFirstObjectByType<UIChat>();
                return _cachedUIChat != null && _cachedUIChat.IsFocused;
            }
            catch { return false; }
        }

        // =====================================================================
        // 3D PREVIEW BOOTH CREATION & POSE SETUP
        // =====================================================================
        private void EnsurePreviewBooth()
        {
            if (UltimateAssetLoader.CustomPlayerPrefab == null) return;

            if (_previewRT == null)
            {
                _previewRT = new RenderTexture(500, 600, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 4,
                    name = "UltimatePreviewRT"
                };
                _previewRT.Create();
            }

            if (_boothRoot == null)
            {
                _boothRoot = new GameObject("__Ultimate3DPreviewBooth__");
                DontDestroyOnLoad(_boothRoot);
                _boothRoot.transform.position = new Vector3(0f, -500f, 0f);

                GameObject camObj = new GameObject("PreviewCamera");
                camObj.transform.SetParent(_boothRoot.transform, false);
                _previewCam = camObj.AddComponent<Camera>();
                _previewCam.clearFlags = CameraClearFlags.SolidColor;
                _previewCam.backgroundColor = new Color(0.08f, 0.09f, 0.12f, 1f);
                _previewCam.fieldOfView = 38f;
                _previewCam.nearClipPlane = 0.1f;
                _previewCam.farClipPlane = 15f;
                _previewCam.targetTexture = _previewRT;
                _previewCam.useOcclusionCulling = false;

                GameObject keyLightObj = new GameObject("PreviewKeyLight");
                keyLightObj.transform.SetParent(_boothRoot.transform, false);
                _previewKeyLight = keyLightObj.AddComponent<Light>();
                _previewKeyLight.type = LightType.Point;
                _previewKeyLight.color = new Color(1.0f, 0.98f, 0.94f);
                _previewKeyLight.shadows = LightShadows.None;

                GameObject fillLightObj = new GameObject("PreviewFillLight");
                fillLightObj.transform.SetParent(_boothRoot.transform, false);
                _previewFillLight = fillLightObj.AddComponent<Light>();
                _previewFillLight.type = LightType.Point;
                _previewFillLight.color = new Color(0.65f, 0.80f, 1.0f);
                _previewFillLight.shadows = LightShadows.None;
                SetUpPreviewLights();

                _previewAvatar = Instantiate(UltimateAssetLoader.CustomPlayerPrefab, _boothRoot.transform);
                _previewAvatar.name = "PreviewAthleteMannequin";
                _previewAvatar.transform.localPosition = Vector3.zero;
                _previewAvatar.transform.localRotation = Quaternion.Euler(0f, _previewYaw, 0f);

                UltimateAssetLoader.SmoothMeshNormals(_previewAvatar, 55f);
                UltimateAssetLoader.ApplyRuntimeMaterials(_previewAvatar, 0.15f);

                foreach (var smr in _previewAvatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.updateWhenOffscreen = true;
                }

                RelaxTPoseArms(_previewAvatar.transform);

                _previewMarker = _previewAvatar.AddComponent<UltimatePlayerMarker>();
            }

            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsClient)
            {
                Player localP = PlayerRegistry.GetPlayerByClientId(nm.LocalClientId);
                if (localP != null)
                {
                    PlayerTeam t = UltimateRulesManager.GetTeam(localP);
                    if (t == PlayerTeam.Blue || t == PlayerTeam.Red) _previewTeam = t;
                }
            }

            _boothRoot.SetActive(_activeTab == MenuTab.Appearance);
            RefreshPreviewMannequin();
        }

        private static void RelaxTPoseArms(Transform avatarRoot)
        {
            Animator anim = avatarRoot.GetComponent<Animator>();
            if (anim != null && anim.runtimeAnimatorController == null)
            {
                anim.enabled = false;
            }

            Transform leftArm = FindBone(avatarRoot, "mixamorig:LeftArm");
            Transform rightArm = FindBone(avatarRoot, "mixamorig:RightArm");
            Transform leftForeArm = FindBone(avatarRoot, "mixamorig:LeftForeArm");
            Transform rightForeArm = FindBone(avatarRoot, "mixamorig:RightForeArm");

            if (leftArm != null) leftArm.localRotation *= Quaternion.Euler(0f, 0f, -66f);
            if (rightArm != null) rightArm.localRotation *= Quaternion.Euler(0f, 0f, 66f);
            if (leftForeArm != null) leftForeArm.localRotation *= Quaternion.Euler(14f, 0f, -12f);
            if (rightForeArm != null) rightForeArm.localRotation *= Quaternion.Euler(14f, 0f, 12f);
        }

        private static Transform FindBone(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child;
                Transform found = FindBone(child, name);
                if (found != null) return found;
            }
            return null;
        }

        public void RefreshPreviewMannequin()
        {
            if (_previewAvatar == null) return;

            PlayerHead fallbackHead = null;
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsClient)
            {
                Player localP = PlayerRegistry.GetPlayerByClientId(nm.LocalClientId);
                fallbackHead = localP?.PlayerBody?.PlayerMesh?.PlayerHead;
            }

            UltimateSkinAndTeamSync.ApplyToTarget(_previewAvatar.transform, UltimateAppearanceManager.LocalAppearance, fallbackHead);

            if (_previewMarker != null)
            {
                _previewMarker.LastAppliedTeam = null;
                UltimatePlayerRigManager.ApplyTeamColors(_previewMarker, _previewTeam);
            }
        }

        private void DestroyPreviewBooth()
        {
            if (_boothRoot != null)
            {
                Destroy(_boothRoot);
                _boothRoot = null;
            }
            if (_previewRT != null)
            {
                _previewRT.Release();
                Destroy(_previewRT);
                _previewRT = null;
            }
        }

        public void Show()
        {
            if (_isVisible) return;
            CancelListening();
            _prevLockState = Cursor.lockState;
            _prevCursorVisible = Cursor.visible;
            _savedCursorState = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            try
            {
                if (_cachedUIScoreboard == null)
                    _cachedUIScoreboard = UnityEngine.Object.FindFirstObjectByType<UIScoreboard>();
                if (_cachedUIScoreboard != null && _cachedUIScoreboard.IsVisible)
                    _uiViewHideViewMethod?.Invoke(_cachedUIScoreboard, null);
            }
            catch { }

            try
            {
                _prevIsMouseRequired = GlobalStateManager.UIState.IsMouseRequired;
                _savedMouseRequired = true;
                if (!_prevIsMouseRequired)
                    ApplyCustomizationUIState(true);
            }
            catch { }

            EnsurePreviewBooth();
            _isVisible = true;
        }

        public void Hide()
        {
            if (!_isVisible) return;
            CancelListening();
            _isVisible = false;
            _isDraggingPreview = false;

            if (_boothRoot != null) _boothRoot.SetActive(false);

            if (_savedMouseRequired)
            {
                ApplyCustomizationUIState(_prevIsMouseRequired);
                _savedMouseRequired = false;
            }
            if (_savedCursorState)
            {
                Cursor.lockState = _prevLockState;
                Cursor.visible = _prevCursorVisible;
                _savedCursorState = false;
            }

            // Re-scan and apply overrides now that Puck re-enables gameplay InputActions
            UltimateKeybindManager.RequestRescan();
        }

        /// <summary>The game draws text darker than its colour says, and rectangles as they are given. This evens it out.</summary>
        private static Color Text(Color c) => c.gamma;

        private void EnsureStyles()
        {
            if (_titleStyle != null) return;

            _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _subStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
            _subStyle.normal.textColor = Text(TextMuted);

            _secStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _secStyle.normal.textColor = TextPrimary;

            _rowLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow };
            _rowLabelStyle.normal.textColor = TextPrimary;

            _rowDescStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            _rowDescStyle.normal.textColor = Text(TextMuted);

            _bindTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
            _bindTitleStyle.normal.textColor = TextPrimary;

            _bindDescStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _bindDescStyle.normal.textColor = Text(TextMuted);

            _infoBodyStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.UpperLeft, wordWrap = true };
            _infoBodyStyle.normal.textColor = Text(TextMuted);

            _valStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _valStyle.normal.textColor = Text(Accent);

            _hintOverlayStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
            _hintOverlayStyle.normal.textColor = new Color(0.85f, 0.88f, 0.92f, 0.70f);
        }

        private void DrawRect(Rect r, Color c)
        {
            Color prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _whiteTex);
            GUI.color = prev;
        }

        private void DrawBorder(Rect r, Color c, float t = 1f)
        {
            DrawRect(new Rect(r.x, r.y, r.width, t), c);
            DrawRect(new Rect(r.x, r.yMax - t, r.width, t), c);
            DrawRect(new Rect(r.x, r.y, t, r.height), c);
            DrawRect(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        private bool DrawStyledButton(Rect r, string text, Color? overrideBg = null, Color? overrideBorder = null, Color? overrideText = null)
        {
            bool hover = !_listeningAction.HasValue && r.Contains(Event.current.mousePosition);
            Color baseCol = overrideBg ?? ButtonBg;
            DrawRect(r, hover ? Color.Lerp(baseCol, Accent, 0.35f) : baseCol);
            DrawBorder(r, overrideBorder ?? ((hover || overrideBg.HasValue) ? Accent : PanelBorder), 1f);

            Color prevTextCol = _valStyle.normal.textColor;
            _valStyle.normal.textColor = Text(overrideText ?? ((overrideBg.HasValue || hover) ? TextPrimary : Accent));
            bool clicked = GUI.Button(r, text, _valStyle);
            _valStyle.normal.textColor = prevTextCol;

            return clicked;
        }

        private void OnGUI()
        {
            if (!_isVisible || _whiteTex == null) return;
            EnsureStyles();

            // Swallow GUI mouse clicks while actively capturing a keybind (or immediately after capturing a mouse button)
            Event ev = Event.current;
            if (ev != null && (_listeningAction.HasValue || Time.unscaledTime < _swallowGuiMouseUntilTime))
            {
                if (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp || ev.type == EventType.MouseDrag)
                {
                    ev.Use();
                }
            }

            // Fullscreen dimmed backdrop
            DrawRect(new Rect(0, 0, Screen.width, Screen.height), BackdropCol);

            float panelW = 940f;
            float panelH = 580f;
            Rect panelRect = new Rect((Screen.width - panelW) * 0.5f, (Screen.height - panelH) * 0.5f, panelW, panelH);

            DrawRect(panelRect, PanelBg);
            DrawBorder(panelRect, PanelBorder, 1.5f);

            float x = panelRect.x + 22f;
            float y = panelRect.y + 18f;
            float usableW = panelW - 44f;

            // Header Title
            _titleStyle.normal.textColor = TextPrimary;
            GUI.Label(new Rect(x, y, 145f, 34f), "ULTIMATE", _titleStyle);
            _titleStyle.normal.textColor = Text(Accent);
            GUI.Label(new Rect(x + 140f, y, 220f, 34f), _activeTab == MenuTab.Appearance ? "ATHLETE" : "CONTROLS", _titleStyle);

            // Top-Right Tab Switcher (APPEARANCE | KEYBINDS)
            Rect keybindsTabRect   = new Rect(panelRect.xMax - 22f - 132f, y + 2f, 132f, 30f);
            Rect appearanceTabRect = new Rect(keybindsTabRect.x - 138f,    y + 2f, 132f, 30f);

            if (DrawStyledButton(appearanceTabRect, "APPEARANCE",
                _activeTab == MenuTab.Appearance ? new Color(0.16f, 0.42f, 0.78f) : (Color?)null))
            {
                CancelListening();
                _activeTab = MenuTab.Appearance;
                if (_boothRoot != null) _boothRoot.SetActive(true);
            }

            if (DrawStyledButton(keybindsTabRect, "KEYBINDS",
                _activeTab == MenuTab.Keybinds ? new Color(0.16f, 0.42f, 0.78f) : (Color?)null))
            {
                CancelListening();
                _activeTab = MenuTab.Keybinds;
                if (_boothRoot != null) _boothRoot.SetActive(false);
            }

            y += 34f;

            string menuKeyLabel = UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.ToggleMenu);
            string subText = _activeTab == MenuTab.Appearance
                ? $"Character appearance & gear  ·  Synced across server  ·  {menuKeyLabel} to toggle  ·  Esc to close"
                : $"Mod-only keybinds  ·  Base game binds remain untouched  ·  {menuKeyLabel} to toggle  ·  Esc to close";
            GUI.Label(new Rect(x, y, usableW, 20f), subText, _subStyle);
            y += 28f;

            float secH = 420f;
            float footerY = panelRect.yMax - 48f;

            if (_activeTab == MenuTab.Appearance)
            {
                DrawAppearanceTab(panelRect, x, y, secH, footerY);
            }
            else
            {
                DrawKeybindsTab(panelRect, x, y, usableW, secH, footerY);
            }
        }

        private void DrawAppearanceTab(Rect panelRect, float x, float y, float secH, float footerY)
        {
            float leftColW = 610f;
            float rightColW = 272f;
            float rightColX = x + leftColW + 14f;

            // LEFT COLUMN: CUSTOMIZATION CONTROLS
            Rect secRect = new Rect(x, y, leftColW, secH);
            DrawRect(secRect, SectionBg);
            DrawBorder(secRect, PanelBorder, 1f);

            DrawRect(new Rect(x + 14f, y + 14f, 4f, 18f), Accent);
            GUI.Label(new Rect(x + 26f, y + 12f, 300f, 22f), "ATHLETE APPEARANCE", _secStyle);
            float rowY = y + 44f;

            var d = UltimateAppearanceManager.LocalAppearance;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Body Build", "Masculine, Feminine, Heavy / Dad-Bod, Stocky, or Lean Sprinter.",
                UltimateAppearanceManager.BuildNames, null, d.BodyBuild,
                next => { d.BodyBuild = (byte)next; ApplyAndSync(d); });
            rowY += 60f;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Hairstyle", "8 styles. Crowns automatically tuck under closed-top caps & beanies.",
                UltimateAppearanceManager.HairNames, null, d.HairStyle,
                next => { d.HairStyle = (byte)next; ApplyAndSync(d); });
            rowY += 60f;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Facial Hair", "Clean shaven, mustache, goatee, full lumberjack beard, or chops.",
                UltimateAppearanceManager.BeardNames, null, d.FacialHair,
                next => { d.FacialHair = (byte)next; ApplyAndSync(d); });
            rowY += 60f;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Headgear", "Caps, visors, sweatbands, beanies, and bucket hats in team colors.",
                UltimateAppearanceManager.GearNames, null, d.HeadGear,
                next => { d.HeadGear = (byte)next; ApplyAndSync(d); });
            rowY += 60f;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Skin Tone", "Updates both your 3rd-person athlete and 1st-person catching arm.",
                UltimateAppearanceManager.SkinToneNames, UltimateAppearanceManager.SkinTonePalette, d.SkinToneIndex,
                next => { d.SkinToneIndex = (byte)next; ApplyAndSync(d); });
            rowY += 60f;

            DrawStepperRow(new Rect(x + 12f, rowY, leftColW - 24f, 54f),
                "Hair & Beard Color", "Applies to both hairstyles and facial hair.",
                UltimateAppearanceManager.HairColorNames, UltimateAppearanceManager.HairColorPalette, d.HairColorIndex,
                next => { d.HairColorIndex = (byte)next; ApplyAndSync(d); });

            // RIGHT COLUMN: LIVE 3D PREVIEW BOOTH
            Rect previewCard = new Rect(rightColX, y, rightColW, secH);
            DrawRect(previewCard, SectionBg);
            DrawBorder(previewCard, PanelBorder, 1f);

            DrawRect(new Rect(rightColX + 14f, y + 14f, 4f, 18f), Accent);
            GUI.Label(new Rect(rightColX + 26f, y + 12f, 140f, 22f), "3D PREVIEW", _secStyle);

            Rect blueBtn = new Rect(previewCard.xMax - 114f, y + 10f, 48f, 24f);
            Rect redBtn  = new Rect(previewCard.xMax - 60f,  y + 10f, 48f, 24f);
            if (DrawStyledButton(blueBtn, "BLUE", _previewTeam == PlayerTeam.Blue ? new Color(0.16f, 0.45f, 0.82f) : (Color?)null))
            {
                _previewTeam = PlayerTeam.Blue;
                RefreshPreviewMannequin();
            }
            if (DrawStyledButton(redBtn, "RED", _previewTeam == PlayerTeam.Red ? new Color(0.80f, 0.20f, 0.20f) : (Color?)null))
            {
                _previewTeam = PlayerTeam.Red;
                RefreshPreviewMannequin();
            }

            Rect viewportRect = new Rect(rightColX + 10f, y + 44f, rightColW - 20f, secH - 54f);
            DrawRect(viewportRect, new Color(0.08f, 0.09f, 0.12f, 1f));

            if (_previewRT != null)
            {
                GUI.DrawTexture(viewportRect, _previewRT, ScaleMode.ScaleToFit, false);
            }
            DrawBorder(viewportRect, PanelBorder, 1f);

            Event ev = Event.current;
            if (ev != null)
            {
                if (ev.type == EventType.MouseDown && ev.button == 0 && viewportRect.Contains(ev.mousePosition))
                {
                    _isDraggingPreview = true;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && ev.button == 0)
                {
                    _isDraggingPreview = false;
                }
                else if (ev.type == EventType.MouseDrag && _isDraggingPreview)
                {
                    _previewYaw = (_previewYaw - ev.delta.x * 1.15f) % 360f;
                    ev.Use();
                }
                else if (ev.type == EventType.ScrollWheel && viewportRect.Contains(ev.mousePosition))
                {
                    _previewZoom = Mathf.Clamp01(_previewZoom - ev.delta.y * 0.08f);
                    ev.Use();
                }
            }

            GUI.Label(new Rect(viewportRect.x, viewportRect.yMax - 22f, viewportRect.width, 20f),
                "Drag to Rotate  ·  Scroll to Zoom", _hintOverlayStyle);

            // FOOTER
            GUI.Label(new Rect(x, footerY + 6f, 380f, 22f), "Changes save automatically & sync live to all players.", _subStyle);

            if (DrawStyledButton(new Rect(panelRect.xMax - 362f, footerY, 108f, 32f), "RANDOMIZE"))
            {
                ApplyAndSync(new PlayerAppearanceData
                {
                    BodyBuild = (byte)UnityEngine.Random.Range(0, UltimateAppearanceManager.BuildNames.Length),
                    HairStyle = (byte)UnityEngine.Random.Range(0, UltimateAppearanceManager.HairNames.Length),
                    FacialHair = (byte)UnityEngine.Random.Range(0, UltimateAppearanceManager.BeardNames.Length),
                    HeadGear = (byte)UnityEngine.Random.Range(0, UltimateAppearanceManager.GearNames.Length),
                    SkinToneIndex = (byte)UnityEngine.Random.Range(1, UltimateAppearanceManager.SkinToneNames.Length),
                    HairColorIndex = (byte)UnityEngine.Random.Range(1, UltimateAppearanceManager.HairColorNames.Length)
                });
            }

            if (DrawStyledButton(new Rect(panelRect.xMax - 246f, footerY, 108f, 32f), "RESET"))
            {
                ApplyAndSync(PlayerAppearanceData.Default);
            }

            if (DrawStyledButton(new Rect(panelRect.xMax - 130f, footerY, 108f, 32f), "CLOSE"))
            {
                Hide();
            }
        }

        private void DrawKeybindsTab(Rect panelRect, float x, float y, float usableW, float secH, float footerY)
        {
            float colGap = 16f;
            float colW = 408f;
            float rightX = x + colW + colGap;

            // =================================================================
            // LEFT COLUMN: MOD-NATIVE MECHANICS (7 rows)
            // =================================================================
            Rect leftCard = new Rect(x, y, colW, secH);
            DrawRect(leftCard, SectionBg);
            DrawBorder(leftCard, PanelBorder, 1f);

            DrawRect(new Rect(x + 14f, y + 14f, 4f, 18f), Accent);
            GUI.Label(new Rect(x + 26f, y + 12f, colW - 40f, 22f), "ULTIMATE MECHANICS", _secStyle);

            float rowY = y + 38f;
            for (int i = 0; i < ModMechanicRows.Length; i++)
            {
                DrawKeybindRow(new Rect(x + 12f, rowY, colW - 24f, 38f), ModMechanicRows[i], isOverrideRow: false);
                rowY += 41f;
            }

            // The right column is a little wider: its warmup tools stand two in a row
            colW = usableW - colGap - colW;

            // =================================================================
            // RIGHT COLUMN: BASE-GAME OVERRIDES (4 rows) + WARMUP TOOLS (3 rows of 2)
            // =================================================================
            Rect rightCard = new Rect(rightX, y, colW, secH);
            DrawRect(rightCard, SectionBg);
            DrawBorder(rightCard, PanelBorder, 1f);

            DrawRect(new Rect(rightX + 14f, y + 12f, 4f, 16f), OverrideCol);
            GUI.Label(new Rect(rightX + 26f, y + 10f, colW - 40f, 20f), "BASE-GAME OVERRIDES (MOD-ONLY)", _secStyle);

            float oRowY = y + 34f;
            for (int i = 0; i < BaseOverrideRows.Length; i++)
            {
                DrawKeybindRow(new Rect(rightX + 12f, oRowY, colW - 24f, 43f), BaseOverrideRows[i], isOverrideRow: true);
                oRowY += 46f;
            }

            // Compact 1-line note explaining base-game isolation
            GUI.Label(
                new Rect(rightX + 14f, oRowY + 1f, colW - 28f, 16f),
                "In-memory only · Base Puck settings stay untouched · Click ✕ to revert.",
                _rowDescStyle);

            float warmupTop = oRowY + 21f;
            DrawRect(new Rect(rightX + 12f, warmupTop, colW - 24f, 1f), PanelBorder);

            DrawRect(new Rect(rightX + 14f, warmupTop + 8f, 4f, 16f), Accent);
            GUI.Label(new Rect(rightX + 26f, warmupTop + 6f, colW - 40f, 20f), "WARMUP TOOLS", _secStyle);

            float wRowY = warmupTop + 30f;
            float cellW = (colW - 24f - 6f) * 0.5f;
            string hint = "Point at a tool to read what it does.";
            for (int i = 0; i < WarmupRows.Length; i++)
            {
                Rect cell = new Rect(rightX + 12f + (i % 2) * (cellW + 6f), wRowY + (i / 2) * 46f, cellW, 43f);
                if (cell.Contains(Event.current.mousePosition)) hint = WarmupRows[i].Description;
                DrawKeybindCell(cell, WarmupRows[i]);
            }
            GUI.Label(new Rect(rightX + 166f, warmupTop + 7f, colW - 180f, 20f), hint, _bindDescStyle);

            // =================================================================
            // FOOTER
            // =================================================================
            if (_listeningAction.HasValue)
            {
                string extra = UltimateKeybindManager.IsBaseGameOverrideAction(_listeningAction.Value)
                    ? "  ·  BKSP for Game Default"
                    : "";
                Color prevSub = _subStyle.normal.textColor;
                _subStyle.normal.textColor = Text(ListenAccent);
                GUI.Label(new Rect(x, footerY + 6f, 560f, 22f),
                    $"LISTENING — Press any key or mouse button  ·  ESC to cancel{extra}", _subStyle);
                _subStyle.normal.textColor = prevSub;
            }
            else
            {
                GUI.Label(new Rect(x, footerY + 6f, 500f, 22f),
                    "Keybinds save automatically to ultimate_keybinds.json.", _subStyle);
            }

            if (DrawStyledButton(new Rect(panelRect.xMax - 266f, footerY, 128f, 32f), "RESET BINDS"))
            {
                CancelListening();
                UltimateKeybindManager.ResetAllToDefaults();
            }

            if (DrawStyledButton(new Rect(panelRect.xMax - 130f, footerY, 108f, 32f), "CLOSE"))
            {
                Hide();
            }
        }

        /// <summary>Half as wide as a row: the name and the key. What it does is said above the cells.</summary>
        private void DrawKeybindCell(Rect cell, KeybindRowInfo info)
        {
            DrawRect(cell, RowBg);
            bool isListening = _listeningAction.HasValue && _listeningAction.Value == info.Action;
            GUI.Label(new Rect(cell.x + 10f, cell.y + 11f, cell.width - 100f, 21f), info.Title, _bindTitleStyle);

            Rect bindBtn = new Rect(cell.xMax - 86f, cell.y + 7f, 78f, 29f);
            if (DrawStyledButton(
                bindBtn,
                isListening ? "KEY..." : UltimateKeybindManager.GetDisplayLabel(info.Action),
                isListening ? new Color(0.55f, 0.38f, 0.10f, 1f) : (Color?)null,
                isListening ? ListenAccent : (Color?)null,
                isListening ? TextPrimary : (Color?)null))
            {
                StartListeningForBind(info.Action);
            }
        }

        private void DrawKeybindRow(Rect rowRect, KeybindRowInfo info, bool isOverrideRow)
        {
            DrawRect(rowRect, RowBg);

            bool isListening = _listeningAction.HasValue && _listeningAction.Value == info.Action;
            bool hasOverride = isOverrideRow && UltimateKeybindManager.HasOverride(info.Action);

            float textW = isOverrideRow ? (rowRect.width - 186f) : (rowRect.width - 158f);
            float titleY = rowRect.height <= 40f ? 2f : 5f;
            float descY  = rowRect.height <= 40f ? 19f : 24f;
            float btnH   = rowRect.height <= 40f ? 26f : 29f;
            GUI.Label(new Rect(rowRect.x + 12f, rowRect.y + titleY, textW, 18f), info.Title, _bindTitleStyle);
            GUI.Label(new Rect(rowRect.x + 12f, rowRect.y + descY, textW, 17f), info.Description, _bindDescStyle);

            string btnLabel = isListening ? "PRESS KEY..." : UltimateKeybindManager.GetDisplayLabel(info.Action);

            Color? bgOverride = null;
            Color? borderOverride = null;
            Color? textOverride = null;

            if (isListening)
            {
                bgOverride = new Color(0.55f, 0.38f, 0.10f, 1f);
                borderOverride = ListenAccent;
                textOverride = TextPrimary;
            }
            else if (hasOverride)
            {
                bgOverride = new Color(0.12f, 0.30f, 0.22f, 1f);
                borderOverride = OverrideCol;
                textOverride = new Color(0.55f, 0.96f, 0.72f, 1f);
            }
            else if (isOverrideRow)
            {
                textOverride = TextMuted;
            }

            if (isOverrideRow)
            {
                Rect clearBtn = new Rect(rowRect.xMax - 36f, rowRect.y + (rowRect.height - 29f) * 0.5f, 28f, 29f);
                Rect bindBtn  = new Rect(clearBtn.x - 134f,  rowRect.y + (rowRect.height - 29f) * 0.5f, 128f, 29f);

                if (DrawStyledButton(bindBtn, btnLabel, bgOverride, borderOverride, textOverride))
                {
                    StartListeningForBind(info.Action);
                }

                if (DrawStyledButton(clearBtn, "X",
                    hasOverride ? new Color(0.42f, 0.18f, 0.18f, 1f) : (Color?)null,
                    hasOverride ? new Color(0.85f, 0.32f, 0.32f, 1f) : (Color?)null,
                    hasOverride ? TextPrimary : new Color(0.42f, 0.42f, 0.48f, 1f)))
                {
                    if (hasOverride)
                    {
                        CancelListening();
                        UltimateKeybindManager.SetBinding(info.Action, "");
                    }
                }
            }
            else
            {
                Rect bindBtn = new Rect(rowRect.xMax - 142f, rowRect.y + (rowRect.height - 29f) * 0.5f, 132f, 29f);
                if (DrawStyledButton(bindBtn, btnLabel, bgOverride, borderOverride, textOverride))
                {
                    StartListeningForBind(info.Action);
                }
            }
        }

        private void ApplyAndSync(PlayerAppearanceData newData)
        {
            UltimateAppearanceManager.SetAndBroadcastLocalAppearance(newData);
            RefreshPreviewMannequin();
        }

        private void DrawStepperRow(
            Rect rowRect,
            string title,
            string desc,
            string[] options,
            Color[] palette,
            int currentIdx,
            Action<int> onChanged)
        {
            DrawRect(rowRect, RowBg);

            GUI.Label(new Rect(rowRect.x + 14f, rowRect.y + 3f, 290f, 20f), title, _rowLabelStyle);
            GUI.Label(new Rect(rowRect.x + 14f, rowRect.y + 20f, 324f, 32f), desc, _rowDescStyle); // up to two lines

            int safeIdx = Mathf.Clamp(currentIdx, 0, options.Length - 1);

            float rightEdge = rowRect.xMax - 12f;
            Rect nextBtn = new Rect(rightEdge - 32f, rowRect.y + 11f, 32f, 32f);
            Rect valRect = new Rect(nextBtn.x - 134f, rowRect.y + 11f, 130f, 32f);
            Rect prevBtn = new Rect(valRect.x - 36f, rowRect.y + 11f, 32f, 32f);

            if (palette != null && safeIdx < palette.Length)
            {
                Rect swatchRect = new Rect(prevBtn.x - 26f, rowRect.y + 18f, 18f, 18f);
                DrawRect(swatchRect, palette[safeIdx]);
                DrawBorder(swatchRect, PanelBorder, 1f);
            }

            if (DrawStyledButton(prevBtn, "<"))
            {
                onChanged((safeIdx - 1 + options.Length) % options.Length);
            }

            GUI.Label(valRect, options[safeIdx].ToUpperInvariant(), _valStyle);

            if (DrawStyledButton(nextBtn, ">"))
            {
                onChanged((safeIdx + 1) % options.Length);
            }
        }
    }
}