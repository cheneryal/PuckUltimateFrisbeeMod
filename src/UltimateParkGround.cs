using System;
using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // THE PICTURE OF THE GROUND
    // =========================================================================
    // The triangles of the terrain grid are cut along the edges of fairways, greens, paths, woods and shores,
    // so every edge is a clean line at any distance. Each kind of ground has its own texture. All of this is
    // plain maths and runs on worker threads.
    // =========================================================================
    public static class ParkGround
    {
        // In this order: a kind further up covers the ones below it
        public const int Sand = 0, Gravel = 1, Paved = 2, Green = 3, Path = 4, Fairway = 5, Forest = 6, Meadow = 7, Rough = 8;
        public const int Zones = 9;

        public const int ChunkCells = 19;
        public const int ChunksX = 6;
        public const int ChunksZ = 6;

        private const int Values = 8;
        private const int Stride = Values + 2;

        // How often a triangle may be halved along this kind's edge (4 m, 2 m, 1 m)
        private static readonly int[] Depth = { 2, 2, 2, 2, 2, 1, 1, 1 };

        /// <summary>One kind of ground within one mesh.</summary>
        public sealed class Sheet
        {
            public readonly List<Vector3> V = new List<Vector3>(512);
            public readonly List<Vector3> N = new List<Vector3>(512);
            public readonly List<Vector2> U = new List<Vector2>(512);
            public readonly List<int> I = new List<int>(1024);
        }

        /// <summary>Metres of ground that one copy of the picture covers. Pebbles and grains are small.</summary>
        private static float TileOf(int zone) => zone == Sand || zone == Gravel || zone == Path ? 4f : 8f;

        public static Sheet[] NewSheets()
        {
            var sheets = new Sheet[Zones];
            for (int i = 0; i < Zones; i++) sheets[i] = new Sheet();
            return sheets;
        }

        public static Sheet[] BuildChunk(int cx, int cz)
        {
            var cutter = new Cutter();
            int x1 = Mathf.Min(UltimateParkTerrain.CellsX, (cx + 1) * ChunkCells), z1 = Mathf.Min(UltimateParkTerrain.CellsZ, (cz + 1) * ChunkCells);
            for (int iz = cz * ChunkCells; iz < z1; iz++)
            {
                for (int ix = cx * ChunkCells; ix < x1; ix++)
                {
                    if (UltimateParkTerrain.IsStadiumCell(ix, iz)) continue;
                    Vector3 p00 = UltimateParkTerrain.Vertex(ix, iz), p10 = UltimateParkTerrain.Vertex(ix + 1, iz);
                    Vector3 p01 = UltimateParkTerrain.Vertex(ix, iz + 1), p11 = UltimateParkTerrain.Vertex(ix + 1, iz + 1);
                    if (UltimateParkTerrain.Diagonal(ix, iz))
                    {
                        cutter.Add(p00, p11, p10);
                        cutter.Add(p00, p01, p11);
                    }
                    else
                    {
                        cutter.Add(p00, p01, p10);
                        cutter.Add(p10, p01, p11);
                    }
                }
            }
            return cutter.Sheets;
        }

        /// <summary>Signed distances (about metres, negative inside) to every kind of ground.</summary>
        private static void Sample(float x, float z, float[] s, int o)
        {
            s[o] = x;
            s[o + 1] = z;

            // Beach along the sea, sand around the lakes
            float sand = 204.9f + (UltimateParkTerrain.Noise(x / 6f, z / 6f, 62) - 0.5f) * 2f - x;
            float rim = 0.55f + UltimateParkTerrain.Noise(x / 5f, z / 5f, 61) * 1.5f;
            for (int i = 0; i < UltimateParkTerrain.Basins.Length; i++)
            {
                UltimateParkTerrain.Basin b = UltimateParkTerrain.Basins[i];
                if (Mathf.Abs(x - b.Center.x) > b.Radius.x + 14f || Mathf.Abs(z - b.Center.y) > b.Radius.y + 14f) continue;
                sand = Mathf.Min(sand, UltimateParkTerrain.ShoreDistance(i, x, z) - rim);
            }
            s[o + 2 + Sand] = Limit(sand);
            s[o + 2 + Gravel] = Limit(UltimateParkTerrain.TeeDistance(x, z));
            s[o + 2 + Paved] = Limit(UltimateParkTerrain.PavedDistance(x, z));
            s[o + 2 + Green] = Limit(UltimateParkTerrain.GreenDistance(x, z));
            s[o + 2 + Path] = Limit(UltimateParkTerrain.PathDistance(x, z));
            s[o + 2 + Fairway] = Limit(UltimateParkTerrain.FairwayDistance(x, z));
            s[o + 2 + Forest] = (0.5f - UltimateParkTerrain.Forest(x, z)) * 14f;
            s[o + 2 + Meadow] = MeadowDistance(x, z);
        }

        private static readonly float[] _here = new float[Stride];

        /// <summary>The kind of ground at a point (main thread only).</summary>
        public static int ZoneAt(float x, float z) => ZoneAt(x, z, _here);

        /// <summary>The same for a worker thread, which brings its own NewBuffer().</summary>
        public static int ZoneAt(float x, float z, float[] buffer)
        {
            Sample(x, z, buffer, 0);
            for (int k = 0; k < Values; k++)
                if (buffer[2 + k] < 0f) return k;
            return Rough;
        }

        public static float[] NewBuffer() => new float[Stride];

        public static float MeadowDistance(float x, float z)
        {
            return (0.56f - UltimateParkTerrain.Noise(x / 24f, z / 24f, 51) * 0.7f - UltimateParkTerrain.Noise(x / 9f, z / 9f, 52) * 0.3f) * 14f;
        }

        private static float Limit(float v) => v > 40f ? 40f : v < -40f ? -40f : v;

        private sealed class Cutter
        {
            public readonly Sheet[] Sheets = NewSheets();
            private readonly float[] _s = new float[Stride * 32];
            private int _top;
            private float[] _poly = new float[Stride * 24], _in = new float[Stride * 24], _out = new float[Stride * 24];

            // The plane of the grid triangle being cut
            private Vector3 _origin, _normal;

            public void Add(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                float len = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
                if (len < 1e-6f) return;
                _normal = n / len;
                _origin = a;
                _top = Stride * 3;
                Sample(a.x, a.z, _s, 0);
                Sample(b.x, b.z, _s, Stride);
                Sample(c.x, c.z, _s, Stride * 2);
                Split(0, Stride, Stride * 2, 0);
            }

            private void Split(int a, int b, int c, int level)
            {
                if (level < 2 && NeedsHalving(a, b, c, level))
                {
                    int ab = _top, bc = _top + Stride, ca = _top + Stride * 2;
                    _top += Stride * 3;
                    Middle(a, b, ab);
                    Middle(b, c, bc);
                    Middle(c, a, ca);
                    Split(a, ab, ca, level + 1);
                    Split(ab, b, bc, level + 1);
                    Split(ca, bc, c, level + 1);
                    Split(ab, bc, ca, level + 1);
                    _top = ab;
                    return;
                }
                Array.Copy(_s, a, _poly, 0, Stride);
                Array.Copy(_s, b, _poly, Stride, Stride);
                Array.Copy(_s, c, _poly, Stride * 2, Stride);
                Cut(3);
            }

            private void Middle(int a, int b, int to)
            {
                Sample((_s[a] + _s[b]) * 0.5f, (_s[a + 1] + _s[b + 1]) * 0.5f, _s, to);
            }

            private bool NeedsHalving(int a, int b, int c, int level)
            {
                float near = level == 0 ? 3.0f : 1.6f;
                for (int k = 0; k < Values; k++)
                {
                    float fa = _s[a + 2 + k], fb = _s[b + 2 + k], fc = _s[c + 2 + k];
                    if (Depth[k] > level && (Mathf.Abs(fa) < near || Mathf.Abs(fb) < near || Mathf.Abs(fc) < near || (fa < 0f) != (fb < 0f) || (fb < 0f) != (fc < 0f)))
                        return true;
                    if (fa < 0f && fb < 0f && fc < 0f) return false; // covered completely
                }
                return false;
            }

            private void Cut(int count)
            {
                for (int k = 0; k < Values && count >= 3; k++)
                {
                    int inside = 0;
                    for (int i = 0; i < count; i++) if (_poly[i * Stride + 2 + k] < 0f) inside++;
                    if (inside == 0) continue;
                    if (inside == count)
                    {
                        Emit(k, _poly, count);
                        return;
                    }
                    Divide(_poly, count, 2 + k, out int nIn, out int nOut);
                    Emit(k, _in, nIn);
                    float[] swap = _poly;
                    _poly = _out;
                    _out = swap;
                    count = nOut;
                }
                if (count >= 3) Emit(Rough, _poly, count);
            }

            /// <summary>Cuts a polygon where one of its values changes sign: below zero to _in, the rest to _out.</summary>
            private void Divide(float[] p, int count, int value, out int nIn, out int nOut)
            {
                nIn = 0;
                nOut = 0;
                for (int i = 0; i < count; i++)
                {
                    int a = i * Stride, b = (i + 1 == count ? 0 : i + 1) * Stride;
                    float fa = p[a + value], fb = p[b + value];
                    if (fa < 0f) Array.Copy(p, a, _in, nIn++ * Stride, Stride);
                    else Array.Copy(p, a, _out, nOut++ * Stride, Stride);
                    if ((fa < 0f) == (fb < 0f)) continue;
                    // The same two ends always give the same point, whichever side is being cut
                    bool flip = fa > fb;
                    int lo = flip ? b : a, hi = flip ? a : b;
                    float t = p[lo + value] / (p[lo + value] - p[hi + value]);
                    int ti = nIn++ * Stride, to = nOut++ * Stride;
                    for (int k = 0; k < Stride; k++)
                    {
                        float v = p[lo + k] + (p[hi + k] - p[lo + k]) * t;
                        _in[ti + k] = v;
                        _out[to + k] = v;
                    }
                    _in[ti + value] = -1e-6f;
                    _out[to + value] = 0f;
                }
            }

            private readonly float[] _strip = new float[Stride * 24];

            private void Emit(int zone, float[] p, int count)
            {
                if (count < 3) return;
                if (zone != Fairway && zone != Green)
                {
                    Fan(zone, p, count, Vector2.zero, new Vector2(0f, 1f), TileOf(zone));
                    return;
                }

                float mx = 0f, mz = 0f;
                for (int i = 0; i < count; i++) { mx += p[i * Stride]; mz += p[i * Stride + 1]; }
                DiscGolfHole hole = UltimateDiscGolfCourses.ParkHoles[UltimateParkTerrain.NearestHole(mx / count, mz / count)];
                Vector2[] line = hole.Line;
                if (zone == Green)
                {
                    Vector2 last = (line[line.Length - 1] - line[line.Length - 2]).normalized;
                    Fan(zone, p, count, line[line.Length - 1], new Vector2(last.x + last.y, last.y - last.x) * 0.70710678f, 4f);
                    return;
                }

                // Mown along the line of play, with a mitre at each bend
                Array.Copy(p, _strip, count * Stride);
                for (int seg = 0; seg + 1 < line.Length; seg++)
                {
                    Vector2 d = (line[seg + 1] - line[seg]).normalized;
                    if (seg + 2 == line.Length)
                    {
                        Fan(zone, _strip, count, line[seg], d, 8f);
                        return;
                    }
                    Vector2 next = (line[seg + 2] - line[seg + 1]).normalized, across = d + next;
                    int before = 0;
                    for (int i = 0; i < count; i++)
                    {
                        float side = (_strip[i * Stride] - line[seg + 1].x) * across.x + (_strip[i * Stride + 1] - line[seg + 1].y) * across.y;
                        _strip[i * Stride + 2] = side; // the first value is free by now
                        if (side < 0f) before++;
                    }
                    if (before == count)
                    {
                        Fan(zone, _strip, count, line[seg], d, 8f);
                        return;
                    }
                    if (before == 0) continue;
                    float[] keepIn = _in, keepOut = _out;
                    _in = new float[Stride * 24];
                    _out = new float[Stride * 24];
                    Divide(_strip, count, 2, out int nIn, out int nOut);
                    Fan(zone, _in, nIn, line[seg], d, 8f);
                    Array.Copy(_out, _strip, nOut * Stride);
                    count = nOut;
                    _in = keepIn;
                    _out = keepOut;
                    if (count < 3) return;
                }
            }

            private void Fan(int zone, float[] p, int count, Vector2 origin, Vector2 along, float tile)
            {
                Sheet sheet = Sheets[zone];
                int first = sheet.V.Count;
                for (int i = 0; i < count; i++)
                {
                    float x = p[i * Stride], z = p[i * Stride + 1];
                    float y = _origin.y - (_normal.x * (x - _origin.x) + _normal.z * (z - _origin.z)) / _normal.y;
                    sheet.V.Add(new Vector3(x, y, z));
                    sheet.N.Add(_normal);
                    float dx = x - origin.x, dz = z - origin.y;
                    sheet.U.Add(new Vector2((dx * along.y - dz * along.x) / tile, (dx * along.x + dz * along.y) / tile));
                }
                for (int i = 1; i + 1 < count; i++)
                {
                    sheet.I.Add(first);
                    sheet.I.Add(first + i);
                    sheet.I.Add(first + i + 1);
                }
            }
        }

        // ---------------------------------------------------------------------
        // THE LAND BEYOND THE PARK
        // ---------------------------------------------------------------------
        /// <summary>The inlet's shore on the east side, as the scenery has it.</summary>
        public static float InletX(float z) => 242f + (222f - z) * (36f / 447f);

        // Just under the scenery's own water, which it runs into in the north and in the east
        public const float SeaLevel = 0.42f;

        private static Vector2 OuterShore(float angle)
        {
            // A rounded rectangle, cut off by the inlet in the east
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            float r = 1f / Mathf.Pow(Mathf.Pow(Mathf.Abs(c) / 372f, 4f) + Mathf.Pow(Mathf.Abs(s) / 418f, 4f), 0.25f);
            r *= 0.985f + UltimateParkTerrain.Noise(c * 5f + 9f, s * 5f + 9f, 501) * 0.05f + UltimateParkTerrain.Noise(c * 17f + 9f, s * 17f + 9f, 502) * 0.02f;
            var p = new Vector2(c * r - 4f, s * r);
            float east = InletX(p.y) + 7f;
            if (p.x > east)
            {
                float t = (east + 4f) / Mathf.Max(1f, p.x + 4f);
                p = new Vector2(east, p.y * Mathf.Max(t, 0.9f));
                p.x = InletX(p.y) + 7f;
            }
            return p;
        }

        /// <summary>Land from the edge of the grid (all at one height) out to a beach. Coarse, only looked at.</summary>
        public static Sheet[] BuildOuterLand()
        {
            var sheets = NewSheets();
            float x0 = UltimateParkTerrain.MinX, x1 = UltimateParkTerrain.MaxX, z0 = UltimateParkTerrain.MinZ, z1 = UltimateParkTerrain.MaxZ;
            var rim = new List<Vector2>();
            const int side = 72;
            for (int i = 0; i < side; i++) rim.Add(new Vector2(Mathf.Lerp(x0, x1, i / (float)side), z0));
            for (int i = 0; i < side; i++) rim.Add(new Vector2(x1, Mathf.Lerp(z0, z1, i / (float)side)));
            for (int i = 0; i < side; i++) rim.Add(new Vector2(Mathf.Lerp(x1, x0, i / (float)side), z1));
            for (int i = 0; i < side; i++) rim.Add(new Vector2(x0, Mathf.Lerp(z1, z0, i / (float)side)));

            const int m = 20;
            int n = rim.Count;
            var grid = new Vector3[n, m];
            for (int i = 0; i < n; i++)
            {
                Vector2 inner = rim[i], outer = OuterShore(Mathf.Atan2(inner.y, inner.x));
                float depth = (outer - inner).magnitude;
                for (int j = 0; j < m; j++)
                {
                    float t = Mathf.Sin(j * Mathf.PI * 0.5f / (m - 1));   // closer together on the beach
                    if (j > 0 && j < m - 1) t += (UltimateParkTerrain.Hash(i, j, 510) - 0.5f) * 0.022f;
                    Vector2 p = Vector2.Lerp(inner, outer, t);
                    float y = UltimateParkTerrain.EdgeHeight;
                    if (j > 0)
                    {
                        float shore = (1f - t) * depth;
                        float hills = UltimateParkTerrain.EdgeHeight + 0.5f * UltimateParkTerrain.Smooth(0f, 0.3f, t) + (UltimateParkTerrain.Noise(p.x / 17f, p.y / 17f, 511) - 0.5f) * 1.6f * UltimateParkTerrain.Smooth(0f, 0.12f, t);
                        y = Mathf.Min(Mathf.Max(hills, UltimateParkTerrain.EdgeHeight - 0.05f), SeaLevel - 1.0f + shore * 0.16f);
                    }
                    grid[i, j] = new Vector3(p.x, y, p.y);
                }
            }
            for (int i = 0; i < n; i++)
            {
                int k = (i + 1) % n;
                for (int j = 0; j + 1 < m; j++)
                {
                    Vector3 a = grid[i, j], b = grid[k, j], c = grid[k, j + 1], d = grid[i, j + 1];
                    if (UltimateParkTerrain.Hash(i, j, 512) < 0.5f)
                    {
                        Coarse(sheets, a, b, c);
                        Coarse(sheets, a, c, d);
                    }
                    else
                    {
                        Coarse(sheets, a, b, d);
                        Coarse(sheets, b, c, d);
                    }
                }
            }
            return sheets;
        }

        private static void Coarse(Sheet[] sheets, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            float len = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (len < 1e-5f) return;
            n /= len;
            if (n.y < 0f)
            {
                Vector3 swap = b;
                b = c;
                c = swap;
                n = -n;
            }
            Vector3 mid = (a + b + c) / 3f;
            float low = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            int zone = low < SeaLevel + 0.32f ? Sand : UltimateParkTerrain.Noise(mid.x / 40f, mid.z / 40f, 513) > 0.42f ? Forest : Rough;
            float tile = TileOf(zone);
            Sheet sheet = sheets[zone];
            int first = sheet.V.Count;
            sheet.V.Add(a); sheet.V.Add(b); sheet.V.Add(c);
            sheet.N.Add(n); sheet.N.Add(n); sheet.N.Add(n);
            sheet.U.Add(new Vector2(a.x / tile, a.z / tile)); sheet.U.Add(new Vector2(b.x / tile, b.z / tile)); sheet.U.Add(new Vector2(c.x / tile, c.z / tile));
            sheet.I.Add(first); sheet.I.Add(first + 1); sheet.I.Add(first + 2);
        }

        /// <summary>The sea around it, from the beach to the horizon on the sides where the scenery has no water.</summary>
        public static void BuildSea(ParkMesh mesh, Color color)
        {
            const int n = 72;
            float[] far = { 1f, 1.6f, 3f, 7f, 18f, 32f };
            Vector2 uv = ParkMesh.Uv(color);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                Vector2 s0 = OuterShore(a0) * 0.955f, s1 = OuterShore(a1) * 0.955f;
                for (int j = 0; j + 1 < far.Length; j++)
                {
                    Vector3 p0 = SeaPoint(s0 * far[j]), p1 = SeaPoint(s1 * far[j]), q0 = SeaPoint(s0 * far[j + 1]), q1 = SeaPoint(s1 * far[j + 1]);
                    if (OverInlet(p0, p1, q0, q1)) continue;
                    mesh.Quad(p0, p1, q1, q0, uv);
                }
            }
        }

        private static Vector3 SeaPoint(Vector2 p) => new Vector3(p.x, SeaLevel, p.y);

        private static bool OverInlet(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 mid = (a + b + c + d) * 0.25f;
            return mid.x > InletX(mid.z) + 20f && Mathf.Abs(mid.z) < 2000f && mid.x < 700f;
        }

        // ---------------------------------------------------------------------
        // LAKES
        // ---------------------------------------------------------------------
        /// <summary>The surface of one lake as separate triangles, three corners each, a little larger than the water.</summary>
        public static void BuildLake(int basin, List<Vector3> corners)
        {
            UltimateParkTerrain.Basin b = UltimateParkTerrain.Basins[basin];
            const float step = 3.1f;
            float x0 = b.Center.x - b.Radius.x - 9f, z0 = b.Center.y - b.Radius.y - 9f;
            int nx = Mathf.CeilToInt((b.Radius.x * 2f + 18f) / step), nz = Mathf.CeilToInt((b.Radius.y * 2f + 18f) / step);
            Vector3 P(int i, int j)
            {
                float x = x0 + (i + (UltimateParkTerrain.Hash(i, j, 520 + basin) - 0.5f) * 0.6f) * step, z = z0 + (j + (UltimateParkTerrain.Hash(i, j, 530 + basin) - 0.5f) * 0.6f) * step;
                return new Vector3(x, b.Level, z);
            }
            bool Wet(Vector3 p)
            {
                // Two lakes that join share their water: the first one draws it
                for (int o = 0; o < basin; o++)
                    if (Mathf.Abs(UltimateParkTerrain.Basins[o].Level - b.Level) < 0.01f && UltimateParkTerrain.ShoreDistance(o, p.x, p.z) < -1f) return false;
                return UltimateParkTerrain.ShoreDistance(basin, p.x, p.z) < 3.5f && UltimateParkTerrain.HeightAt(p.x, p.z) < b.Level + 0.12f;
            }
            for (int j = 0; j < nz; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    Vector3 p00 = P(i, j), p10 = P(i + 1, j), p01 = P(i, j + 1), p11 = P(i + 1, j + 1);
                    bool w00 = Wet(p00), w10 = Wet(p10), w01 = Wet(p01), w11 = Wet(p11);
                    if (w00 || w01 || w11) { corners.Add(p00); corners.Add(p01); corners.Add(p11); }
                    if (w00 || w11 || w10) { corners.Add(p00); corners.Add(p11); corners.Add(p10); }
                }
            }
        }
    }

    // =========================================================================
    // GROUND TEXTURES
    // =========================================================================
    // Painted from thousands of small strokes and dots that wrap around the edges. 8 m of ground per tile.
    // =========================================================================
    public static class ParkTextures
    {
        private struct Dice
        {
            private uint _s;
            public Dice(uint seed) { _s = seed * 2654435761u + 1u; }
            public float Next()
            {
                _s ^= _s << 13;
                _s ^= _s >> 17;
                _s ^= _s << 5;
                return (_s & 0xFFFFFFu) * (1f / 16777216f);
            }
            public float Range(float a, float b) => a + (b - a) * Next();
        }

        private static float Tiled(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int x0 = ix % period, y0 = iy % period, x1 = (x0 + 1) % period, y1 = (y0 + 1) % period;
            float a = UltimateParkTerrain.Hash(x0, y0, seed), b = UltimateParkTerrain.Hash(x1, y0, seed);
            float c = UltimateParkTerrain.Hash(x0, y1, seed), d = UltimateParkTerrain.Hash(x1, y1, seed);
            return (a + (b - a) * fx) * (1f - fy) + (c + (d - c) * fx) * fy;
        }

        private static Color32 Pack(Color c, float f)
        {
            return new Color32((byte)(Mathf.Clamp01(c.r * f) * 255f), (byte)(Mathf.Clamp01(c.g * f) * 255f), (byte)(Mathf.Clamp01(c.b * f) * 255f), 255);
        }

        private static Color32[] Base(int size, Color dark, Color light, int coarse, int fine, int seed, float grain)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float t = Tiled(u, v, coarse, seed) * 0.55f + Tiled(u, v, fine, seed + 1) * 0.45f;
                    float f = 1f + (UltimateParkTerrain.Hash(x, y, seed + 2) - 0.5f) * grain;
                    px[y * size + x] = Pack(ParkMesh.Mix(dark, light, t), f);
                }
            }
            return px;
        }

        private static void Blend(Color32[] px, int size, int x, int y, Color c, float a)
        {
            x &= size - 1;
            y &= size - 1;
            int i = y * size + x;
            Color32 p = px[i];
            p.r = (byte)(p.r + (c.r * 255f - p.r) * a);
            p.g = (byte)(p.g + (c.g * 255f - p.g) * a);
            p.b = (byte)(p.b + (c.b * 255f - p.b) * a);
            px[i] = p;
        }

        /// <summary>Short strokes for blades and needles: light at the tip, darker at the foot.</summary>
        private static void Strokes(Color32[] px, int size, int count, float shortest, float longest, float width, Color[] colors, float direction, float spread, uint seed)
        {
            var dice = new Dice(seed);
            for (int i = 0; i < count; i++)
            {
                float x = dice.Next() * size, y = dice.Next() * size, len = dice.Range(shortest, longest);
                float a = direction + (dice.Next() - 0.5f) * 2f * spread;
                if (dice.Next() < 0.5f) a += Mathf.PI;
                float dx = Mathf.Cos(a), dy = Mathf.Sin(a), bend = dice.Range(-0.025f, 0.025f);
                Color c = ParkMesh.Shade(colors[(int)(dice.Next() * colors.Length * 0.9999f)], dice.Range(0.86f, 1.14f));
                int steps = (int)len;
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps, w = width * (1f - t * 0.6f);
                    Color tone = ParkMesh.Shade(c, 0.78f + 0.34f * t);
                    float nx = -dy, ny = dx;
                    for (float o = -w * 0.5f; o <= w * 0.5f; o += 0.7f)
                        Blend(px, size, (int)Mathf.Floor(x + nx * o), (int)Mathf.Floor(y + ny * o), tone, 0.72f);
                    x += dx;
                    y += dy;
                    float turn = dx;
                    dx -= dy * bend;
                    dy += turn * bend;
                }
            }
        }

        /// <summary>Round spots with a lit side: pebbles, leaves, clover.</summary>
        private static void Spots(Color32[] px, int size, int count, float smallest, float largest, Color[] colors, float relief, uint seed)
        {
            var dice = new Dice(seed);
            for (int i = 0; i < count; i++)
            {
                float cx = dice.Next() * size, cy = dice.Next() * size, r = dice.Range(smallest, largest), flat = dice.Range(0.6f, 1f), a = dice.Next() * Mathf.PI;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                Color c = ParkMesh.Shade(colors[(int)(dice.Next() * colors.Length * 0.9999f)], dice.Range(0.82f, 1.16f));
                int reach = (int)r + 1;
                for (int y = -reach; y <= reach; y++)
                {
                    for (int x = -reach; x <= reach; x++)
                    {
                        float ux = (x * ca + y * sa) / r, uy = (-x * sa + y * ca) / (r * flat);
                        float d = ux * ux + uy * uy;
                        if (d > 1.25f) continue;
                        if (d > 1f) { if (relief > 0f) Blend(px, size, (int)cx + x, (int)cy + y, Color.black, 0.30f * relief); continue; }
                        float light = 1f + relief * ((-x + y) / r * 0.22f - d * 0.12f);
                        Blend(px, size, (int)cx + x, (int)cy + y, ParkMesh.Shade(c, light), 0.94f);
                    }
                }
            }
        }

        public static int SizeOf(int zone) => zone == ParkGround.Gravel || zone == ParkGround.Path || zone == ParkGround.Sand ? 512 : 1024;

        public static Color32[] Paint(int zone)
        {
            int size = SizeOf(zone);
            switch (zone)
            {
                case ParkGround.Fairway:
                case ParkGround.Green:
                {
                    bool green = zone == ParkGround.Green;
                    Color a = green ? new Color(0.28f, 0.56f, 0.18f) : new Color(0.21f, 0.48f, 0.13f), b = green ? new Color(0.35f, 0.64f, 0.23f) : new Color(0.27f, 0.55f, 0.16f);
                    Color32[] px = Base(size, a, b, 5, 23, 610 + zone, 0.10f);
                    Strokes(px, size, 42000, 5f, green ? 9f : 14f, 1.4f, new[] { a, b, ParkMesh.Mix(a, b, 0.5f), ParkMesh.Shade(b, 1.08f) }, Mathf.PI * 0.5f, 0.55f, 611u + (uint)zone);
                    // Two passes of the mower, up and down
                    float contrast = green ? 0.055f : 0.085f;
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            float u = x / (float)size + (Tiled(0.3f, y / (float)size, 40, 615) - 0.5f) * 0.006f;
                            float side = Mathf.Clamp(Mathf.Sin(u * Mathf.PI * 2f) * 22f, -1f, 1f);
                            Color32 p = px[y * size + x];
                            float f = 1f + side * contrast;
                            px[y * size + x] = new Color32((byte)Mathf.Min(255f, p.r * f), (byte)Mathf.Min(255f, p.g * f), (byte)Mathf.Min(255f, p.b * f), 255);
                        }
                    return px;
                }
                case ParkGround.Meadow:
                {
                    Color a = new Color(0.26f, 0.44f, 0.13f), b = new Color(0.36f, 0.51f, 0.17f);
                    Color32[] px = Base(size, a, b, 6, 27, 620, 0.12f);
                    Strokes(px, size, 34000, 12f, 30f, 1.9f, new[] { a, b, new Color(0.44f, 0.54f, 0.20f), new Color(0.22f, 0.41f, 0.13f), new Color(0.50f, 0.54f, 0.25f) }, 0f, Mathf.PI, 621u);
                    Spots(px, size, 260, 1.6f, 2.8f, new[] { new Color(0.95f, 0.93f, 0.85f), new Color(0.95f, 0.82f, 0.25f) }, 0f, 622u);
                    return px;
                }
                case ParkGround.Forest:
                {
                    Color a = new Color(0.24f, 0.21f, 0.12f), b = new Color(0.33f, 0.28f, 0.16f);
                    Color32[] px = Base(size, a, b, 6, 25, 630, 0.18f);
                    // Moss in the low spots
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            float m = Tiled(x / (float)size, y / (float)size, 7, 633) * 0.7f + Tiled(x / (float)size, y / (float)size, 31, 634) * 0.3f;
                            if (m > 0.56f) Blend(px, size, x, y, new Color(0.24f, 0.38f, 0.14f), Mathf.Min(0.8f, (m - 0.56f) * 7f));
                        }
                    Strokes(px, size, 26000, 7f, 17f, 1.0f, new[] { new Color(0.47f, 0.32f, 0.17f), new Color(0.21f, 0.17f, 0.10f), new Color(0.40f, 0.33f, 0.18f), new Color(0.31f, 0.36f, 0.16f) }, 0f, Mathf.PI, 631u);
                    Strokes(px, size, 260, 26f, 60f, 2.6f, new[] { new Color(0.30f, 0.21f, 0.14f), new Color(0.40f, 0.31f, 0.22f) }, 0f, Mathf.PI, 635u);
                    Spots(px, size, 900, 3f, 6.5f, new[] { new Color(0.60f, 0.42f, 0.16f), new Color(0.52f, 0.28f, 0.13f), new Color(0.38f, 0.44f, 0.17f), new Color(0.66f, 0.54f, 0.22f) }, 0.6f, 632u);
                    return px;
                }
                case ParkGround.Gravel:
                {
                    Color32[] px = Base(size, new Color(0.40f, 0.38f, 0.35f), new Color(0.50f, 0.48f, 0.44f), 8, 40, 640, 0.25f);
                    Spots(px, size, 5200, 2f, 5.4f, new[] { new Color(0.62f, 0.60f, 0.56f), new Color(0.50f, 0.49f, 0.48f), new Color(0.70f, 0.66f, 0.58f), new Color(0.44f, 0.43f, 0.42f) }, 1f, 641u);
                    return px;
                }
                case ParkGround.Path:
                {
                    Color32[] px = Base(size, new Color(0.45f, 0.33f, 0.21f), new Color(0.56f, 0.43f, 0.28f), 6, 30, 650, 0.18f);
                    Spots(px, size, 900, 1.6f, 4f, new[] { new Color(0.62f, 0.52f, 0.38f), new Color(0.42f, 0.33f, 0.24f), new Color(0.58f, 0.55f, 0.50f) }, 0.9f, 651u);
                    Strokes(px, size, 700, 6f, 14f, 1f, new[] { new Color(0.38f, 0.44f, 0.18f), new Color(0.50f, 0.37f, 0.20f) }, 0f, Mathf.PI, 652u);
                    return px;
                }
                case ParkGround.Sand:
                {
                    Color32[] px = Base(size, new Color(0.74f, 0.65f, 0.47f), new Color(0.84f, 0.75f, 0.57f), 5, 22, 660, 0.14f);
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            float wave = Mathf.Sin((y / (float)size * 14f + Tiled(x / (float)size, y / (float)size, 5, 661) * 1.3f) * Mathf.PI * 2f);
                            if (wave > 0.6f) Blend(px, size, x, y, new Color(0.66f, 0.57f, 0.41f), (wave - 0.6f) * 0.45f);
                        }
                    Spots(px, size, 420, 1.4f, 3.8f, new[] { new Color(0.60f, 0.56f, 0.50f), new Color(0.90f, 0.86f, 0.78f), new Color(0.48f, 0.46f, 0.44f) }, 0.9f, 662u);
                    return px;
                }
                case ParkGround.Paved:
                    return Pavers(size);
                default:
                {
                    Color a = new Color(0.17f, 0.39f, 0.11f), b = new Color(0.24f, 0.46f, 0.14f);
                    Color32[] px = Base(size, a, b, 6, 26, 670, 0.12f);
                    Strokes(px, size, 36000, 10f, 25f, 1.8f, new[] { a, b, new Color(0.29f, 0.51f, 0.15f), new Color(0.14f, 0.34f, 0.11f), new Color(0.32f, 0.49f, 0.17f) }, 0f, Mathf.PI, 671u);
                    Spots(px, size, 700, 2f, 3.6f, new[] { new Color(0.22f, 0.48f, 0.18f), new Color(0.28f, 0.53f, 0.20f) }, 0.2f, 672u);
                    return px;
                }
            }
        }

        private static Color32[] Pavers(int size)
        {
            // Stones of 50 by 25 cm in a running bond: 16 by 32 on 8 m
            const int across = 16, rows = 32;
            var px = new Color32[size * size];
            int w = size / across, h = size / rows;
            for (int y = 0; y < size; y++)
            {
                int row = y / h, iy = y % h;
                for (int x = 0; x < size; x++)
                {
                    int sx = (x + (row & 1) * w / 2) % size, col = sx / w, ix = sx % w;
                    float shade = 0.90f + UltimateParkTerrain.Hash(col, row, 680) * 0.20f;
                    Color c = UltimateParkTerrain.Hash(col, row, 681) < 0.22f ? new Color(0.56f, 0.52f, 0.47f) : new Color(0.54f, 0.55f, 0.56f);
                    float grain = 1f + (UltimateParkTerrain.Hash(x, y, 682) - 0.5f) * 0.12f + (Tiled(x / (float)size, y / (float)size, 90, 683) - 0.5f) * 0.10f;
                    int edge = Mathf.Min(Mathf.Min(ix, w - 1 - ix), Mathf.Min(iy, h - 1 - iy));
                    float f = shade * grain;
                    if (edge == 0) { c = new Color(0.27f, 0.27f, 0.25f); f = grain; }
                    else if (edge == 1) f *= (ix <= 1 || iy >= h - 2) ? 1.12f : 0.84f;
                    px[y * size + x] = Pack(c, f);
                }
            }
            return px;
        }
    }
}
