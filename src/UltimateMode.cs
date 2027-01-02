using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // FRISBEE, ON AND OFF
    // =========================================================================
    // Loading the mod changes nothing in the game yet. The server decides whether frisbee is played
    // (UltimateGameModes) and the clients follow it (UltimateModeSync). Only while it is played are the patches of
    // this assembly there, and the field, the park and everything else. When it is over all of that goes again.
    // =========================================================================
    public static class UltimateMode
    {
        private sealed class Part
        {
            public readonly string Name;
            public readonly Action Start;
            public readonly Action Stop;

            public Part(string name, Action start, Action stop)
            {
                Name = name;
                Start = start;
                Stop = stop;
            }
        }

        private static readonly Harmony _harmony = new Harmony("com.puckmod.ultimatefrisbee");

        // Started from top to bottom and stopped from bottom to top
        private static readonly Part[] _parts =
        {
            new Part("patches", ApplyPatches, () => _harmony.UnpatchSelf()),
            new Part("hockey's tuning", UltimateHockeyTuning.Pause, UltimateHockeyTuning.Resume),
            new Part("rules", UltimateRulesManager.Initialize, UltimateRulesManager.Dispose),
            new Part("match reporter", UltimateMatchReporter.Initialize, UltimateMatchReporter.Dispose),
            new Part("wind", UltimateWindManager.Initialize, UltimateWindManager.Dispose),
            new Part("warm-up", UltimateWarmupPlayground.Initialize, UltimateWarmupPlayground.Dispose),
            new Part("seeding webhook", UltimateSeedingWebhook.Initialize, UltimateSeedingWebhook.Dispose),
            new Part("diving", UltimateDiveMod.EnsureNetworkRegistered, UltimateDiveMod.Dispose),
            new Part("key bindings", UltimateKeybindManager.RequestRescan, UltimateKeybindManager.GiveBackBaseGame),
            new Part("appearances", UltimateAppearanceManager.EnsureNetworkRegistered, UltimateAppearanceManager.LeaveGame),
            new Part("sounds", UltimateAudioManager.EnsureNetworkRegistered, UltimateAudioManager.LeaveGame),
            new Part("gestures", () => { }, UltimateSocialGestureManager.Dispose),
            new Part("chat reminders", UltimateChatReminders.Initialize, UltimateChatReminders.Dispose),
            new Part("far away positions", UltimateFarSync.Reset, UltimateFarSync.Reset),
            new Part("park", () => { }, UltimatePark.Dispose),
            new Part("field", BuildField, () => { }),
            new Part("players and discs", TakeOver, () => { }),
            new Part("bots", UltimateBotManager.Initialize, UltimateBotManager.Dispose)
        };

        public static bool Active { get; private set; }

        public static void Start()
        {
            if (Active) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ClearTheField();
            Active = true;
            // Clients do as they are told in the order they are told it, so what spawns from here on is frisbee's
            UltimateModeSync.Announce();
            foreach (Part part in _parts) Guard(part.Name, part.Start);
            UltimateFrisbeePlugin.ModLogger.Info($"Ultimate Frisbee is on ({watch.ElapsedMilliseconds} ms).");
        }

        public static void Stop()
        {
            if (!Active) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ClearTheField();
            Active = false;
            UltimateModeSync.Announce();
            for (int i = _parts.Length - 1; i >= 0; i--) Guard(_parts[i].Name, _parts[i].Stop);
            Guard("hockey arena", UltimateArena.Restore);
            UltimateFrisbeePlugin.ModLogger.Info($"Ultimate Frisbee is off ({watch.ElapsedMilliseconds} ms).");
        }

        /// <summary>One part that fails must not keep the others from starting, or worse, from stopping.</summary>
        private static void Guard(string name, Action action)
        {
            try { action(); }
            catch (Exception ex) { UltimateFrisbeePlugin.ModLogger.Error($"UltimateMode: {name}: {ex}"); }
        }

        private static void ApplyPatches()
        {
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(UltimateMode).Assembly))
            {
                // Nor should a game update that breaks one patch take the rest with it
                try { _harmony.CreateClassProcessor(type).Patch(); }
                catch (Exception ex) { UltimateFrisbeePlugin.ModLogger.Error($"UltimateMode: patch {type.Name}: {ex}"); }
            }
        }

        /// <summary>
        /// Server: takes every player and disc off the field. They get their looks and their physics when they spawn,
        /// so none of them may see both games. Whoever plays spawns again with the next phase.
        /// </summary>
        private static void ClearTheField()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || !nm.IsListening || nm.ShutdownInProgress) return;
            Guard("replay", () =>
            {
                ReplayManager replay = UnityEngine.Object.FindFirstObjectByType<ReplayManager>();
                if (replay != null) replay.Server_StopReplaying();
            });
            Guard("discs", () => EventManager.Trigger<PucksDespawnRequested>());
            foreach (Player player in PlayerRegistry.GetPlayers(true).ToList())
                if (player != null && player.IsSpawned) Guard("player", player.Server_DespawnCharacter);
        }

        private static void BuildField()
        {
            foreach (Level level in All<Level>())
            {
                if (!level.IsSpawned) continue;
                Level_GrassStadiumSetup_Patch.Postfix(level);
                if (NetworkRoles.IsServer) continue;
                // On clients the game that was played before may give the arena back after this one has begun
                foreach (float seconds in new[] { 0.1f, 1.5f })
                    UltimateModeRunner.After(seconds, () => { if (Active && level != null) Level_GrassStadiumSetup_Patch.PutArenaAway(level); });
            }
        }

        /// <summary>
        /// For players and discs that are there already. That is only so on a client that hears of the game after it has
        /// joined: from a server with an older version, or because the mod was switched on just now.
        /// </summary>
        private static void TakeOver()
        {
            foreach (Movement movement in All<Movement>()) Movement_TurfPhysics_Patch.Postfix(movement);
            foreach (Skate skate in All<Skate>()) Skate_TurfTraction_Patch.Postfix(skate);
            foreach (PlayerBody body in All<PlayerBody>())
                if (body.IsSpawned) PlayerBody_RunningStrideAndMuteSkateAudio_Patch.Postfix(body);
            foreach (StickPositioner positioner in All<StickPositioner>())
                StickAndPositioner_MuteAllStickAudio_Patch.StickPositionerPostSpawnPostfix(positioner);
            foreach (Stick stick in All<Stick>())
            {
                if (!stick.IsSpawned) continue;
                Stick_ArmAndHandVisuals_Patch.Postfix(stick);
                Stick_SocialGesturesBootstrap_Patch.Postfix();
            }
            foreach (Puck disc in All<Puck>())
                if (disc.IsSpawned) ClientDiscFollower.Puck_DiscSetup_Patch.Postfix(disc);
        }

        private static T[] All<T>() where T : UnityEngine.Object
        {
            return UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None);
        }
    }

    /// <summary>The one object that is there for as long as the mod is, whatever is played.</summary>
    public sealed class UltimateModeRunner : MonoBehaviour
    {
        private struct Task
        {
            public float At;
            public Action Action;
        }

        private static UltimateModeRunner _instance;
        private readonly List<Task> _tasks = new List<Task>();

        public static void Create()
        {
            if (_instance != null) return;
            var go = new GameObject("UltimateModeRunner");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<UltimateModeRunner>();
        }

        public static void Remove()
        {
            if (_instance != null) DestroyImmediate(_instance.gameObject);
            _instance = null;
        }

        /// <summary>For what must not happen in the middle of something else, like the end of a mode in its own chat command.</summary>
        public static void NextFrame(Action action) => After(0f, action);

        public static void After(float seconds, Action action)
        {
            if (_instance != null) _instance._tasks.Add(new Task { At = Time.unscaledTime + seconds, Action = action });
        }

        private void Update()
        {
            if (_tasks.Count > 0)
            {
                Task[] due = _tasks.Where(x => Time.unscaledTime >= x.At).ToArray();
                _tasks.RemoveAll(x => Time.unscaledTime >= x.At);
                foreach (Task task in due)
                {
                    try { task.Action(); }
                    catch (Exception ex) { UltimateFrisbeePlugin.ModLogger.Error($"UltimateModeRunner: {ex}"); }
                }
            }
            UltimateModeSync.Tick();
            if (!UltimateMode.Active) return;
            UltimateArena.Tick();
            UltimateHockeyTuning.Tick();
        }
    }
}
