using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // BASKETS, SIGNS, FURNITURE AND LANDMARKS OF THE PARK
    // =========================================================================
    // Shapes only. Each one is drawn around its own origin with +z pointing where it faces. lod 0 is the full
    // version for standing next to it, 1 the simple one, 2 only what shows from far away.
    // =========================================================================
    public static class ParkProps
    {
        public static readonly Color Steel = new Color(0.62f, 0.65f, 0.68f);
        public static readonly Color DarkSteel = new Color(0.30f, 0.32f, 0.35f);
        public static readonly Color Wood = new Color(0.62f, 0.43f, 0.27f);
        public static readonly Color OldWood = new Color(0.52f, 0.42f, 0.33f);
        public static readonly Color DarkWood = new Color(0.36f, 0.25f, 0.17f);
        public static readonly Color Concrete = new Color(0.66f, 0.66f, 0.64f);
        public static readonly Color Stone = new Color(0.55f, 0.56f, 0.57f);
        public static readonly Color BridgeGreen = new Color(0.30f, 0.52f, 0.44f);
        public static readonly Color Cream = new Color(0.95f, 0.94f, 0.90f);
        public static readonly Color Red = new Color(0.80f, 0.20f, 0.16f);

        private static float H(int a, int b, int seed) => UltimateParkTerrain.Hash(a, b, seed);

        private static Vector3 Around(float degrees, float r, float y)
        {
            float a = degrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
        }

        // ---------------------------------------------------------------------
        // BASKET. h = height of the middle of the chains
        // ---------------------------------------------------------------------
        public const float TrayRadius = 0.77f;
        public const float BandRadius = 0.74f;
        public const float TrayFloor = -0.62f;
        public const float BandLow = 0.56f;

        public static void Basket(ParkMesh metal, ParkMesh solid, float h, int lod, Color band, bool withChains)
        {
            float tray = h + TrayFloor, low = h + BandLow;
            if (lod >= 1)
            {
                metal.Tube(new Vector3(0f, -0.2f, 0f), new Vector3(0f, h + 0.95f, 0f), 0.04f, 0.04f, 5, Steel);
                metal.Band(new Vector3(0f, tray, 0f), 0.24f, 0.72f, TrayRadius, 0.02f, 12, Steel, ParkMesh.Shade(Steel, 0.7f));
                metal.Plate(new Vector3(0f, tray + 0.02f, 0f), 0.72f, 12, ParkMesh.Shade(Steel, 0.62f));
                metal.Plate(new Vector3(0f, tray, 0f), 0.72f, 12, ParkMesh.Shade(Steel, 0.5f), true);
                solid.Band(new Vector3(0f, low, 0f), 0.17f, BandRadius, BandRadius, 0.02f, 14, band, ParkMesh.Shade(band, 0.7f));
                if (withChains)
                    metal.Tube(new Vector3(0f, low, 0f), new Vector3(0f, tray + 0.12f, 0f), 0.60f, 0.10f, 10, ParkMesh.Shade(Steel, 0.92f));
                Flag(solid, h, band, 1);
                return;
            }

            // Pole on a bolted foot
            metal.Tube(new Vector3(0f, -0.2f, 0f), new Vector3(0f, h + 0.95f, 0f), 0.036f, 0.036f, 12, Steel, false, true);
            metal.Tube(new Vector3(0f, -0.06f, 0f), new Vector3(0f, 0.03f, 0f), 0.17f, 0.17f, 14, DarkSteel, false, true);
            for (int i = 0; i < 4; i++)
                metal.Tube(Around(45f + i * 90f, 0.125f, 0.02f), Around(45f + i * 90f, 0.125f, 0.065f), 0.018f, 0.018f, 6, Steel, false, true);
            metal.Tube(new Vector3(0f, 0.03f, 0f), new Vector3(0f, 0.12f, 0f), 0.055f, 0.042f, 12, DarkSteel);

            // Tray: a wire bowl
            metal.Tube(new Vector3(0f, tray - 0.05f, 0f), new Vector3(0f, tray + 0.05f, 0f), 0.062f, 0.062f, 12, DarkSteel, true, true);
            for (int i = 0; i < 18; i++)
                metal.Tube(Around(i * 20f, 0.05f, tray), Around(i * 20f, 0.72f, tray + 0.015f), 0.006f, 0.006f, 4, Steel);
            float[] rings = { 0.20f, 0.38f, 0.56f };
            for (int i = 0; i < rings.Length; i++)
                metal.Ring(new Vector3(0f, tray + 0.008f, 0f), Vector3.right * rings[i], Vector3.forward * rings[i], 0.006f, 24, 4, Steel);
            metal.Ring(new Vector3(0f, tray + 0.015f, 0f), Vector3.right * 0.72f, Vector3.forward * 0.72f, 0.010f, 32, 5, Steel);
            metal.Ring(new Vector3(0f, tray + 0.125f, 0f), Vector3.right * 0.745f, Vector3.forward * 0.745f, 0.006f, 32, 4, Steel);
            metal.Ring(new Vector3(0f, tray + 0.245f, 0f), Vector3.right * TrayRadius, Vector3.forward * TrayRadius, 0.014f, 32, 6, Steel);
            for (int i = 0; i < 36; i++)
                metal.Tube(Around(i * 10f, 0.72f, tray + 0.015f), Around(i * 10f, TrayRadius, tray + 0.245f), 0.005f, 0.005f, 4, Steel);

            // Band with a rolled edge, held by spokes
            solid.Band(new Vector3(0f, low, 0f), 0.17f, BandRadius, BandRadius, 0.012f, 36, band, ParkMesh.Shade(band, 0.72f));
            metal.Ring(new Vector3(0f, low + 0.17f, 0f), Vector3.right * (BandRadius - 0.005f), Vector3.forward * (BandRadius - 0.005f), 0.012f, 36, 5, Steel);
            metal.Ring(new Vector3(0f, low, 0f), Vector3.right * (BandRadius - 0.005f), Vector3.forward * (BandRadius - 0.005f), 0.010f, 36, 5, Steel);
            metal.Tube(new Vector3(0f, low + 0.08f, 0f), new Vector3(0f, low + 0.20f, 0f), 0.058f, 0.058f, 12, DarkSteel, true, true);
            for (int i = 0; i < 6; i++)
                metal.Tube(Around(i * 60f, 0.04f, low + 0.17f), Around(i * 60f, BandRadius, low + 0.10f), 0.011f, 0.011f, 6, Steel);
            metal.Ring(new Vector3(0f, low + 0.135f, 0f), Vector3.right * 0.36f, Vector3.forward * 0.36f, 0.007f, 24, 4, Steel);
            metal.Tube(new Vector3(0f, tray + 0.14f, 0f), new Vector3(0f, tray + 0.21f, 0f), 0.055f, 0.055f, 12, DarkSteel, true, true);
            Flag(solid, h, band, 0);
        }

        // The plate with the hole's number, above the band
        public const float PlateHeight = 1.42f;     // middle, above the middle of the chains
        public const float PlateWidth = 0.50f;
        public const float PlateTall = 0.40f;
        public const float PlateHalfThick = 0.014f;

        private static void Flag(ParkMesh solid, float h, Color color, int lod)
        {
            float y = h + PlateHeight;
            solid.Tube(new Vector3(0f, h + 0.95f, 0f), new Vector3(0f, y, 0f), 0.022f, 0.018f, lod == 0 ? 8 : 4, DarkSteel);
            solid.Box(new Vector3(0f, y, 0f), new Vector3(PlateWidth, PlateTall, PlateHalfThick * 2f), color);
            if (lod > 0) return;
            solid.Box(new Vector3(0f, y, 0f), new Vector3(PlateWidth - 0.05f, PlateTall - 0.05f, PlateHalfThick * 2f + 0.006f), new Color(0.10f, 0.13f, 0.16f));
            for (int s = -1; s <= 1; s += 2)
                solid.Tube(new Vector3(0f, y + s * 0.16f, -0.022f), new Vector3(0f, y + s * 0.16f, 0.022f), 0.012f, 0.012f, 6, Steel, true, true);
        }

        /// <summary>One chain from the band (origin, hanging along -y and leaning to +z) to the pole.</summary>
        public static void Chain(ParkMesh metal, float reach, float drop, float pitch)
        {
            // Hangs a little, so the links follow a shallow curve
            int links = Mathf.Max(6, Mathf.RoundToInt(Mathf.Sqrt(reach * reach + drop * drop) / pitch));
            Vector3 At(float t) => new Vector3(0f, -drop * t - 0.05f * Mathf.Sin(t * Mathf.PI), reach * (t * 0.72f + t * t * 0.28f));
            for (int i = 0; i < links; i++)
            {
                Vector3 a = At(i / (float)links), b = At((i + 1f) / links), d = (b - a).normalized;
                Vector3 side = (i & 1) == 0 ? Vector3.right : Vector3.Cross(d, Vector3.right).normalized;
                metal.Ring((a + b) * 0.5f, side * 0.013f, d * (pitch * 0.66f), 0.0045f, 7, 4, (i & 1) == 0 ? Steel : ParkMesh.Shade(Steel, 0.86f));
            }
        }

        // ---------------------------------------------------------------------
        // TEE
        // ---------------------------------------------------------------------
        public const float PadWidth = 1.8f;
        public const float PadLength = 4.4f;

        public static void TeePad(ParkMesh solid, int lod)
        {
            solid.Box(new Vector3(0f, -0.085f, 0f), new Vector3(PadWidth, 0.2f, PadLength), Concrete);
            if (lod > 1) return;
            // Timber frame
            float w = PadWidth * 0.5f + 0.06f, l = PadLength * 0.5f + 0.06f;
            solid.Box(new Vector3(-w, -0.07f, 0f), new Vector3(0.12f, 0.2f, PadLength + 0.24f), DarkWood);
            solid.Box(new Vector3(w, -0.07f, 0f), new Vector3(0.12f, 0.2f, PadLength + 0.24f), DarkWood);
            solid.Box(new Vector3(0f, -0.07f, -l), new Vector3(PadWidth, 0.2f, 0.12f), DarkWood);
            solid.Box(new Vector3(0f, -0.075f, l), new Vector3(PadWidth, 0.2f, 0.12f), Cream);
            if (lod > 0) return;
            // Broom lines and joints in the concrete
            for (int i = 1; i < 22; i++)
            {
                float z = -PadLength * 0.5f + i * PadLength / 22f;
                bool joint = i == 11;
                solid.Box(new Vector3(0f, 0.0155f, z), new Vector3(PadWidth - 0.06f, 0.003f, joint ? 0.03f : 0.014f), ParkMesh.Shade(Concrete, joint ? 0.62f : 0.86f));
            }
            for (int s = -1; s <= 1; s += 2)
                for (int e = -1; e <= 1; e += 2)
                    for (int k = 0; k < 2; k++)
                        solid.Tube(new Vector3(s * w, 0.03f, e * (l - 0.1f - k * 0.16f)), new Vector3(s * w, 0.038f, e * (l - 0.1f - k * 0.16f)), 0.017f, 0.017f, 7, DarkSteel, false, true);
        }

        /// <summary>Two posts, a leaning board with a small roof. The board's middle is at BoardCenter.</summary>
        public static readonly Vector3 BoardCenter = new Vector3(0f, 1.18f, 0.035f);
        public const float BoardWidth = 1.30f;
        public const float BoardHeight = 0.82f;

        public static void SignFrame(ParkMesh solid, int lod)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Box(new Vector3(s * 0.74f, 0.80f, -0.03f), new Vector3(0.11f, 2.0f, 0.11f), Wood);
                if (lod == 0)
                {
                    solid.Tube(new Vector3(s * 0.74f, 0.02f, -0.03f), new Vector3(s * 0.74f, 0.07f, -0.03f), 0.13f, 0.09f, 10, Stone, false, true);
                    for (int k = 0; k < 2; k++)
                        solid.Tube(new Vector3(s * 0.74f, 0.92f + k * 0.52f, 0.02f), new Vector3(s * 0.74f, 0.92f + k * 0.52f, 0.04f), 0.02f, 0.016f, 7, DarkSteel, false, true);
                }
            }
            solid.Box(new Vector3(0f, 1.18f, 0f), new Vector3(BoardWidth + 0.06f, BoardHeight + 0.06f, 0.05f), DarkWood);
            if (lod > 0)
            {
                solid.Box(BoardCenter, new Vector3(BoardWidth, BoardHeight, 0.02f), new Color(0.16f, 0.30f, 0.24f));
                solid.Box(new Vector3(0f, 1.86f, 0f), new Vector3(1.86f, 0.10f, 0.5f), DarkWood);
                return;
            }
            solid.Box(BoardCenter - Vector3.forward * 0.006f, new Vector3(BoardWidth, BoardHeight, 0.02f), new Color(0.13f, 0.27f, 0.22f));
            // Shingle roof
            for (int s = -1; s <= 1; s += 2)
            {
                Quaternion lean = ParkMesh.Look(new Vector3(0f, -0.42f, s).normalized, Vector3.up);
                for (int row = 0; row < 3; row++)
                    for (int c = 0; c < 9; c++)
                    {
                        float x = -0.88f + (c + 0.5f + (row & 1) * 0.35f) * 0.195f;
                        if (x > 0.93f) continue;
                        Vector3 p = new Vector3(x, 1.955f, 0f) + lean * new Vector3(0f, 0.012f + (2 - row) * 0.006f, 0.05f + row * 0.09f);
                        solid.Box(p, new Vector3(0.185f, 0.016f, 0.13f), lean, ParkMesh.Shade(DarkWood, 0.86f + H(c, row, 210 + s) * 0.4f));
                    }
            }
            solid.Beam(new Vector3(-0.92f, 1.975f, 0f), new Vector3(0.92f, 1.975f, 0f), 0.06f, 0.035f, DarkWood);
            solid.Beam(new Vector3(-0.80f, 1.79f, -0.03f), new Vector3(0.80f, 1.79f, -0.03f), 0.08f, 0.08f, Wood);
        }

        /// <summary>The hole drawn on its sign: ground, water, trees and the fairway, all as thin inlays.</summary>
        public static void SignMap(ParkMesh solid, DiscGolfHole hole, Vector3 center, float width, float height)
        {
            // Tee at the bottom, basket towards the top
            Vector2 tee = hole.Line[0], basket = hole.Line[hole.Line.Length - 1];
            Vector2 up = (basket - tee).normalized, right = new Vector2(up.y, -up.x);
            float minA = 0f, maxA = 0f, minB = 0f, maxB = 0f;
            for (int i = 0; i < hole.Line.Length; i++)
            {
                Vector2 d = hole.Line[i] - tee;
                float a = Vector2.Dot(d, right), b = Vector2.Dot(d, up);
                minA = Mathf.Min(minA, a); maxA = Mathf.Max(maxA, a);
                minB = Mathf.Min(minB, b); maxB = Mathf.Max(maxB, b);
            }
            const float margin = 19f;
            float scale = Mathf.Min(width / (maxA - minA + margin * 2f), height / (maxB - minB + margin * 2f));
            Vector2 mid = new Vector2((minA + maxA) * 0.5f, (minB + maxB) * 0.5f);

            const int cols = 30;
            int rows = Mathf.RoundToInt(cols * height / width);
            float cw = width / cols, ch = height / rows;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    float px = -width * 0.5f + (c + 0.5f) * cw, py = -height * 0.5f + (r + 0.5f) * ch;
                    Vector2 w = tee + right * (px / scale + mid.x) + up * (py / scale + mid.y);
                    Color color;
                    if (UltimateParkTerrain.InStadiumBlock(w.x, w.y)) color = new Color(0.72f, 0.72f, 0.68f);
                    else if (UltimateParkTerrain.WaterAt(w.x, w.y, out _)) color = new Color(0.24f, 0.56f, 0.78f);
                    else if (UltimateParkTerrain.Forest(w.x, w.y) > 0.5f) color = new Color(0.14f, 0.36f, 0.20f);
                    else color = new Color(0.36f, 0.58f, 0.27f);
                    // Seen from the front (+z looking back), the picture's right is -x
                    float x0 = center.x - px - cw * 0.5f, x1 = x0 + cw, y0 = center.y + py - ch * 0.5f, y1 = y0 + ch;
                    solid.Quad(new Vector3(x1, y0, center.z), new Vector3(x1, y1, center.z), new Vector3(x0, y1, center.z), new Vector3(x0, y0, center.z), ParkMesh.Uv(color));
                }
            }

            Vector3 On(Vector2 world, float lift)
            {
                Vector2 d = world - tee;
                float a = (Vector2.Dot(d, right) - mid.x) * scale, b = (Vector2.Dot(d, up) - mid.y) * scale;
                return new Vector3(center.x - a, center.y + b, center.z + lift);
            }
            Color strip = new Color(0.66f, 0.86f, 0.38f);
            for (int i = 1; i < hole.Line.Length; i++)
                solid.Beam(On(hole.Line[i - 1], 0.002f), On(hole.Line[i], 0.002f), hole.HalfWidth * 1.1f * scale, 0.004f, strip);
            for (int i = 1; i < hole.Line.Length - 1; i++)
                solid.Tube(On(hole.Line[i], 0.0f), On(hole.Line[i], 0.0041f), hole.HalfWidth * 0.55f * scale, hole.HalfWidth * 0.55f * scale, 14, strip, false, true);
            // A dotted line of flight
            for (int i = 1; i < hole.Line.Length; i++)
            {
                Vector2 a = hole.Line[i - 1], b = hole.Line[i];
                int dots = Mathf.Max(2, Mathf.RoundToInt((b - a).magnitude / 11f));
                for (int k = 1; k < dots; k++)
                    solid.Tube(On(Vector2.Lerp(a, b, k / (float)dots), 0.003f), On(Vector2.Lerp(a, b, k / (float)dots), 0.007f), 0.005f, 0.005f, 6, Color.white, false, true);
            }
            Vector3 t = On(tee, 0.004f);
            solid.Box(t, new Vector3(0.024f, 0.034f, 0.010f), new Color(0.90f, 0.30f, 0.22f));
            solid.Tube(On(basket, 0.002f), On(basket, 0.010f), 0.022f, 0.022f, 12, new Color(0.99f, 0.82f, 0.20f), false, true);
            solid.Tube(On(basket, 0.008f), On(basket, 0.013f), 0.009f, 0.009f, 8, new Color(0.35f, 0.25f, 0.10f), false, true);
        }

        // ---------------------------------------------------------------------
        // FURNITURE
        // ---------------------------------------------------------------------
        public static void Bench(ParkMesh solid, int lod)
        {
            if (lod > 1) return;
            for (int i = 0; i < 4; i++)
                solid.Box(new Vector3(0f, 0.46f, -0.17f + i * 0.125f), new Vector3(1.7f, 0.04f, 0.105f), ParkMesh.Shade(Wood, 0.92f + H(i, 0, 220) * 0.18f));
            for (int i = 0; i < 3; i++)
                solid.Box(new Vector3(0f, 0.63f + i * 0.13f, -0.25f - i * 0.03f), new Vector3(1.7f, 0.105f, 0.035f), new Quaternion(-0.11f, 0f, 0f, 0.994f), ParkMesh.Shade(Wood, 0.92f + H(i, 1, 220) * 0.18f));
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.68f;
                solid.Beam(new Vector3(x, -0.05f, 0.20f), new Vector3(x, 0.44f, 0.18f), 0.06f, 0.05f, DarkSteel);
                solid.Beam(new Vector3(x, -0.05f, -0.24f), new Vector3(x, 0.96f, -0.34f), 0.06f, 0.05f, DarkSteel);
                solid.Box(new Vector3(x, 0.42f, -0.02f), new Vector3(0.06f, 0.05f, 0.46f), DarkSteel);
                if (lod > 0) continue;
                solid.Box(new Vector3(x, 0.66f, 0.02f), new Vector3(0.07f, 0.035f, 0.46f), DarkSteel);
                solid.Beam(new Vector3(x, 0.44f, 0.20f), new Vector3(x, 0.65f, 0.20f), 0.05f, 0.04f, DarkSteel);
                for (int i = 0; i < 4; i++)
                    solid.Tube(new Vector3(x, 0.478f, -0.17f + i * 0.125f), new Vector3(x, 0.486f, -0.17f + i * 0.125f), 0.014f, 0.012f, 6, Steel, false, true);
            }
        }

        public static void Bin(ParkMesh solid, int lod)
        {
            if (lod > 1) return;
            int slats = lod == 0 ? 16 : 8;
            for (int i = 0; i < slats; i++)
            {
                float a = i * 360f / slats;
                Vector3 d = Around(a, 1f, 0f);
                solid.Box(d * 0.27f + Vector3.up * 0.42f, new Vector3(lod == 0 ? 0.088f : 0.19f, 0.78f, 0.025f), ParkMesh.Look(d, Vector3.up), ParkMesh.Shade(Wood, 0.86f + H(i, 2, 221) * 0.26f));
            }
            solid.Tube(new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.80f, 0f), 0.24f, 0.24f, 10, DarkSteel, false, true);
            solid.Tube(new Vector3(0f, 0.86f, 0f), new Vector3(0f, 0.96f, 0f), 0.31f, 0.20f, 14, DarkSteel, true, true);
            if (lod > 0) return;
            solid.Ring(new Vector3(0f, 0.20f, 0f), Vector3.right * 0.288f, Vector3.forward * 0.288f, 0.010f, 20, 4, DarkSteel);
            solid.Ring(new Vector3(0f, 0.68f, 0f), Vector3.right * 0.288f, Vector3.forward * 0.288f, 0.010f, 20, 4, DarkSteel);
            for (int i = 0; i < 3; i++) solid.Tube(Around(i * 120f, 0.23f, 0.78f), Around(i * 120f, 0.23f, 0.88f), 0.014f, 0.014f, 5, DarkSteel);
        }

        public static void PicnicTable(ParkMesh solid, int lod)
        {
            if (lod > 1) return;
            for (int i = 0; i < 5; i++)
                solid.Box(new Vector3(-0.34f + i * 0.17f, 0.76f, 0f), new Vector3(0.155f, 0.045f, 2.1f), ParkMesh.Shade(OldWood, 0.92f + H(i, 3, 222) * 0.25f));
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 2; i++)
                    solid.Box(new Vector3(s * (0.68f + i * 0.16f), 0.45f, 0f), new Vector3(0.145f, 0.045f, 2.1f), ParkMesh.Shade(OldWood, 0.9f + H(i, 4 + s, 222) * 0.25f));
                float z = s * 0.75f;
                solid.Beam(new Vector3(-0.72f, -0.05f, z), new Vector3(-0.22f, 0.74f, z), 0.05f, 0.10f, DarkWood);
                solid.Beam(new Vector3(0.72f, -0.05f, z), new Vector3(0.22f, 0.74f, z), 0.05f, 0.10f, DarkWood);
                solid.Box(new Vector3(0f, 0.40f, z + s * 0.05f), new Vector3(1.75f, 0.10f, 0.05f), DarkWood);
                solid.Box(new Vector3(0f, 0.70f, z + s * 0.05f), new Vector3(0.80f, 0.08f, 0.05f), DarkWood);
                if (lod == 0) solid.Beam(new Vector3(0f, 0.42f, z), new Vector3(0f, 0.72f, z * 0.35f), 0.05f, 0.08f, DarkWood);
            }
        }

        public static void Lamp(ParkMesh solid, ParkMesh glow, int lod)
        {
            int n = lod == 0 ? 10 : 5;
            solid.Tube(new Vector3(0f, -0.1f, 0f), new Vector3(0f, 0.35f, 0f), 0.13f, 0.09f, n, new Color(0.12f, 0.24f, 0.20f), false, true);
            solid.Tube(new Vector3(0f, 0.35f, 0f), new Vector3(0f, 3.5f, 0f), 0.055f, 0.045f, n, new Color(0.12f, 0.24f, 0.20f));
            if (lod == 0)
            {
                solid.Ring(new Vector3(0f, 0.42f, 0f), Vector3.right * 0.07f, Vector3.forward * 0.07f, 0.018f, 12, 5, new Color(0.10f, 0.20f, 0.17f));
                solid.Tube(new Vector3(0f, 3.42f, 0f), new Vector3(0f, 3.56f, 0f), 0.06f, 0.17f, 10, new Color(0.12f, 0.24f, 0.20f), false, true);
            }
            glow.Blob(new Vector3(0f, 3.76f, 0f), Vector3.one * 0.21f, lod == 0, 0f, 1, new Color(1f, 0.96f, 0.84f), new Color(0.96f, 0.90f, 0.76f));
            solid.Tube(new Vector3(0f, 3.95f, 0f), new Vector3(0f, 4.05f, 0f), 0.07f, 0f, n, new Color(0.12f, 0.24f, 0.20f));
        }

        /// <summary>Three metres of split-rail fence along +z, starting with a post at the origin. The feet follow the ground.</summary>
        public static void Fence(ParkMesh solid, float rise, int seed, int lod)
        {
            if (lod > 1) return;
            Color c = ParkMesh.Shade(OldWood, 0.86f + H(seed, 1, 230) * 0.3f);
            solid.Box(new Vector3(0f, 0.50f, 0f), new Vector3(0.16f, 1.35f, 0.14f), new Quaternion(0f, (H(seed, 2, 230) - 0.5f) * 0.3f, 0f, 1f).normalized, c);
            int rails = lod == 0 ? 3 : 2;
            for (int i = 0; i < rails; i++)
            {
                float y = lod == 0 ? 0.30f + i * 0.34f : 0.42f + i * 0.5f;
                float j0 = (H(seed, 3 + i, 230) - 0.5f) * 0.06f, j1 = (H(seed + 1, 3 + i, 230) - 0.5f) * 0.06f;
                Color rail = ParkMesh.Shade(OldWood, 0.90f + H(seed, 7 + i, 230) * 0.3f);
                if (lod == 0) solid.Tube(new Vector3(0.02f, y + j0, -0.12f), new Vector3(-0.02f, y + j1 + rise, 3.12f), 0.058f, 0.050f, 5, rail, true, true, H(seed, i, 231));
                else solid.Beam(new Vector3(0f, y, 0f), new Vector3(0f, y + rise, 3f), 0.08f, 0.09f, rail);
            }
        }

        /// <summary>Three metres of the stone wall along the water, along +z. The land is on the -x side.</summary>
        public static void Seawall(ParkMesh solid, float rise, int seed, int lod)
        {
            const float len = 3f;
            if (lod >= 1)
            {
                solid.Beam(new Vector3(0f, 0.05f, 0f), new Vector3(0f, 0.05f + rise, len), 0.55f, 1.35f, Stone);
                solid.Beam(new Vector3(0f, 0.78f, 0f), new Vector3(0f, 0.78f + rise, len), 0.70f, 0.14f, ParkMesh.Shade(Stone, 1.22f));
                return;
            }
            for (int row = 0; row < 4; row++)
            {
                float z = (row & 1) * -0.3f, y = -0.42f + row * 0.29f;
                int k = 0;
                while (z < len - 0.12f)
                {
                    float size = 0.46f + H(seed * 7 + k, row, 240) * 0.40f;
                    float z0 = Mathf.Max(0f, z), z1 = Mathf.Min(len, z + size);
                    if (len - z1 < 0.18f) z1 = len;
                    float shade = 0.80f + H(seed * 7 + k, row, 241) * 0.38f, bulge = H(seed * 7 + k, row, 242) * 0.07f;
                    float mid = (z0 + z1) * 0.5f;
                    if (z1 - z0 > 0.05f)
                        solid.Box(new Vector3(0f, y + 0.145f + rise * mid / len, mid), new Vector3(0.50f + bulge, 0.272f, z1 - z0 - 0.022f), ParkMesh.Mix(ParkMesh.Shade(Stone, shade), new Color(0.50f, 0.47f, 0.42f), H(seed * 7 + k, row, 243) * 0.4f));
                    z = z1 >= len ? len : z + size;
                    k++;
                }
            }
            solid.Beam(new Vector3(0f, 0.05f, 0f), new Vector3(0f, 0.05f + rise, len), 0.42f, 1.10f, ParkMesh.Shade(Stone, 0.55f));
            for (int i = 0; i < 3; i++)
                solid.Beam(new Vector3(0f, 0.785f + rise * i / 3f, i * len / 3f + 0.012f), new Vector3(0f, 0.785f + rise * (i + 1) / 3f, (i + 1) * len / 3f - 0.012f), 0.70f, 0.13f, ParkMesh.Shade(Stone, 1.16f + H(seed, i, 244) * 0.14f));
        }

        // ---------------------------------------------------------------------
        // LANDMARKS
        // ---------------------------------------------------------------------
        /// <summary>The hollow tree: a huge old trunk that can be thrown through along z.</summary>
        public const float HollowRadius = 2.9f;
        public const float HollowArchHalf = 1.55f;
        public const float HollowArchTop = 3.9f;

        public static void HollowTree(ParkMesh solid, int lod)
        {
            int around = lod == 0 ? 40 : lod == 1 ? 24 : 16, high = lod == 0 ? 12 : lod == 1 ? 7 : 5;
            const float top = 10.5f, wall = 0.55f;
            float Radius(float y, int i) { float f = Mathf.Clamp01(y / 2.6f); return HollowRadius * (1.0f + (1f - f) * (1f - f) * 0.34f - y * 0.018f) * (1f + (H(i % around, 0, 250) - 0.5f) * 0.10f); }
            float Top(int i) => top * (0.80f + 0.20f * Mathf.Abs(Mathf.Sin((i % around) * Mathf.PI * 2f / around * 1.5f + 0.7f)) + (H(i % around, 1, 250) - 0.5f) * 0.16f);
            float Y(int i, int j) => j == 0 ? -0.8f : Top(i) * Mathf.Pow(j / (float)high, 1.15f);
            Vector3 P(int i, int j, float inset)
            {
                float a = i * Mathf.PI * 2f / around, y = Y(i, j), r = Radius(Mathf.Max(0f, y), i) - inset;
                return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            }
            bool Open(int i, int j)
            {
                float a = (i + 0.5f) * Mathf.PI * 2f / around, y = (Y(i, j) + Y(i, j + 1)) * 0.5f;
                float x = Mathf.Abs(Mathf.Cos(a) * HollowRadius);
                float roof = HollowArchTop * Mathf.Sqrt(Mathf.Clamp01(1f - (x * x) / (HollowArchHalf * HollowArchHalf * 1.15f)));
                return x < HollowArchHalf && y < roof;
            }
            for (int i = 0; i < around; i++)
            {
                for (int j = 0; j < high; j++)
                {
                    if (Open(i, j)) continue;
                    float burnt = 1f - Mathf.Clamp01(Y(i, j) / 6f) * 0.25f;
                    Color outside = ParkMesh.Shade(new Color(0.47f, 0.33f, 0.25f), (0.78f + H(i, j, 251) * 0.40f) * burnt);
                    Color inside = ParkMesh.Shade(new Color(0.24f, 0.17f, 0.13f), 0.75f + H(i, j, 252) * 0.5f);
                    Vector3 a = P(i, j, 0f), b = P(i + 1, j, 0f), c = P(i + 1, j + 1, 0f), d = P(i, j + 1, 0f);
                    Vector3 ia = P(i, j, wall), ib = P(i + 1, j, wall), ic = P(i + 1, j + 1, wall), id = P(i, j + 1, wall);
                    solid.Quad(b, a, d, c, ParkMesh.Uv(outside));
                    solid.Quad(ia, ib, ic, id, ParkMesh.Uv(inside));
                    Vector2 edge = ParkMesh.Uv(new Color(0.66f, 0.47f, 0.32f));
                    if (j == high - 1) solid.Quad(d, id, ic, c, edge);
                    if (j > 0 && Open(i, j - 1)) solid.Quad(a, b, ib, ia, edge);
                    if (Open((i + 1) % around, j)) solid.Quad(b, c, ic, ib, edge);
                    if (Open((i + around - 1) % around, j)) solid.Quad(ia, id, d, a, edge);
                }
            }
            if (lod > 1) return;
            // Bark ridges, a few props of timber, young growth on the broken top
            for (int i = 0; i < (lod == 0 ? 26 : 10); i++)
            {
                float a = (i + H(i, 2, 253)) * 360f / (lod == 0 ? 26 : 10);
                float x = Mathf.Abs(Mathf.Cos(a * Mathf.Deg2Rad) * HollowRadius);
                float from = x < HollowArchHalf + 0.35f ? HollowArchTop + 0.5f : 0f, to = 5.5f + H(i, 3, 253) * 2.5f;
                solid.Tube(Around(a, HollowRadius * (from > 0f ? 0.97f : 1.16f), from), Around(a + 4f, HollowRadius * 0.90f, to), 0.17f, 0.06f, 5, ParkMesh.Shade(new Color(0.42f, 0.29f, 0.22f), 0.8f + H(i, 4, 253) * 0.4f));
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 at = Around(i * 72f + 20f, HollowRadius * 0.86f, 8.6f + H(i, 5, 253));
                ParkPlants.Bush(solid, at, 0.55f + H(i, 6, 253) * 0.4f, 900 + i, lod == 0);
            }
            for (int s = -1; s <= 1; s += 2)
                ParkPlants.Bush(solid, new Vector3(s * 3.6f, 0f, 1.2f * s), 0.7f, 920 + s, lod == 0);
        }

        /// <summary>White tower with red bands and a lantern, about 11 m high.</summary>
        public static void Lighthouse(ParkMesh solid, ParkMesh glow, int lod)
        {
            int n = lod == 0 ? 16 : 8;
            solid.Tube(new Vector3(0f, -0.6f, 0f), new Vector3(0f, 0.55f, 0f), 2.7f, 2.5f, n, Stone, false, true);
            float[] ys = { 0.55f, 2.7f, 4.3f, 5.9f, 7.5f };
            for (int i = 0; i < 4; i++)
            {
                float r0 = Mathf.Lerp(1.75f, 1.18f, (ys[i] - 0.55f) / 7f), r1 = Mathf.Lerp(1.75f, 1.18f, (ys[i + 1] - 0.55f) / 7f);
                solid.Tube(new Vector3(0f, ys[i], 0f), new Vector3(0f, ys[i + 1], 0f), r0, r1, n, (i & 1) == 0 ? Cream : Red);
            }
            solid.Tube(new Vector3(0f, 7.5f, 0f), new Vector3(0f, 7.72f, 0f), 1.75f, 1.75f, n, DarkSteel, true, true);
            solid.Tube(new Vector3(0f, 7.72f, 0f), new Vector3(0f, 8.2f, 0f), 0.95f, 0.95f, n, Cream);
            glow.Tube(new Vector3(0f, 8.2f, 0f), new Vector3(0f, 9.35f, 0f), 0.80f, 0.80f, n, new Color(1f, 0.95f, 0.74f));
            solid.Tube(new Vector3(0f, 9.35f, 0f), new Vector3(0f, 9.45f, 0f), 1.15f, 1.15f, n, Red, true, true);
            solid.Tube(new Vector3(0f, 9.45f, 0f), new Vector3(0f, 10.4f, 0f), 1.08f, 0.10f, n, Red);
            solid.Tube(new Vector3(0f, 10.4f, 0f), new Vector3(0f, 11.2f, 0f), 0.05f, 0.03f, 5, DarkSteel);
            if (lod > 0) return;
            for (int i = 0; i < 16; i++)
            {
                float a = i * 22.5f;
                solid.Tube(Around(a, 1.68f, 7.72f), Around(a, 1.68f, 8.62f), 0.022f, 0.022f, 5, Cream);
                solid.Tube(Around(a, 0.93f, 8.2f), Around(a, 0.93f, 9.35f), 0.028f, 0.028f, 4, DarkSteel);
            }
            solid.Ring(new Vector3(0f, 8.62f, 0f), Vector3.right * 1.68f, Vector3.forward * 1.68f, 0.03f, 24, 5, Cream);
            solid.Ring(new Vector3(0f, 8.18f, 0f), Vector3.right * 1.68f, Vector3.forward * 1.68f, 0.018f, 24, 4, Cream);
            solid.Ring(new Vector3(0f, 8.78f, 0f), Vector3.right * 0.94f, Vector3.forward * 0.94f, 0.02f, 16, 4, DarkSteel);
            // Door, step and windows
            solid.Box(new Vector3(0f, 1.62f, 1.70f), new Vector3(1.02f, 2.14f, 0.12f), Cream);
            solid.Box(new Vector3(0f, 1.58f, 1.76f), new Vector3(0.80f, 1.96f, 0.06f), Red);
            for (int i = 0; i < 4; i++) solid.Box(new Vector3(0f, 0.86f + i * 0.46f, 1.795f), new Vector3(0.62f, 0.36f, 0.02f), ParkMesh.Shade(Red, 0.82f));
            solid.Blob(new Vector3(0.30f, 1.55f, 1.83f), Vector3.one * 0.04f, false, 0f, 1, new Color(0.9f, 0.75f, 0.3f), new Color(0.6f, 0.5f, 0.2f));
            for (int i = 0; i < 3; i++) solid.Box(new Vector3(0f, 0.10f + i * 0.16f, 2.95f - i * 0.28f), new Vector3(1.6f, 0.17f, 0.32f), Concrete);
            for (int i = 0; i < 3; i++)
            {
                float y = 3.5f + i * 1.6f, r = Mathf.Lerp(1.75f, 1.18f, (y - 0.55f) / 7f);
                Quaternion q = ParkMesh.Yaw(i * 120f + 40f);
                Vector3 d = q * Vector3.forward;
                solid.Box(d * (r - 0.02f) + Vector3.up * y, new Vector3(0.62f, 0.86f, 0.14f), q, Cream);
                solid.Box(d * (r + 0.02f) + Vector3.up * y, new Vector3(0.44f, 0.68f, 0.12f), q, new Color(0.22f, 0.34f, 0.44f));
                solid.Box(d * (r + 0.085f) + Vector3.up * y, new Vector3(0.04f, 0.68f, 0.02f), q, Cream);
                solid.Box(d * (r + 0.085f) + Vector3.up * y, new Vector3(0.44f, 0.04f, 0.02f), q, Cream);
            }
        }

        /// <summary>A small Lions Gate bridge across a fairway (z): towers at x = +-half, a deck to throw under or over.</summary>
        public const float GateHalf = 14.5f;
        public const float GateDeck = 5.6f;
        public const float GateTower = 13.5f;

        public static void LionsGate(ParkMesh solid, int lod)
        {
            Color g = BridgeGreen, d = ParkMesh.Shade(BridgeGreen, 0.8f);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * GateHalf;
                for (int e = -1; e <= 1; e += 2)
                {
                    Vector3 foot = new Vector3(x, -0.4f, e * 1.45f), head = new Vector3(x, GateTower, e * 0.95f);
                    solid.Beam(foot, head, 0.42f, 0.52f, g);
                    solid.Box(new Vector3(x, -0.55f, e * 1.45f), new Vector3(1.15f, 2.9f, 1.15f), Concrete);
                    solid.Box(new Vector3(x, 0.95f, e * 1.42f), new Vector3(0.90f, 0.14f, 0.90f), ParkMesh.Shade(Concrete, 1.12f));
                    solid.Box(new Vector3(x, GateTower + 0.12f, e * 0.95f), new Vector3(0.62f, 0.30f, 0.66f), d);
                    if (lod == 0) solid.Tube(new Vector3(x, GateTower + 0.27f, e * 0.95f), new Vector3(x, GateTower + 0.95f, e * 0.95f), 0.16f, 0f, 6, g);
                }
                float[] cross = { 4.7f, 8.4f, 10.9f, 13.1f };
                for (int i = 0; i < cross.Length; i++)
                    solid.Box(new Vector3(x, cross[i], 0f), new Vector3(0.34f, 0.42f, 2.7f - i * 0.17f), d);
                if (lod < 2)
                    for (int i = 0; i + 1 < cross.Length; i++)
                    {
                        float w0 = 1.24f - cross[i] * 0.022f, w1 = 1.24f - cross[i + 1] * 0.022f;
                        solid.Beam(new Vector3(x, cross[i], -w0), new Vector3(x, cross[i + 1], w1), 0.12f, 0.12f, g);
                        solid.Beam(new Vector3(x, cross[i], w0), new Vector3(x, cross[i + 1], -w1), 0.12f, 0.12f, g);
                    }
            }

            // Deck, a little higher in the middle, running out past the towers onto stone piers
            int parts = lod == 0 ? 24 : 12;
            float outer = GateHalf + 6.5f;
            float DeckY(float x) => GateDeck - 0.35f * (x * x) / (outer * outer) * 2f;
            for (int i = 0; i < parts; i++)
            {
                float x0 = Mathf.Lerp(-outer, outer, i / (float)parts), x1 = Mathf.Lerp(-outer, outer, (i + 1f) / parts);
                Vector3 a = new Vector3(x0, DeckY(x0), 0f), b = new Vector3(x1, DeckY(x1), 0f);
                solid.Beam(a, b, 2.1f, 0.16f, ParkMesh.Shade(OldWood, 0.92f + (i & 1) * 0.10f));
                for (int e = -1; e <= 1; e += 2)
                {
                    Vector3 z = Vector3.forward * (e * 1.0f);
                    solid.Beam(a + z - Vector3.up * 0.26f, b + z - Vector3.up * 0.26f, 0.12f, 0.36f, g);
                    solid.Beam(a + z + Vector3.up * 0.92f, b + z + Vector3.up * 0.92f, 0.07f, 0.07f, g);
                    if (lod == 0)
                    {
                        solid.Beam(a + z + Vector3.up * 0.50f, b + z + Vector3.up * 0.50f, 0.04f, 0.04f, g);
                        solid.Beam(a + z, a + z + Vector3.up * 0.92f, 0.06f, 0.06f, g);
                    }
                }
            }
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Box(new Vector3(s * (outer + 0.5f), 1.6f, 0f), new Vector3(1.6f, 7.2f, 2.9f), Stone);
                solid.Box(new Vector3(s * (outer + 0.5f), 5.32f, 0f), new Vector3(1.9f, 0.26f, 3.2f), ParkMesh.Shade(Stone, 1.2f));
                if (lod == 0)
                    for (int r = 0; r < 8; r++)
                        solid.Box(new Vector3(s * (outer + 0.5f), 0.02f + r * 0.68f, 0f), new Vector3(1.63f, 0.05f, 2.93f), ParkMesh.Shade(Stone, 0.72f));
            }

            // Main cables with hangers
            if (lod < 2)
                for (int e = -1; e <= 1; e += 2)
                {
                    float z = e * 0.98f;
                    float CableY(float x)
                    {
                        float ax = Mathf.Abs(x);
                        if (ax <= GateHalf) return GateDeck + 1.35f + (GateTower - GateDeck - 1.2f) * (x * x) / (GateHalf * GateHalf);
                        return Mathf.Lerp(GateTower + 0.15f, GateDeck - 0.2f, (ax - GateHalf) / (outer - GateHalf));
                    }
                    int steps = lod == 0 ? 36 : 14;
                    for (int i = 0; i < steps; i++)
                    {
                        float x0 = Mathf.Lerp(-outer, outer, i / (float)steps), x1 = Mathf.Lerp(-outer, outer, (i + 1f) / steps);
                        solid.Tube(new Vector3(x0, CableY(x0), z), new Vector3(x1, CableY(x1), z), 0.075f, 0.075f, lod == 0 ? 6 : 4, d);
                        if (lod == 0 && i > 0) solid.Tube(new Vector3(x0, DeckY(x0) + 0.05f, z), new Vector3(x0, CableY(x0), z), 0.02f, 0.02f, 4, d);
                    }
                }
        }

        /// <summary>One of the stone lions that lie in front of the bridge, looking along +z.</summary>
        public static void Lion(ParkMesh solid, int lod)
        {
            Color c = new Color(0.76f, 0.75f, 0.71f), u = ParkMesh.Shade(c, 0.66f);
            solid.Box(new Vector3(0f, 0.30f, 0f), new Vector3(1.35f, 1.0f, 2.9f), Concrete);
            solid.Box(new Vector3(0f, 0.86f, 0f), new Vector3(1.55f, 0.14f, 3.1f), ParkMesh.Shade(Concrete, 1.12f));
            if (lod > 1) return;
            bool fine = lod == 0;
            float b = 0.93f;
            solid.Blob(new Vector3(0f, b + 0.36f, -0.25f), new Vector3(0.42f, 0.40f, 0.98f), fine, 0.04f, 1, c, u, b);
            solid.Blob(new Vector3(0f, b + 0.36f, -0.95f), new Vector3(0.50f, 0.42f, 0.46f), fine, 0.04f, 2, c, u, b);
            solid.Blob(new Vector3(0f, b + 0.82f, 0.58f), new Vector3(0.47f, 0.52f, 0.42f), fine, 0.10f, 3, ParkMesh.Shade(c, 0.92f), u); // mane
            solid.Blob(new Vector3(0f, b + 0.92f, 0.86f), new Vector3(0.27f, 0.30f, 0.27f), fine, 0.03f, 4, c, u);
            solid.Box(new Vector3(0f, b + 0.80f, 1.10f), new Vector3(0.24f, 0.20f, 0.22f), c);
            solid.Box(new Vector3(0f, b + 0.90f, 1.21f), new Vector3(0.11f, 0.06f, 0.05f), u);
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Blob(new Vector3(s * 0.22f, b + 1.24f, 0.72f), new Vector3(0.09f, 0.10f, 0.06f), false, 0f, 5, c, u);
                solid.Tube(new Vector3(s * 0.28f, b + 0.16f, 0.30f), new Vector3(s * 0.28f, b + 0.13f, 1.18f), 0.16f, 0.13f, 7, c, false, true);
                solid.Blob(new Vector3(s * 0.28f, b + 0.12f, 1.22f), new Vector3(0.16f, 0.13f, 0.20f), fine, 0f, 6, c, u, b);
                solid.Blob(new Vector3(s * 0.46f, b + 0.24f, -0.80f), new Vector3(0.20f, 0.27f, 0.42f), fine, 0.02f, 7, c, u, b);
                if (fine) solid.Box(new Vector3(s * 0.11f, b + 0.99f, 1.10f), new Vector3(0.05f, 0.04f, 0.03f), new Color(0.3f, 0.3f, 0.3f));
            }
            solid.Tube(new Vector3(0.10f, b + 0.10f, -1.30f), new Vector3(0.52f, b + 0.09f, -0.62f), 0.06f, 0.05f, 6, c);
            solid.Blob(new Vector3(0.55f, b + 0.10f, -0.55f), Vector3.one * 0.10f, false, 0.05f, 8, ParkMesh.Shade(c, 0.9f), u);
        }

        /// <summary>The Nine O'Clock Gun: an old muzzle-loader on an iron carriage under a small roof, pointing along +z.</summary>
        public static void Gun(ParkMesh solid, ParkMesh metal, int lod)
        {
            solid.Box(new Vector3(0f, 0.02f, 0f), new Vector3(3.4f, 0.5f, 4.4f), Concrete);
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -1.5f : 1.5f, z = i < 2 ? -2.0f : 2.0f;
                solid.Box(new Vector3(x, 1.65f, z), new Vector3(0.16f, 2.8f, 0.16f), Cream);
            }
            solid.Box(new Vector3(0f, 3.05f, 0f), new Vector3(3.9f, 0.14f, 4.9f), Cream);
            Vector3 ridgeA = new Vector3(0f, 4.0f, -1.6f), ridgeB = new Vector3(0f, 4.0f, 1.6f);
            Vector3 a = new Vector3(-2.1f, 3.12f, -2.6f), b = new Vector3(2.1f, 3.12f, -2.6f), c = new Vector3(2.1f, 3.12f, 2.6f), d = new Vector3(-2.1f, 3.12f, 2.6f);
            Vector2 roof = ParkMesh.Uv(Red), roof2 = ParkMesh.Uv(ParkMesh.Shade(Red, 0.86f));
            solid.Quad(a, d, ridgeB, ridgeA, roof);
            solid.Quad(c, b, ridgeA, ridgeB, roof);
            solid.Tri(b, a, ridgeA, roof2);
            solid.Tri(d, c, ridgeB, roof2);
            if (lod > 1) return;
            int n = lod == 0 ? 16 : 8;
            Color iron = new Color(0.17f, 0.18f, 0.19f);
            Quaternion tilt = new Quaternion(-0.045f, 0f, 0f, 0.999f);
            Vector3 q = new Vector3(0f, 1.20f, 0f);
            float[] zs = { -1.35f, -1.15f, -0.20f, 0.55f, 1.55f, 1.72f }, rs = { 0.30f, 0.34f, 0.31f, 0.25f, 0.19f, 0.24f };
            for (int i = 0; i + 1 < zs.Length; i++)
                metal.Tube(q + tilt * new Vector3(0f, 0f, zs[i]), q + tilt * new Vector3(0f, 0f, zs[i + 1]), rs[i], rs[i + 1], n, iron, i == 0, i == zs.Length - 2);
            metal.Tube(q + tilt * new Vector3(0f, 0f, 1.725f), q + tilt * new Vector3(0f, 0f, 1.73f), 0.12f, 0.12f, n, Color.black, false, true);
            metal.Blob(q + tilt * new Vector3(0f, 0f, -1.50f), Vector3.one * 0.13f, lod == 0, 0f, 1, iron, iron);
            metal.Tube(q + new Vector3(-0.62f, -0.02f, 0.05f), q + new Vector3(0.62f, -0.02f, 0.05f), 0.10f, 0.10f, 10, iron, true, true);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.44f;
                solid.Beam(new Vector3(x, 0.55f, -1.25f), new Vector3(x, 0.95f, 0.75f), 0.12f, 0.34f, new Color(0.24f, 0.34f, 0.30f));
                metal.Tube(new Vector3(s * 0.40f, 0.48f, 0.70f), new Vector3(s * 0.60f, 0.48f, 0.70f), 0.22f, 0.22f, n, iron, true, true);
                metal.Tube(new Vector3(s * 0.40f, 0.42f, -1.05f), new Vector3(s * 0.60f, 0.42f, -1.05f), 0.16f, 0.16f, n, iron, true, true);
            }
            if (lod > 0) return;
            for (int i = 0; i < 3; i++) metal.Ring(q + tilt * new Vector3(0f, 0f, -0.9f + i * 0.72f), Vector3.right * (0.335f - i * 0.035f), tilt * Vector3.up * (0.335f - i * 0.035f), 0.022f, 18, 5, iron);
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 11; i++) // railing
                    solid.Tube(new Vector3(s * 1.5f, 0.27f, -1.9f + i * 0.38f), new Vector3(s * 1.5f, 1.05f, -1.9f + i * 0.38f), 0.018f, 0.018f, 5, Cream);
            for (int s = -1; s <= 1; s += 2) solid.Beam(new Vector3(s * 1.5f, 1.06f, -2f), new Vector3(s * 1.5f, 1.06f, 2f), 0.06f, 0.05f, Cream);
            for (int i = 0; i < 4; i++) // cannon balls
                metal.Blob(new Vector3(-1.05f + (i % 3) * 0.24f + (i == 3 ? 0.24f : 0f), i == 3 ? 0.57f : 0.39f, -1.55f), Vector3.one * 0.12f, true, 0f, 1, iron, iron);
            solid.Box(new Vector3(0f, 0.75f, 2.12f), new Vector3(1.0f, 0.42f, 0.05f), new Color(0.13f, 0.27f, 0.22f));
        }

        /// <summary>Plank bridge along +z with railings. rise(z01) gives the height of the deck.</summary>
        public static void PlankBridge(ParkMesh solid, float length, float width, System.Func<float, float> deck, System.Func<float, float> ground, int lod)
        {
            int planks = Mathf.RoundToInt(length / (lod == 0 ? 0.26f : 1.3f));
            for (int i = 0; i < planks; i++)
            {
                float z0 = i * length / planks, z1 = (i + 1) * length / planks;
                float y0 = deck(z0 / length), y1 = deck(z1 / length);
                float gap = lod == 0 ? 0.02f : 0f;
                solid.Beam(new Vector3(0f, y0 - 0.03f, z0 + gap), new Vector3(0f, y1 - 0.03f, z1), width + (H(i, 1, 260) - 0.5f) * 0.08f, 0.055f, ParkMesh.Shade(OldWood, 0.86f + H(i, 2, 260) * 0.32f));
            }
            int spans = Mathf.Max(3, Mathf.RoundToInt(length / 3f));
            for (int i = 0; i <= spans; i++)
            {
                float t = i / (float)spans, z = t * length, y = deck(t), g = Mathf.Min(ground(t) - 0.4f, y - 0.3f);
                for (int s = -1; s <= 1; s += 2)
                {
                    float x = s * (width * 0.5f - 0.02f);
                    solid.Tube(new Vector3(x, g, z), new Vector3(x, y + 1.05f, z), 0.085f, 0.075f, lod == 0 ? 8 : 4, DarkWood, false, true);
                    if (i == spans) continue;
                    float t1 = (i + 1f) / spans, y1 = deck(t1), z1 = t1 * length;
                    solid.Beam(new Vector3(x, y - 0.16f, z), new Vector3(x, y1 - 0.16f, z1), 0.10f, 0.20f, DarkWood);
                    solid.Beam(new Vector3(x, y + 0.98f, z), new Vector3(x, y1 + 0.98f, z1), 0.09f, 0.05f, Wood);
                    if (lod == 0)
                    {
                        solid.Beam(new Vector3(x, y + 0.62f, z), new Vector3(x, y1 + 0.62f, z1), 0.035f, 0.07f, Wood);
                        solid.Beam(new Vector3(x, y + 0.30f, z), new Vector3(x, y1 + 0.30f, z1), 0.035f, 0.07f, Wood);
                    }
                }
            }
        }

        /// <summary>A flat jetty on posts, with bollards and a ladder at its end.</summary>
        public static void Dock(ParkMesh solid, float length, float width, float y, System.Func<float, float> ground, int lod)
        {
            int planks = Mathf.RoundToInt(length / (lod == 0 ? 0.24f : 1.2f));
            for (int i = 0; i < planks; i++)
            {
                float z0 = i * length / planks, z1 = (i + 1) * length / planks;
                solid.Box(new Vector3((H(i, 1, 265) - 0.5f) * 0.06f, y - 0.03f, (z0 + z1) * 0.5f), new Vector3(width, 0.055f, z1 - z0 - (lod == 0 ? 0.018f : 0f)), ParkMesh.Shade(OldWood, 0.86f + H(i, 2, 265) * 0.32f));
            }
            int posts = Mathf.Max(2, Mathf.RoundToInt(length / 2.6f));
            for (int i = 0; i <= posts; i++)
            {
                float t = i / (float)posts, foot = Mathf.Min(ground(t) - 0.4f, y - 0.4f);
                for (int s = -1; s <= 1; s += 2)
                {
                    bool last = i == posts;
                    Vector3 at = new Vector3(s * (width * 0.5f - 0.04f), 0f, t * length);
                    solid.Tube(at + Vector3.up * foot, at + Vector3.up * (y + (last ? 0.55f : 0.12f)), 0.11f, 0.10f, lod == 0 ? 9 : 4, DarkWood, false, true);
                    if (last && lod == 0) solid.Ring(at + Vector3.up * (y + 0.36f), Vector3.right * 0.12f, Vector3.forward * 0.12f, 0.022f, 14, 5, Cream);
                }
                solid.Box(new Vector3(0f, y - 0.14f, t * length), new Vector3(width, 0.14f, 0.10f), DarkWood);
            }
            for (int s = -1; s <= 1; s += 2) solid.Box(new Vector3(s * (width * 0.5f - 0.10f), y - 0.12f, length * 0.5f), new Vector3(0.09f, 0.16f, length), DarkWood);
        }

        /// <summary>Viewing deck with railing and a coin telescope, open at the back (-z).</summary>
        public static void Lookout(ParkMesh solid, ParkMesh metal, int lod)
        {
            const float w = 4.2f, l = 3.2f, y = 0.32f;
            int planks = lod == 0 ? 16 : 6;
            for (int i = 0; i < planks; i++)
                solid.Box(new Vector3(-w * 0.5f + (i + 0.5f) * w / planks, y, 0f), new Vector3(w / planks - (lod == 0 ? 0.02f : 0f), 0.06f, l), ParkMesh.Shade(Wood, 0.84f + H(i, 1, 270) * 0.3f));
            solid.Box(new Vector3(0f, y - 0.13f, -l * 0.42f), new Vector3(w, 0.2f, 0.12f), DarkWood);
            solid.Box(new Vector3(0f, y - 0.13f, l * 0.42f), new Vector3(w, 0.2f, 0.12f), DarkWood);
            Vector3[] posts = { new Vector3(-w / 2, 0, -l / 2), new Vector3(-w / 2, 0, 0), new Vector3(-w / 2, 0, l / 2), new Vector3(0, 0, l / 2), new Vector3(w / 2, 0, l / 2), new Vector3(w / 2, 0, 0), new Vector3(w / 2, 0, -l / 2) };
            for (int i = 0; i < posts.Length; i++)
            {
                solid.Box(posts[i] + Vector3.up * 0.15f, new Vector3(0.12f, 2.6f, 0.12f), DarkWood);
                if (i == 0) continue;
                for (int k = 0; k < (lod == 0 ? 4 : 2); k++)
                    solid.Beam(posts[i - 1] + Vector3.up * (y + 1.05f - k * (lod == 0 ? 0.26f : 0.5f)), posts[i] + Vector3.up * (y + 1.05f - k * (lod == 0 ? 0.26f : 0.5f)), k == 0 ? 0.12f : 0.04f, k == 0 ? 0.05f : 0.08f, Wood);
            }
            if (lod > 0) return;
            Color c = new Color(0.20f, 0.42f, 0.52f);
            Vector3 t = new Vector3(1.1f, y, l * 0.30f);
            metal.Tube(t, t + Vector3.up * 0.08f, 0.17f, 0.15f, 12, DarkSteel, false, true);
            metal.Tube(t, t + Vector3.up * 1.05f, 0.055f, 0.05f, 10, DarkSteel);
            metal.Box(t + new Vector3(0f, 1.20f, 0f), new Vector3(0.30f, 0.28f, 0.24f), c);
            for (int s = -1; s <= 1; s += 2)
            {
                metal.Tube(t + new Vector3(s * 0.08f, 1.25f, -0.16f), t + new Vector3(s * 0.08f, 1.25f, 0.30f), 0.055f, 0.075f, 12, c, true, true);
                metal.Tube(t + new Vector3(s * 0.08f, 1.25f, 0.302f), t + new Vector3(s * 0.08f, 1.25f, 0.306f), 0.058f, 0.058f, 12, new Color(0.10f, 0.14f, 0.18f), false, true);
            }
        }

        public static void RowBoat(ParkMesh solid, Color paint, int lod)
        {
            // Hull from ribs: half width and height of the side along the keel
            float[] zs = { -1.75f, -1.2f, -0.4f, 0.5f, 1.3f, 1.95f }, ws = { 0.42f, 0.60f, 0.70f, 0.66f, 0.40f, 0.02f }, hs = { 0.50f, 0.46f, 0.44f, 0.46f, 0.54f, 0.68f };
            Vector2 o = ParkMesh.Uv(paint), keel = ParkMesh.Uv(ParkMesh.Shade(paint, 0.7f)), inn = ParkMesh.Uv(ParkMesh.Shade(Wood, 0.95f));
            for (int i = 0; i + 1 < zs.Length; i++)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 k0 = new Vector3(0f, -0.04f, zs[i]), k1 = new Vector3(0f, i == zs.Length - 2 ? 0.12f : -0.04f, zs[i + 1]);
                    Vector3 c0 = new Vector3(s * ws[i] * 0.72f, 0.10f, zs[i]), c1 = new Vector3(s * ws[i + 1] * 0.72f, i == zs.Length - 2 ? 0.26f : 0.10f, zs[i + 1]);
                    Vector3 t0 = new Vector3(s * ws[i], hs[i], zs[i]), t1 = new Vector3(s * ws[i + 1], hs[i + 1], zs[i + 1]);
                    if (s > 0)
                    {
                        solid.Quad(c0, t0, t1, c1, o); solid.Quad(k0, c0, c1, k1, keel);
                        solid.Quad(c1, t1, t0, c0, inn); solid.Quad(k1, c1, c0, k0, inn);
                    }
                    else
                    {
                        solid.Quad(c1, t1, t0, c0, o); solid.Quad(k1, c1, c0, k0, keel);
                        solid.Quad(c0, t0, t1, c1, inn); solid.Quad(k0, c0, c1, k1, inn);
                    }
                    if (lod == 0) solid.Beam(t0, t1, 0.05f, 0.04f, Cream);
                }
            solid.Box(new Vector3(0f, 0.25f, -1.75f), new Vector3(0.80f, 0.50f, 0.04f), paint);
            float[] seats = { -1.25f, -0.2f, 0.85f };
            for (int i = 0; i < 3; i++) solid.Box(new Vector3(0f, 0.32f, seats[i]), new Vector3(1.12f - (i == 2 ? 0.2f : 0f), 0.035f, 0.24f), Wood);
            if (lod > 0) return;
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Tube(new Vector3(s * 0.30f, 0.38f, -1.1f), new Vector3(s * 0.22f, 0.42f, 0.8f), 0.018f, 0.018f, 6, Wood, true, true);
                solid.Box(new Vector3(s * 0.21f, 0.425f, 1.05f), new Vector3(0.13f, 0.02f, 0.46f), Wood);
            }
        }

        // ---------------------------------------------------------------------
        // ANIMALS
        // ---------------------------------------------------------------------
        public static void Goose(ParkMesh solid, bool grazing, bool swimming)
        {
            Color body = new Color(0.48f, 0.40f, 0.32f), belly = new Color(0.86f, 0.82f, 0.74f), black = new Color(0.10f, 0.10f, 0.11f);
            float y = swimming ? 0.08f : 0.40f;
            solid.Blob(new Vector3(0f, y, 0f), new Vector3(0.16f, 0.16f, 0.32f), true, 0.03f, 1, body, belly);
            solid.Blob(new Vector3(0f, y + 0.03f, 0.18f), new Vector3(0.12f, 0.13f, 0.15f), false, 0f, 2, belly, belly);
            solid.Tube(new Vector3(0f, y + 0.04f, -0.24f), new Vector3(0f, y + 0.07f, -0.44f), 0.09f, 0.03f, 5, black, false, true);
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Blob(new Vector3(s * 0.12f, y + 0.05f, -0.05f), new Vector3(0.07f, 0.10f, 0.28f), false, 0.02f, 3, ParkMesh.Shade(body, 0.85f), body);
                if (!swimming)
                {
                    solid.Tube(new Vector3(s * 0.06f, 0f, 0.02f), new Vector3(s * 0.06f, y - 0.10f, 0.02f), 0.013f, 0.016f, 5, black);
                    solid.Box(new Vector3(s * 0.06f, 0.01f, 0.06f), new Vector3(0.07f, 0.014f, 0.11f), black);
                }
            }
            Vector3 n0 = new Vector3(0f, y + 0.08f, 0.24f), n1, head;
            if (grazing) { n1 = new Vector3(0f, y - 0.02f, 0.46f); head = new Vector3(0f, 0.10f, 0.56f); }
            else { n1 = new Vector3(0f, y + 0.26f, 0.30f); head = new Vector3(0f, y + 0.46f, 0.34f); }
            solid.Tube(n0, n1, 0.055f, 0.038f, 7, black);
            solid.Tube(n1, head, 0.038f, 0.034f, 7, black);
            solid.Blob(head, new Vector3(0.05f, 0.052f, 0.07f), true, 0f, 4, black, black);
            Vector3 fwd = grazing ? new Vector3(0f, -0.75f, 0.65f) : new Vector3(0f, -0.1f, 1f);
            solid.Tube(head + fwd * 0.05f, head + fwd * 0.14f, 0.026f, 0.012f, 5, ParkMesh.Shade(black, 1.4f), false, true);
            for (int s = -1; s <= 1; s += 2) solid.Blob(head + new Vector3(s * 0.034f, -0.012f, -0.01f), new Vector3(0.022f, 0.035f, 0.035f), false, 0f, 5, Color.white, Color.white);
        }

        public static void Heron(ParkMesh solid)
        {
            Color g = new Color(0.52f, 0.60f, 0.68f), d = new Color(0.22f, 0.27f, 0.36f), w = new Color(0.93f, 0.93f, 0.92f), leg = new Color(0.46f, 0.40f, 0.26f);
            solid.Tube(new Vector3(0.05f, 0f, 0f), new Vector3(0.04f, 0.62f, 0f), 0.011f, 0.014f, 5, leg);
            solid.Tube(new Vector3(-0.05f, 0.30f, 0.10f), new Vector3(-0.04f, 0.62f, 0f), 0.011f, 0.014f, 5, leg);
            solid.Tube(new Vector3(-0.05f, 0.30f, 0.10f), new Vector3(-0.05f, 0.18f, -0.04f), 0.010f, 0.008f, 5, leg);
            solid.Blob(new Vector3(0f, 0.74f, -0.03f), new Vector3(0.11f, 0.13f, 0.27f), true, 0.03f, 1, g, ParkMesh.Shade(g, 0.8f));
            solid.Tube(new Vector3(0f, 0.72f, -0.22f), new Vector3(0f, 0.60f, -0.42f), 0.07f, 0.01f, 5, d);
            Vector3[] neck = { new Vector3(0f, 0.80f, 0.18f), new Vector3(0f, 0.98f, 0.26f), new Vector3(0f, 1.10f, 0.17f), new Vector3(0f, 1.27f, 0.17f), new Vector3(0f, 1.36f, 0.24f) };
            for (int i = 0; i + 1 < neck.Length; i++) solid.Tube(neck[i], neck[i + 1], 0.045f - i * 0.005f, 0.040f - i * 0.005f, 6, i < 2 ? g : w);
            solid.Blob(neck[4] + new Vector3(0f, 0.01f, 0.03f), new Vector3(0.035f, 0.038f, 0.065f), true, 0f, 2, w, w);
            solid.Box(neck[4] + new Vector3(0f, 0.042f, -0.02f), new Vector3(0.05f, 0.016f, 0.13f), d);
            solid.Tube(neck[4] + new Vector3(0f, 0f, 0.08f), neck[4] + new Vector3(0f, -0.02f, 0.27f), 0.016f, 0.003f, 5, new Color(0.90f, 0.66f, 0.22f));
        }

        public static void BeaverLodge(ParkMesh solid, int lod)
        {
            int n = lod == 0 ? 70 : lod == 1 ? 22 : 0;
            solid.Blob(new Vector3(0f, 0.1f, 0f), new Vector3(1.7f, 1.05f, 1.7f), lod == 0, 0.10f, 3, new Color(0.36f, 0.27f, 0.19f), new Color(0.24f, 0.18f, 0.13f), -0.4f);
            for (int i = 0; i < n; i++)
            {
                float a = H(i, 1, 280) * 360f, r = 0.4f + H(i, 2, 280) * 1.25f;
                Vector3 mid = Around(a, r, 0.12f + 1.06f * Mathf.Sqrt(Mathf.Max(0f, 1f - r * r / 3.1f)));
                Vector3 dir = Around(a + 90f + (H(i, 3, 280) - 0.5f) * 130f, 1f, (H(i, 4, 280) - 0.5f) * 0.9f).normalized * (0.45f + H(i, 5, 280) * 0.7f);
                solid.Tube(mid - dir, mid + dir, 0.045f, 0.03f, lod == 0 ? 6 : 4, ParkMesh.Shade(OldWood, 0.75f + H(i, 6, 280) * 0.55f), true, true);
            }
        }

        /// <summary>A curb around the stadium block, one stone per metre along +z.</summary>
        public static void Curb(ParkMesh solid, float length, int seed, int lod)
        {
            int n = lod == 0 ? Mathf.RoundToInt(length) : 1;
            for (int i = 0; i < n; i++)
                solid.Box(new Vector3(0f, -0.02f, (i + 0.5f) * length / n), new Vector3(0.22f, 0.26f, length / n - (lod == 0 ? 0.02f : 0f)), ParkMesh.Shade(Concrete, 0.95f + H(seed, i, 290) * 0.18f));
        }

        /// <summary>A log let into the path, across it.</summary>
        public static void Step(ParkMesh solid, float width, int seed, int lod)
        {
            float h = width * 0.5f;
            solid.Tube(new Vector3(-h, 0.0f, 0f), new Vector3(h, 0.0f, 0f), 0.10f, 0.09f, lod == 0 ? 8 : 4, ParkMesh.Shade(OldWood, 0.85f + H(seed, 1, 300) * 0.3f), true, true);
            if (lod > 0) return;
            for (int s = -1; s <= 1; s += 2)
                solid.Tube(new Vector3(s * (h - 0.16f), -0.2f, 0.12f), new Vector3(s * (h - 0.16f), 0.12f, 0.11f), 0.03f, 0.028f, 6, DarkWood, false, true);
        }

        public static void LilyPad(ParkMesh solid, float r, int seed)
        {
            Color green = ParkMesh.Shade(new Color(0.28f, 0.56f, 0.24f), 0.85f + H(seed, 1, 310) * 0.35f);
            Vector2 uv = ParkMesh.Uv(green), dark = ParkMesh.Uv(ParkMesh.Shade(green, 0.82f));
            const int n = 9;
            for (int i = 0; i < n - 1; i++) // one slice is missing
            {
                Vector3 a = Around(i * 360f / n, r, 0f), b = Around((i + 1) * 360f / n, r, 0f);
                solid.Tri(Vector3.zero, b, a, (i & 1) == 0 ? uv : dark);
            }
            if (H(seed, 2, 310) > 0.24f) return;
            Color petal = H(seed, 3, 310) < 0.5f ? new Color(0.96f, 0.72f, 0.82f) : new Color(0.97f, 0.96f, 0.92f);
            for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 60f + ring * 30f, len = 0.13f - ring * 0.035f, up = 0.05f + ring * 0.06f;
                    solid.Tri(new Vector3(0f, 0.015f, 0f), Around(a + 24f, len, up), Around(a - 24f, len, up), ParkMesh.Uv(ParkMesh.Shade(petal, 1f - ring * 0.06f)));
                    solid.Tri(new Vector3(0f, 0.015f, 0f), Around(a - 24f, len, up), Around(a + 24f, len, up), ParkMesh.Uv(ParkMesh.Shade(petal, 0.86f)));
                }
            solid.Blob(new Vector3(0f, 0.07f, 0f), Vector3.one * 0.028f, false, 0f, 1, new Color(0.98f, 0.80f, 0.22f), new Color(0.90f, 0.66f, 0.15f));
        }

        public static void FirePit(ParkMesh solid, int lod)
        {
            for (int i = 0; i < 10; i++)
                ParkPlants.Rock(solid, Around(i * 36f, 0.62f, -0.02f), 0.19f + H(i, 1, 320) * 0.05f, 900 + i, false);
            if (lod > 0) return;
            solid.Plate(new Vector3(0f, 0.02f, 0f), 0.52f, 12, new Color(0.13f, 0.12f, 0.12f));
            for (int i = 0; i < 5; i++)
                solid.Tube(Around(i * 72f, 0.40f, 0.04f), new Vector3(0f, 0.36f, 0f) + Around(i * 72f + 180f, 0.05f, 0f), 0.05f, 0.035f, 7, new Color(0.17f, 0.14f, 0.13f), true, true);
        }

        /// <summary>The gate at the end of the last hole. Its writing goes on both sides at GateSign.</summary>
        public static readonly Vector3 GateSign = new Vector3(0f, 4.15f, 0.13f);

        public static void FinishGate(ParkMesh solid, int lod)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 3.3f;
                solid.Box(new Vector3(x, 2.2f, 0f), new Vector3(0.30f, 5.4f, 0.30f), Wood);
                solid.Box(new Vector3(x, 0.10f, 0f), new Vector3(0.62f, 0.9f, 0.62f), Stone);
                if (lod == 0)
                {
                    solid.Box(new Vector3(x, 0.58f, 0f), new Vector3(0.70f, 0.08f, 0.70f), ParkMesh.Shade(Stone, 1.2f));
                    solid.Beam(new Vector3(x, 2.9f, 0f), new Vector3(x - s * 0.85f, 3.62f, 0f), 0.14f, 0.14f, DarkWood);
                    solid.Tube(new Vector3(x, 4.9f, 0f), new Vector3(x, 5.15f, 0f), 0.22f, 0.02f, 4, DarkWood, true, false, 0.5f);
                }
            }
            solid.Box(new Vector3(0f, 4.15f, 0f), new Vector3(6.9f, 1.14f, 0.14f), DarkWood);
            solid.Box(new Vector3(0f, 4.15f, 0f), new Vector3(6.6f, 0.92f, 0.20f), new Color(0.13f, 0.27f, 0.22f));
            solid.Box(new Vector3(0f, 4.80f, 0f), new Vector3(7.6f, 0.16f, 0.36f), Wood);
            if (lod > 0) return;
            // Bunting
            Color[] colors = { new Color(0.95f, 0.30f, 0.22f), new Color(0.98f, 0.82f, 0.20f), new Color(0.20f, 0.55f, 0.92f), Cream };
            for (int i = 0; i < 20; i++)
            {
                float x0 = -3.1f + i * 0.31f, x1 = x0 + 0.27f, sag0 = Sag(x0), sag1 = Sag(x1);
                Vector2 uv = ParkMesh.Uv(colors[i & 3]);
                Vector3 a = new Vector3(x0, sag0, 0f), b = new Vector3(x1, sag1, 0f), c = new Vector3((x0 + x1) * 0.5f, (sag0 + sag1) * 0.5f - 0.32f, 0.02f);
                solid.Tri(a, b, c, uv);
                solid.Tri(b, a, c, uv);
                solid.Beam(new Vector3(x0 - 0.04f, sag0, 0f), new Vector3(x1, sag1, 0f), 0.012f, 0.012f, Cream);
            }
        }

        private static float Sag(float x) => 3.52f - 0.42f * (1f - x * x / 10.9f);

        /// <summary>Map of the whole park on a board of 3 by 2.3 m. The map is on the left, seen from the front.</summary>
        public const float BoardMapSize = 2.06f;
        public static readonly Vector3 BoardMapCenter = new Vector3(0.42f, 1.56f, 0.065f);

        public static void MapBoard(ParkMesh solid, int lod)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                solid.Box(new Vector3(s * 1.62f, 1.35f, -0.03f), new Vector3(0.16f, 3.3f, 0.16f), Wood);
                solid.Box(new Vector3(s * 1.62f, 0.02f, -0.03f), new Vector3(0.34f, 0.24f, 0.34f), Stone);
            }
            solid.Box(new Vector3(0f, 1.56f, 0f), new Vector3(3.10f, 2.30f, 0.07f), DarkWood);
            solid.Box(new Vector3(0f, 1.56f, 0.02f), new Vector3(2.98f, 2.18f, 0.07f), new Color(0.13f, 0.27f, 0.22f));
            Quaternion left = new Quaternion(0.30f, 0f, 0f, 0.954f), right = new Quaternion(-0.30f, 0f, 0f, 0.954f);
            solid.Box(new Vector3(0f, 2.98f, 0.27f), new Vector3(3.9f, 0.07f, 0.72f), left, DarkWood);
            solid.Box(new Vector3(0f, 2.98f, -0.33f), new Vector3(3.9f, 0.07f, 0.72f), right, ParkMesh.Shade(DarkWood, 0.9f));
            if (lod > 1) return;

            int cols = lod == 0 ? 96 : 24;
            float size = BoardMapSize / cols;
            float px0 = UltimateParkTerrain.PlayMinX - 4f, pz0 = UltimateParkTerrain.PlayMinZ - 4f, across = 433f;
            for (int r = 0; r < cols; r++)
            {
                int from = 0;
                Color run = MapColor(px0 + 0.5f / cols * across, pz0 + (r + 0.5f) / cols * across);
                for (int c = 1; c <= cols; c++)
                {
                    Color next = c < cols ? MapColor(px0 + (c + 0.5f) / cols * across, pz0 + (r + 0.5f) / cols * across) : Color.clear;
                    if (c < cols && next == run) continue;
                    // Seen from the front, east (the picture's right) is -x
                    float x0 = BoardMapCenter.x + BoardMapSize * 0.5f - from * size, x1 = BoardMapCenter.x + BoardMapSize * 0.5f - c * size;
                    float y0 = BoardMapCenter.y - BoardMapSize * 0.5f + r * size, y1 = y0 + size;
                    solid.Quad(new Vector3(x0, y0, BoardMapCenter.z), new Vector3(x0, y1, BoardMapCenter.z), new Vector3(x1, y1, BoardMapCenter.z), new Vector3(x1, y0, BoardMapCenter.z), ParkMesh.Uv(run));
                    from = c;
                    run = next;
                }
            }
            DiscGolfHole[] holes = UltimateDiscGolfCourses.ParkHoles;
            for (int h = 0; h < holes.Length; h++)
            {
                Color line = NineColor(h < 9);
                Vector2[] pts = holes[h].Line;
                for (int i = 1; i < pts.Length; i++) solid.Beam(OnBoard(pts[i - 1], 0.004f), OnBoard(pts[i], 0.004f), 0.016f, 0.006f, line);
                if (lod > 0) continue;
                solid.Tube(OnBoard(pts[pts.Length - 1], 0.004f), OnBoard(pts[pts.Length - 1], 0.012f), 0.021f, 0.021f, 10, line, false, true);
                solid.Tube(OnBoard(pts[0], 0.004f), OnBoard(pts[0], 0.013f), 0.040f, 0.040f, 14, line, false, true);
                solid.Tube(OnBoard(pts[0], 0.012f), OnBoard(pts[0], 0.015f), 0.032f, 0.032f, 14, new Color(0.10f, 0.13f, 0.16f), false, true);
            }
        }

        public static Color NineColor(bool cedar) => cedar ? new Color(0.99f, 0.80f, 0.16f) : new Color(0.98f, 0.42f, 0.20f);

        /// <summary>A place in the park on the board of the map.</summary>
        public static Vector3 OnBoard(Vector2 p, float lift)
        {
            float u = (p.x - (UltimateParkTerrain.PlayMinX - 4f)) / 433f, v = (p.y - (UltimateParkTerrain.PlayMinZ - 4f)) / 433f;
            return new Vector3(BoardMapCenter.x + BoardMapSize * (0.5f - u), BoardMapCenter.y + BoardMapSize * (v - 0.5f), BoardMapCenter.z + lift);
        }

        private static Color MapColor(float x, float z)
        {
            if (Mathf.Abs(x) < UltimateRulesManager.FieldHalfWidth && Mathf.Abs(z) < UltimateRulesManager.FieldHalfLength) return new Color(0.30f, 0.66f, 0.30f);
            if (UltimateParkTerrain.InStadiumBlock(x, z)) return new Color(0.74f, 0.74f, 0.70f);
            if (x > UltimateParkLayout.SeawallX(z) || UltimateParkTerrain.WaterAt(x, z, out _)) return new Color(0.26f, 0.58f, 0.80f);
            if (UltimateParkTerrain.FairwayDistance(x, z) < 0f) return new Color(0.58f, 0.80f, 0.36f);
            if (UltimateParkTerrain.Forest(x, z) > 0.5f) return new Color(0.16f, 0.40f, 0.23f);
            return new Color(0.38f, 0.62f, 0.29f);
        }
    }
}
