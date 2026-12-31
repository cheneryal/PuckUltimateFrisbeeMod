using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // THE PARK AROUND THE STADIUM
    // =========================================================================
    // Built once per level, next to the level instead of inside it, so rebuilding the field between points
    // leaves it alone. Server and clients get the same ground and the same obstacles; what it looks like is
    // the business of UltimateParkView. Players bump into real colliders. Discs do not: their contact with the
    // ground, trees and everything else is worked out in UltimateGolfPhysics.
    // =========================================================================
    public static class UltimatePark
    {
        private static GameObject _root;
        private static readonly List<Collider> _floors = new List<Collider>();

        public static bool Exists => _root != null;
        public static Transform Root => _root != null ? _root.transform : null;

        /// <summary>True for everything that belongs to the park, for sweeps over the whole scene.</summary>
        public static bool Owns(Transform t)
        {
            return _root != null && t != null && t.root == _root.transform;
        }

        public static void Build(Level level, int groundLayer, PhysicsMaterial groundMaterial, PhysicsMaterial wallMaterial)
        {
            if (level == null || _root != null) return;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                UltimateParkTerrain.EnsureBuilt();
                UltimateParkLayout.EnsureBuilt();

                _root = new GameObject("UltimatePark");
                if (_root.scene != level.gameObject.scene) SceneManager.MoveGameObjectToScene(_root, level.gameObject.scene);

                _floors.Clear();
                BuildLand(groundLayer, groundMaterial);
                BuildDecks(groundLayer, groundMaterial);
                BuildObstacles(wallMaterial);
                BuildBorder(wallMaterial);
                foreach (Puck puck in PuckRegistry.GetPucks(true)) IgnoreFloorsFor(puck);

                if (!UltimateFrisbeePlugin.IsHeadlessServer) _root.AddComponent<UltimateParkView>();
                UltimateFrisbeePlugin.ModLogger.Info($"Park built: {UltimateParkLayout.Trees.Length} trees, {UltimateParkLayout.Solids.Length} obstacles, 18 holes ({watch.ElapsedMilliseconds} ms).");
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Error building the park: {ex}");
            }
        }

        public static void Dispose()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
            _floors.Clear();
        }

        /// <summary>Discs meet the park's ground in UltimateGolfPhysics, not in the physics engine.</summary>
        public static void IgnoreFloorsFor(Puck disc)
        {
            if (disc == null || _root == null) return;
            Collider[] parts = disc.GetComponentsInChildren<Collider>(true);
            for (int f = 0; f < _floors.Count; f++)
            {
                if (_floors[f] == null) continue;
                for (int i = 0; i < parts.Length; i++)
                    if (parts[i] != null) Physics.IgnoreCollision(parts[i], _floors[f], true);
            }
        }

        // ---------------------------------------------------------------------
        // THE GROUND UNDER A POINT
        // ---------------------------------------------------------------------
        /// <summary>Height of the ground or the bridge below a point. On the field, and without a park, that is 0.</summary>
        public static float FloorUnder(Vector3 p)
        {
            if (_root == null || UltimateParkTerrain.InStadiumBlock(p.x, p.z)) return 0f;
            return UltimateParkLayout.FloorAt(p.x, p.y, p.z, out _, out _);
        }

        public static float FloorUnder(Vector3 p, out Vector3 normal)
        {
            normal = Vector3.up;
            if (_root == null || UltimateParkTerrain.InStadiumBlock(p.x, p.z)) return 0f;
            return UltimateParkLayout.FloorAt(p.x, p.y, p.z, out normal, out _);
        }

        /// <summary>How low the middle of a disc can get here without its rim or its belly going into the ground.</summary>
        public static float LowestDiscCenter(Vector3 p, Quaternion rotation)
        {
            if (_root == null || UltimateParkTerrain.InStadiumBlock(p.x, p.z))
                return ClientDiscFollower.GetMinimumCenterHeightForRotation(rotation);
            float floor = UltimateParkLayout.FloorAt(p.x, p.y, p.z, out Vector3 normal, out _);
            return floor + (UltimateGolfFlight.Reach(rotation * Vector3.up, normal) + 0.005f) / Mathf.Max(0.3f, normal.y);
        }

        /// <summary>What a shadow falls on: grass, a bridge or water.</summary>
        public static float SurfaceUnder(Vector3 p, out Vector3 normal)
        {
            normal = Vector3.up;
            if (_root == null || UltimateParkTerrain.InStadiumBlock(p.x, p.z)) return Level_GrassStadiumSetup_Patch.VisualGroundSurfaceY;
            float floor = UltimateParkLayout.FloorAt(p.x, p.y, p.z, out normal, out _);
            if (!UltimateParkTerrain.WaterAt(p.x, p.z, out float level) || level + 0.05f < floor) return floor;
            normal = Vector3.up;
            return level + 0.05f;
        }

        /// <summary>The way up from the ground a flat thing lies on; straight up when it lies on something else.</summary>
        public static Vector3 SlopeUnder(Vector3 p)
        {
            if (_root == null || UltimateParkTerrain.InStadiumBlock(p.x, p.z)) return Vector3.up;
            float floor = UltimateParkLayout.FloorAt(p.x, p.y, p.z, out Vector3 normal, out _);
            return Mathf.Abs(p.y - floor) < 0.12f ? normal : Vector3.up;
        }

        // ---------------------------------------------------------------------
        // COLLIDERS
        // ---------------------------------------------------------------------
        private static GameObject Child(string name, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(_root.transform, false);
            return go;
        }

        private static void AddMeshFloor(string name, int layer, PhysicsMaterial material, Vector3[] vertices, int[] triangles)
        {
            GameObject go = Child(name, layer);
            var mesh = new Mesh { name = name };
            if (vertices.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            MeshCollider collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            if (material != null) collider.sharedMaterial = material;
            go.AddComponent<UltimateParkMeshOwner>().Mesh = mesh;
            _floors.Add(collider);
        }

        private static void BuildLand(int layer, PhysicsMaterial material)
        {
            int nx = UltimateParkTerrain.CellsX, nz = UltimateParkTerrain.CellsZ;
            var vertices = new Vector3[(nx + 1) * (nz + 1)];
            for (int iz = 0; iz <= nz; iz++)
                for (int ix = 0; ix <= nx; ix++)
                    vertices[UltimateParkTerrain.VertexIndex(ix, iz)] = UltimateParkTerrain.Vertex(ix, iz);

            var triangles = new List<int>(nx * nz * 6);
            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    if (UltimateParkTerrain.IsStadiumCell(ix, iz)) continue;
                    int p00 = UltimateParkTerrain.VertexIndex(ix, iz), p10 = p00 + 1, p01 = p00 + nx + 1, p11 = p01 + 1;
                    if (UltimateParkTerrain.Diagonal(ix, iz))
                    {
                        triangles.Add(p00); triangles.Add(p11); triangles.Add(p10);
                        triangles.Add(p00); triangles.Add(p01); triangles.Add(p11);
                    }
                    else
                    {
                        triangles.Add(p00); triangles.Add(p01); triangles.Add(p10);
                        triangles.Add(p10); triangles.Add(p01); triangles.Add(p11);
                    }
                }
            }
            AddMeshFloor("UltimatePark_Land", layer, material, vertices, triangles.ToArray());
        }

        private static void BuildDecks(int layer, PhysicsMaterial material)
        {
            ParkDeck[] decks = UltimateParkLayout.Decks;
            for (int d = 0; d < decks.Length; d++)
            {
                Vector2 along = decks[d].B - decks[d].A, side = new Vector2(along.y, -along.x).normalized * decks[d].HalfWidth;
                int parts = decks[d].Arch > 0f ? 12 : 1;
                var vertices = new Vector3[(parts + 1) * 2];
                var triangles = new int[parts * 6];
                for (int i = 0; i <= parts; i++)
                {
                    float t = i / (float)parts, y = decks[d].HeightAt(t);
                    Vector2 p = decks[d].A + along * t;
                    vertices[i * 2] = new Vector3(p.x - side.x, y, p.y - side.y);
                    vertices[i * 2 + 1] = new Vector3(p.x + side.x, y, p.y + side.y);
                    if (i == parts) continue;
                    int k = i * 6, v = i * 2;
                    triangles[k] = v; triangles[k + 1] = v + 2; triangles[k + 2] = v + 1;
                    triangles[k + 3] = v + 1; triangles[k + 4] = v + 2; triangles[k + 5] = v + 3;
                }
                AddMeshFloor("UltimatePark_Deck" + d, layer, material, vertices, triangles);
            }
        }

        /// <summary>A layer that only players collide with, so discs are left to their own physics.</summary>
        private static int PlayerOnlyLayer()
        {
            int layer = LayerMask.NameToLayer("Goal Player Collider");
            return layer >= 0 ? layer : LayerMask.NameToLayer("Boards");
        }

        private static void BuildObstacles(PhysicsMaterial material)
        {
            // Nobody gets higher than this above the ground
            const float reach = 4f;
            int layer = PlayerOnlyLayer();
            var tiles = new Dictionary<int, GameObject>();
            ParkSolid[] solids = UltimateParkLayout.Solids;
            for (int i = 0; i < solids.Length; i++)
            {
                ParkSolid s = solids[i];
                if (!s.Players) continue;
                float ground = UltimateParkTerrain.HeightAt(s.Center.x, s.Center.z);
                float low = s.Center.y - s.Half.y, high = Mathf.Min(s.Center.y + s.Half.y, ground + reach);
                if (low > ground + 2.6f || high < ground + 0.12f) continue;

                if (s.Round)
                {
                    int key = (int)((s.Center.x + 300f) / 60f) * 100 + (int)((s.Center.z + 300f) / 60f);
                    if (!tiles.TryGetValue(key, out GameObject tile))
                    {
                        tile = Child("UltimatePark_Posts", layer);
                        tiles.Add(key, tile);
                    }
                    float radius = Mathf.Max(s.Half.x, 0.08f), height = Mathf.Max(high - low, radius * 2f);
                    CapsuleCollider capsule = tile.AddComponent<CapsuleCollider>();
                    capsule.direction = 1;
                    capsule.radius = radius;
                    capsule.height = height;
                    capsule.center = new Vector3(s.Center.x, high - height * 0.5f, s.Center.z);
                    if (material != null) capsule.sharedMaterial = material;
                }
                else
                {
                    GameObject box = Child("UltimatePark_Box", layer);
                    box.transform.position = new Vector3(s.Center.x, (low + high) * 0.5f, s.Center.z);
                    box.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(s.Sin, s.Cos) * Mathf.Rad2Deg, 0f);
                    BoxCollider collider = box.AddComponent<BoxCollider>();
                    collider.size = new Vector3(s.Half.x * 2f, high - low, s.Half.z * 2f);
                    if (material != null) collider.sharedMaterial = material;
                }
            }
        }

        private static void BuildBorder(PhysicsMaterial material)
        {
            GameObject border = Child("UltimatePark_Border", PlayerOnlyLayer());
            float x0 = UltimateParkTerrain.PlayMinX - 0.3f, x1 = UltimateParkTerrain.PlayMaxX - 1.4f, z0 = UltimateParkTerrain.PlayMinZ - 0.3f, z1 = UltimateParkTerrain.PlayMaxZ + 0.3f;
            float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f, lx = x1 - x0 + 4f, lz = z1 - z0 + 4f;
            Wall(border, material, new Vector3(x0 - 1f, 6f, mz), new Vector3(2f, 24f, lz));
            Wall(border, material, new Vector3(x1 + 1f, 6f, mz), new Vector3(2f, 24f, lz));
            Wall(border, material, new Vector3(mx, 6f, z0 - 1f), new Vector3(lx, 24f, 2f));
            Wall(border, material, new Vector3(mx, 6f, z1 + 1f), new Vector3(lx, 24f, 2f));
        }

        private static void Wall(GameObject border, PhysicsMaterial material, Vector3 center, Vector3 size)
        {
            BoxCollider wall = border.AddComponent<BoxCollider>();
            wall.center = center;
            wall.size = size;
            if (material != null) wall.sharedMaterial = material;
        }
    }

    /// <summary>Meshes made at runtime are not freed with their object, so this does it.</summary>
    public sealed class UltimateParkMeshOwner : MonoBehaviour
    {
        public Mesh Mesh;

        private void OnDestroy()
        {
            if (Mesh != null) Destroy(Mesh);
        }
    }
}
