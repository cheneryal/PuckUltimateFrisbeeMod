using System;
using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // MESH BUILDING FOR THE PARK
    // =========================================================================
    // Everything in the park is flat-shaded and coloured through one small texture that holds every colour, so
    // whole chunks of trees, rocks and signs can share one mesh and one material. Nothing in here touches
    // Unity objects until Upload, so the shapes can be put together on a worker thread.
    // =========================================================================
    public sealed class ParkMesh
    {
        public readonly List<Vector3> V = new List<Vector3>(2048);
        public readonly List<Vector3> N = new List<Vector3>(2048);
        public readonly List<Vector2> U = new List<Vector2>(2048);

        private Vector3 _pos = Vector3.zero;
        private Quaternion _rot = Quaternion.identity;
        private Vector3 _scale = Vector3.one;
        private bool _plain = true;

        public int Triangles => V.Count / 3;
        public bool IsEmpty => V.Count == 0;

        public void Clear()
        {
            V.Clear();
            N.Clear();
            U.Clear();
            Reset();
        }

        // ---------------------------------------------------------------------
        // PLACEMENT
        // ---------------------------------------------------------------------
        public ParkMesh At(Vector3 position, Quaternion rotation, float scale = 1f)
        {
            return At(position, rotation, new Vector3(scale, scale, scale));
        }

        public ParkMesh At(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            _pos = position;
            _rot = rotation;
            _scale = scale;
            _plain = false;
            return this;
        }

        public ParkMesh Reset()
        {
            _pos = Vector3.zero;
            _rot = Quaternion.identity;
            _scale = Vector3.one;
            _plain = true;
            return this;
        }

        public Vector3 Place(Vector3 p)
        {
            if (_plain) return p;
            return _pos + _rot * new Vector3(p.x * _scale.x, p.y * _scale.y, p.z * _scale.z);
        }

        public static Quaternion Yaw(float degrees)
        {
            float half = degrees * Mathf.Deg2Rad * 0.5f;
            return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
        }

        // ---------------------------------------------------------------------
        // COLOURS
        // ---------------------------------------------------------------------
        public const int PaletteWidth = 256;
        public const int PaletteHeight = 128;

        /// <summary>Where a colour sits in the palette texture (5 bits per channel).</summary>
        public static Vector2 Uv(Color c)
        {
            int r = Mathf.Clamp((int)(c.r * 31f + 0.5f), 0, 31);
            int g = Mathf.Clamp((int)(c.g * 31f + 0.5f), 0, 31);
            int b = Mathf.Clamp((int)(c.b * 31f + 0.5f), 0, 31);
            int i = (r << 10) | (g << 5) | b;
            return new Vector2(((i & 255) + 0.5f) / PaletteWidth, ((i >> 8) + 0.5f) / PaletteHeight);
        }

        public static Color32[] PalettePixels()
        {
            var pixels = new Color32[PaletteWidth * PaletteHeight];
            for (int i = 0; i < pixels.Length; i++)
            {
                int r = (i >> 10) & 31, g = (i >> 5) & 31, b = i & 31;
                pixels[i] = new Color32((byte)(r * 255 / 31), (byte)(g * 255 / 31), (byte)(b * 255 / 31), 255);
            }
            return pixels;
        }

        public static Color Shade(Color c, float f)
        {
            return new Color(Mathf.Clamp01(c.r * f), Mathf.Clamp01(c.g * f), Mathf.Clamp01(c.b * f), 1f);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);
        }

        // ---------------------------------------------------------------------
        // FACES. Corners go clockwise when seen from the front.
        // ---------------------------------------------------------------------
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 uv)
        {
            a = Place(a);
            b = Place(b);
            c = Place(c);
            AddPlaced(a, b, c, uv);
        }

        private void AddPlaced(Vector3 a, Vector3 b, Vector3 c, Vector2 uv)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            float len = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (len < 1e-9f) return;
            n /= len;
            V.Add(a); V.Add(b); V.Add(c);
            N.Add(n); N.Add(n); N.Add(n);
            U.Add(uv); U.Add(uv); U.Add(uv);
        }

        /// <summary>A triangle lit as if it faced a given way, for grass and leaves.</summary>
        public void TriLit(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Vector2 uv)
        {
            V.Add(Place(a)); V.Add(Place(b)); V.Add(Place(c));
            N.Add(normal); N.Add(normal); N.Add(normal);
            U.Add(uv); U.Add(uv); U.Add(uv);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uv)
        {
            Tri(a, b, c, uv);
            Tri(a, c, d, uv);
        }

        // ---------------------------------------------------------------------
        // SOLIDS
        // ---------------------------------------------------------------------
        public void Box(Vector3 center, Vector3 size, Color color)
        {
            Box(center, size, Quaternion.identity, color);
        }

        public void Box(Vector3 center, Vector3 size, Quaternion turn, Color color)
        {
            Vector3 h = size * 0.5f;
            Vector3 x = turn * new Vector3(h.x, 0f, 0f), y = turn * new Vector3(0f, h.y, 0f), z = turn * new Vector3(0f, 0f, h.z);
            Vector2 uv = Uv(color);
            Vector3 p000 = center - x - y - z, p100 = center + x - y - z, p010 = center - x + y - z, p110 = center + x + y - z;
            Vector3 p001 = center - x - y + z, p101 = center + x - y + z, p011 = center - x + y + z, p111 = center + x + y + z;
            Quad(p010, p011, p111, p110, uv); // top
            Quad(p001, p000, p100, p101, uv); // bottom
            Quad(p000, p010, p110, p100, uv); // -z
            Quad(p101, p111, p011, p001, uv); // +z
            Quad(p001, p011, p010, p000, uv); // -x
            Quad(p100, p110, p111, p101, uv); // +x
        }

        /// <summary>A beam from a to b with a rectangular section.</summary>
        public void Beam(Vector3 a, Vector3 b, float width, float height, Color color)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector3 up = Mathf.Abs(d.y) > len * 0.98f ? Vector3.forward : Vector3.up;
            Box((a + b) * 0.5f, new Vector3(width, height, len), Look(d / len, up), color);
        }

        /// <summary>Quaternion.LookRotation in plain maths, so that it also runs on a worker thread.</summary>
        public static Quaternion Look(Vector3 forward, Vector3 up)
        {
            Vector3 f = forward.normalized;
            Vector3 r = Vector3.Cross(up, f).normalized;
            if (r.sqrMagnitude < 0.5f) r = Vector3.right;
            Vector3 u = Vector3.Cross(f, r);
            float m00 = r.x, m01 = u.x, m02 = f.x, m10 = r.y, m11 = u.y, m12 = f.y, m20 = r.z, m21 = u.z, m22 = f.z;
            float t = m00 + m11 + m22;
            Quaternion q;
            if (t > 0f)
            {
                float s = Mathf.Sqrt(t + 1f) * 2f;
                q = new Quaternion((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = Mathf.Sqrt(1f + m00 - m11 - m22) * 2f;
                q = new Quaternion(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
            }
            else if (m11 > m22)
            {
                float s = Mathf.Sqrt(1f + m11 - m00 - m22) * 2f;
                q = new Quaternion((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
            }
            else
            {
                float s = Mathf.Sqrt(1f + m22 - m00 - m11) * 2f;
                q = new Quaternion((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
            }
            return q;
        }

        /// <summary>A round bar that can get thinner: trunks, posts, pipes.</summary>
        public void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, Color color, bool capA = false, bool capB = false, float spin = 0f)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-6f) return;
            Quaternion q = Look(d / len, Mathf.Abs(d.y) > len * 0.98f ? Vector3.forward : Vector3.up);
            Vector3 x = q * Vector3.right, y = q * Vector3.up;
            Vector2 uv = Uv(color);
            for (int i = 0; i < sides; i++)
            {
                float a0 = (i + spin) * Mathf.PI * 2f / sides, a1 = (i + 1 + spin) * Mathf.PI * 2f / sides;
                Vector3 d0 = x * Mathf.Cos(a0) + y * Mathf.Sin(a0), d1 = x * Mathf.Cos(a1) + y * Mathf.Sin(a1);
                Vector3 p0 = a + d0 * ra, p1 = a + d1 * ra, q0 = b + d0 * rb, q1 = b + d1 * rb;
                Tri(p0, p1, q1, uv);
                if (rb > 1e-5f) Tri(p0, q1, q0, uv);
                if (capA && ra > 1e-5f) Tri(a, p1, p0, uv);
                if (capB && rb > 1e-5f) Tri(b, q0, q1, uv);
            }
        }

        public void Post(Vector3 foot, float height, float r0, float r1, int sides, Color color, bool top = true)
        {
            Tube(foot, foot + Vector3.up * height, r0, r1, sides, color, false, top);
        }

        /// <summary>A flat disc facing up.</summary>
        public void Plate(Vector3 center, float radius, int sides, Color color, bool faceDown = false)
        {
            Vector2 uv = Uv(color);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 p0 = center + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * radius;
                Vector3 p1 = center + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * radius;
                if (faceDown) Tri(center, p0, p1, uv);
                else Tri(center, p1, p0, uv);
            }
        }

        /// <summary>A ring of wire, or a chain link with a stretched section.</summary>
        public void Ring(Vector3 center, Vector3 axisX, Vector3 axisY, float wire, int around, int sides, Color color)
        {
            Vector2 uv = Uv(color);
            Vector3 normal = Vector3.Cross(axisX, axisY).normalized;
            for (int i = 0; i < around; i++)
            {
                float a0 = i * Mathf.PI * 2f / around, a1 = (i + 1) * Mathf.PI * 2f / around;
                Vector3 c0 = axisX * Mathf.Cos(a0) + axisY * Mathf.Sin(a0), c1 = axisX * Mathf.Cos(a1) + axisY * Mathf.Sin(a1);
                Vector3 o0 = c0.normalized, o1 = c1.normalized;
                for (int j = 0; j < sides; j++)
                {
                    float b0 = j * Mathf.PI * 2f / sides, b1 = (j + 1) * Mathf.PI * 2f / sides;
                    Vector3 p00 = center + c0 + (o0 * Mathf.Cos(b0) + normal * Mathf.Sin(b0)) * wire;
                    Vector3 p01 = center + c0 + (o0 * Mathf.Cos(b1) + normal * Mathf.Sin(b1)) * wire;
                    Vector3 p10 = center + c1 + (o1 * Mathf.Cos(b0) + normal * Mathf.Sin(b0)) * wire;
                    Vector3 p11 = center + c1 + (o1 * Mathf.Cos(b1) + normal * Mathf.Sin(b1)) * wire;
                    Tri(p00, p10, p11, uv);
                    Tri(p00, p11, p01, uv);
                }
            }
        }

        /// <summary>A short upright pipe seen from outside and inside, for bands and bowls.</summary>
        public void Band(Vector3 bottom, float height, float r0, float r1, float thickness, int sides, Color outside, Color inside)
        {
            Vector2 uo = Uv(outside), ui = Uv(inside);
            Vector3 up = Vector3.up * height;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 a = bottom + d0 * r0, b = bottom + d1 * r0, c = bottom + up + d1 * r1, d = bottom + up + d0 * r1;
                Vector3 ia = bottom + d0 * (r0 - thickness), ib = bottom + d1 * (r0 - thickness);
                Vector3 ic = bottom + up + d1 * (r1 - thickness), id = bottom + up + d0 * (r1 - thickness);
                Quad(b, a, d, c, uo);
                Quad(ia, ib, ic, id, ui);
                Quad(d, id, ic, c, uo);
                Quad(a, b, ib, ia, uo);
            }
        }

        // ---------------------------------------------------------------------
        // ROUND, IRREGULAR THINGS: rocks, bushes, leafy crowns
        // ---------------------------------------------------------------------
        private static readonly Vector3[] _icoV;
        private static readonly int[] _icoT;
        private static readonly Vector3[] _ico2V;
        private static readonly int[] _ico2T;

        static ParkMesh()
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            int[] f =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };
            _icoV = v.ToArray();
            _icoT = f;

            var mid = new Dictionary<int, int>();
            var f2 = new List<int>(240);
            int Middle(int a, int b)
            {
                int key = a < b ? a * 1000 + b : b * 1000 + a;
                if (mid.TryGetValue(key, out int m)) return m;
                v.Add(((v[a] + v[b]) * 0.5f).normalized);
                mid[key] = v.Count - 1;
                return v.Count - 1;
            }
            for (int i = 0; i < f.Length; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
                f2.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            _ico2V = v.ToArray();
            _ico2T = f2.ToArray();
        }

        /// <summary>A lumpy ball. fine: 80 faces instead of 20. floor: nothing goes below this height.</summary>
        public void Blob(Vector3 center, Vector3 radius, bool fine, float lumps, int seed, Color top, Color bottom, float floor = -1000f)
        {
            Vector3[] v = fine ? _ico2V : _icoV;
            int[] t = fine ? _ico2T : _icoT;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = Lump(v[t[i]], t[i], lumps, seed), b = Lump(v[t[i + 1]], t[i + 1], lumps, seed), c = Lump(v[t[i + 2]], t[i + 2], lumps, seed);
                float high = (v[t[i]].y + v[t[i + 1]].y + v[t[i + 2]].y) / 3f;
                float vary = 0.93f + UltimateParkTerrain.Hash(i, seed, 3) * 0.14f;
                Color color = Shade(Mix(bottom, top, Mathf.Clamp01(high * 0.6f + 0.5f)), vary);
                a = center + Vector3.Scale(a, radius);
                b = center + Vector3.Scale(b, radius);
                c = center + Vector3.Scale(c, radius);
                if (a.y < floor) a.y = floor;
                if (b.y < floor) b.y = floor;
                if (c.y < floor) c.y = floor;
                Tri(a, b, c, Uv(color));
            }
        }

        /// <summary>The corners and faces of a plain ball with 20 faces.</summary>
        public static void Ball(out Vector3[] corners, out int[] faces)
        {
            corners = _icoV;
            faces = _icoT;
        }

        private static Vector3 Lump(Vector3 p, int index, float lumps, int seed)
        {
            return p * (1f + (UltimateParkTerrain.Hash(index, seed, 7) - 0.5f) * 2f * lumps);
        }

        // ---------------------------------------------------------------------
        // COPIES
        // ---------------------------------------------------------------------
        /// <summary>Adds a finished shape, turned about the vertical and scaled.</summary>
        public void Stamp(ParkMesh shape, Vector3 position, float yawDegrees, float scaleXZ, float scaleY)
        {
            float a = yawDegrees * Mathf.Deg2Rad, s = Mathf.Sin(a), c = Mathf.Cos(a);
            List<Vector3> sv = shape.V, sn = shape.N;
            for (int i = 0; i < sv.Count; i++)
            {
                Vector3 p = sv[i], n = sn[i];
                float px = p.x * scaleXZ, pz = p.z * scaleXZ;
                V.Add(new Vector3(position.x + px * c + pz * s, position.y + p.y * scaleY, position.z - px * s + pz * c));
                N.Add(new Vector3(n.x * c + n.z * s, n.y, -n.x * s + n.z * c));
            }
            U.AddRange(shape.U);
        }
    }

    // =========================================================================
    // FROM SHAPES TO A UNITY MESH
    // =========================================================================
    /// <summary>
    /// One mesh with a part per material. Put together on a worker thread; only Upload needs the main thread.
    /// </summary>
    public sealed class ParkPack
    {
        private Vector3[] _v, _n;
        private Vector2[] _u;
        private int[] _index;           // null: the corners follow each other
        private int[] _start, _count;
        public int[] Materials;         // which material of the palette each part uses

        private static int[] _sequence = new int[0];

        public bool IsEmpty => Materials.Length == 0;
        public int Triangles { get; private set; }

        public static ParkPack From(params ParkMesh[] parts)
        {
            var pack = new ParkPack();
            int total = 0, used = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null || parts[i].IsEmpty) continue;
                total += parts[i].V.Count;
                used++;
            }
            pack.Reserve(total, used);
            int at = 0, k = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null || parts[i].IsEmpty) continue;
                parts[i].V.CopyTo(pack._v, at);
                parts[i].N.CopyTo(pack._n, at);
                parts[i].U.CopyTo(pack._u, at);
                pack.Materials[k] = i;
                pack._start[k] = at;
                pack._count[k++] = parts[i].V.Count;
                at += parts[i].V.Count;
            }
            pack.Triangles = total / 3;
            return pack;
        }

        public static ParkPack From(ParkGround.Sheet[] sheets)
        {
            var pack = new ParkPack();
            int total = 0, used = 0, corners = 0;
            for (int i = 0; i < sheets.Length; i++)
            {
                if (sheets[i].I.Count == 0) continue;
                total += sheets[i].V.Count;
                corners += sheets[i].I.Count;
                used++;
            }
            pack.Reserve(total, used);
            pack._index = new int[corners];
            int at = 0, ci = 0, k = 0;
            for (int i = 0; i < sheets.Length; i++)
            {
                if (sheets[i].I.Count == 0) continue;
                sheets[i].V.CopyTo(pack._v, at);
                sheets[i].N.CopyTo(pack._n, at);
                sheets[i].U.CopyTo(pack._u, at);
                pack.Materials[k] = i;
                pack._start[k] = ci;
                pack._count[k++] = sheets[i].I.Count;
                for (int c = 0; c < sheets[i].I.Count; c++) pack._index[ci++] = sheets[i].I[c] + at;
                at += sheets[i].V.Count;
            }
            pack.Triangles = corners / 3;
            return pack;
        }

        private void Reserve(int vertices, int parts)
        {
            _v = new Vector3[vertices];
            _n = new Vector3[vertices];
            _u = new Vector2[vertices];
            Materials = new int[parts];
            _start = new int[parts];
            _count = new int[parts];
        }

        public Mesh Upload(string name)
        {
            var mesh = new Mesh { name = name };
            if (_v.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(_v);
            mesh.SetNormals(_n);
            mesh.SetUVs(0, _u);
            int[] index = _index;
            if (index == null)
            {
                if (_sequence.Length < _v.Length)
                {
                    _sequence = new int[Mathf.NextPowerOfTwo(_v.Length)];
                    for (int i = 0; i < _sequence.Length; i++) _sequence[i] = i;
                }
                index = _sequence;
            }
            mesh.subMeshCount = Materials.Length;
            for (int i = 0; i < Materials.Length; i++)
                mesh.SetIndices(index, _start[i], _count[i], MeshTopology.Triangles, i, false);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    // =========================================================================
    // TREES AND SMALL PLANTS
    // =========================================================================
    public static class ParkPlants
    {
        public const int Cedar = 0;
        public const int Fir = 1;
        public const int Maple = 2;
        public const int Birch = 3;
        public const int Giant = 4;
        public const int Kinds = 5;
        public const int Variants = 4;

        // Sizes at scale 1: trunk radius, height, where the branches start, radius of the crown
        public static readonly float[] TrunkRadius = { 0.30f, 0.26f, 0.27f, 0.16f, 0.62f };
        public static readonly float[] Height = { 11.5f, 14.5f, 8.6f, 9.0f, 21.0f };
        public static readonly float[] CrownLow = { 2.5f, 4.2f, 2.9f, 3.1f, 8.2f };
        public static readonly float[] CrownRadius = { 3.1f, 2.3f, 2.9f, 2.0f, 4.6f };

        private static readonly Color BarkCedar = new Color(0.42f, 0.27f, 0.19f);
        private static readonly Color BarkFir = new Color(0.36f, 0.27f, 0.22f);
        private static readonly Color BarkMaple = new Color(0.40f, 0.33f, 0.27f);
        private static readonly Color BarkBirch = new Color(0.86f, 0.86f, 0.82f);

        private static readonly Color[] ConiferGreens =
        {
            new Color(0.17f, 0.37f, 0.25f), new Color(0.15f, 0.34f, 0.24f), new Color(0.20f, 0.40f, 0.24f), new Color(0.16f, 0.38f, 0.29f)
        };
        private static readonly Color[] MapleTops =
        {
            new Color(0.33f, 0.60f, 0.22f), new Color(0.40f, 0.64f, 0.23f), new Color(0.84f, 0.36f, 0.16f), new Color(0.29f, 0.55f, 0.24f)
        };
        private static readonly Color[] BirchTops =
        {
            new Color(0.55f, 0.72f, 0.25f), new Color(0.60f, 0.74f, 0.28f), new Color(0.50f, 0.70f, 0.27f), new Color(0.78f, 0.74f, 0.24f)
        };

        public static Color LeafColor(int kind, int variant)
        {
            return (kind == Maple ? MapleTops : kind == Birch ? BirchTops : ConiferGreens)[variant % Variants];
        }

        // [kind][variant][lod]
        private static ParkMesh[][][] _trees;

        public static ParkMesh Tree(int kind, int variant, int lod)
        {
            EnsureShapes();
            return _trees[kind][variant % Variants][lod];
        }

        public static void EnsureShapes()
        {
            if (_trees != null) return;
            var all = new ParkMesh[Kinds][][];
            for (int k = 0; k < Kinds; k++)
            {
                all[k] = new ParkMesh[Variants][];
                for (int v = 0; v < Variants; v++)
                {
                    all[k][v] = new ParkMesh[3];
                    for (int lod = 0; lod < 3; lod++)
                    {
                        var m = new ParkMesh();
                        if (k == Maple || k == Birch) Leafy(m, k, v, lod);
                        else Conifer(m, k, v, lod);
                        all[k][v][lod] = m;
                    }
                }
            }
            _trees = all;
        }

        private static float H(int a, int b, int seed) => UltimateParkTerrain.Hash(a, b, seed);

        private static void Conifer(ParkMesh m, int kind, int variant, int lod)
        {
            float height = Height[kind], low = CrownLow[kind], radius = CrownRadius[kind], trunk = TrunkRadius[kind];
            Color bark = kind == Fir ? BarkFir : BarkCedar;
            Color green = LeafColor(kind, variant);
            int seed = kind * 10 + variant;
            float leanX = (H(seed, 1, 90) - 0.5f) * 0.5f, leanZ = (H(seed, 2, 90) - 0.5f) * 0.5f;

            // Trunk, with the flared foot of an old cedar
            int sides = lod == 0 ? (kind == Giant ? 11 : 8) : lod == 1 ? 6 : 4;
            Vector3 top = new Vector3(leanX, height * 0.86f, leanZ);
            if (lod == 0)
            {
                Vector3 knee = new Vector3(0f, trunk * 2.6f, 0f);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    float f0 = trunk * (1.35f + H(i, seed, 91) * 0.75f), f1 = trunk * (1.35f + H((i + 1) % sides, seed, 91) * 0.75f);
                    Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                    Vector2 uv = ParkMesh.Uv(ParkMesh.Shade(bark, 0.80f + H(i, seed, 92) * 0.34f));
                    m.Quad(d1 * f1 - Vector3.up * 0.7f, d0 * f0 - Vector3.up * 0.7f, knee + d0 * trunk, knee + d1 * trunk, uv);
                    Vector3 mid0 = Vector3.Lerp(knee, top, 0.45f) + d0 * trunk * 0.72f, mid1 = Vector3.Lerp(knee, top, 0.45f) + d1 * trunk * 0.72f;
                    m.Quad(knee + d1 * trunk, knee + d0 * trunk, mid0, mid1, ParkMesh.Uv(ParkMesh.Shade(bark, 0.84f + H(i, seed, 93) * 0.30f)));
                    m.Quad(mid1, mid0, top + d0 * trunk * 0.2f, top + d1 * trunk * 0.2f, ParkMesh.Uv(ParkMesh.Shade(bark, 0.84f + H(i, seed, 94) * 0.24f)));
                }
                // Dead stubs under the crown
                int stubs = kind == Giant ? 7 : 3;
                for (int i = 0; i < stubs; i++)
                {
                    float y = Mathf.Lerp(1.5f, low, (i + 0.7f) / stubs), a = H(i, seed, 95) * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(a), 0.25f, Mathf.Sin(a));
                    m.Tube(Vector3.up * y + dir * trunk * 0.6f, Vector3.up * y + dir * (trunk + 0.35f + H(i, seed, 96) * 0.4f), 0.05f, 0.015f, 4, ParkMesh.Shade(bark, 0.8f));
                }
            }
            else
            {
                m.Tube(new Vector3(0f, -0.6f, 0f), Vector3.Lerp(Vector3.zero, top, lod == 1 ? 0.8f : 0.5f), trunk * 1.12f, trunk * 0.55f, sides, bark);
            }

            // Branches in drooping tiers
            int tiers = lod == 0 ? (kind == Fir ? 8 : kind == Giant ? 8 : 6) : lod == 1 ? (kind == Fir ? 5 : 4) : 3;
            for (int t = 0; t < tiers; t++)
            {
                float f = t / (float)tiers;
                float y = Mathf.Lerp(low, height, f * (kind == Fir ? 0.95f : 0.92f));
                float next = Mathf.Lerp(low, height, Mathf.Min(1f, (t + 1f) / tiers));
                float r = radius * Mathf.Pow(1f - f, kind == Fir ? 0.72f : 0.85f) * (0.93f + H(t, seed, 97) * 0.14f);
                if (t == 0 && lod < 2) r *= 0.9f;
                float tall = (next - y) * (lod == 2 ? 1.75f : 1.9f) + 0.35f;
                Vector3 mid = new Vector3(leanX, 0f, leanZ) * (y / height);
                int points = lod == 0 ? (kind == Giant ? 11 : 9) - (t > tiers / 2 ? 2 : 0) : lod == 1 ? 7 : 5;
                float shade = 0.86f + f * 0.34f;
                Tier(m, mid + Vector3.up * y, r, tall, points, lod == 0, seed * 31 + t, ParkMesh.Shade(green, shade), ParkMesh.Shade(green, 0.55f), lod < 2);
            }
        }

        /// <summary>One skirt of branches: a pointed cone whose rim runs out and in, with the tips hanging lower.</summary>
        private static void Tier(ParkMesh m, Vector3 center, float r, float tall, int points, bool jagged, int seed, Color top, Color under, bool closed)
        {
            int n = jagged ? points * 2 : points;
            float turn = H(seed, 5, 98) * Mathf.PI * 2f;
            Vector3 apex = center + Vector3.up * tall;
            Vector3 inner = center + Vector3.up * (tall * 0.22f);
            Vector3 first = Vector3.zero, last = Vector3.zero;
            for (int i = 0; i <= n; i++)
            {
                int k = i % n;
                float a = turn + k * Mathf.PI * 2f / n;
                bool tip = !jagged || (k & 1) == 0;
                float rr = r * (tip ? 0.94f + H(k, seed, 99) * 0.16f : 0.66f + H(k, seed, 99) * 0.10f);
                float yy = jagged ? (tip ? -0.16f * r - H(k, seed, 100) * 0.10f * r : 0.10f * r) : -0.06f * r;
                Vector3 p = center + new Vector3(Mathf.Cos(a) * rr, yy, Mathf.Sin(a) * rr);
                if (i == 0) { first = p; last = p; continue; }
                if (i == n) p = first;
                float vary = 0.90f + H(k, seed, 101) * 0.20f;
                m.Tri(apex, p, last, ParkMesh.Uv(ParkMesh.Shade(top, vary)));
                if (closed) m.Tri(inner, last, p, ParkMesh.Uv(ParkMesh.Shade(under, vary)));
                last = p;
            }
        }

        private static void Leafy(ParkMesh m, int kind, int variant, int lod)
        {
            float height = Height[kind], low = CrownLow[kind], radius = CrownRadius[kind], trunk = TrunkRadius[kind];
            bool birch = kind == Birch;
            Color bark = birch ? BarkBirch : BarkMaple;
            Color top = LeafColor(kind, variant), under = ParkMesh.Shade(top, 0.62f);
            int seed = 200 + kind * 10 + variant;
            int sides = lod == 0 ? 8 : lod == 1 ? 5 : 4;

            Vector3 fork = new Vector3((H(seed, 1, 90) - 0.5f) * 0.6f, low * 0.95f, (H(seed, 2, 90) - 0.5f) * 0.6f);
            m.Tube(new Vector3(0f, -0.6f, 0f), fork, trunk * 1.25f, trunk * 0.72f, sides, bark);
            if (birch && lod == 0)
            {
                for (int i = 0; i < 9; i++)
                {
                    float y = 0.3f + i * 0.33f, a = H(i, seed, 91) * Mathf.PI * 2f;
                    Vector3 c = Vector3.Lerp(Vector3.zero, fork, y / fork.y);
                    c.y = y;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    m.Box(c + d * trunk * 0.93f, new Vector3(0.16f, 0.035f, 0.06f), ParkMesh.Look(d, Vector3.up), new Color(0.16f, 0.15f, 0.14f));
                }
            }

            int limbs = birch ? 3 : 5;
            int blobs = lod == 0 ? limbs + 2 : lod == 1 ? 4 : 2;
            for (int i = 0; i < blobs; i++)
            {
                float a = (i / (float)limbs + H(i, seed, 92) * 0.15f) * Mathf.PI * 2f;
                bool crown = i >= blobs - (lod == 2 ? 1 : 2);
                float outR = crown ? radius * 0.15f : radius * 0.55f;
                float y = crown ? Mathf.Lerp(low, height, 0.62f + 0.13f * (blobs - 1 - i)) : Mathf.Lerp(low, height, 0.28f + H(i, seed, 93) * 0.22f);
                if (lod == 2) { y = Mathf.Lerp(low, height, i == 0 ? 0.34f : 0.68f); outR = 0f; }
                Vector3 c = new Vector3(Mathf.Cos(a) * outR, y, Mathf.Sin(a) * outR);
                float size = radius * (crown ? 0.66f : 0.58f) * (0.92f + H(i, seed, 94) * 0.2f);
                if (lod == 2) size = radius * (i == 0 ? 0.98f : 0.74f);
                if (birch) size *= 0.95f;
                Vector3 r = new Vector3(size, size * (birch ? 1.25f : 0.86f), size);
                if (lod == 0 && !crown)
                    m.Tube(fork, c - Vector3.up * r.y * 0.3f, trunk * 0.5f, trunk * 0.18f, 5, ParkMesh.Shade(bark, 0.9f));
                m.Blob(c, r, lod == 0, 0.13f, seed * 17 + i, top, under);
            }
            if (lod < 2) m.Tube(fork, new Vector3(fork.x * 0.6f, Mathf.Lerp(low, height, 0.7f), fork.z * 0.6f), trunk * (lod == 0 ? 0.62f : 0.70f), trunk * 0.16f, 5, bark);
        }

        // ---------------------------------------------------------------------
        // GROUND COVER
        // ---------------------------------------------------------------------
        public static void GrassTuft(ParkMesh leaves, Vector3 at, float size, int seed, Color color)
        {
            int blades = 7 + (int)(H(seed, 1, 110) * 4f);
            for (int i = 0; i < blades; i++)
            {
                float a = H(seed, i, 111) * Mathf.PI * 2f, lean = 0.25f + H(seed, i, 112) * 0.55f;
                float tall = size * (0.55f + H(seed, i, 113) * 0.7f), wide = 0.012f + size * 0.045f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), s = new Vector3(-d.z, 0f, d.x) * wide;
                Vector3 foot = at + d * size * (0.05f + 0.25f * H(seed, i, 115));
                leaves.TriLit(foot - s, foot + d * tall * lean + Vector3.up * tall, foot + s, Vector3.up,
                    ParkMesh.Uv(ParkMesh.Shade(color, 0.84f + H(seed, i, 114) * 0.36f)));
            }
        }

        public static void Fern(ParkMesh leaves, Vector3 at, float size, int seed)
        {
            Color green = new Color(0.30f, 0.55f, 0.20f);
            int fronds = 7 + (int)(H(seed, 1, 120) * 3f);
            for (int i = 0; i < fronds; i++)
            {
                float a = (i + H(seed, i, 121) * 0.6f) / fronds * Mathf.PI * 2f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), s = new Vector3(-d.z, 0f, d.x);
                float len = size * (0.8f + H(seed, i, 122) * 0.4f);
                Vector2 uv = ParkMesh.Uv(ParkMesh.Shade(green, 0.80f + H(seed, i, 123) * 0.4f));
                Vector3 p0 = at + Vector3.up * 0.02f, p1 = at + d * len * 0.42f + Vector3.up * len * 0.50f, p2 = at + d * len * 0.82f + Vector3.up * len * 0.48f, p3 = at + d * len * 1.10f + Vector3.up * len * 0.26f;
                Vector3 lit = (Vector3.up * 1.6f + d).normalized;
                float w = len * 0.17f;
                leaves.TriLit(p0, p1 - s * w, p1 + s * w, lit, uv);
                leaves.TriLit(p1 - s * w, p2 - s * w * 0.8f, p1 + s * w, lit, uv);
                leaves.TriLit(p1 + s * w, p2 - s * w * 0.8f, p2 + s * w * 0.8f, lit, uv);
                leaves.TriLit(p2 - s * w * 0.8f, p3, p2 + s * w * 0.8f, lit, uv);
            }
        }

        public static void Flower(ParkMesh leaves, Vector3 at, float size, int seed)
        {
            Color[] petals =
            {
                new Color(0.96f, 0.96f, 0.92f), new Color(0.98f, 0.82f, 0.20f), new Color(0.55f, 0.36f, 0.86f), new Color(0.95f, 0.42f, 0.55f)
            };
            // Neighbours flower in the same colour
            int patch = (int)(UltimateParkTerrain.Noise(at.x / 9f, at.z / 9f, 130) * 3.99f);
            Vector2 petal = ParkMesh.Uv(petals[Mathf.Clamp(patch, 0, 3)]);
            Vector2 heart = ParkMesh.Uv(patch == 1 ? new Color(0.55f, 0.32f, 0.10f) : new Color(0.98f, 0.76f, 0.16f));
            Vector2 stem = ParkMesh.Uv(new Color(0.30f, 0.55f, 0.20f));
            Vector3 lean = new Vector3(H(seed, 1, 131) - 0.5f, 0f, H(seed, 2, 131) - 0.5f) * size * 0.5f;
            Vector3 head = at + Vector3.up * size + lean;
            leaves.TriLit(at - Vector3.right * 0.012f, head, at + Vector3.right * 0.012f, Vector3.up, stem);
            float r = size * 0.22f + 0.02f;
            for (int i = 0; i < 5; i++)
            {
                float a = i * Mathf.PI * 0.4f + seed, b = a + 0.95f;
                leaves.TriLit(head, head + new Vector3(Mathf.Cos(a) * r, r * 0.25f, Mathf.Sin(a) * r), head + new Vector3(Mathf.Cos(b) * r, r * 0.25f, Mathf.Sin(b) * r), Vector3.up, petal);
            }
            float h = r * 0.34f;
            leaves.TriLit(head + new Vector3(-h, 0.012f, -h), head + new Vector3(0f, 0.012f, h), head + new Vector3(h, 0.012f, -h), Vector3.up, heart);
        }

        public static void Reeds(ParkMesh solid, ParkMesh leaves, Vector3 at, float size, int seed)
        {
            int n = 5 + (int)(H(seed, 1, 140) * 5f);
            for (int i = 0; i < n; i++)
            {
                float a = H(seed, i, 141) * Mathf.PI * 2f, r = 0.10f + H(seed, i, 142) * 0.35f, tall = size * (0.7f + H(seed, i, 143) * 0.5f);
                Vector3 foot = at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                Vector3 tip = foot + new Vector3((H(seed, i, 144) - 0.5f) * 0.3f, tall, (H(seed, i, 145) - 0.5f) * 0.3f);
                Vector3 s = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)) * 0.03f;
                leaves.TriLit(foot - s, tip, foot + s, Vector3.up, ParkMesh.Uv(ParkMesh.Shade(new Color(0.42f, 0.58f, 0.24f), 0.85f + H(seed, i, 146) * 0.3f)));
                if ((i & 1) == 0)
                    solid.Tube(Vector3.Lerp(foot, tip, 0.80f), Vector3.Lerp(foot, tip, 1.02f), 0.035f, 0.03f, 5, new Color(0.40f, 0.25f, 0.14f), true, true);
            }
        }

        public static void Mushrooms(ParkMesh solid, Vector3 at, int seed)
        {
            bool red = H(seed, 0, 150) < 0.35f;
            Color cap = red ? new Color(0.82f, 0.16f, 0.12f) : new Color(0.72f, 0.52f, 0.33f);
            int n = 2 + (int)(H(seed, 1, 150) * 3f);
            for (int i = 0; i < n; i++)
            {
                float a = H(seed, i, 151) * Mathf.PI * 2f, r = i * 0.11f, s = 0.07f + H(seed, i, 152) * 0.08f;
                Vector3 foot = at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                solid.Tube(foot - Vector3.up * 0.03f, foot + Vector3.up * s * 1.3f, s * 0.28f, s * 0.22f, 6, new Color(0.93f, 0.89f, 0.80f));
                solid.Tube(foot + Vector3.up * s * 1.2f, foot + Vector3.up * s * 1.6f, s, s * 0.72f, 7, cap, true);
                solid.Tube(foot + Vector3.up * s * 1.6f, foot + Vector3.up * s * 1.9f, s * 0.72f, 0f, 7, ParkMesh.Shade(cap, 1.1f));
                if (red)
                    for (int k = 0; k < 4; k++)
                    {
                        float b = k * 1.7f + seed;
                        solid.Box(foot + new Vector3(Mathf.Cos(b) * s * 0.6f, s * 1.68f, Mathf.Sin(b) * s * 0.6f), Vector3.one * s * 0.18f, Color.white);
                    }
            }
        }

        public static void Rock(ParkMesh solid, Vector3 at, float size, int seed, bool fine)
        {
            float g = 0.44f + H(seed, 1, 160) * 0.16f;
            Color top = new Color(g * 1.12f, g * 1.12f, g * 1.10f), bottom = new Color(g * 0.68f, g * 0.69f, g * 0.72f);
            if (H(seed, 2, 160) < 0.4f) top = ParkMesh.Mix(top, new Color(0.38f, 0.50f, 0.26f), 0.45f); // moss
            Vector3 r = new Vector3(size * (0.8f + H(seed, 3, 160) * 0.5f), size * (0.5f + H(seed, 4, 160) * 0.35f), size * (0.8f + H(seed, 5, 160) * 0.5f));
            solid.Blob(at + Vector3.up * r.y * 0.35f, r, fine, 0.20f, seed, top, bottom);
        }

        public static void Stump(ParkMesh solid, Vector3 at, float r, float tall, int seed)
        {
            Color bark = ParkMesh.Shade(BarkCedar, 0.95f), wood = new Color(0.80f, 0.62f, 0.40f);
            solid.Tube(at - Vector3.up * 0.3f, at + Vector3.up * tall * 0.4f, r * 1.5f, r * 1.05f, 9, ParkMesh.Shade(bark, 0.85f));
            solid.Tube(at + Vector3.up * tall * 0.4f, at + Vector3.up * tall, r * 1.05f, r, 9, bark);
            Vector3 top = at + Vector3.up * tall;
            solid.Plate(top, r, 9, bark);
            for (int i = 0; i < 4; i++)
                solid.Plate(top + Vector3.up * (0.006f + i * 0.004f), r * (0.88f - i * 0.21f), 9, ParkMesh.Shade(wood, (i & 1) == 0 ? 1f : 0.82f));
        }

        public static void Log(ParkMesh solid, Vector3 a, Vector3 b, float r, int seed, bool bleached)
        {
            Color bark = bleached ? new Color(0.74f, 0.68f, 0.58f) : ParkMesh.Shade(BarkFir, 1.05f);
            Color wood = bleached ? new Color(0.84f, 0.78f, 0.66f) : new Color(0.80f, 0.62f, 0.40f);
            Vector3 d = (b - a).normalized;
            Vector3 mid = Vector3.Lerp(a, b, 0.5f) + Vector3.up * r * 0.15f;
            solid.Tube(a, mid, r, r * 0.92f, 9, bark);
            solid.Tube(mid, b, r * 0.92f, r * 0.80f, 9, ParkMesh.Shade(bark, 0.94f));
            for (int k = 0; k < 2; k++)
            {
                Vector3 c = k == 0 ? a : b, n = k == 0 ? -d : d;
                float rr = k == 0 ? r : r * 0.80f;
                for (int i = 0; i < 3; i++)
                    solid.Tube(c, c + n * (0.004f + i * 0.004f), rr * (1f - i * 0.3f), rr * (1f - i * 0.3f), 9, ParkMesh.Shade(wood, (i & 1) == 0 ? 1f : 0.82f), false, true);
            }
            int stubs = 2 + (int)(H(seed, 1, 170) * 3f);
            for (int i = 0; i < stubs; i++)
            {
                Vector3 c = Vector3.Lerp(a, b, 0.2f + 0.6f * H(seed, i, 171));
                Vector3 side = new Vector3(-d.z, 0f, d.x) * (H(seed, i, 172) < 0.5f ? 1f : -1f) + Vector3.up * (0.4f + H(seed, i, 173));
                solid.Tube(c, c + side.normalized * (r + 0.18f + H(seed, i, 174) * 0.35f), r * 0.26f, r * 0.10f, 5, ParkMesh.Shade(bark, 0.9f), false, true);
            }
        }

        public static void Bush(ParkMesh solid, Vector3 at, float size, int seed, bool fine)
        {
            Color top = ParkMesh.Mix(new Color(0.27f, 0.50f, 0.22f), new Color(0.38f, 0.56f, 0.22f), H(seed, 1, 180)), under = ParkMesh.Shade(top, 0.55f);
            int n = 2 + (int)(H(seed, 2, 180) * 2.9f);
            for (int i = 0; i < n; i++)
            {
                float a = H(seed, i, 181) * Mathf.PI * 2f, r = i == 0 ? 0f : size * 0.6f, s = size * (0.62f + H(seed, i, 182) * 0.35f);
                solid.Blob(at + new Vector3(Mathf.Cos(a) * r, s * 0.45f, Mathf.Sin(a) * r), new Vector3(s, s * 0.8f, s), fine && i == 0, 0.16f, seed * 7 + i, top, under, -1000f);
            }
            if (fine && H(seed, 3, 180) < 0.35f) // salmonberries
                for (int i = 0; i < 7; i++)
                {
                    float a = i * 0.9f + seed, b = H(seed, i, 183);
                    solid.Blob(at + new Vector3(Mathf.Cos(a) * size * 0.72f, size * (0.35f + b * 0.55f), Mathf.Sin(a) * size * 0.72f), Vector3.one * 0.035f, false, 0f, i, new Color(0.95f, 0.35f, 0.20f), new Color(0.80f, 0.22f, 0.14f));
                }
        }
    }
}
