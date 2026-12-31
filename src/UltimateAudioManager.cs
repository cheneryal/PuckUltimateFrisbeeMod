using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // REALISTIC OUTDOOR AUDIO ENGINE & MULTI-VARIATION POOLING
    // =========================================================================
    public enum UltimateSoundType : byte
    {
        Throw = 0,          // Generic fallback / dive whoosh
        Catch = 1,
        Block = 2,
        Pickup = 3,
        GroundHit = 4,
        Footstep = 5,
        Bobble = 6,
        ThrowSoft = 7,      // throw_1.wav: low velocity, low frequency whoosh
        ThrowSnap = 8,      // throw_2.wav: snappier, higher pitched whoosh (flick / crisp snap)
        ThrowPower = 9,     // throw_3.wav: powerful whoosh (huck / pull)
        ThrowFloat = 10,    // throw_4.wav: slow drawn-out low frequency whoosh (floaty lob)
        ThrowWobble = 11,   // throw_5.wav: fluttering effect of a wobbly disc thrown
        HighFive = 12,      // highfive.wav / highfive_1..6.wav: crisp two-hand high five clap
        PlayerPat = 13,     // pat.wav / pat_1..6.wav: friendly shoulder/back/head pat
        ButtPat = 14,       // buttpat.wav / buttpat_1..6.wav: cheeky athletic butt slap
        Chains = 15,        // disc golf: from here on see UltimateParkSounds
        TrunkHit = 16,
        StoneHit = 17,
        MetalHit = 18,
        Leaves = 19,
        Splash = 20,
        Gun = 21,
        Bird = 22,
        BlockTip = Block    // Backward-compatible alias
    }

    public static partial class UltimateAudioManager
    {
        public const string SoundMessageName = "ULTIMATE/Sfx";
        private static CustomMessagingManager _registeredSfxCmm = null;

        private static readonly Dictionary<UltimateSoundType, List<AudioClip>> _soundPools =
            new Dictionary<UltimateSoundType, List<AudioClip>>();

        private static readonly Dictionary<UltimateSoundType, List<int>> _shuffleBags =
            new Dictionary<UltimateSoundType, List<int>>();

        private static readonly Dictionary<UltimateSoundType, int> _lastPlayedIndex =
            new Dictionary<UltimateSoundType, int>();

        private struct DecodedWavData
        {
            public string Name;
            public float[] Samples;
            public int FrameCount;
            public int Channels;
            public int SampleRate;
        }

        private struct SoundRemixProfile
        {
            public float PitchMin, PitchMax;
            public float LowShelfFreqMin, LowShelfFreqMax, LowShelfDbMin, LowShelfDbMax;
            public float HighShelfFreqMin, HighShelfFreqMax, HighShelfDbMin, HighShelfDbMax;
            public float FormantFreqMin, FormantFreqMax, FormantQMin, FormantQMax, FormantDbMin, FormantDbMax;
            public float AttackMsMin, AttackMsMax, AttackGainMin, AttackGainMax;
            public float MicroDelayMsMin, MicroDelayMsMax, MicroDelayMixMin, MicroDelayMixMax;
            public float DriveMin, DriveMax;
        }

        private struct BiquadCoeffs
        {
            public float B0, B1, B2, A1, A2;
        }

        public static void Initialize(string pluginFolder)
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer) return;

            foreach (UltimateSoundType type in Enum.GetValues(typeof(UltimateSoundType)))
            {
                // Left over from before the mod was switched off and on again
                if (_soundPools.TryGetValue(type, out var old))
                {
                    foreach (AudioClip clip in old)
                        if (clip != null) UnityEngine.Object.Destroy(clip);
                }
                _soundPools[type] = new List<AudioClip>();
                _shuffleBags[type] = new List<int>();
                _lastPlayedIndex[type] = -1;
            }

            // 1. Build Physical Model Procedural Sound Variations
            BuildProceduralAudioPools();
            BuildParkSounds();

            // 2. Load custom WAV files + generate randomized DSP remix banks
            if (!string.IsNullOrEmpty(pluginFolder))
            {
                LoadMappedThrowWavs(pluginFolder);

                LoadCustomWavVariants(pluginFolder, "catch", UltimateSoundType.Catch);
                LoadCustomWavVariants(pluginFolder, "block", UltimateSoundType.Block);
                LoadCustomWavVariants(pluginFolder, "bobble", UltimateSoundType.Bobble);
                LoadCustomWavVariants(pluginFolder, "pickup", UltimateSoundType.Pickup);
                LoadCustomWavVariants(pluginFolder, "ground", UltimateSoundType.GroundHit);
                LoadCustomWavVariants(pluginFolder, "step", UltimateSoundType.Footstep);
                LoadCustomWavVariants(pluginFolder, "highfive", UltimateSoundType.HighFive);
                LoadCustomWavVariants(pluginFolder, "pat", UltimateSoundType.PlayerPat);
                LoadCustomWavVariants(pluginFolder, "buttpat", UltimateSoundType.ButtPat);
            }
        }

        /// <summary>The end of frisbee, but not of the mod: the sounds stay loaded for the next time.</summary>
        public static void LeaveGame()
        {
            UnregisterNetwork();
            StickAndPositioner_MuteAllStickAudio_Patch.Forget();
        }

        /// <summary>
        /// Selects the exact throw_1..throw_5 sound matching the physical throw quality & velocity.
        /// </summary>
        public static UltimateSoundType SelectThrowSoundType(
            UltimateThrowType throwType,
            float normalizedPower,
            float wobble,
            float launchPitchDeg,
            float snapScore)
        {
            if (wobble >= 0.42f)
            {
                return UltimateSoundType.ThrowWobble;
            }

            if (normalizedPower >= 0.72f)
            {
                return UltimateSoundType.ThrowPower;
            }

            if ((throwType == UltimateThrowType.Forehand && normalizedPower >= 0.28f) ||
                (snapScore >= 0.60f && normalizedPower >= 0.30f))
            {
                return UltimateSoundType.ThrowSnap;
            }

            if (launchPitchDeg >= 13f ||
                (normalizedPower >= 0.28f && normalizedPower < 0.72f && snapScore < 0.48f))
            {
                return UltimateSoundType.ThrowFloat;
            }

            return UltimateSoundType.ThrowSoft;
        }

        private static void LoadMappedThrowWavs(string folder)
        {
            bool loaded1 = LoadSpecificWav(folder, new[] { "throw_1.wav", "throw1.wav" }, UltimateSoundType.ThrowSoft, 6);
            bool loaded2 = LoadSpecificWav(folder, new[] { "throw_2.wav", "throw2.wav" }, UltimateSoundType.ThrowSnap, 6);
            bool loaded3 = LoadSpecificWav(folder, new[] { "throw_3.wav", "throw3.wav" }, UltimateSoundType.ThrowPower, 6);
            bool loaded4 = LoadSpecificWav(folder, new[] { "throw_4.wav", "throw4.wav" }, UltimateSoundType.ThrowFloat, 6);
            bool loaded5 = LoadSpecificWav(folder, new[] { "throw_5.wav", "throw5.wav" }, UltimateSoundType.ThrowWobble, 6);

            // Populate generic Throw pool (used by dive whoosh etc.) with throw.wav or all ThrowSoft/ThrowSnap remixes
            if (!LoadSpecificWav(folder, new[] { "throw.wav" }, UltimateSoundType.Throw, 6))
            {
                if (loaded1 && _soundPools[UltimateSoundType.ThrowSoft].Count > 0)
                {
                    _soundPools[UltimateSoundType.Throw].Clear();
                    _soundPools[UltimateSoundType.Throw].AddRange(_soundPools[UltimateSoundType.ThrowSoft]);
                    ResetShuffleBag(UltimateSoundType.Throw);
                }
                else if (loaded2 && _soundPools[UltimateSoundType.ThrowSnap].Count > 0)
                {
                    _soundPools[UltimateSoundType.Throw].Clear();
                    _soundPools[UltimateSoundType.Throw].AddRange(_soundPools[UltimateSoundType.ThrowSnap]);
                    ResetShuffleBag(UltimateSoundType.Throw);
                }
            }
        }

        private static bool LoadSpecificWav(string folder, string[] candidates, UltimateSoundType targetType, int remixCount)
        {
            try
            {
                foreach (string fileName in candidates)
                {
                    string path = Path.Combine(folder, fileName);
                    if (!File.Exists(path)) continue;

                    if (!TryLoadAndTrimWavData(path, out DecodedWavData wavData)) continue;

                    AudioClip baseClip = CreateClipFromWavData(wavData, wavData.Name);
                    if (baseClip == null) continue;

                    _soundPools[targetType].Clear();
                    _soundPools[targetType].Add(baseClip);
                    AddRemixedClipsToPool(targetType, wavData, remixCount);
                    ResetShuffleBag(targetType);

                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"Loaded mapped SFX [{targetType}]: {fileName} (+{remixCount} remixes)");
                    return true;
                }
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Failed loading mapped WAV for {targetType}: {ex.Message}");
            }
            return false;
        }

        private static void BuildProceduralAudioPools()
        {
            System.Random rng = new System.Random(42);

            for (int v = 0; v < 3; v++)
            {
                float varOffset = (float)(rng.NextDouble() * 0.12 - 0.06);

                // --- A. CATCH ---
                _soundPools[UltimateSoundType.Catch].Add(CreateProceduralClip($"Ult_Catch_v{v}", 0.08f, (t, dur) =>
                {
                    float slapEnv = Mathf.Exp(-t * 85f);
                    float slapFreq = Mathf.Lerp(420f, 85f, Mathf.Clamp01(t / 0.025f));
                    float slapImpact = Mathf.Sin(t * 2f * Mathf.PI * slapFreq) * slapEnv * 0.65f;

                    float ringEnv = Mathf.Exp(-t * 55f);
                    float f1 = 185f * (1f + varOffset);
                    float f2 = 390f * (1f + varOffset * 0.8f);

                    float shellResonance = (
                        Mathf.Sin(t * 2f * Mathf.PI * f1) * 0.40f +
                        Mathf.Sin(t * 2f * Mathf.PI * f2) * 0.22f
                    ) * ringEnv;

                    return Mathf.Clamp((slapImpact + shellResonance) * 1.1f, -1f, 1f);
                }));

                // --- B. THROW VARIANTS (Procedural fallbacks matching throw_1..throw_5) ---
                _soundPools[UltimateSoundType.Throw].Add(CreateProceduralClip($"Ult_Throw_v{v}", 0.18f, (t, dur) =>
                {
                    float snapEnv = Mathf.Exp(-t * 220f);
                    float snapFreq = Mathf.Lerp(980f, 320f, Mathf.Clamp01(t / 0.015f));
                    float snap = Mathf.Sin(t * 2f * Mathf.PI * snapFreq) * snapEnv * 0.28f;

                    float center = 0.035f + varOffset * 0.04f;
                    float dt = (t - center) / 0.045f;
                    float whooshEnv = Mathf.Exp(-dt * dt);
                    float airTone = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(280f, 140f, t / dur));

                    return Mathf.Clamp(snap + airTone * whooshEnv * 0.45f, -1f, 1f);
                }));

                _soundPools[UltimateSoundType.ThrowSoft].Add(CreateProceduralClip($"Ult_ThrowSoft_v{v}", 0.16f, (t, dur) =>
                {
                    float dt = (t - 0.045f) / 0.055f;
                    float env = Mathf.Exp(-dt * dt);
                    return Mathf.Clamp(Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(175f, 95f, t / dur)) * env * 0.45f, -1f, 1f);
                }));

                _soundPools[UltimateSoundType.ThrowSnap].Add(CreateProceduralClip($"Ult_ThrowSnap_v{v}", 0.14f, (t, dur) =>
                {
                    float snap = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(1250f, 420f, Mathf.Clamp01(t / 0.014f))) * Mathf.Exp(-t * 240f) * 0.42f;
                    float dt = (t - 0.028f) / 0.035f;
                    float whoosh = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(420f, 210f, t / dur)) * Mathf.Exp(-dt * dt) * 0.48f;
                    return Mathf.Clamp(snap + whoosh, -1f, 1f);
                }));

                _soundPools[UltimateSoundType.ThrowPower].Add(CreateProceduralClip($"Ult_ThrowPower_v{v}", 0.24f, (t, dur) =>
                {
                    float snap = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(1050f, 260f, Mathf.Clamp01(t / 0.018f))) * Mathf.Exp(-t * 180f) * 0.40f;
                    float dt = (t - 0.055f) / 0.068f;
                    float whoosh = (Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(320f, 115f, t / dur)) * 0.65f +
                                    Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(160f, 70f, t / dur)) * 0.35f) * Mathf.Exp(-dt * dt);
                    return Mathf.Clamp(snap + whoosh * 0.72f, -1f, 1f);
                }));

                _soundPools[UltimateSoundType.ThrowFloat].Add(CreateProceduralClip($"Ult_ThrowFloat_v{v}", 0.30f, (t, dur) =>
                {
                    float dt = (t - 0.11f) / 0.095f;
                    float env = Mathf.Exp(-dt * dt);
                    return Mathf.Clamp(Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(190f, 105f, t / dur)) * env * 0.50f, -1f, 1f);
                }));

                _soundPools[UltimateSoundType.ThrowWobble].Add(CreateProceduralClip($"Ult_ThrowWobble_v{v}", 0.28f, (t, dur) =>
                {
                    float env = Mathf.Exp(-t * 6.5f) * Mathf.Clamp01(t / 0.02f);
                    float flutter = 0.55f + 0.45f * Mathf.Sin(t * 2f * Mathf.PI * (24f + varOffset * 30f));
                    float tone = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(260f, 130f, t / dur)) * 0.65f +
                                 Mathf.Sin(t * 2f * Mathf.PI * 410f) * 0.20f;
                    return Mathf.Clamp(tone * env * flutter * 0.75f, -1f, 1f);
                }));

                // --- C. HARD DEFENSIVE BLOCK ---
                _soundPools[UltimateSoundType.Block].Add(CreateProceduralClip($"Ult_Block_v{v}", 0.075f, (t, dur) =>
                {
                    float env = Mathf.Exp(-t * 90f);
                    float fRim = 680f * (1f + varOffset);
                    float fSecond = 1120f * (1f + varOffset);

                    float impact = Mathf.Sin(t * 2f * Mathf.PI * Mathf.Lerp(450f, 120f, t / dur)) * Mathf.Exp(-t * 110f) * 0.45f;
                    float tone = (Mathf.Sin(t * 2f * Mathf.PI * fRim) * 0.50f +
                                  Mathf.Sin(t * 2f * Mathf.PI * fSecond) * 0.25f) * env;

                    return Mathf.Clamp((impact + tone) * 1.15f, -1f, 1f);
                }));

                // --- D. BOBBLE / GLANCING TIP ---
                _soundPools[UltimateSoundType.Bobble].Add(CreateProceduralClip($"Ult_Bobble_v{v}", 0.06f, (t, dur) =>
                {
                    float env = Mathf.Exp(-t * 80f);
                    float brushFreq = Mathf.Lerp(520f, 260f, t / dur);
                    float brushTone = Mathf.Sin(t * 2f * Mathf.PI * brushFreq) * env * 0.40f;
                    float rimPlink = Mathf.Sin(t * 2f * Mathf.PI * (880f * (1f + varOffset))) * Mathf.Exp(-t * 140f) * 0.25f;

                    return Mathf.Clamp((brushTone + rimPlink) * 0.95f, -1f, 1f);
                }));

                // --- E. GROUND HIT ---
                _soundPools[UltimateSoundType.GroundHit].Add(CreateProceduralClip($"Ult_Ground_v{v}", 0.08f, (t, dur) =>
                {
                    float thudEnv = Mathf.Exp(-t * 60f);
                    float turfThud = Mathf.Sin(t * 2f * Mathf.PI * 65f) * thudEnv * 0.65f;
                    return Mathf.Clamp(turfThud, -1f, 1f);
                }));

                // --- F. TURF FOOTSTEP ---
                _soundPools[UltimateSoundType.Footstep].Add(CreateProceduralClip($"Ult_Step_v{v}", 0.055f, (t, dur) =>
                {
                    float env = Mathf.Exp(-t * 70f);
                    float heelThud = Mathf.Sin(t * 2f * Mathf.PI * 58f) * env * 0.35f;
                    return Mathf.Clamp(heelThud, -1f, 1f);
                }));

                // --- G. PICKUP ---
                _soundPools[UltimateSoundType.Pickup].Add(CreateProceduralClip($"Ult_Pickup_v{v}", 0.05f, (t, dur) =>
                {
                    float env = Mathf.Exp(-t * 65f);
                    float softSnap = Mathf.Sin(t * 2f * Mathf.PI * 210f) * env * 0.25f;
                    return Mathf.Clamp(softSnap, -1f, 1f);
                }));

                // --- H. TWO-HAND HIGH FIVE ---
                System.Random hfRng = new System.Random(1000 + v * 37);
                float hfLp = 0f, hfHp = 0f;
                _soundPools[UltimateSoundType.HighFive].Add(CreateProceduralClip($"Ult_HighFive_v{v}", 0.16f, (t, dur) =>
                {
                    float white = (float)(hfRng.NextDouble() * 2.0 - 1.0);
                    hfLp += 0.36f * (white - hfLp);
                    hfHp += 0.10f * (hfLp - hfHp);
                    float clapNoise = (hfLp - hfHp) * 3.8f;

                    float envMain = Mathf.Exp(-t * 36f);
                    float t2 = Mathf.Max(0f, t - 0.005f);
                    float envFingers = (t >= 0.005f) ? Mathf.Exp(-t2 * 52f) * 0.55f : 0f;

                    float cupFreq = Mathf.Lerp(460f, 195f, Mathf.Clamp01(t / 0.028f)) * (1f + varOffset);
                    float cupPop = Mathf.Sin(t * 2f * Mathf.PI * cupFreq) * Mathf.Exp(-t * 70f) * 0.48f;

                    return Mathf.Clamp((clapNoise * (envMain + envFingers) * 0.85f + cupPop) * 1.15f, -1f, 1f);
                }));

                // --- I. FRIENDLY PLAYER PAT ---
                System.Random patRng = new System.Random(2000 + v * 53);
                float patLp1 = 0f, patLp2 = 0f;
                _soundPools[UltimateSoundType.PlayerPat].Add(CreateProceduralClip($"Ult_PlayerPat_v{v}", 0.11f, (t, dur) =>
                {
                    float white = (float)(patRng.NextDouble() * 2.0 - 1.0);
                    patLp1 += 0.12f * (white - patLp1);
                    patLp2 += 0.12f * (patLp1 - patLp2);
                    float fabricTap = patLp2 * 3.2f * Mathf.Exp(-t * 62f);

                    float thumpFreq = Mathf.Lerp(125f, 62f, Mathf.Clamp01(t / 0.032f)) * (1f + varOffset);
                    float thump = Mathf.Sin(t * 2f * Mathf.PI * thumpFreq) * Mathf.Exp(-t * 48f) * 0.72f;

                    return Mathf.Clamp((fabricTap * 0.55f + thump) * 1.05f, -1f, 1f);
                }));

                // --- J. BUTT PAT ---
                System.Random bpRng = new System.Random(3000 + v * 71);
                float bpLp = 0f, bpHp = 0f;
                _soundPools[UltimateSoundType.ButtPat].Add(CreateProceduralClip($"Ult_ButtPat_v{v}", 0.14f, (t, dur) =>
                {
                    float white = (float)(bpRng.NextDouble() * 2.0 - 1.0);
                    bpLp += 0.46f * (white - bpLp);
                    bpHp += 0.14f * (bpLp - bpHp);
                    float slapSnap = (bpLp - bpHp) * 4.4f * Mathf.Exp(-t * 54f);

                    float bodyFreq = Mathf.Lerp(175f, 76f, Mathf.Clamp01(t / 0.035f)) * (1f + varOffset);
                    float bodyThump = Mathf.Sin(t * 2f * Mathf.PI * bodyFreq) * Mathf.Exp(-t * 40f) * 0.78f;

                    return Mathf.Clamp((slapSnap * 0.78f + bodyThump * 0.90f) * 1.15f, -1f, 1f);
                }));
            }
        }

        public static void EnsureNetworkRegistered()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.CustomMessagingManager == null) return;
            if (_registeredSfxCmm == nm.CustomMessagingManager) return;

            nm.CustomMessagingManager.UnregisterNamedMessageHandler(SoundMessageName);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(SoundMessageName, OnSoundMessageReceived);
            _registeredSfxCmm = nm.CustomMessagingManager;
        }

        public static void UnregisterNetwork()
        {
            if (_registeredSfxCmm != null)
            {
                _registeredSfxCmm.UnregisterNamedMessageHandler(SoundMessageName);
            }
            _registeredSfxCmm = null;
        }

        public static void ServerBroadcastSound(UltimateSoundType type, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            EnsureNetworkRegistered();
            PlayLocal3DSound(type, position, volume, pitch);

            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;
            if (nm.ConnectedClientsIds == null || nm.ConnectedClientsIds.Count == 0) return;

            var writer = new FastBufferWriter(24, Allocator.Temp);
            try
            {
                writer.WriteValueSafe((byte)type);
                writer.WriteValueSafe(position);
                writer.WriteValueSafe(volume);
                writer.WriteValueSafe(pitch);
                nm.CustomMessagingManager.SendNamedMessageToAll(SoundMessageName, writer, NetworkDelivery.Unreliable);
            }
            finally
            {
                writer.Dispose();
            }
        }

        private static void OnSoundMessageReceived(ulong senderId, FastBufferReader reader)
        {
            if (NetworkRoles.IsServer) return;
            try
            {
                reader.ReadValueSafe(out byte rawType);
                reader.ReadValueSafe(out Vector3 pos);
                reader.ReadValueSafe(out float volume);
                reader.ReadValueSafe(out float pitch);
                PlayLocal3DSound((UltimateSoundType)rawType, pos, volume, pitch);
            }
            catch { }
        }

        public static void PlayLocal3DSound(UltimateSoundType type, Vector3 position, float volume = 1f, float pitch = 1f, float range = 45f)
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer) return;
            if (!_soundPools.TryGetValue(type, out var pool) || pool.Count == 0) return;

            AudioClip clip = PickNextClipNoRepeat(type, pool);
            if (clip == null) return;

            GameObject sfxObj = new GameObject($"UltSfx_{type}");
            sfxObj.transform.position = position;

            AudioSource src = sfxObj.AddComponent<AudioSource>();
            src.clip = clip;
            src.spatialBlend = 0.85f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2.0f;
            src.maxDistance = range;
            src.bypassReverbZones = true;
            src.reverbZoneMix = 0f;

            // Keep runtime pitch jitter subtle since pre-baked remixes already vary pitch + EQ + formants
            float pitchJitter = UnityEngine.Random.Range(0.97f, 1.03f);
            float volJitter = UnityEngine.Random.Range(0.94f, 1.05f);

            src.volume = Mathf.Clamp01(volume * volJitter);
            src.pitch = Mathf.Clamp(pitch * pitchJitter, 0.6f, 1.8f);

            src.Play();
            UnityEngine.Object.Destroy(sfxObj, (clip.length / Mathf.Max(0.5f, src.pitch)) + 0.08f);
        }

        private static void ResetShuffleBag(UltimateSoundType type)
        {
            if (_shuffleBags.TryGetValue(type, out var bag))
            {
                bag.Clear();
            }
            _lastPlayedIndex[type] = -1;
        }

        private static AudioClip PickNextClipNoRepeat(UltimateSoundType type, List<AudioClip> pool)
        {
            int count = pool.Count;
            if (count == 0) return null;
            if (count == 1) return pool[0];

            if (!_shuffleBags.TryGetValue(type, out var bag))
            {
                bag = new List<int>(count);
                _shuffleBags[type] = bag;
            }

            if (bag.Count == 0)
            {
                for (int i = 0; i < count; i++) bag.Add(i);

                // Fisher-Yates shuffle
                for (int i = count - 1; i > 0; i--)
                {
                    int swapIdx = UnityEngine.Random.Range(0, i + 1);
                    int tmp = bag[i];
                    bag[i] = bag[swapIdx];
                    bag[swapIdx] = tmp;
                }

                // Prevent immediate back-to-back repeat across bag refills
                if (_lastPlayedIndex.TryGetValue(type, out int lastIdx) && bag[bag.Count - 1] == lastIdx)
                {
                    int swapWith = UnityEngine.Random.Range(0, bag.Count - 1);
                    int tmp = bag[bag.Count - 1];
                    bag[bag.Count - 1] = bag[swapWith];
                    bag[swapWith] = tmp;
                }
            }

            int pickedIndex = bag[bag.Count - 1];
            bag.RemoveAt(bag.Count - 1);
            if (pickedIndex < 0 || pickedIndex >= count)
            {
                pickedIndex = UnityEngine.Random.Range(0, count);
            }

            _lastPlayedIndex[type] = pickedIndex;
            return pool[pickedIndex];
        }

        private static AudioClip CreateProceduralClip(string name, float durationSec, Func<float, float, float> generator)
        {
            int sampleRate = 44100;
            int sampleCount = Mathf.Max(1, Mathf.RoundToInt(durationSec * sampleRate));
            float[] samples = new float[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                float t = (float)i / sampleRate;
                samples[i] = generator(t, durationSec);
            }

            AudioClip clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static void LoadCustomWavVariants(string folder, string baseName, UltimateSoundType type)
        {
            try
            {
                List<string> candidateFiles = new List<string>();

                string single = Path.Combine(folder, $"{baseName}.wav");
                if (File.Exists(single)) candidateFiles.Add(single);

                for (int i = 1; i <= 6; i++)
                {
                    string variantA = Path.Combine(folder, $"{baseName}_{i}.wav");
                    string variantB = Path.Combine(folder, $"{baseName}{i}.wav");
                    if (File.Exists(variantA)) candidateFiles.Add(variantA);
                    else if (File.Exists(variantB)) candidateFiles.Add(variantB);
                }

                if (candidateFiles.Count == 0) return;

                // Adaptive remix count per source file so every pool has rich variety without wasting RAM
                int remixesPerFile = candidateFiles.Count == 1 ? 6 :
                                     candidateFiles.Count == 2 ? 4 :
                                     candidateFiles.Count <= 4 ? 3 : 2;

                _soundPools[type].Clear();

                foreach (string path in candidateFiles)
                {
                    if (!TryLoadAndTrimWavData(path, out DecodedWavData wavData)) continue;

                    AudioClip baseClip = CreateClipFromWavData(wavData, wavData.Name);
                    if (baseClip == null) continue;

                    _soundPools[type].Add(baseClip);
                    AddRemixedClipsToPool(type, wavData, remixesPerFile);
                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"Loaded trimmed SFX [{type}]: {Path.GetFileName(path)} (+{remixesPerFile} remixes)");
                }

                ResetShuffleBag(type);
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Failed loading custom WAVs for {baseName}: {ex.Message}");
            }
        }

        // =====================================================================
        // LOAD-TIME PCM REMIX ENGINE (EQ + Formant + Transient + Micro-Comb)
        // =====================================================================
        private static SoundRemixProfile GetRemixProfile(UltimateSoundType type)
        {
            switch (type)
            {
                case UltimateSoundType.ThrowSoft:
                case UltimateSoundType.ThrowFloat:
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.93f, PitchMax = 1.07f,
                        LowShelfFreqMin = 170f, LowShelfFreqMax = 340f, LowShelfDbMin = -3.0f, LowShelfDbMax = 3.5f,
                        HighShelfFreqMin = 1500f, HighShelfFreqMax = 3400f, HighShelfDbMin = -4.5f, HighShelfDbMax = 3.0f,
                        FormantFreqMin = 220f, FormantFreqMax = 760f, FormantQMin = 1.0f, FormantQMax = 1.8f, FormantDbMin = -3.5f, FormantDbMax = 3.5f,
                        AttackMsMin = 16f, AttackMsMax = 35f, AttackGainMin = 0.85f, AttackGainMax = 1.18f,
                        MicroDelayMsMin = 1.4f, MicroDelayMsMax = 5.0f, MicroDelayMixMin = 0.04f, MicroDelayMixMax = 0.13f,
                        DriveMin = 1.00f, DriveMax = 1.16f
                    };

                case UltimateSoundType.ThrowSnap:
                case UltimateSoundType.ThrowPower:
                case UltimateSoundType.Throw:
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.92f, PitchMax = 1.09f,
                        LowShelfFreqMin = 150f, LowShelfFreqMax = 320f, LowShelfDbMin = -3.5f, LowShelfDbMax = 3.5f,
                        HighShelfFreqMin = 2200f, HighShelfFreqMax = 5000f, HighShelfDbMin = -4.0f, HighShelfDbMax = 4.0f,
                        FormantFreqMin = 380f, FormantFreqMax = 1600f, FormantQMin = 1.1f, FormantQMax = 2.0f, FormantDbMin = -4.0f, FormantDbMax = 4.0f,
                        AttackMsMin = 10f, AttackMsMax = 24f, AttackGainMin = 0.85f, AttackGainMax = 1.25f,
                        MicroDelayMsMin = 1.2f, MicroDelayMsMax = 4.5f, MicroDelayMixMin = 0.05f, MicroDelayMixMax = 0.14f,
                        DriveMin = 1.00f, DriveMax = 1.28f
                    };

                case UltimateSoundType.ThrowWobble:
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.91f, PitchMax = 1.10f,
                        LowShelfFreqMin = 180f, LowShelfFreqMax = 350f, LowShelfDbMin = -3.0f, LowShelfDbMax = 3.0f,
                        HighShelfFreqMin = 1800f, HighShelfFreqMax = 4200f, HighShelfDbMin = -4.0f, HighShelfDbMax = 4.0f,
                        FormantFreqMin = 300f, FormantFreqMax = 1200f, FormantQMin = 1.2f, FormantQMax = 2.2f, FormantDbMin = -4.0f, FormantDbMax = 4.0f,
                        AttackMsMin = 14f, AttackMsMax = 30f, AttackGainMin = 0.88f, AttackGainMax = 1.18f,
                        MicroDelayMsMin = 1.5f, MicroDelayMsMax = 5.5f, MicroDelayMixMin = 0.06f, MicroDelayMixMax = 0.15f,
                        DriveMin = 1.00f, DriveMax = 1.20f
                    };

                case UltimateSoundType.GroundHit:
                case UltimateSoundType.Footstep:
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.88f, PitchMax = 1.12f,
                        LowShelfFreqMin = 90f, LowShelfFreqMax = 220f, LowShelfDbMin = -4.0f, LowShelfDbMax = 4.5f,
                        HighShelfFreqMin = 1200f, HighShelfFreqMax = 3400f, HighShelfDbMin = -5.0f, HighShelfDbMax = 3.5f,
                        FormantFreqMin = 150f, FormantFreqMax = 900f, FormantQMin = 1.0f, FormantQMax = 2.0f, FormantDbMin = -4.0f, FormantDbMax = 4.0f,
                        AttackMsMin = 6f, AttackMsMax = 18f, AttackGainMin = 0.80f, AttackGainMax = 1.22f,
                        MicroDelayMsMin = 1.0f, MicroDelayMsMax = 4.0f, MicroDelayMixMin = 0.04f, MicroDelayMixMax = 0.12f,
                        DriveMin = 1.00f, DriveMax = 1.22f
                    };

                case UltimateSoundType.HighFive:
                case UltimateSoundType.PlayerPat:
                case UltimateSoundType.ButtPat:
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.90f, PitchMax = 1.11f,
                        LowShelfFreqMin = 140f, LowShelfFreqMax = 320f, LowShelfDbMin = -4.0f, LowShelfDbMax = 4.0f,
                        HighShelfFreqMin = 1800f, HighShelfFreqMax = 4800f, HighShelfDbMin = -4.5f, HighShelfDbMax = 4.5f,
                        FormantFreqMin = 400f, FormantFreqMax = 2400f, FormantQMin = 1.2f, FormantQMax = 2.2f, FormantDbMin = -4.5f, FormantDbMax = 4.5f,
                        AttackMsMin = 5f, AttackMsMax = 14f, AttackGainMin = 0.82f, AttackGainMax = 1.25f,
                        MicroDelayMsMin = 0.9f, MicroDelayMsMax = 4.2f, MicroDelayMixMin = 0.06f, MicroDelayMixMax = 0.16f,
                        DriveMin = 1.00f, DriveMax = 1.30f
                    };

                default: // Catch, Block, Bobble, Pickup
                    return new SoundRemixProfile
                    {
                        PitchMin = 0.91f, PitchMax = 1.10f,
                        LowShelfFreqMin = 160f, LowShelfFreqMax = 360f, LowShelfDbMin = -4.0f, LowShelfDbMax = 4.0f,
                        HighShelfFreqMin = 2000f, HighShelfFreqMax = 5200f, HighShelfDbMin = -4.5f, HighShelfDbMax = 4.5f,
                        FormantFreqMin = 450f, FormantFreqMax = 2600f, FormantQMin = 1.2f, FormantQMax = 2.4f, FormantDbMin = -4.5f, FormantDbMax = 4.5f,
                        AttackMsMin = 5f, AttackMsMax = 16f, AttackGainMin = 0.80f, AttackGainMax = 1.26f,
                        MicroDelayMsMin = 0.8f, MicroDelayMsMax = 3.8f, MicroDelayMixMin = 0.05f, MicroDelayMixMax = 0.16f,
                        DriveMin = 1.00f, DriveMax = 1.32f
                    };
            }
        }

        private static void AddRemixedClipsToPool(UltimateSoundType type, DecodedWavData source, int remixCount)
        {
            if (remixCount <= 0 || source.Samples == null || source.FrameCount < 16) return;

            SoundRemixProfile profile = GetRemixProfile(type);
            int seed = unchecked(Environment.TickCount ^ (source.Name.GetHashCode() * 397) ^ ((int)type * 919));
            System.Random rng = new System.Random(seed);

            // Shuffle pitch strata so pitch & brightness vary independently across variants
            int[] pitchOrder = new int[remixCount];
            for (int i = 0; i < remixCount; i++) pitchOrder[i] = i;
            for (int i = remixCount - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int tmp = pitchOrder[i];
                pitchOrder[i] = pitchOrder[j];
                pitchOrder[j] = tmp;
            }

            float sourceRms = ComputeRms(source.Samples);

            for (int i = 0; i < remixCount; i++)
            {
                float pitchStratum = (pitchOrder[i] + (float)rng.NextDouble()) / remixCount;
                float brightStratum = (i + (float)rng.NextDouble()) / remixCount;

                AudioClip remix = CreateRemixedClip(
                    source,
                    sourceRms,
                    profile,
                    rng,
                    pitchStratum,
                    brightStratum,
                    $"{source.Name}_rmx{i + 1}");

                if (remix != null)
                {
                    _soundPools[type].Add(remix);
                }
            }
        }

        private static float NextRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }

        private static AudioClip CreateRemixedClip(
            DecodedWavData source,
            float sourceRms,
            SoundRemixProfile profile,
            System.Random rng,
            float pitchStratum01,
            float brightStratum01,
            string clipName)
        {
            int channels = Mathf.Max(1, source.Channels);
            int sampleRate = Mathf.Max(8000, source.SampleRate);

            // 1. Resample for baked pitch/speed variation
            float pitchRate = Mathf.Lerp(profile.PitchMin, profile.PitchMax, Mathf.Clamp01(pitchStratum01));
            int outFrames = Mathf.Max(16, Mathf.RoundToInt(source.FrameCount / pitchRate));
            float[] buffer = new float[outFrames * channels];

            for (int f = 0; f < outFrames; f++)
            {
                float srcPos = f * pitchRate;
                int idx0 = (int)srcPos;
                int idx1 = idx0 + 1;
                float frac = srcPos - idx0;

                if (idx0 >= source.FrameCount) idx0 = source.FrameCount - 1;
                if (idx1 >= source.FrameCount) idx1 = source.FrameCount - 1;

                int baseOut = f * channels;
                int base0 = idx0 * channels;
                int base1 = idx1 * channels;

                for (int ch = 0; ch < channels; ch++)
                {
                    float s0 = source.Samples[base0 + ch];
                    float s1 = source.Samples[base1 + ch];
                    buffer[baseOut + ch] = s0 + (s1 - s0) * frac;
                }
            }

            // 2. Transient attack shaping
            float attackSec = NextRange(rng, profile.AttackMsMin, profile.AttackMsMax) * 0.001f;
            float attackGain = NextRange(rng, profile.AttackGainMin, profile.AttackGainMax);
            int attackFrames = Mathf.Min(outFrames, Mathf.RoundToInt(attackSec * sampleRate));
            if (attackFrames > 1)
            {
                for (int f = 0; f < attackFrames; f++)
                {
                    float t = (float)f / attackFrames;
                    float g = Mathf.Lerp(attackGain, 1f, t * t);
                    int baseIdx = f * channels;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        buffer[baseIdx + ch] *= g;
                    }
                }
            }

            // 3. 3-band EQ coloration (Low-Shelf + Peaking Formant + High-Shelf)
            float lowFreq = NextRange(rng, profile.LowShelfFreqMin, profile.LowShelfFreqMax);
            float lowDb = Mathf.Lerp(profile.LowShelfDbMax, profile.LowShelfDbMin, brightStratum01) * 0.65f +
                          NextRange(rng, profile.LowShelfDbMin, profile.LowShelfDbMax) * 0.35f;

            float highFreq = NextRange(rng, profile.HighShelfFreqMin, profile.HighShelfFreqMax);
            float highDb = Mathf.Lerp(profile.HighShelfDbMin, profile.HighShelfDbMax, brightStratum01);

            float formantFreq = NextRange(rng, profile.FormantFreqMin, profile.FormantFreqMax);
            float formantQ = NextRange(rng, profile.FormantQMin, profile.FormantQMax);
            float formantDb = NextRange(rng, profile.FormantDbMin, profile.FormantDbMax);

            ApplyBiquadInPlace(buffer, outFrames, channels, MakeLowShelf(sampleRate, lowFreq, lowDb));
            ApplyBiquadInPlace(buffer, outFrames, channels, MakePeakingEq(sampleRate, formantFreq, formantQ, formantDb));
            ApplyBiquadInPlace(buffer, outFrames, channels, MakeHighShelf(sampleRate, highFreq, highDb));

            // 4. Subtle micro-reflection / comb coloration (hand cupping / outdoor reflection angle)
            float delayMs = NextRange(rng, profile.MicroDelayMsMin, profile.MicroDelayMsMax);
            int delayFrames = Mathf.RoundToInt(delayMs * 0.001f * sampleRate);
            if (delayFrames >= 1 && delayFrames < outFrames - 4)
            {
                float delayMix = NextRange(rng, profile.MicroDelayMixMin, profile.MicroDelayMixMax);
                if (rng.NextDouble() < 0.5) delayMix = -delayMix;

                float[] wet = new float[buffer.Length];
                Array.Copy(buffer, wet, buffer.Length);

                for (int f = delayFrames; f < outFrames; f++)
                {
                    int cur = f * channels;
                    int prev = (f - delayFrames) * channels;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        wet[cur + ch] += buffer[prev + ch] * delayMix;
                    }
                }
                buffer = wet;
            }

            // 5. Optional subtle warm soft-clip saturation
            float drive = NextRange(rng, profile.DriveMin, profile.DriveMax);
            if (drive > 1.02f)
            {
                float norm = 1f / (float)Math.Tanh(drive);
                for (int i = 0; i < buffer.Length; i++)
                {
                    buffer[i] = (float)Math.Tanh(buffer[i] * drive) * norm;
                }
            }

            // 6. Match perceived loudness to original clip while avoiding clipping
            float remixRms = ComputeRms(buffer);
            if (sourceRms > 1e-5f && remixRms > 1e-5f)
            {
                float rmsScale = Mathf.Clamp(sourceRms / remixRms, 0.72f, 1.38f);
                float maxAbs = 0f;
                for (int i = 0; i < buffer.Length; i++)
                {
                    float v = buffer[i] * rmsScale;
                    buffer[i] = v;
                    float a = Mathf.Abs(v);
                    if (a > maxAbs) maxAbs = a;
                }

                if (maxAbs > 0.96f)
                {
                    float peakScale = 0.96f / maxAbs;
                    for (int i = 0; i < buffer.Length; i++)
                    {
                        buffer[i] *= peakScale;
                    }
                }
            }

            // 7. Click-free micro fade-in (0.5 ms) and fade-out (3 ms)
            int fadeInFrames = Mathf.Min(outFrames / 4, Mathf.Max(1, Mathf.RoundToInt(0.0005f * sampleRate)));
            for (int f = 0; f < fadeInFrames; f++)
            {
                float g = (float)f / fadeInFrames;
                int baseIdx = f * channels;
                for (int ch = 0; ch < channels; ch++) buffer[baseIdx + ch] *= g;
            }

            int fadeOutFrames = Mathf.Min(outFrames / 3, Mathf.Max(1, Mathf.RoundToInt(0.003f * sampleRate)));
            for (int f = 0; f < fadeOutFrames; f++)
            {
                float g = 1f - ((float)f / fadeOutFrames);
                int baseIdx = (outFrames - fadeOutFrames + f) * channels;
                for (int ch = 0; ch < channels; ch++) buffer[baseIdx + ch] *= g;
            }

            AudioClip clip = AudioClip.Create(clipName, outFrames, channels, sampleRate, false);
            clip.SetData(buffer, 0);
            return clip;
        }

        private static float ComputeRms(float[] samples)
        {
            if (samples == null || samples.Length == 0) return 0f;
            double sumSq = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                double s = samples[i];
                sumSq += s * s;
            }
            return (float)Math.Sqrt(sumSq / samples.Length);
        }

        private static BiquadCoeffs MakePeakingEq(int sampleRate, float freqHz, float q, float gainDb)
        {
            float f0 = Mathf.Clamp(freqHz, 40f, sampleRate * 0.42f);
            float A = Mathf.Pow(10f, gainDb / 40f);
            float w0 = 2f * Mathf.PI * f0 / sampleRate;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.3f, q));

            float b0 = 1f + alpha * A;
            float b1 = -2f * cosW0;
            float b2 = 1f - alpha * A;
            float a0 = 1f + alpha / A;
            float a1 = -2f * cosW0;
            float a2 = 1f - alpha / A;

            return new BiquadCoeffs { B0 = b0 / a0, B1 = b1 / a0, B2 = b2 / a0, A1 = a1 / a0, A2 = a2 / a0 };
        }

        private static BiquadCoeffs MakeLowShelf(int sampleRate, float freqHz, float gainDb)
        {
            float f0 = Mathf.Clamp(freqHz, 40f, sampleRate * 0.42f);
            float A = Mathf.Pow(10f, gainDb / 40f);
            float w0 = 2f * Mathf.PI * f0 / sampleRate;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) * 0.70710678f;
            float twoSqrtAAlpha = 2f * Mathf.Sqrt(A) * alpha;

            float b0 = A * ((A + 1f) - (A - 1f) * cosW0 + twoSqrtAAlpha);
            float b1 = 2f * A * ((A - 1f) - (A + 1f) * cosW0);
            float b2 = A * ((A + 1f) - (A - 1f) * cosW0 - twoSqrtAAlpha);
            float a0 = (A + 1f) + (A - 1f) * cosW0 + twoSqrtAAlpha;
            float a1 = -2f * ((A - 1f) + (A + 1f) * cosW0);
            float a2 = (A + 1f) + (A - 1f) * cosW0 - twoSqrtAAlpha;

            return new BiquadCoeffs { B0 = b0 / a0, B1 = b1 / a0, B2 = b2 / a0, A1 = a1 / a0, A2 = a2 / a0 };
        }

        private static BiquadCoeffs MakeHighShelf(int sampleRate, float freqHz, float gainDb)
        {
            float f0 = Mathf.Clamp(freqHz, 40f, sampleRate * 0.42f);
            float A = Mathf.Pow(10f, gainDb / 40f);
            float w0 = 2f * Mathf.PI * f0 / sampleRate;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) * 0.70710678f;
            float twoSqrtAAlpha = 2f * Mathf.Sqrt(A) * alpha;

            float b0 = A * ((A + 1f) + (A - 1f) * cosW0 + twoSqrtAAlpha);
            float b1 = -2f * A * ((A - 1f) + (A + 1f) * cosW0);
            float b2 = A * ((A + 1f) + (A - 1f) * cosW0 - twoSqrtAAlpha);
            float a0 = (A + 1f) - (A - 1f) * cosW0 + twoSqrtAAlpha;
            float a1 = 2f * ((A - 1f) - (A + 1f) * cosW0);
            float a2 = (A + 1f) - (A - 1f) * cosW0 - twoSqrtAAlpha;

            return new BiquadCoeffs { B0 = b0 / a0, B1 = b1 / a0, B2 = b2 / a0, A1 = a1 / a0, A2 = a2 / a0 };
        }

        private static void ApplyBiquadInPlace(float[] buffer, int frameCount, int channels, BiquadCoeffs c)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                float z1 = 0f;
                float z2 = 0f;
                for (int f = 0; f < frameCount; f++)
                {
                    int idx = f * channels + ch;
                    float x = buffer[idx];
                    float y = c.B0 * x + z1;
                    z1 = c.B1 * x - c.A1 * y + z2;
                    z2 = c.B2 * x - c.A2 * y;
                    buffer[idx] = y;
                }
            }
        }

        private static AudioClip CreateClipFromWavData(DecodedWavData wav, string name)
        {
            if (wav.Samples == null || wav.FrameCount <= 0) return null;
            AudioClip clip = AudioClip.Create(name, wav.FrameCount, wav.Channels, wav.SampleRate, false);
            clip.SetData(wav.Samples, 0);
            return clip;
        }

        private static bool TryLoadAndTrimWavData(string filePath, out DecodedWavData result)
        {
            result = default(DecodedWavData);
            byte[] bytes = File.ReadAllBytes(filePath);
            if (bytes.Length < 44) return false;

            int audioFormat = BitConverter.ToInt16(bytes, 20);
            int channels = Mathf.Max(1, (int)BitConverter.ToInt16(bytes, 22));
            int sampleRate = BitConverter.ToInt32(bytes, 24);
            int bitsPerSample = BitConverter.ToInt16(bytes, 34);
            int bytesPerSample = bitsPerSample / 8;
            if (bytesPerSample <= 0) return false;

            int pos = 12;
            while (pos < bytes.Length - 8)
            {
                string chunkId = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
                int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
                if (chunkSize < 0) return false;

                if (chunkId == "data")
                {
                    pos += 8;
                    int availableBytes = Mathf.Min(chunkSize, bytes.Length - pos);
                    int totalRawSamples = availableBytes / bytesPerSample;
                    int frameCount = totalRawSamples / channels;
                    if (frameCount <= 0) return false;

                    float[] rawData = new float[frameCount * channels];

                    for (int i = 0; i < rawData.Length; i++)
                    {
                        int offset = pos + i * bytesPerSample;
                        if (offset + bytesPerSample > bytes.Length) break;

                        if (bitsPerSample == 16 && audioFormat == 1)
                        {
                            rawData[i] = BitConverter.ToInt16(bytes, offset) / 32768f;
                        }
                        else if (bitsPerSample == 8 && audioFormat == 1)
                        {
                            rawData[i] = (bytes[offset] - 128) / 128f;
                        }
                        else if (bitsPerSample == 24 && audioFormat == 1)
                        {
                            int s24 = bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16);
                            if ((s24 & 0x800000) != 0) s24 |= unchecked((int)0xFF000000);
                            rawData[i] = s24 / 8388608f;
                        }
                        else if (bitsPerSample == 32 && audioFormat == 3)
                        {
                            rawData[i] = Mathf.Clamp(BitConverter.ToSingle(bytes, offset), -1f, 1f);
                        }
                    }

                    int firstAudibleFrame = 0;
                    for (int frame = 0; frame < frameCount; frame++)
                    {
                        bool hitAudio = false;
                        for (int ch = 0; ch < channels; ch++)
                        {
                            if (Mathf.Abs(rawData[frame * channels + ch]) > 0.015f)
                            {
                                hitAudio = true;
                                break;
                            }
                        }
                        if (hitAudio)
                        {
                            firstAudibleFrame = Mathf.Max(0, frame - 44);
                            break;
                        }
                    }

                    int trimmedFrameCount = frameCount - firstAudibleFrame;
                    if (trimmedFrameCount <= 0) return false;

                    float[] trimmedData = new float[trimmedFrameCount * channels];
                    Array.Copy(rawData, firstAudibleFrame * channels, trimmedData, 0, trimmedData.Length);

                    result = new DecodedWavData
                    {
                        Name = Path.GetFileNameWithoutExtension(filePath),
                        Samples = trimmedData,
                        FrameCount = trimmedFrameCount,
                        Channels = channels,
                        SampleRate = sampleRate
                    };
                    return true;
                }

                pos += 8 + chunkSize + (chunkSize & 1);
            }

            return false;
        }
    }

    [HarmonyPatch]
    public static class StickAndPositioner_MuteAllStickAudio_Patch
    {
        private static readonly FieldInfo _iceHitAudioField = AccessTools.Field(typeof(StickPositioner), "iceHitAudioSource");
        private static readonly FieldInfo _iceDragAudioField = AccessTools.Field(typeof(StickPositioner), "iceDragAudioSource");
        private static readonly FieldInfo _windAudioField = AccessTools.Field(typeof(StickPositioner), "windAudioSource");
        private static readonly FieldInfo _syncAudioSourceField = AccessTools.Field(typeof(SynchronizedAudio), "audioSource");

        private static readonly HashSet<SynchronizedAudio> _mutedStickAudios = new HashSet<SynchronizedAudio>();

        public static void RegisterAndMuteExternalAudio(SynchronizedAudio syncAudio)
        {
            if (syncAudio == null) return;
            _mutedStickAudios.Add(syncAudio);

            AudioSource src = _syncAudioSourceField?.GetValue(syncAudio) as AudioSource ?? syncAudio.GetComponent<AudioSource>();
            if (src != null)
            {
                UltimateArena.Mute(src);
                src.Stop();
            }
        }

        internal static void Forget() => _mutedStickAudios.Clear();

        internal static bool ShouldMuteAudio(SynchronizedAudio syncAudio)
        {
            if (syncAudio == null) return false;
            if (_mutedStickAudios.Contains(syncAudio)) return true;

            string objName = syncAudio.gameObject.name.ToLowerInvariant();
            if (objName.Contains("icehit") || objName.Contains("icedrag") ||
                objName.Contains("ice hit") || objName.Contains("ice drag") ||
                objName.Contains("stickhit") || objName.Contains("stickdrag"))
            {
                RegisterAndMuteExternalAudio(syncAudio);
                return true;
            }

            var sp = syncAudio.GetComponentInParent<StickPositioner>();
            if (sp != null)
            {
                var wind = _windAudioField?.GetValue(sp) as SynchronizedAudio;
                if (syncAudio != wind)
                {
                    RegisterAndMuteExternalAudio(syncAudio);
                    return true;
                }
            }

            if (syncAudio.GetComponentInParent<Stick>() != null)
            {
                RegisterAndMuteExternalAudio(syncAudio);
                return true;
            }

            return false;
        }

        [HarmonyPatch(typeof(StickPositioner), "Awake")]
        [HarmonyPostfix]
        public static void StickPositionerAwakePostfix(StickPositioner __instance)
        {
            RegisterAndMuteExternalAudio(_iceHitAudioField?.GetValue(__instance) as SynchronizedAudio);
            RegisterAndMuteExternalAudio(_iceDragAudioField?.GetValue(__instance) as SynchronizedAudio);
        }

        [HarmonyPatch(typeof(StickPositioner), "OnNetworkPostSpawn")]
        [HarmonyPostfix]
        public static void StickPositionerPostSpawnPostfix(StickPositioner __instance)
        {
            RegisterAndMuteExternalAudio(_iceHitAudioField?.GetValue(__instance) as SynchronizedAudio);
            RegisterAndMuteExternalAudio(_iceDragAudioField?.GetValue(__instance) as SynchronizedAudio);
        }

        [HarmonyPatch(typeof(StickPositioner), "UpdateAudio")]
        [HarmonyPostfix]
        public static void UpdateAudioPostfix(StickPositioner __instance)
        {
            var hitAudio = _iceHitAudioField?.GetValue(__instance) as SynchronizedAudio;
            var dragAudio = _iceDragAudioField?.GetValue(__instance) as SynchronizedAudio;

            RegisterAndMuteExternalAudio(hitAudio);
            RegisterAndMuteExternalAudio(dragAudio);

            if (NetworkRoles.IsServer && dragAudio != null)
            {
                dragAudio.Server_SetVolume(0f);
            }
        }

        [HarmonyPatch(typeof(StickPositioner), "Land", new Type[] { typeof(GameObject) })]
        [HarmonyPrefix]
        public static bool OnGroundedPrefix(StickPositioner __instance)
        {
            __instance.IsGrounded = true;
            return false;
        }

        [HarmonyPatch(typeof(SynchronizedAudio), "Server_Play")]
        [HarmonyPrefix]
        public static bool PreventStickServerPlay(SynchronizedAudio __instance) => !ShouldMuteAudio(__instance);

        [HarmonyPatch(typeof(SynchronizedAudio), "Server_PlayRpc")]
        [HarmonyPrefix]
        public static bool PreventStickClientPlayRpc(SynchronizedAudio __instance) => !ShouldMuteAudio(__instance);

        [HarmonyPatch(typeof(SynchronizedAudio), "Server_SetVolume")]
        [HarmonyPrefix]
        public static void ForceZeroStickVolumeServer(SynchronizedAudio __instance, ref float volume)
        {
            if (ShouldMuteAudio(__instance)) volume = 0f;
        }
    }

    [HarmonyPatch]
    public static class SynchronizedAudio_ForceZeroClientVolume_Patch
    {
        private static MethodBase _target;
        private static int _levelParamIndex = -1;

        public static bool Prepare()
        {
            _target = null;
            _levelParamIndex = -1;

            var methods = AccessTools.GetDeclaredMethods(typeof(SynchronizedAudio));

            // Prefer a volume-related method taking AudioLevel (avoiding pitch callbacks)
            MethodInfo fallbackNonPitch = null;
            int fallbackIdx = -1;

            foreach (var m in methods)
            {
                var ps = m.GetParameters();
                int lastAudioLevelIdx = -1;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(AudioLevel))
                        lastAudioLevelIdx = i; // picks `newLevel` in (AudioLevel oldLevel, AudioLevel newLevel)
                }

                if (lastAudioLevelIdx < 0) continue;

                string lower = m.Name.ToLowerInvariant();
                if (m.Name == "SetVolumeLevel")
                {
                    _target = m;
                    _levelParamIndex = lastAudioLevelIdx;
                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"Bound client stick volume mute to SynchronizedAudio.{m.Name} (AudioLevel arg #{_levelParamIndex})");
                    return true;
                }

                if (!lower.Contains("pitch") && fallbackNonPitch == null)
                {
                    fallbackNonPitch = m;
                    fallbackIdx = lastAudioLevelIdx;
                }
            }

            if (fallbackNonPitch != null)
            {
                _target = fallbackNonPitch;
                _levelParamIndex = fallbackIdx;
                UltimateFrisbeePlugin.ModLogger.Info(
                    $"Bound client stick volume mute (fallback) to SynchronizedAudio.{fallbackNonPitch.Name} (AudioLevel arg #{_levelParamIndex})");
                return true;
            }

            var names = string.Join(", ", methods.ConvertAll(m =>
                $"{m.Name}({string.Join(", ", Array.ConvertAll(m.GetParameters(), p => $"{p.ParameterType.Name} {p.Name}"))})"));
            UltimateFrisbeePlugin.ModLogger.Info(
                $"No AudioLevel volume method found on SynchronizedAudio; skipping client volume patch. Available: {names}");
            return false;
        }

        public static MethodBase TargetMethod() => _target;

        [HarmonyPrefix]
        public static void Prefix(SynchronizedAudio __instance, object[] __args)
        {
            if (!StickAndPositioner_MuteAllStickAudio_Patch.ShouldMuteAudio(__instance))
                return;

            if (_levelParamIndex >= 0 && _levelParamIndex < __args.Length && __args[_levelParamIndex] is AudioLevel level)
            {
                level.Value = 0f;
                level.From = 0f;
                __args[_levelParamIndex] = level;
            }
        }
    }
    // =========================================================================
    // SERVER-AUTHORITATIVE HIGH-FIVE, PLAYER PAT & BUTT PAT DETECTOR (C# 7.3)
    // =========================================================================
    public class UltimateSocialGestureManager : MonoBehaviour
    {
        private static UltimateSocialGestureManager _instance;

        private struct PairKey : IEquatable<PairKey>
        {
            public readonly ulong A;
            public readonly ulong B;

            public PairKey(ulong a, ulong b)
            {
                A = a;
                B = b;
            }

            public bool Equals(PairKey other) => A == other.A && B == other.B;
            public override bool Equals(object obj) => obj is PairKey other && Equals(other);
            public override int GetHashCode() => unchecked((A.GetHashCode() * 397) ^ B.GetHashCode());
        }

        private class CachedBodyBones
        {
            public Transform Hips;
            public Transform Head;
            public bool Searched;
        }

        private readonly Dictionary<ulong, Vector3> _prevHandPos = new Dictionary<ulong, Vector3>();
        private readonly Dictionary<ulong, Vector3> _prevBodyPos = new Dictionary<ulong, Vector3>();
        private readonly Dictionary<PairKey, float> _pairCooldowns = new Dictionary<PairKey, float>();
        private readonly Dictionary<PlayerBody, CachedBodyBones> _boneCache = new Dictionary<PlayerBody, CachedBodyBones>();

        // Tunable detection radii & velocity thresholds
        private const float HighFiveDistance = 0.40f;
        private const float HighFiveMinHandHeightAboveFeet = 1.15f;
        private const float HighFiveMinClosingSpeed = 0.70f;
        private const float HighFiveMinSingleHandSpeed = 1.15f;
        private const float HighFiveCooldown = 0.65f;

        private const float PatCooldown = 0.42f;
        private const float ButtPatMinRelSpeed = 1.00f;
        private const float BodyPatMinRelSpeed = 1.20f;

        public static void EnsureRunner()
        {
            if (_instance != null) return;

            GameObject obj = new GameObject("UltimateSocialGestureManager");
            UnityEngine.Object.DontDestroyOnLoad(obj);
            _instance = obj.AddComponent<UltimateSocialGestureManager>();
        }

        public static void Dispose()
        {
            if (_instance != null)
            {
                UnityEngine.Object.DestroyImmediate(_instance.gameObject);
                _instance = null;
            }
        }

        private void FixedUpdate()
        {
            if (!NetworkRoles.IsServer) return;

            var players = PlayerRegistry.GetPlayers(true);
            if (players == null || players.Count < 2)
            {
                return;
            }

            float dt = Mathf.Max(0.0001f, Time.fixedDeltaTime);
            float now = Time.time;

            int count = players.Count;
            Vector3[] handPositions = new Vector3[count];
            Vector3[] handVelocities = new Vector3[count];
            Vector3[] bodyPositions = new Vector3[count];
            Vector3[] bodyVelocities = new Vector3[count];
            bool[] valid = new bool[count];
            bool[] holdingDisc = new bool[count];

            // 1. Sample every spawned player's hand & body kinematics
            for (int i = 0; i < count; i++)
            {
                Player p = players[i];
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null || p.Stick == null)
                    continue;

                ulong id = p.OwnerClientId;
                Vector3 handPos = UltimateRulesManager.GetHandWorldPosition(p.Stick, out _, out _);
                Vector3 bodyPos = p.PlayerBody.transform.position;

                Vector3 handVel = Vector3.zero;
                if (_prevHandPos.TryGetValue(id, out Vector3 prevH))
                {
                    Vector3 delta = handPos - prevH;
                    // Ignore teleport/respawn spikes
                    if (delta.sqrMagnitude < 4.0f)
                    {
                        handVel = delta / dt;
                    }
                }
                _prevHandPos[id] = handPos;

                Vector3 bodyVel = Vector3.zero;
                if (_prevBodyPos.TryGetValue(id, out Vector3 prevB))
                {
                    Vector3 delta = bodyPos - prevB;
                    if (delta.sqrMagnitude < 4.0f)
                    {
                        bodyVel = delta / dt;
                    }
                }
                _prevBodyPos[id] = bodyPos;

                handPositions[i] = handPos;
                handVelocities[i] = handVel;
                bodyPositions[i] = bodyPos;
                bodyVelocities[i] = bodyVel;
                valid[i] = true;
                holdingDisc[i] = UltimateNetworkSync.IsPlayerHoldingAnyDisc(id);
            }

            // 2. Check all player pairs
            for (int i = 0; i < count; i++)
            {
                if (!valid[i]) continue;
                Player pA = players[i];
                ulong idA = pA.OwnerClientId;

                for (int j = i + 1; j < count; j++)
                {
                    if (!valid[j]) continue;
                    Player pB = players[j];
                    ulong idB = pB.OwnerClientId;

                    // Quick broad-phase distance cull (hands can't interact if players are > 3.6m apart)
                    if ((bodyPositions[i] - bodyPositions[j]).sqrMagnitude > 13.0f)
                        continue;

                    // --- A. TWO-HAND HIGH FIVE ---
                    if (!holdingDisc[i] && !holdingDisc[j] &&
                        TryTriggerHighFive(
                            idA, handPositions[i], handVelocities[i], bodyPositions[i],
                            idB, handPositions[j], handVelocities[j], bodyPositions[j],
                            now))
                    {
                        continue;
                    }

                    // --- B. DIRECTIONAL BUTT PAT / PLAYER PAT (A -> B) ---
                    if (!holdingDisc[i])
                    {
                        TryTriggerBodyOrButtPat(
                            idA, handPositions[i], handVelocities[i],
                            pB, bodyPositions[j], bodyVelocities[j],
                            now);
                    }

                    // --- C. DIRECTIONAL BUTT PAT / PLAYER PAT (B -> A) ---
                    if (!holdingDisc[j])
                    {
                        TryTriggerBodyOrButtPat(
                            idB, handPositions[j], handVelocities[j],
                            pA, bodyPositions[i], bodyVelocities[i],
                            now);
                    }
                }
            }
        }

        private bool IsOnCooldown(ulong a, ulong b, float now)
        {
            return _pairCooldowns.TryGetValue(new PairKey(a, b), out float readyAt) && now < readyAt;
        }

        private void SetCooldown(ulong a, ulong b, float readyAt)
        {
            _pairCooldowns[new PairKey(a, b)] = readyAt;
        }

        private bool TryTriggerHighFive(
            ulong idA, Vector3 handA, Vector3 velA, Vector3 bodyA,
            ulong idB, Vector3 handB, Vector3 velB, Vector3 bodyB,
            float now)
        {
            if (IsOnCooldown(idA, idB, now) || IsOnCooldown(idB, idA, now))
                return false;

            Vector3 diff = handB - handA;
            float dist = diff.magnitude;
            if (dist > HighFiveDistance)
                return false;

            // Both hands must be raised above chest/shoulder height (avoids accidental slaps while running past)
            if ((handA.y - bodyA.y) < HighFiveMinHandHeightAboveFeet ||
                (handB.y - bodyB.y) < HighFiveMinHandHeightAboveFeet)
                return false;

            Vector3 dirAtoB = dist > 0.001f ? (diff / dist) : Vector3.forward;
            float closingSpeed = Vector3.Dot(velA - velB, dirAtoB);
            float maxHandSpeed = Mathf.Max(velA.magnitude, velB.magnitude);

            if (closingSpeed < HighFiveMinClosingSpeed && maxHandSpeed < HighFiveMinSingleHandSpeed)
                return false;

            float impact = Mathf.Clamp01(Mathf.Max(closingSpeed, maxHandSpeed * 0.65f) / 4.5f);
            float volume = Mathf.Lerp(0.58f, 1.00f, impact);
            float pitch = Mathf.Lerp(0.95f, 1.12f, impact);

            Vector3 midpoint = (handA + handB) * 0.5f;
            UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.HighFive, midpoint, volume, pitch);

            // Put both directions on cooldown so the same clap doesn't also fire a shoulder pat
            SetCooldown(idA, idB, now + HighFiveCooldown);
            SetCooldown(idB, idA, now + HighFiveCooldown);
            return true;
        }

        private void TryTriggerBodyOrButtPat(
            ulong strikerId, Vector3 strikerHandPos, Vector3 strikerHandVel,
            Player target, Vector3 targetBodyPos, Vector3 targetBodyVel,
            float now)
        {
            ulong targetId = target.OwnerClientId;
            if (IsOnCooldown(strikerId, targetId, now))
                return;

            PlayerBody targetBody = target.PlayerBody;
            GetTargetAnatomicalAnchors(targetBody, targetBodyPos, out Vector3 hipsPos, out Vector3 headPos);

            // Target horizontal facing frame
            Vector3 targetForward = Vector3.ProjectOnPlane(targetBody.transform.forward, Vector3.up);
            if (targetForward.sqrMagnitude < 0.001f) targetForward = Vector3.forward;
            targetForward.Normalize();
            Vector3 targetRight = Vector3.Cross(Vector3.up, targetForward).normalized;

            Vector3 relHandVel = strikerHandVel - targetBodyVel;
            float relSpeed = relHandVel.magnitude;

            // --- 1. CHECK BUTT PAT ZONE (Behind hips, glute height) ---
            Vector3 fromHips = strikerHandPos - hipsPos;
            float localZ = Vector3.Dot(fromHips, targetForward); // Negative = behind player
            float localX = Vector3.Dot(fromHips, targetRight);
            float localY = fromHips.y;

            bool inButtZone = (localZ >= -0.50f && localZ <= -0.04f) &&
                              (Mathf.Abs(localX) <= 0.34f) &&
                              (localY >= -0.32f && localY <= 0.16f);

            if (inButtZone && relSpeed >= ButtPatMinRelSpeed)
            {
                Vector3 toHips = (hipsPos - strikerHandPos);
                float inwardDot = toHips.sqrMagnitude > 0.0001f
                    ? Vector3.Dot(relHandVel / relSpeed, toHips.normalized)
                    : 1f;

                if (inwardDot >= 0.18f)
                {
                    float strength = Mathf.Clamp01((relSpeed - ButtPatMinRelSpeed) / 3.8f);
                    float vol = Mathf.Lerp(0.62f, 1.00f, strength);
                    float pitch = Mathf.Lerp(0.94f, 1.12f, strength);

                    UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.ButtPat, strikerHandPos, vol, pitch);
                    SetCooldown(strikerId, targetId, now + PatCooldown);
                    return;
                }
            }

            // --- 2. CHECK FRIENDLY PLAYER PAT ZONE (Upper back, shoulders, chest, or head) ---
            float minPatY = hipsPos.y + 0.18f;
            float maxPatY = headPos.y + 0.24f;
            if (strikerHandPos.y < minPatY || strikerHandPos.y > maxPatY)
                return;

            Vector2 horizOffset = new Vector2(strikerHandPos.x - hipsPos.x, strikerHandPos.z - hipsPos.z);
            if (horizOffset.magnitude > 0.46f)
                return;

            if (relSpeed < BodyPatMinRelSpeed)
                return;

            Vector3 torsoCenter = new Vector3(hipsPos.x, Mathf.Clamp(strikerHandPos.y, minPatY, headPos.y), hipsPos.z);
            Vector3 toTorso = torsoCenter - strikerHandPos;
            float torsoDot = toTorso.sqrMagnitude > 0.0001f
                ? Vector3.Dot(relHandVel / relSpeed, toTorso.normalized)
                : 1f;

            if (torsoDot < 0.22f)
                return;

            bool isHeadPat = strikerHandPos.y >= (headPos.y - 0.14f);
            float patStrength = Mathf.Clamp01((relSpeed - BodyPatMinRelSpeed) / 3.5f);
            float patVol = Mathf.Lerp(0.45f, 0.85f, patStrength);
            float patPitch = (isHeadPat ? 1.10f : 0.94f) + patStrength * 0.08f;

            UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.PlayerPat, strikerHandPos, patVol, patPitch);
            SetCooldown(strikerId, targetId, now + PatCooldown);
        }

        private void GetTargetAnatomicalAnchors(PlayerBody body, Vector3 bodyPos, out Vector3 hipsPos, out Vector3 headPos)
        {
            if (!_boneCache.TryGetValue(body, out CachedBodyBones cached))
            {
                cached = new CachedBodyBones();
                _boneCache[body] = cached;
            }

            if (!cached.Searched)
            {
                cached.Hips = FindChildByName(body.transform, "mixamorig:Hips");
                cached.Head = FindChildByName(body.transform, "mixamorig:Head");
                cached.Searched = true;
            }

            bool isCrouching = body.IsSliding;

            if (cached.Hips != null)
                hipsPos = cached.Hips.position;
            else
                hipsPos = bodyPos + Vector3.up * (isCrouching ? 0.68f : 1.00f);

            if (cached.Head != null)
                headPos = cached.Head.position;
            else
                headPos = bodyPos + Vector3.up * (isCrouching ? 1.35f : 1.88f);
        }

        private static Transform FindChildByName(Transform parent, string targetName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.name == targetName) return child;
                Transform found = FindChildByName(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }

    // Auto-starts the server social gesture detector on both Listen & Dedicated Headless Servers
    [HarmonyPatch(typeof(Stick), "OnNetworkPostSpawn")]
    public static class Stick_SocialGesturesBootstrap_Patch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (NetworkRoles.IsServer)
            {
                UltimateSocialGestureManager.EnsureRunner();
            }
        }
    }
}