using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // THE LAND AROUND THE STADIUM
    // =========================================================================
    // One height grid serves the collider, the picture and every question about the ground, on server and
    // clients alike. It is plain maths without Unity's random numbers or noise, so all sides get the same land.
    // Inside the stadium block the height is exactly 0: matches are played on the same ground as before.
    // =========================================================================
    public static class UltimateParkTerrain
    {
        public const float Cell = 4f;
        public const int CellsX = 111;
        public const int CellsZ = 111;
        public const float MinX = -232f;
        public const float MinZ = -224f;
        public const float MaxX = MinX + CellsX * Cell;   // 212
        public const float MaxZ = MinZ + CellsZ * Cell;   // 220

        // The stadium block, on grid lines
        public const float BlockX = 44f;
        public const float BlockZ = 64f;

        // Discs and players stay inside this
        public const float PlayMinX = -221f;
        public const float PlayMaxX = 203.5f;
        public const float PlayMinZ = -216f;
        public const float PlayMaxZ = 209f;

        public const float EdgeHeight = 1.0f;
        private const float BaseHeight = 2.2f;

        public const float TeeFlatRadius = 7.6f;
        public const float GreenRadius = 8.5f;

        public struct Basin
        {
            public Vector2 Center;
            public Vector2 Radius;
            public float Level;     // height of the water
            public float Depth;
            public float Wobble;
            public Vector2 Island;
            public float IslandRadius;
        }

        // The lagoon has a second bay that the 14th plays over; both have the same level and join up.
        public static readonly Basin[] Basins = new Basin[]
        {
            new Basin { Center = new Vector2(126f, 30f),   Radius = new Vector2(47f, 58f), Level = 0.92f, Depth = 0.80f, Wobble = 5f,   Island = new Vector2(122f, 20f), IslandRadius = 14.5f },
            new Basin { Center = new Vector2(112f, -38f),  Radius = new Vector2(24f, 26f), Level = 0.92f, Depth = 0.75f, Wobble = 4f },
            new Basin { Center = new Vector2(-80f, -116f), Radius = new Vector2(33f, 7f), Level = 0.90f, Depth = 0.70f, Wobble = 5.5f },
            new Basin { Center = new Vector2(171f, -104f), Radius = new Vector2(15f, 19f), Level = 0.95f, Depth = 0.75f, Wobble = 3f }
        };

        // Walking paths: from each basket to the next tee, and out of the stadium's ring road
        public static readonly Vector2[][] Paths = BuildPaths();

        private static bool _built;
        private static float[] _height;     // (CellsX + 1) * (CellsZ + 1)
        private static float[] _jitterX;
        private static float[] _jitterZ;

        private struct Segment { public float Ax, Az, Dx, Dz, InvLen2, HalfWidth; public int Hole; }
        private static Segment[] _holeSegments;
        private static Segment[] _pathSegments;

        // ---------------------------------------------------------------------
        // MATHS
        // ---------------------------------------------------------------------
        public static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) * (1f / 16777216f);
            }
        }

        /// <summary>Smooth noise from 0 to 1 with one bump per unit.</summary>
        public static float Noise(float x, float y, int seed)
        {
            float fx = Mathf.Floor(x), fy = Mathf.Floor(y);
            int ix = (int)fx, iy = (int)fy;
            float u = x - fx, v = y - fy;
            u = u * u * u * (u * (u * 6f - 15f) + 10f);
            v = v * v * v * (v * (v * 6f - 15f) + 10f);
            float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed);
            float c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
            return (a + (b - a) * u) * (1f - v) + (c + (d - c) * u) * v;
        }

        public static float Smooth(float from, float to, float value)
        {
            float t = Mathf.Clamp01((value - from) / (to - from));
            return t * t * (3f - 2f * t);
        }

        private static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return b + (a - b) * h - k * h * (1f - h);
        }

        private static float Bump(float x, float z, float cx, float cz, float rx, float rz, float height)
        {
            float dx = (x - cx) / rx, dz = (z - cz) / rz;
            float d2 = dx * dx + dz * dz;
            return d2 > 6f ? 0f : height * Mathf.Exp(-d2 * 1.15f);
        }

        /// <summary>Metres outside the stadium block, 0 inside it.</summary>
        public static float StadiumDistance(float x, float z)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(x) - BlockX);
            float dz = Mathf.Max(0f, Mathf.Abs(z) - BlockZ);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static bool InStadiumBlock(float x, float z)
        {
            return Mathf.Abs(x) <= BlockX && Mathf.Abs(z) <= BlockZ;
        }

        /// <summary>How far onto the land a point is, seen from this water; negative in the water.</summary>
        public static float ShoreDistance(int basin, float x, float z)
        {
            Basin b = Basins[basin];
            float dx = (x - b.Center.x) / b.Radius.x, dz = (z - b.Center.y) / b.Radius.y;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            float gx = dx / b.Radius.x, gz = dz / b.Radius.y;
            float slope = Mathf.Sqrt(gx * gx + gz * gz);
            float d = slope > 1e-5f ? r * (r - 1f) / slope : -Mathf.Min(b.Radius.x, b.Radius.y);
            d += (Noise(x / 13f, z / 13f, 71 + basin) - 0.5f) * b.Wobble;
            if (b.IslandRadius > 0f)
            {
                float ix = x - b.Island.x, iz = z - b.Island.y;
                float island = b.IslandRadius - Mathf.Sqrt(ix * ix + iz * iz) + (Noise(x / 6f, z / 6f, 79) - 0.5f) * 2.2f;
                if (island > d) d = island;
            }
            return d;
        }

        private static float LandHeight(float x, float z)
        {
            float outside = StadiumDistance(x, z);
            if (outside <= 0f) return 0f;

            float h = BaseHeight;
            h += Bump(x, z, -191f, -118f, 42f, 52f, 8.2f);   // Grouse
            h += Bump(x, z, -150f, 152f, 46f, 40f, 5.6f);    // Cathedral hill
            h += Bump(x, z, 114f, -112f, 36f, 33f, 6.8f);    // Little Mountain
            h += Bump(x, z, 24f, 190f, 46f, 34f, 3.4f);      // Lions Gate
            h += Bump(x, z, -14f, -148f, 36f, 26f, 1.7f);
            h += Bump(x, z, 100f, 146f, 44f, 26f, 1.5f);
            h += Bump(x, z, -112f, -6f, 40f, 30f, 1.3f);
            h += (Noise(x / 47f, z / 47f, 5) - 0.5f) * 1.9f;
            h += (Noise(x / 18f, z / 18f, 6) - 0.5f) * 0.65f;

            // Down to the stadium's level
            h *= Smooth(0f, 24f, outside);

            // Shores: a bank of about one in five, and a shallow bed
            for (int i = 0; i < Basins.Length; i++)
            {
                Basin b = Basins[i];
                if (Mathf.Abs(x - b.Center.x) > b.Radius.x + 50f || Mathf.Abs(z - b.Center.y) > b.Radius.y + 50f) continue;
                float d = ShoreDistance(i, x, z);
                float bank = d >= 0f ? b.Level + 0.03f + d * 0.19f : b.Level - Mathf.Min(b.Depth, -d * 0.24f);
                h = SmoothMin(h, bank, 0.5f);
                if (d < 0f) h = Mathf.Min(h, bank);
            }

            // Out to the edge of the grid everything meets at one height
            float edge = Mathf.Min(Mathf.Min(x - MinX, MaxX - x), Mathf.Min(z - MinZ, MaxZ - z));
            return Mathf.Lerp(EdgeHeight, h, Smooth(0f, 13f, edge));
        }

        // ---------------------------------------------------------------------
        // GRID
        // ---------------------------------------------------------------------
        public static int VertexIndex(int ix, int iz) => iz * (CellsX + 1) + ix;

        public static Vector3 Vertex(int ix, int iz)
        {
            EnsureBuilt();
            int i = VertexIndex(ix, iz);
            return new Vector3(MinX + ix * Cell + _jitterX[i], _height[i], MinZ + iz * Cell + _jitterZ[i]);
        }

        /// <summary>Which way a cell is split: true from (x0,z0) to (x1,z1).</summary>
        public static bool Diagonal(int ix, int iz) => Hash(ix, iz, 31) < 0.5f;

        public static bool IsStadiumCell(int ix, int iz)
        {
            float cx = MinX + (ix + 0.5f) * Cell, cz = MinZ + (iz + 0.5f) * Cell;
            return Mathf.Abs(cx) < BlockX && Mathf.Abs(cz) < BlockZ;
        }

        public static void EnsureBuilt()
        {
            if (_built) return;
            _built = true;
            BuildSegments();

            int nx = CellsX + 1, nz = CellsZ + 1;
            _height = new float[nx * nz];
            _jitterX = new float[nx * nz];
            _jitterZ = new float[nx * nz];

            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    int i = VertexIndex(ix, iz);
                    float x = MinX + ix * Cell, z = MinZ + iz * Cell;
                    bool border = ix == 0 || iz == 0 || ix == nx - 1 || iz == nz - 1;
                    bool block = Mathf.Abs(x) <= BlockX + 0.1f && Mathf.Abs(z) <= BlockZ + 0.1f;
                    if (!border && !block)
                    {
                        _jitterX[i] = (Hash(ix, iz, 11) - 0.5f) * 2.0f;
                        _jitterZ[i] = (Hash(ix, iz, 12) - 0.5f) * 2.0f;
                    }
                    _height[i] = LandHeight(x + _jitterX[i], z + _jitterZ[i]);
                }
            }

            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;

            // Greens keep a third of their slope, tee pads none
            for (int h = 0; h < holes.Length; h++)
                Level(holes[h].BasketPos.x, holes[h].BasketPos.z, 8.5f, 20f, 0.40f);
            for (int h = 0; h < holes.Length; h++)
                Level(holes[h].TeePos.x, holes[h].TeePos.z, TeeFlatRadius + 0.4f, 21f, 0f);

            for (int h = 0; h < holes.Length; h++)
            {
                holes[h].TeePos.y = HeightAt(holes[h].TeePos.x, holes[h].TeePos.z);
                holes[h].BasketPos.y = HeightAt(holes[h].BasketPos.x, holes[h].BasketPos.z);
            }
        }

        private static void Level(float cx, float cz, float inner, float outer, float keep)
        {
            // Cut and fill: halfway between the middle and the land around it
            float ring = 0f;
            for (int i = 0; i < 12; i++)
            {
                float a = i * (Mathf.PI / 6f);
                ring += LandHeight(cx + Mathf.Cos(a) * 12f, cz + Mathf.Sin(a) * 12f);
            }
            float center = 0.5f * LandHeight(cx, cz) + ring / 24f;
            int x0 = Mathf.Max(1, (int)((cx - outer - MinX) / Cell)), x1 = Mathf.Min(CellsX - 1, (int)((cx + outer - MinX) / Cell) + 1);
            int z0 = Mathf.Max(1, (int)((cz - outer - MinZ) / Cell)), z1 = Mathf.Min(CellsZ - 1, (int)((cz + outer - MinZ) / Cell) + 1);
            for (int iz = z0; iz <= z1; iz++)
            {
                for (int ix = x0; ix <= x1; ix++)
                {
                    int i = VertexIndex(ix, iz);
                    float x = MinX + ix * Cell + _jitterX[i], z = MinZ + iz * Cell + _jitterZ[i];
                    if (InStadiumBlock(x, z)) continue;
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz));
                    if (d >= outer) continue;
                    float level = center + (_height[i] - center) * keep;
                    _height[i] = Mathf.Lerp(level, _height[i], Smooth(inner, outer, d));
                }
            }
        }

        private static bool FindTriangle(float x, float z, out Vector3 a, out Vector3 b, out Vector3 c)
        {
            int cx = Mathf.Clamp((int)((x - MinX) / Cell), 0, CellsX - 1);
            int cz = Mathf.Clamp((int)((z - MinZ) / Cell), 0, CellsZ - 1);
            // The vertices are moved about a little, so the point can belong to a neighbour of its cell.
            for (int ring = 0; ring < 9; ring++)
            {
                int ix = cx + _ringX[ring], iz = cz + _ringZ[ring];
                if (ix < 0 || iz < 0 || ix >= CellsX || iz >= CellsZ) continue;
                Vector3 p00 = Vertex(ix, iz), p10 = Vertex(ix + 1, iz), p01 = Vertex(ix, iz + 1), p11 = Vertex(ix + 1, iz + 1);
                if (Diagonal(ix, iz))
                {
                    if (Inside(x, z, p00, p11, p10)) { a = p00; b = p11; c = p10; return true; }
                    if (Inside(x, z, p00, p01, p11)) { a = p00; b = p01; c = p11; return true; }
                }
                else
                {
                    if (Inside(x, z, p00, p01, p10)) { a = p00; b = p01; c = p10; return true; }
                    if (Inside(x, z, p10, p01, p11)) { a = p10; b = p01; c = p11; return true; }
                }
            }
            a = b = c = Vector3.zero;
            return false;
        }

        private static readonly int[] _ringX = { 0, 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] _ringZ = { 0, 0, 0, 1, -1, 1, -1, 1, -1 };

        private static bool Inside(float x, float z, Vector3 a, Vector3 b, Vector3 c)
        {
            const float e = -0.0005f;
            float ab = (z - a.z) * (b.x - a.x) - (x - a.x) * (b.z - a.z);
            float bc = (z - b.z) * (c.x - b.x) - (x - b.x) * (c.z - b.z);
            float ca = (z - c.z) * (a.x - c.x) - (x - c.x) * (a.z - c.z);
            return ab <= -e && bc <= -e && ca <= -e;
        }

        /// <summary>Height of the ground, exactly on the collider's triangles. 0 in the stadium block.</summary>
        public static float HeightAt(float x, float z)
        {
            if (InStadiumBlock(x, z)) return 0f;
            EnsureBuilt();
            if (x <= MinX || x >= MaxX || z <= MinZ || z >= MaxZ) return EdgeHeight;
            if (!FindTriangle(x, z, out Vector3 a, out Vector3 b, out Vector3 c)) return LandHeight(x, z);
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Mathf.Abs(n.y) < 1e-6f) return a.y;
            return a.y - (n.x * (x - a.x) + n.z * (z - a.z)) / n.y;
        }

        public static Vector3 NormalAt(float x, float z)
        {
            if (InStadiumBlock(x, z)) return Vector3.up;
            EnsureBuilt();
            if (x <= MinX || x >= MaxX || z <= MinZ || z >= MaxZ) return Vector3.up;
            if (!FindTriangle(x, z, out Vector3 a, out Vector3 b, out Vector3 c)) return Vector3.up;
            Vector3 n = Vector3.Cross(b - a, c - a);
            float length = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (length < 1e-6f) return Vector3.up;
            n /= length;
            return n.y < 0f ? -n : n;
        }

        // ---------------------------------------------------------------------
        // WATER AND BOUNDS
        // ---------------------------------------------------------------------
        /// <summary>True if there is water over the ground here, with the height of its surface.</summary>
        public static bool WaterAt(float x, float z, out float level)
        {
            level = 0f;
            for (int i = 0; i < Basins.Length; i++)
            {
                Basin b = Basins[i];
                if (Mathf.Abs(x - b.Center.x) > b.Radius.x + 8f || Mathf.Abs(z - b.Center.y) > b.Radius.y + 8f) continue;
                if (HeightAt(x, z) < b.Level - 0.02f)
                {
                    level = b.Level;
                    return true;
                }
            }
            return false;
        }

        public static bool InPlayArea(float x, float z)
        {
            return x > PlayMinX && x < PlayMaxX && z > PlayMinZ && z < PlayMaxZ && !InStadiumBlock(x, z);
        }

        // ---------------------------------------------------------------------
        // HOLES, PATHS AND WOODS
        // ---------------------------------------------------------------------
        private static Vector2[][] BuildPaths()
        {
            var paths = new List<Vector2[]>();
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int i = 0; i + 1 < holes.Length; i++)
            {
                if (i == 11) continue; // off the island over the bridge, see below
                Vector2 from = holes[i].Line[holes[i].Line.Length - 1];
                Vector2 to = holes[i + 1].Line[0];
                Vector2 dir = (to - from).normalized;
                Vector2 side = new Vector2(-dir.y, dir.x) * ((i % 2 == 0) ? 3.2f : -3.2f);
                paths.Add(new[] { from + dir * 2.2f, from + (to - from) * 0.35f + side, from + (to - from) * 0.68f + side * 0.7f, to - dir * 2.4f });
            }
            // Island, bridge, west shore, 13th tee
            paths.Add(new[] { new Vector2(119f, 20f), new Vector2(108.5f, 21.5f) });
            paths.Add(new[] { new Vector2(76f, 27f), new Vector2(72f, 44f), new Vector2(73f, 72f), new Vector2(67f, 95f) });
            // Stadium gates
            paths.Add(new[] { new Vector2(-46f, -6f), new Vector2(-53f, -11f) });
            paths.Add(new[] { new Vector2(22f, 66f), new Vector2(27f, 96f), new Vector2(20f, 134f), new Vector2(33f, 168f), new Vector2(38f, 189f) });
            paths.Add(new[] { new Vector2(3f, -81f), new Vector2(1f, -66f) });
            return paths.ToArray();
        }

        private static void BuildSegments()
        {
            var list = new List<Segment>();
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
                AddSegments(list, holes[h].Line, holes[h].HalfWidth, h);
            _holeSegments = list.ToArray();

            list.Clear();
            for (int p = 0; p < Paths.Length; p++) AddSegments(list, Paths[p], 0.95f, p);
            _pathSegments = list.ToArray();
        }

        private static void AddSegments(List<Segment> list, Vector2[] line, float halfWidth, int hole)
        {
            for (int i = 1; i < line.Length; i++)
            {
                Vector2 a = line[i - 1], d = line[i] - line[i - 1];
                float len2 = Mathf.Max(1e-4f, d.x * d.x + d.y * d.y);
                list.Add(new Segment { Ax = a.x, Az = a.y, Dx = d.x, Dz = d.y, InvLen2 = 1f / len2, HalfWidth = halfWidth, Hole = hole });
            }
        }

        private static float SegmentDistance(ref Segment s, float x, float z)
        {
            float px = x - s.Ax, pz = z - s.Az;
            float t = Mathf.Clamp01((px * s.Dx + pz * s.Dz) * s.InvLen2);
            px -= s.Dx * t;
            pz -= s.Dz * t;
            return Mathf.Sqrt(px * px + pz * pz);
        }

        /// <summary>Metres outside the nearest hole's gap in the trees; negative inside it.</summary>
        public static float CorridorDistance(float x, float z)
        {
            EnsureBuilt();
            float best = float.MaxValue;
            for (int i = 0; i < _holeSegments.Length; i++)
            {
                float d = SegmentDistance(ref _holeSegments[i], x, z) - _holeSegments[i].HalfWidth;
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>Metres outside the mown strip of the nearest hole; negative on it.</summary>
        public static float FairwayDistance(float x, float z)
        {
            EnsureBuilt();
            float best = float.MaxValue;
            for (int i = 0; i < _holeSegments.Length; i++)
            {
                float d = SegmentDistance(ref _holeSegments[i], x, z) - _holeSegments[i].HalfWidth * 0.60f;
                if (d < best) best = d;
            }
            return best + (Noise(x / 7f, z / 7f, 41) - 0.5f) * 2.4f;
        }

        /// <summary>The hole (0 to 17) whose fairway a point belongs to.</summary>
        public static int NearestHole(float x, float z)
        {
            EnsureBuilt();
            float best = float.MaxValue;
            int hole = 0;
            for (int i = 0; i < _holeSegments.Length; i++)
            {
                float d = SegmentDistance(ref _holeSegments[i], x, z) - _holeSegments[i].HalfWidth;
                if (d >= best) continue;
                best = d;
                hole = _holeSegments[i].Hole;
            }
            return hole;
        }

        public static float GreenDistance(float x, float z)
        {
            float best = float.MaxValue;
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
            {
                float dx = x - holes[h].BasketPos.x, dz = z - holes[h].BasketPos.z;
                float d = dx * dx + dz * dz;
                if (d < best) best = d;
            }
            return Mathf.Sqrt(best) - GreenRadius + (Noise(x / 4f, z / 4f, 43) - 0.5f) * 1.2f;
        }

        /// <summary>Distance to the gravel around the tee pads (a rounded rectangle along the throw).</summary>
        public static float TeeDistance(float x, float z)
        {
            float best = float.MaxValue;
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
            {
                float dx = x - holes[h].TeePos.x, dz = z - holes[h].TeePos.z;
                if (dx * dx + dz * dz > 400f) continue;
                Vector3 aim = holes[h].AimPoint;
                float ax = aim.x - holes[h].TeePos.x, az = aim.z - holes[h].TeePos.z;
                float inv = 1f / Mathf.Sqrt(ax * ax + az * az);
                ax *= inv; az *= inv;
                float along = Mathf.Abs(dx * ax + dz * az) - 2.6f, across = Mathf.Abs(dx * az - dz * ax) - 1.5f;
                float ox = Mathf.Max(along, 0f), oz = Mathf.Max(across, 0f);
                float d = Mathf.Sqrt(ox * ox + oz * oz) + Mathf.Min(Mathf.Max(along, across), 0f) - 0.7f;
                if (d < best) best = d;
            }
            return best;
        }

        public static float PathDistance(float x, float z)
        {
            EnsureBuilt();
            float best = float.MaxValue;
            for (int i = 0; i < _pathSegments.Length; i++)
            {
                float d = SegmentDistance(ref _pathSegments[i], x, z) - _pathSegments[i].HalfWidth;
                if (d < best) best = d;
            }
            return best + (Noise(x / 3f, z / 3f, 47) - 0.5f) * 0.55f;
        }

        /// <summary>The paved walk along the seawall and the ring around the stadium.</summary>
        public static float PavedDistance(float x, float z)
        {
            float ring = Mathf.Abs(StadiumDistance(x, z) - 1.9f) - 1.9f;
            float wall = Mathf.Abs(x - SeawallPathX(z)) - 1.7f;
            if (z < PlayMinZ + 4f || z > PlayMaxZ - 4f) wall = 5f;
            return Mathf.Min(ring, wall);
        }

        public static float SeawallPathX(float z)
        {
            return 200.6f + Mathf.Sin(z * 0.031f) * 0.8f;
        }

        /// <summary>How wooded the land is here: above 0.5 is forest. 0 on the holes themselves.</summary>
        public static float Forest(float x, float z)
        {
            // Cedar Nine: woods with clearings. Lagoon Nine: meadows and groves.
            float east = Mathf.Lerp(0.54f, 0.35f, Smooth(-30f, 40f, z)) + 0.09f * Smooth(84f, 116f, z);
            float lean = Mathf.Lerp(0.75f, 0.47f, Smooth(-66f, -22f, x));
            lean = Mathf.Lerp(lean, east, Smooth(20f, 66f, x));
            float n = Noise(x / 34f, z / 34f, 21) * 0.7f + Noise(x / 14f, z / 14f, 22) * 0.3f;
            float d = lean + (n - 0.5f) * 0.95f;

            // Deep woods along the edge of the park, except on the side of the seawall
            float edge = Mathf.Min(x - PlayMinX, Mathf.Min(z - PlayMinZ, PlayMaxZ - z));
            d += 0.6f * (1f - Smooth(3f, 16f, edge));
            if (x > 180f) d -= 0.45f * Smooth(180f, 196f, x);

            d -= 0.9f * (1f - Smooth(6f, 26f, StadiumDistance(x, z)));
            for (int i = 0; i < Basins.Length; i++)
            {
                Basin b = Basins[i];
                if (Mathf.Abs(x - b.Center.x) > b.Radius.x + 16f || Mathf.Abs(z - b.Center.y) > b.Radius.y + 16f) continue;
                d -= 0.8f * (1f - Smooth(2f, 11f, ShoreDistance(i, x, z)));
            }
            d *= Smooth(-1.5f, 2.5f, CorridorDistance(x, z));
            return Mathf.Clamp01(d);
        }
    }
}
