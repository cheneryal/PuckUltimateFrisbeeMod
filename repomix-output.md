This file is a merged representation of the entire codebase, combined into a single document by Repomix.
The content has been processed where comments have been removed, empty lines have been removed, content has been compressed (code blocks are separated by ⋮---- delimiter).

# File Summary

## Purpose
This file contains a packed representation of the entire repository's contents.
It is designed to be easily consumable by AI systems for analysis, code review,
or other automated processes.

## File Format
The content is organized as follows:
1. This summary section
2. Repository information
3. Directory structure
4. Repository files (if enabled)
5. Multiple file entries, each consisting of:
  a. A header with the file path (## File: path/to/file)
  b. The full contents of the file in a code block

## Usage Guidelines
- This file should be treated as read-only. Any changes should be made to the
  original repository files, not this packed version.
- When processing this file, use the file path to distinguish
  between different files in the repository.
- Be aware that this file may contain sensitive information. Handle it with
  the same level of security as you would the original repository.

## Notes
- Some files may have been excluded based on .gitignore rules and Repomix's configuration
- Binary files are not included in this packed representation. Please refer to the Repository Structure section for a complete list of file paths, including binary files
- Files matching patterns in .gitignore are excluded
- Files matching default ignore patterns are excluded
- Code comments have been removed from supported file types
- Empty lines have been removed from all files
- Content has been compressed - code blocks are separated by ⋮---- delimiter
- Files are sorted by Git change count (files with more changes are at the bottom)

# Directory Structure
```
assets/
  Arm_Disc.fbx
  Arm_v2.fbx
  Arm.blend
  Arm.blend1
  Arm.fbx
  Arm.png
  Bleachers.fbx
  Character.blend
  Character.fbx
  Character@Crouching Idle.fbx
  Character@Falling.fbx
  Character@HasDisc.fbx
  Character@Idle.fbx
  Character@Jog Strafe Left.fbx
  Character@Jog Strafe Right.fbx
  Character@Jogging.fbx
  Character@Jump.fbx
  Character@Prone Idle.fbx
  Character@Sprint Strafe Left.fbx
  Character@Sprint Strafe Right.fbx
  Character@Sprint.fbx
  Character@Standing Up.fbx
  Character2.blend
  Character2.blend1
  Character2.fbx
  Fence.fbx
  Field.fbx
  grass.jpg
  Light.fbx
  UltimateDisc.kra
  UltimateDisc.kra~
  UltimateDisc.png
  UltimateDisc.png~
  UVMap.png
  Vancouver.blend
  Vancouver.blend1
  Vancouver.fbx
.gitattributes
.gitignore
UltimateArmAndDiscVisuals.cs
UltimateAssetLoader.cs
UltimateAudioManager.cs
UltimateCharacterCreation.cs
UltimateChatReminders.cs
UltimateFrisbeePlugin.cs
UltimateKeybinds.cs
UltimateMatchReporter.cs
UltimateMovementAndDive.cs
UltimateNetworkSync.cs
UltimatePlayerRig.cs
UltimateRulesManager.cs
UltimateStadiumBuilder.cs
UltimateWindSystem.cs
```

# Files

## File: .gitattributes
```
*.fbx filter=lfs diff=lfs merge=lfs -text
*.png filter=lfs diff=lfs merge=lfs -text
*.ogg filter=lfs diff=lfs merge=lfs -text
```

## File: UltimateAssetLoader.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateAssetLoader
⋮----
private static AssetBundle _bundle;
public static GameObject CustomArmHandPrefab;
public static GameObject CustomFrisbeePrefab;
public static GameObject CustomGrassFieldPrefab;
public static GameObject CustomPlayerPrefab;
⋮----
public static void LoadAssets(string folderPath)
⋮----
private static readonly HashSet<Shader> _bundleShaders = new HashSet<Shader>();
private static readonly HashSet<Material> _bundleMaterials = new HashSet<Material>();
private static Material _cachedTemplateMaterial;
private static Texture2D _cachedProceduralTurfTex;
private static Color _cachedTurfBaseGreen;
private static Color _cachedTurfTipGreen;
private static float _cachedTurfStripeContrast;
⋮----
private static void TrackBundleAssets()
⋮----
private static bool IsModOwnedTransform(Transform t)
⋮----
private static int ScoreNativeTemplateCandidate(Material candidate)
⋮----
public static bool NeedsNativeMaterialReplacement(Material mat)
⋮----
private static void SanitizeTemplateMaterial(Material mat)
⋮----
public static Material GetNativeTemplateMaterial()
⋮----
void ScanRenderers<T>() where T : Renderer
⋮----
private static float Hash2D(int ix, int iy, int seed)
⋮----
private static float PeriodicValueNoise(float u, float v, int px, int py, int seed)
⋮----
public static Texture2D GetOrCreateProceduralTurfTexture(Color baseGreen, Color tipGreen, float stripeContrast)
⋮----
public static Material ConvertBundleMaterialToNative(Material bundleMat, float smoothness, bool isGrass = false)
⋮----
public static void ApplyRuntimeMaterials(GameObject instance, float smoothness, bool disableReceiveShadows = false)
⋮----
public static void SmoothMeshNormals(GameObject root, float maxWeldAngle = 45f)
⋮----
public static void UnloadAssets()
```

## File: UltimateKeybinds.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public class UltimateKeybindConfig
⋮----
public string Throw       = "<Mouse>/leftButton";
public string CancelThrow = "<Mouse>/rightButton";
public string Dive        = "<Keyboard>/f";
public string StrafeLeft  = "<Keyboard>/q";
public string StrafeRight = "<Keyboard>/e";
public string ToggleHud   = "<Keyboard>/f1";
public string ToggleMenu  = "<Keyboard>/f4";
⋮----
public string DiscTrack   = "";
public string Jump        = "";
public string Crouch      = "";
public string Sprint      = "";
⋮----
public static UltimateKeybindConfig CreateDefaults()
⋮----
public void EnsureModDefaultsPopulated()
⋮----
public static class UltimateKeybindManager
⋮----
public int BindingIndex;
public string OriginalOverridePath;
public bool IsPrimaryKbm;
public bool IsModifierPart;
⋮----
private const string SilencedBindingPath = "<Unbound>/none";
⋮----
public static UltimateKeybindConfig Config = UltimateKeybindConfig.CreateDefaults();
⋮----
private static string _configPath;
private static bool _initialized;
⋮----
private static readonly ButtonControl[] _cachedControls = new ButtonControl[11];
private static Keyboard _cachedKeyboardDevice;
private static Mouse _cachedMouseDevice;
⋮----
private static readonly Dictionary<UltimateBindAction, List<InputAction>> _baseGameActions =
⋮----
private static readonly Dictionary<InputAction, List<BindingSnapshot>> _originalSnapshots =
⋮----
private static Type _inputManagerType;
private static bool _lookedUpInputManagerType;
⋮----
private static float _lastRescanTime = -999f;
private static float _lastDriftCheckTime = -999f;
private static bool _forceRescan = true;
private static bool _overridesSuspended = false;
private static bool _loggedFullInventory = false;
⋮----
public static bool IsBaseGameOverrideAction(UltimateBindAction action)
⋮----
public static void Initialize(string pluginDirectory)
⋮----
public static void Dispose()
⋮----
private static void OnApplicationQuitting()
⋮----
public static void LoadConfig()
⋮----
public static void SaveConfig()
⋮----
public static string GetBindingPath(UltimateBindAction action)
⋮----
public static bool HasOverride(UltimateBindAction action)
⋮----
public static void SetBinding(UltimateBindAction action, string bindingPath)
⋮----
// Safety: never allow LMB or RMB to lock out the menu toggle
⋮----
public static void ResetAllToDefaults()
⋮----
public static void RequestRescan()
⋮----
private static void InvalidateControlCache()
⋮----
private static ButtonControl GetControl(UltimateBindAction action)
⋮----
private static ButtonControl ResolvePathToControl(string path, Keyboard kb, Mouse mouse)
⋮----
public static bool IsPressed(UltimateBindAction action)
⋮----
public static bool WasPressedThisFrame(UltimateBindAction action)
⋮----
public static bool TryCapturePressedBinding(bool allowMouseButtons, out string capturedPath)
⋮----
public static string GetDisplayLabel(UltimateBindAction action)
⋮----
public static string GetEffectiveDisplayLabel(UltimateBindAction action, string fallbackLabel)
⋮----
public static string FormatBindingPath(string path)
⋮----
public static void TickBaseGameOverrideSync(Player localPlayer)
⋮----
private static bool HasAnyOverrideDrifted()
⋮----
private static object GetInputManagerInstance()
⋮----
private static void DiscoverBaseGameActions(Player localPlayer)
⋮----
private static void CollectActionsRecursive(
⋮----
private static bool ShouldDescendIntoType(Type t)
⋮----
private static bool IsExcludedActionMap(InputAction action)
⋮----
private static void RegisterDiscoveredAction(InputAction action, string hintName, HashSet<InputAction> allSeen)
⋮----
private static bool MatchesJump(string lower)
⋮----
private static bool MatchesCrouch(string lower)
⋮----
private static bool MatchesSprint(string lower)
⋮----
private static bool MatchesDiscTrack(string lower)
⋮----
private static void AddUnique(List<InputAction> list, InputAction action)
⋮----
private static bool IsKeyboardOrMouseBinding(InputBinding binding)
⋮----
private static List<BindingSnapshot> EnsureActionSnapshotted(InputAction action)
⋮----
private static void ApplyAllBaseGameOverrides(bool logChanges)
⋮----
private static void SafeApplyOverride(InputAction action, int bindingIndex, string overridePath)
⋮----
private static void SafeRemoveOverride(InputAction action, int bindingIndex)
⋮----
private static void ApplyOverrideForAction(UltimateBindAction bindAction, bool logChanges)
⋮----
private static void RestoreSingleAction(InputAction action)
⋮----
public static void RestoreAllBaseGameOverrides()
⋮----
internal static bool SuspendBaseGameOverridesTemporarily()
⋮----
internal static void ResumeBaseGameOverrides()
⋮----
private static void LogDiscoveryDiagnostics(HashSet<InputAction> allSeen, object inputMgr)
⋮----
internal static class InputAction_ProtectBaseGameSave_Patch
⋮----
private static readonly List<MethodBase> _targets = new List<MethodBase>();
⋮----
public static bool Prepare()
⋮----
public static IEnumerable<MethodBase> TargetMethods() => _targets;
⋮----
public static void Prefix(out bool __state)
⋮----
public static void Postfix(bool __state)
```

## File: UltimateChatReminders.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
internal sealed class UltimateChatReminderRunner : MonoBehaviour
⋮----
private void Update()
⋮----
public static class UltimateChatReminders
⋮----
private const string LinkPrefix = "ultimatefrisbee:url:";
private const string DiscordUrl = "https://discord.gg/3WuvPHgW9y";
⋮----
private const float InitialJoinDelaySeconds = 20f;
private const float IntervalSeconds = 600f;
private const int MaxContentBytes = 480;
⋮----
public string Tag;
public string AccentHex;
public string Text;
public string Url;
public string ButtonLabel;
⋮----
private static readonly ReminderEntry[] Reminders =
⋮----
private static readonly Regex OurLinkRegex = new Regex(
⋮----
private static readonly MethodInfo UiChatStopInputMethod =
⋮----
private static GameObject _runnerObject;
private static UIChat _chat;
private static ChatManager _chatManager;
private static long _lastSlot = long.MinValue;
private static bool _wasInSession = false;
private static float _nextPollTime = 0f;
private static float _pendingJoinPostAt = -1f;
private static float _lastPostedTime = -99999f;
⋮----
private static ChatManager GetChatManager()
⋮----
public static void Initialize()
⋮----
public static void Dispose()
⋮----
internal static void Tick()
⋮----
public static void PostReminder(int index = 0)
⋮----
private static void PostReminder(ReminderEntry entry)
⋮----
private static string FormatMessage(ReminderEntry entry)
⋮----
internal static void OnChatRowAdded(UIChat uiChat, ChatMessage chatMessage, UIChatMessage row)
⋮----
private static void OnLinkClicked(UnityEngine.UIElements.Experimental.PointerUpLinkTagEvent e)
⋮----
public static class UIChat_AddChatMessage_UltimateLinks_Patch
⋮----
private static MethodBase _target;
⋮----
public static bool Prepare()
⋮----
public static MethodBase TargetMethod() => _target;
⋮----
public static void Postfix(UIChat __instance, ChatMessage chatMessage, UIChatMessage __result)
```

## File: .gitignore
```
# Created by https://www.toptal.com/developers/gitignore/api/unity,windows
# Edit at https://www.toptal.com/developers/gitignore?templates=unity,windows

### Unity ###
# This .gitignore file should be placed at the root of your Unity project directory
#
# Get latest from https://github.com/github/gitignore/blob/main/Unity.gitignore
/[Ll]ibrary/
/[Tt]emp/
/[Oo]bj/
/[Bb]uild/
/[Bb]uilds/
/[Ll]ogs/
/[Uu]ser[Ss]ettings/
/[Bb]in/
/assets/venv/

# MemoryCaptures can get excessive in size.
# They also could contain extremely sensitive data
/[Mm]emoryCaptures/

# Recordings can get excessive in size
/[Rr]ecordings/

# Uncomment this line if you wish to ignore the asset store tools plugin
# /[Aa]ssets/AssetStoreTools*

# Autogenerated Jetbrains Rider plugin
/[Aa]ssets/Plugins/Editor/JetBrains*

# Visual Studio cache directory
.vs/

# Gradle cache directory
.gradle/

# Autogenerated VS/MD/Consulo solution and project files
ExportedObj/
.consulo/
*.csproj
*.unityproj
*.sln
*.suo
*.tmp
*.user
*.userprefs
*.pidb
*.booproj
*.svd
*.pdb
*.mdb
*.opendb
*.VC.db
*.py

# Unity3D generated meta files
*.pidb.meta
*.pdb.meta
*.mdb.meta

# Unity3D generated file on crash reports
sysinfo.txt

# Game logs. Puck.log is written to the repo root when the game runs from here, and it is NOT
# harmless: it carries the Steam web API auth ticket, the account's SteamID and username, the
# server connection approval key and the machine's public IP. One was committed once already.
*.log

# Builds
*.apk
*.aab
*.unitypackage
*.app
*.dll

# Crashlytics generated file
crashlytics-build.properties

# Packed Addressables
/[Aa]ssets/[Aa]ddressable[Aa]ssets[Dd]ata/*/*.bin*

# Temporary auto-generated Android Assets
/[Aa]ssets/[Ss]treamingAssets/aa.meta
/[Aa]ssets/[Ss]treamingAssets/aa/*

### Windows ###
# Windows thumbnail cache files
Thumbs.db
Thumbs.db:encryptable
ehthumbs.db
ehthumbs_vista.db

# Dump file
*.stackdump

# Folder config file
[Dd]esktop.ini

# Recycle Bin used on file shares
$RECYCLE.BIN/

# Windows Installer files
*.cab
*.msi
*.msix
*.msm
*.msp

# Windows shortcuts
*.lnk

# End of https://www.toptal.com/developers/gitignore/api/unity,windows

### Companion mod (Mod/) ###
# Lives outside Assets/ so Unity never compiles it, but it IS source and must be committed.
# The Unity template above ignores *.csproj wholesale because Unity regenerates its own, and
# only ignores /obj/ and /bin/ at the repo root -- so both rules need correcting here.
!Mod/**/*.csproj
!Mod/**/*.sln
Mod/**/bin/
Mod/**/obj/

### Bundled browser extensions (Mod/PonceArenaTweaks/native/x64/extensions/) ###
# uBlock Origin, which the MOTD half of the mod loads into its WebView2 profile. NOT source:
# it is ~16 MB and 650 files of somebody else's release, and committing it would pin a stale
# version of a filter-list-driven extension that is meant to track upstream. Fetch it with
# native/fetch-ublock.ps1 after a clone; the build copies whatever is there, and a checkout
# without it deploys a WebView with the JS-only ad-block, which is a supported mode.
Mod/PonceArenaTweaks/native/x64/extensions/

### Stray git-lfs hooks ###
# `git lfs install` writes post-checkout/post-commit/post-merge/pre-push, and a run of it with a
# bad --hooks-path left a second, inert copy in a literal dev/null directory at the repo root.
# The real ones are in .git/hooks and are what git actually runs (core.hookspath is unset), so
# these are debris -- but debris that `git add .` would happily commit.
/dev/null/
```

## File: UltimateMatchReporter.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateMatchReporter
⋮----
public static bool IsMatchServer { get; private set; } = false;
⋮----
private class CachedPlayerStat
⋮----
public string SteamId;
public string Name;
public string Team;
public int Goals;
public int Assists;
⋮----
private static string _matchId;
private static string _callbackUrl;
private static string _webhookSecret;
private static bool _hasReported = false;
private static PlayerTeam _forfeitingTeam = PlayerTeam.None;
private static float _forfeitDetectedTime = -999f;
⋮----
private static MemberInfo _cachedSteamIdMember = null;
private static bool _steamIdMemberSearched = false;
private static readonly Dictionary<string, CachedPlayerStat> _playerStatCache =
⋮----
private static float _serverStartTime = 0f;
private static bool _anyPlayerEverJoined = false;
private static float _emptySinceTime = -1f;
private static float _nextWatchdogCheckTime = 0f;
⋮----
private const float POST_GAME_GRACE_SECONDS = 15f;
private const float EMPTY_AFTER_JOIN_TIMEOUT = 180f;
private const float NO_SHOW_TIMEOUT = 480f;
⋮----
private static EventListener _events;
⋮----
public static void Initialize()
⋮----
public static void Dispose()
⋮----
private static void OnVoteEnded(VoteEnded message)
⋮----
public static void RecordForfeitVote(VoteState vote)
⋮----
private static string ExtractSteamId(Player p)
⋮----
// Unwrap NetworkVariable<T>.Value if applicable
⋮----
private static void SnapshotConnectedPlayerStats()
⋮----
public static void OnGameOver(int redScore, int blueScore, int period)
⋮----
public static void TickEmptyServerWatchdog()
⋮----
private static void ReportEmptyCancel(string reason)
⋮----
private static string CollectPlayerStatsJson()
⋮----
private static void PostMatchResult(string jsonPayload)
⋮----
private static string ExtractJsonString(string json, string key)
⋮----
private static string EscapeJson(string s)
⋮----
// Hook GameManager.Server_SetGameState for exact GameOver transition
⋮----
public static class GameManager_ReportMatchOver_Patch
⋮----
public static void Prefix(GameManager __instance, GamePhase? phase, int? tick, int? period, int? blueScore, int? redScore, bool? isOvertime)
⋮----
// Lightweight watchdog tick (runs only on private match servers, once every 10s)
⋮----
public static class PhysicsManager_MatchWatchdog_Patch
⋮----
public static void Postfix()
```

## File: UltimateNetworkSync.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateNetworkSync
⋮----
public const string StateMessageName = "ULTIMATE/State";
private static CustomMessagingManager _registeredCmm = null;
⋮----
public ulong HolderClientId;
public sbyte ThrowStyle;
public float FlightWobble;
⋮----
public static readonly Dictionary<ulong, DiscSyncEntry> ClientDiscStates = new Dictionary<ulong, DiscSyncEntry>();
⋮----
public static readonly Dictionary<ulong, ulong> ClientPreferredDiscId = new Dictionary<ulong, ulong>();
public static readonly Dictionary<ulong, Puck> ServerPlayerPreferredDisc = new Dictionary<ulong, Puck>();
⋮----
public static ulong ClientSyncedHolderId = ulong.MaxValue;
public static sbyte ClientSyncedThrowStyle = 0;
public static float ClientSyncedFlightWobble = 0f;
⋮----
public static void RecordPlayerDiscInteraction(Player player, Puck disc)
⋮----
public static Puck GetPreferredDiscForClient(ulong clientId)
⋮----
public static void OnDiscDespawned(ulong discNetId)
⋮----
public static bool IsPlayerHoldingAnyDisc(ulong clientId)
⋮----
public static void EnsureRegistered()
⋮----
public static void Unregister()
⋮----
public static void ServerBroadcastClearAllHolders()
⋮----
public static void ServerBroadcastHolderState(
⋮----
public static void ServerSyncActiveHoldersToClient(ulong targetClientId)
⋮----
private static void OnStateMessageReceived(ulong senderId, FastBufferReader reader)
⋮----
public static class PuckManager_GetPlayerPuck_Patch
⋮----
private static MethodBase _targetMethod;
⋮----
public static bool Prepare()
⋮----
public static MethodBase TargetMethod() => _targetMethod;
⋮----
public static bool Prefix(object[] __args, ref Puck __result)
⋮----
public static class PuckManager_GetPuck_Patch
⋮----
private static MethodBase _targetMethod;
⋮----
public static bool Prepare()
⋮----
public static MethodBase TargetMethod() => _targetMethod;
⋮----
public static bool Prefix(ref Puck __result)
```

## File: UltimateAudioManager.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateAudioManager
⋮----
public const string SoundMessageName = "ULTIMATE/Sfx";
private static CustomMessagingManager _registeredSfxCmm = null;
⋮----
private static readonly Dictionary<UltimateSoundType, List<AudioClip>> _soundPools =
⋮----
private static readonly Dictionary<UltimateSoundType, List<int>> _shuffleBags =
⋮----
private static readonly Dictionary<UltimateSoundType, int> _lastPlayedIndex =
⋮----
public string Name;
public float[] Samples;
public int FrameCount;
public int Channels;
public int SampleRate;
⋮----
public float PitchMin, PitchMax;
public float LowShelfFreqMin, LowShelfFreqMax, LowShelfDbMin, LowShelfDbMax;
public float HighShelfFreqMin, HighShelfFreqMax, HighShelfDbMin, HighShelfDbMax;
public float FormantFreqMin, FormantFreqMax, FormantQMin, FormantQMax, FormantDbMin, FormantDbMax;
public float AttackMsMin, AttackMsMax, AttackGainMin, AttackGainMax;
public float MicroDelayMsMin, MicroDelayMsMax, MicroDelayMixMin, MicroDelayMixMax;
public float DriveMin, DriveMax;
⋮----
public float B0, B1, B2, A1, A2;
⋮----
public static void Initialize(string pluginFolder)
⋮----
public static UltimateSoundType SelectThrowSoundType(
⋮----
private static void LoadMappedThrowWavs(string folder)
⋮----
private static bool LoadSpecificWav(string folder, string[] candidates, UltimateSoundType targetType, int remixCount)
⋮----
private static void BuildProceduralAudioPools()
⋮----
public static void EnsureNetworkRegistered()
⋮----
public static void UnregisterNetwork()
⋮----
public static void ServerBroadcastSound(UltimateSoundType type, Vector3 position, float volume = 1f, float pitch = 1f)
⋮----
private static void OnSoundMessageReceived(ulong senderId, FastBufferReader reader)
⋮----
public static void PlayLocal3DSound(UltimateSoundType type, Vector3 position, float volume = 1f, float pitch = 1f)
⋮----
private static void ResetShuffleBag(UltimateSoundType type)
⋮----
private static AudioClip PickNextClipNoRepeat(UltimateSoundType type, List<AudioClip> pool)
⋮----
private static AudioClip CreateProceduralClip(string name, float durationSec, Func<float, float, float> generator)
⋮----
private static void LoadCustomWavVariants(string folder, string baseName, UltimateSoundType type)
⋮----
private static SoundRemixProfile GetRemixProfile(UltimateSoundType type)
⋮----
private static void AddRemixedClipsToPool(UltimateSoundType type, DecodedWavData source, int remixCount)
⋮----
private static float NextRange(System.Random rng, float min, float max)
⋮----
private static AudioClip CreateRemixedClip(
⋮----
private static float ComputeRms(float[] samples)
⋮----
private static BiquadCoeffs MakePeakingEq(int sampleRate, float freqHz, float q, float gainDb)
⋮----
private static BiquadCoeffs MakeLowShelf(int sampleRate, float freqHz, float gainDb)
⋮----
private static BiquadCoeffs MakeHighShelf(int sampleRate, float freqHz, float gainDb)
⋮----
private static void ApplyBiquadInPlace(float[] buffer, int frameCount, int channels, BiquadCoeffs c)
⋮----
private static AudioClip CreateClipFromWavData(DecodedWavData wav, string name)
⋮----
private static bool TryLoadAndTrimWavData(string filePath, out DecodedWavData result)
⋮----
public static class StickAndPositioner_MuteAllStickAudio_Patch
⋮----
private static readonly FieldInfo _iceHitAudioField = AccessTools.Field(typeof(StickPositioner), "iceHitAudioSource");
private static readonly FieldInfo _iceDragAudioField = AccessTools.Field(typeof(StickPositioner), "iceDragAudioSource");
private static readonly FieldInfo _windAudioField = AccessTools.Field(typeof(StickPositioner), "windAudioSource");
private static readonly FieldInfo _syncAudioSourceField = AccessTools.Field(typeof(SynchronizedAudio), "audioSource");
⋮----
private static readonly HashSet<SynchronizedAudio> _mutedStickAudios = new HashSet<SynchronizedAudio>();
⋮----
public static void RegisterAndMuteExternalAudio(SynchronizedAudio syncAudio)
⋮----
private static bool ShouldMuteAudio(SynchronizedAudio syncAudio)
⋮----
public static void StickPositionerAwakePostfix(StickPositioner __instance)
⋮----
public static void StickPositionerPostSpawnPostfix(StickPositioner __instance)
⋮----
public static void UpdateAudioPostfix(StickPositioner __instance)
⋮----
public static bool OnGroundedPrefix(StickPositioner __instance)
⋮----
public static bool PreventStickServerPlay(SynchronizedAudio __instance) => !ShouldMuteAudio(__instance);
⋮----
public static bool PreventStickClientPlayRpc(SynchronizedAudio __instance) => !ShouldMuteAudio(__instance);
⋮----
public static void ForceZeroStickVolumeServer(SynchronizedAudio __instance, ref float volume)
⋮----
public static void ForceZeroStickVolumeClient(SynchronizedAudio __instance, ref AudioLevel newLevel)
⋮----
public class UltimateSocialGestureManager : MonoBehaviour
⋮----
private static UltimateSocialGestureManager _instance;
⋮----
public readonly ulong A;
public readonly ulong B;
⋮----
public bool Equals(PairKey other) => A == other.A && B == other.B;
public override bool Equals(object obj) => obj is PairKey other && Equals(other);
public override int GetHashCode() => unchecked((A.GetHashCode() * 397) ^ B.GetHashCode());
⋮----
private class CachedBodyBones
⋮----
public Transform Hips;
public Transform Head;
public bool Searched;
⋮----
private readonly Dictionary<ulong, Vector3> _prevHandPos = new Dictionary<ulong, Vector3>();
private readonly Dictionary<ulong, Vector3> _prevBodyPos = new Dictionary<ulong, Vector3>();
private readonly Dictionary<PairKey, float> _pairCooldowns = new Dictionary<PairKey, float>();
private readonly Dictionary<PlayerBody, CachedBodyBones> _boneCache = new Dictionary<PlayerBody, CachedBodyBones>();
⋮----
private const float HighFiveDistance = 0.40f;
private const float HighFiveMinHandHeightAboveFeet = 1.15f;
private const float HighFiveMinClosingSpeed = 0.70f;
private const float HighFiveMinSingleHandSpeed = 1.15f;
private const float HighFiveCooldown = 0.65f;
⋮----
private const float PatCooldown = 0.42f;
private const float ButtPatMinRelSpeed = 1.00f;
private const float BodyPatMinRelSpeed = 1.20f;
⋮----
public static void EnsureRunner()
⋮----
public static void Dispose()
⋮----
private void FixedUpdate()
⋮----
private bool IsOnCooldown(ulong a, ulong b, float now)
⋮----
private void SetCooldown(ulong a, ulong b, float readyAt)
⋮----
private bool TryTriggerHighFive(
⋮----
private void TryTriggerBodyOrButtPat(
⋮----
private void GetTargetAnatomicalAnchors(PlayerBody body, Vector3 bodyPos, out Vector3 hipsPos, out Vector3 headPos)
⋮----
private static Transform FindChildByName(Transform parent, string targetName)
⋮----
public static class Stick_SocialGesturesBootstrap_Patch
⋮----
public static void Postfix()
```

## File: UltimateCharacterCreation.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public byte BodyBuild;
public byte HairStyle;
public byte FacialHair;
public byte HeadGear;
public byte SkinToneIndex;
public byte HairColorIndex;
⋮----
public static PlayerAppearanceData Default => new PlayerAppearanceData
⋮----
public bool Equals(PlayerAppearanceData other) =>
⋮----
public static class UltimateAppearanceManager
⋮----
public const string ClientToServerMsg = "ULTIMATE/AppearanceReq";
public const string ServerToAllMsg    = "ULTIMATE/AppearanceSync";
⋮----
private static CustomMessagingManager _registeredCmm;
private static string _configPath;
private static float _lastClientCheckTime;
private static bool _hasSentInitialLocalAppearance;
⋮----
public static PlayerAppearanceData LocalAppearance = PlayerAppearanceData.Default;
public static readonly Dictionary<ulong, PlayerAppearanceData> SyncedAppearances = new Dictionary<ulong, PlayerAppearanceData>();
⋮----
public static readonly string[] BuildNames = { "Masculine", "Feminine", "Heavy / Dad-Bod", "Stocky / Buff", "Lean Sprinter" };
public static readonly string[] HairNames  = { "Bald / None", "Short Flow", "Ponytail", "Long Flow", "Afro Crown", "Top Bun", "Mohawk", "Twin Braids" };
public static readonly string[] BeardNames = { "Clean Shaven", "Mustache", "Goatee", "Full Beard", "Mutton Chops", "Chinstrap" };
public static readonly string[] GearNames  = { "None", "Backward Cap", "Forward Cap", "Sun Visor", "Sweatband", "Knit Beanie", "Bucket Hat" };
⋮----
public static readonly string[] SkinToneNames = { "Game Default", "Fair", "Warm Peach", "Light Olive", "Golden Tan", "Caramel", "Rich Umber", "Deep Espresso" };
public static readonly Color[] SkinTonePalette =
⋮----
public static readonly string[] HairColorNames = { "Game Default", "Espresso", "Jet Black", "Chestnut Brown", "Golden Blonde", "Platinum", "Copper Auburn", "Silver Grey", "Electric Blue" };
public static readonly Color[] HairColorPalette =
⋮----
public static void ServerSendAllAppearancesToClient(ulong targetClientId)
⋮----
public static void Initialize(string pluginDirectory)
⋮----
public static void Dispose()
⋮----
public static void LoadLocalConfig()
⋮----
public static void SaveLocalConfig()
⋮----
public static void EnsureNetworkRegistered()
⋮----
public static void UnregisterNetwork()
⋮----
public static void TickClientSyncCheck()
⋮----
public static PlayerAppearanceData GetAppearance(ulong clientId)
⋮----
public static void SetAndBroadcastLocalAppearance(PlayerAppearanceData newData)
⋮----
public static void ClientSendAppearanceToServer(PlayerAppearanceData data)
⋮----
private static void OnServerReceiveClientAppearance(ulong senderClientId, FastBufferReader reader)
⋮----
public static void ServerBroadcastAllAppearances()
⋮----
private static void OnClientReceiveAppearanceSync(ulong senderClientId, FastBufferReader reader)
⋮----
public static void RefreshPlayerVisualsByClientId(ulong clientId)
⋮----
private static void WriteAppearance(FastBufferWriter writer, PlayerAppearanceData d)
⋮----
private static PlayerAppearanceData ReadAppearance(FastBufferReader reader)
⋮----
internal static class BlockChatWhileCustomizationOpen_Patch
⋮----
public static bool Prefix() => !UltimateCustomizationUI.PanelOpen;
⋮----
internal static class KeepMouseRequiredWhileCustomizationOpen_Patch
⋮----
public static void Postfix()
⋮----
public sealed class UltimateCustomizationUI : MonoBehaviour
⋮----
public UltimateBindAction Action;
public string Title;
public string Description;
⋮----
private static readonly KeybindRowInfo[] ModMechanicRows =
⋮----
private static readonly KeybindRowInfo[] BaseOverrideRows =
⋮----
public static UltimateCustomizationUI Instance { get; private set; }
public static bool PanelOpen => Instance != null && Instance._isVisible;
public static bool IsCapturingKeybind => Instance != null && Instance._isVisible && Instance._listeningAction.HasValue;
public static Key ToggleKey = Key.F4;
⋮----
private bool _isVisible;
private MenuTab _activeTab = MenuTab.Appearance;
private bool _savedCursorState;
private CursorLockMode _prevLockState = CursorLockMode.None;
private bool _prevCursorVisible;
private bool _savedMouseRequired;
private bool _prevIsMouseRequired;
⋮----
private UltimateBindAction? _listeningAction = null;
private bool _waitForLmbRelease = false;
private int _listenStartFrame = -1;
private float _listenStartTime = 0f;
private int _suppressToggleUntilFrame = -1;
private float _swallowGuiMouseUntilTime = -1f;
⋮----
private Texture2D _whiteTex;
private GUIStyle _titleStyle, _subStyle, _secStyle, _rowLabelStyle, _rowDescStyle, _valStyle, _hintOverlayStyle;
private GUIStyle _bindTitleStyle, _bindDescStyle, _infoBodyStyle;
⋮----
private GameObject _boothRoot;
private Camera _previewCam;
private RenderTexture _previewRT;
private GameObject _previewAvatar;
private UltimatePlayerMarker _previewMarker;
private float _previewYaw = 155f;
private float _previewZoom = 0f;
private bool _isDraggingPreview = false;
private PlayerTeam _previewTeam = PlayerTeam.Blue;
⋮----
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
⋮----
public static void Initialize()
⋮----
public static void Shutdown()
⋮----
private void Awake()
⋮----
private void OnDestroy()
⋮----
private void StartListeningForBind(UltimateBindAction action)
⋮----
private void CancelListening()
⋮----
private void Update()
⋮----
// --- 2. MENU TOGGLE & ESCAPE ---
⋮----
// --- 3. 3D PREVIEW BOOTH ANIMATION ---
⋮----
private static UIChat _cachedUIChat;
private static UIScoreboard _cachedUIScoreboard;
private static readonly MethodInfo _uiViewHideViewMethod = AccessTools.Method(typeof(UIView), "HideView");
private static readonly PropertyInfo _uiStateIsMouseRequiredProp = AccessTools.Property(typeof(UIState), "IsMouseRequired");
private static readonly PropertyInfo _uiStateIsGameInputBlockedProp = AccessTools.Property(typeof(UIState), "IsGameInputBlocked");
⋮----
internal static void ApplyCustomizationUIState(bool mouseRequired)
⋮----
private static bool IsChatOpen()
⋮----
private void EnsurePreviewBooth()
⋮----
private static void RelaxTPoseArms(Transform avatarRoot)
⋮----
private static Transform FindBone(Transform parent, string name)
⋮----
public void RefreshPreviewMannequin()
⋮----
private void DestroyPreviewBooth()
⋮----
public void Show()
⋮----
public void Hide()
⋮----
private void EnsureStyles()
⋮----
private void DrawRect(Rect r, Color c)
⋮----
private void DrawBorder(Rect r, Color c, float t = 1f)
⋮----
private bool DrawStyledButton(Rect r, string text, Color? overrideBg = null, Color? overrideBorder = null, Color? overrideText = null)
⋮----
private void OnGUI()
⋮----
private void DrawAppearanceTab(Rect panelRect, float x, float y, float secH, float footerY)
⋮----
private void DrawKeybindsTab(Rect panelRect, float x, float y, float usableW, float secH, float footerY)
⋮----
private void DrawKeybindRow(Rect rowRect, KeybindRowInfo info, bool isOverrideRow)
⋮----
private void ApplyAndSync(PlayerAppearanceData newData)
⋮----
private void DrawStepperRow(
```

## File: UltimateStadiumBuilder.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class Goal_DisableHockeyGoalTrigger_Patch
⋮----
public static bool Prefix() => false;
⋮----
public static class Level_GrassStadiumSetup_Patch
⋮----
public static float VisualGroundSurfaceY = 0f;
private static int _cachedBarrierLayer = -1;
private static PhysicsMaterial _cachedBarrierMaterial = null;
private static PhysicsMaterial _cachedIceMaterial = null;
⋮----
public static void Postfix(Level __instance)
⋮----
private static int ResolvePlayerBlockingLayer(int fallbackIceLayer)
⋮----
public static string MapHockeyPositionNameToNumber(string rawName, int fallbackIndex)
⋮----
public static void MoveSpawnPositionsToGoalLines()
⋮----
private static void DisableRenderersAndNonGroundColliders(GameObject root, float groundY, Transform protectedGrassRoot)
⋮----
private static void DisableVanillaMeshDecals(Level level, Transform protectedGrassRoot)
⋮----
private static bool IsCriticalObject(GameObject obj)
⋮----
private static void SetupOutdoorSunnyLighting(Transform levelRoot)
⋮----
public static void ExtendAllCamerasDrawDistance()
⋮----
public static void ApplyCameraLongDistanceSettings(Camera cam, float[] emptyCullDistances = null)
⋮----
private static bool IsFenceTransform(Transform t)
⋮----
private static void SetupFenceColliders(Transform customFieldRoot, Transform fieldRoot, int barrierLayer, int iceLayer, PhysicsMaterial wallMat)
⋮----
public static void IgnoreFenceCollisionsForDisc(Puck disc)
⋮----
private static GameObject BuildGrassUltimateField(
⋮----
private static void DrawEndzoneHashMarks(Transform parent, string name, float zMin, float zMax, float halfWidth, float yHeight, Color color)
⋮----
private static void DrawFieldLine(Transform parent, string name, Vector3 start, Vector3 end, Color color, float width = 0.20f)
⋮----
public static class MeshDecal_DisableInStadium_Patch
⋮----
private static readonly MethodInfo _releaseMethod = AccessTools.Method(typeof(MeshDecal), "Release");
⋮----
public static bool Prefix(MeshDecal __instance)
⋮----
public static class UIMinimap_Hide_Patch
⋮----
private static readonly MethodInfo _hideViewMethod = AccessTools.Method(typeof(UIView), "HideView");
⋮----
public static bool ShouldBeVisiblePrefix(ref bool __result)
⋮----
public static bool UpdatePrefix(UIMinimap __instance)
```

## File: UltimatePlayerRig.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public class UltimatePlayerMarker : MonoBehaviour
⋮----
public PlayerTeam? LastAppliedTeam = null;
⋮----
public class UltimateVanillaMeshSuppressor : MonoBehaviour
⋮----
private bool _meshesCleared = false;
⋮----
public void SuppressVanillaBody()
⋮----
private void LateUpdate() => SuppressVanillaBody();
⋮----
public class UltimateSkinAndTeamSync : MonoBehaviour
⋮----
private Player _player;
private PlayerHead _vanillaHead;
private PlayerAppearanceData _lastAppliedData;
private bool _hasAppliedOnce = false;
⋮----
public void Initialize(PlayerHead vanillaHead)
⋮----
private void LateUpdate()
⋮----
private static readonly HashSet<Mesh> _fixedMustacheMeshes = new HashSet<Mesh>();
⋮----
private static readonly HashSet<Mesh> _checkedBeardMeshes = new HashSet<Mesh>();
⋮----
private static void EnsureOutwardNormalsAndDoubleSided(Transform partTf)
⋮----
public void ApplyCustomization(bool force)
⋮----
public static Color ApplyToTarget(Transform targetRoot, PlayerAppearanceData data, PlayerHead fallbackVanillaHead = null)
⋮----
public static void ApplySkinAndHairColorsToHierarchy(Transform root, Color skinCol, Color hairCol)
⋮----
public class UltimateAnimationBridge : MonoBehaviour
⋮----
private Animator _animator;
private Player _player;
private PlayerBody _body;
private Movement _movement;
private Vector3 _lastPos;
private float _smoothedSpeed;
private float _smoothedStrafe;
private float _smoothedForward;
private float _strafeYawOffset;
private bool _wasHoldingDisc;
private UltimatePlayerMarker _marker;
⋮----
private Transform _leftFoot;
private Transform _rightFoot;
private float _prevLeftY = 1f;
private float _prevRightY = 1f;
private bool _leftPlanted = true;
private bool _rightPlanted = true;
private float _lastStepTime = -999f;
private int _lastNormalizedHalfCycle = -1;
⋮----
public void Initialize(Player player, PlayerBody body, Movement movement)
⋮----
public static bool UseExisting01BlendTreeValues = true;
private float _lastThrowReleaseTime = -999f;
⋮----
private void Update()
⋮----
private void UpdateAnimationSyncedFootsteps(bool isHoldingDisc, bool isFallenOrDiving)
⋮----
public class UltimatePlayerIKBridge : MonoBehaviour
⋮----
private Animator _animator;
private Player _player;
private PlayerBody _body;
⋮----
private Transform _headBone;
private Transform _spineBone;
⋮----
private Transform _leftArm, _leftForeArm, _leftHand;
private Transform _rightArm, _rightForeArm, _rightHand;
⋮----
private Quaternion _lastHeadRot = Quaternion.identity;
private Quaternion _lastSpineRot = Quaternion.identity;
⋮----
private Renderer[] _allBodyRenderers;
⋮----
public void Initialize(Player player, PlayerBody body)
⋮----
private static Transform FindBoneRecursive(Transform parent, string name)
⋮----
public static bool IsLocalPlayerInFirstPerson(Player player, PlayerBody body)
⋮----
public bool TryGetVisualHandGrip(out Vector3 palmWorldPos, out Quaternion aimRot)
⋮----
private void LateUpdate()
⋮----
private void SolveThrowingArmDirectIK(out Vector3 finalPalmWorldPos, out Quaternion handAimRot)
⋮----
public static class UltimatePlayerRigManager
⋮----
public static void AttachRigToPlayerBody(PlayerBody body)
⋮----
public static void ApplyTeamColors(UltimatePlayerMarker marker, PlayerTeam team)
⋮----
private static void SetActiveAndVisible(Transform t)
⋮----
private static Transform FindChildRecursive(Transform parent, string name)
⋮----
public static class PlayerMesh_UltimateTeamColor_Patch
⋮----
public static void Postfix(PlayerMesh __instance, int jerseyID, PlayerTeam team)
```

## File: UltimateWindSystem.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateWindManager
⋮----
public const string WindMessageName = "ULTIMATE/Wind";
private static CustomMessagingManager _registeredWindCmm = null;
⋮----
public static Vector3 CurrentWindVelocity = new Vector3(1.5f, 0f, 1.0f);
public static float CurrentWindSpeedMs => CurrentWindVelocity.magnitude;
public static float CurrentWindSpeedKph => CurrentWindSpeedMs * 3.6f;
public static Vector3 CurrentWindDirection => CurrentWindSpeedMs > 0.01f ? CurrentWindVelocity.normalized : Vector3.forward;
⋮----
private static Vector3 _baseTargetWind = new Vector3(1.8f, 0f, 0.8f);
private static Vector3 _smoothedBaseWind = new Vector3(1.8f, 0f, 0.8f);
private static Vector3 _windSmoothVel = Vector3.zero;
private static float _nextWeatherShiftTime = 0f;
private static float _weatherTransitionTime = 18.0f;
private static float _gustSeed = 133.7f;
private static float _lastNetworkBroadcastTime = 0f;
public static bool IsWindLockedByCommand = false;
⋮----
private static Vector3 _clientTargetWind = new Vector3(1.5f, 0f, 1.0f);
private static GameObject _clientRuntimeObj;
⋮----
public static float MinWindSpeedMs = 0.4f;
public static float MaxWindSpeedMs = 5.6f;
public static float AerodynamicWindScale = 0.72f;
⋮----
public static void Initialize()
⋮----
public static void Dispose()
⋮----
public static void EnsureNetworkRegistered()
⋮----
public static void EnsureClientRuntime()
⋮----
public static void ServerSetManualWind(float speedKph, float angleDeg)
⋮----
public static void ServerFixedUpdate()
⋮----
private static void ServerBroadcastWind()
⋮----
private static void OnWindMessageReceived(ulong senderId, FastBufferReader reader)
⋮----
public static void ClientUpdate(float dt)
⋮----
public static void SpawnFieldWindsocks(Transform fieldRoot, float groundY)
⋮----
private static void CreateCornerWindsock(Transform parent, string name, Vector3 basePos)
⋮----
public class UltimateWindsockAnimator : MonoBehaviour
⋮----
public Transform SwivelPivot;
public List<Transform> Segments = new List<Transform>();
private float _phaseOffset;
⋮----
private void Awake()
⋮----
private void LateUpdate()
⋮----
public static class UltimateBroadcastPopupManager
⋮----
public const string AlertMessageName = "ULTIMATE/Alert";
private static CustomMessagingManager _registeredAlertCmm = null;
⋮----
public class PopupItem
⋮----
public string Badge;
public string Headline;
public Color AccentColor;
public float SpawnTime;
public float Duration;
public bool IsTicker;
⋮----
private static readonly List<PopupItem> _majorPopups = new List<PopupItem>();
private static PopupItem _activeTicker = null;
⋮----
private static GUIStyle _badgeStyle;
private static GUIStyle _headlineStyle;
private static GUIStyle _shadowStyle;
⋮----
public static void EnsureNetworkRegistered()
⋮----
public static void UnregisterNetwork()
⋮----
public static void ServerSendPopupAlert(string message, string hexColor)
⋮----
private static void OnAlertMessageReceived(ulong senderId, FastBufferReader reader)
⋮----
public static void EnqueueLocalPopup(string rawMessage, string hexColor)
⋮----
private static void ParseBadgeAndHeadline(string msg, out string badge, out string headline, out bool isTicker, out float duration)
⋮----
private static void EnsureStyles()
⋮----
public static void DrawPopups(Texture2D whiteTex)
⋮----
private static void DrawSingleCard(PopupItem item, float now, float centerX, ref float y, Texture2D whiteTex, bool isCompact)
⋮----
private static void DrawRect(Texture2D tex, Rect r, Color c)
⋮----
public class UltimateWindClientController : MonoBehaviour
⋮----
private AudioSource _windAudioSource;
private Texture2D _circleTex;
private Texture2D _whiteTex;
private ParticleSystem _windRibbonParticles;
private ParticleSystem _windLeafParticles;
private Texture2D _softGlowTex;
private Texture2D _leafTex;
⋮----
private bool _showControlsHud = true;
private GUIStyle _hudTitleStyle;
private GUIStyle _hudHintStyle;
private GUIStyle _hudActionStyle;
private GUIStyle _hudKeyTextStyle;
private GUIStyle _hudPillTextStyle;
private GUIStyle _throwBadgeStyle;
private GUIStyle _throwStatusStyle;
private GUIStyle _throwMicroStyle;
⋮----
private readonly (string Action, string Key)[] _runningControls = new (string, string)[7];
private readonly (string Action, string Key)[] _holdingDiscControls = new (string, string)[7];
private string _cachedHudKeyLabel = "F1";
private float _lastHudLabelRefreshTime = -999f;
⋮----
private void Start()
⋮----
private void SetupAmbientWindAudio()
⋮----
private static AudioClip CreateProceduralWindLoopClip()
⋮----
private void SetupHUDTextures()
⋮----
private void SetupWindStreakParticles()
⋮----
private void CreateProceduralParticleTextures()
⋮----
private static void SetupTransparentParticleMaterial(Material mat)
⋮----
private void Update()
⋮----
private void LateUpdate()
⋮----
private void OnDestroy()
⋮----
private void OnGUI()
⋮----
private void EnsureControlsHudStyles()
⋮----
private void DrawThrowTelemetryHUD()
⋮----
private void DrawSolidRect(Rect rect, Color color)
⋮----
private void RefreshControlsHudLabelsIfNeeded()
⋮----
private void DrawMinimalistControlsHUD()
⋮----
// Action Name on the left
⋮----
// Keybind Badge on the right (clamped so it never overlaps Action Name)
⋮----
private static string GetRelativeWindDescription(float relAngleDeg, float kph)
⋮----
public static class UltimateStaminaBarHider
⋮----
private static readonly List<object> _hiddenVisualElements = new List<object>();
private static readonly List<GameObject> _hiddenGameObjects = new List<GameObject>();
⋮----
private static PropertyInfo _veNameProp;
private static PropertyInfo _veVisibleProp;
private static PropertyInfo _veChildCountProp;
private static MethodInfo _veElementAtMethod;
⋮----
private static bool _isCurrentlyHidden = false;
private static float _lastScanTime = -999f;
private static bool _loggedDiscovery = false;
⋮----
private static bool IsStaminaOrSpeedName(string name)
⋮----
private static bool IsSpeedUnitTextElement(object ve)
⋮----
public static void UpdateVisibility(bool hide)
⋮----
public static void RestoreAll()
⋮----
private static void ApplyHiddenState(bool hide)
⋮----
private static void ScanForHudElements()
⋮----
private static void CollectTargetVisualElements(object ve, HashSet<object> seen)
⋮----
private static void ScanComponentForTargetMembers(
⋮----
private static void TryCaptureTargetObject(
⋮----
private static void CollectTargetTransforms(Transform parent, HashSet<GameObject> seenGO)
⋮----
public static class UltimateDiscTrackerHUD
⋮----
public static bool Enabled = true;
⋮----
private static Texture2D _chevronTex;
private static Texture2D _ringTex;
private static GUIStyle _distStyle;
private static GUIStyle _distShadowStyle;
private static GUIStyle _subTagStyle;
⋮----
public static void Cleanup()
⋮----
private static float SmoothStepRange(float edge0, float edge1, float x)
⋮----
private static void EnsureAssets()
⋮----
public static void Draw(Camera cam)
⋮----
private static Color GetIndicatorColor(bool isHeld, bool isAirborne, ulong holderId)
⋮----
private static void DrawSubtleOnScreenMarker(Vector3 vp, float distance, bool isAirborne, Color accentColor)
⋮----
private static void DrawOffScreenChevron(Vector3 localPos, float distance, float heightDelta, bool isAirborne, Color accentColor)
```

## File: UltimateArmAndDiscVisuals.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public class CustomArmController : MonoBehaviour
⋮----
public Stick Stick;
public Transform CustomArmInstance;
public Transform ProceduralArmCylinder;
public Transform ProceduralHandPalm;
⋮----
public float NativeModelLength = 1.0f;
public int LongestLocalAxis = 2;
public Vector3 NativeModelCenterOffset = Vector3.zero;
⋮----
private class FingerBoneBinding
⋮----
public Transform Bone;
public Transform ChildTip;
public Quaternion RestLocalRot;
public bool IsThumb;
public int SegmentIndex;
public float FingerStagger;
⋮----
public SkinnedMeshRenderer Renderer;
public int ShapeIndex;
⋮----
private class ProceduralHandMeshBinding
⋮----
public MeshFilter Filter;
public Mesh RuntimeMesh;
public Vector3[] BaseVerts;
public Vector3[] WorkVerts;
public float[] FingerWeights;
public float[] ThumbWeights;
public Vector3 LocalFingerDir;
public Vector3 LocalPalmUp;
public Vector3 LocalThumbSide;
public Vector3 KnuckleAxisLocal;
public Vector3 KnuckleLineOrigin;
public Vector3 ThumbBaseOrigin;
public bool Calibrated;
public bool CalibratedIsLeft;
⋮----
private readonly List<FingerBoneBinding> _fingerBones = new List<FingerBoneBinding>();
private readonly List<BlendShapeBinding> _gripBlendShapes = new List<BlendShapeBinding>();
private readonly List<ProceduralHandMeshBinding> _proceduralHandMeshes = new List<ProceduralHandMeshBinding>();
private bool _gripRigInitialized = false;
⋮----
private float _gripAmount = 0f;
private float _releaseOpenPulse = 0f;
private bool _wasLocalArmedLastFrame = false;
private float _lastAppliedMeshGrip = -999f;
⋮----
public void CalibrateCustomArmBounds()
⋮----
private void InitializeGripRig()
⋮----
private void CalibrateProceduralHandMesh(ProceduralHandMeshBinding b, Vector3 bladeTip, Quaternion aimRot, bool isLeft)
⋮----
private void UpdateGripVisuals(Vector3 bladeTip, Quaternion aimRot, bool isLeft)
⋮----
private void OnDestroy()
⋮----
private PlayerTeam _appliedBandTeam = PlayerTeam.None;
⋮----
public void UpdateWristbandTeamColor(PlayerTeam team)
⋮----
private void LateUpdate()
⋮----
public static class Stick_ArmAndHandVisuals_Patch
⋮----
public static void Postfix(Stick __instance)
⋮----
public class ClientDiscFollower : MonoBehaviour
⋮----
public Puck Disc;
public Transform CustomDiscVisual;
public PuckElevationIndicator ElevationIndicator;
private float _visualSpinAngle = 0f;
private Vector3 _lastFrameWorldPos = Vector3.zero;
private float _smoothedWorldSpeed = 0f;
private float _visualWobble = 0f;
private bool _wasHeldLastFrame = false;
public static float GetMinimumCenterHeightForRotation(Quaternion rot)
⋮----
public void EnsureCustomDiscVisual()
⋮----
public static void ComputeHandGripTransform(Player holder, sbyte throwStyle, out Vector3 discPos, out Quaternion discRot)
⋮----
private static bool _showTunerGUI = false;
⋮----
private void Update()
⋮----
private void OnGUI()
⋮----
private void LateUpdate()
⋮----
private static Texture2D _sharedShadowTex;
private static Mesh _sharedShadowMesh;
⋮----
private GameObject _groundShadowObj;
private MeshRenderer _groundShadowRenderer;
private Material _groundShadowMat;
⋮----
private static Texture2D GetOrCreateShadowTexture()
⋮----
private static Mesh GetOrCreateSoftShadowMesh()
⋮----
private void EnsureGroundShadow()
⋮----
private void UpdateGroundShadow(bool isHeld)
⋮----
private void OnDisable()
⋮----
private void OnDestroy()
⋮----
public static class Puck_DiscSetup_Patch
⋮----
private static readonly FieldInfo _indicatorField = AccessTools.Field(typeof(Puck), "verticalityIndicator");
private static readonly FieldInfo _maxDistField = AccessTools.Field(typeof(PuckElevationIndicator), "maximumDistance");
⋮----
public static void Postfix(Puck __instance)
⋮----
public static class Puck_OnNetworkDespawn_Cleanup_Patch
⋮----
public static void Prefix(Puck __instance)
```

## File: UltimateMovementAndDive.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class Movement_TurfPhysics_Patch
⋮----
private static readonly FieldInfo _fAccel = AccessTools.Field(typeof(Movement), "forwardsAcceleration");
private static readonly FieldInfo _fSprintAccel = AccessTools.Field(typeof(Movement), "forwardsSprintAcceleration");
private static readonly FieldInfo _bAccel = AccessTools.Field(typeof(Movement), "backwardsAcceleration");
private static readonly FieldInfo _bSprintAccel = AccessTools.Field(typeof(Movement), "backwardsSprintAcceleration");
private static readonly FieldInfo _brakeAccel = AccessTools.Field(typeof(Movement), "brakeAcceleration");
private static readonly FieldInfo _drag = AccessTools.Field(typeof(Movement), "drag");
private static readonly FieldInfo _overspeedDrag = AccessTools.Field(typeof(Movement), "overspeedDrag");
private static readonly FieldInfo _turnAccel = AccessTools.Field(typeof(Movement), "turnAcceleration");
private static readonly FieldInfo _turnBrake = AccessTools.Field(typeof(Movement), "turnBrakeAcceleration");
private static readonly FieldInfo _turnMax = AccessTools.Field(typeof(Movement), "turnMaxSpeed");
⋮----
public static void Postfix(Movement __instance)
⋮----
public static class Skate_TurfTraction_Patch
⋮----
private static readonly FieldInfo _traction = AccessTools.Field(typeof(Skate), "traction");
⋮----
public static void Postfix(Skate __instance)
⋮----
public class UltimateRunningStrideController : MonoBehaviour
⋮----
public PlayerBody Body;
private float _stridePhase = 0f;
private float _lastSinSign = 1f;
private Vector3 _lastWorldPos = Vector3.zero;
private float _smoothedSpeed = 0f;
private Vector3 _initialMeshLocalPos = Vector3.zero;
private bool _capturedMeshPos = false;
private bool _checkedAnimator = false;
private bool _hasAnimatorFootsteps = false;
⋮----
private void Start()
⋮----
private void LateUpdate()
⋮----
public static class PlayerBody_RunningStrideAndMuteSkateAudio_Patch
⋮----
private static readonly PropertyInfo _playerIsReplayProp = AccessTools.Property(typeof(Player), "IsReplay");
private static readonly FieldInfo _playerIsReplayField = AccessTools.Field(typeof(Player), "IsReplay");
⋮----
private static bool IsReplayPlayerBody(PlayerBody body)
⋮----
public static void Postfix(PlayerBody __instance)
⋮----
public static class UltimateDiscTrackSuppressor
⋮----
private static bool _scanned = false;
private static readonly List<MemberInfo> _inputBoolWrapperMembers = new List<MemberInfo>();
private static readonly List<MemberInfo> _cameraBoolMembers = new List<MemberInfo>();
private static readonly List<MemberInfo> _inputActionMembers = new List<MemberInfo>();
private static readonly HashSet<UnityEngine.InputSystem.InputAction> _disabledActions =
⋮----
public static bool ShouldSuppressTrackForLocalPlayer()
⋮----
private static void EnsureScanned()
⋮----
private static void ScanTypeForTrackMembers(Type type, List<MemberInfo> boolTargets, List<MemberInfo> actionTargets)
⋮----
private static void ClassifyMember(
⋮----
public static void ApplySuppressionState(Player localPlayer, bool suppress)
⋮----
public static void SuppressPlayerCameraDirect(PlayerCamera cam)
⋮----
public static void RestoreDisabledActions()
⋮----
private static void DisableActionsOn(object instance)
⋮----
private static void ZeroOutMembers(object instance, List<MemberInfo> members)
⋮----
private static void ZeroOutBoolWrapper(object wrapper)
⋮----
public static class DiscTrack_SuppressWhileHolding_Patch
⋮----
private static readonly List<MethodBase> _targets = new List<MethodBase>();
⋮----
public static bool Prepare()
⋮----
public static IEnumerable<MethodBase> TargetMethods() => _targets;
⋮----
public static bool Prefix()
⋮----
public static class PlayerCamera_SuppressTrackTick_Patch
⋮----
private static readonly List<MethodBase> _targets = new List<MethodBase>();
⋮----
public static bool Prepare()
⋮----
public static IEnumerable<MethodBase> TargetMethods() => _targets;
⋮----
public static void Prefix(PlayerCamera __instance)
⋮----
public static class UltimateLocalThrowTelemetry
⋮----
public static bool IsHoldingDisc;
public static bool IsArmed;
public static bool WaitingForFreshLmb;
public static UltimateThrowType ThrowType = UltimateThrowType.Backhand;
public static float BladeRollDeg;
public static float Coil01;
public static float Whip01;
public static float Power01;
public static float Wobble01;
public static float PivotExtension01;
⋮----
public static float LastFeedbackTime = -999f;
public static string LastFeedbackText = "";
public static Color LastFeedbackColor = Color.white;
⋮----
public static readonly UltimateRulesManager.ThrowMotionTracker LocalTracker =
⋮----
public static void RecordFeedback(string text, Color color)
⋮----
public static void ResetHoldingState()
⋮----
// =========================================================================
// KEYBIND-AGNOSTIC JUMP & CROUCH/SLIDE READER (CLIENT & SERVER)
// Never falls back to hardcoded Space/Ctrl. Reads live InputActions,
// InputManager, PlayerInput wrappers, and Harmony-hooked native Jump calls.
// =========================================================================
public static class UltimateKeybindReader
⋮----
public Type DeclaringType;
public MemberInfo OuterMember;
public MemberInfo ClientInner;
public MemberInfo ServerInner;
public MemberInfo ValueInner;
public bool IsDirectBool;
public bool IsCounter;
⋮----
private static bool _membersScanned = false;
private static bool _loggedDiagnostics = false;
private static readonly List<InputMemberBinding> _jumpMembers = new List<InputMemberBinding>();
private static readonly List<InputMemberBinding> _crouchMembers = new List<InputMemberBinding>();
private static readonly List<MemberInfo> _actionContainerMembers = new List<MemberInfo>();
⋮----
private static readonly List<UnityEngine.InputSystem.InputAction> _jumpActions =
⋮----
private static readonly List<UnityEngine.InputSystem.InputAction> _crouchActions =
⋮----
// Tracks counter-based jump inputs (e.g. int/uint/byte press counters)
private static readonly Dictionary<ulong, long> _lastJumpCounterClient = new Dictionary<ulong, long>();
private static readonly Dictionary<ulong, long> _lastJumpCounterServer = new Dictionary<ulong, long>();
⋮----
private static float _lastActionScanTime = -999f;
private const float ActionRescanInterval = 1.5f;
⋮----
private static Type _inputManagerType;
⋮----
public static void ResetCache()
⋮----
private static void EnsureMembersScanned()
⋮----
private static void ScanType(Type type)
⋮----
private static void ClassifyMember(MemberInfo member, string name, Type memberType)
⋮----
private static MemberInfo FindInnerValueMember(Type t, string memberName, BindingFlags flags, out bool isCounter)
⋮----
private static bool IsStrictInputMemberName(string name, bool isJump)
⋮----
private static bool IsJumpActionName(string name)
⋮----
private static bool IsCrouchActionName(string name)
⋮----
private static bool IsExcludedActionMap(UnityEngine.InputSystem.InputAction action)
⋮----
private static bool HasEnabledAction(List<UnityEngine.InputSystem.InputAction> actions)
⋮----
private static void TryRegisterAction(UnityEngine.InputSystem.InputAction action, string hintName = null)
⋮----
private static object GetInputManagerInstance()
⋮----
private static void CollectActionsFromInstance(object instance)
⋮----
private static void RefreshClientActions(Player localPlayer)
⋮----
private static void LogDiagnostics()
⋮----
private static object ReadMember(MemberInfo m, object instance)
⋮----
private static bool EvaluateMembers(
⋮----
public static bool IsCrouchHeldClient(Player localPlayer)
⋮----
public static void CheckJumpClient(Player localPlayer, out bool pressedThisFrame, out bool isHeld)
⋮----
public static bool IsCrouchHeldServer(Player player)
⋮----
public static bool CheckJumpServer(Player player, out bool counterFired)
⋮----
public static class JumpInput_SkyJumpHook_Patch
⋮----
private static readonly List<MethodBase> _targets = new List<MethodBase>();
public static string HookedMethodSummary { get; private set; } = "NONE";
⋮----
public static bool Prepare()
⋮----
public static IEnumerable<MethodBase> TargetMethods() => _targets;
⋮----
public static void Prefix(object __instance, object[] __args)
⋮----
internal static class PlayerBodyNetVars
⋮----
private static readonly FieldInfo StaminaField = AccessTools.Field(typeof(PlayerBody), "stamina");
private static readonly FieldInfo IsSprintingField = AccessTools.Field(typeof(PlayerBody), "isSprinting");
private static readonly FieldInfo IsSlidingField = AccessTools.Field(typeof(PlayerBody), "isSliding");
private static readonly FieldInfo HasFallenField = AccessTools.Field(typeof(PlayerBody), "hasFallen");
⋮----
public static void SetStamina(PlayerBody body, float value)
⋮----
public static void SetIsSprinting(PlayerBody body, bool value)
⋮----
public static void SetIsSliding(PlayerBody body, bool value)
⋮----
public static void SetHasFallen(PlayerBody body, bool value)
⋮----
public static class UltimateDiveMod
⋮----
public const string DiveMessageName = "ULTIMATE/Dive";
⋮----
public static float MinStaminaForDive = 0.25f;
public static float MinAxis = 0.1f;
public static float DiveVelocity = 7.5f;
public static float DiveTorque = 13.5f;
public static float DiveAutoClearIfNoFallSeconds = 0.45f;
public static bool EnableDiveFallenDrag = true;
public static float DiveFallenDragAmount = 2.8f;
⋮----
internal static readonly Dictionary<ulong, float> DiveStartedAt = new Dictionary<ulong, float>();
internal static readonly HashSet<ulong> DiveToggled = new HashSet<ulong>();
internal static readonly Dictionary<ulong, RigidbodyConstraints> PreDiveConstraints = new Dictionary<ulong, RigidbodyConstraints>();
internal static readonly Dictionary<ulong, float> InstantRecoverLockUntil = new Dictionary<ulong, float>();
⋮----
public Quaternion StartRot;
public Quaternion TargetRot;
public float StartY;
public float StartedAt;
public float Duration;
⋮----
internal static readonly Dictionary<ulong, float> PendingDiveCatchRecover = new Dictionary<ulong, float>();
internal static readonly Dictionary<ulong, SmoothStandUpState> ActiveSmoothStandUps = new Dictionary<ulong, SmoothStandUpState>();
internal static readonly Dictionary<ulong, RigidbodyConstraints> DefaultBodyConstraints = new Dictionary<ulong, RigidbodyConstraints>();
⋮----
public Behaviour Component;
public bool Enabled;
public Dictionary<FieldInfo, object> Fields;
⋮----
internal static readonly Dictionary<ulong, List<ComponentSnapshot>> HealthyUprightSnapshots =
⋮----
public static void CaptureHealthyUprightState(PlayerBody body)
⋮----
public static void RestoreHealthyUprightState(PlayerBody body, bool logDiffs = false)
⋮----
internal static readonly Dictionary<ulong, sbyte> ClientStrafeState = new Dictionary<ulong, sbyte>();
internal static readonly Dictionary<ulong, bool> ClientThrowClutchHeld = new Dictionary<ulong, bool>();
internal static readonly Dictionary<ulong, float> LastCrouchTime = new Dictionary<ulong, float>();
internal static readonly Dictionary<ulong, float> LastSkyJumpTime = new Dictionary<ulong, float>();
internal static readonly Dictionary<ulong, bool> WasJumpingLastTick = new Dictionary<ulong, bool>();
internal static readonly Dictionary<ulong, float> LastGroundedTime = new Dictionary<ulong, float>();
⋮----
public static float StrafeRunSpeed = 5.8f;
public static float StrafeSprintSpeed = 7.6f;
public static float StrafeResponsiveness = 18.0f;
public static float SkyJumpVerticalVelocity = 5.1f;
public static float SkyJumpStaminaCost = 0.12f;
⋮----
private static CustomMessagingManager _registeredCmm = null;
⋮----
public static void EnsureNetworkRegistered()
⋮----
public static void Dispose()
⋮----
public static void ClientSendDiveAction()
⋮----
public static void ClientSendCancelThrowAction()
⋮----
public static void ClientSendStrafeState(sbyte strafeDir)
⋮----
public static void ClientSendSkyJumpAction()
⋮----
public static void ClientSendThrowClutchState(bool isPressed)
⋮----
public static void ServerCancelPlayerThrow(Player player)
⋮----
public static void ServerTrySkyJump(Player player)
⋮----
private static void OnDiveMessageReceived(ulong senderClientId, FastBufferReader reader)
⋮----
private static bool IsFaceOff() =>
⋮----
public static void TryStartDiveNow(PlayerInput input)
⋮----
public static void ClearDiveState(Player player)
⋮----
public static void MarkDiveCatchMomentumGlide(Player player)
⋮----
public static void BeginSmoothDiveCatchStandUp(PlayerBody body)
⋮----
private static void LogPlayerBodyDiagnostics(PlayerBody body)
⋮----
public static bool IsPlayerDiving(Player player)
⋮----
public class UltimateDiveClientInput : MonoBehaviour
⋮----
public PlayerBody Body;
private float _lastDiveSendTime = -999f;
private const float ClientDiveCooldown = 0.5f;
private sbyte _lastSentStrafe = 0;
private float _lastLocalCrouchTime = -999f;
private bool _wasJumpHeldLastFrame = false;
private bool _wasHoldingDisc = false;
private bool _isLmbClutchSent = false;
private bool _requireFreshLmbPress = false;
private Vector3 _localPivotAnchor = Vector3.zero;
private bool _hasLocalPivotAnchor = false;
private float _localCatchStartTime = 0f;
private static UltimateDiveClientInput _localInstance;
private static UIChat _cachedUIChat;
private int _lastSkyJumpSentFrame = -1;
⋮----
public static void OnNativeJumpDetected(Player player)
⋮----
private static bool IsTypingOrPaused()
⋮----
private void OnDisable()
⋮----
private void Update()
⋮----
private void UpdateHoldingDiscControls(Player player)
⋮----
public static class PlayerBody_DiveAutoClearAndDrag_Patch
⋮----
private static readonly FieldInfo _ambientDragField = AccessTools.Field(typeof(Movement), "ambientDrag")
⋮----
private static readonly PropertyInfo _ambientDragProp = AccessTools.Property(typeof(Movement), "AmbientDrag");
private static readonly FieldInfo _skateTractionField = AccessTools.Field(typeof(Skate), "traction");
⋮----
private static readonly MethodInfo _recoverMethod =
⋮----
internal static readonly Dictionary<ulong, float> PrevStamina = new Dictionary<ulong, float>();
internal static readonly Dictionary<ulong, float> PostDiveStabilizeUntil = new Dictionary<ulong, float>();
internal static readonly Dictionary<ulong, Skate[]> CachedSkates = new Dictionary<ulong, Skate[]>();
⋮----
internal static void TryInvokeNativeRecover(PlayerBody body)
⋮----
private static void SetPlayerSkateTraction(ulong id, PlayerBody body, float tractionValue)
⋮----
public static void Postfix(PlayerBody __instance)
⋮----
public static class PlayerBody_OnNetworkDespawn_DivePatch
⋮----
public static void Postfix(PlayerBody __instance)
⋮----
public static class PlayerCamera_ExtendFarClip_Patch
⋮----
public static void Postfix(PlayerCamera __instance)
⋮----
public static class PlayerBody_BlockFallAfterDiveCatch_Patch
⋮----
public static bool Prefix(PlayerBody __instance)
```

## File: UltimateRulesManager.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class UltimateRulesManager
⋮----
public static float FieldHalfLength = 50.0f;
public static float EndzoneZThreshold = 32.0f;
public static float FieldHalfWidth = 18.5f;
public static float BrickMarkZ = 14.0f;
public static float MarkerRadius = 4.5f;
public static float DoubleTeamRadius = 4.5f;
public static float DoubleTeamGuardOtherRadius = 2.5f;
public static float DoubleTeamPushSpeed = 14.0f;
public static float DoubleTeamResetGrace = 1.0f;
public static float DiscSpaceRadius = 1.65f;
public static float DiscSpacePushSpeed = 7.5f;
public static float MarkBlockHandRadius = 0.50f;
⋮----
public static float CatchMomentumGraceDuration = 0.65f;
public static float CatchMomentumDecelRate = 13.5f;
public static bool IsHolderPivotLocked = false;
public static Vector3 CatchInitialSpot = Vector3.zero;
public static bool CaughtInCentralZone = false;
⋮----
public static float PivotMaxRadius = 0.85f;
public static float PivotLungeSpeed = 4.4f;
public static Vector3 PivotAnchorPos = Vector3.zero;
public static readonly Dictionary<ulong, Vector3> PlayerPivotAnchors = new Dictionary<ulong, Vector3>();
⋮----
public static Player Holder = null;
public static Player GoalCelebrationHolder = null;
public static Puck GoalCelebrationDisc = null;
public static Player LastThrower = null;
public static Player SecondLastThrower = null;
public static PlayerTeam OffensiveTeam = PlayerTeam.None;
public static PlayerTeam PullingTeam = PlayerTeam.Blue;
public static bool IsPullPlay = false;
public static bool IsCurrentThrowPull = false;
public static bool IsDiscInFlight = false;
public static UltimateThrowType ActiveFlightThrowType = UltimateThrowType.Backhand;
public static bool IsDiscTumblingOnGround = false;
public static float ActiveFlightSpinSign = 1f;
public static float ActiveFlightWobble = 0f;
public static float FirstGroundTouchTime = 0f;
public static bool WasTippedInFlight = false;
public static bool WasDefensiveBlock = false;
public static Player LastDeflector = null;
public static float LastDeflectionTime = 0f;
public static GamePhase LastObservedPhase = GamePhase.None;
public static PlayerTeam LastTurnoverTeam = PlayerTeam.None;
⋮----
public static Vector3 LastInBoundsFlightPos = Vector3.zero;
public static bool WentOutOfBoundsInFlight = false;
⋮----
public static float CatchTime = 0f;
public static float ReleaseTime = 0f;
public static float StallCount = 0f;
public static float StallDuration = 10.0f;
public static int LastStallAnnounced = 0;
public static Player ActiveMarker = null;
public static float LastDoubleTeamWarningTime = 0f;
public static float DoubleTeamPenaltyUntil = 0f;
public static bool IsDoubleTeamActive = false;
⋮----
public static float DiscStationaryStartTime = 0f;
public static int LastPreStallAnnounced = 0;
public static int LastPullHoldAnnounced = 0;
public static float PreStallDuration = 12.0f;
public static float PullPreStallDuration = 15.0f;
public static bool IsDiscForceGrounded = false;
public static Vector3 ForcedGroundSpot = Vector3.zero;
public static float GroundPickupUnlockTime = 0f;
⋮----
public static bool TryGetPivotAnchor(ulong clientId, out Vector3 anchor)
⋮----
public static void SetPivotAnchor(ulong clientId, Vector3 anchor)
⋮----
public static void ClearPivotAnchor(ulong clientId)
⋮----
public static float GetPivotExtension01(Player holder)
⋮----
public class DiscFlightState
⋮----
public Player Holder = null;
public Player LastThrower = null;
public Player SecondLastThrower = null;
public bool IsDiscInFlight = false;
public bool IsDiscTumblingOnGround = false;
public UltimateThrowType ActiveFlightThrowType = UltimateThrowType.Backhand;
public float ActiveFlightSpinSign = 1f;
public float ActiveFlightWobble = 0f;
public float FirstGroundTouchTime = 0f;
public bool WasTippedInFlight = false;
public bool WasDefensiveBlock = false;
public Player LastDeflector = null;
public float LastDeflectionTime = 0f;
public float CatchTime = 0f;
public float ReleaseTime = 0f;
public Vector3 LastInBoundsFlightPos = Vector3.zero;
public bool WentOutOfBoundsInFlight = false;
public bool IsHolderPivotLocked = false;
public Vector3 CatchInitialSpot = Vector3.zero;
public Vector3 PivotAnchorPos = Vector3.zero;
public bool CaughtInCentralZone = false;
public bool IsDiscForceGrounded = false;
public Vector3 ForcedGroundSpot = Vector3.zero;
public float GroundPickupUnlockTime = 0f;
⋮----
public static readonly Dictionary<Puck, DiscFlightState> DiscStates = new Dictionary<Puck, DiscFlightState>();
⋮----
public static DiscFlightState GetDiscState(Puck disc)
⋮----
public static float SprintStaminaDrainMultiplier = 0.25f;
⋮----
public static Vector3 GetHandWorldPosition(Stick stick, out Vector3 shoulderAnchor, out Vector3 shaftDir)
⋮----
public static Vector3 GetHandWorldPosition(Stick stick)
⋮----
public static Vector3 LastDiscFramePos = Vector3.zero;
⋮----
public static PlayerTeam GetTeam(Player player)
⋮----
public static bool AreOpponents(Player a, Player b)
⋮----
public static Dictionary<ulong, ThrowMotionTracker> WindupTrackers = new Dictionary<ulong, ThrowMotionTracker>();
⋮----
public static object ActiveGameModeInstance = null;
private static MethodInfo _scoreGoalMethod;
⋮----
public class ThrowMotionTracker
⋮----
public static float WhipEffortScale = 1.2f;
⋮----
public static float SwingSideInfluence = 0.90f;
public static float MaxSwingDeflectionDeg = 42.0f;
public static float SwingDirectionDeadzone = 0.35f;
⋮----
private const float WhipPeakHoldSeconds = 0.18f;
private const float WhipPostHoldDecayRate = 1.85f;
private const float TravelPeakHoldSeconds = 0.24f;
private const float TravelPostHoldDecayRate = 0.55f;
private const float SwingPeakHoldSeconds = 0.11f;
⋮----
public bool IsArmed = false;
public bool RequireFreshLmbPress = false;
public float ArmStartTime = 0f;
⋮----
public bool HasCommittedOverhead = false;
public UltimateThrowType CommittedOverheadType = UltimateThrowType.Hammer;
⋮----
public Vector3 PrevLocalHand = Vector3.zero;
public Vector3 PrevWorldHandPos = Vector3.zero;
public Vector3 PrevBodyPos = Vector3.zero;
public Vector3 SmoothedLocalVel = Vector3.zero;
public Vector3 PrevSmoothedLocalVel = Vector3.zero;
public Vector3 SmoothedHorizWorldVel = Vector3.zero;
public Vector3 SmoothedReleaseSwingVel = Vector3.zero;
public Vector3 ReleaseSwingVector = Vector3.zero;
public Vector2 PrevStickAngle = Vector2.zero;
public float SmoothedAngularSpeed = 0f;
public float PrevBladeAngle = 0f;
⋮----
public float StrokeDistance = 0f;
public float PeakTravel = 0f;
public float CoilSweepDeg = 0f;
public float PeakCoil = 0f;
public float PeakWhip = 0f;
public float PeakAngularWhip = 0f;
public float SmoothedOffPlane = 0f;
public float SmoothedJerk = 0f;
public float EstimatedWobble = 0f;
public float VerticalReleaseVel = 0f;
⋮----
private Vector3 _deepestCoilHand = Vector3.zero;
private Vector2 _deepestCoilAngle = Vector2.zero;
private float _lastWhipPeakTime = -999f;
private float _lastAngularWhipPeakTime = -999f;
private float _lastTravelPeakTime = -999f;
private float _lastSwingPeakTime = -999f;
private float _lastOverheadActiveTime = -999f;
private UltimateThrowType _lastThrowType = UltimateThrowType.Backhand;
⋮----
public void OnCatchOrPickup(Player holder)
⋮----
public void CancelArm()
⋮----
public void BeginArm(PlayerBody body, Stick stick, Vector2 stickAngle, float bladeAngle, UltimateThrowType throwType)
⋮----
public UltimateThrowType ResolveThrowTypeDuringArm(Player holder, UltimateThrowType detectedType, ref float spinSign)
⋮----
public void UpdateArm(
⋮----
public float GetCombinedThrowPower(UltimateThrowType throwType, float pivotExtension01)
⋮----
public Vector3 ComputeReleaseHorizontalDirection(Vector3 baseAimForward)
⋮----
public void Reset()
⋮----
public static bool IsWarmup =>
⋮----
public static bool IsLiveDiscPhase
⋮----
public static void FreezeDisc(Puck disc, RigidbodyConstraints constraints = RigidbodyConstraints.FreezeAll)
⋮----
public static void UnfreezeDisc(Puck disc)
⋮----
public static void TeleportPlayerBody(PlayerBody body, Vector3 position, Quaternion rotation)
⋮----
public static void Initialize()
⋮----
public static void Dispose()
⋮----
public static void ResetPlayState()
⋮----
public static bool IsPositionOutOfBounds(Vector3 pos)
⋮----
public static UltimateThrowType DetermineThrowType(Player holder, out float spinSign)
⋮----
public static UltimateThrowType DetermineThrowType(
⋮----
public static bool IsInAttackingEndzone(Player player)
⋮----
public static bool IsInDefendingEndzone(Player player)
⋮----
public static PlayerTeam? GetEndzoneTeamAtPosition(Vector3 pos)
⋮----
public static void BroadcastAnnouncement(string message, string color = "#ffe97f")
⋮----
public static void TriggerGoal(PlayerTeam scoringTeam, Player receiver, Player thrower, Player secondAssist, Puck disc)
⋮----
public static class Puck_UltimatePhysicsAndCatch_Patch
⋮----
private static void LoadDiscState(UltimateRulesManager.DiscFlightState ds)
⋮----
private static void SaveDiscState(UltimateRulesManager.DiscFlightState ds)
⋮----
private static void EnforceDiscSpaceBuffer(Player holder, IEnumerable<Player> allPlayers)
⋮----
private static float _lastWindTickTime = -1f;
⋮----
private static void UpdateGroundedDiscPreStall(Puck disc, Rigidbody rb)
⋮----
public static void Postfix(Puck __instance)
⋮----
private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
⋮----
private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point, out float t)
⋮----
public Player Player;
public Vector3 Pos;
public float HorizDist;
public bool InsideStrictRadius;
⋮----
private static bool IsDefenderGuardingAnotherAttacker(
⋮----
private static bool UpdateMarkerAndStallCount(
⋮----
private static void EstablishPivotAfterMomentumStop(Player holder, bool isWarmup)
⋮----
private static void EnforcePrePullGoalLineOffsides()
⋮----
private static void OnGamePhaseChanged(Puck disc, GamePhase prevPhase, GamePhase newPhase)
⋮----
private static void EnforceGoalLineLineup(Puck disc)
⋮----
private static void AnnounceTurnover(bool isOutOfBounds, Vector3 outOfBoundsCrossingSpot)
⋮----
private static Vector3 GetOutOfBoundsPullSpot(Vector3 crossingSpot, PlayerTeam receivingTeam)
⋮----
private static void ResolveRimGroundContactAndTumble(Puck disc, Rigidbody rb, float minCenterY)
⋮----
public static void EnsureValidPullingTeam()
⋮----
public static void SetupPullDiscAndTeam(Puck disc, bool isPlayStart)
⋮----
private static Vector3 GetLegalFieldSpotAfterTurnover(Vector3 rawSpot)
⋮----
private static bool IsOutsideFencePerimeter(Vector3 pos)
⋮----
private static Vector3 GetWarmupSidelineReturnSpot(Vector3 rawSpot)
⋮----
private static void FlattenAndFreezeDiscOnGround(Puck disc, Rigidbody rb, Vector3 groundSpot, bool resetPreStallTimer = false)
⋮----
private static void ExecuteMotionThrow(
⋮----
private static void ApplyAirborneDeflection(Puck disc, Rigidbody rb, Player deflector, Vector3 contactCenter, bool isHandTip, float bladeFactor = 0.5f)
⋮----
private static void HandlePlayerCatch(Puck disc, Player catcher)
⋮----
private static void WalkHolderToGoalLineIfInEndzone(Player holder)
⋮----
private static void ApplyFrisbeeAerodynamics(Puck disc, Rigidbody rb)
⋮----
public static class PlayerBody_RemoveGoaliePads_Patch
⋮----
public static void Postfix(PlayerBody __instance)
⋮----
public static class StandardGameMode_OnFaceOffStarted_Patch
⋮----
public static void Postfix(object __instance)
⋮----
public static class PuckManager_SingleDiscOnly_Patch
⋮----
public static void Postfix(PuckManager __instance, PucksForPhaseSpawnRequested message)
⋮----
public static class PlayerSpawning_EndzoneGoalLines_Patches
⋮----
public static void GetGoalLineSpawnForPlayer(Player player, out Vector3 spawnPos, out Quaternion spawnRot)
⋮----
public static void ForcePositionAttackerAwake(PlayerPosition __instance)
⋮----
public static void ForcePositionAttackerOnPostSpawn(PlayerPosition __instance)
⋮----
public static void EnsurePositionNumberBeforeUpdate(PlayerPosition playerPosition)
⋮----
public static void ForceAttackerGameStateRole(ref PlayerRole? role)
⋮----
public static void OverrideSpawnCharacter(Player __instance, ref Vector3 position, ref Quaternion rotation, ref PlayerRole role)
⋮----
public static void OverrideSpawnPlayerBody(Player __instance, ref Vector3 position, ref Quaternion rotation, ref PlayerRole role)
⋮----
public static void OverrideSpawnStick(ref PlayerRole role)
⋮----
public static class PlayerController_BlockMidPlayRespawn_Patches
⋮----
private static MethodBase _targetMethod;
⋮----
public static bool Prepare()
⋮----
public static MethodBase TargetMethod() => _targetMethod;
⋮----
public static bool BlockPositionSelectDuringPlay()
```

## File: UltimateFrisbeePlugin.cs
```csharp
namespace PuckUltimateFrisbeeMod
⋮----
public static class NetworkRoles
⋮----
public static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
public static bool IsClient => NetworkManager.Singleton != null && NetworkManager.Singleton.IsClient;
⋮----
public class UltimateFrisbeePlugin : IPuckPlugin
⋮----
private static bool _isAlreadyEnabled = false;
private Harmony _harmony;
public static readonly global::Logger ModLogger = new global::Logger("UltimateFrisbeeMod");
public static string PluginDirectory;
⋮----
public static bool IsHeadlessServer =>
⋮----
private static string ResolvePluginDirectory(string assemblyDirectory)
⋮----
public bool OnEnable()
⋮----
public bool OnDisable()
⋮----
public static class UltimateVisualTuning
⋮----
public static Vector3 ArmRotationOffset = new Vector3(-90f, 180f, -0.1f);
public static Vector3 ArmPositionOffset = new Vector3(0f, 0f, -0.12f);
public static float ArmThicknessMultiplier = 1.0f;
public static float ArmLengthMultiplier = 0.58f;
⋮----
public static float ArmHorizontalCompression = 0.68f;
public static float ArmMaxHorizontalReach = 1.05f;
public static float ArmVerticalMultiplier = 1.25f;
⋮----
public static float FingerKnuckleCurlDeg = 19.9f;
public static float FingerMidCurlDeg = 23.3f;
public static float FingerTipCurlDeg = 27.5f;
public static float ThumbCurlDeg = 10.0f;
⋮----
public static float ArmReachCompression
⋮----
public static float ArmScale
⋮----
public static Vector3 DiscMeshRotationOffset = new Vector3(-90f, 0f, 0f);
public static float DiscMeshScale = 2.5f;
⋮----
public static float DiscWorldRadius = 0.24f;
public static float DiscHalfThickness = 0.035f;
public static float WristRollMultiplier = 3.25f;
⋮----
public static Vector3 HeldDiscHandOffset = new Vector3(-0.068f, 0.125f, 0.061f);
public static Vector3 HeldDiscPitchOffset = new Vector3(-13.4f, 0f, 2.6f);
```
