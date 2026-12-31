using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // WHAT THE PARK LOOKS LIKE (clients only)
    // =========================================================================
    // Shapes and textures are worked out on worker threads and handed to Unity a few at a time, so neither
    // joining a server nor running through the woods makes the game stutter. The park is cut into tiles. Near
    // the camera a tile shows every branch, further away a simple version, and grass and ferns only grow close by.
    // =========================================================================
    public sealed class UltimateParkView : MonoBehaviour
    {
        public static UltimateParkView Instance { get; private set; }

        /// <summary>True while tiles around the camera are still being put together.</summary>
        public bool Busy => _open > 0 || !_ready.IsEmpty;

        private const int TilesX = 12, TilesZ = 12;
        private const int CoverX = 24, CoverZ = 24;
        private static readonly float TileX = UltimateParkTerrain.CellsX * UltimateParkTerrain.Cell / TilesX;
        private static readonly float TileZ = UltimateParkTerrain.CellsZ * UltimateParkTerrain.Cell / TilesZ;
        private static readonly float CoverSizeX = UltimateParkTerrain.CellsX * UltimateParkTerrain.Cell / CoverX;
        private static readonly float CoverSizeZ = UltimateParkTerrain.CellsZ * UltimateParkTerrain.Cell / CoverZ;

        private float _near = 40f, _middle = 128f, _cover = 42f;    // where the full trees, the simpler ones and the grass end
        private float _startedAt;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            if (!ParkMaterials.Ensure())
            {
                UltimateFrisbeePlugin.ModLogger.Warning("No material to draw the park with; it stays invisible.");
                enabled = false;
                return;
            }

            // Weaker graphics cards get the simple versions a little earlier
            int memory = SystemInfo.graphicsMemorySize;
            float reach = memory > 0 && memory < 2600 ? 0.6f : memory > 0 && memory < 4200 ? 0.8f : 1f;
            _near *= reach;
            _middle *= reach;
            _cover *= reach;

            _startedAt = Time.realtimeSinceStartup;
            StartWorkers();
            SortIntoTiles();

            ParkMaterials.PaintGround(this);
            Later(() => { ParkPlants.EnsureShapes(); return null; });
            for (int cz = 0; cz < ParkGround.ChunksZ; cz++)
            {
                for (int cx = 0; cx < ParkGround.ChunksX; cx++)
                {
                    int x = cx, z = cz;
                    Later(() =>
                    {
                        ParkPack pack = ParkPack.From(ParkGround.BuildChunk(x, z));
                        return () => Show("UltimatePark_Ground", pack, ParkMaterials.Ground, transform, false);
                    });
                }
            }
            Later(() =>
            {
                ParkPack pack = ParkPack.From(ParkGround.BuildOuterLand());
                return () => Show("UltimatePark_OuterLand", pack, ParkMaterials.Ground, transform, false);
            });
            Later(() =>
            {
                var sea = new ParkMesh();
                ParkGround.BuildSea(sea, Color.white);
                ParkPack pack = ParkPack.From(sea);
                return () => Show("UltimatePark_Sea", pack, new[] { ParkMaterials.Sea }, transform, false);
            });
            for (int i = 0; i < _tiles.Length; i++) RequestTile(i, 2, false);
            BuildLakes();
            BuildPieces();
            for (int i = 0; i < _tiles.Length; i++) RequestTile(i, 1, false);
        }

        private void OnDestroy()
        {
            _stopped = true;
            lock (_gate) Monitor.PulseAll(_gate);
            for (int i = 0; i < _meshes.Count; i++) if (_meshes[i] != null) Destroy(_meshes[i]);
            _meshes.Clear();
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------------
        // WORKERS
        // ---------------------------------------------------------------------
        private readonly object _gate = new object();
        private readonly Queue<Func<Action>> _urgent = new Queue<Func<Action>>();
        private readonly Queue<Func<Action>> _queued = new Queue<Func<Action>>();
        private readonly ConcurrentQueue<Action> _ready = new ConcurrentQueue<Action>();
        private readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();
        private volatile bool _stopped;
        private int _open;

        private void StartWorkers()
        {
            int count = Mathf.Clamp(SystemInfo.processorCount - 2, 1, 3);
            for (int i = 0; i < count; i++)
            {
                var thread = new Thread(Work) { IsBackground = true, Name = "Ultimate park " + i, Priority = System.Threading.ThreadPriority.BelowNormal };
                thread.Start();
            }
        }

        /// <summary>Runs a job on a worker. What it returns runs on the main thread afterwards.</summary>
        internal void Later(Func<Action> job, bool urgent = false)
        {
            Interlocked.Increment(ref _open);
            lock (_gate)
            {
                (urgent ? _urgent : _queued).Enqueue(job);
                Monitor.Pulse(_gate);
            }
        }

        private void Work()
        {
            while (!_stopped)
            {
                Func<Action> job;
                lock (_gate)
                {
                    while (!_stopped && _urgent.Count == 0 && _queued.Count == 0) Monitor.Wait(_gate);
                    if (_stopped) return;
                    job = _urgent.Count > 0 ? _urgent.Dequeue() : _queued.Dequeue();
                }
                Action done = null;
                try
                {
                    done = job();
                }
                catch (Exception ex)
                {
                    done = () => UltimateFrisbeePlugin.ModLogger.Error($"Park worker: {ex}");
                }
                if (done != null) _ready.Enqueue(done);
                Interlocked.Decrement(ref _open);
            }
        }

        // ---------------------------------------------------------------------
        // MESHES
        // ---------------------------------------------------------------------
        private readonly List<Mesh> _meshes = new List<Mesh>();

        private GameObject Show(string name, ParkPack pack, Material[] palette, Transform parent, bool shadows)
        {
            if (this == null || pack.IsEmpty) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Mesh mesh = pack.Upload(name);
            _meshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            var materials = new Material[pack.Materials.Length];
            for (int i = 0; i < materials.Length; i++) materials[i] = palette[pack.Materials[i]];
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        private void Discard(ref GameObject go)
        {
            if (go == null) return;
            Mesh mesh = go.GetComponent<MeshFilter>().sharedMesh;
            _meshes.Remove(mesh);
            Destroy(mesh);
            Destroy(go);
            go = null;
        }

        // ---------------------------------------------------------------------
        // TILES: trees and everything that stands around
        // ---------------------------------------------------------------------
        private sealed class Tile
        {
            public readonly List<int> Trees = new List<int>();
            public readonly List<int> Props = new List<int>();
            public float X, Z;
            public readonly GameObject[] Lods = new GameObject[3];
            public readonly bool[] Asked = new bool[3];
            public int Shown = -1;
        }

        private readonly Tile[] _tiles = new Tile[TilesX * TilesZ];

        private static int TileOf(Vector3 p)
        {
            int x = Mathf.Clamp((int)((p.x - UltimateParkTerrain.MinX) / TileX), 0, TilesX - 1);
            int z = Mathf.Clamp((int)((p.z - UltimateParkTerrain.MinZ) / TileZ), 0, TilesZ - 1);
            return z * TilesX + x;
        }

        private void SortIntoTiles()
        {
            for (int i = 0; i < _tiles.Length; i++)
                _tiles[i] = new Tile { X = UltimateParkTerrain.MinX + (i % TilesX + 0.5f) * TileX, Z = UltimateParkTerrain.MinZ + (i / TilesX + 0.5f) * TileZ };
            for (int i = 0; i < UltimateParkLayout.Trees.Length; i++) _tiles[TileOf(UltimateParkLayout.Trees[i].Pos)].Trees.Add(i);
            for (int i = 0; i < UltimateParkLayout.Props.Length; i++) _tiles[TileOf(UltimateParkLayout.Props[i].Pos)].Props.Add(i);
        }

        private void RequestTile(int index, int lod, bool urgent)
        {
            Tile tile = _tiles[index];
            if (tile.Asked[lod] || tile.Trees.Count + tile.Props.Count == 0) return;
            tile.Asked[lod] = true;
            Later(() =>
            {
                ParkPack pack = BuildTile(tile, lod);
                return () =>
                {
                    if (this == null || !tile.Asked[lod]) return;
                    tile.Lods[lod] = Show("UltimatePark_Tile" + lod, pack, ParkMaterials.Things, transform, lod < 2);
                    if (tile.Lods[lod] != null) tile.Lods[lod].SetActive(false);
                    tile.Shown = -1;
                };
            }, urgent);
        }

        private static ParkPack BuildTile(Tile tile, int lod)
        {
            ParkMesh solid = new ParkMesh(), metal = new ParkMesh(), leaves = new ParkMesh(), glow = new ParkMesh();
            for (int i = 0; i < tile.Trees.Count; i++)
            {
                ParkTree t = UltimateParkLayout.Trees[tile.Trees[i]];
                solid.Stamp(ParkPlants.Tree(t.Kind, t.Variant, lod), t.Pos, t.Yaw, t.Scale, t.Scale);
            }
            for (int i = 0; i < tile.Props.Count; i++) DrawProp(UltimateParkLayout.Props[tile.Props[i]], lod, solid, metal, leaves, glow);
            return ParkPack.From(solid, metal, leaves, glow);
        }

        private static void DrawProp(ParkProp p, int lod, ParkMesh solid, ParkMesh metal, ParkMesh leaves, ParkMesh glow)
        {
            if (lod == 2 && p.Kind != ParkPropKind.Rock && p.Kind != ParkPropKind.Seawall) return;
            Quaternion turn = ParkMesh.Yaw(p.Yaw);
            switch (p.Kind)
            {
                case ParkPropKind.Rock:
                    if (lod == 0 || p.Size > (lod == 1 ? 0.45f : 1.2f)) ParkPlants.Rock(solid, p.Pos, p.Size, p.Seed, lod == 0);
                    return;
                case ParkPropKind.Stump:
                    ParkPlants.Stump(solid, p.Pos, p.Size, UltimateParkLayout.StumpHeight(p), p.Seed);
                    return;
                case ParkPropKind.Log:
                case ParkPropKind.Driftwood:
                {
                    Vector3 half = turn * Vector3.forward * (UltimateParkLayout.LogLength(p) * 0.5f), a = p.Pos - half, b = p.Pos + half;
                    a.y = UltimateParkTerrain.HeightAt(a.x, a.z) + p.Size * 0.8f;
                    b.y = UltimateParkTerrain.HeightAt(b.x, b.z) + p.Size * 0.7f;
                    ParkPlants.Log(solid, a, b, p.Size, p.Seed, p.Kind == ParkPropKind.Driftwood);
                    return;
                }
                case ParkPropKind.Bush:
                    ParkPlants.Bush(solid, p.Pos, p.Size, p.Seed, lod == 0);
                    return;
                case ParkPropKind.Reeds:
                    ParkPlants.Reeds(solid, leaves, p.Pos, p.Size, p.Seed);
                    return;
            }

            solid.At(p.Pos, turn, p.Kind >= ParkPropKind.RowBoat ? p.Size : 1f);
            glow.At(p.Pos, turn);
            switch (p.Kind)
            {
                case ParkPropKind.LilyPad: ParkProps.LilyPad(solid, p.Size, p.Seed); break;
                case ParkPropKind.Step: ParkProps.Step(solid, p.Size, p.Seed, lod); break;
                case ParkPropKind.Bench: ParkProps.Bench(solid, lod); break;
                case ParkPropKind.Bin: ParkProps.Bin(solid, lod); break;
                case ParkPropKind.PicnicTable: ParkProps.PicnicTable(solid, lod); break;
                case ParkPropKind.Lamp: ParkProps.Lamp(solid, glow, lod); break;
                case ParkPropKind.Fence: ParkProps.Fence(solid, p.Rise, p.Seed, lod); break;
                case ParkPropKind.Seawall: ParkProps.Seawall(solid, p.Rise, p.Seed, lod); break;
                case ParkPropKind.Curb: ParkProps.Curb(solid, p.Size, p.Seed, lod); break;
                case ParkPropKind.RowBoat: ParkProps.RowBoat(solid, new Color(0.18f, 0.44f, 0.58f), lod); break;
                case ParkPropKind.Goose: ParkProps.Goose(solid, false, false); break;
                case ParkPropKind.GooseGrazing: ParkProps.Goose(solid, true, false); break;
                case ParkPropKind.GooseSwimming: ParkProps.Goose(solid, false, true); break;
                case ParkPropKind.Heron: ParkProps.Heron(solid); break;
                case ParkPropKind.Lion: ParkProps.Lion(solid, lod); break;
                case ParkPropKind.BeaverLodge: ParkProps.BeaverLodge(solid, lod); break;
                case ParkPropKind.FirePit: ParkProps.FirePit(solid, lod); break;
            }
            solid.Reset();
            glow.Reset();
        }

        private void UpdateTiles(Vector3 eye)
        {
            float above = Mathf.Max(0f, eye.y - 25f), near = _near * _detail, middle = _middle * _detail;
            for (int i = 0; i < _tiles.Length; i++)
            {
                Tile t = _tiles[i];
                float dx = Mathf.Max(0f, Mathf.Abs(eye.x - t.X) - TileX * 0.5f), dz = Mathf.Max(0f, Mathf.Abs(eye.z - t.Z) - TileZ * 0.5f);
                float d = Mathf.Sqrt(dx * dx + dz * dz + above * above);
                int want = d < near + (t.Shown == 0 ? 4f : 0f) ? 0 : d < middle + (t.Shown == 1 ? 6f : 0f) ? 1 : 2;
                if (want == 0 && !t.Asked[0]) RequestTile(i, 0, true);

                int show = want;
                while (show < 2 && t.Lods[show] == null) show++;
                if (t.Lods[show] == null) for (show = 2; show > 0 && t.Lods[show] == null; show--) { }
                if (show != t.Shown)
                {
                    for (int l = 0; l < 3; l++)
                        if (t.Lods[l] != null && t.Lods[l].activeSelf != (l == show)) t.Lods[l].SetActive(l == show);
                    t.Shown = show;
                }
                if (d > _near + 70f && t.Lods[0] != null)
                {
                    Discard(ref t.Lods[0]);
                    t.Asked[0] = false;
                }
            }
        }

        // ---------------------------------------------------------------------
        // GRASS, FERNS AND FLOWERS NEAR THE CAMERA
        // ---------------------------------------------------------------------
        private readonly GameObject[] _coverShown = new GameObject[CoverX * CoverZ];
        private readonly bool[] _coverAsked = new bool[CoverX * CoverZ];

        private void UpdateCover(Vector3 eye)
        {
            float above = Mathf.Max(0f, eye.y - 14f), cover = _cover * _detail;
            for (int i = 0; i < _coverAsked.Length; i++)
            {
                float x = UltimateParkTerrain.MinX + (i % CoverX + 0.5f) * CoverSizeX, z = UltimateParkTerrain.MinZ + (i / CoverX + 0.5f) * CoverSizeZ;
                float dx = Mathf.Max(0f, Mathf.Abs(eye.x - x) - CoverSizeX * 0.5f), dz = Mathf.Max(0f, Mathf.Abs(eye.z - z) - CoverSizeZ * 0.5f);
                float d = Mathf.Sqrt(dx * dx + dz * dz + above * above);
                if (d < cover)
                {
                    if (_coverAsked[i]) continue;
                    _coverAsked[i] = true;
                    int cell = i;
                    Later(() =>
                    {
                        ParkPack pack = BuildCover(cell % CoverX, cell / CoverX);
                        return () =>
                        {
                            if (this != null && _coverAsked[cell]) _coverShown[cell] = Show("UltimatePark_Cover", pack, ParkMaterials.Things, transform, false);
                        };
                    }, true);
                }
                else if (_coverAsked[i] && d > cover + 9f)
                {
                    _coverAsked[i] = false;
                    Discard(ref _coverShown[i]);
                }
            }
        }

        private static ParkPack BuildCover(int cx, int cz)
        {
            ParkMesh solid = new ParkMesh(), leaves = new ParkMesh();
            const float step = 0.72f;
            float x0 = UltimateParkTerrain.MinX + cx * CoverSizeX, z0 = UltimateParkTerrain.MinZ + cz * CoverSizeZ;
            int nx = Mathf.RoundToInt(CoverSizeX / step), nz = Mathf.RoundToInt(CoverSizeZ / step);
            Color rough = new Color(0.25f, 0.48f, 0.15f), meadow = new Color(0.38f, 0.53f, 0.18f), shade = new Color(0.24f, 0.42f, 0.16f);
            for (int j = 0; j < nz; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    int gx = cx * nx + i, gz = cz * nz + j;
                    float luck = UltimateParkTerrain.Hash(gx, gz, 700);
                    float x = x0 + (i + UltimateParkTerrain.Hash(gx, gz, 701)) * CoverSizeX / nx, z = z0 + (j + UltimateParkTerrain.Hash(gx, gz, 702)) * CoverSizeZ / nz;
                    if (UltimateParkTerrain.StadiumDistance(x, z) < 4.1f || x > 204f) continue;
                    if (UltimateParkTerrain.FairwayDistance(x, z) < 0.25f || UltimateParkTerrain.GreenDistance(x, z) < 0.25f) continue;
                    if (UltimateParkTerrain.PathDistance(x, z) < 0.15f || UltimateParkTerrain.TeeDistance(x, z) < 0.2f || UltimateParkTerrain.PavedDistance(x, z) < 0.15f) continue;
                    if (NearWater(x, z)) continue;

                    var at = new Vector3(x, UltimateParkTerrain.HeightAt(x, z) - 0.02f, z);
                    int seed = gz * 997 + gx;
                    float size = UltimateParkTerrain.Hash(gx, gz, 703);
                    if (UltimateParkTerrain.Forest(x, z) > 0.5f)
                    {
                        if (luck < 0.10f) ParkPlants.Fern(leaves, at, 0.42f + size * 0.42f, seed);
                        else if (luck < 0.21f) ParkPlants.GrassTuft(leaves, at, 0.24f + size * 0.2f, seed, shade);
                        else if (luck < 0.219f) ParkPlants.Mushrooms(solid, at, seed);
                        else if (luck < 0.25f)
                        {
                            float a = size * 6.283f, len = 0.25f + UltimateParkTerrain.Hash(gx, gz, 704) * 0.5f;
                            var d = new Vector3(Mathf.Cos(a) * len, 0.03f, Mathf.Sin(a) * len);
                            solid.Tube(at - d + Vector3.up * 0.05f, at + d + Vector3.up * 0.05f, 0.022f, 0.012f, 4, new Color(0.37f, 0.27f, 0.19f));
                        }
                        else if (luck < 0.26f) ParkPlants.Rock(solid, at, 0.10f + size * 0.12f, seed, false);
                        continue;
                    }
                    bool tall = ParkGround.MeadowDistance(x, z) < 0f;
                    if (luck < (tall ? 0.80f : 0.50f)) ParkPlants.GrassTuft(leaves, at, (tall ? 0.36f : 0.19f) + size * (tall ? 0.30f : 0.13f), seed, tall ? meadow : rough);
                    else if (luck > (tall ? 0.94f : 0.978f)) ParkPlants.Flower(leaves, at, 0.24f + size * 0.2f, seed);
                    else if (luck > 0.972f) ParkPlants.Rock(solid, at, 0.07f + size * 0.10f, seed, false);
                }
            }
            return ParkPack.From(solid, null, leaves, null);
        }

        private static bool NearWater(float x, float z)
        {
            for (int i = 0; i < UltimateParkTerrain.Basins.Length; i++)
            {
                UltimateParkTerrain.Basin b = UltimateParkTerrain.Basins[i];
                if (Mathf.Abs(x - b.Center.x) > b.Radius.x + 10f || Mathf.Abs(z - b.Center.y) > b.Radius.y + 10f) continue;
                if (UltimateParkTerrain.ShoreDistance(i, x, z) < 2.1f) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // LANDMARKS AND SIGNS
        // ---------------------------------------------------------------------
        private sealed class Piece
        {
            public Vector3 Pos;
            public float Range0, Range1, Range2;
            public Transform Holder;
            public readonly GameObject[] Lods = new GameObject[3];
            public Action<Transform> Write;     // puts the lettering on, the first time someone comes close
            public GameObject Letters;
            public int Shown = -1;
        }

        private readonly List<Piece> _pieces = new List<Piece>();

        private Piece AddPiece(string name, Vector3 pos, float yaw, float r0, float r1, float r2, Action<int, ParkMesh, ParkMesh, ParkMesh> draw, Action<Transform> write = null)
        {
            var holder = new GameObject(name).transform;
            holder.SetParent(transform, false);
            holder.localPosition = pos;
            holder.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var piece = new Piece { Pos = pos, Range0 = r0, Range1 = r1, Range2 = r2, Holder = holder, Write = write };
            _pieces.Add(piece);
            for (int l = 0; l < 3; l++)
            {
                int lod = l;
                if (lod == 2 && r2 <= r1) continue;
                Later(() =>
                {
                    ParkMesh solid = new ParkMesh(), metal = new ParkMesh(), glow = new ParkMesh();
                    draw(lod, solid, metal, glow);
                    ParkPack pack = ParkPack.From(solid, metal, null, glow);
                    return () =>
                    {
                        if (this == null) return;
                        piece.Lods[lod] = Show(name, pack, ParkMaterials.Things, holder, lod < 2);
                        if (piece.Lods[lod] != null) piece.Lods[lod].SetActive(false);
                        piece.Shown = -1;
                    };
                });
            }
            return piece;
        }

        private void BuildPieces()
        {
            ParkLandmark[] marks = UltimateParkLayout.Landmarks;
            for (int i = 0; i < marks.Length; i++)
            {
                ParkLandmark m = marks[i];
                switch (m.Kind)
                {
                    case ParkLandmarkKind.HollowTree:
                        AddPiece("UltimatePark_HollowTree", m.Pos, m.Yaw, 60f, 140f, 600f, (l, s, k, g) => ParkProps.HollowTree(s, l));
                        break;
                    case ParkLandmarkKind.Lighthouse:
                        AddPiece("UltimatePark_Lighthouse", m.Pos, m.Yaw, 60f, 150f, 2000f, (l, s, k, g) => ParkProps.Lighthouse(s, g, l));
                        break;
                    case ParkLandmarkKind.LionsGate:
                        AddPiece("UltimatePark_LionsGate", m.Pos, m.Yaw, 65f, 150f, 2000f, (l, s, k, g) => ParkProps.LionsGate(s, l));
                        break;
                    case ParkLandmarkKind.Gun:
                        AddPiece("UltimatePark_Gun", m.Pos, m.Yaw, 45f, 120f, 500f, (l, s, k, g) => ParkProps.Gun(s, k, l), t =>
                            ParkText.Add(t, new Vector3(0f, 0.75f, 2.155f), new Vector2(0.96f, 0.38f), "<b>NINE O'CLOCK GUN</b>\n<size=70%>It fires for every hole in one</size>", 0.085f, ParkText.Cream, TextAlignmentOptions.Center));
                        break;
                    case ParkLandmarkKind.Lookout:
                        AddPiece("UltimatePark_Lookout", m.Pos, m.Yaw, 45f, 130f, 0f, (l, s, k, g) => ParkProps.Lookout(s, k, l));
                        break;
                    case ParkLandmarkKind.FinishGate:
                        AddPiece("UltimatePark_FinishGate", m.Pos, m.Yaw, 55f, 160f, 500f, (l, s, k, g) => ParkProps.FinishGate(s, l), WriteGate);
                        break;
                    case ParkLandmarkKind.MapBoard:
                        AddPiece("UltimatePark_MapBoard", m.Pos, m.Yaw, 32f, 110f, 260f, (l, s, k, g) => ParkProps.MapBoard(s, l), WriteMapBoard);
                        break;
                    case ParkLandmarkKind.Bridge:
                    {
                        ParkDeck deck = UltimateParkLayout.Decks[m.Deck];
                        AddPiece("UltimatePark_Bridge", m.Pos, m.Yaw, 55f, 240f, 0f, (l, s, k, g) => DrawBridge(deck, s, l));
                        break;
                    }
                }
            }

            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
            {
                DiscGolfHole hole = holes[h];
                AddPiece("UltimatePark_Tee", hole.TeePos, UltimateParkLayout.YawOf(new Vector2(hole.AimPoint.x - hole.TeePos.x, hole.AimPoint.z - hole.TeePos.z)), 40f, 140f, 0f, (l, s, k, g) => ParkProps.TeePad(s, l));
                UltimateParkLayout.SignPlace(hole, out Vector3 pos, out float yaw);
                AddPiece("UltimatePark_Sign", pos, yaw, 30f, 130f, 0f, (l, s, k, g) =>
                {
                    ParkProps.SignFrame(s, l);
                    if (l == 0) ParkProps.SignMap(s, hole, new Vector3(0.355f, 1.18f, 0.0462f), 0.54f, 0.76f);
                }, t => WriteSign(t, hole));
                UltimateBasketView.Create(transform, hole.BasketPos, hole.BasketHeight, ParkProps.NineColor(h < 9), hole.Number.ToString());
            }
        }

        private static void DrawBridge(ParkDeck deck, ParkMesh solid, int lod)
        {
            float length = (deck.B - deck.A).magnitude;
            Func<float, float> ground = t =>
            {
                Vector2 p = Vector2.Lerp(deck.A, deck.B, t);
                return UltimateParkTerrain.HeightAt(p.x, p.y);
            };
            if (deck.Railing) ParkProps.PlankBridge(solid, length, deck.HalfWidth * 2f, deck.HeightAt, ground, lod);
            else ParkProps.Dock(solid, length, deck.HalfWidth * 2f, deck.Y0, ground, lod);
        }

        private static void WriteSign(Transform t, DiscGolfHole hole)
        {
            string text = $"<size=260%><b>{hole.Number}</b></size>\n<b>{hole.Name.ToUpperInvariant()}</b>\n<size=88%>PAR {hole.Par}    {Mathf.RoundToInt(hole.Length)} m</size>\n<size=62%><color=#C8D8CC>{hole.Tip}</color></size>";
            ParkText.Add(t, new Vector3(-0.29f, 1.18f, 0.047f), new Vector2(0.66f, 0.76f), text, 0.092f, ParkText.Cream, TextAlignmentOptions.Left);
        }

        private static void WriteGate(Transform t)
        {
            ParkText.Add(t, ParkProps.GateSign, new Vector2(6.4f, 0.9f), "<b>FINISH</b>", 0.80f, ParkText.Cream, TextAlignmentOptions.Center);
            Vector3 back = ParkProps.GateSign;
            back.z = -back.z;
            ParkText.Add(t, back, new Vector2(6.4f, 0.9f), "<b>DISC GOLF PARK</b>", 0.66f, ParkText.Cream, TextAlignmentOptions.Center, true);
        }

        private static void WriteMapBoard(Transform t)
        {
            var text = new System.Text.StringBuilder("<size=190%><b>DISC GOLF</b></size>\n");
            for (int nine = 0; nine < 2; nine++)
            {
                DiscGolfCourse course = UltimateDiscGolfCourses.Get(nine == 0 ? UltimateDiscGolfCourses.CedarId : UltimateDiscGolfCourses.LagoonId);
                text.Append($"\n<b><color=#{ColorUtility.ToHtmlStringRGB(ParkProps.NineColor(nine == 0))}>{course.Name.ToUpperInvariant()}</color></b>  par {course.Par}\n");
                for (int i = 0; i < course.Holes.Length; i++)
                    text.Append($"<size=82%>{course.Holes[i].Number}  {course.Holes[i].Name}</size>\n");
            }
            ParkText.Add(t, new Vector3(-1.08f, 1.56f, 0.062f), new Vector2(0.78f, 2.06f), text.ToString(), 0.074f, ParkText.Cream, TextAlignmentOptions.TopLeft);
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
                ParkText.Add(t, ParkProps.OnBoard(holes[h].Line[0], 0.018f), new Vector2(0.12f, 0.08f), "<b>" + holes[h].Number + "</b>", 0.055f, Color.white, TextAlignmentOptions.Center);
        }

        private void UpdatePieces(Vector3 eye)
        {
            for (int i = 0; i < _pieces.Count; i++)
            {
                Piece p = _pieces[i];
                float d = (p.Pos - eye).magnitude;
                int want = d < p.Range0 ? 0 : d < p.Range1 ? 1 : d < p.Range2 ? 2 : 3;
                int show = want;
                while (show < 2 && p.Lods[show] == null) show++;
                if (want < 3 && (show > 2 || p.Lods[show] == null)) for (show = 2; show > 0 && p.Lods[show] == null; show--) { }
                if (show == p.Shown) continue;
                for (int l = 0; l < 3; l++)
                    if (p.Lods[l] != null && p.Lods[l].activeSelf != (l == show)) p.Lods[l].SetActive(l == show);
                p.Shown = show;
                if (p.Write == null) continue;
                if (show == 0 && p.Letters == null)
                {
                    p.Letters = new GameObject("UltimatePark_Letters");
                    p.Letters.transform.SetParent(p.Holder, false);
                    p.Write(p.Letters.transform);
                }
                if (p.Letters != null && p.Letters.activeSelf != (show == 0)) p.Letters.SetActive(show == 0);
            }
        }

        // ---------------------------------------------------------------------
        // WATER
        // ---------------------------------------------------------------------
        private sealed class Lake
        {
            public Vector3 Center;
            public float Reach, Level;
            public Vector3[] Points;        // every corner once
            public float[] Heights;
            public int[] Corners;           // three per triangle, into Points
            public Vector3[] V, N;
            public Mesh Mesh;
        }

        private readonly List<Lake> _lakes = new List<Lake>();
        private float _nextWaterAt;

        private void BuildLakes()
        {
            for (int b = 0; b < UltimateParkTerrain.Basins.Length; b++)
            {
                int basin = b;
                Later(() =>
                {
                    var corners = new List<Vector3>();
                    ParkGround.BuildLake(basin, corners);
                    var lookup = new Dictionary<long, int>();
                    var points = new List<Vector3>();
                    var index = new int[corners.Count];
                    for (int i = 0; i < corners.Count; i++)
                    {
                        long key = ((long)Mathf.RoundToInt(corners[i].x * 50f) << 32) ^ (uint)Mathf.RoundToInt(corners[i].z * 50f);
                        if (!lookup.TryGetValue(key, out int k))
                        {
                            k = points.Count;
                            points.Add(corners[i]);
                            lookup.Add(key, k);
                        }
                        index[i] = k;
                    }
                    UltimateParkTerrain.Basin info = UltimateParkTerrain.Basins[basin];
                    var lake = new Lake
                    {
                        Center = new Vector3(info.Center.x, info.Level, info.Center.y),
                        Reach = Mathf.Max(info.Radius.x, info.Radius.y),
                        Level = info.Level,
                        Points = points.ToArray(),
                        Heights = new float[points.Count],
                        Corners = index,
                        V = new Vector3[corners.Count],
                        N = new Vector3[corners.Count]
                    };
                    Ripple(lake, 0f);
                    return () =>
                    {
                        if (this == null) return;
                        var go = new GameObject("UltimatePark_Lake");
                        go.transform.SetParent(transform, false);
                        lake.Mesh = new Mesh { name = "UltimatePark_Lake" };
                        lake.Mesh.MarkDynamic();
                        lake.Mesh.SetVertices(lake.V);
                        lake.Mesh.SetNormals(lake.N);
                        var order = new int[lake.V.Length];
                        for (int i = 0; i < order.Length; i++) order[i] = i;
                        lake.Mesh.SetIndices(order, MeshTopology.Triangles, 0);
                        lake.Mesh.bounds = new Bounds(lake.Center, new Vector3(lake.Reach * 2.6f, 2f, lake.Reach * 2.6f));
                        _meshes.Add(lake.Mesh);
                        go.AddComponent<MeshFilter>().sharedMesh = lake.Mesh;
                        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial = ParkMaterials.Water;
                        renderer.shadowCastingMode = ShadowCastingMode.Off;
                        _lakes.Add(lake);
                    };
                });
            }
        }

        /// <summary>Two slow swells through the corners; each triangle stays flat and catches the light on its own.</summary>
        private static void Ripple(Lake lake, float time)
        {
            Vector3[] p = lake.Points;
            float[] h = lake.Heights;
            for (int i = 0; i < p.Length; i++)
                h[i] = 0.030f * Mathf.Sin(p[i].x * 0.52f + p[i].z * 0.21f + time * 1.15f) + 0.022f * Mathf.Sin(p[i].z * 0.81f - p[i].x * 0.33f - time * 1.55f);
            int[] c = lake.Corners;
            Vector3[] v = lake.V, n = lake.N;
            for (int i = 0; i < c.Length; i += 3)
            {
                Vector3 a = p[c[i]], b = p[c[i + 1]], d = p[c[i + 2]];
                float ha = h[c[i]], hb = h[c[i + 1]], hd = h[c[i + 2]];
                v[i] = new Vector3(a.x, a.y + ha, a.z);
                v[i + 1] = new Vector3(b.x, b.y + hb, b.z);
                v[i + 2] = new Vector3(d.x, d.y + hd, d.z);
                // The slopes are drawn steeper than they are, or the water would look like a sheet
                float ux = b.x - a.x, uy = (hb - ha) * 4f, uz = b.z - a.z, wx = d.x - a.x, wy = (hd - ha) * 4f, wz = d.z - a.z;
                float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                float inv = 1f / Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
                n[i] = n[i + 1] = n[i + 2] = new Vector3(nx * inv, ny * inv, nz * inv);
            }
        }

        private void UpdateWater(Vector3 eye)
        {
            if (Time.time < _nextWaterAt) return;
            _nextWaterAt = Time.time + 0.03f;
            for (int i = 0; i < _lakes.Count; i++)
            {
                Lake lake = _lakes[i];
                if ((lake.Center - eye).magnitude > lake.Reach + 110f) continue;
                Ripple(lake, Time.time);
                lake.Mesh.SetVertices(lake.V, 0, lake.V.Length, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                lake.Mesh.SetNormals(lake.N, 0, lake.N.Length, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            }
            UpdateFountain(eye);
        }

        // The fountain in the lagoon: drops on their way up and down, all in one mesh
        private const int Drops = 110;
        private Mesh _fountain;
        private Vector3[] _dropV;
        private GameObject _fountainObject;

        private void UpdateFountain(Vector3 eye)
        {
            bool visible = (UltimateParkLayout.Fountain - eye).magnitude < 170f;
            if (_fountainObject == null)
            {
                if (!visible) return;
                BuildFountain();
            }
            if (_fountainObject.activeSelf != visible) _fountainObject.SetActive(visible);
            if (!visible) return;
            for (int i = 0; i < Drops; i++)
            {
                float speed = 8.2f + UltimateParkTerrain.Hash(i, 1, 720) * 2.6f, life = speed * 2f / 9.81f;
                float t = Mathf.Repeat(Time.time + UltimateParkTerrain.Hash(i, 2, 720) * life, life);
                float a = UltimateParkTerrain.Hash(i, 3, 720) * 6.2832f, out0 = (0.15f + UltimateParkTerrain.Hash(i, 4, 720) * 0.85f) * 1.25f;
                var c = new Vector3(Mathf.Cos(a) * out0 * t, speed * t - 4.905f * t * t, Mathf.Sin(a) * out0 * t);
                float r = (0.07f + UltimateParkTerrain.Hash(i, 5, 720) * 0.07f) * (1.1f - 0.4f * t / life), tall = r * 1.8f;
                int k = i * 24;
                Vector3 up = c + Vector3.up * tall, down = c - Vector3.up * tall, e = c + Vector3.right * r, w = c - Vector3.right * r, n = c + Vector3.forward * r, s = c - Vector3.forward * r;
                Face(ref k, up, n, e); Face(ref k, up, e, s); Face(ref k, up, s, w); Face(ref k, up, w, n);
                Face(ref k, down, e, n); Face(ref k, down, s, e); Face(ref k, down, w, s); Face(ref k, down, n, w);
            }
            _fountain.SetVertices(_dropV, 0, _dropV.Length, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        }

        private void Face(ref int k, Vector3 a, Vector3 b, Vector3 c)
        {
            _dropV[k++] = a;
            _dropV[k++] = b;
            _dropV[k++] = c;
        }

        private void BuildFountain()
        {
            _fountainObject = new GameObject("UltimatePark_Fountain");
            _fountainObject.transform.SetParent(transform, false);
            _fountainObject.transform.localPosition = UltimateParkLayout.Fountain;
            _dropV = new Vector3[Drops * 24];
            var normals = new Vector3[_dropV.Length];
            var uvs = new Vector2[_dropV.Length];
            var order = new int[_dropV.Length];
            Vector3[] faces = { new Vector3(1, 1, 1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1), new Vector3(-1, 1, 1), new Vector3(1, -1, 1), new Vector3(1, -1, -1), new Vector3(-1, -1, -1), new Vector3(-1, -1, 1) };
            for (int i = 0; i < _dropV.Length; i++)
            {
                normals[i] = faces[i / 3 % 8].normalized;
                uvs[i] = ParkMesh.Uv(new Color(0.86f, 0.94f, 0.98f));
                order[i] = i;
            }
            _fountain = new Mesh { name = "UltimatePark_Fountain" };
            _fountain.MarkDynamic();
            _fountain.SetVertices(_dropV);
            _fountain.SetNormals(normals);
            _fountain.SetUVs(0, uvs);
            _fountain.SetIndices(order, MeshTopology.Triangles, 0);
            _fountain.bounds = new Bounds(Vector3.up * 3f, new Vector3(9f, 9f, 9f));
            _meshes.Add(_fountain);
            _fountainObject.AddComponent<MeshFilter>().sharedMesh = _fountain;
            MeshRenderer renderer = _fountainObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ParkMaterials.Solid;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var float0 = new ParkMesh();
            float0.Tube(new Vector3(0f, -0.3f, 0f), new Vector3(0f, 0.10f, 0f), 0.75f, 0.75f, 14, ParkProps.DarkSteel, false, true);
            float0.Tube(new Vector3(0f, 0.10f, 0f), new Vector3(0f, 0.34f, 0f), 0.16f, 0.11f, 10, ParkProps.Steel, false, true);
            Show("UltimatePark_FountainFloat", ParkPack.From(float0), ParkMaterials.Things, _fountainObject.transform, false);
        }

        // ---------------------------------------------------------------------
        // HOW MUCH DETAIL THE COMPUTER CAN DRAW
        // ---------------------------------------------------------------------
        private const float LeastDetail = 0.4f;
        private float _detail = 1f, _most = 1f, _mostUntil, _frame, _nextDetailAt;

        /// <summary>
        /// While the game runs slowly, full trees and grass end closer to the camera. They come back when there is
        /// time to spare, but for a while not as far as where it got slow.
        /// </summary>
        private void UpdateDetail()
        {
            float now = Time.realtimeSinceStartup, dt = Time.unscaledDeltaTime;
            if (!_announced || dt > 0.25f) return;
            _frame = _frame <= 0f ? dt : Mathf.Lerp(_frame, dt, 0.04f);
            if (now < _nextDetailAt) return;
            _nextDetailAt = now + 2.5f;

            // A limited frame rate is not a slow one
            float good = 1f / 60f;
            if (Application.targetFrameRate > 0) good = Mathf.Max(good, 1f / Application.targetFrameRate);
            double hertz = Screen.currentResolution.refreshRateRatio.value;
            if (QualitySettings.vSyncCount > 0 && hertz > 1.0) good = Mathf.Max(good, (float)(QualitySettings.vSyncCount / hertz));

            if (_frame > good * 1.25f && _detail > LeastDetail)
            {
                _most = Mathf.Max(LeastDetail, _detail * 0.9f);
                _mostUntil = now + 45f;
                _detail = Mathf.Max(LeastDetail, _detail * 0.8f);
            }
            else if (_frame < good * 1.1f && _detail < 1f)
            {
                _detail = Mathf.Max(_detail, Mathf.Min(now < _mostUntil ? _most : 1f, _detail * 1.15f));
            }
        }

        // ---------------------------------------------------------------------
        // EVERY FRAME
        // ---------------------------------------------------------------------
        private bool _announced;

        private void Update()
        {
            _watch.Restart();
            // While the level opens there is nothing to stutter yet
            double budget = Time.realtimeSinceStartup - _startedAt < 6f ? 9.0 : 2.5;
            while (_watch.Elapsed.TotalMilliseconds < budget && _ready.TryDequeue(out Action done))
            {
                try
                {
                    done();
                }
                catch (Exception ex)
                {
                    UltimateFrisbeePlugin.ModLogger.Error($"Park view: {ex}");
                }
            }
            if (!_announced && !Busy)
            {
                _announced = true;
                UltimateFrisbeePlugin.ModLogger.Info($"Park drawn after {Time.realtimeSinceStartup - _startedAt:F1} s.");
            }

            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            UpdateDetail();
            UpdateTiles(eye);
            UpdateCover(eye);
            UpdatePieces(eye);
            UpdateWater(eye);
        }
    }

    // =========================================================================
    // MATERIALS
    // =========================================================================
    /// <summary>
    /// Made once from the game's own Lit material, so they work on every platform, and kept for the next level.
    /// </summary>
    public static class ParkMaterials
    {
        public static Material Solid { get; private set; }
        public static Material Metal { get; private set; }
        public static Material Leaves { get; private set; }
        public static Material Glow { get; private set; }
        public static Material Water { get; private set; }
        public static Material Sea { get; private set; }

        /// <summary>Solid, metal, leaves, glow: the order in which packs of park things name their parts.</summary>
        public static Material[] Things { get; private set; }
        public static Material[] Ground { get; private set; }

        private static Texture2D _palette;
        private static readonly bool[] _painted = new bool[ParkGround.Zones];

        public static bool Ensure()
        {
            if (Solid != null && Solid.shader != null) return true;
            Material template = UltimateAssetLoader.GetNativeTemplateMaterial();
            if (template == null) return false;

            _palette = new Texture2D(ParkMesh.PaletteWidth, ParkMesh.PaletteHeight, TextureFormat.RGBA32, false, false)
            {
                name = "UltimatePark_Palette",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
            _palette.SetPixels32(ParkMesh.PalettePixels());
            _palette.Apply(false, true);

            Solid = Make(template, "Solid", _palette, Color.white, 0.08f, 0f);
            Metal = Make(template, "Metal", _palette, Color.white, 0.62f, 0.55f);
            Leaves = Make(template, "Leaves", _palette, Color.white, 0.05f, 0f);
            if (Leaves.HasProperty("_Cull")) Leaves.SetFloat("_Cull", (float)CullMode.Off);
            Leaves.doubleSidedGI = true;
            Glow = Make(template, "Glow", _palette, Color.white, 0.4f, 0f);
            if (Glow.HasProperty("_EmissionColor"))
            {
                Glow.EnableKeyword("_EMISSION");
                Glow.SetColor("_EmissionColor", new Color(0.62f, 0.58f, 0.46f));
            }
            Water = Make(template, "Water", null, new Color(0.09f, 0.31f, 0.38f), 0.80f, 0f);
            Sea = SeaLikeTheScenery() ?? Make(template, "Sea", null, new Color(0.10f, 0.27f, 0.38f), 0.5f, 0f);
            Things = new[] { Solid, Metal, Leaves, Glow };

            Ground = new Material[ParkGround.Zones];
            Color[] plain =
            {
                new Color(0.79f, 0.70f, 0.52f), new Color(0.52f, 0.50f, 0.47f), new Color(0.54f, 0.55f, 0.55f), new Color(0.32f, 0.60f, 0.21f), new Color(0.51f, 0.39f, 0.25f),
                new Color(0.24f, 0.52f, 0.15f), new Color(0.31f, 0.27f, 0.15f), new Color(0.32f, 0.48f, 0.15f), new Color(0.21f, 0.43f, 0.13f)
            };
            string[] names = { "Sand", "Gravel", "Paved", "Green", "Path", "Fairway", "Forest", "Meadow", "Rough" };
            for (int i = 0; i < Ground.Length; i++) Ground[i] = Make(template, names[i], null, plain[i], i == ParkGround.Paved ? 0.18f : 0.06f, 0f);
            return true;
        }

        /// <summary>The scenery already has the inlet, and the sea around the park has to run into it without a seam.</summary>
        private static Material SeaLikeTheScenery()
        {
            foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                Material m = renderer.sharedMaterial;
                if (m != null && m.name.StartsWith("VAN_Inlet_Water", StringComparison.Ordinal))
                    return new Material(m) { name = "UltimatePark_Sea", hideFlags = HideFlags.DontUnloadUnusedAsset };
            }
            return null;
        }

        private static Material Make(Material template, string name, Texture texture, Color color, float smoothness, float metallic)
        {
            var m = new Material(template) { name = "UltimatePark_" + name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            SetTexture(m, texture);
            SetColor(m, color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            m.enableInstancing = false;
            return m;
        }

        private static void SetColor(Material m, Color color)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        }

        private static void SetTexture(Material m, Texture texture)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", texture);
        }

        /// <summary>Until its picture is painted, a kind of ground shows its plain colour.</summary>
        internal static void PaintGround(UltimateParkView view)
        {
            for (int i = 0; i < ParkGround.Zones; i++)
            {
                if (_painted[i]) continue;
                int zone = i;
                view.Later(() =>
                {
                    Color32[] pixels = ParkTextures.Paint(zone);
                    return () =>
                    {
                        if (_painted[zone]) return;
                        _painted[zone] = true;
                        int size = ParkTextures.SizeOf(zone);
                        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
                        {
                            name = "UltimatePark_Ground" + zone,
                            wrapMode = TextureWrapMode.Repeat,
                            filterMode = FilterMode.Trilinear,
                            anisoLevel = 8,
                            hideFlags = HideFlags.DontUnloadUnusedAsset
                        };
                        texture.SetPixels32(pixels);
                        texture.Apply(true, true);
                        SetTexture(Ground[zone], texture);
                        SetColor(Ground[zone], Color.white);
                    };
                });
            }
        }
    }

    // =========================================================================
    // LETTERING
    // =========================================================================
    public static class ParkText
    {
        public static readonly Color Cream = new Color(0.96f, 0.95f, 0.90f);
        private static TMP_FontAsset _font;

        /// <summary>Text on a board that faces +z. em is the size of the letters in metres.</summary>
        public static TextMeshPro Add(Transform parent, Vector3 position, Vector2 size, string text, float em, Color color, TextAlignmentOptions align, bool fromBehind = false)
        {
            if (_font == null)
            {
                foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    if (font != null && (_font == null || font.name == "LiberationSans SDF")) _font = font;
                if (_font == null) return null;
            }
            var go = new GameObject("UltimatePark_Text");
            go.transform.SetParent(parent, false);
            TextMeshPro t = go.AddComponent<TextMeshPro>();
            t.rectTransform.sizeDelta = size;
            go.transform.localPosition = position;
            go.transform.localRotation = fromBehind ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
            t.font = _font;
            t.richText = true;
            t.fontSize = em * 10f;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            t.margin = Vector4.zero;
            t.text = text;
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            return t;
        }
    }

    // =========================================================================
    // BASKET
    // =========================================================================
    /// <summary>A disc golf basket with chains that swing when they are hit. Used in the park and in the stadium.</summary>
    public sealed class UltimateBasketView : MonoBehaviour
    {
        private const float LinksWithin = 15f;
        private const float DetailWithin = 46f;

        private static readonly List<UltimateBasketView> _all = new List<UltimateBasketView>();
        private static readonly Dictionary<int, Mesh[]> _shared = new Dictionary<int, Mesh[]>();
        private static readonly Dictionary<int, Material[][]> _materials = new Dictionary<int, Material[][]>();
        private static Mesh _outerChain, _innerChain, _plainChains;

        private GameObject _full, _simple, _links, _plain, _letters;
        private Transform[] _strands;
        private Quaternion[] _rest;
        private float[] _phase;
        private float _height;
        private string _number;
        private int _shown = -1;
        private float _hitAt = -100f, _hitForce;
        private Vector3 _hitAxis = Vector3.right;
        private float _sinkUntil;

        public static UltimateBasketView Create(Transform parent, Vector3 ground, float chainHeight, Color band, string number)
        {
            if (!ParkMaterials.Ensure()) return null;
            var go = new GameObject("UltimatePark_Basket");
            go.transform.SetParent(parent, false);
            go.transform.position = ground;
            UltimateBasketView view = go.AddComponent<UltimateBasketView>();
            view._height = chainHeight;
            view._number = number;
            view.Build(band);
            _all.Add(view);
            return view;
        }

        /// <summary>The basket whose chains are closest to a point, or null if there is none within reach.</summary>
        public static UltimateBasketView Nearest(Vector3 point, float reach)
        {
            UltimateBasketView best = null;
            for (int i = 0; i < _all.Count; i++)
            {
                if (_all[i] == null) continue;
                float d = (_all[i].transform.position + Vector3.up * _all[i]._height - point).magnitude;
                if (d > reach) continue;
                reach = d;
                best = _all[i];
            }
            return best;
        }

        private static GameObject Part(Transform parent, string name, Mesh mesh, Material[] materials, bool shadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        private static Mesh Keep(ParkPack pack, string name)
        {
            Mesh mesh = pack.Upload(name);
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return mesh;
        }

        private static Material[] Named(ParkPack pack)
        {
            var list = new Material[pack.Materials.Length];
            for (int i = 0; i < list.Length; i++) list[i] = ParkMaterials.Things[pack.Materials[i]];
            return list;
        }

        private const float ChainDrop = 1.06f, OuterRadius = 0.70f, InnerRadius = 0.36f, PoleRadius = 0.052f;

        private void Build(Color band)
        {
            int key = Mathf.RoundToInt(_height * 100f) * 100000 + Mathf.RoundToInt(band.r * 30f) * 1024 + Mathf.RoundToInt(band.g * 30f) * 32 + Mathf.RoundToInt(band.b * 30f);
            if (!_shared.TryGetValue(key, out Mesh[] meshes) || meshes[0] == null)
            {
                ParkMesh solid = new ParkMesh(), metal = new ParkMesh();
                ParkProps.Basket(metal, solid, _height, 0, band, false);
                ParkPack full = ParkPack.From(solid, metal);
                ParkMesh solid1 = new ParkMesh(), metal1 = new ParkMesh();
                ParkProps.Basket(metal1, solid1, _height, 1, band, true);
                ParkPack simple = ParkPack.From(solid1, metal1);
                meshes = new[] { Keep(full, "UltimatePark_Basket"), Keep(simple, "UltimatePark_BasketFar") };
                _shared[key] = meshes;
                _materials[key] = new[] { Named(full), Named(simple) };
            }
            if (_outerChain == null)
            {
                var chain = new ParkMesh();
                ParkProps.Chain(chain, OuterRadius - PoleRadius, ChainDrop, 0.046f);
                _outerChain = Keep(ParkPack.From(chain), "UltimatePark_Chain");
                chain = new ParkMesh();
                ParkProps.Chain(chain, InnerRadius - PoleRadius, ChainDrop, 0.046f);
                _innerChain = Keep(ParkPack.From(chain), "UltimatePark_ChainInner");
                var all = new ParkMesh();
                for (int i = 0; i < 27; i++)
                {
                    Hook(i, out Vector3 top, out float yaw, out float reach);
                    all.At(top, ParkMesh.Yaw(yaw));
                    Vector3 last = Vector3.zero;
                    for (int s = 1; s <= 5; s++)
                    {
                        float t = s / 5f;
                        var p = new Vector3(0f, -ChainDrop * t - 0.05f * Mathf.Sin(t * Mathf.PI), reach * (t * 0.72f + t * t * 0.28f));
                        all.Tube(last, p, 0.011f, 0.011f, 4, ParkMesh.Shade(ParkProps.Steel, 0.94f));
                        last = p;
                    }
                }
                _plainChains = Keep(ParkPack.From(all), "UltimatePark_Chains");
            }

            Material[][] materials = _materials[key];
            _full = Part(transform, "UltimatePark_BasketFull", meshes[0], materials[0], true);
            _simple = Part(transform, "UltimatePark_BasketSimple", meshes[1], materials[1], true);
            _plain = Part(transform, "UltimatePark_BasketChains", _plainChains, new[] { ParkMaterials.Metal }, true);
            _plain.transform.localPosition = Vector3.up * _height;
            _full.SetActive(false);
            _plain.SetActive(false);
            _simple.SetActive(true);
        }

        /// <summary>Where chain i hangs from, relative to the middle of the chains: 18 outside, 9 inside.</summary>
        private static void Hook(int i, out Vector3 top, out float yaw, out float reach)
        {
            bool outer = i < 18;
            float a = outer ? i * 20f + 5f : (i - 18) * 40f + 12f, r = outer ? OuterRadius : InnerRadius;
            top = new Vector3(Mathf.Sin(a * Mathf.Deg2Rad) * r, ParkProps.BandLow + 0.07f, Mathf.Cos(a * Mathf.Deg2Rad) * r);
            yaw = a + 180f;
            reach = r - PoleRadius;
        }

        private void BuildLinks()
        {
            _links = new GameObject("UltimatePark_BasketLinks");
            _links.transform.SetParent(transform, false);
            _links.transform.localPosition = Vector3.up * _height;
            _strands = new Transform[27];
            _rest = new Quaternion[27];
            _phase = new float[27];
            var metal = new[] { ParkMaterials.Metal };
            for (int i = 0; i < 27; i++)
            {
                Hook(i, out Vector3 top, out float yaw, out _);
                Transform strand = Part(_links.transform, "UltimatePark_BasketStrand", i < 18 ? _outerChain : _innerChain, metal, true).transform;
                strand.localPosition = top;
                strand.localRotation = Quaternion.Euler(0f, yaw, 0f);
                _strands[i] = strand;
                _rest[i] = strand.localRotation;
                _phase[i] = UltimateParkTerrain.Hash(i, 3, 730) * 6.28f;
            }
        }

        /// <summary>Lets the chains swing away from something that came in along this direction.</summary>
        public void Hit(Vector3 direction, float speed)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.01f) direction = Vector3.forward;
            _hitAxis = Vector3.Cross(Vector3.up, direction.normalized);
            _hitForce = Mathf.Clamp(speed, 4f, 26f) / 26f;
            _hitAt = Time.time;
            _sinkUntil = Time.time + 3.2f;
        }

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            float d = (cam.transform.position - transform.position).magnitude;
            int want = d < LinksWithin ? 0 : d < DetailWithin ? 1 : 2;
            if (want != _shown)
            {
                _shown = want;
                if (want == 0 && _links == null) BuildLinks();
                if (_links != null) _links.SetActive(want == 0);
                _plain.SetActive(want == 1);
                _full.SetActive(want < 2);
                _simple.SetActive(want == 2);
                if (want < 2 && _letters == null && !string.IsNullOrEmpty(_number))
                {
                    _letters = new GameObject("UltimatePark_BasketNumber");
                    _letters.transform.SetParent(transform, false);
                    for (int side = 0; side < 2; side++)
                    {
                        float z = (ParkProps.PlateHalfThick + 0.005f) * (side == 0 ? 1f : -1f);
                        ParkText.Add(_letters.transform, new Vector3(0f, _height + ParkProps.PlateHeight, z), new Vector2(ParkProps.PlateWidth, ParkProps.PlateTall), "<b>" + _number + "</b>", 0.36f, ParkText.Cream, TextAlignmentOptions.Center, side == 1);
                    }
                }
                if (_letters != null) _letters.SetActive(want < 2);
            }
            if (want == 0) Swing();
        }

        private void Swing()
        {
            float since = Time.time - _hitAt;
            bool swinging = Time.time < _sinkUntil;
            Vector3 axis = _links.transform.InverseTransformDirection(_hitAxis);
            for (int i = 0; i < _strands.Length; i++)
            {
                float idle = 0.35f * Mathf.Sin(Time.time * 1.3f + _phase[i]);
                Quaternion q = _rest[i] * Quaternion.Euler(idle, 0f, idle * 0.6f);
                if (swinging)
                {
                    float fade = Mathf.Exp(-since * 1.9f) * _hitForce;
                    float push = 26f * fade * Mathf.Cos(since * 11f + _phase[i] * 0.25f), rattle = 9f * fade * Mathf.Sin(since * 27f + _phase[i]);
                    q = Quaternion.AngleAxis(-push, axis) * q * Quaternion.Euler(rattle, 0f, rattle * 0.7f);
                }
                _strands[i].localRotation = q;
            }
        }

        private void OnDestroy()
        {
            _all.Remove(this);
        }
    }
}
