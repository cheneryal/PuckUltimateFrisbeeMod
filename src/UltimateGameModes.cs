using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Netcode;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // FRISBEE AS ONE OF THE GAME'S OWN MODES
    // =========================================================================
    // The game keeps a list of its modes. Frisbee is in it under its name, so a server can start with it
    // ("gameMode": "frisbee" in its settings) and /mode switches to it and away from it, together with the modes of
    // other mods. Frisbee is on for as long as the mode in the list under that name is the one that is played.
    //
    // Servers with this mod played frisbee before it was a mode, whatever mode their settings named. They still do:
    // see StayAFrisbeeServer.
    // =========================================================================
    public sealed class UltimateGameMode : PublicGameMode<UltimateGameModeConfig>
    {
        public UltimateGameMode()
            : base("./frisbee_game_mode_config.json", "--frisbeeGameModeConfigPath", "--frisbeeGameModeConfig", "PUCK_FRISBEE_GAME_MODE_CONFIG")
        {
        }

        // The game's backend takes every match for one of hockey
        protected override bool CanCreateMatch => false;
    }

    public class UltimateGameModeConfig : PublicGameModeConfig
    {
        public bool autoFillBots = true;
        public int targetPlayersPerTeam = 5;

        public UltimateGameModeConfig()
        {
            // Time for a round of golf. /vs starts the match earlier.
            phaseDurationMap[GamePhase.Warmup] = 600;
            goalieCreaseProtection = false;
        }
    }

    public static class UltimateGameModes
    {
        public const string Name = "frisbee";
        private const string Hockey = "public";

        private static readonly FieldInfo _mapField = AccessTools.Field(typeof(GameModeManager), "gameModeMap");
        private static readonly FieldInfo _selectedField = AccessTools.Field(typeof(GameModeManager), "selectedGameMode");

        // By hand and not with [HarmonyPatch]: those are there only while frisbee is played
        private static readonly Harmony _harmony = new Harmony("com.puckmod.ultimatefrisbee.modes");

        private static UltimateGameMode _frisbee;
        private static GameModeManager _manager;

        // On a server that has always played frisbee: the game's mode that its settings name, and that name
        private static object _always;
        private static string _alwaysName;
        private static bool _sessionLookedAt;

        private static GameModeManager Manager
        {
            get
            {
                if (_manager == null) _manager = UnityEngine.Object.FindFirstObjectByType<GameModeManager>();
                return _manager;
            }
        }

        private static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        private static IDictionary Map => (IDictionary)_mapField.GetValue(Manager);
        private static object Selected => _selectedField.GetValue(Manager);

        public static IEnumerable<string> Names => Map.Keys.Cast<string>();
        public static string Current => NameOf(Selected);

        /// <summary>Whether this server can play something else than frisbee.</summary>
        public static bool HasChoice => _always == null || OtherGames().Any();

        public static bool TryGetFrisbeeConfig(out UltimateGameModeConfig config)
        {
            config = null;
            if (Selected == null) return false;
            try
            {
                var prop = AccessTools.Property(Selected.GetType(), "Config")
                        ?? AccessTools.Property(Selected.GetType(), "GameModeConfig");
                var field = AccessTools.Field(Selected.GetType(), "config")
                         ?? AccessTools.Field(Selected.GetType(), "gameModeConfig");
                object raw = prop != null ? prop.GetValue(Selected) : field?.GetValue(Selected);
                config = raw as UltimateGameModeConfig;
                return config != null;
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------------
        // IN AND OUT OF THE LIST
        // ---------------------------------------------------------------------
        public static void Register()
        {
            if (_mapField == null || _selectedField == null) throw new MissingFieldException("GameModeManager has changed");
            _frisbee = new UltimateGameMode();
            _harmony.Patch(AccessTools.Method(typeof(GameModeManager), "RegisterGameModes"),
                postfix: new HarmonyMethod(typeof(UltimateGameModes), nameof(AfterRegister)));
            _harmony.Patch(AccessTools.Method(typeof(GameModeManager), "EnableSelectedGameMode"),
                prefix: new HarmonyMethod(typeof(UltimateGameModes), nameof(BeforeEnable)),
                postfix: new HarmonyMethod(typeof(UltimateGameModes), nameof(AfterEnable)));
            _harmony.Patch(AccessTools.Method(typeof(GameModeManager), "DisableSelectedGameMode"),
                postfix: new HarmonyMethod(typeof(UltimateGameModes), nameof(AfterDisable)));

            if (Manager == null) return; // It makes its list later, and AfterRegister adds frisbee to it
            Map[Name] = _frisbee;
            if (!IsServer) return;

            // The server may have looked for its mode before this mod was there
            if (Selected == null && Settings()?.gameMode == Name) Call("SelectGameMode", Name);
            if (Selected == null || Manager.Level == null) return;
            if (!IsRunning(Selected))
            {
                Call("EnableSelectedGameMode");
                return;
            }
            StayAFrisbeeServer();
            if (ReferenceEquals(Selected, Map[Name])) Switch(Name);
            else AddCommand();
        }

        public static void Unregister()
        {
            if (_frisbee == null) return;
            if (Manager != null)
            {
                bool playing = IsServer && Selected != null && ReferenceEquals(Selected, Map[Name]);
                string next = _alwaysName ?? Hockey;
                PutAlwaysBack();
                Map.Remove(Name);
                if (playing && !Switch(next))
                {
                    Call("DisableSelectedGameMode");
                    if (ReferenceEquals(Selected, _frisbee)) Call("DeselectGameMode");
                }
                UltimateModeCommand.Remove();
                UltimateBotCommand.Remove();
            }
            _harmony.UnpatchSelf();
            _frisbee = null;
            _sessionLookedAt = false;
        }

        /// <summary>The next session may be another kind of server, on a player's own computer at least.</summary>
        public static void EndSession()
        {
            _sessionLookedAt = false;
            if (_frisbee != null && Manager != null) PutAlwaysBack();
        }

        // ---------------------------------------------------------------------
        // SERVERS FROM BEFORE FRISBEE WAS A MODE
        // ---------------------------------------------------------------------
        /// <summary>
        /// A server with this mod and without any other game plays frisbee, also if its settings say "public",
        /// "competitive" or "practice", because it always has. It goes on using the game's own mode of that name, with
        /// the settings file it has, and the list shows that mode as what it is there: frisbee. Its old name now
        /// means hockey, should another mod offer a way to switch.
        /// </summary>
        private static void StayAFrisbeeServer()
        {
            if (_sessionLookedAt) return;
            _sessionLookedAt = true;
            object mode = Selected;
            string name = NameOf(mode);
            if (name != "public" && name != "competitive" && name != "practice") return;
            if (!IsOfTheGame(mode) || OtherGames().Any()) return;

            object hockey = AnotherLike(mode);
            if (hockey == null) return;
            _always = mode;
            _alwaysName = name;
            Map[Name] = mode;
            Map[name] = hockey;
            UltimateFrisbeePlugin.ModLogger.Info($"There is no other game on this server, so \"{name}\" is frisbee here.");
        }

        private static void PutAlwaysBack()
        {
            if (_always == null) return;
            Map[_alwaysName] = _always;
            Map[Name] = _frisbee;
            _always = null;
            _alwaysName = null;
        }

        /// <summary>Modes that other mods brought. A cinema is not another game: a frisbee server with one stays a frisbee server.</summary>
        private static List<string> OtherGames()
        {
            var others = new List<string>();
            foreach (DictionaryEntry entry in Map)
            {
                string name = (string)entry.Key;
                if (name != Name && name != "cinema" && !IsOfTheGame(entry.Value)) others.Add(name);
            }
            return others;
        }

        private static bool IsOfTheGame(object mode)
        {
            Assembly game = typeof(GameModeManager).Assembly;
            return mode != null && mode.GetType().Assembly == game && mode.GetType().GetGenericArguments().All(x => x.Assembly == game);
        }

        /// <summary>A second one of the game's modes, made with the same settings file.</summary>
        private static object AnotherLike(object mode)
        {
            try
            {
                string[] fields = { "defaultConfigFilePath", "configFilePathCliArgument", "configCliArgument", "configEnvVariable" };
                return Activator.CreateInstance(mode.GetType(), fields.Select(x => AccessTools.Field(mode.GetType(), x).GetValue(mode)).ToArray());
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Could not make a hockey mode next to frisbee: {ex}");
                return null;
            }
        }

        // ---------------------------------------------------------------------
        // PATCHES
        // ---------------------------------------------------------------------
        private static void AfterRegister(GameModeManager __instance)
        {
            if (_frisbee != null) ((IDictionary)_mapField.GetValue(__instance))[Name] = _frisbee;
        }

        private static void BeforeEnable()
        {
            try
            {
                object mode = Selected;
                if (mode == null || IsRunning(mode)) return;
                StayAFrisbeeServer();
                // The mode sets itself up next, and spawns players and discs
                if (ReferenceEquals(mode, Map[Name])) UltimateMode.Start();
                else UltimateMode.Stop();
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"UltimateGameModes: {ex}");
            }
        }

        private static void AfterEnable() => AddCommand();

        private static void AfterDisable()
        {
            if (Selected == null || !IsRunning(Selected))
            {
                UltimateBotCommand.Remove();
                UltimateMode.Stop();
            }
        }

        private static void AddCommand()
        {
            if (Selected != null && IsRunning(Selected) && HasChoice) UltimateModeCommand.AddTo(Selected);
            if (Selected != null && IsRunning(Selected) && ReferenceEquals(Selected, Map[Name])) UltimateBotCommand.AddTo(Selected);
        }

        // ---------------------------------------------------------------------
        // SWITCHING
        // ---------------------------------------------------------------------
        /// <summary>
        /// Server: ends the mode that is played and starts another for everyone who is there. Never from inside the
        /// running mode, like in a chat command or at the end of a vote.
        /// </summary>
        public static bool Switch(string name)
        {
            GameManager game = UnityEngine.Object.FindFirstObjectByType<GameManager>();
            if (!IsServer || Manager == null || Manager.Level == null || game == null || !Map.Contains(name)) return false;

            // A vote belongs to the mode it was started in. One to start the match would start it in a mode that is over.
            VoteManager votes = UnityEngine.Object.FindFirstObjectByType<VoteManager>();
            if (votes != null)
                foreach (string vote in VoteRegistry.Votes.Select(x => x.Name.ToString()).Distinct().ToList()) votes.Server_CancelVotes(vote);
            game.Server_StopSlowMotion();
            UltimateFrisbeePlugin.ModLogger.Info($"Game mode: from {Current ?? "none"} to {name}");
            Call("DisableSelectedGameMode");
            // The next mode sets itself up when the phase changes, and it starts in warm-up as well
            game.Server_SetGameState(GamePhase.None, 0, 1, 0, 0, false);
            ServerConfig settings = Settings();
            if (settings != null) settings.gameMode = name;
            Call("SelectGameMode", name);
            Call("EnableSelectedGameMode");
            return true;
        }

        private static void Call(string method, params object[] args)
        {
            AccessTools.Method(typeof(GameModeManager), method).Invoke(Manager, args);
        }

        private static ServerConfig Settings()
        {
            ServerManager server = UnityEngine.Object.FindFirstObjectByType<ServerManager>();
            return server != null ? server.ServerConfig : null;
        }

        private static bool IsRunning(object mode)
        {
            return (bool)AccessTools.Property(mode.GetType(), "IsInitialized").GetValue(mode);
        }

        private static string NameOf(object mode)
        {
            if (mode == null) return null;
            foreach (DictionaryEntry entry in Map)
                if (ReferenceEquals(entry.Value, mode)) return (string)entry.Key;
            return null;
        }
    }

    // =========================================================================
    // /mode: SHOWS THE GAME MODES, AND CHANGES TO ONE
    // =========================================================================
    // Moderators change it, everyone else votes. Other mods with game modes bring the same command: where one of them
    // is there first, theirs stays. A server that plays nothing but frisbee has none.
    // =========================================================================
    public static class UltimateModeCommand
    {
        private const string Command = "/mode";
        private const string VoteName = "mode";
        private const string InfoColor = "#ffe97f";

        // For one player alone
        private static readonly string[] _hidden = { "tutorial", "preview" };
        private static readonly string[] _moderatorsOnly = { "competitive" };

        private static readonly FieldInfo _commandsField = AccessTools.Field(typeof(ChatCommandRouter), "commandsByName");
        private static ChatCommandRouter _router;
        private static ChatCommand _command;

        /// <summary>Each mode makes its commands anew when it starts.</summary>
        public static void AddTo(object mode)
        {
            try
            {
                if (_hidden.Contains(UltimateGameModes.Current)) return;
                var router = AccessTools.Property(mode.GetType(), "ChatCommands")?.GetValue(mode) as ChatCommandRouter;
                if (router == null || ((IDictionary)_commandsField.GetValue(router)).Contains(Command)) return;
                _command = new ChatCommand(new[] { Command }, "[name]", "Show the game modes, or change to one", Run);
                router.Add(_command);
                _router = router;
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"UltimateModeCommand: {ex}");
            }
        }

        public static void Remove()
        {
            if (_router != null && ReferenceEquals(((IDictionary)_commandsField.GetValue(_router))[Command], _command)) _router.Remove(Command);
            _router = null;
            _command = null;
        }

        private static void Run(Player player, string[] args)
        {
            string current = UltimateGameModes.Current;
            List<string> names = UltimateGameModes.Names.Except(_hidden).ToList();
            if (args.Length == 0)
            {
                string list = string.Join(", ", names.Select(x => x == current ? $"<b>{x}</b> (now)" : x));
                Chat?.Server_SendChatMessage($"Game modes: {list}. Type {Command} and a name to change it.", InfoColor, player.OwnerClientId);
                return;
            }

            string wanted = args[0].ToLowerInvariant();
            if (!names.Contains(wanted)) Refuse(player, $"There is no game mode called {args[0]}. Type {Command} to see them.");
            else if (wanted == current) Refuse(player, $"The game mode is already {wanted}");
            else if (PlayerUtils.HasPermission(player, PlayerPermission.Moderator)) Change(wanted, $"{PlayerUtils.GetColoredUsername(player)} changed the game mode to {wanted}");
            else if (_moderatorsOnly.Contains(wanted)) Refuse(player, $"Only a moderator can start {wanted}");
            else Vote(player, wanted);
        }

        private static void Vote(Player player, string wanted)
        {
            VoteManager votes = UnityEngine.Object.FindFirstObjectByType<VoteManager>();
            if (votes == null) return;
            VoteCastResult result;
            if (VoteRegistry.TryGetTeamVoteByName(VoteName, player.Team, out VoteState running))
            {
                if (running.Data.ToString() != wanted)
                {
                    Refuse(player, $"There is already a vote to change to {running.Data}");
                    return;
                }
                result = votes.Server_CastVote(running.Id, player);
            }
            else
            {
                result = votes.Server_StartVote(player, new VoteProposal(VoteName, "Game mode: " + wanted, $"use {Command} {wanted}",
                    $"Change the game mode to {wanted}?", new[] { PlayerTeam.Blue, PlayerTeam.Red },
                    () => Change(wanted, "The game mode is now " + wanted), wanted));
            }
            if (result == VoteCastResult.AlreadyVoted) Refuse(player, "You have already voted");
            else if (result != VoteCastResult.Cast) Refuse(player, "Join a team to vote on the game mode");
        }

        private static void Change(string wanted, string news)
        {
            UltimateModeRunner.NextFrame(() =>
            {
                if (UltimateGameModes.Switch(wanted)) Chat?.Server_BroadcastChatMessage(news, InfoColor);
            });
        }

        private static ChatManager Chat => UnityEngine.Object.FindFirstObjectByType<ChatManager>();

        private static void Refuse(Player player, string why) => Chat?.Server_SendErrorMessage(why, player.OwnerClientId);
    }
}
