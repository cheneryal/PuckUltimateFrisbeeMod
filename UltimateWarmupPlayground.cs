using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PuckUltimateFrisbeeMod
{
    public enum WarmupAutoPassMode : byte
    {
        Auto = 0,
        Cut = 1,
        Layout = 2,
        Sky = 3
    }

    public static class UltimateWarmupPlayground
    {
        public const string WarmupMessageName = "ULTIMATE/Warmup";

        private const byte OpClientRecallDisc       = 1;
        private const byte OpClientAutoPass         = 2;
        private const byte OpClientToggleDiscGolf   = 3;
        private const byte OpClientToggleJackpot    = 4;

        private const byte OpServerDiscGolfState    = 10;
        private const byte OpServerTelemetryCard    = 11;
        private const byte OpServerRecordsSync      = 12;
        private const byte OpServerClearAll         = 13;
        private const byte OpServerDiscColorSync    = 14;
        private const byte OpServerAllGolfVisuals   = 15;
        private const byte OpServerJackpotSync      = 16;

        [Serializable]
        private class WarmupRecordsData
        {
            public int CourseHoleCount = 0;
            public float LongestLayoutMeters = 0f;
            public string LongestLayoutHolder = "";
            public int BestRallyStreak = 0;
            public string BestRallyHolders = "";
            public int BestGolfVsPar = 999;
            public float BestGolfTimeSeconds = 0f;
            public string BestGolfHolder = "";
            public float FastestGolfSeconds = 0f;
            public int FastestGolfVsPar = 999;
            public string FastestGolfHolder = "";
        }

        public struct DiscGolfHole
        {
            public string Name;
            public int Par;
            public Vector3 TeePos;
            public Vector3 BasketPos;
            public float BasketHeight;
        }

        public class WarmupToast
        {
            public string Headline;
            public string Subline;
            public Color Accent;
            public float SpawnTime;
            public float Duration;
        }

        public struct ActiveGolferVisual
        {
            public ulong ClientId;
            public int HoleIndex;
            public Color32 Color;
            public string PlayerName;
        }

        public struct JackpotScoreEntry
        {
            public string Name;
            public int Score;
        }

        private struct IgnoredColliderPair : IEquatable<IgnoredColliderPair>
        {
            public Collider DiscCol;
            public Collider PlayerCol;

            public bool Equals(IgnoredColliderPair other)
            {
                return ReferenceEquals(DiscCol, other.DiscCol) && ReferenceEquals(PlayerCol, other.PlayerCol);
            }

            public override bool Equals(object obj)
            {
                return obj is IgnoredColliderPair other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h1 = DiscCol != null ? DiscCol.GetHashCode() : 0;
                    int h2 = PlayerCol != null ? PlayerCol.GetHashCode() : 0;
                    return (h1 * 397) ^ h2;
                }
            }
        }

        internal static class DiscGolfCollisionIsolator
        {
            private static readonly Dictionary<Puck, HashSet<IgnoredColliderPair>> _pairsByDisc =
                new Dictionary<Puck, HashSet<IgnoredColliderPair>>();

            public static void IgnoreNonOwnersForDisc(Puck disc, ulong ownerClientId)
            {
                if (disc == null || ownerClientId == ulong.MaxValue) return;

                var discCols = disc.GetComponentsInChildren<Collider>(false);
                if (discCols == null || discCols.Length == 0) return;

                if (!_pairsByDisc.TryGetValue(disc, out var pairs))
                {
                    pairs = new HashSet<IgnoredColliderPair>();
                    _pairsByDisc[disc] = pairs;
                }

                foreach (Player other in PlayerRegistry.GetPlayers(false))
                {
                    if (other == null || !other.IsCharacterSpawned || other.OwnerClientId == ownerClientId)
                        continue;

                    IgnoreAgainstTransform(discCols, other.PlayerBody != null ? other.PlayerBody.transform : null, pairs);
                    IgnoreAgainstTransform(discCols, other.Stick != null ? other.Stick.transform : null, pairs);
                }

                foreach (Puck otherDisc in PuckRegistry.GetPucks(false))
                {
                    if (otherDisc == null || otherDisc == disc || otherDisc.IsReplay)
                        continue;

                    IgnoreAgainstTransform(discCols, otherDisc.transform, pairs);
                }
            }

            private static void IgnoreAgainstTransform(
                Collider[] discCols,
                Transform targetRoot,
                HashSet<IgnoredColliderPair> pairs)
            {
                if (targetRoot == null) return;
                var targetCols = targetRoot.GetComponentsInChildren<Collider>(false);
                if (targetCols == null || targetCols.Length == 0) return;

                for (int i = 0; i < discCols.Length; i++)
                {
                    Collider dc = discCols[i];
                    if (dc == null || !dc.enabled || !dc.gameObject.activeInHierarchy) continue;

                    for (int j = 0; j < targetCols.Length; j++)
                    {
                        Collider pc = targetCols[j];
                        if (pc == null || !pc.enabled || !pc.gameObject.activeInHierarchy) continue;

                        var pair = new IgnoredColliderPair { DiscCol = dc, PlayerCol = pc };
                        if (!pairs.Add(pair)) continue;

                        Physics.IgnoreCollision(dc, pc, true);
                    }
                }
            }

            public static void RestoreAllCollisionsForDisc(Puck disc)
            {
                if (disc == null) return;
                if (_pairsByDisc.TryGetValue(disc, out var pairs))
                {
                    foreach (var pair in pairs)
                    {
                        if (pair.DiscCol != null && pair.PlayerCol != null &&
                            pair.DiscCol.enabled && pair.PlayerCol.enabled &&
                            pair.DiscCol.gameObject.activeInHierarchy &&
                            pair.PlayerCol.gameObject.activeInHierarchy)
                        {
                            Physics.IgnoreCollision(pair.DiscCol, pair.PlayerCol, false);
                        }
                    }
                    _pairsByDisc.Remove(disc);
                }
            }

            public static void RestoreAll()
            {
                var allDiscs = _pairsByDisc.Keys.ToList();
                for (int i = 0; i < allDiscs.Count; i++)
                {
                    RestoreAllCollisionsForDisc(allDiscs[i]);
                }
                _pairsByDisc.Clear();
            }
        }

        // Distinct vibrant colors for personal Disc Golf discs
        private static readonly Color32[] DiscGolfPalette = new Color32[]
        {
            new Color32(0,   229, 255, 255), // Electric Cyan
            new Color32(255, 46,  151, 255), // Hot Magenta
            new Color32(255, 214, 10,  255), // Solar Gold
            new Color32(124, 255, 0,   255), // Volt Lime
            new Color32(255, 107, 0,   255), // Neon Orange
            new Color32(181, 107, 255, 255)  // Vivid Violet
        };

        private static readonly Color32 JackpotGoldColor = new Color32(255, 210, 30, 255);

        // Jackpot ("500") Arena Config
        public static readonly Vector3 JackpotZoneCenter = new Vector3(0f, 0f, 14f);
        public const float JackpotZoneRadius = 12.0f;
        public const int JackpotWinScore = 500;

        // 18-Hole Stadium Course (Front 9 Par 21 + Back 9 Par 21 = Par 42)
        public static readonly DiscGolfHole[] CourseHoles = new DiscGolfHole[]
        {
            // --- FRONT 9 ---
            new DiscGolfHole { Name = "Warmup Ace Run",     Par = 2, TeePos = new Vector3(0f, 0f, -14f),   BasketPos = new Vector3(0f, 0f, 10f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Left Sideline Bend", Par = 2, TeePos = new Vector3(11f, 0f, -18f),  BasketPos = new Vector3(-13f, 0f, 14f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Forehand Alley",     Par = 2, TeePos = new Vector3(-12f, 0f, -16f), BasketPos = new Vector3(13f, 0f, 16f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Blue Corner Pylon",  Par = 3, TeePos = new Vector3(-10f, 0f, -22f), BasketPos = new Vector3(14f, 0f, 38f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Crosswind Test",     Par = 2, TeePos = new Vector3(-15f, 0f, 4f),   BasketPos = new Vector3(15f, 0f, 6f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Sky Basket",         Par = 2, TeePos = new Vector3(0f, 0f, 22f),    BasketPos = new Vector3(0f, 0f, -4f),    BasketHeight = 3.35f },
            new DiscGolfHole { Name = "The Big Huck",       Par = 3, TeePos = new Vector3(0f, 0f, -32f),   BasketPos = new Vector3(0f, 0f, 32f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Red Endzone Island", Par = 2, TeePos = new Vector3(12f, 0f, 12f),   BasketPos = new Vector3(-8f, 0f, -36f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Front-9 Finale",     Par = 3, TeePos = new Vector3(-13f, 0f, -36f), BasketPos = new Vector3(12f, 0f, 34f),   BasketHeight = 1.35f },

            // --- BACK 9 ---
            new DiscGolfHole { Name = "Midfield Quickdraw", Par = 2, TeePos = new Vector3(14f, 0f, 18f),   BasketPos = new Vector3(-4f, 0f, 4f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Hammer Loft",        Par = 2, TeePos = new Vector3(-12f, 0f, -8f),  BasketPos = new Vector3(10f, 0f, 12f),   BasketHeight = 3.85f },
            new DiscGolfHole { Name = "Sideline Slicer",    Par = 2, TeePos = new Vector3(15f, 0f, -34f),  BasketPos = new Vector3(15f, 0f, 14f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Backhand Sweeper",   Par = 2, TeePos = new Vector3(-15f, 0f, 34f),  BasketPos = new Vector3(-15f, 0f, -14f), BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Endzone Diagonal",   Par = 3, TeePos = new Vector3(-14f, 0f, 42f),  BasketPos = new Vector3(14f, 0f, -26f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Elevated Corner",    Par = 2, TeePos = new Vector3(12f, 0f, -26f),  BasketPos = new Vector3(-12f, 0f, -42f), BasketHeight = 3.15f },
            new DiscGolfHole { Name = "Goal-Line Thread",   Par = 3, TeePos = new Vector3(-14f, 0f, -42f), BasketPos = new Vector3(10f, 0f, 22f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Tower Ace Run",      Par = 2, TeePos = new Vector3(0f, 0f, 38f),    BasketPos = new Vector3(0f, 0f, 14f),    BasketHeight = 4.10f },
            new DiscGolfHole { Name = "Full-Field Monster", Par = 3, TeePos = new Vector3(-14f, 0f, -44f), BasketPos = new Vector3(14f, 0f, 44f),   BasketHeight = 1.35f }
        };

        private class PlayerDiscGolfSession
        {
            public bool Active;
            public int HoleIndex;
            public int HoleStrokes;
            public int TotalStrokes;
            public int TotalParCompleted;
            public bool HasThrownOnHole;
            public Vector3 CurrentLiePos;
            public Puck ActiveCourseDisc;
            public Color32 DiscColor;
            public float CourseStartTime = -1f;
            public float NextHoleAdvanceAt = -1f;
        }

        private static CustomMessagingManager _registeredCmm;
        private static GameObject _clientRuntimeObj;

        // Server Disc Golf & Helper state
        private static readonly Dictionary<ulong, PlayerDiscGolfSession> _serverGolfSessions = new Dictionary<ulong, PlayerDiscGolfSession>();
        private static readonly Dictionary<ulong, float> _lastRecallTime = new Dictionary<ulong, float>();
        private static readonly Dictionary<ulong, float> _lastAutoPassTime = new Dictionary<ulong, float>();
        private static readonly Dictionary<ulong, int> _layoutCatchStreaks = new Dictionary<ulong, int>();
        private static readonly Dictionary<ulong, int> _autoPassCycleIndex = new Dictionary<ulong, int>();
        private static int _nextPaletteIndex = 0;
        private static float _nextColorResyncTime = 0f;
        private static bool _recordsLoaded = false;
        private static float _nextRecordsResyncTime = 0f;
        private static int _lastWarmupPlayerCount = 0;

        // Server Jackpot ("500") state
        private static bool _serverJackpotActive = false;
        private static readonly HashSet<ulong> _serverJackpotParticipants = new HashSet<ulong>();
        private static readonly Dictionary<ulong, int> _serverJackpotScores = new Dictionary<ulong, int>();
        private static Puck _serverJackpotDisc = null;
        private static float _serverJackpotNextLaunchAt = -1f;
        private static float _serverJackpotReleaseHolderAt = -1f;
        private static bool _serverJackpotRoundInFlight = false;
        private static float _serverJackpotRoundLaunchedAt = -999f;
        private static string _serverJackpotStatusText = "";

        // Persistent Warmup Records (server-authoritative, saved to warmup_records.json)
        public static float RecordLongestLayoutMeters = 0f;
        public static string RecordLongestLayoutHolder = "";
        public static int RecordBestRallyStreak = 0;
        public static string RecordBestRallyHolders = "";
        public static int RecordBestGolfVsPar = 999;
        public static float RecordBestGolfTimeSeconds = 0f;
        public static string RecordBestGolfHolder = "";
        public static float RecordFastestGolfSeconds = 0f;
        public static int RecordFastestGolfVsPar = 999;
        public static string RecordFastestGolfHolder = "";

        // Client synced state
        public static bool ClientGolfActive = false;
        public static int ClientGolfHoleIndex = 0;
        public static int ClientGolfHoleStrokes = 0;
        public static int ClientGolfTotalVsPar = 0;
        public static Vector3 ClientGolfLiePos = Vector3.zero;
        public static bool ClientGolfHasThrown = false;
        public static Color32 ClientGolfDiscColor = new Color32(0, 229, 255, 255);
        public static float ClientGolfElapsedBase = -1f;
        public static float ClientGolfElapsedReceivedAt = 0f;
        public static bool ClientGolfTimerRunning = false;
        public static WarmupAutoPassMode ClientSelectedPassMode = WarmupAutoPassMode.Auto;

        // Client Jackpot state
        public static bool ClientJackpotActive = false;
        public static bool ClientLocalInJackpot = false;
        public static string ClientJackpotStatus = "";
        public static readonly List<JackpotScoreEntry> ClientJackpotScores = new List<JackpotScoreEntry>();

        // Client shared maps
        public static readonly Dictionary<ulong, Color32> ClientDiscGolfColors = new Dictionary<ulong, Color32>();
        public static readonly Dictionary<ulong, ulong> ClientDiscGolfOwners = new Dictionary<ulong, ulong>();
        public static readonly List<ActiveGolferVisual> ClientActiveGolfers = new List<ActiveGolferVisual>();
        public static int ClientGolfVisualsVersion = 0;
        public static readonly List<WarmupToast> ClientToasts = new List<WarmupToast>();

        public static void Initialize()
        {
            LoadPersistentRecords();
            EnsureNetworkRegistered();
            EnsureClientRuntime();
        }

        public static void Dispose()
        {
            UnregisterNetwork();
            ReleaseAllDiscGolfClaims();
            ServerStopJackpot(broadcast: false);
            DiscGolfCollisionIsolator.RestoreAll();
            _serverGolfSessions.Clear();
            _lastRecallTime.Clear();
            _lastAutoPassTime.Clear();
            _layoutCatchStreaks.Clear();
            _autoPassCycleIndex.Clear();
            ResetClientState();

            if (_clientRuntimeObj != null)
            {
                UnityEngine.Object.Destroy(_clientRuntimeObj);
                _clientRuntimeObj = null;
            }
        }

        public static void ResetClientState()
        {
            ClientGolfActive = false;
            ClientGolfHoleIndex = 0;
            ClientGolfHoleStrokes = 0;
            ClientGolfTotalVsPar = 0;
            ClientGolfHasThrown = false;
            ClientGolfElapsedBase = -1f;
            ClientGolfTimerRunning = false;
            ClientJackpotActive = false;
            ClientLocalInJackpot = false;
            ClientJackpotStatus = "";
            ClientJackpotScores.Clear();
            ClientDiscGolfColors.Clear();
            ClientDiscGolfOwners.Clear();
            ClientActiveGolfers.Clear();
            ClientGolfVisualsVersion++;
            ClientToasts.Clear();
        }

        public static void EnqueueClientToast(string headline, string subline, string hexColor, float duration = 4.5f)
        {
            if (string.IsNullOrEmpty(headline)) return;
            Color acc;
            if (!ColorUtility.TryParseHtmlString(hexColor, out acc))
                acc = (Color)new Color32(74, 158, 255, 255);

            ClientToasts.Add(new WarmupToast
            {
                Headline = headline,
                Subline = subline ?? "",
                Accent = acc,
                SpawnTime = Time.unscaledTime,
                Duration = duration
            });

            while (ClientToasts.Count > 3)
                ClientToasts.RemoveAt(0);
        }

        public static void EnsureNetworkRegistered()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.CustomMessagingManager == null) return;
            if (_registeredCmm == nm.CustomMessagingManager) return;

            UnregisterNetwork();
            _registeredCmm = nm.CustomMessagingManager;
            _registeredCmm.RegisterNamedMessageHandler(WarmupMessageName, OnWarmupMessageReceived);
        }

        public static void UnregisterNetwork()
        {
            if (_registeredCmm != null)
            {
                try { _registeredCmm.UnregisterNamedMessageHandler(WarmupMessageName); } catch { }
                _registeredCmm = null;
            }
        }

        public static void EnsureClientRuntime()
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer) return;
            if (_clientRuntimeObj != null) return;

            _clientRuntimeObj = new GameObject("UltimateWarmupPlaygroundClient");
            UnityEngine.Object.DontDestroyOnLoad(_clientRuntimeObj);
            _clientRuntimeObj.AddComponent<UltimateWarmupClientController>();
        }

        // =====================================================================
        // PERSISTENT RECORDS (warmup_records.json)
        // =====================================================================
        private static string GetRecordsFilePath()
        {
            string dir = UltimateFrisbeePlugin.IsHeadlessServer
                ? Directory.GetCurrentDirectory()
                : (!string.IsNullOrEmpty(UltimateFrisbeePlugin.PluginDirectory)
                    ? UltimateFrisbeePlugin.PluginDirectory
                    : Directory.GetCurrentDirectory());
            return Path.Combine(dir, "warmup_records.json");
        }

        public static void LoadPersistentRecords()
        {
            if (_recordsLoaded) return;
            _recordsLoaded = true;

            try
            {
                string path = GetRecordsFilePath();
                if (!File.Exists(path)) return;

                string json = File.ReadAllText(path);
                var data = JsonUtility.FromJson<WarmupRecordsData>(json);
                if (data == null) return;

                RecordLongestLayoutMeters = data.LongestLayoutMeters;
                RecordLongestLayoutHolder = data.LongestLayoutHolder ?? "";
                RecordBestRallyStreak     = data.BestRallyStreak;
                RecordBestRallyHolders    = data.BestRallyHolders ?? "";

                if (data.CourseHoleCount == CourseHoles.Length)
                {
                    RecordBestGolfVsPar       = data.BestGolfVsPar;
                    RecordBestGolfTimeSeconds = data.BestGolfTimeSeconds;
                    RecordBestGolfHolder      = data.BestGolfHolder ?? "";
                    RecordFastestGolfSeconds  = data.FastestGolfSeconds;
                    RecordFastestGolfVsPar    = data.FastestGolfVsPar;
                    RecordFastestGolfHolder   = data.FastestGolfHolder ?? "";
                }

                UltimateFrisbeePlugin.ModLogger.Info(
                    $"[WarmupPlayground] Loaded persistent records from '{path}' (BestRally={RecordBestRallyStreak}, BestGolf={RecordBestGolfVsPar}).");
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"[WarmupPlayground] Failed to load warmup_records.json: {ex}");
            }
        }

        private static void SavePersistentRecords()
        {
            if (!NetworkRoles.IsServer) return;
            try
            {
                var data = new WarmupRecordsData
                {
                    CourseHoleCount     = CourseHoles.Length,
                    LongestLayoutMeters = RecordLongestLayoutMeters,
                    LongestLayoutHolder = RecordLongestLayoutHolder ?? "",
                    BestRallyStreak     = RecordBestRallyStreak,
                    BestRallyHolders    = RecordBestRallyHolders ?? "",
                    BestGolfVsPar       = RecordBestGolfVsPar,
                    BestGolfTimeSeconds = RecordBestGolfTimeSeconds,
                    BestGolfHolder      = RecordBestGolfHolder ?? "",
                    FastestGolfSeconds  = RecordFastestGolfSeconds,
                    FastestGolfVsPar    = RecordFastestGolfVsPar,
                    FastestGolfHolder   = RecordFastestGolfHolder ?? ""
                };

                string path = GetRecordsFilePath();
                File.WriteAllText(path, JsonUtility.ToJson(data, true));
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"[WarmupPlayground] Failed to save warmup_records.json: {ex}");
            }
        }

        public static string FormatDuration(float seconds)
        {
            if (seconds < 0f) seconds = 0f;
            int totalTenths = Mathf.RoundToInt(seconds * 10f);
            int mins = totalTenths / 600;
            int secs = (totalTenths % 600) / 10;
            int tenths = totalTenths % 10;
            return $"{mins}:{secs:00}.{tenths}";
        }

        public static string FormatScoreVsPar(int vsPar)
        {
            if (vsPar == 0) return "E";
            return vsPar > 0 ? $"+{vsPar}" : vsPar.ToString();
        }

        // =====================================================================
        // EXCLUSIVE DISC GOLF INTERACTION GATE (CALLED BY UltimateRulesManager)
        // =====================================================================
        public static bool IsPlayerInDiscGolf(ulong clientId)
        {
            return _serverGolfSessions.TryGetValue(clientId, out var s) && s != null && s.Active;
        }

        public static bool CanPlayerInteractWithWarmupDisc(Player player, Puck disc, UltimateRulesManager.DiscFlightState ds)
        {
            if (player == null || disc == null || ds == null) return false;

            ulong cid = player.OwnerClientId;
            bool discIsGolfOwned = ds.DiscGolfOwnerClientId != ulong.MaxValue;
            bool playerInGolf = IsPlayerInDiscGolf(cid);

            if (discIsGolfOwned)
                return ds.DiscGolfOwnerClientId == cid;

            if (playerInGolf)
                return false;

            return true;
        }

        // =====================================================================
        // CLIENT -> SERVER REQUESTS
        // =====================================================================
        public static void ClientRequestRecallDisc()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(OpClientRecallDisc);
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
            }
        }

        public static void ClientRequestAutoPass(WarmupAutoPassMode mode, float cameraPitchDeg)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(32, Allocator.Temp))
            {
                writer.WriteValueSafe(OpClientAutoPass);
                writer.WriteValueSafe((byte)mode);
                writer.WriteValueSafe(cameraPitchDeg);
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
            }
        }

        public static void ClientRequestToggleDiscGolf()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(OpClientToggleDiscGolf);
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
            }
        }

        public static void ClientRequestToggleJackpot()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsClient || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(OpClientToggleJackpot);
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
            }
        }

        // =====================================================================
        // MESSAGE ROUTER
        // =====================================================================
        private static void OnWarmupMessageReceived(ulong senderId, FastBufferReader reader)
        {
            try
            {
                reader.ReadValueSafe(out byte op);

                if (NetworkRoles.IsServer)
                {
                    if (op == OpClientRecallDisc)      { ServerHandleRecallDisc(senderId); return; }
                    if (op == OpClientAutoPass)
                    {
                        reader.ReadValueSafe(out byte modeByte);
                        reader.ReadValueSafe(out float camPitchDeg);
                        ServerHandleAutoPass(senderId, (WarmupAutoPassMode)modeByte, camPitchDeg);
                        return;
                    }
                    if (op == OpClientToggleDiscGolf)  { ServerHandleToggleDiscGolf(senderId); return; }
                    if (op == OpClientToggleJackpot)   { ServerHandleToggleJackpot(senderId); return; }
                }

                if (NetworkRoles.IsClient)
                {
                    if (op == OpServerDiscGolfState)
                    {
                        reader.ReadValueSafe(out bool active);
                        reader.ReadValueSafe(out int holeIdx);
                        reader.ReadValueSafe(out int holeStrokes);
                        reader.ReadValueSafe(out int totalVsPar);
                        reader.ReadValueSafe(out bool hasThrown);
                        reader.ReadValueSafe(out Vector3 liePos);
                        reader.ReadValueSafe(out byte cr);
                        reader.ReadValueSafe(out byte cg);
                        reader.ReadValueSafe(out byte cb);
                        reader.ReadValueSafe(out float elapsedSec);
                        reader.ReadValueSafe(out bool timerRunning);

                        ClientGolfActive = active;
                        ClientGolfHoleIndex = Mathf.Clamp(holeIdx, 0, CourseHoles.Length - 1);
                        ClientGolfHoleStrokes = holeStrokes;
                        ClientGolfTotalVsPar = totalVsPar;
                        ClientGolfHasThrown = hasThrown;
                        ClientGolfLiePos = liePos;
                        ClientGolfDiscColor = new Color32(cr, cg, cb, 255);
                        ClientGolfElapsedBase = elapsedSec;
                        ClientGolfElapsedReceivedAt = Time.unscaledTime;
                        ClientGolfTimerRunning = timerRunning;
                        ClientGolfVisualsVersion++;
                    }
                    else if (op == OpServerTelemetryCard)
                    {
                        reader.ReadValueSafe(out string headline);
                        reader.ReadValueSafe(out string subline);
                        reader.ReadValueSafe(out string hexColor);

                        EnqueueClientToast(headline, subline, hexColor);
                    }
                    else if (op == OpServerRecordsSync)
                    {
                        reader.ReadValueSafe(out RecordLongestLayoutMeters);
                        reader.ReadValueSafe(out RecordLongestLayoutHolder);
                        reader.ReadValueSafe(out RecordBestRallyStreak);
                        reader.ReadValueSafe(out RecordBestRallyHolders);
                        reader.ReadValueSafe(out RecordBestGolfVsPar);
                        reader.ReadValueSafe(out RecordBestGolfTimeSeconds);
                        reader.ReadValueSafe(out RecordBestGolfHolder);
                        reader.ReadValueSafe(out RecordFastestGolfSeconds);
                        reader.ReadValueSafe(out RecordFastestGolfVsPar);
                        reader.ReadValueSafe(out RecordFastestGolfHolder);
                    }
                    else if (op == OpServerDiscColorSync)
                    {
                        reader.ReadValueSafe(out ulong discNetId);
                        reader.ReadValueSafe(out bool hasColor);
                        reader.ReadValueSafe(out byte r);
                        reader.ReadValueSafe(out byte g);
                        reader.ReadValueSafe(out byte b);
                        reader.ReadValueSafe(out ulong ownerClientId);

                        if (hasColor)
                        {
                            ClientDiscGolfColors[discNetId] = new Color32(r, g, b, 255);
                            if (ownerClientId != ulong.MaxValue)
                                ClientDiscGolfOwners[discNetId] = ownerClientId;
                            else
                                ClientDiscGolfOwners.Remove(discNetId);
                        }
                        else
                        {
                            ClientDiscGolfColors.Remove(discNetId);
                            ClientDiscGolfOwners.Remove(discNetId);
                        }
                    }
                    else if (op == OpServerAllGolfVisuals)
                    {
                        reader.ReadValueSafe(out byte count);
                        ClientActiveGolfers.Clear();
                        for (int i = 0; i < count; i++)
                        {
                            reader.ReadValueSafe(out ulong cid);
                            reader.ReadValueSafe(out byte holeIdx);
                            reader.ReadValueSafe(out byte r);
                            reader.ReadValueSafe(out byte g);
                            reader.ReadValueSafe(out byte b);
                            reader.ReadValueSafe(out string pName);

                            ClientActiveGolfers.Add(new ActiveGolferVisual
                            {
                                ClientId = cid,
                                HoleIndex = Mathf.Clamp(holeIdx, 0, CourseHoles.Length - 1),
                                Color = new Color32(r, g, b, 255),
                                PlayerName = pName ?? "Player"
                            });
                        }
                        ClientGolfVisualsVersion++;
                    }
                    else if (op == OpServerJackpotSync)
                    {
                        reader.ReadValueSafe(out bool active);
                        reader.ReadValueSafe(out string status);
                        reader.ReadValueSafe(out byte participantCount);

                        ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;
                        bool localIn = false;
                        for (int i = 0; i < participantCount; i++)
                        {
                            reader.ReadValueSafe(out ulong pid);
                            if (pid == localCid) localIn = true;
                        }

                        reader.ReadValueSafe(out byte scoreCount);
                        ClientJackpotScores.Clear();
                        for (int i = 0; i < scoreCount; i++)
                        {
                            reader.ReadValueSafe(out string name);
                            reader.ReadValueSafe(out int score);
                            ClientJackpotScores.Add(new JackpotScoreEntry { Name = name ?? "Player", Score = score });
                        }

                        ClientJackpotActive = active;
                        ClientLocalInJackpot = active && localIn;
                        ClientJackpotStatus = status ?? "";
                    }
                    else if (op == OpServerClearAll)
                    {
                        ResetClientState();
                    }
                }
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"[WarmupPlayground] Message error: {ex}");
            }
        }

        // =====================================================================
        // SERVER HOOKS FROM UltimateRulesManager
        // =====================================================================
        public static void OnServerPhaseChanged(GamePhase newPhase)
        {
            if (!NetworkRoles.IsServer) return;
            EnsureNetworkRegistered();

            if (newPhase != GamePhase.Warmup && newPhase != GamePhase.None)
            {
                ReleaseAllDiscGolfClaims();
                ServerStopJackpot(broadcast: false);
                _serverGolfSessions.Clear();
                _layoutCatchStreaks.Clear();
                _autoPassCycleIndex.Clear();
                ServerBroadcastClearAll();
            }
            else
            {
                ServerBroadcastRecords();
            }
        }

        public static void OnServerWarmupTick()
        {
            if (!NetworkRoles.IsServer || !UltimateRulesManager.IsWarmup) return;
            EnsureNetworkRegistered();

            float now = Time.time;

            int currentCount = PlayerRegistry.GetPlayers(false).Count(p => p != null);
            if (currentCount > 0 && (currentCount > _lastWarmupPlayerCount || now >= _nextRecordsResyncTime))
            {
                _nextRecordsResyncTime = now + 10.0f;
                ServerBroadcastRecords();
                ServerBroadcastAllGolfVisuals();
                if (_serverJackpotActive) ServerBroadcastJackpotState();
            }
            _lastWarmupPlayerCount = currentCount;

            // Tick Jackpot ("500") Arena
            if (_serverJackpotActive)
            {
                TickServerJackpot(now);
            }

            // Tick Disc Golf Sessions
            if (_serverGolfSessions.Count == 0) return;

            bool periodicResync = now >= _nextColorResyncTime;
            if (periodicResync)
            {
                _nextColorResyncTime = now + 3.0f;
                ServerBroadcastAllGolfVisuals();
            }

            var keys = _serverGolfSessions.Keys.ToList();
            for (int i = 0; i < keys.Count; i++)
            {
                ulong cid = keys[i];
                var sess = _serverGolfSessions[cid];
                if (sess == null || !sess.Active) continue;

                Player p = PlayerRegistry.GetPlayerByClientId(cid);
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null)
                {
                    ReleaseSessionDisc(sess);
                    _serverGolfSessions.Remove(cid);
                    ServerBroadcastAllGolfVisuals();
                    continue;
                }

                if (periodicResync && sess.ActiveCourseDisc != null && sess.ActiveCourseDisc.NetworkObject != null)
                {
                    ServerBroadcastDiscColor(sess.ActiveCourseDisc.NetworkObjectId, true, sess.DiscColor, cid);
                    DiscGolfCollisionIsolator.IgnoreNonOwnersForDisc(sess.ActiveCourseDisc, cid);
                }

                if (sess.NextHoleAdvanceAt > 0f && now >= sess.NextHoleAdvanceAt)
                {
                    sess.NextHoleAdvanceAt = -1f;
                    AdvancePlayerToNextHole(p, sess);
                }
            }
        }

        public static void OnServerDiscThrown(
            Puck disc,
            UltimateRulesManager.DiscFlightState ds,
            Player thrower,
            Vector3 launchPos,
            float launchSpeed,
            UltimateThrowType throwType,
            float wobble)
        {
            if (!NetworkRoles.IsServer || !UltimateRulesManager.IsWarmup || disc == null || ds == null) return;

            ds.ReleaseOrigin = launchPos;
            ds.PrevFlightPos = launchPos;
            ds.PeakSpeedMs = launchSpeed;
            ds.MaxHeightY = launchPos.y;
            ds.IsAutoPass = false;
            ds.WarmupTelemetrySent = false;
            ds.InitialReleaseWobble = wobble;

            // If someone threw the Jackpot disc manually after catching it, cancel the forced release timer
            if (ds.IsJackpotDisc && disc == _serverJackpotDisc)
            {
                _serverJackpotReleaseHolderAt = -1f;
                if (_serverJackpotNextLaunchAt < 0f || _serverJackpotNextLaunchAt > Time.time + 4.5f)
                    _serverJackpotNextLaunchAt = Time.time + 4.5f;
            }

            if (thrower != null &&
                _serverGolfSessions.TryGetValue(thrower.OwnerClientId, out var sess) &&
                sess.Active &&
                sess.NextHoleAdvanceAt < 0f &&
                sess.ActiveCourseDisc == disc)
            {
                if (sess.HoleIndex == 0 && sess.CourseStartTime < 0f)
                {
                    sess.CourseStartTime = Time.time;
                }
                sess.HoleStrokes++;
                sess.HasThrownOnHole = true;
                DiscGolfCollisionIsolator.IgnoreNonOwnersForDisc(disc, thrower.OwnerClientId);
                ServerSendDiscGolfState(thrower.OwnerClientId, sess);
            }
        }

        public static void OnServerWarmupDiscFlightTick(Puck disc, UltimateRulesManager.DiscFlightState ds, Rigidbody rb)
        {
            if (!NetworkRoles.IsServer || !UltimateRulesManager.IsWarmup || disc == null || ds == null || rb == null) return;

            Vector3 currPos = disc.transform.position;
            float speed = rb.linearVelocity.magnitude;
            if (speed > ds.PeakSpeedMs) ds.PeakSpeedMs = speed;
            if (currPos.y > ds.MaxHeightY) ds.MaxHeightY = currPos.y;

            Player thrower = ds.LastThrower;
            if (thrower != null &&
                _serverGolfSessions.TryGetValue(thrower.OwnerClientId, out var sess) &&
                sess.Active &&
                sess.NextHoleAdvanceAt < 0f &&
                sess.ActiveCourseDisc == disc)
            {
                DiscGolfHole hole = CourseHoles[sess.HoleIndex];
                if (DoesSegmentHitBasket(ds.PrevFlightPos, currPos, hole))
                {
                    ServerCompleteDiscGolfHole(thrower, sess, disc, ds, hole);
                }
            }

            ds.PrevFlightPos = currPos;
        }

        public static void OnServerWarmupDiscGrounded(Puck disc, UltimateRulesManager.DiscFlightState ds)
        {
            if (!NetworkRoles.IsServer || !UltimateRulesManager.IsWarmup || disc == null || ds == null) return;
            if (ds.WarmupTelemetrySent) return;
            ds.WarmupTelemetrySent = true;

            Vector3 landPos = disc.transform.position;

            // 1. Jackpot disc hit turf without being caught
            if (_serverJackpotActive && ds.IsJackpotDisc && disc == _serverJackpotDisc && _serverJackpotRoundInFlight)
            {
                _serverJackpotRoundInFlight = false;
                _serverJackpotNextLaunchAt = Time.time + 5.0f;

                // Bobble / Drop penalty (-50 pts)
                if (ds.WasTippedInFlight && ds.LastDeflector != null)
                {
                    Player bobbler = ds.LastDeflector;
                    ulong bid = bobbler.OwnerClientId;
                    int prevScore = _serverJackpotScores.TryGetValue(bid, out int cur) ? cur : 0;
                    int newScore = Mathf.Max(0, prevScore - 50);
                    _serverJackpotScores[bid] = newScore;

                    string bName = string.IsNullOrEmpty(bobbler.Username) ? "Player" : bobbler.Username;
                    _serverJackpotStatusText = $"{bName} dropped it (-50)! Next huck soon...";
                    ServerBroadcastTelemetryCard("JACKPOT DROP! (-50)", $"{bName} bobbles it! Score: {newScore}/{JackpotWinScore}", "#e74c3c");
                    ServerBroadcastJackpotState();
                }
                else
                {
                    _serverJackpotStatusText = "No catch! Next huck launching...";
                    ServerBroadcastJackpotState();
                }
                return;
            }

            // 2. Co-op Rally Streak ended on turf
            if (ds.WarmupRallyStreak >= 5 && ds.DiscGolfOwnerClientId == ulong.MaxValue)
            {
                int endedStreak = ds.WarmupRallyStreak;
                if (ds.LastThrower != null)
                {
                    ServerSendTelemetryCard(
                        ds.LastThrower.OwnerClientId,
                        $"RALLY ENDED AT {endedStreak}!",
                        RecordBestRallyStreak > 0 ? $"Server Best Rally: {RecordBestRallyStreak} ({RecordBestRallyHolders})" : "Nice rally!",
                        "#e67e22");
                }
            }
            ds.WarmupRallyStreak = 0;

            if (ds.IsAutoPass) return;

            Player thrower = ds.LastThrower;
            if (thrower == null) return;

            // 3. Disc Golf lie update
            if (_serverGolfSessions.TryGetValue(thrower.OwnerClientId, out var sess) &&
                sess.Active &&
                sess.NextHoleAdvanceAt < 0f &&
                sess.ActiveCourseDisc == disc)
            {
                float clampX = Mathf.Clamp(landPos.x, -UltimateRulesManager.FieldHalfWidth + 0.6f, UltimateRulesManager.FieldHalfWidth - 0.6f);
                float clampZ = Mathf.Clamp(landPos.z, -UltimateRulesManager.FieldHalfLength + 0.6f, UltimateRulesManager.FieldHalfLength - 0.6f);
                sess.CurrentLiePos = new Vector3(clampX, 0.1f, clampZ);
                ServerSendDiscGolfState(thrower.OwnerClientId, sess);
            }
        }

        public static void OnServerWarmupDiscCaught(
            Puck disc,
            UltimateRulesManager.DiscFlightState ds,
            Player catcher,
            bool wasInFlight,
            bool wasDivingCatch,
            bool wasTipped = false)
        {
            if (!NetworkRoles.IsServer || !UltimateRulesManager.IsWarmup || disc == null || ds == null || catcher == null) return;
            if (!wasInFlight || ds.WarmupTelemetrySent) return;
            ds.WarmupTelemetrySent = true;

            Vector3 catchPos = catcher.PlayerBody != null ? catcher.PlayerBody.transform.position : disc.transform.position;
            float dist = Vector2.Distance(
                new Vector2(ds.ReleaseOrigin.x, ds.ReleaseOrigin.z),
                new Vector2(catchPos.x, catchPos.z));

            // 1. JACKPOT ("500") SCORING
            if (_serverJackpotActive && ds.IsJackpotDisc && disc == _serverJackpotDisc && _serverJackpotRoundInFlight)
            {
                ServerHandleJackpotCatch(disc, ds, catcher, wasDivingCatch, wasTipped);
                return;
            }

            // 2. AUTO-PASSER CATCH FEEDBACK
            if (ds.IsAutoPass)
            {
                ds.WarmupRallyStreak = 0;
                if (wasDivingCatch)
                {
                    int streak = _layoutCatchStreaks.TryGetValue(catcher.OwnerClientId, out int s) ? s + 1 : 1;
                    _layoutCatchStreaks[catcher.OwnerClientId] = streak;

                    ServerSendTelemetryCard(
                        catcher.OwnerClientId,
                        $"LAYOUT CATCH! (x{streak} Streak)",
                        $"{dist:F1}m pass • {ds.PeakSpeedMs * 3.6f:F0} km/h • Auto-Passer",
                        "#2ecc71");

                    TryUpdateLongestLayoutRecord(catcher, dist);
                }
                else
                {
                    _layoutCatchStreaks[catcher.OwnerClientId] = 0;
                    ServerSendTelemetryCard(
                        catcher.OwnerClientId,
                        "CLEAN CATCH!",
                        $"{dist:F1}m Auto-Pass • Peak {ds.MaxHeightY:F1}m",
                        "#4a9eff");
                }
                return;
            }

            Player thrower = ds.LastThrower;

            // 3. CO-OP RALLY STREAK (2+ distinct players completing genuine 6.5m+ passes in free warmup)
            if (ds.DiscGolfOwnerClientId == ulong.MaxValue && !ds.IsJackpotDisc && thrower != null && thrower != catcher)
            {
                const float MinRallyDistMeters = 6.5f;
                const float MinRallyFlightSeconds = 0.45f;
                float flightSeconds = Time.time - ds.ReleaseTime;

                if (dist < MinRallyDistMeters || flightSeconds < MinRallyFlightSeconds)
                {
                    if (ds.WarmupRallyStreak >= 3)
                    {
                        ServerSendTelemetryCard(
                            thrower.OwnerClientId,
                            "TOO CLOSE FOR RALLY",
                            $"Passes must travel {MinRallyDistMeters:F1}m+ in flight to build the streak.",
                            "#95a5a6");
                    }
                }
                else
                {
                    ds.WarmupRallyStreak++;
                    int streak = ds.WarmupRallyStreak;

                    string tName = string.IsNullOrEmpty(thrower.Username) ? "Player" : thrower.Username;
                    string cName = string.IsNullOrEmpty(catcher.Username) ? "Player" : catcher.Username;
                    bool isAirborneSky = catcher.PlayerBody != null && !catcher.PlayerBody.IsGrounded && !wasDivingCatch;

                    bool newRallyRecord = false;
                    if (streak >= 5 && streak > RecordBestRallyStreak)
                    {
                        RecordBestRallyStreak = streak;
                        RecordBestRallyHolders = $"{tName} & {cName}";
                        newRallyRecord = true;
                        SavePersistentRecords();
                        ServerBroadcastRecords();
                    }

                    if (newRallyRecord && (streak == 5 || streak % 5 == 0 || streak == RecordBestRallyStreak))
                    {
                        ServerBroadcastTelemetryCard(
                            $"NEW RALLY RECORD: {streak}!",
                            $"{tName} & {cName} are on fire! Keep it off the grass!",
                            "#f1c40f");
                    }
                    else if (streak >= 3 && (wasDivingCatch || isAirborneSky || wasTipped))
                    {
                        string saveType = wasDivingCatch ? "LAYOUT RALLY SAVE!" : (wasTipped ? "TIP-IN RALLY SAVE!" : "SKY RALLY SAVE!");
                        string sub = $"{cName} kept the x{streak} rally alive! ({dist:F1}m)";
                        ServerSendTelemetryCard(catcher.OwnerClientId, $"{saveType} (x{streak})", sub, "#2ecc71");
                        ServerSendTelemetryCard(thrower.OwnerClientId, $"{saveType} (x{streak})", sub, "#2ecc71");
                    }
                    else if (streak == 3 || streak == 5 || (streak >= 10 && streak % 5 == 0))
                    {
                        string sub = $"{tName} ↔ {cName} • {streak} consecutive catches!";
                        if (streak >= 10)
                            ServerBroadcastTelemetryCard($"RALLY STREAK: {streak}!", sub, "#2ecc71");
                        else
                        {
                            ServerSendTelemetryCard(catcher.OwnerClientId, $"RALLY STREAK: {streak}!", sub, "#4a9eff");
                            ServerSendTelemetryCard(thrower.OwnerClientId, $"RALLY STREAK: {streak}!", sub, "#4a9eff");
                        }
                    }
                }
            }
            else if (thrower == catcher)
            {
                ds.WarmupRallyStreak = 0;
            }

            if (dist >= 8.0f)
            {
                if (wasDivingCatch) TryUpdateLongestLayoutRecord(catcher, dist);
            }
        }

        private static void TryUpdateLongestLayoutRecord(Player catcher, float dist)
        {
            if (catcher == null || dist <= RecordLongestLayoutMeters + 0.25f) return;
            RecordLongestLayoutMeters = dist;
            RecordLongestLayoutHolder = string.IsNullOrEmpty(catcher.Username) ? "Player" : catcher.Username;
            SavePersistentRecords();
            ServerBroadcastRecords();
        }

        // =====================================================================
        // SERVER HANDLER: JACKPOT ("500") WARMUP ARENA (J)
        // =====================================================================
        private static void ServerHandleToggleJackpot(ulong clientId)
        {
            if (!UltimateRulesManager.IsWarmup) return;

            Player player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player == null || !player.IsCharacterSpawned || player.PlayerBody == null) return;

            // Leave Jackpot if already participating
            if (_serverJackpotActive && _serverJackpotParticipants.Contains(clientId))
            {
                _serverJackpotParticipants.Remove(clientId);
                _serverJackpotScores.Remove(clientId);
                ServerSendTelemetryCard(clientId, "LEFT JACKPOT", "Returned to free warmup.", "#95a5a6");

                if (_serverJackpotParticipants.Count == 0)
                {
                    ServerStopJackpot(broadcast: true);
                }
                else
                {
                    ServerBroadcastJackpotState();
                }
                return;
            }

            // Exit Disc Golf cleanly if player was playing Disc Golf
            if (_serverGolfSessions.TryGetValue(clientId, out var golfSess) && golfSess.Active)
            {
                ReleaseSessionDisc(golfSess);
                golfSess.Active = false;
                _serverGolfSessions.Remove(clientId);
                ServerSendDiscGolfState(clientId, null);
                ServerBroadcastAllGolfVisuals();
            }

            bool wasAlreadyRunning = _serverJackpotActive;
            _serverJackpotActive = true;
            _serverJackpotParticipants.Add(clientId);
            if (!_serverJackpotScores.ContainsKey(clientId))
                _serverJackpotScores[clientId] = 0;

            // Claim a dedicated Gold Jackpot disc if needed
            if (_serverJackpotDisc == null)
            {
                _serverJackpotDisc = FindBestIdleFreeWarmupDisc(player);
                if (_serverJackpotDisc == null)
                {
                    _serverJackpotParticipants.Remove(clientId);
                    if (_serverJackpotParticipants.Count == 0) _serverJackpotActive = false;
                    ServerSendTelemetryCard(clientId, "JACKPOT", "No free warmup disc available right now.", "#e67e22");
                    return;
                }

                var jds = UltimateRulesManager.GetDiscState(_serverJackpotDisc);
                jds.IsJackpotDisc = true;
                jds.WarmupRallyStreak = 0;
                if (_serverJackpotDisc.NetworkObject != null)
                {
                    ServerBroadcastDiscColor(_serverJackpotDisc.NetworkObjectId, true, JackpotGoldColor, ulong.MaxValue);
                }
            }

            // Warp joiner smoothly into the Jackpot Zone facing the launch side (-Z)
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float rad = UnityEngine.Random.Range(1.5f, 4.5f);
            Vector3 joinSpot = new Vector3(
                JackpotZoneCenter.x + Mathf.Cos(angle) * rad,
                0.25f,
                JackpotZoneCenter.z + Mathf.Sin(angle) * rad);

            player.PlayerBody.Server_Unfreeze();
            UltimateRulesManager.TeleportPlayerBody(
                player.PlayerBody,
                joinSpot,
                Quaternion.LookRotation(Vector3.back, Vector3.up));

            string uname = string.IsNullOrEmpty(player.Username) ? "Player" : player.Username;
            if (!wasAlreadyRunning)
            {
                _serverJackpotRoundInFlight = false;
                _serverJackpotReleaseHolderAt = -1f;
                _serverJackpotNextLaunchAt = Time.time + 4.5f;
                _serverJackpotStatusText = "First huck launching...";

                ServerBroadcastTelemetryCard(
                    "JACKPOT (500) STARTED!",
                    $"{uname} started Jackpot! Press J to join • Catch +100, Sky +200, Layout +300!",
                    "#f1c40f");
            }
            else
            {
                ServerSendTelemetryCard(
                    clientId,
                    "JOINED JACKPOT (500)!",
                    "Catch +100 • Sky-Jump +200 • Layout Dive +300 • Drop -50",
                    "#f1c40f");
            }

            ServerBroadcastJackpotState();
        }

        private static void ServerStopJackpot(bool broadcast)
        {
            if (_serverJackpotDisc != null)
            {
                if (UltimateRulesManager.DiscStates.TryGetValue(_serverJackpotDisc, out var ds) && ds != null)
                {
                    ds.IsJackpotDisc = false;
                    ds.WasJackpotDouble = false;
                }
                if (_serverJackpotDisc.NetworkObject != null)
                {
                    ServerBroadcastDiscColor(_serverJackpotDisc.NetworkObjectId, false, new Color32(255, 255, 255, 255), ulong.MaxValue);
                }
                _serverJackpotDisc = null;
            }

            _serverJackpotActive = false;
            _serverJackpotParticipants.Clear();
            _serverJackpotScores.Clear();
            _serverJackpotRoundInFlight = false;
            _serverJackpotNextLaunchAt = -1f;
            _serverJackpotReleaseHolderAt = -1f;
            _serverJackpotStatusText = "";

            if (broadcast)
            {
                ServerBroadcastJackpotState();
            }
        }

        private static void TickServerJackpot(float now)
        {
            // Prune disconnected participants
            var stale = _serverJackpotParticipants
                .Where(cid =>
                {
                    Player p = PlayerRegistry.GetPlayerByClientId(cid);
                    return p == null || !p.IsCharacterSpawned || p.PlayerBody == null;
                })
                .ToList();

            if (stale.Count > 0)
            {
                foreach (ulong cid in stale)
                {
                    _serverJackpotParticipants.Remove(cid);
                    _serverJackpotScores.Remove(cid);
                }
                if (_serverJackpotParticipants.Count == 0)
                {
                    ServerStopJackpot(broadcast: true);
                    return;
                }
                ServerBroadcastJackpotState();
            }

            // Auto-release disc from catcher's hand after brief celebration
            if (_serverJackpotReleaseHolderAt > 0f && now >= _serverJackpotReleaseHolderAt)
            {
                _serverJackpotReleaseHolderAt = -1f;
                if (_serverJackpotDisc != null)
                {
                    Puck_UltimatePhysicsAndCatch_Patch.ServerReleaseWarmupHolder(_serverJackpotDisc);
                }
            }

            // Safety timeout if a Jackpot disc somehow flew away without grounding
            if (_serverJackpotRoundInFlight && (now - _serverJackpotRoundLaunchedAt) > 11.0f)
            {
                _serverJackpotRoundInFlight = false;
                _serverJackpotNextLaunchAt = now + 3.5f;
            }

            // Launch next Jackpot Huck!
            if (!_serverJackpotRoundInFlight && _serverJackpotNextLaunchAt > 0f && now >= _serverJackpotNextLaunchAt)
            {
                _serverJackpotNextLaunchAt = -1f;
                LaunchNextJackpotHuck();
            }
        }

        private static void SimulateJackpotLanding(
            Vector3 startPos,
            Vector3 startVel,
            float targetY,
            Vector3 windVel,
            float rbDamping,
            out Vector3 landPos,
            out float flightTime)
        {
            const float dt = 0.025f;
            float g = Mathf.Abs(Physics.gravity.y);
            Vector3 pos = startPos;
            Vector3 vel = startVel;
            flightTime = 0f;

            for (int step = 0; step < 300; step++)
            {
                Vector3 airVel = vel - windVel;
                float totalAirSpd = airVel.magnitude;
                float horizAirSpd = new Vector2(airVel.x, airVel.z).magnitude;
                float horizGndSpd = new Vector2(vel.x, vel.z).magnitude;

                if (totalAirSpd > 0.35f)
                {
                    // Match ApplyFrisbeeAerodynamics AoA lift & high-descent drag accurately
                    float sinAlpha = Mathf.Clamp(-airVel.y / totalAirSpd, -1f, 1f);
                    float aoaDeg = Mathf.Asin(sinAlpha) * Mathf.Rad2Deg;
                    float clampedAoA = Mathf.Clamp(aoaDeg, -12f, 24f);
                    float aoaLiftBonus = clampedAoA * 0.019f;

                    float speedLiftFactor = Mathf.Clamp01(horizAirSpd / 8.0f);
                    float headwindBonus = Mathf.Clamp((horizAirSpd - horizGndSpd) * 0.035f, -0.12f, 0.18f);
                    float liftAccel = g * Mathf.Clamp((0.84f + aoaLiftBonus + headwindBonus) * speedLiftFactor, 0.10f, 1.16f);
                    if (vel.y > 0.5f)
                        liftAccel *= Mathf.Clamp01(1.0f - (vel.y / 13.5f));

                    float linearDrag = 0.155f + Mathf.Max(0f, clampedAoA) * 0.009f + rbDamping;
                    Vector3 accel = Vector3.down * g + Vector3.up * liftAccel - airVel * linearDrag;
                    vel += accel * dt;
                }
                else
                {
                    vel += Vector3.down * g * dt;
                }

                pos += vel * dt;
                flightTime += dt;

                if (vel.y <= 0f && pos.y <= targetY)
                {
                    landPos = pos;
                    return;
                }
            }

            landPos = pos;
        }

        private static void LaunchNextJackpotHuck()
        {
            if (_serverJackpotDisc == null)
            {
                Player anyP = _serverJackpotParticipants
                    .Select(cid => PlayerRegistry.GetPlayerByClientId(cid))
                    .FirstOrDefault(p => p != null);
                _serverJackpotDisc = anyP != null ? FindBestIdleFreeWarmupDisc(anyP) : null;
                if (_serverJackpotDisc == null)
                {
                    _serverJackpotNextLaunchAt = Time.time + 3.0f;
                    return;
                }
            }

            Puck_UltimatePhysicsAndCatch_Patch.ServerReleaseWarmupHolder(_serverJackpotDisc);

            var ds = UltimateRulesManager.GetDiscState(_serverJackpotDisc);
            ds.IsJackpotDisc = true;
            ds.WarmupRallyStreak = 0;

            if (_serverJackpotDisc.NetworkObject != null)
            {
                ServerBroadcastDiscColor(_serverJackpotDisc.NetworkObjectId, true, JackpotGoldColor, ulong.MaxValue);
            }

            float roll = UnityEngine.Random.value;
            bool isDouble = roll < 0.22f;
            bool isLayoutSpecial = !isDouble && roll < 0.48f;
            ds.WasJackpotDouble = isDouble;

            // Launch from 21m-25m south of the Jackpot Zone into the heart of the circle
            Vector3 launchOrigin = new Vector3(
                UnityEngine.Random.Range(-7f, 7f),
                1.5f,
                JackpotZoneCenter.z - UnityEngine.Random.Range(21f, 25f));

            float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float rad = UnityEngine.Random.Range(0.5f, JackpotZoneRadius - 4.5f);
            float catchHeight = isLayoutSpecial ? 0.85f : 1.75f;
            Vector3 targetSpot = new Vector3(
                JackpotZoneCenter.x + Mathf.Cos(ang) * rad,
                catchHeight,
                JackpotZoneCenter.z + 1.5f + Mathf.Sin(ang) * rad);

            float launchVy = isLayoutSpecial ? 4.4f : (isDouble ? 9.5f : 7.6f);
            Vector3 windVel = UltimateWindManager.CurrentWindVelocity * UltimateWindManager.AerodynamicWindScale;
            float rbDamping = _serverJackpotDisc.Rigidbody != null ? _serverJackpotDisc.Rigidbody.linearDamping : 0f;

            Vector3 horizDelta = targetSpot - launchOrigin;
            horizDelta.y = 0f;
            Vector3 horizVel = horizDelta / (isLayoutSpecial ? 1.4f : 2.1f);

            // 8-iteration solver using exact AoA lift/drag & Rigidbody damping
            for (int iter = 0; iter < 8; iter++)
            {
                Vector3 trialVel = new Vector3(horizVel.x, launchVy, horizVel.z);
                SimulateJackpotLanding(launchOrigin, trialVel, catchHeight, windVel, rbDamping, out Vector3 simLand, out float simTime);

                Vector3 errXZ = targetSpot - simLand;
                errXZ.y = 0f;
                if (errXZ.sqrMagnitude < 0.25f * 0.25f)
                    break;

                horizVel += (errXZ / Mathf.Max(0.80f, simTime)) * 0.95f;
                if (horizVel.magnitude > 34f)
                    horizVel = horizVel.normalized * 34f;
            }

            Vector3 launchVel = new Vector3(horizVel.x, launchVy, horizVel.z);
            Vector3 lookDir = horizVel.sqrMagnitude > 0.01f ? horizVel.normalized : Vector3.forward;
            float discPitch = isLayoutSpecial ? -2.0f : -3.5f;
            Quaternion launchRot = Quaternion.LookRotation(lookDir, Vector3.up) * Quaternion.Euler(discPitch, 0f, 0f);

            Player firstParticipant = _serverJackpotParticipants
                .Select(cid => PlayerRegistry.GetPlayerByClientId(cid))
                .FirstOrDefault(p => p != null);

            Puck_UltimatePhysicsAndCatch_Patch.ServerLaunchWarmupAutoPass(
                _serverJackpotDisc, firstParticipant, launchOrigin, launchVel, launchRot, spinSign: 1f);

            ds.IsJackpotDisc = true;
            ds.IsAutoPass = false;
            ds.WasJackpotDouble = isDouble;

            _serverJackpotRoundInFlight = true;
            _serverJackpotRoundLaunchedAt = Time.time;

            if (isDouble)
            {
                _serverJackpotStatusText = "2x DOUBLE JACKPOT HUCK IN THE AIR!";
                foreach (ulong cid in _serverJackpotParticipants)
                    ServerSendTelemetryCard(cid, "2x DOUBLE JACKPOT!", "Sky +400 • Layout +600 • Go get it!", "#f1c40f");
            }
            else if (isLayoutSpecial)
            {
                _serverJackpotStatusText = "LOW LAYOUT SPECIAL INCOMING!";
                foreach (ulong cid in _serverJackpotParticipants)
                    ServerSendTelemetryCard(cid, "LAYOUT SPECIAL!", "Low leading huck — dive for +300!", "#2ecc71");
            }
            else
            {
                _serverJackpotStatusText = "JACKPOT HUCK IN THE AIR!";
            }

            ServerBroadcastJackpotState();
        }

        private static void ServerHandleJackpotCatch(
            Puck disc,
            UltimateRulesManager.DiscFlightState ds,
            Player catcher,
            bool wasDivingCatch,
            bool wasTipped)
        {
            _serverJackpotRoundInFlight = false;
            ulong cid = catcher.OwnerClientId;

            // Anyone who walks into the zone and grabs the Jackpot disc automatically joins the scoreboard!
            _serverJackpotParticipants.Add(cid);

            bool isAirborneSky = catcher.PlayerBody != null && !catcher.PlayerBody.IsGrounded && !wasDivingCatch;
            int basePts = wasDivingCatch ? 300 : (isAirborneSky ? 200 : 100);
            int mult = ds.WasJackpotDouble ? 2 : 1;
            int awarded = basePts * mult;

            int newTotal = (_serverJackpotScores.TryGetValue(cid, out int cur) ? cur : 0) + awarded;
            _serverJackpotScores[cid] = newTotal;

            string uname = string.IsNullOrEmpty(catcher.Username) ? "Player" : catcher.Username;
            string catchTag = wasDivingCatch ? "LAYOUT CATCH" : (isAirborneSky ? "SKY CATCH" : "CLEAN CATCH");
            if (wasTipped) catchTag = "TIPPED " + catchTag;

            if (newTotal >= JackpotWinScore)
            {
                ServerBroadcastTelemetryCard(
                    $"JACKPOT WINNER: {uname.ToUpper()}!",
                    $"Won with {newTotal} pts ({catchTag} +{awarded})! New round in 4s...",
                    "#f1c40f");

                UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Catch, catcher.PlayerBody.transform.position, 1.0f, 1.25f);

                // Reset all scores for the next Jackpot round
                var keys = _serverJackpotScores.Keys.ToList();
                for (int i = 0; i < keys.Count; i++) _serverJackpotScores[keys[i]] = 0;

                _serverJackpotStatusText = $"{uname} WON! New round starting...";
                _serverJackpotReleaseHolderAt = Time.time + 1.8f;
                _serverJackpotNextLaunchAt = Time.time + 6.5f;
            }
            else
            {
                string doubleTag = ds.WasJackpotDouble ? " (2x!)" : "";
                foreach (ulong pid in _serverJackpotParticipants)
                {
                    ServerSendTelemetryCard(
                        pid,
                        $"{uname}: +{awarded} {catchTag}{doubleTag}",
                        $"Score: {newTotal} / {JackpotWinScore}",
                        wasDivingCatch ? "#2ecc71" : "#f1c40f");
                }

                _serverJackpotStatusText = $"{uname} +{awarded}! Next huck soon...";
                _serverJackpotReleaseHolderAt = Time.time + 1.6f;
                _serverJackpotNextLaunchAt = Time.time + 5.2f;
            }

            ServerBroadcastJackpotState();
        }

        // =====================================================================
        // SERVER HANDLER: DISC RECALL (R)
        // =====================================================================
        private static void ServerHandleRecallDisc(ulong clientId)
        {
            if (!UltimateRulesManager.IsWarmup) return;

            float now = Time.time;
            if (_lastRecallTime.TryGetValue(clientId, out float last) && (now - last) < 0.75f)
                return;
            _lastRecallTime[clientId] = now;

            Player player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player == null || !player.IsCharacterSpawned || player.PlayerBody == null || player.Stick == null)
                return;

            if (UltimateNetworkSync.IsPlayerHoldingAnyDisc(clientId) || FindDiscHeldByPlayer(clientId) != null)
                return;

            if (_serverGolfSessions.TryGetValue(clientId, out var sess) && sess.Active && sess.NextHoleAdvanceAt < 0f)
            {
                DiscGolfHole hole = CourseHoles[sess.HoleIndex];
                Vector3 warpSpot = sess.HasThrownOnHole ? sess.CurrentLiePos : hole.TeePos;
                Vector3 lookDir = hole.BasketPos - warpSpot;
                lookDir.y = 0f;
                Quaternion lookRot = lookDir.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : player.PlayerBody.transform.rotation;

                player.PlayerBody.Server_Unfreeze();
                UltimateRulesManager.TeleportPlayerBody(
                    player.PlayerBody,
                    new Vector3(warpSpot.x, 0.25f, warpSpot.z),
                    lookRot);

                Puck golfDisc = EnsureSessionDiscClaimed(player, sess);
                if (golfDisc != null)
                {
                    if (IsDiscHeldByOtherPlayer(golfDisc, clientId, out Player golfHolder))
                    {
                        string hName = (golfHolder != null && !string.IsNullOrEmpty(golfHolder.Username)) ? golfHolder.Username : "Another player";
                        ServerSendTelemetryCard(clientId, "DISC IN USE", $"{hName} is currently holding that disc.", "#e67e22");
                        return;
                    }
                    Puck_UltimatePhysicsAndCatch_Patch.ServerGiveWarmupDiscToPlayer(golfDisc, player);
                }
                else
                {
                    ServerSendTelemetryCard(clientId, "NO FREE DISC", "All warmup discs are currently in use.", "#e67e22");
                }
                return;
            }

            // Never forcibly strip the player's personal/preferred disc if another player (e.g., receiver) is holding it
            Puck preferred = UltimateNetworkSync.GetPreferredDiscForClient(clientId);
            Player preferredHolder = null;
            bool preferredHeldByOther = preferred != null && IsDiscHeldByOtherPlayer(preferred, clientId, out preferredHolder);

            Puck idleDisc = preferredHeldByOther
                ? FindBestIdleFreeWarmupDisc(player, excludeDisc: preferred)
                : FindBestIdleFreeWarmupDisc(player);

            if (idleDisc == null)
            {
                if (preferredHeldByOther)
                {
                    string hName = (preferredHolder != null && !string.IsNullOrEmpty(preferredHolder.Username)) ? preferredHolder.Username : "Another player";
                    ServerSendTelemetryCard(clientId, "DISC HELD BY RECEIVER", $"{hName} is holding your disc and no spare idle disc is free.", "#e67e22");
                }
                else
                {
                    ServerSendTelemetryCard(clientId, "NO IDLE DISC", "All free warmup discs are currently held.", "#e67e22");
                }
                return;
            }

            // Final invariant guard so recall can never strip a held disc from another player
            if (IsDiscHeldByOtherPlayer(idleDisc, clientId, out Player otherHolder))
            {
                string hName = (otherHolder != null && !string.IsNullOrEmpty(otherHolder.Username)) ? otherHolder.Username : "Another player";
                ServerSendTelemetryCard(clientId, "DISC IN USE", $"{hName} is currently holding that disc.", "#e67e22");
                return;
            }

            UltimateRulesManager.GetDiscState(idleDisc).WarmupRallyStreak = 0;
            Puck_UltimatePhysicsAndCatch_Patch.ServerGiveWarmupDiscToPlayer(idleDisc, player);

            if (preferredHeldByOther)
            {
                string hName = (preferredHolder != null && !string.IsNullOrEmpty(preferredHolder.Username)) ? preferredHolder.Username : "Another player";
                ServerSendTelemetryCard(clientId, "RECALLED SPARE DISC", $"{hName} is holding your disc — gave you an idle disc instead.", "#4a9eff");
            }
        }

        // =====================================================================
        // SERVER HANDLER: SMART AUTO-PASSER / JUGS MACHINE (G)
        // =====================================================================
        private static void ServerHandleAutoPass(ulong clientId, WarmupAutoPassMode requestedMode, float cameraPitchDeg)
        {
            if (!UltimateRulesManager.IsWarmup) return;

            float now = Time.time;
            if (_lastAutoPassTime.TryGetValue(clientId, out float last) && (now - last) < 1.15f)
                return;
            _lastAutoPassTime[clientId] = now;

            Player player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player == null || !player.IsCharacterSpawned || player.PlayerBody == null)
                return;

            if (IsPlayerInDiscGolf(clientId))
            {
                ServerSendTelemetryCard(clientId, "DISC GOLF ACTIVE", "Press H to exit Disc Golf before using Auto-Passer.", "#f39c12");
                return;
            }

            if (UltimateNetworkSync.IsPlayerHoldingAnyDisc(clientId))
            {
                ServerSendTelemetryCard(clientId, "AUTO-PASSER", "Throw your disc first to receive an auto-pass!", "#f39c12");
                return;
            }

            Puck disc = FindBestIdleFreeWarmupDisc(player);
            if (disc == null)
            {
                ServerSendTelemetryCard(clientId, "AUTO-PASSER", "No idle warmup disc available right now.", "#e67e22");
                return;
            }

            UltimateRulesManager.GetDiscState(disc).WarmupRallyStreak = 0;

            Vector3 playerPos = player.PlayerBody.transform.position;
            Vector3 playerVel = player.PlayerBody.Rigidbody != null ? player.PlayerBody.Rigidbody.linearVelocity : Vector3.zero;
            Vector3 horizVel = new Vector3(playerVel.x, 0f, playerVel.z);
            float runSpeed = horizVel.magnitude;

            Vector3 fwd = player.PlayerBody.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 runDir = runSpeed > 1.2f ? (horizVel / runSpeed) : fwd;

            float stickPitchDeg = (player.PlayerInput != null)
                ? player.PlayerInput.StickRaycastOriginAngleInput.ServerValue.x
                : 0f;

            WarmupAutoPassMode mode = requestedMode;
            if (mode == WarmupAutoPassMode.Auto)
            {
                int cycle = _autoPassCycleIndex.TryGetValue(clientId, out int c) ? c : 0;

                if (cameraPitchDeg < -16f || stickPitchDeg < -16f)
                {
                    mode = WarmupAutoPassMode.Sky;
                    _autoPassCycleIndex[clientId] = 0;
                }
                else
                {
                    int step = cycle % 3;
                    if (step == 0 && runSpeed >= 3.8f)
                        mode = WarmupAutoPassMode.Layout;
                    else if (step == 0)
                        mode = WarmupAutoPassMode.Cut;
                    else if (step == 1)
                        mode = WarmupAutoPassMode.Layout;
                    else
                        mode = WarmupAutoPassMode.Sky;

                    _autoPassCycleIndex[clientId] = cycle + 1;
                }
            }

            Vector3 sideVec = Vector3.Cross(Vector3.up, runDir).normalized;
            float sideSign = (UnityEngine.Random.value > 0.5f) ? 1f : -1f;
            bool isRunning = runSpeed >= 2.0f;

            float flightTime;
            float targetHeight;
            float extraLeadMeters;
            float effGravity;
            Vector3 launchOffset;

            switch (mode)
            {
                case WarmupAutoPassMode.Layout:
                    flightTime = isRunning ? 1.45f : 1.70f;
                    targetHeight = 0.80f;
                    extraLeadMeters = isRunning ? 3.8f : 5.8f;
                    effGravity = 2.45f;
                    launchOffset = (-runDir * 14f) + (sideVec * sideSign * 14f);
                    break;

                case WarmupAutoPassMode.Sky:
                    flightTime = 2.45f;
                    targetHeight = 2.55f;
                    extraLeadMeters = isRunning ? 2.5f : 6.0f;
                    effGravity = 3.65f;
                    launchOffset = (-runDir * 22f) + (sideVec * sideSign * 10f);
                    break;

                default: // Cut
                    flightTime = 1.35f;
                    targetHeight = 1.25f;
                    extraLeadMeters = isRunning ? 1.1f : 2.2f;
                    effGravity = 2.25f;
                    launchOffset = (runDir * 16f) + (sideVec * sideSign * 11f);
                    break;
            }

            Vector3 launchOrigin = playerPos + launchOffset;
            launchOrigin.x = Mathf.Clamp(launchOrigin.x, -UltimateRulesManager.FieldHalfWidth + 1.5f, UltimateRulesManager.FieldHalfWidth - 1.5f);
            launchOrigin.z = Mathf.Clamp(launchOrigin.z, -UltimateRulesManager.FieldHalfLength + 2.0f, UltimateRulesManager.FieldHalfLength - 2.0f);
            launchOrigin.y = 1.35f;

            Vector3 targetSpot = playerPos + (horizVel * flightTime) + (runDir * extraLeadMeters);
            targetSpot.x = Mathf.Clamp(targetSpot.x, -UltimateRulesManager.FieldHalfWidth + 1.2f, UltimateRulesManager.FieldHalfWidth - 1.2f);
            targetSpot.z = Mathf.Clamp(targetSpot.z, -UltimateRulesManager.FieldHalfLength + 1.5f, UltimateRulesManager.FieldHalfLength - 1.5f);
            targetSpot.y = targetHeight;

            Vector3 delta = targetSpot - launchOrigin;
            Vector3 windVel = UltimateWindManager.CurrentWindVelocity * UltimateWindManager.AerodynamicWindScale;

            float dragComp = 1.0f + (0.145f * flightTime * 0.55f);
            Vector3 horizDelta = new Vector3(delta.x, 0f, delta.z);
            Vector3 launchHorizVel = ((horizDelta / flightTime) - (windVel * 0.42f)) * dragComp;

            float vy = ((delta.y + 0.5f * effGravity * flightTime * flightTime) / flightTime) * (1.0f + 0.08f * flightTime);
            Vector3 launchVel = new Vector3(launchHorizVel.x, Mathf.Clamp(vy, 0.8f, 11.5f), launchHorizVel.z);

            float maxHorizSpd = (mode == WarmupAutoPassMode.Sky) ? 24f : 22f;
            Vector3 flatVel = new Vector3(launchVel.x, 0f, launchVel.z);
            if (flatVel.magnitude > maxHorizSpd)
            {
                flatVel = flatVel.normalized * maxHorizSpd;
                launchVel = new Vector3(flatVel.x, launchVel.y, flatVel.z);
            }

            Vector3 lookDir = flatVel.sqrMagnitude > 0.01f ? flatVel.normalized : Vector3.forward;
            float discPitch = (mode == WarmupAutoPassMode.Sky) ? -9f : -3f;
            Quaternion launchRot = Quaternion.LookRotation(lookDir, Vector3.up) * Quaternion.Euler(discPitch, 0f, 0f);

            Puck_UltimatePhysicsAndCatch_Patch.ServerLaunchWarmupAutoPass(
                disc, player, launchOrigin, launchVel, launchRot, spinSign: 1f);

            string modeLabel;
            string modeSub;
            string modeHex;
            if (mode == WarmupAutoPassMode.Layout)
            {
                modeLabel = "LAYOUT DIVE PASS!";
                modeSub = "Sprint ahead and dive for the grab!";
                modeHex = "#2ecc71";
            }
            else if (mode == WarmupAutoPassMode.Sky)
            {
                modeLabel = "DEEP SKY HUCK!";
                modeSub = "Track the arc and go up for the sky!";
                modeHex = "#f1c40f";
            }
            else
            {
                modeLabel = "LEADING CUT PASS!";
                modeSub = "Attack the disc in stride!";
                modeHex = "#4a9eff";
            }

            ServerSendTelemetryCard(clientId, modeLabel, modeSub, modeHex);
        }

        // =====================================================================
        // SERVER HANDLER: 18-HOLE STADIUM DISC GOLF (H)
        // =====================================================================
        private static void ServerHandleToggleDiscGolf(ulong clientId)
        {
            if (!UltimateRulesManager.IsWarmup) return;

            Player player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player == null || !player.IsCharacterSpawned || player.PlayerBody == null) return;

            if (_serverGolfSessions.TryGetValue(clientId, out var existing) && existing.Active)
            {
                ReleaseSessionDisc(existing);
                existing.Active = false;
                _serverGolfSessions.Remove(clientId);
                ServerSendDiscGolfState(clientId, null);
                ServerBroadcastAllGolfVisuals();
                ServerSendTelemetryCard(clientId, "DISC GOLF ENDED", "Your disc is back in free warmup.", "#95a5a6");
                return;
            }

            // Leave Jackpot cleanly if player was in Jackpot
            if (_serverJackpotActive && _serverJackpotParticipants.Remove(clientId))
            {
                _serverJackpotScores.Remove(clientId);
                if (_serverJackpotParticipants.Count == 0) ServerStopJackpot(broadcast: true);
                else ServerBroadcastJackpotState();
            }

            Color32 assignedColor = DiscGolfPalette[_nextPaletteIndex % DiscGolfPalette.Length];
            _nextPaletteIndex++;

            var sess = new PlayerDiscGolfSession
            {
                Active = true,
                HoleIndex = 0,
                HoleStrokes = 0,
                TotalStrokes = 0,
                TotalParCompleted = 0,
                HasThrownOnHole = false,
                CurrentLiePos = CourseHoles[0].TeePos,
                DiscColor = assignedColor,
                CourseStartTime = -1f,
                NextHoleAdvanceAt = -1f
            };

            Puck claimed = EnsureSessionDiscClaimed(player, sess);
            if (claimed == null)
            {
                ServerSendTelemetryCard(clientId, "NO FREE DISC", "All warmup discs are currently in use.", "#e67e22");
                return;
            }

            _serverGolfSessions[clientId] = sess;

            SetupPlayerAtCurrentTee(player, sess);
            ServerSendDiscGolfState(clientId, sess);
            ServerBroadcastAllGolfVisuals();
            ServerSendTelemetryCard(
                clientId,
                $"HOLE 1/{CourseHoles.Length}: {CourseHoles[0].Name.ToUpper()}",
                $"Par {CourseHoles[0].Par} • Timer starts on your first throw! Press R for lie.",
                "#" + ColorUtility.ToHtmlStringRGB(assignedColor));
        }

        private static Puck EnsureSessionDiscClaimed(Player player, PlayerDiscGolfSession sess)
        {
            if (sess.ActiveCourseDisc != null)
            {
                var curDs = UltimateRulesManager.GetDiscState(sess.ActiveCourseDisc);
                if (curDs.DiscGolfOwnerClientId == player.OwnerClientId &&
                    !IsDiscHeldByOtherPlayer(sess.ActiveCourseDisc, player.OwnerClientId, out _))
                {
                    if (sess.ActiveCourseDisc.NetworkObject != null)
                        ServerBroadcastDiscColor(sess.ActiveCourseDisc.NetworkObjectId, true, sess.DiscColor, player.OwnerClientId);
                    DiscGolfCollisionIsolator.IgnoreNonOwnersForDisc(sess.ActiveCourseDisc, player.OwnerClientId);
                    return sess.ActiveCourseDisc;
                }
            }

            Puck candidate = FindDiscHeldByPlayer(player.OwnerClientId);
            if (candidate != null)
            {
                var ds = UltimateRulesManager.GetDiscState(candidate);
                if (ds.IsJackpotDisc || (ds.DiscGolfOwnerClientId != ulong.MaxValue && ds.DiscGolfOwnerClientId != player.OwnerClientId))
                    candidate = null;
            }

            if (candidate == null)
            {
                candidate = FindBestIdleFreeWarmupDisc(player);
            }

            if (candidate == null || IsDiscHeldByOtherPlayer(candidate, player.OwnerClientId, out _)) return null;

            var claimedDs = UltimateRulesManager.GetDiscState(candidate);
            claimedDs.DiscGolfOwnerClientId = player.OwnerClientId;
            claimedDs.WarmupRallyStreak = 0;
            sess.ActiveCourseDisc = candidate;

            UltimateNetworkSync.RecordPlayerDiscInteraction(player, candidate);
            if (candidate.NetworkObject != null)
            {
                ServerBroadcastDiscColor(candidate.NetworkObjectId, true, sess.DiscColor, player.OwnerClientId);
            }
            DiscGolfCollisionIsolator.IgnoreNonOwnersForDisc(candidate, player.OwnerClientId);
            return candidate;
        }

        private static void ReleaseSessionDisc(PlayerDiscGolfSession sess)
        {
            if (sess == null || sess.ActiveCourseDisc == null) return;
            Puck disc = sess.ActiveCourseDisc;
            if (UltimateRulesManager.DiscStates.TryGetValue(disc, out var ds) && ds != null)
            {
                ds.DiscGolfOwnerClientId = ulong.MaxValue;
            }
            if (disc.NetworkObject != null)
            {
                ServerBroadcastDiscColor(disc.NetworkObjectId, false, new Color32(255, 255, 255, 255), ulong.MaxValue);
            }
            DiscGolfCollisionIsolator.RestoreAllCollisionsForDisc(disc);
            sess.ActiveCourseDisc = null;
        }

        private static void ReleaseAllDiscGolfClaims()
        {
            foreach (var kvp in _serverGolfSessions)
            {
                ReleaseSessionDisc(kvp.Value);
            }
            foreach (var kvp in UltimateRulesManager.DiscStates)
            {
                if (kvp.Value != null)
                    kvp.Value.DiscGolfOwnerClientId = ulong.MaxValue;
            }
            DiscGolfCollisionIsolator.RestoreAll();
        }

        private static void SetupPlayerAtCurrentTee(Player player, PlayerDiscGolfSession sess)
        {
            DiscGolfHole hole = CourseHoles[sess.HoleIndex];
            sess.HoleStrokes = 0;
            sess.HasThrownOnHole = false;
            sess.CurrentLiePos = hole.TeePos;

            Vector3 lookDir = hole.BasketPos - hole.TeePos;
            lookDir.y = 0f;
            Quaternion lookRot = lookDir.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                : Quaternion.identity;

            Vector3 teeSpot = new Vector3(hole.TeePos.x, 0.25f, hole.TeePos.z);
            Vector3 rightDir = Vector3.Cross(Vector3.up, lookDir.sqrMagnitude > 0.01f ? lookDir.normalized : Vector3.forward);
            float[] sideOffsets = { 0f, 1.15f, -1.15f, 2.1f, -2.1f };
            for (int o = 0; o < sideOffsets.Length; o++)
            {
                Vector3 candidate = teeSpot + rightDir * sideOffsets[o];
                bool occupied = false;
                foreach (Player other in PlayerRegistry.GetPlayers(false))
                {
                    if (other == null || other == player || !other.IsCharacterSpawned || other.PlayerBody == null)
                        continue;
                    Vector3 d = other.PlayerBody.transform.position - candidate;
                    d.y = 0f;
                    if (d.sqrMagnitude < 1.1f * 1.1f) { occupied = true; break; }
                }
                if (!occupied) { teeSpot = candidate; break; }
            }

            player.PlayerBody.Server_Unfreeze();
            UltimateRulesManager.TeleportPlayerBody(player.PlayerBody, teeSpot, lookRot);

            Puck golfDisc = EnsureSessionDiscClaimed(player, sess);
            if (golfDisc != null && !IsDiscHeldByOtherPlayer(golfDisc, player.OwnerClientId, out _))
            {
                var ds = UltimateRulesManager.GetDiscState(golfDisc);
                if (ds.Holder != player)
                {
                    Puck_UltimatePhysicsAndCatch_Patch.ServerGiveWarmupDiscToPlayer(golfDisc, player);
                }
            }
        }

        private static bool DoesSegmentHitBasket(Vector3 a, Vector3 b, DiscGolfHole hole)
        {
            Vector3 center = new Vector3(hole.BasketPos.x, hole.BasketHeight, hole.BasketPos.z);
            const float catchRadius = 0.82f;
            const float catchHalfHeight = 0.65f;

            Vector2 a2 = new Vector2(a.x, a.z);
            Vector2 b2 = new Vector2(b.x, b.z);
            Vector2 c2 = new Vector2(center.x, center.z);
            Vector2 ab2 = b2 - a2;
            float sqrLen = ab2.sqrMagnitude;
            float t = sqrLen > 0.00001f ? Mathf.Clamp01(Vector2.Dot(c2 - a2, ab2) / sqrLen) : 0f;

            Vector3 closest = Vector3.Lerp(a, b, t);
            float horizDist = Vector2.Distance(new Vector2(closest.x, closest.z), c2);
            float vertDist = Mathf.Abs(closest.y - center.y);

            return horizDist <= (catchRadius + UltimateVisualTuning.DiscWorldRadius) &&
                   vertDist <= (catchHalfHeight + 0.14f);
        }

        private static void ServerCompleteDiscGolfHole(
            Player player,
            PlayerDiscGolfSession sess,
            Puck disc,
            UltimateRulesManager.DiscFlightState ds,
            DiscGolfHole hole)
        {
            ds.WarmupTelemetrySent = true;

            int strokes = Mathf.Max(1, sess.HoleStrokes);
            int diff = strokes - hole.Par;
            sess.TotalStrokes += strokes;
            sess.TotalParCompleted += hole.Par;

            float dist = Vector2.Distance(
                new Vector2(ds.ReleaseOrigin.x, ds.ReleaseOrigin.z),
                new Vector2(hole.BasketPos.x, hole.BasketPos.z));

            Vector3 trayPos = new Vector3(hole.BasketPos.x, Mathf.Max(0.4f, hole.BasketHeight - 0.35f), hole.BasketPos.z);
            Puck_UltimatePhysicsAndCatch_Patch.ServerParkWarmupDisc(disc, trayPos);

            UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Catch, trayPos, 1.0f, 1.18f);
            UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Block, trayPos, 0.45f, 1.38f);

            string callout;
            string hex;
            if (strokes == 1)        { callout = "ACE! HOLE-IN-ONE!"; hex = "#f1c40f"; }
            else if (diff <= -2)     { callout = "EAGLE!";            hex = "#f1c40f"; }
            else if (diff == -1)     { callout = "BIRDIE!";           hex = "#2ecc71"; }
            else if (diff == 0)      { callout = "PAR";               hex = "#4a9eff"; }
            else if (diff == 1)      { callout = "BOGEY";             hex = "#e67e22"; }
            else                     { callout = $"+{diff} OVER PAR"; hex = "#e74c3c"; }

            int totalVsPar = sess.TotalStrokes - sess.TotalParCompleted;
            string totalStr = FormatScoreVsPar(totalVsPar);
            string styleBonus = (ds.ActiveFlightThrowType == UltimateThrowType.Hammer || ds.ActiveFlightThrowType == UltimateThrowType.Scoober)
                ? $" • {ds.ActiveFlightThrowType}!"
                : "";

            ServerSendTelemetryCard(
                player.OwnerClientId,
                $"{callout} (Hole {sess.HoleIndex + 1})",
                $"{dist:F1}m {ds.ActiveFlightThrowType}{styleBonus} • Total: {totalStr}",
                hex);

            if (strokes == 1)
            {
                string uname = string.IsNullOrEmpty(player.Username) ? "Player" : player.Username;
                ServerBroadcastTelemetryCard(
                    "SERVER ACE!",
                    $"{uname} aced Hole {sess.HoleIndex + 1} ({hole.Name}) from {dist:F1}m!",
                    "#f1c40f");
            }

            sess.NextHoleAdvanceAt = Time.time + 1.85f;
            ServerSendDiscGolfState(player.OwnerClientId, sess);
        }

        private static void AdvancePlayerToNextHole(Player player, PlayerDiscGolfSession sess)
        {
            sess.HoleIndex++;
            if (sess.HoleIndex >= CourseHoles.Length)
            {
                int finalVsPar = sess.TotalStrokes - sess.TotalParCompleted;
                float completionSec = (sess.CourseStartTime > 0f)
                    ? Mathf.Max(0.1f, Time.time - sess.CourseStartTime)
                    : 0f;

                string vsParStr = FormatScoreVsPar(finalVsPar);
                string timeStr = completionSec > 0f ? FormatDuration(completionSec) : "--";
                string uname = string.IsNullOrEmpty(player.Username) ? "Player" : player.Username;

                bool newBestScore = (finalVsPar < RecordBestGolfVsPar) ||
                                    (finalVsPar == RecordBestGolfVsPar && completionSec > 0f &&
                                     (RecordBestGolfTimeSeconds <= 0f || completionSec < RecordBestGolfTimeSeconds));

                bool newFastestTime = completionSec > 0f &&
                                      (RecordFastestGolfSeconds <= 0f || completionSec < RecordFastestGolfSeconds);

                if (newBestScore)
                {
                    RecordBestGolfVsPar = finalVsPar;
                    RecordBestGolfTimeSeconds = completionSec;
                    RecordBestGolfHolder = uname;
                }
                if (newFastestTime)
                {
                    RecordFastestGolfSeconds = completionSec;
                    RecordFastestGolfVsPar = finalVsPar;
                    RecordFastestGolfHolder = uname;
                }
                if (newBestScore || newFastestTime)
                {
                    SavePersistentRecords();
                    ServerBroadcastRecords();
                }

                string recTag = "";
                if (newBestScore && newFastestTime) recTag = " NEW BEST SCORE & FASTEST TIME!";
                else if (newBestScore)              recTag = " NEW BEST SCORE RECORD!";
                else if (newFastestTime)            recTag = " NEW FASTEST TIME RECORD!";

                ServerBroadcastTelemetryCard(
                    "DISC GOLF COMPLETE!",
                    $"{uname} finished {CourseHoles.Length} holes at {vsParStr} in {timeStr} ({sess.TotalStrokes} strokes)!{recTag}",
                    (newBestScore || newFastestTime) ? "#f1c40f" : "#2ecc71");

                sess.HoleIndex = 0;
                sess.TotalStrokes = 0;
                sess.TotalParCompleted = 0;
                sess.CourseStartTime = -1f;
            }

            SetupPlayerAtCurrentTee(player, sess);
            ServerSendDiscGolfState(player.OwnerClientId, sess);
            ServerBroadcastAllGolfVisuals();

            DiscGolfHole h = CourseHoles[sess.HoleIndex];
            float holeDist = Vector2.Distance(new Vector2(h.TeePos.x, h.TeePos.z), new Vector2(h.BasketPos.x, h.BasketPos.z));
            ServerSendTelemetryCard(
                player.OwnerClientId,
                $"HOLE {sess.HoleIndex + 1}/{CourseHoles.Length}: {h.Name.ToUpper()}",
                $"Par {h.Par} • {holeDist:F0}m{(h.BasketHeight > 2f ? " • Elevated Basket!" : "")}",
                "#" + ColorUtility.ToHtmlStringRGB(sess.DiscColor));
        }

        // =====================================================================
        // SERVER HELPERS & OUTBOUND MESSAGES
        // =====================================================================
        private static bool IsDiscHeldByAnyPlayer(Puck disc, out ulong holderClientId)
        {
            holderClientId = ulong.MaxValue;
            if (disc == null) return false;

            if (UltimateRulesManager.DiscStates.TryGetValue(disc, out var st) && st != null && st.Holder != null)
            {
                holderClientId = st.Holder.OwnerClientId;
                return true;
            }

            if (disc.NetworkObject != null &&
                UltimateNetworkSync.ClientDiscStates.TryGetValue(disc.NetworkObjectId, out var netSt) &&
                netSt.HolderClientId != ulong.MaxValue)
            {
                Player netHolder = PlayerRegistry.GetPlayerByClientId(netSt.HolderClientId);
                if (netHolder != null && netHolder.IsCharacterSpawned)
                {
                    holderClientId = netSt.HolderClientId;
                    return true;
                }
            }

            return false;
        }

        private static bool IsDiscHeldByOtherPlayer(Puck disc, ulong requesterClientId, out Player otherHolder)
        {
            otherHolder = null;
            if (!IsDiscHeldByAnyPlayer(disc, out ulong holderCid))
                return false;

            if (holderCid == requesterClientId)
                return false;

            otherHolder = PlayerRegistry.GetPlayerByClientId(holderCid);
            return true;
        }

        private static bool IsDiscUnavailableForFreePlay(Puck disc)
        {
            if (disc == null) return true;
            if (IsDiscHeldByAnyPlayer(disc, out _)) return true;

            if (UltimateRulesManager.DiscStates.TryGetValue(disc, out var st) && st != null)
            {
                if (st.DiscGolfOwnerClientId != ulong.MaxValue) return true;
                if (st.IsJackpotDisc) return true;
            }
            return false;
        }

        private static Puck FindBestIdleFreeWarmupDisc(Player player, Puck excludeDisc = null)
        {
            Puck preferred = UltimateNetworkSync.GetPreferredDiscForClient(player.OwnerClientId);
            if (preferred != null && preferred != excludeDisc && !IsDiscUnavailableForFreePlay(preferred))
                return preferred;

            Vector3 pPos = player.PlayerBody != null ? player.PlayerBody.transform.position : Vector3.zero;
            Puck best = null;
            float bestDist = float.MaxValue;

            foreach (Puck p in PuckRegistry.GetPucks(false))
            {
                if (p == null || p == excludeDisc || p.IsReplay || IsDiscUnavailableForFreePlay(p)) continue;
                float d = (p.transform.position - pPos).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best;
        }

        private static Puck FindDiscHeldByPlayer(ulong clientId)
        {
            foreach (var kvp in UltimateRulesManager.DiscStates)
            {
                if (kvp.Key != null && kvp.Value != null &&
                    kvp.Value.Holder != null && kvp.Value.Holder.OwnerClientId == clientId)
                {
                    return kvp.Key;
                }
            }
            return null;
        }

        private static void ServerSendDiscGolfState(ulong targetClientId, PlayerDiscGolfSession sess)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            Color32 col = sess != null ? sess.DiscColor : new Color32(0, 229, 255, 255);
            float elapsedSec = (sess != null && sess.Active && sess.CourseStartTime > 0f)
                ? Mathf.Max(0f, Time.time - sess.CourseStartTime)
                : -1f;
            bool timerRunning = sess != null && sess.Active && sess.CourseStartTime > 0f && sess.NextHoleAdvanceAt < 0f;

            using (var writer = new FastBufferWriter(160, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerDiscGolfState);
                writer.WriteValueSafe(sess != null && sess.Active);
                writer.WriteValueSafe(sess != null ? sess.HoleIndex : 0);
                writer.WriteValueSafe(sess != null ? sess.HoleStrokes : 0);
                writer.WriteValueSafe(sess != null ? (sess.TotalStrokes - sess.TotalParCompleted) : 0);
                writer.WriteValueSafe(sess != null && sess.HasThrownOnHole);
                writer.WriteValueSafe(sess != null ? sess.CurrentLiePos : Vector3.zero);
                writer.WriteValueSafe(col.r);
                writer.WriteValueSafe(col.g);
                writer.WriteValueSafe(col.b);
                writer.WriteValueSafe(elapsedSec);
                writer.WriteValueSafe(timerRunning);
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, targetClientId, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerBroadcastDiscColor(ulong discNetId, bool hasColor, Color32 color, ulong ownerClientId)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(40, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerDiscColorSync);
                writer.WriteValueSafe(discNetId);
                writer.WriteValueSafe(hasColor);
                writer.WriteValueSafe(color.r);
                writer.WriteValueSafe(color.g);
                writer.WriteValueSafe(color.b);
                writer.WriteValueSafe(ownerClientId);
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerBroadcastAllGolfVisuals()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            var activeList = new List<ActiveGolferVisual>();
            foreach (var kvp in _serverGolfSessions)
            {
                var sess = kvp.Value;
                if (sess == null || !sess.Active) continue;
                Player p = PlayerRegistry.GetPlayerByClientId(kvp.Key);
                if (p == null || !p.IsCharacterSpawned) continue;

                string uname = string.IsNullOrEmpty(p.Username) ? "Player" : p.Username;
                if (uname.Length > 18) uname = uname.Substring(0, 18);

                activeList.Add(new ActiveGolferVisual
                {
                    ClientId = kvp.Key,
                    HoleIndex = Mathf.Clamp(sess.HoleIndex, 0, CourseHoles.Length - 1),
                    Color = sess.DiscColor,
                    PlayerName = uname
                });
            }

            using (var writer = new FastBufferWriter(1024, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerAllGolfVisuals);
                byte count = (byte)Mathf.Min(activeList.Count, 24);
                writer.WriteValueSafe(count);
                for (int i = 0; i < count; i++)
                {
                    var g = activeList[i];
                    writer.WriteValueSafe(g.ClientId);
                    writer.WriteValueSafe((byte)g.HoleIndex);
                    writer.WriteValueSafe(g.Color.r);
                    writer.WriteValueSafe(g.Color.g);
                    writer.WriteValueSafe(g.Color.b);
                    writer.WriteValueSafe(g.PlayerName);
                }
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerBroadcastJackpotState()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            var participants = _serverJackpotParticipants.ToList();
            var leaderboard = _serverJackpotScores
                .Select(kvp =>
                {
                    Player p = PlayerRegistry.GetPlayerByClientId(kvp.Key);
                    string uname = (p != null && !string.IsNullOrEmpty(p.Username)) ? p.Username : "Player";
                    if (uname.Length > 16) uname = uname.Substring(0, 16);
                    return new JackpotScoreEntry { Name = uname, Score = kvp.Value };
                })
                .OrderByDescending(e => e.Score)
                .Take(6)
                .ToList();

            using (var writer = new FastBufferWriter(1024, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerJackpotSync);
                writer.WriteValueSafe(_serverJackpotActive);
                writer.WriteValueSafe(_serverJackpotStatusText ?? "");

                byte pCount = (byte)Mathf.Min(participants.Count, 24);
                writer.WriteValueSafe(pCount);
                for (int i = 0; i < pCount; i++) writer.WriteValueSafe(participants[i]);

                byte sCount = (byte)leaderboard.Count;
                writer.WriteValueSafe(sCount);
                for (int i = 0; i < sCount; i++)
                {
                    writer.WriteValueSafe(leaderboard[i].Name);
                    writer.WriteValueSafe(leaderboard[i].Score);
                }

                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerSendTelemetryCard(ulong targetClientId, string headline, string subline, string hexColor)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(512, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerTelemetryCard);
                writer.WriteValueSafe(headline ?? "");
                writer.WriteValueSafe(subline ?? "");
                writer.WriteValueSafe(hexColor ?? "#4a9eff");
                nm.CustomMessagingManager.SendNamedMessage(WarmupMessageName, targetClientId, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerBroadcastTelemetryCard(string headline, string subline, string hexColor)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(512, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerTelemetryCard);
                writer.WriteValueSafe(headline ?? "");
                writer.WriteValueSafe(subline ?? "");
                writer.WriteValueSafe(hexColor ?? "#4a9eff");
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }

        public static void ServerBroadcastRecords()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(1024, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerRecordsSync);
                writer.WriteValueSafe(RecordLongestLayoutMeters);
                writer.WriteValueSafe(RecordLongestLayoutHolder ?? "");
                writer.WriteValueSafe(RecordBestRallyStreak);
                writer.WriteValueSafe(RecordBestRallyHolders ?? "");
                writer.WriteValueSafe(RecordBestGolfVsPar);
                writer.WriteValueSafe(RecordBestGolfTimeSeconds);
                writer.WriteValueSafe(RecordBestGolfHolder ?? "");
                writer.WriteValueSafe(RecordFastestGolfSeconds);
                writer.WriteValueSafe(RecordFastestGolfVsPar);
                writer.WriteValueSafe(RecordFastestGolfHolder ?? "");
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }

        private static void ServerBroadcastClearAll()
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerClearAll);
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, NetworkDelivery.Reliable);
            }
        }
    }

    // =========================================================================
    // CLIENT RUNNER: INPUTS, BASKET/JACKPOT VISUALS, DISC TINTING, TRAILS & HUD
    // =========================================================================
    public class UltimateWarmupClientController : MonoBehaviour
    {
        private class HoleVisualInstance
        {
            public GameObject BasketRoot;
            public GameObject TeePadObj;
            public Transform ChainsTf;
            public bool IsLocalHole;
            public Color32 AccentColor;
            public string RemoteLabel;
        }

        private class DiscTrailInstance
        {
            public TrailRenderer Trail;
            public Material Mat;
            public Vector3 LastPos;
            public bool HasLastPos;
        }

        private readonly Dictionary<int, HoleVisualInstance> _activeHoleVisuals = new Dictionary<int, HoleVisualInstance>();
        private int _lastVisualsVersion = -1;
        private GameObject _jackpotZoneRingObj;

        private readonly Dictionary<Puck, DiscTrailInstance> _discTrails = new Dictionary<Puck, DiscTrailInstance>();
        private readonly Dictionary<Puck, Color32> _appliedDiscTints = new Dictionary<Puck, Color32>();
        private MaterialPropertyBlock _mpb;
        private Shader _resolvedTrailShader;
        private bool _loggedTrailShader = false;
        private float _nextDiscScanTime;

        private Texture2D _whiteTex;
        private float _cachedStyleScale = -1f;
        private GUIStyle _bannerHeaderStyle;
        private GUIStyle _bannerTagStyle;
        private GUIStyle _sectionLabelStyle;
        private GUIStyle _keycapStyle;
        private GUIStyle _actionLabelStyle;
        private GUIStyle _bodyRichStyle;
        private GUIStyle _recordRowStyle;
        private GUIStyle _leaderboardNameStyle;
        private GUIStyle _leaderboardScoreStyle;
        private GUIStyle _cardTitleStyle;
        private GUIStyle _cardSubStyle;
        private GUIStyle _waypointStyle;
        private GUIStyle _remoteWaypointStyle;

        private static readonly PropertyInfo _uiStateGameInputBlockedProp =
            AccessTools.Property(typeof(UIState), "IsGameInputBlocked");

        private void OnDestroy()
        {
            DestroyCourseVisuals();
            DestroyJackpotZoneVisual();
            CleanupAllTrails();
            ClearAllDiscTints();
            if (_whiteTex != null) Destroy(_whiteTex);
        }

        private static bool IsTypingOrUiBlocking()
        {
            if (UltimateCustomizationUI.PanelOpen || UltimateCustomizationUI.IsCapturingKeybind)
                return true;

            try
            {
                if (_uiStateGameInputBlockedProp != null &&
                    _uiStateGameInputBlockedProp.GetMethod != null &&
                    _uiStateGameInputBlockedProp.GetMethod.IsStatic)
                {
                    if ((bool)_uiStateGameInputBlockedProp.GetValue(null))
                        return true;
                }
            }
            catch { }

            if (Cursor.visible && Cursor.lockState != CursorLockMode.Locked)
                return true;

            return false;
        }

        private void Update()
        {
            UltimateWarmupPlayground.EnsureNetworkRegistered();

            bool isWarmup = UltimateRulesManager.IsWarmup;
            if (!isWarmup)
            {
                if (_activeHoleVisuals.Count > 0) DestroyCourseVisuals();
                if (_jackpotZoneRingObj != null) DestroyJackpotZoneVisual();
                if (_discTrails.Count > 0) CleanupAllTrails();
                if (_appliedDiscTints.Count > 0) ClearAllDiscTints();
                return;
            }

            if (!IsTypingOrUiBlocking())
            {
                if (UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.RecallDisc))
                {
                    UltimateWarmupPlayground.ClientRequestRecallDisc();
                }
                else if (UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.AutoPass))
                {
                    float camPitch = Camera.main != null ? NormalizePitch(Camera.main.transform.eulerAngles.x) : 0f;
                    UltimateWarmupPlayground.ClientRequestAutoPass(UltimateWarmupPlayground.ClientSelectedPassMode, camPitch);
                }
                else if (UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.ToggleDiscGolf))
                {
                    UltimateWarmupPlayground.ClientRequestToggleDiscGolf();
                }
                else if (Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame)
                {
                    UltimateWarmupPlayground.ClientRequestToggleJackpot();
                }
                else if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
                {
                    int next = ((int)UltimateWarmupPlayground.ClientSelectedPassMode + 1) % 4;
                    UltimateWarmupPlayground.ClientSelectedPassMode = (WarmupAutoPassMode)next;
                    string modeDesc = UltimateWarmupPlayground.ClientSelectedPassMode == WarmupAutoPassMode.Auto
                        ? "AUTO (Cycles Cut / Layout / Sky)"
                        : UltimateWarmupPlayground.ClientSelectedPassMode.ToString().ToUpper() + " ONLY";
                    UltimateWarmupPlayground.EnqueueClientToast("AUTO-PASS MODE", modeDesc, "#4a9eff", 2.2f);
                }
            }

            UpdateCourseVisuals();
            UpdateJackpotZoneVisual();
            UpdateWarmupDiscVisualsAndTrails();
        }

        private static float NormalizePitch(float eulerX)
        {
            return eulerX > 180f ? eulerX - 360f : eulerX;
        }

        // =====================================================================
        // JACKPOT ("500") GLOWING GOLD ZONE RING
        // =====================================================================
        private void UpdateJackpotZoneVisual()
        {
            if (!UltimateWarmupPlayground.ClientJackpotActive)
            {
                if (_jackpotZoneRingObj != null) DestroyJackpotZoneVisual();
                return;
            }

            if (_jackpotZoneRingObj == null)
            {
                BuildJackpotZoneVisual();
            }
        }

        private void BuildJackpotZoneVisual()
        {
            DestroyJackpotZoneVisual();

            float groundY = Level_GrassStadiumSetup_Patch.VisualGroundSurfaceY + 0.04f;
            Vector3 center = new Vector3(UltimateWarmupPlayground.JackpotZoneCenter.x, groundY, UltimateWarmupPlayground.JackpotZoneCenter.z);
            float radius = UltimateWarmupPlayground.JackpotZoneRadius;

            _jackpotZoneRingObj = new GameObject("WarmupJackpotZoneRing");
            _jackpotZoneRingObj.transform.position = center;

            Color gold = new Color(1.0f, 0.84f, 0.14f);
            const int segments = 24;
            float segLen = (2f * Mathf.PI * radius / segments) * 1.04f;

            for (int i = 0; i < segments; i++)
            {
                float ang = (i + 0.5f) * (Mathf.PI * 2f / segments);
                Vector3 pos = new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius);
                GameObject seg = CreatePart(_jackpotZoneRingObj.transform, $"ZoneSeg_{i}", PrimitiveType.Cube,
                    pos, new Vector3(0.22f, 0.06f, segLen), gold);
                seg.transform.localRotation = Quaternion.Euler(0f, -ang * Mathf.Rad2Deg, 0f);
            }
        }

        private void DestroyJackpotZoneVisual()
        {
            if (_jackpotZoneRingObj != null)
            {
                Destroy(_jackpotZoneRingObj);
                _jackpotZoneRingObj = null;
            }
        }

        // =====================================================================
        // PROCEDURAL DISC GOLF BASKETS (VISIBLE TO ALL WARMUP PLAYERS)
        // =====================================================================
        private void UpdateCourseVisuals()
        {
            if (_lastVisualsVersion != UltimateWarmupPlayground.ClientGolfVisualsVersion)
            {
                _lastVisualsVersion = UltimateWarmupPlayground.ClientGolfVisualsVersion;
                RebuildAllCourseVisuals();
            }

            foreach (var vis in _activeHoleVisuals.Values)
            {
                if (vis != null && vis.ChainsTf != null)
                {
                    vis.ChainsTf.Rotate(Vector3.up, 38f * Time.deltaTime, Space.Self);
                }
            }
        }

        private void RebuildAllCourseVisuals()
        {
            ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            var desiredHoles = new Dictionary<int, (bool isLocal, Color32 color, List<string> remoteNames)>();

            if (UltimateWarmupPlayground.ClientGolfActive)
            {
                int myHole = UltimateWarmupPlayground.ClientGolfHoleIndex;
                desiredHoles[myHole] = (true, UltimateWarmupPlayground.ClientGolfDiscColor, new List<string>());
            }

            var golfers = UltimateWarmupPlayground.ClientActiveGolfers;
            for (int i = 0; i < golfers.Count; i++)
            {
                var g = golfers[i];
                if (g.ClientId == localCid) continue;

                if (!desiredHoles.TryGetValue(g.HoleIndex, out var entry))
                {
                    desiredHoles[g.HoleIndex] = (false, g.Color, new List<string> { g.PlayerName });
                }
                else
                {
                    entry.remoteNames.Add(g.PlayerName);
                    desiredHoles[g.HoleIndex] = entry;
                }
            }

            var existingKeys = _activeHoleVisuals.Keys.ToList();
            for (int i = 0; i < existingKeys.Count; i++)
            {
                int hIdx = existingKeys[i];
                if (!desiredHoles.ContainsKey(hIdx))
                {
                    DestroySingleHoleVisual(_activeHoleVisuals[hIdx]);
                    _activeHoleVisuals.Remove(hIdx);
                }
            }

            foreach (var kvp in desiredHoles)
            {
                int hIdx = kvp.Key;
                bool isLocal = kvp.Value.isLocal;
                Color32 col = kvp.Value.color;
                string remoteLabel = kvp.Value.remoteNames.Count > 0
                    ? string.Join(", ", kvp.Value.remoteNames.Take(2)) + (kvp.Value.remoteNames.Count > 2 ? "+" : "") + $" • H{hIdx + 1}"
                    : "";

                if (_activeHoleVisuals.TryGetValue(hIdx, out var existing))
                {
                    bool needsRebuild = existing.IsLocalHole != isLocal ||
                                        existing.AccentColor.r != col.r ||
                                        existing.AccentColor.g != col.g ||
                                        existing.AccentColor.b != col.b;
                    if (!needsRebuild)
                    {
                        existing.RemoteLabel = remoteLabel;
                        continue;
                    }
                    DestroySingleHoleVisual(existing);
                }

                _activeHoleVisuals[hIdx] = BuildSingleHoleVisual(hIdx, isLocal, col, remoteLabel);
            }
        }

        private HoleVisualInstance BuildSingleHoleVisual(int holeIdx, bool isLocalHole, Color32 accent32, string remoteLabel)
        {
            var hole = UltimateWarmupPlayground.CourseHoles[Mathf.Clamp(holeIdx, 0, UltimateWarmupPlayground.CourseHoles.Length - 1)];
            float groundY = Level_GrassStadiumSetup_Patch.VisualGroundSurfaceY;
            Color accent = accent32;

            var basketRoot = new GameObject($"WarmupDiscGolfBasket_H{holeIdx + 1}");
            basketRoot.transform.position = new Vector3(hole.BasketPos.x, groundY, hole.BasketPos.z);

            float centerH = hole.BasketHeight;
            float topBandY = centerH + 0.58f;
            float trayY = Mathf.Max(0.45f, centerH - 0.52f);

            CreatePart(basketRoot.transform, "Pole", PrimitiveType.Cylinder,
                new Vector3(0f, topBandY * 0.5f, 0f),
                new Vector3(0.09f, topBandY * 0.5f, 0.09f),
                new Color(0.82f, 0.86f, 0.90f));

            CreatePart(basketRoot.transform, "Tray", PrimitiveType.Cylinder,
                new Vector3(0f, trayY, 0f),
                new Vector3(1.55f, 0.12f, 1.55f),
                new Color(0.95f, 0.78f, 0.12f));

            CreatePart(basketRoot.transform, "TopBand", PrimitiveType.Cylinder,
                new Vector3(0f, topBandY, 0f),
                new Vector3(1.50f, 0.14f, 1.50f),
                accent);

            var chainsRoot = new GameObject("Chains");
            chainsRoot.transform.SetParent(basketRoot.transform, false);
            chainsRoot.transform.localPosition = new Vector3(0f, centerH, 0f);

            float chainHalfH = (topBandY - trayY) * 0.45f;
            for (int i = 0; i < 8; i++)
            {
                float ang = i * (Mathf.PI * 2f / 8f);
                Vector3 pos = new Vector3(Mathf.Cos(ang) * 0.44f, 0f, Mathf.Sin(ang) * 0.44f);
                CreatePart(chainsRoot.transform, $"Chain_{i}", PrimitiveType.Cylinder,
                    pos, new Vector3(0.055f, chainHalfH, 0.055f),
                    Color.Lerp(Color.white, accent, 0.55f));
            }

            GameObject teePad = null;
            if (isLocalHole)
            {
                CreatePart(basketRoot.transform, "Beacon", PrimitiveType.Cylinder,
                    new Vector3(0f, topBandY + 5.5f, 0f),
                    new Vector3(0.10f, 5.5f, 0.10f),
                    accent);

                teePad = CreatePart(null, $"WarmupDiscGolfTeePad_H{holeIdx + 1}", PrimitiveType.Cylinder,
                    new Vector3(hole.TeePos.x, groundY + 0.02f, hole.TeePos.z),
                    new Vector3(2.2f, 0.02f, 2.2f),
                    new Color(0.18f, 0.85f, 0.45f));
            }

            return new HoleVisualInstance
            {
                BasketRoot = basketRoot,
                TeePadObj = teePad,
                ChainsTf = chainsRoot.transform,
                IsLocalHole = isLocalHole,
                AccentColor = accent32,
                RemoteLabel = remoteLabel
            };
        }

        private static GameObject CreatePart(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);

            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;

            var rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                Material tpl = UltimateAssetLoader.GetNativeTemplateMaterial();
                Material mat = tpl != null ? new Material(tpl) : new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                mat.color = color;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", color * 0.35f);
                }
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return go;
        }

        private static void DestroySingleHoleVisual(HoleVisualInstance vis)
        {
            if (vis == null) return;
            if (vis.BasketRoot != null) Destroy(vis.BasketRoot);
            if (vis.TeePadObj != null) Destroy(vis.TeePadObj);
        }

        private void DestroyCourseVisuals()
        {
            foreach (var vis in _activeHoleVisuals.Values)
            {
                DestroySingleHoleVisual(vis);
            }
            _activeHoleVisuals.Clear();
            _lastVisualsVersion = -1;
        }

        // =====================================================================
        // DISC COLOR TINTING + FIXED URP WARMUP FLIGHT TRAILS
        // =====================================================================
        private Material CreateUrpSafeTrailMaterial()
        {
            if (_resolvedTrailShader == null)
            {
                _resolvedTrailShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                                    ?? Shader.Find("Particles/Standard Unlit")
                                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                                    ?? Shader.Find("Sprites/Default");

                if (_resolvedTrailShader == null)
                {
                    var psRenderers = UnityEngine.Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include);
                    for (int i = 0; i < psRenderers.Length; i++)
                    {
                        if (psRenderers[i] != null && psRenderers[i].sharedMaterial != null && psRenderers[i].sharedMaterial.shader != null)
                        {
                            _resolvedTrailShader = psRenderers[i].sharedMaterial.shader;
                            break;
                        }
                    }
                }
            }

            Material mat;
            if (_resolvedTrailShader != null)
            {
                mat = new Material(_resolvedTrailShader);
            }
            else
            {
                Material tpl = UltimateAssetLoader.GetNativeTemplateMaterial();
                mat = tpl != null ? new Material(tpl) : new Material(Shader.Find("Standard"));
            }

            // Configure clean alpha transparency for URP / Particle shaders
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3000;

            if (!_loggedTrailShader)
            {
                _loggedTrailShader = true;
                UltimateFrisbeePlugin.ModLogger.Info($"[WarmupPlayground] Warmup trail shader resolved: {(mat.shader != null ? mat.shader.name : "NULL")}");
            }

            return mat;
        }

        private void UpdateWarmupDiscVisualsAndTrails()
        {
            if (Time.unscaledTime >= _nextDiscScanTime)
            {
                _nextDiscScanTime = Time.unscaledTime + 0.35f;

                var staleTrails = _discTrails.Keys.Where(p => p == null).ToList();
                foreach (var p in staleTrails)
                {
                    if (_discTrails[p] != null && _discTrails[p].Mat != null) Destroy(_discTrails[p].Mat);
                    _discTrails.Remove(p);
                }

                var staleTints = _appliedDiscTints.Keys.Where(p => p == null).ToList();
                foreach (var p in staleTints) _appliedDiscTints.Remove(p);

                foreach (Puck p in PuckRegistry.GetPucks(false))
                {
                    if (p == null || p.IsReplay) continue;
                    if (!_discTrails.ContainsKey(p)) AttachTrailToPuck(p);
                    SyncDiscGolfTint(p);
                }
            }

            foreach (var kvp in _discTrails)
            {
                Puck p = kvp.Key;
                DiscTrailInstance inst = kvp.Value;
                if (p == null || inst == null || inst.Trail == null) continue;

                TrailRenderer tr = inst.Trail;
                Vector3 curPos = p.transform.position;
                float movedSq = inst.HasLastPos ? (curPos - inst.LastPos).sqrMagnitude : 0f;
                inst.LastPos = curPos;
                inst.HasLastPos = true;

                ulong netId = p.NetworkObject != null ? p.NetworkObjectId : 0UL;
                bool hasState = UltimateNetworkSync.ClientDiscStates.TryGetValue(netId, out var st);
                bool isHeld = hasState && st.HolderClientId != ulong.MaxValue;

                bool airborne = !isHeld && curPos.y > 0.14f && (movedSq > 0.00025f || (tr.emitting && curPos.y > 0.22f));
                if (tr.emitting != airborne)
                {
                    tr.emitting = airborne;
                    if (!airborne && isHeld) tr.Clear();
                }

                if (airborne)
                {
                    Color baseCol;
                    if (UltimateWarmupPlayground.ClientDiscGolfColors.TryGetValue(netId, out Color32 golfCol))
                    {
                        baseCol = new Color(golfCol.r / 255f, golfCol.g / 255f, golfCol.b / 255f, 0.85f);
                    }
                    else
                    {
                        float wobble = hasState ? st.FlightWobble : 0f;
                        sbyte style = hasState ? st.ThrowStyle : (sbyte)1;
                        baseCol = wobble > 0.35f
                            ? new Color(1.0f, 0.58f, 0.18f, 0.78f)
                            : (style < 0
                                ? new Color(0.95f, 0.82f, 0.22f, 0.82f)
                                : new Color(0.28f, 0.82f, 1.0f, 0.82f));
                    }

                    tr.startColor = baseCol;
                    tr.endColor = new Color(baseCol.r, baseCol.g, baseCol.b, 0f);

                    if (inst.Mat != null)
                    {
                        inst.Mat.color = baseCol;
                        if (inst.Mat.HasProperty("_BaseColor")) inst.Mat.SetColor("_BaseColor", baseCol);
                        if (inst.Mat.HasProperty("_EmissionColor"))
                        {
                            inst.Mat.EnableKeyword("_EMISSION");
                            inst.Mat.SetColor("_EmissionColor", baseCol * 0.75f);
                        }
                    }
                }
            }
        }

        private void SyncDiscGolfTint(Puck p)
        {
            ulong netId = p.NetworkObject != null ? p.NetworkObjectId : 0UL;
            bool shouldHaveTint = UltimateWarmupPlayground.ClientDiscGolfColors.TryGetValue(netId, out Color32 targetCol);
            bool currentlyHasTint = _appliedDiscTints.TryGetValue(p, out Color32 currentCol);

            if (shouldHaveTint)
            {
                if (!currentlyHasTint || currentCol.r != targetCol.r || currentCol.g != targetCol.g || currentCol.b != targetCol.b)
                {
                    ApplyDiscTint(p, targetCol);
                    _appliedDiscTints[p] = targetCol;
                }
                if (UltimateWarmupPlayground.ClientDiscGolfOwners.TryGetValue(netId, out ulong ownerId))
                {
                    UltimateWarmupPlayground.DiscGolfCollisionIsolator.IgnoreNonOwnersForDisc(p, ownerId);
                }
            }
            else if (currentlyHasTint)
            {
                ClearDiscTint(p);
                _appliedDiscTints.Remove(p);
                UltimateWarmupPlayground.DiscGolfCollisionIsolator.RestoreAllCollisionsForDisc(p);
            }
        }

        private void ApplyDiscTint(Puck p, Color32 tint32)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            Color tint = tint32;

            var renderers = p.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;

                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("shadow") || n.Contains("indicator") || n.Contains("elevation") || n.Contains("trail"))
                    continue;

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", tint);
                _mpb.SetColor("_Color", tint);
                _mpb.SetColor("_EmissionColor", tint * 0.22f);
                r.SetPropertyBlock(_mpb);
            }
        }

        private static void ClearDiscTint(Puck p)
        {
            if (p == null) return;
            var renderers = p.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;

                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("shadow") || n.Contains("indicator") || n.Contains("elevation") || n.Contains("trail"))
                    continue;

                r.SetPropertyBlock(null);
            }
        }

        private void ClearAllDiscTints()
        {
            foreach (var p in _appliedDiscTints.Keys)
            {
                ClearDiscTint(p);
            }
            _appliedDiscTints.Clear();
            UltimateWarmupPlayground.DiscGolfCollisionIsolator.RestoreAll();
        }

        private void AttachTrailToPuck(Puck p)
        {
            Material mat = CreateUrpSafeTrailMaterial();

            var go = new GameObject("WarmupFlightTrail");
            go.layer = p.gameObject.layer;
            go.transform.SetParent(p.transform, false);
            go.transform.localPosition = Vector3.zero;

            var tr = go.AddComponent<TrailRenderer>();
            tr.time = 0.65f;
            tr.minVertexDistance = 0.06f;
            tr.alignment = LineAlignment.View;
            tr.numCapVertices = 2;
            tr.numCornerVertices = 2;
            tr.widthMultiplier = 0.24f;
            tr.widthCurve = new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(1f, 0.04f));
            tr.sharedMaterial = mat;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.emitting = false;

            _discTrails[p] = new DiscTrailInstance
            {
                Trail = tr,
                Mat = mat,
                LastPos = p.transform.position,
                HasLastPos = true
            };
        }

        private void CleanupAllTrails()
        {
            foreach (var inst in _discTrails.Values)
            {
                if (inst == null) continue;
                if (inst.Trail != null) Destroy(inst.Trail.gameObject);
                if (inst.Mat != null) Destroy(inst.Mat);
            }
            _discTrails.Clear();
        }

        // =====================================================================
        // RIGHT-SIDE WARMUP CARD, STACKED TOASTS & 3D WAYPOINTS
        // =====================================================================
        private static float GetHudScale()
        {
            return Mathf.Clamp(Screen.height / 1080f, 0.92f, 1.45f);
        }

        private void EnsureStyles(float uiScale)
        {
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1);
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }

            if (_bannerHeaderStyle != null && Mathf.Abs(uiScale - _cachedStyleScale) <= 0.02f)
                return;

            _cachedStyleScale = uiScale;

            _bannerHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(15f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                normal = { textColor = Color.white }
            };

            _bannerTagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight,
                wordWrap = false,
                normal = { textColor = new Color32(255, 224, 102, 255) }
            };

            _sectionLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(11f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                normal = { textColor = new Color32(150, 186, 232, 255) }
            };

            _keycapStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                normal = { textColor = Color.white }
            };

            _actionLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(13f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                normal = { textColor = new Color32(244, 248, 255, 255) }
            };

            _bodyRichStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(13f * uiScale),
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                richText = true,
                normal = { textColor = new Color32(236, 242, 252, 255) }
            };

            _recordRowStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12.5f * uiScale),
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                richText = true,
                normal = { textColor = new Color32(232, 240, 252, 255) }
            };

            _leaderboardNameStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12.5f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                normal = { textColor = Color.white }
            };

            _leaderboardScoreStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12.5f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight,
                wordWrap = false,
                normal = { textColor = new Color32(255, 218, 72, 255) }
            };

            _cardTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(15f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                normal = { textColor = Color.white }
            };

            _cardSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(13f * uiScale),
                alignment = TextAnchor.UpperLeft,
                wordWrap = true,
                normal = { textColor = new Color32(232, 239, 248, 255) }
            };

            _waypointStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(13f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color32(255, 244, 165, 255) }
            };

            _remoteWaypointStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(12f * uiScale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };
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
            DrawRect(new Rect(r.x, r.y + t, t, Mathf.Max(0f, r.height - t * 2f)), c);
            DrawRect(new Rect(r.xMax - t, r.y + t, t, Mathf.Max(0f, r.height - t * 2f)), c);
        }

        private void DrawShadowLabel(Rect r, string text, GUIStyle style, float alpha, Color textColor)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.78f * alpha);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, style);
            GUI.color = new Color(textColor.r, textColor.g, textColor.b, textColor.a * alpha);
            GUI.Label(r, text, style);
            GUI.color = prev;
        }

        private void DrawKeyActionCell(Rect cell, string keyLabel, string actionLabel, Color keyAccent, float uiScale, bool highlightCell = false)
        {
            if (highlightCell)
            {
                DrawRect(cell, new Color(keyAccent.r, keyAccent.g, keyAccent.b, 0.22f));
                DrawBorder(cell, new Color(keyAccent.r, keyAccent.g, keyAccent.b, 0.78f), 1.5f);
            }
            else
            {
                DrawRect(cell, new Color(1f, 1f, 1f, 0.055f));
                DrawBorder(cell, new Color(1f, 1f, 1f, 0.13f), 1f);
            }

            float pad = Mathf.Round(4f * uiScale);
            float keyH = cell.height - pad * 2f;
            float keyW = Mathf.Max(keyH + Mathf.Round(5f * uiScale), Mathf.Round((keyLabel.Length * 8.5f + 12f) * uiScale));
            keyW = Mathf.Min(keyW, cell.width * 0.42f);

            Rect keyRect = new Rect(cell.x + pad, cell.y + pad, keyW, keyH);
            DrawRect(keyRect, new Color(0.10f, 0.13f, 0.20f, 0.98f));
            DrawBorder(keyRect, new Color(keyAccent.r, keyAccent.g, keyAccent.b, 0.92f), 1.5f);
            DrawRect(new Rect(keyRect.x + 1f, keyRect.yMax - 2f, keyRect.width - 2f, 2f),
                new Color(keyAccent.r, keyAccent.g, keyAccent.b, 0.48f));

            DrawShadowLabel(keyRect, keyLabel, _keycapStyle, 1f, Color.white);

            float labelX = keyRect.xMax + Mathf.Round(8f * uiScale);
            Rect labelRect = new Rect(labelX, cell.y, Mathf.Max(10f, cell.xMax - labelX - pad), cell.height);
            Color labelCol = highlightCell ? new Color(1f, 0.93f, 0.48f, 1f) : new Color(0.96f, 0.98f, 1f, 1f);
            DrawShadowLabel(labelRect, actionLabel, _actionLabelStyle, 1f, labelCol);
        }

        private void OnGUI()
        {
            if (!UltimateRulesManager.IsWarmup || UltimateCustomizationUI.PanelOpen) return;

            float uiScale = GetHudScale();
            EnsureStyles(uiScale);

            float panelBottomY = DrawWarmupLobbyBanner(uiScale);
            DrawRightSideToasts(panelBottomY + Mathf.Round(12f * uiScale), uiScale);
            DrawDiscGolfWaypoint(uiScale);
            DrawJackpotZoneWaypoint(uiScale);
        }

        private float DrawWarmupLobbyBanner(float uiScale)
        {
            int playerCount = PlayerRegistry.GetPlayers(false).Count(p => p != null);
            string recallKey = UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.RecallDisc);
            string passKey = UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.AutoPass);
            string golfKey = UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.ToggleDiscGolf);
            string passMode = UltimateWarmupPlayground.ClientSelectedPassMode.ToString().ToUpper();

            float cardW = Mathf.Round(396f * uiScale);
            float rightMargin = Mathf.Round(18f * uiScale);
            float topY = Mathf.Round(176f * uiScale);
            float accentW = Mathf.Round(5f * uiScale);
            float padX = Mathf.Round(14f * uiScale);
            float padY = Mathf.Round(10f * uiScale);
            float headerH = Mathf.Round(36f * uiScale);
            float sectionH = Mathf.Round(18f * uiScale);
            float keyRowH = Mathf.Round(29f * uiScale);
            float rowGap = Mathf.Round(6f * uiScale);
            float colGap = Mathf.Round(8f * uiScale);
            float dividerPad = Mathf.Round(9f * uiScale);

            float x = Screen.width - cardW - rightMargin;
            float contentX = x + accentW + padX;
            float contentW = cardW - accentW - (padX * 2f);
            float halfColW = (contentW - colGap) * 0.5f;

            // Build persistent server records lines
            var recLines = new List<string>();
            if (UltimateWarmupPlayground.RecordBestRallyStreak >= 5)
            {
                recLines.Add(
                    $"<color=#9BB8DB>Best Rally:</color>  <color=#FFD54F><b>{UltimateWarmupPlayground.RecordBestRallyStreak}</b></color> " +
                    $"<color=#D8E6F8>({UltimateWarmupPlayground.RecordBestRallyHolders})</color>");
            }
            if (UltimateWarmupPlayground.RecordBestGolfVsPar < 900)
            {
                string bestTimePart = UltimateWarmupPlayground.RecordBestGolfTimeSeconds > 0f
                    ? $" • {UltimateWarmupPlayground.FormatDuration(UltimateWarmupPlayground.RecordBestGolfTimeSeconds)}"
                    : "";
                recLines.Add(
                    $"<color=#9BB8DB>Best Golf:</color>  <color=#69F0AE><b>{UltimateWarmupPlayground.FormatScoreVsPar(UltimateWarmupPlayground.RecordBestGolfVsPar)}</b></color>" +
                    $"<color=#D8E6F8>{bestTimePart} ({UltimateWarmupPlayground.RecordBestGolfHolder})</color>");
            }
            if (UltimateWarmupPlayground.RecordFastestGolfSeconds > 0f)
            {
                recLines.Add(
                    $"<color=#9BB8DB>Fastest Golf:</color>  <color=#4FC3F7><b>{UltimateWarmupPlayground.FormatDuration(UltimateWarmupPlayground.RecordFastestGolfSeconds)}</b></color> " +
                    $"<color=#D8E6F8>({UltimateWarmupPlayground.FormatScoreVsPar(UltimateWarmupPlayground.RecordFastestGolfVsPar)}, {UltimateWarmupPlayground.RecordFastestGolfHolder})</color>");
            }

            float recordsBlockH = 0f;
            var recHeights = new List<float>(recLines.Count);
            if (recLines.Count > 0)
            {
                recordsBlockH = dividerPad + 1f + dividerPad + sectionH + Mathf.Round(3f * uiScale);
                for (int i = 0; i < recLines.Count; i++)
                {
                    float hLine = _recordRowStyle.CalcHeight(new GUIContent(recLines[i]), contentW);
                    recHeights.Add(hLine);
                    recordsBlockH += hLine + Mathf.Round(3f * uiScale);
                }
            }

            // Prepare mode-specific header & body measurements
            bool inGolf = UltimateWarmupPlayground.ClientGolfActive;
            bool inJackpot = !inGolf && UltimateWarmupPlayground.ClientLocalInJackpot;

            string headerLeft;
            string headerRight;
            Color barCol;

            string golfInfoRich = "";
            float golfInfoH = 0f;

            string jackpotStatusRich = "";
            float jackpotStatusH = 0f;
            string jackpotLegendRich = "";
            float jackpotLegendH = 0f;
            int jackpotBoardCount = 0;
            float jackpotRowH = Mathf.Round(23f * uiScale);

            string passHintRich = "";
            float passHintH = 0f;

            float bodyH = 0f;

            if (inGolf)
            {
                var h = UltimateWarmupPlayground.CourseHoles[UltimateWarmupPlayground.ClientGolfHoleIndex];
                string scoreStr = UltimateWarmupPlayground.FormatScoreVsPar(UltimateWarmupPlayground.ClientGolfTotalVsPar);
                string scoreHex = UltimateWarmupPlayground.ClientGolfTotalVsPar < 0 ? "#69F0AE"
                    : (UltimateWarmupPlayground.ClientGolfTotalVsPar == 0 ? "#4FC3F7" : "#FF8A65");

                string timerStr;
                if (UltimateWarmupPlayground.ClientGolfElapsedBase >= 0f)
                {
                    float liveSec = UltimateWarmupPlayground.ClientGolfTimerRunning
                        ? UltimateWarmupPlayground.ClientGolfElapsedBase + (Time.unscaledTime - UltimateWarmupPlayground.ClientGolfElapsedReceivedAt)
                        : UltimateWarmupPlayground.ClientGolfElapsedBase;
                    timerStr = UltimateWarmupPlayground.FormatDuration(liveSec);
                }
                else
                {
                    timerStr = "0:00.0";
                }

                headerLeft = $"DISC GOLF  •  HOLE {UltimateWarmupPlayground.ClientGolfHoleIndex + 1}/{UltimateWarmupPlayground.CourseHoles.Length}";
                headerRight = timerStr;
                barCol = (Color)UltimateWarmupPlayground.ClientGolfDiscColor;

                string elevTag = h.BasketHeight > 2f ? "  <color=#FFD54F><b>[ELEVATED]</b></color>" : "";
                golfInfoRich =
                    $"<b>{h.Name}</b>{elevTag}\n" +
                    $"<color=#9BB8DB>Par</color> <b>{h.Par}</b>   •   <color=#9BB8DB>Stroke</color> <b>{UltimateWarmupPlayground.ClientGolfHoleStrokes}</b>   •   " +
                    $"<color=#9BB8DB>Total</color> <color={scoreHex}><b>{scoreStr}</b></color>";
                golfInfoH = _bodyRichStyle.CalcHeight(new GUIContent(golfInfoRich), contentW);

                bodyH = golfInfoH + Mathf.Round(8f * uiScale) + keyRowH;
            }
            else if (inJackpot)
            {
                headerLeft = "JACKPOT ARENA";
                headerRight = $"FIRST TO {UltimateWarmupPlayground.JackpotWinScore}";
                barCol = new Color32(255, 210, 30, 255);

                if (!string.IsNullOrEmpty(UltimateWarmupPlayground.ClientJackpotStatus))
                {
                    jackpotStatusRich = $"<color=#FFE066><b>{UltimateWarmupPlayground.ClientJackpotStatus}</b></color>";
                    jackpotStatusH = _bodyRichStyle.CalcHeight(new GUIContent(jackpotStatusRich), contentW);
                    bodyH += jackpotStatusH + Mathf.Round(6f * uiScale);
                }

                jackpotLegendRich =
                    "<color=#4FC3F7><b>Catch +100</b></color>  •  <color=#FFD54F><b>Sky +200</b></color>  •  " +
                    "<color=#69F0AE><b>Layout +300</b></color>  •  <color=#FF7675>Drop -50</color>";
                jackpotLegendH = _bodyRichStyle.CalcHeight(new GUIContent(jackpotLegendRich), contentW);
                bodyH += jackpotLegendH + Mathf.Round(8f * uiScale);

                jackpotBoardCount = Mathf.Min(UltimateWarmupPlayground.ClientJackpotScores.Count, 4);
                if (jackpotBoardCount > 0)
                {
                    bodyH += (jackpotBoardCount * jackpotRowH) + ((jackpotBoardCount - 1) * Mathf.Round(4f * uiScale)) + Mathf.Round(8f * uiScale);
                }

                bodyH += keyRowH;
            }
            else
            {
                headerLeft = "WARMUP PLAYGROUND";
                headerRight = $"{playerCount} ONLINE";
                barCol = new Color32(74, 168, 255, 255);

                passHintRich =
                    $"<color=#9BB8DB>Press</color> <color=#FFFFFF><b>[V]</b></color> <color=#9BB8DB>to cycle Auto-Pass mode:</color> " +
                    $"<color=#4FC3F7><b>{passMode}</b></color>";
                passHintH = _recordRowStyle.CalcHeight(new GUIContent(passHintRich), contentW);

                bodyH = sectionH + Mathf.Round(5f * uiScale)
                      + keyRowH + rowGap + keyRowH
                      + Mathf.Round(7f * uiScale) + passHintH;
            }

            float cardH = headerH + padY + bodyH + recordsBlockH + padY;
            Rect cardRect = new Rect(x, topY, cardW, cardH);

            // Outer drop shadow + high-contrast backdrop + crisp border + left accent bar
            DrawRect(new Rect(cardRect.x + 2f, cardRect.y + 3f, cardRect.width, cardRect.height), new Color(0f, 0f, 0f, 0.45f));
            DrawRect(cardRect, new Color(0.05f, 0.07f, 0.11f, 0.91f));
            DrawRect(new Rect(cardRect.x, cardRect.y, accentW, cardRect.height), barCol);
            DrawBorder(cardRect, new Color(barCol.r, barCol.g, barCol.b, 0.55f), 1.5f);

            // Tinted header strip
            Rect headerStrip = new Rect(cardRect.x + accentW, cardRect.y, cardRect.width - accentW, headerH);
            DrawRect(headerStrip, new Color(barCol.r, barCol.g, barCol.b, 0.22f));
            DrawRect(new Rect(headerStrip.x, headerStrip.yMax - 1f, headerStrip.width, 1f), new Color(barCol.r, barCol.g, barCol.b, 0.45f));

            float tagW = Mathf.Round(116f * uiScale);
            Rect headerLeftRect = new Rect(contentX, cardRect.y, contentW - tagW - Mathf.Round(6f * uiScale), headerH);
            Rect headerRightRect = new Rect(contentX + contentW - tagW, cardRect.y, tagW, headerH);
            DrawShadowLabel(headerLeftRect, headerLeft, _bannerHeaderStyle, 1f, Color.white);
            DrawShadowLabel(headerRightRect, headerRight, _bannerTagStyle, 1f, inGolf || inJackpot ? new Color(1f, 0.90f, 0.42f, 1f) : new Color(0.60f, 0.90f, 1f, 1f));

            float curY = headerStrip.yMax + padY;

            // Draw mode-specific body
            if (inGolf)
            {
                GUI.Label(new Rect(contentX, curY, contentW, golfInfoH + 2f), golfInfoRich, _bodyRichStyle);
                curY += golfInfoH + Mathf.Round(8f * uiScale);

                DrawKeyActionCell(new Rect(contentX, curY, halfColW, keyRowH), recallKey, "Warp to Lie", barCol, uiScale);
                DrawKeyActionCell(new Rect(contentX + halfColW + colGap, curY, halfColW, keyRowH), golfKey, "Exit Golf", new Color(1f, 0.52f, 0.36f), uiScale);
                curY += keyRowH;
            }
            else if (inJackpot)
            {
                if (jackpotStatusH > 0f)
                {
                    GUI.Label(new Rect(contentX, curY, contentW, jackpotStatusH + 2f), jackpotStatusRich, _bodyRichStyle);
                    curY += jackpotStatusH + Mathf.Round(6f * uiScale);
                }

                GUI.Label(new Rect(contentX, curY, contentW, jackpotLegendH + 2f), jackpotLegendRich, _bodyRichStyle);
                curY += jackpotLegendH + Mathf.Round(8f * uiScale);

                for (int i = 0; i < jackpotBoardCount; i++)
                {
                    var entry = UltimateWarmupPlayground.ClientJackpotScores[i];
                    Rect rowRect = new Rect(contentX, curY, contentW, jackpotRowH);
                    DrawRect(rowRect, new Color(1f, 1f, 1f, 0.05f));

                    float fill01 = Mathf.Clamp01((float)entry.Score / Mathf.Max(1, UltimateWarmupPlayground.JackpotWinScore));
                    if (fill01 > 0.001f)
                    {
                        DrawRect(new Rect(rowRect.x, rowRect.y, rowRect.width * fill01, rowRect.height),
                            new Color(1f, 0.82f, 0.16f, i == 0 ? 0.28f : 0.16f));
                    }
                    DrawBorder(rowRect, new Color(1f, 1f, 1f, 0.12f), 1f);

                    float scoreW = Mathf.Round(88f * uiScale);
                    float padIn = Mathf.Round(8f * uiScale);
                    DrawShadowLabel(new Rect(rowRect.x + padIn, rowRect.y, rowRect.width - scoreW - padIn * 2f, rowRect.height),
                        $"{i + 1}. {entry.Name}", _leaderboardNameStyle, 1f, Color.white);
                    DrawShadowLabel(new Rect(rowRect.xMax - scoreW - padIn, rowRect.y, scoreW, rowRect.height),
                        $"{entry.Score} / {UltimateWarmupPlayground.JackpotWinScore}", _leaderboardScoreStyle, 1f, new Color(1f, 0.88f, 0.35f, 1f));

                    curY += jackpotRowH + (i < jackpotBoardCount - 1 ? Mathf.Round(4f * uiScale) : Mathf.Round(8f * uiScale));
                }

                DrawKeyActionCell(new Rect(contentX, curY, contentW, keyRowH), "J", "Leave Jackpot Arena", new Color(1f, 0.52f, 0.36f), uiScale);
                curY += keyRowH;
            }
            else
            {
                DrawShadowLabel(new Rect(contentX, curY, contentW, sectionH), "WARMUP ACTIVITIES", _sectionLabelStyle, 1f, new Color(0.62f, 0.82f, 1f, 1f));
                curY += sectionH + Mathf.Round(5f * uiScale);

                Color cyanAcc = new Color(0.28f, 0.85f, 1f);
                Color blueAcc = new Color(0.36f, 0.66f, 1f);
                Color greenAcc = new Color(0.24f, 0.90f, 0.52f);
                Color goldAcc = new Color(1f, 0.84f, 0.20f);

                DrawKeyActionCell(new Rect(contentX, curY, halfColW, keyRowH), recallKey, "Recall Disc", cyanAcc, uiScale);
                DrawKeyActionCell(new Rect(contentX + halfColW + colGap, curY, halfColW, keyRowH), passKey, $"Auto-Pass ({passMode})", blueAcc, uiScale);
                curY += keyRowH + rowGap;

                bool jackpotLive = UltimateWarmupPlayground.ClientJackpotActive;
                DrawKeyActionCell(new Rect(contentX, curY, halfColW, keyRowH), golfKey, "18-Hole Golf", greenAcc, uiScale);
                DrawKeyActionCell(
                    new Rect(contentX + halfColW + colGap, curY, halfColW, keyRowH),
                    "J",
                    jackpotLive ? "Join Jackpot!" : "Jackpot 500",
                    goldAcc,
                    uiScale,
                    highlightCell: jackpotLive);
                curY += keyRowH + Mathf.Round(7f * uiScale);

                GUI.Label(new Rect(contentX, curY, contentW, passHintH + 2f), passHintRich, _recordRowStyle);
                curY += passHintH;
            }

            // Draw Server Records section
            if (recLines.Count > 0)
            {
                curY += dividerPad;
                DrawRect(new Rect(contentX, curY, contentW, 1f), new Color(1f, 1f, 1f, 0.16f));
                curY += 1f + dividerPad;

                DrawShadowLabel(new Rect(contentX, curY, contentW, sectionH), "SERVER RECORDS", _sectionLabelStyle, 1f, new Color(1f, 0.86f, 0.42f, 1f));
                curY += sectionH + Mathf.Round(3f * uiScale);

                for (int i = 0; i < recLines.Count; i++)
                {
                    float hLine = recHeights[i];
                    GUI.Label(new Rect(contentX, curY, contentW, hLine + 2f), recLines[i], _recordRowStyle);
                    curY += hLine + Mathf.Round(3f * uiScale);
                }
            }

            return cardRect.yMax;
        }

        private void DrawRightSideToasts(float startY, float uiScale)
        {
            var toasts = UltimateWarmupPlayground.ClientToasts;
            if (toasts.Count == 0) return;

            float now = Time.unscaledTime;
            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                if (now - toasts[i].SpawnTime > toasts[i].Duration)
                    toasts.RemoveAt(i);
            }
            if (toasts.Count == 0) return;

            float cardW = Mathf.Round(396f * uiScale);
            float rightMargin = Mathf.Round(18f * uiScale);
            float accentW = Mathf.Round(5f * uiScale);
            float padX = Mathf.Round(14f * uiScale);
            float padY = Mathf.Round(10f * uiScale);
            float gapY = Mathf.Round(9f * uiScale);

            float y = startY;
            float maxBottomY = Screen.height - Mathf.Round(180f * uiScale);
            float textW = cardW - accentW - (padX * 2f);

            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                var item = toasts[i];
                float age = Mathf.Max(0f, now - item.SpawnTime);
                float remaining = item.Duration - age;

                float titleH = _cardTitleStyle.CalcHeight(new GUIContent(item.Headline), textW);
                float subH = string.IsNullOrEmpty(item.Subline)
                    ? 0f
                    : _cardSubStyle.CalcHeight(new GUIContent(item.Subline), textW);
                float cardH = padY + titleH + (subH > 0f ? (Mathf.Round(4f * uiScale) + subH) : 0f) + padY;

                if (y + cardH > maxBottomY)
                    break;

                float slide01 = Mathf.Clamp01(age / 0.18f);
                float easeOut = 1f - (1f - slide01) * (1f - slide01);
                float slideOffset = (1f - easeOut) * Mathf.Round(42f * uiScale);
                float alpha = remaining < 0.55f ? Mathf.Clamp01(remaining / 0.55f) : 1f;

                float x = Screen.width - cardW - rightMargin + slideOffset;
                Rect r = new Rect(x, y, cardW, cardH);

                Color bg = new Color(0.05f, 0.07f, 0.11f, 0.92f * alpha);
                Color acc = item.Accent;
                acc.a = alpha;

                DrawRect(new Rect(r.x + 2f, r.y + 3f, r.width, r.height), new Color(0f, 0f, 0f, 0.42f * alpha));
                DrawRect(r, bg);
                DrawRect(new Rect(r.x + accentW, r.y, r.width - accentW, r.height), new Color(acc.r, acc.g, acc.b, 0.08f * alpha));
                DrawRect(new Rect(r.x, r.y, accentW, r.height), acc);
                DrawBorder(r, new Color(acc.r, acc.g, acc.b, 0.58f * alpha), 1.5f);

                float textX = r.x + accentW + padX;
                DrawShadowLabel(new Rect(textX, r.y + padY, textW, titleH + 2f), item.Headline, _cardTitleStyle, alpha, Color.white);
                if (subH > 0f)
                {
                    DrawShadowLabel(
                        new Rect(textX, r.y + padY + titleH + Mathf.Round(4f * uiScale), textW, subH + 2f),
                        item.Subline,
                        _cardSubStyle,
                        alpha,
                        new Color(0.91f, 0.94f, 0.98f, 1f));
                }

                y += cardH + gapY;
            }
        }

        private void DrawDiscGolfWaypoint(float uiScale)
        {
            if (_activeHoleVisuals.Count == 0 || Camera.main == null) return;

            foreach (var kvp in _activeHoleVisuals)
            {
                int holeIdx = kvp.Key;
                var vis = kvp.Value;
                if (vis == null) continue;

                var hole = UltimateWarmupPlayground.CourseHoles[holeIdx];
                Vector3 pinWorld = new Vector3(hole.BasketPos.x, hole.BasketHeight + 1.35f, hole.BasketPos.z);
                Vector3 screenPos = Camera.main.WorldToScreenPoint(pinWorld);
                if (screenPos.z <= 0.1f) continue;

                float dist = Vector3.Distance(Camera.main.transform.position, hole.BasketPos);
                float guiX = screenPos.x;
                float guiY = Screen.height - screenPos.y;

                if (vis.IsLocalHole)
                {
                    float w = Mathf.Round(176f * uiScale);
                    float h = Mathf.Round(26f * uiScale);
                    Rect r = new Rect(guiX - w * 0.5f, guiY - h - 4f, w, h);
                    DrawRect(r, new Color(0.05f, 0.07f, 0.11f, 0.82f));
                    DrawBorder(r, new Color(1f, 0.86f, 0.25f, 0.75f), 1.5f);
                    DrawShadowLabel(r, $"PIN • {dist:F0}m • PAR {hole.Par}", _waypointStyle, 1f, new Color(1f, 0.95f, 0.65f, 1f));
                }
                else if (dist <= 65f && !string.IsNullOrEmpty(vis.RemoteLabel))
                {
                    float w = Mathf.Clamp((vis.RemoteLabel.Length * 8.0f + 24f) * uiScale, 110f * uiScale, 220f * uiScale);
                    float h = Mathf.Round(22f * uiScale);
                    Rect r = new Rect(guiX - w * 0.5f, guiY - h - 4f, w, h);
                    DrawRect(r, new Color(0.05f, 0.07f, 0.11f, 0.72f));
                    DrawBorder(r, new Color(vis.AccentColor.r / 255f, vis.AccentColor.g / 255f, vis.AccentColor.b / 255f, 0.7f), 1f);
                    DrawShadowLabel(r, vis.RemoteLabel, _remoteWaypointStyle, 1f, (Color)vis.AccentColor);
                }
            }
        }

        private void DrawJackpotZoneWaypoint(float uiScale)
        {
            if (!UltimateWarmupPlayground.ClientJackpotActive || Camera.main == null) return;

            Vector3 worldPos = new Vector3(UltimateWarmupPlayground.JackpotZoneCenter.x, 3.2f, UltimateWarmupPlayground.JackpotZoneCenter.z);
            Vector3 screenPos = Camera.main.WorldToScreenPoint(worldPos);
            if (screenPos.z <= 0.1f) return;

            float dist = Vector3.Distance(Camera.main.transform.position, UltimateWarmupPlayground.JackpotZoneCenter);
            if (dist < 14f) return;

            float guiX = screenPos.x;
            float guiY = Screen.height - screenPos.y;
            float w = Mathf.Round(210f * uiScale);
            float h = Mathf.Round(26f * uiScale);
            Rect r = new Rect(guiX - w * 0.5f, guiY - h - 4f, w, h);
            DrawRect(r, new Color(0.05f, 0.07f, 0.11f, 0.82f));
            DrawBorder(r, new Color(1f, 0.84f, 0.20f, 0.80f), 1.5f);
            DrawShadowLabel(r, $"JACKPOT (500) • {dist:F0}m", _waypointStyle, 1f, new Color(1f, 0.92f, 0.45f, 1f));
        }
    }
}