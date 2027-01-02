using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    public static class UltimateBotIdentity
    {
        public const ulong FirstFakeClientId = 8888888UL;
        public const int MaxFakeClients = 1000;
        public const string SteamIdPrefix = "BOT_";

        public static bool IsBotClientId(ulong id) =>
            id >= FirstFakeClientId && id < FirstFakeClientId + (ulong)MaxFakeClients;

        public static bool IsBot(Player player) =>
            player != null && IsBotClientId(player.OwnerClientId);

        public static bool IsRealPlayer(Player player) =>
            player != null && !IsBotClientId(player.OwnerClientId);
    }

    public sealed class UltimateBotManager : MonoBehaviour
    {
        public static UltimateBotManager Instance { get; private set; }

        public static bool AutoFillEnabled { get; private set; } = true;
        public static int TargetPlayersPerTeam { get; private set; } = 5;

        private const int MaxPlayersPerTeam = 6;
        private const float ReconcileInterval = 0.35f;

        private static readonly HashSet<ulong> _botClientIds = new HashSet<ulong>();
        private static readonly Dictionary<ulong, Player> _botsById = new Dictionary<ulong, Player>();
        private static readonly Dictionary<ulong, PlayerTeam> _botDesiredTeam = new Dictionary<ulong, PlayerTeam>();
        private static readonly Dictionary<ulong, float> _botSpawnedAt = new Dictionary<ulong, float>();
        private static int _nextBotSeq = 0;
        private static int _nextNameIndex = 0;
        private static bool _manualOverride = false;
        private static float _nextReconcileTime = 0f;
        private static bool _spawnInProgress = false;
        private static GamePhase _lastSeenPhase = GamePhase.None;

        private static readonly string[] BotNames =
        {
            "BOT Sky", "BOT Huck", "BOT Hammer", "BOT Flick", "BOT Layout",
            "BOT Scoober", "BOT Callahan", "BOT Stack", "BOT Handler", "BOT Cutter",
            "BOT Swill", "BOT Blade", "BOT Biscuit", "BOT Pull", "BOT Poach",
            "BOT Swing", "BOT Break", "BOT Dump", "BOT Reset", "BOT Zone"
        };

        // Cached reflection for Puck B1692 APIs
        private static ConstructorInfo _spawnRequestCtor;
        private static MethodInfo _positionClaimMethod;
        private static PropertyInfo _positionIsClaimedProp;
        private static FieldInfo _positionIsClaimedField;
        private static PropertyInfo _positionClaimedByProp;
        private static FieldInfo _positionClaimedByField;
        private static MethodInfo _playerSetGameStateMethod;
        private static bool _reflectionScanned = false;

        public static IReadOnlyCollection<Player> ActiveBots => _botsById.Values;
        public static int ActiveBotCount => _botsById.Count;

        public static void Initialize()
        {
            if (Instance != null) return;

            EnsureReflection();
            _manualOverride = false;
            _lastSeenPhase = GlobalStateManager.GameState.Phase;
            ApplyConfigDefaults();

            var go = new GameObject("UltimateBotManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<UltimateBotManager>();
            _nextReconcileTime = Time.unscaledTime + 1.0f;

            UltimateFrisbeePlugin.ModLogger.Info(
                $"UltimateBotManager initialized (autoFill={AutoFillEnabled}, target={TargetPlayersPerTeam}v{TargetPlayersPerTeam}).");
        }

        public static void Dispose()
        {
            ClearAllBots();
            UltimateBotAI.Reset();

            if (Instance != null)
            {
                DestroyImmediate(Instance.gameObject);
                Instance = null;
            }

            _botClientIds.Clear();
            _botsById.Clear();
            _botDesiredTeam.Clear();
            _botSpawnedAt.Clear();
            _nextBotSeq = 0;
            _spawnInProgress = false;
            _manualOverride = false;
        }

        public static void NotifyPhaseChanged()
        {
            _nextReconcileTime = Time.unscaledTime + 0.08f;
        }

        private static void ApplyConfigDefaults()
        {
            AutoFillEnabled = true;
            TargetPlayersPerTeam = 5;

            if (UltimateGameModes.TryGetFrisbeeConfig(out UltimateGameModeConfig cfg) && cfg != null)
            {
                AutoFillEnabled = cfg.autoFillBots;
                TargetPlayersPerTeam = Mathf.Clamp(cfg.targetPlayersPerTeam, 0, MaxPlayersPerTeam);
                if (TargetPlayersPerTeam == 0) AutoFillEnabled = false;
            }
        }

        public static void SetAutoFill(bool enabled, int targetPerTeam, bool manual = true)
        {
            _manualOverride = manual;
            AutoFillEnabled = enabled && targetPerTeam > 0;
            TargetPlayersPerTeam = Mathf.Clamp(targetPerTeam, 0, MaxPlayersPerTeam);

            if (!AutoFillEnabled)
            {
                ClearAllBots();
            }
            else
            {
                _nextReconcileTime = 0f;
            }
        }

        public static void ResetBots()
        {
            ClearAllBots();
            _nextReconcileTime = Time.unscaledTime + 0.4f;
        }

        private void Update()
        {
            if (!NetworkRoles.IsServer || !UltimateMode.Active) return;

            GamePhase phase = GlobalStateManager.GameState.Phase;
            if (phase != _lastSeenPhase)
            {
                _lastSeenPhase = phase;
                _nextReconcileTime = Time.unscaledTime + 0.08f;
            }

            PruneDeadBots();

            if (Time.unscaledTime >= _nextReconcileTime && !_spawnInProgress)
            {
                _nextReconcileTime = Time.unscaledTime + ReconcileInterval;
                ReconcileTeams();
            }
        }

        private void FixedUpdate()
        {
            if (!NetworkRoles.IsServer || !UltimateMode.Active) return;
            if (_botsById.Count == 0) return;

            UltimateBotAI.ServerFixedUpdate(_botsById.Values);
        }

        private static void PruneDeadBots()
        {
            List<ulong> stale = null;
            foreach (var kvp in _botsById)
            {
                if (kvp.Value == null || !kvp.Value.IsSpawned)
                {
                    if (stale == null) stale = new List<ulong>();
                    stale.Add(kvp.Key);
                }
            }

            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                CleanupBotState(stale[i]);
                _botsById.Remove(stale[i]);
                _botClientIds.Remove(stale[i]);
                _botDesiredTeam.Remove(stale[i]);
                _botSpawnedAt.Remove(stale[i]);
            }
        }

        private void ReconcileTeams()
        {
            if (UltimateMatchReporter.IsMatchServer && !_manualOverride)
            {
                if (_botsById.Count > 0) ClearAllBots();
                return;
            }

            var allPlayers = PlayerRegistry.GetPlayers(false);
            int totalRealPlayers = 0;
            int realBlue = 0, realRed = 0;
            var blueBots = new List<Player>();
            var redBots = new List<Player>();
            var unassignedBots = new List<Player>();

            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null) continue;

                PlayerTeam team = UltimateRulesManager.GetTeam(p);
                if (UltimateBotIdentity.IsBot(p))
                {
                    if (!_botsById.ContainsKey(p.OwnerClientId))
                    {
                        _botsById[p.OwnerClientId] = p;
                        _botClientIds.Add(p.OwnerClientId);
                    }

                    if (team != PlayerTeam.Blue && team != PlayerTeam.Red &&
                        _botDesiredTeam.TryGetValue(p.OwnerClientId, out PlayerTeam remembered))
                    {
                        team = remembered;
                    }

                    if (team == PlayerTeam.Blue) blueBots.Add(p);
                    else if (team == PlayerTeam.Red) redBots.Add(p);
                    else unassignedBots.Add(p);
                }
                else
                {
                    totalRealPlayers++;
                    if (team == PlayerTeam.Blue) realBlue++;
                    else if (team == PlayerTeam.Red) realRed++;
                }
            }

            // Despawn all bots when server is empty or autofill is disabled
            if (!AutoFillEnabled || TargetPlayersPerTeam <= 0 || totalRealPlayers == 0)
            {
                if (_botsById.Count > 0)
                {
                    UltimateFrisbeePlugin.ModLogger.Info(
                        totalRealPlayers == 0
                            ? "UltimateBotManager: No real players connected, clearing bots."
                            : "UltimateBotManager: Bots disabled, clearing bots.");
                    ClearAllBots();
                }
                return;
            }

            // Re-assign any bots whose team got reset to None
            for (int i = 0; i < unassignedBots.Count; i++)
            {
                Player bot = unassignedBots[i];
                bool putBlue = (realBlue + blueBots.Count) <= (realRed + redBots.Count);
                PlayerTeam chosen = putBlue ? PlayerTeam.Blue : PlayerTeam.Red;
                _botDesiredTeam[bot.OwnerClientId] = chosen;
                if (putBlue) blueBots.Add(bot);
                else redBots.Add(bot);
            }

            // 1. Evict excess bots 1-for-1 whenever real players join a team
            int excessBlue = (realBlue + blueBots.Count) - TargetPlayersPerTeam;
            for (int i = 0; i < excessBlue; i++)
            {
                Player victim = PickBotToEvict(blueBots);
                if (victim == null) break;
                blueBots.Remove(victim);
                EvictBot(victim, "yielded slot to real player");
            }

            int excessRed = (realRed + redBots.Count) - TargetPlayersPerTeam;
            for (int i = 0; i < excessRed; i++)
            {
                Player victim = PickBotToEvict(redBots);
                if (victim == null) break;
                redBots.Remove(victim);
                EvictBot(victim, "yielded slot to real player");
            }

            // Only seat/spawn bots during active playable/lineup phases (never during GameOver / Goal / Replay)
            GamePhase phase = GlobalStateManager.GameState.Phase;
            if (!CanSeatOrSpawnInPhase(phase))
                return;

            // 2. RE-SEAT ANY BOTS THAT LOST THEIR POSITION/CHARACTER (e.g. after /vs match start!)
            ReSeatUnspawnedBots(blueBots, PlayerTeam.Blue);
            ReSeatUnspawnedBots(redBots, PlayerTeam.Red);

            // 3. Spawn missing bots to reach TargetPlayersPerTeam on both sides
            int needBlue = Mathf.Max(0, TargetPlayersPerTeam - (realBlue + blueBots.Count));
            int needRed = Mathf.Max(0, TargetPlayersPerTeam - (realRed + redBots.Count));

            if (needBlue > 0 || needRed > 0)
            {
                StartCoroutine(SpawnMissingBotsCoroutine(needBlue, needRed));
            }
        }

        private static bool CanSeatOrSpawnInPhase(GamePhase phase)
        {
            if (phase == GamePhase.Warmup || phase == GamePhase.FaceOff || phase == GamePhase.Play || phase == GamePhase.None)
                return true;

            // Also cover any PositionSelect / PreMatch phase name if present in Puck
            string name = phase.ToString();
            return name.IndexOf("Position", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Pre", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ReSeatUnspawnedBots(List<Player> teamBots, PlayerTeam team)
        {
            float now = Time.unscaledTime;
            for (int i = 0; i < teamBots.Count; i++)
            {
                Player bot = teamBots[i];
                if (bot == null || !bot.IsSpawned) continue;

                // Give newly-spawned bots a brief tick before re-seating
                if (_botSpawnedAt.TryGetValue(bot.OwnerClientId, out float bornAt) && (now - bornAt) < 0.25f)
                    continue;

                bool needsPosition = (bot.PlayerPosition == null);
                bool needsCharacter = !bot.IsCharacterSpawned;
                bool wrongTeam = (UltimateRulesManager.GetTeam(bot) != team);

                if (!needsPosition && !needsCharacter && !wrongTeam)
                    continue;

                EnsureBotSeatedAndSpawned(bot, team);
            }
        }

        private void EnsureBotSeatedAndSpawned(Player bot, PlayerTeam team)
        {
            if (bot == null || !bot.IsSpawned) return;
            EnsureReflection();

            _botDesiredTeam[bot.OwnerClientId] = team;

            // 1. Ensure team is set before claiming a position
            if (UltimateRulesManager.GetTeam(bot) != team)
            {
                TrySetPlayerGameState(bot, PlayerPhase.PositionSelect, team);
            }

            // 2. Claim an open PlayerPosition on this team if missing
            if (bot.PlayerPosition == null || bot.PlayerPosition.Team != team)
            {
                if (bot.PlayerPosition != null)
                {
                    try { bot.PlayerPosition.Server_Unclaim(); } catch { }
                }

                PlayerPosition openPos = FindOpenPosition(team);
                if (openPos == null) return;

                TryClaimPosition(openPos, bot);
            }

            // 3. Ensure Play phase + character spawned
            TrySetPlayerGameState(bot, PlayerPhase.Play, team);

            if (!bot.IsCharacterSpawned)
            {
                GetInitialBotSpawnTransform(bot, team, out Vector3 spawnPos, out Quaternion spawnRot);
                bot.Server_SpawnCharacter(spawnPos, spawnRot, PlayerRole.Attacker);
            }

            _botSpawnedAt[bot.OwnerClientId] = Time.unscaledTime;
            StartCoroutine(ConfigureSpawnedBot(bot, team));
        }

        private static Player PickBotToEvict(List<Player> teamBots)
        {
            if (teamBots == null || teamBots.Count == 0) return null;

            for (int i = teamBots.Count - 1; i >= 0; i--)
            {
                Player bot = teamBots[i];
                if (bot != null && !UltimateNetworkSync.IsPlayerHoldingAnyDisc(bot.OwnerClientId))
                    return bot;
            }

            return teamBots[teamBots.Count - 1];
        }

        private IEnumerator SpawnMissingBotsCoroutine(int needBlue, int needRed)
        {
            if (_spawnInProgress) yield break;
            _spawnInProgress = true;

            try
            {
                while (needBlue > 0 || needRed > 0)
                {
                    if (!UltimateMode.Active || !NetworkRoles.IsServer || !AutoFillEnabled)
                        yield break;

                    if (needBlue > 0)
                    {
                        SpawnSingleBot(PlayerTeam.Blue);
                        needBlue--;
                        yield return new WaitForEndOfFrame();
                    }

                    if (needRed > 0)
                    {
                        SpawnSingleBot(PlayerTeam.Red);
                        needRed--;
                        yield return new WaitForEndOfFrame();
                    }
                }
            }
            finally
            {
                _spawnInProgress = false;
            }
        }

        private Player SpawnSingleBot(PlayerTeam team)
        {
            EnsureReflection();
            if (_spawnRequestCtor == null)
            {
                UltimateFrisbeePlugin.ModLogger.Error("UltimateBotManager: Could not resolve PlayerSpawnRequested constructor.");
                return null;
            }

            PlayerPosition openPos = FindOpenPosition(team);
            if (openPos == null) return null;

            ulong fakeId = AllocateFakeClientId();
            string botName = BotNames[_nextNameIndex++ % BotNames.Length];
            int number = 10 + ((_nextBotSeq * 7) % 89);
            PlayerHandedness handedness = ((_nextBotSeq % 5) == 0) ? PlayerHandedness.Left : PlayerHandedness.Right;

            UltimateAppearanceManager.SyncedAppearances[fakeId] = CreateRandomAppearance(fakeId);

            var gameState = new PlayerGameState
            {
                Phase = PlayerPhase.PositionSelect,
                Team = team,
                Role = PlayerRole.Attacker
            };

            Player spawnedPlayer = null;
            try
            {
                PlayerSpawnRequested req = CreateSpawnRequest(
                    fakeId,
                    gameState,
                    handedness,
                    UltimateBotIdentity.SteamIdPrefix + fakeId,
                    botName,
                    number,
                    p => spawnedPlayer = p);

                EventManager.Trigger(req);
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"UltimateBotManager: PlayerSpawnRequested failed: {ex}");
                UltimateAppearanceManager.SyncedAppearances.Remove(fakeId);
                return null;
            }

            if (spawnedPlayer == null)
            {
                UltimateFrisbeePlugin.ModLogger.Warning("UltimateBotManager: EventManager.Trigger(PlayerSpawnRequested) returned null player.");
                UltimateAppearanceManager.SyncedAppearances.Remove(fakeId);
                return null;
            }

            _botClientIds.Add(fakeId);
            _botsById[fakeId] = spawnedPlayer;
            _botDesiredTeam[fakeId] = team;
            _botSpawnedAt[fakeId] = Time.unscaledTime;

            TryClaimPosition(openPos, spawnedPlayer);
            TrySetPlayerGameState(spawnedPlayer, PlayerPhase.Play, team);

            if (!spawnedPlayer.IsCharacterSpawned)
            {
                GetInitialBotSpawnTransform(spawnedPlayer, team, out Vector3 spawnPos, out Quaternion spawnRot);
                spawnedPlayer.Server_SpawnCharacter(spawnPos, spawnRot, PlayerRole.Attacker);
            }

            UltimateAppearanceManager.ServerBroadcastAllAppearances();
            StartCoroutine(ConfigureSpawnedBot(spawnedPlayer, team));

            UltimateFrisbeePlugin.ModLogger.Info($"UltimateBotManager: Spawned {botName} (#{number}, {team}, id={fakeId}).");
            return spawnedPlayer;
        }

        private static IEnumerator ConfigureSpawnedBot(Player bot, PlayerTeam team)
        {
            yield return new WaitForEndOfFrame();
            yield return new WaitForSeconds(0.10f);

            if (bot == null || !bot.IsSpawned) yield break;

            if (!bot.IsCharacterSpawned && CanSeatOrSpawnInPhase(GlobalStateManager.GameState.Phase))
            {
                TrySetPlayerGameState(bot, PlayerPhase.Play, team);
                GetInitialBotSpawnTransform(bot, team, out Vector3 spawnPos, out Quaternion spawnRot);
                bot.Server_SpawnCharacter(spawnPos, spawnRot, PlayerRole.Attacker);
                yield return new WaitForEndOfFrame();
            }

            PlayerBody body = bot.PlayerBody;
            if (body == null) yield break;

            try
            {
                body.ApplyCustomizations();
                if (body.Rigidbody != null)
                {
                    body.Rigidbody.isKinematic = false;
                    body.Rigidbody.linearVelocity = Vector3.zero;
                    body.Rigidbody.angularVelocity = Vector3.zero;
                }

                if (GlobalStateManager.GameState.Phase == GamePhase.FaceOff)
                {
                    body.Server_Freeze((RigidbodyConstraints)10);
                }
                else
                {
                    body.Server_Unfreeze();
                    if (bot.Stick != null && bot.Stick.Rigidbody != null)
                    {
                        bot.Stick.Rigidbody.isKinematic = false;
                        bot.Stick.Rigidbody.constraints = RigidbodyConstraints.None;
                    }
                }

                UltimateAppearanceManager.ServerBroadcastAllAppearances();
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Warning($"UltimateBotManager: ConfigureSpawnedBot warning: {ex.Message}");
            }
        }

        private static void GetInitialBotSpawnTransform(Player bot, PlayerTeam team, out Vector3 pos, out Quaternion rot)
        {
            if (UltimateRulesManager.IsWarmup)
            {
                float x = UnityEngine.Random.Range(-13f, 13f);
                float z = (team == PlayerTeam.Blue ? 1f : -1f) * UnityEngine.Random.Range(6f, 20f);
                pos = new Vector3(x, 0.25f, z);
                rot = Quaternion.LookRotation(new Vector3(-x, 0f, -z).normalized, Vector3.up);
                return;
            }

            PlayerSpawning_EndzoneGoalLines_Patches.GetGoalLineSpawnForPlayer(bot, out pos, out rot);
        }

        public static bool EvictBotForHuman(Player bot)
        {
            if (bot == null || !UltimateBotIdentity.IsBot(bot)) return false;
            return EvictBot(bot, "evicted from position by real player");
        }

        public static bool EvictBot(Player bot, string reason)
        {
            if (bot == null) return false;
            ulong botId = bot.OwnerClientId;

            try
            {
                ReleaseHeldDiscsForBot(bot);
                CleanupBotState(botId);

                if (bot.PlayerPosition != null)
                {
                    bot.PlayerPosition.Server_Unclaim();
                }

                if (bot.IsCharacterSpawned)
                {
                    bot.Server_DespawnCharacter();
                }

                if (bot.NetworkObject != null && bot.NetworkObject.IsSpawned)
                {
                    bot.NetworkObject.Despawn(true);
                }
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Warning($"UltimateBotManager: EvictBot({botId}) error: {ex.Message}");
            }

            _botsById.Remove(botId);
            _botClientIds.Remove(botId);
            _botDesiredTeam.Remove(botId);
            _botSpawnedAt.Remove(botId);
            UltimateFrisbeePlugin.ModLogger.Info($"UltimateBotManager: Removed bot id={botId} ({reason}).");
            return true;
        }

        public static void ClearAllBots()
        {
            var toRemove = new HashSet<Player>(_botsById.Values.Where(p => p != null));

            try
            {
                foreach (var p in PlayerRegistry.GetPlayers(false))
                {
                    if (UltimateBotIdentity.IsBot(p))
                        toRemove.Add(p);
                }
            }
            catch { }

            foreach (var bot in toRemove)
            {
                EvictBot(bot, "clear all");
            }

            _botsById.Clear();
            _botClientIds.Clear();
            _botDesiredTeam.Clear();
            _botSpawnedAt.Clear();
            UltimateBotAI.Reset();
        }

        private static void ReleaseHeldDiscsForBot(Player bot)
        {
            if (bot == null) return;

            if (UltimateRulesManager.IsWarmup)
            {
                foreach (var p in PuckRegistry.GetPucks(false).ToList())
                {
                    if (p == null) continue;
                    var ds = UltimateRulesManager.GetDiscState(p);
                    if (ds.Holder == bot)
                    {
                        Puck_UltimatePhysicsAndCatch_Patch.ServerReleaseWarmupHolder(p);
                        if (p.Rigidbody != null)
                        {
                            p.Rigidbody.isKinematic = false;
                            UltimateRulesManager.UnfreezeDisc(p);
                        }
                    }
                }
            }
            else if (UltimateRulesManager.Holder == bot)
            {
                Puck matchDisc = PuckRegistry.GetPucks(false).FirstOrDefault();
                UltimateRulesManager.ClearPivotAnchor(bot.OwnerClientId);
                UltimateRulesManager.Holder = null;
                UltimateRulesManager.IsHolderPivotLocked = false;
                if (matchDisc != null)
                {
                    if (matchDisc.Rigidbody != null)
                    {
                        matchDisc.Rigidbody.isKinematic = false;
                        UltimateRulesManager.UnfreezeDisc(matchDisc);
                    }
                    UltimateNetworkSync.ServerBroadcastHolderState(null, 0, matchDisc);
                }
            }
        }

        private static void CleanupBotState(ulong botId)
        {
            UltimateBotAI.ForgetBot(botId);
            UltimateDiveMod.ClientStrafeState.Remove(botId);
            UltimateDiveMod.ClientTurnState.Remove(botId);
            UltimateDiveMod.ClientDesiredYaw.Remove(botId);
            UltimateDiveMod.ClientDesiredYawActive.Remove(botId);
            UltimateDiveMod.ClientThrowClutchHeld.Remove(botId);
            UltimateRulesManager.WindupTrackers.Remove(botId);
            UltimateRulesManager.ClearPivotAnchor(botId);
            UltimateAppearanceManager.SyncedAppearances.Remove(botId);
        }

        private static ulong AllocateFakeClientId()
        {
            for (int tries = 0; tries < UltimateBotIdentity.MaxFakeClients; tries++)
            {
                ulong candidate = UltimateBotIdentity.FirstFakeClientId +
                                  (ulong)(_nextBotSeq++ % UltimateBotIdentity.MaxFakeClients);
                if (!_botClientIds.Contains(candidate) && PlayerRegistry.GetPlayerByClientId(candidate) == null)
                    return candidate;
            }
            return UltimateBotIdentity.FirstFakeClientId + (ulong)(_nextBotSeq++ % UltimateBotIdentity.MaxFakeClients);
        }

        private static PlayerAppearanceData CreateRandomAppearance(ulong seed)
        {
            var rng = new System.Random((int)(seed ^ 0x5A3C19UL));
            byte build = (byte)rng.Next(0, UltimateAppearanceManager.BuildNames.Length);
            bool fem = build == (byte)UltimateBodyBuild.AthleticFeminine;
            return new PlayerAppearanceData
            {
                BodyBuild = build,
                HairStyle = (byte)rng.Next(0, UltimateAppearanceManager.HairNames.Length),
                FacialHair = fem ? (byte)0 : (byte)(rng.NextDouble() < 0.45 ? rng.Next(1, UltimateAppearanceManager.BeardNames.Length) : 0),
                HeadGear = (byte)(rng.NextDouble() < 0.60 ? rng.Next(1, UltimateAppearanceManager.GearNames.Length) : 0),
                SkinToneIndex = (byte)rng.Next(1, UltimateAppearanceManager.SkinToneNames.Length),
                HairColorIndex = (byte)rng.Next(1, UltimateAppearanceManager.HairColorNames.Length)
            };
        }

        // ---------------------------------------------------------------------
        // POSITION & REFLECTION HELPERS
        // ---------------------------------------------------------------------
        private static void EnsureReflection()
        {
            if (_reflectionScanned) return;
            _reflectionScanned = true;

            _spawnRequestCtor = typeof(PlayerSpawnRequested)
                .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .OrderByDescending(c => c.GetParameters().Length)
                .FirstOrDefault();

            _positionClaimMethod = AccessTools.Method(typeof(PlayerPosition), "Server_Claim");
            _positionIsClaimedProp = AccessTools.Property(typeof(PlayerPosition), "IsClaimed");
            _positionIsClaimedField = AccessTools.Field(typeof(PlayerPosition), "isClaimed");
            _positionClaimedByProp = AccessTools.Property(typeof(PlayerPosition), "ClaimedBy")
                                  ?? AccessTools.Property(typeof(PlayerPosition), "Player");
            _positionClaimedByField = AccessTools.Field(typeof(PlayerPosition), "claimedBy")
                                   ?? AccessTools.Field(typeof(PlayerPosition), "player");
            _playerSetGameStateMethod = AccessTools.Method(typeof(Player), "Server_SetGameState");
        }

        private static PlayerPosition FindOpenPosition(PlayerTeam team)
        {
            var allPositions = UnityEngine.Object.FindObjectsByType<PlayerPosition>(FindObjectsSortMode.None);
            var claimedSet = new HashSet<PlayerPosition>();

            var players = PlayerRegistry.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p != null && p.PlayerPosition != null)
                    claimedSet.Add(p.PlayerPosition);
            }

            return allPositions
                .Where(pp => pp != null
                             && pp.GetComponent<NetworkObject>() != null
                             && pp.Team == team
                             && !claimedSet.Contains(pp)
                             && !IsPositionMarkedClaimed(pp))
                .OrderBy(pp => int.TryParse(pp.Name, out int n) ? n : 99)
                .FirstOrDefault();
        }

        internal static Player GetClaimerOf(PlayerPosition pp)
        {
            if (pp == null) return null;
            EnsureReflection();

            var players = PlayerRegistry.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                Player p = players[i];
                if (p != null && p.PlayerPosition == pp) return p;
            }

            try
            {
                object raw = _positionClaimedByProp != null
                    ? _positionClaimedByProp.GetValue(pp)
                    : _positionClaimedByField?.GetValue(pp);
                if (raw is Player directPlayer) return directPlayer;
            }
            catch { }

            return null;
        }

        private static bool IsPositionMarkedClaimed(PlayerPosition pp)
        {
            if (pp == null) return false;
            try
            {
                if (_positionIsClaimedProp != null && _positionIsClaimedProp.PropertyType == typeof(bool))
                    return (bool)_positionIsClaimedProp.GetValue(pp);
                if (_positionIsClaimedField != null && _positionIsClaimedField.FieldType == typeof(bool))
                    return (bool)_positionIsClaimedField.GetValue(pp);
            }
            catch { }
            return false;
        }

        private static void TryClaimPosition(PlayerPosition pos, Player bot)
        {
            if (pos == null || bot == null || _positionClaimMethod == null) return;
            try
            {
                var ps = _positionClaimMethod.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Player))
                    _positionClaimMethod.Invoke(pos, new object[] { bot });
                else if (ps.Length == 1 && ps[0].ParameterType == typeof(ulong))
                    _positionClaimMethod.Invoke(pos, new object[] { bot.OwnerClientId });
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Warning($"UltimateBotManager: Server_Claim failed: {ex.Message}");
            }
        }

        private static void TrySetPlayerGameState(Player bot, PlayerPhase phase, PlayerTeam team)
        {
            if (bot == null || _playerSetGameStateMethod == null) return;
            try
            {
                var ps = _playerSetGameStateMethod.GetParameters();
                object[] args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    Type pt = ps[i].ParameterType;
                    if (pt == typeof(PlayerPhase) || pt == typeof(PlayerPhase?))
                        args[i] = phase;
                    else if (pt == typeof(PlayerTeam) || pt == typeof(PlayerTeam?))
                        args[i] = team;
                    else if (pt == typeof(PlayerRole) || pt == typeof(PlayerRole?))
                        args[i] = PlayerRole.Attacker;
                    else if (ps[i].HasDefaultValue)
                        args[i] = ps[i].DefaultValue;
                    else
                        args[i] = null;
                }
                _playerSetGameStateMethod.Invoke(bot, args);
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Warning($"UltimateBotManager: Server_SetGameState failed: {ex.Message}");
            }
        }

        private static PlayerSpawnRequested CreateSpawnRequest(
            ulong fakeId,
            PlayerGameState gameState,
            PlayerHandedness handedness,
            string steamId,
            string botName,
            int number,
            Action<Player> onSpawned)
        {
            ParameterInfo[] ps = _spawnRequestCtor.GetParameters();
            object[] args = new object[ps.Length];

            for (int i = 0; i < ps.Length; i++)
            {
                ParameterInfo p = ps[i];
                Type pt = p.ParameterType;
                string name = (p.Name ?? string.Empty).ToLowerInvariant();

                if (pt == typeof(ulong))
                    args[i] = fakeId;
                else if (pt == typeof(PlayerGameState))
                    args[i] = gameState;
                else if (pt == typeof(PlayerHandedness))
                    args[i] = handedness;
                else if (pt == typeof(Action<Player>))
                    args[i] = onSpawned;
                else if (pt == typeof(bool) && (name.Contains("bot") || i == 10))
                    args[i] = true;
                else if (pt == typeof(string) && (name.Contains("steam") || i == 4))
                    args[i] = steamId;
                else if (pt == typeof(string) && (name.Contains("user") || name.Contains("name") || i == 5))
                    args[i] = botName;
                else if (pt == typeof(int) && (name.Contains("num") || i == 6))
                    args[i] = number;
                else if (pt == typeof(int))
                    args[i] = 0;
                else if (pt == typeof(bool))
                    args[i] = false;
                else if (pt == typeof(string))
                    args[i] = string.Empty;
                else if (p.HasDefaultValue)
                    args[i] = p.DefaultValue;
                else
                    args[i] = CreateValidCustomization(pt);
            }

            return (PlayerSpawnRequested)_spawnRequestCtor.Invoke(args);
        }

        private static object CreateValidCustomization(Type t)
        {
            if (t == null) return null;

            // Borrow a connected real player's base customization struct so jersey/head/stick IDs are guaranteed valid
            try
            {
                var players = PlayerRegistry.GetPlayers(false);
                const BindingFlags instFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                for (int i = 0; i < players.Count; i++)
                {
                    Player real = players[i];
                    if (real == null || UltimateBotIdentity.IsBot(real)) continue;

                    foreach (PropertyInfo prop in typeof(Player).GetProperties(instFlags))
                    {
                        if (prop.GetIndexParameters().Length == 0 && prop.PropertyType == t)
                        {
                            object val = prop.GetValue(real);
                            if (val != null) return val;
                        }
                    }

                    foreach (FieldInfo field in typeof(Player).GetFields(instFlags))
                    {
                        if (field.FieldType == t)
                        {
                            object val = field.GetValue(real);
                            if (val != null) return val;
                        }
                    }
                }
            }
            catch { }

            const BindingFlags staticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            PropertyInfo defProp = t.GetProperty("Default", staticFlags);
            if (defProp != null && t.IsAssignableFrom(defProp.PropertyType))
                return defProp.GetValue(null);

            FieldInfo defField = t.GetField("Default", staticFlags);
            if (defField != null && t.IsAssignableFrom(defField.FieldType))
                return defField.GetValue(null);

            object instance = Activator.CreateInstance(t);
            if (instance != null && !t.IsValueType)
            {
                foreach (FieldInfo fi in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (fi.FieldType == typeof(string) && fi.GetValue(instance) == null)
                        fi.SetValue(instance, string.Empty);
                }
            }
            return instance;
        }
    }

    // =========================================================================
    // PATCHES: KEEP BOTS OUT OF VOTES & LET HUMANS CLAIM BOT POSITIONS
    // =========================================================================
    [HarmonyPatch(typeof(VoteManager), "Server_AddVoters")]
    public static class VoteManager_RemoveBotVoters_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(NetworkList<VoteVoter> ___voteVoters)
        {
            if (___voteVoters == null) return;
            for (int i = ___voteVoters.Count - 1; i >= 0; i--)
            {
                if (___voteVoters[i].SteamId.ToString().StartsWith(UltimateBotIdentity.SteamIdPrefix, StringComparison.Ordinal))
                {
                    ___voteVoters.RemoveAt(i);
                }
            }
        }
    }

    [HarmonyPatch]
    public static class PlayerPosition_EvictBotOnHumanClaim_Patch
    {
        private static MethodBase _target;

        [HarmonyPrepare]
        public static bool Prepare()
        {
            _target = AccessTools.Method(typeof(PlayerPosition), "Server_Claim");
            return _target != null;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => _target;

        [HarmonyPrefix]
        public static void Prefix(PlayerPosition __instance, object[] __args)
        {
            if (!NetworkRoles.IsServer || __instance == null || __args == null || __args.Length == 0) return;

            bool claimerIsBot = false;
            if (__args[0] is Player claimer)
                claimerIsBot = UltimateBotIdentity.IsBot(claimer);
            else if (__args[0] is ulong clientId)
                claimerIsBot = UltimateBotIdentity.IsBotClientId(clientId);

            if (claimerIsBot) return;

            Player currentHolder = UltimateBotManager.GetClaimerOf(__instance);
            if (UltimateBotIdentity.IsBot(currentHolder))
            {
                UltimateBotManager.EvictBotForHuman(currentHolder);
            }
        }
    }

    // =========================================================================
    // /bots CHAT COMMAND (Moderators instant, Players vote)
    // =========================================================================
    public static class UltimateBotCommand
    {
        private const string Command = "/bots";
        private const string VoteName = "bots";
        private const string InfoColor = "#ffe97f";

        private static readonly FieldInfo _commandsField = AccessTools.Field(typeof(ChatCommandRouter), "commandsByName");
        private static ChatCommandRouter _router;
        private static ChatCommand _command;

        public static void AddTo(object mode)
        {
            try
            {
                if (mode == null) return;
                var router = AccessTools.Property(mode.GetType(), "ChatCommands")?.GetValue(mode) as ChatCommandRouter;
                if (router == null) return;
                var dict = (IDictionary)_commandsField.GetValue(router);
                if (dict.Contains(Command)) return;

                _command = new ChatCommand(
                    new[] { Command },
                    "[off|auto|1-6|reset]",
                    "Show or change Ultimate Frisbee bot backfill",
                    Run);
                router.Add(_command);
                _router = router;
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"UltimateBotCommand: {ex}");
            }
        }

        public static void Remove()
        {
            try
            {
                if (_router != null)
                {
                    var dict = (IDictionary)_commandsField.GetValue(_router);
                    if (dict.Contains(Command) && ReferenceEquals(dict[Command], _command))
                        _router.Remove(Command);
                }
            }
            catch { }

            _router = null;
            _command = null;
        }

        private static void Run(Player player, string[] args)
        {
            if (player == null) return;

            if (args == null || args.Length == 0)
            {
                string modeStr = UltimateBotManager.AutoFillEnabled
                    ? $"AUTO ({UltimateBotManager.TargetPlayersPerTeam}v{UltimateBotManager.TargetPlayersPerTeam})"
                    : "OFF";
                Chat?.Server_SendChatMessage(
                    $"Bots: <b>{modeStr}</b> ({UltimateBotManager.ActiveBotCount} active). Usage: {Command} <off|auto|1-6|reset>",
                    InfoColor,
                    player.OwnerClientId);
                return;
            }

            string arg = args[0].Trim().ToLowerInvariant();
            bool isMod = PlayerUtils.HasPermission(player, PlayerPermission.Moderator) ||
                         player.OwnerClientId == NetworkManager.ServerClientId;

            if (arg == "reset")
            {
                if (!isMod)
                {
                    Refuse(player, "Only a moderator can reset bots.");
                    return;
                }
                UltimateBotManager.ResetBots();
                Chat?.Server_BroadcastChatMessage($"{PlayerUtils.GetColoredUsername(player)} reset the bots.", InfoColor);
                return;
            }

            bool targetEnabled;
            int targetPerTeam;
            string label;

            if (arg == "off" || arg == "0" || arg == "clear")
            {
                targetEnabled = false;
                targetPerTeam = 0;
                label = "off";
            }
            else if (arg == "auto" || arg == "on")
            {
                targetEnabled = true;
                targetPerTeam = 5;
                label = "5v5";
            }
            else if (int.TryParse(arg, out int parsed) && parsed >= 1 && parsed <= 6)
            {
                targetEnabled = true;
                targetPerTeam = parsed;
                label = $"{parsed}v{parsed}";
            }
            else
            {
                Refuse(player, $"Usage: {Command} <off|auto|1-6|reset>");
                return;
            }

            if (isMod)
            {
                ApplySetting(targetEnabled, targetPerTeam, $"{PlayerUtils.GetColoredUsername(player)} set bots to {label}.");
            }
            else
            {
                Vote(player, targetEnabled, targetPerTeam, label);
            }
        }

        private static void Vote(Player player, bool enabled, int perTeam, string label)
        {
            VoteManager votes = UnityEngine.Object.FindFirstObjectByType<VoteManager>();
            if (votes == null) return;

            VoteCastResult result;
            if (VoteRegistry.TryGetTeamVoteByName(VoteName, player.Team, out VoteState running))
            {
                if (running.Data.ToString() != label)
                {
                    Refuse(player, $"There is already a vote to set bots to {running.Data}.");
                    return;
                }
                result = votes.Server_CastVote(running.Id, player);
            }
            else
            {
                string prompt = enabled ? $"Set bots to {label}?" : "Turn bots off?";
                string cmdHint = enabled ? $"use {Command} {perTeam}" : $"use {Command} off";
                result = votes.Server_StartVote(
                    player,
                    new VoteProposal(
                        VoteName,
                        "Bots: " + label,
                        cmdHint,
                        prompt,
                        new[] { PlayerTeam.Blue, PlayerTeam.Red },
                        () => ApplySetting(enabled, perTeam, $"Bots set to {label}."),
                        label));
            }

            if (result == VoteCastResult.AlreadyVoted) Refuse(player, "You have already voted.");
            else if (result != VoteCastResult.Cast) Refuse(player, "Join a team to vote on bots.");
        }

        private static void ApplySetting(bool enabled, int perTeam, string announcement)
        {
            UltimateModeRunner.NextFrame(() =>
            {
                UltimateBotManager.SetAutoFill(enabled, perTeam, manual: true);
                Chat?.Server_BroadcastChatMessage(announcement, InfoColor);
            });
        }

        private static ChatManager Chat => UnityEngine.Object.FindFirstObjectByType<ChatManager>();
        private static void Refuse(Player player, string why) => Chat?.Server_SendErrorMessage(why, player.OwnerClientId);
    }
}