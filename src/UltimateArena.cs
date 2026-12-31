using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PuckUltimateFrisbeeMod
{
    /// <summary>
    /// A setting that frisbee changes and gives back. The game mode before or after may change the same one, and its end
    /// can come a moment after frisbee's beginning, or its beginning a moment before frisbee's end. So what is not as
    /// frisbee left it is somebody else's: that is noted anew, and it is left alone in the end.
    /// </summary>
    internal sealed class UltimateSetting<T>
    {
        private readonly Func<T> _get;
        private readonly Action<T> _set;
        private bool _changed;
        private T _ours;
        private T _before;

        public UltimateSetting(Func<T> get, Action<T> set)
        {
            _get = get;
            _set = set;
        }

        private bool IsOurs => _changed && EqualityComparer<T>.Default.Equals(_get(), _ours);

        public void Change(T value)
        {
            if (!IsOurs) _before = _get();
            _set(value);
            _ours = _get();
            _changed = true;
        }

        public void GiveBack()
        {
            if (IsOurs) _set(_before);
            _changed = false;
        }

        public void Forget() => _changed = false;
    }

    // =========================================================================
    // THE HOCKEY ARENA, PUT AWAY AND GIVEN BACK
    // =========================================================================
    // Frisbee switches the whole arena off and changes the light, the cameras and the starting positions. What it
    // was like before is noted here, so that the next game mode finds everything as it was.
    // =========================================================================
    public static class UltimateArena
    {
        private sealed class CameraNote
        {
            public readonly UltimateSetting<float> Far;
            public readonly UltimateSetting<bool> Occlusion;
            public readonly float[] LayerDistances;

            public CameraNote(Camera camera)
            {
                Far = new UltimateSetting<float>(() => camera.farClipPlane, x => camera.farClipPlane = x);
                Occlusion = new UltimateSetting<bool>(() => camera.useOcclusionCulling, x => camera.useOcclusionCulling = x);
                LayerDistances = camera.layerCullDistances;
            }
        }

        private struct PositionNote
        {
            public string Name;
            public PlayerRole Role;
            public Vector3 Place;
            public Quaternion Facing;
        }

        private struct SoundNote
        {
            public bool Mute;
            public float Volume;
        }

        /// <summary>
        /// What Competitive Adjustments adds to an arena that it has made larger or smaller: an object that draws parts of
        /// the arena itself, hidden or not, and lamps.
        /// </summary>
        private static readonly string[] _additions = { "CompAdjustProxyDrawer", "CompAdjustRevivedArenaLights" };
        private const float LookEvery = 1f;

        private static readonly List<Renderer> _renderers = new List<Renderer>();
        private static readonly List<Renderer> _hidden = new List<Renderer>();
        private static readonly List<Collider> _colliders = new List<Collider>();
        private static readonly List<Cloth> _cloths = new List<Cloth>();
        private static readonly List<Behaviour> _behaviours = new List<Behaviour>();
        private static readonly List<GameObject> _objects = new List<GameObject>();
        private static readonly Dictionary<Camera, CameraNote> _cameras = new Dictionary<Camera, CameraNote>();
        private static readonly Dictionary<AudioSource, SoundNote> _sounds = new Dictionary<AudioSource, SoundNote>();
        private static readonly Dictionary<PlayerPosition, PositionNote> _positions = new Dictionary<PlayerPosition, PositionNote>();

        private static readonly List<Renderer> _seenRenderers = new List<Renderer>();
        private static readonly List<Collider> _seenColliders = new List<Collider>();
        private static float _nextLook;
        private static Matrix4x4 _levelPlace;

        private static Level _level;
        private static readonly UltimateSetting<Bounds> _bounds = new UltimateSetting<Bounds>(() => _level.Bounds, x => _level.Bounds = x);

        // Of the scene
        private static Scene _lightScene;
        private static readonly UltimateSetting<AmbientMode> _ambientMode = new UltimateSetting<AmbientMode>(() => RenderSettings.ambientMode, x => RenderSettings.ambientMode = x);
        private static readonly UltimateSetting<Color> _ambientLight = new UltimateSetting<Color>(() => RenderSettings.ambientLight, x => RenderSettings.ambientLight = x);
        private static readonly UltimateSetting<bool> _fog = new UltimateSetting<bool>(() => RenderSettings.fog, x => RenderSettings.fog = x);

        // Of the whole game
        private static readonly UltimateSetting<float> _lodBias = new UltimateSetting<float>(() => QualitySettings.lodBias, x => QualitySettings.lodBias = x);

        // ---------------------------------------------------------------------
        // THE STARTING POSITIONS
        // ---------------------------------------------------------------------
        // They are read off the arena the moment it is loaded, in every game mode. Right after that the netcode puts
        // each of them where the server has it. Somebody who joins during a frisbee game would take the goal lines
        // for hockey's positions otherwise.
        public static void Initialize()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            foreach (PlayerPosition position in Object.FindObjectsByType<PlayerPosition>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Note(position);
        }

        public static void Shutdown()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _positions.Clear();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Forget(_positions);
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (PlayerPosition position in root.GetComponentsInChildren<PlayerPosition>(true))
                    Note(position);
        }

        /// <summary>Before frisbee changes one. In the level's own measure, because another mod may resize the level.</summary>
        public static void Note(PlayerPosition position)
        {
            if (position == null || _positions.ContainsKey(position)) return;
            _positions[position] = new PositionNote
            {
                Name = position.Name,
                Role = position.Role,
                Place = position.transform.localPosition,
                Facing = position.transform.localRotation
            };
        }

        /// <summary>LW, C, G and so on, whatever it is called right now.</summary>
        public static string HockeyNameOf(PlayerPosition position)
        {
            Note(position);
            return _positions[position].Name;
        }

        // ---------------------------------------------------------------------
        // SWITCHING OFF
        // ---------------------------------------------------------------------
        /// <summary>In both ways there are: other mods switch the one or the other on again when they are done with something.</summary>
        public static void SwitchOff(Renderer renderer)
        {
            if (renderer == null) return;
            if (renderer.enabled)
            {
                renderer.enabled = false;
                _renderers.Add(renderer);
            }
            if (!renderer.forceRenderingOff)
            {
                renderer.forceRenderingOff = true;
                _hidden.Add(renderer);
            }
        }

        public static void SwitchOff(Collider collider)
        {
            if (collider == null || !collider.enabled) return;
            collider.enabled = false;
            _colliders.Add(collider);
        }

        public static void SwitchOff(Cloth cloth)
        {
            if (cloth == null || !cloth.enabled) return;
            cloth.enabled = false;
            _cloths.Add(cloth);
        }

        public static void SwitchOff(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled) return;
            behaviour.enabled = false;
            _behaviours.Add(behaviour);
        }

        public static void PutAway(GameObject thing)
        {
            if (thing == null || !thing.activeSelf) return;
            thing.SetActive(false);
            _objects.Add(thing);
        }

        /// <summary>
        /// Other mods work on the arena at any time. What they show or add goes again within a second. If they resize the
        /// arena, the starting positions go with it, and are put right again at once.
        /// </summary>
        public static void Tick()
        {
            if (_level == null) return;
            Matrix4x4 place = _level.transform.localToWorldMatrix;
            if (place == _levelPlace && Time.unscaledTime < _nextLook) return;
            _levelPlace = place;
            _nextLook = Time.unscaledTime + LookEvery;

            _level.GetComponentsInChildren(true, _seenRenderers);
            foreach (Renderer x in _seenRenderers) SwitchOff(x);
            _level.GetComponentsInChildren(true, _seenColliders);
            foreach (Collider x in _seenColliders) SwitchOff(x);
            foreach (string name in _additions) PutAway(GameObject.Find(name));
            Level_GrassStadiumSetup_Patch.MoveSpawnPositionsToGoalLines();
        }

        public static void Mute(AudioSource source)
        {
            if (source == null) return;
            if (!_sounds.ContainsKey(source))
            {
                // Every player who spawns brings some along
                if (_sounds.Count > 300) Forget(_sounds);
                _sounds[source] = new SoundNote { Mute = source.mute, Volume = source.volume };
            }
            source.mute = true;
            source.volume = 0f;
        }

        // ---------------------------------------------------------------------
        // CHANGING SETTINGS
        // ---------------------------------------------------------------------
        /// <summary>Before anything in this level is switched off. This is called again and again for the same one.</summary>
        public static void SetBounds(Level level, Bounds bounds)
        {
            _renderers.RemoveAll(x => x == null);
            _hidden.RemoveAll(x => x == null);
            _colliders.RemoveAll(x => x == null);
            _cloths.RemoveAll(x => x == null);
            _behaviours.RemoveAll(x => x == null);
            _objects.RemoveAll(x => x == null);
            if (_level != level)
            {
                _level = level;
                _bounds.Forget();
            }
            _bounds.Change(bounds);
            _nextLook = 0f;
        }

        public static void SetAmbientLight(Color colour)
        {
            NoticeNewScene();
            _ambientMode.Change(AmbientMode.Flat);
            _ambientLight.Change(colour);
        }

        /// <summary>No fog, and everything in full detail for that much further than usual.</summary>
        public static void SeeFar(float lodBias)
        {
            NoticeNewScene();
            _fog.Change(false);
            _lodBias.Change(lodBias);
        }

        /// <summary>One camera: as far as that, whatever is in between, and every layer alike.</summary>
        public static void SeeFar(Camera camera, float distance)
        {
            if (!_cameras.TryGetValue(camera, out CameraNote note))
            {
                if (_cameras.Count > 40) Forget(_cameras);
                _cameras[camera] = note = new CameraNote(camera);
            }
            note.Far.Change(Mathf.Max(camera.farClipPlane, distance));
            note.Occlusion.Change(false);
            camera.layerCullDistances = new float[32];
        }

        /// <summary>The light goes with the scene it was in.</summary>
        private static void NoticeNewScene()
        {
            if (_lightScene == SceneManager.GetActiveScene()) return;
            _lightScene = SceneManager.GetActiveScene();
            _ambientMode.Forget();
            _ambientLight.Forget();
            _fog.Forget();
        }

        // ---------------------------------------------------------------------
        // GIVING IT BACK
        // ---------------------------------------------------------------------
        /// <summary>After the patches are gone: the rink's paint is not drawn as long as they are there.</summary>
        public static void Restore()
        {
            if (_level != null)
            {
                Level_GrassStadiumSetup_Patch.RemoveField(_level);
                _bounds.GiveBack();
            }
            _level = null;

            foreach (Renderer x in _renderers) if (x != null) x.enabled = true;
            foreach (Renderer x in _hidden) if (x != null) x.forceRenderingOff = false;
            foreach (Collider x in _colliders) if (x != null) x.enabled = true;
            foreach (Cloth x in _cloths) if (x != null) x.enabled = true;
            foreach (Behaviour x in _behaviours) if (x != null) x.enabled = true;
            foreach (GameObject x in _objects) if (x != null) x.SetActive(true);
            _renderers.Clear();
            _hidden.Clear();
            _seenRenderers.Clear();
            _seenColliders.Clear();
            _colliders.Clear();
            _cloths.Clear();
            _behaviours.Clear();
            _objects.Clear();

            foreach (KeyValuePair<AudioSource, SoundNote> x in _sounds)
            {
                if (x.Key == null) continue;
                x.Key.mute = x.Value.Mute;
                x.Key.volume = x.Value.Volume;
            }
            _sounds.Clear();

            NoticeNewScene();
            _ambientMode.GiveBack();
            _ambientLight.GiveBack();
            _fog.GiveBack();
            _lodBias.GiveBack();
            foreach (KeyValuePair<Camera, CameraNote> x in _cameras)
            {
                if (x.Key == null) continue;
                x.Value.Far.GiveBack();
                x.Value.Occlusion.GiveBack();
                x.Key.layerCullDistances = x.Value.LayerDistances;
            }
            _cameras.Clear();

            // These stay noted: they are known for as long as the arena is there
            foreach (KeyValuePair<PlayerPosition, PositionNote> x in _positions)
            {
                if (x.Key == null) continue;
                x.Key.Name = x.Value.Name;
                x.Key.Role = x.Value.Role;
                x.Key.transform.localPosition = x.Value.Place;
                x.Key.transform.localRotation = x.Value.Facing;
            }
            RefreshPositionPicker();
        }

        public static void RefreshPositionPicker()
        {
            UIPositionSelect picker = Object.FindFirstObjectByType<UIPositionSelect>();
            if (picker != null) AccessTools.Method(typeof(UIView), "MarkDirty")?.Invoke(picker, null);
        }

        private static void Forget<TKey, TValue>(Dictionary<TKey, TValue> notes) where TKey : Object
        {
            var gone = new List<TKey>();
            foreach (TKey key in notes.Keys) if (key == null) gone.Add(key);
            foreach (TKey key in gone) notes.Remove(key);
        }
    }
}
