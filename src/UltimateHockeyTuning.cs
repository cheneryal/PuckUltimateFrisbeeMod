using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // HOCKEY'S TUNING PAUSES
    // =========================================================================
    // Competitive Adjustments sets how players skate, how sticks behave and how pucks fly, when they spawn and again in
    // every step of the physics. With its default settings too, and then a run of twelve metres on grass ends after two.
    // So while frisbee is played its hooks on players, sticks and pucks do nothing, and players can turn and lift the
    // stick, which is their arm here, as far as the game itself allows. Its arena, menus and chat commands go on, and so
    // does what clears up behind players who have left. It is found by name: without that mod there is nothing to do.
    // =========================================================================
    [HarmonyPatch]
    public static class UltimateHockeyTuning
    {
        private const string Mod = "CompetitiveAdjustments";
        private const float LookEvery = 1f;

        /// <summary>Shorter code may have been built right into the code that calls it, and no patch reaches it there.</summary>
        private const int SmallCode = 32;

        private static readonly Harmony _harmony = new Harmony("com.puckmod.ultimatefrisbee.tuning");
        private static readonly HashSet<MethodBase> _done = new HashSet<MethodBase>();
        private static bool _there;
        private static float _nextLook;

        private static readonly HashSet<Type> _tuned = new HashSet<Type>
        {
            typeof(Movement), typeof(VelocityLean), typeof(PlayerBody), typeof(PlayerInput),
            typeof(Stick), typeof(StickPositioner), typeof(Puck), typeof(PuckManager)
        };

        private static readonly FieldInfo[] _limits = new[]
        {
            "minimumBladeAngle", "maximumBladeAngle", "minimumStickRaycastOriginAngle", "maximumStickRaycastOriginAngle"
        }.Select(x => AccessTools.Field(typeof(PlayerInput), x)).Where(x => x != null).ToArray();

        private static readonly Dictionary<PlayerInput, UltimateSetting<object>[]> _limitsOf = new Dictionary<PlayerInput, UltimateSetting<object>[]>();
        private static PlayerInput _original;

        // ---------------------------------------------------------------------
        // PAUSE AND RESUME
        // ---------------------------------------------------------------------
        public static void Pause()
        {
            EventManager.Subscribe<PluginStateChanged>(OnPluginStateChanged);
            Look();
            Tick();
        }

        public static void Resume()
        {
            EventManager.Unsubscribe<PluginStateChanged>(OnPluginStateChanged);
            _harmony.UnpatchSelf();
            _done.Clear();
            foreach (KeyValuePair<PlayerInput, UltimateSetting<object>[]> x in _limitsOf)
                if (x.Key != null) foreach (UltimateSetting<object> limit in x.Value) limit.GiveBack();
            _limitsOf.Clear();
            _there = false;
            _nextLook = 0f;
        }

        /// <summary>A mod can be switched on in the middle of a game as well.</summary>
        private static void OnPluginStateChanged(PluginStateChanged message)
        {
            if (message.NewState.IsEnabled) UltimateModeRunner.NextFrame(() => { if (UltimateMode.Active) Look(); });
        }

        private static void Look()
        {
            Assembly mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == Mod);
            if (mod == null) return;
            _there = true;

            foreach (MethodBase method in Harmony.GetAllPatchedMethods().Where(IsTuning).ToList())
            {
                Patches patches = Harmony.GetPatchInfo(method);
                if (patches == null) continue;
                bool small = false;
                foreach (Patch patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Finalizers))
                {
                    if (patch.PatchMethod.DeclaringType?.Assembly != mod) continue;
                    Silence(patch.PatchMethod);
                    small |= patch.PatchMethod.GetMethodBody()?.GetILAsByteArray().Length < SmallCode;
                }
                // With one more patch on it the game's method is built anew, and now it calls them
                if (small && _done.Add(method)) _harmony.Patch(method, prefix: Ours(nameof(Nothing)));
            }

            // Dives and twists that players ask for with the keys of that mod
            MethodInfo keys = mod.GetType("DashFallGameMod")?.GetMethod("OnClientAction", AccessTools.all);
            if (keys != null) Silence(keys);
            else UltimateFrisbeePlugin.ModLogger.Warning($"{Mod} has changed: its dive key works in frisbee too.");
        }

        /// <summary>
        /// Not what clears up. And not where that mod sets a player's limits: those are put right below, and noted there, so
        /// that they can be given back.
        /// </summary>
        private static bool IsTuning(MethodBase method)
        {
            return method.DeclaringType != null && _tuned.Contains(method.DeclaringType)
                && !method.Name.EndsWith("Despawn") && method.Name != "OnDestroy"
                && !(method.DeclaringType == typeof(PlayerInput) && method.Name == "OnNetworkSpawn");
        }

        private static void Silence(MethodInfo hook)
        {
            bool answers = hook.ReturnType == typeof(bool);
            if (!answers && hook.ReturnType != typeof(void) || !_done.Add(hook)) return;
            try { _harmony.Patch(hook, prefix: Ours(answers ? nameof(SkipAndCarryOn) : nameof(Skip))); }
            catch (Exception ex) { UltimateFrisbeePlugin.ModLogger.Error($"UltimateHockeyTuning: {hook.DeclaringType?.Name}.{hook.Name}: {ex}"); }
        }

        private static HarmonyMethod Ours(string name) => new HarmonyMethod(typeof(UltimateHockeyTuning), name);

        private static bool Skip() => false;

        /// <summary>For hooks that decide whether the game's own method runs.</summary>
        private static bool SkipAndCarryOn(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static void Nothing() { }

        // ---------------------------------------------------------------------
        // HOW FAR THE STICK GOES
        // ---------------------------------------------------------------------
        // Clients send where their stick points as a part of what is possible, so both sides have to use the same limits.
        /// <summary>That mod's settings reach a client some time after it has joined, and an admin can change them at any time.</summary>
        public static void Tick()
        {
            if (!_there || Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + LookEvery;
            foreach (Player player in PlayerRegistry.GetPlayers(true))
                if (player != null) SetLimits(player.PlayerInput);
        }

        [HarmonyPatch(typeof(Player), "Server_SpawnCharacter"), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        public static void AfterSpawnOnServer(Player __instance) => SetLimits(__instance.PlayerInput);

        [HarmonyPatch(typeof(PlayerInput), "OnNetworkSpawn"), HarmonyPostfix, HarmonyPriority(Priority.Last)]
        public static void AfterSpawn(PlayerInput __instance) => SetLimits(__instance);

        private static void SetLimits(PlayerInput input)
        {
            if (!_there || input == null) return;
            if (_original == null)
            {
                var manager = UnityEngine.Object.FindFirstObjectByType<PlayerManager>();
                var prefab = manager == null ? null : AccessTools.Field(typeof(PlayerManager), "playerPrefab")?.GetValue(manager) as Player;
                if (prefab == null || !prefab.TryGetComponent(out _original)) return;
            }
            if (!_limitsOf.TryGetValue(input, out UltimateSetting<object>[] limits))
            {
                foreach (PlayerInput gone in _limitsOf.Keys.Where(x => x == null).ToList()) _limitsOf.Remove(gone);
                _limitsOf[input] = limits = _limits.Select(f => new UltimateSetting<object>(() => f.GetValue(input), x => f.SetValue(input, x))).ToArray();
            }
            for (int i = 0; i < limits.Length; i++) limits[i].Change(_limits[i].GetValue(_original));
        }

        // ---------------------------------------------------------------------
        // DASHING
        // ---------------------------------------------------------------------
        /// <summary>Only goalies can dash in the game. That mod lets everybody, and keeps skaters from it with a hook that pauses now.</summary>
        [HarmonyPatch(typeof(PlayerBody), "Dash"), HarmonyPrefix]
        public static bool NobodyDashes() => false;
    }
}
