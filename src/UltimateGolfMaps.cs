using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // HOLE MAPS
    // =========================================================================
    // A small picture of each hole from above, with the tee on the left and the basket on the right. They are
    // painted from the same land, trees and obstacles as the park itself, on a worker thread the first time
    // a hole is played.
    // =========================================================================
    public sealed class GolfHoleMap
    {
        public const int Width = 480, Height = 176;
        public const float Aspect = Width / (float)Height;

        public Texture2D Picture { get; private set; }

        private readonly DiscGolfHole _hole;
        private Vector2 _middle, _right, _up;
        private float _metres;              // per pixel of the picture
        private Task<Color32[]> _painting;

        private static readonly Dictionary<DiscGolfHole, GolfHoleMap> _maps = new Dictionary<DiscGolfHole, GolfHoleMap>();

        public static GolfHoleMap Of(DiscGolfHole hole)
        {
            if (!_maps.TryGetValue(hole, out GolfHoleMap map))
            {
                map = new GolfHoleMap(hole);
                _maps[hole] = map;
            }
            map.Collect();
            return map;
        }

        /// <summary>Has the map painted before it is needed.</summary>
        public static void Prepare(DiscGolfCourse course, int holeIndex)
        {
            if (holeIndex >= 0 && holeIndex < course.Holes.Length) Of(course.Holes[holeIndex]);
        }

        private GolfHoleMap(DiscGolfHole hole)
        {
            _hole = hole;
            Frame();
        }

        private void Collect()
        {
            if (Picture != null) return;
            if (_painting == null)
            {
                _painting = Task.Run(() => _hole.InPark ? PaintPark() : PaintField());
                return;
            }
            if (!_painting.IsCompleted) return;
            if (_painting.IsFaulted)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Hole map: {_painting.Exception}");
                Picture = Texture2D.blackTexture;
                return;
            }
            Picture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false)
            {
                name = "UltimatePark_HoleMap",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontUnloadUnusedAsset
            };
            Picture.SetPixels32(_painting.Result);
            Picture.Apply(false, true);
            _painting = null;
        }

        // ---------------------------------------------------------------------
        // PLACES ON THE MAP
        // ---------------------------------------------------------------------
        private static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);

        private void Frame()
        {
            Vector2[] line = _hole.Line ?? new[] { Flat(_hole.TeePos), Flat(_hole.BasketPos) };
            _right = (line[line.Length - 1] - line[0]).normalized;
            _up = new Vector2(-_right.y, _right.x);
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            for (int i = 0; i < line.Length; i++)
            {
                float u = Vector2.Dot(line[i] - line[0], _right), v = Vector2.Dot(line[i] - line[0], _up);
                u0 = Mathf.Min(u0, u); u1 = Mathf.Max(u1, u);
                v0 = Mathf.Min(v0, v); v1 = Mathf.Max(v1, v);
            }
            float room = _hole.InPark ? 13f : 6f, side = _hole.InPark ? 16f : 7f;
            _metres = Mathf.Max((u1 - u0 + room * 2f) / Width, (v1 - v0 + side * 2f) / Height);
            _middle = line[0] + _right * ((u0 + u1) * 0.5f) + _up * ((v0 + v1) * 0.5f);
        }

        /// <summary>A place in the world as a fraction of the map: x to the right, y down, like the GUI.</summary>
        public Vector2 Place(Vector3 world)
        {
            Vector2 d = Flat(world) - _middle;
            return new Vector2(0.5f + Vector2.Dot(d, _right) / (_metres * Width), 0.5f - Vector2.Dot(d, _up) / (_metres * Height));
        }

        /// <summary>Degrees clockwise from straight up on the map for a direction in the world.</summary>
        public float Heading(Vector3 direction)
        {
            Vector2 d = Flat(direction);
            return Mathf.Atan2(Vector2.Dot(d, _right), Vector2.Dot(d, _up)) * Mathf.Rad2Deg;
        }

        private Vector2 World(float px, float py) => _middle + _right * ((px - Width * 0.5f) * _metres) + _up * ((py - Height * 0.5f) * _metres);

        private Vector2 Pixel(Vector2 world)
        {
            Vector2 d = world - _middle;
            return new Vector2(Vector2.Dot(d, _right) / _metres + Width * 0.5f, Vector2.Dot(d, _up) / _metres + Height * 0.5f);
        }

        // ---------------------------------------------------------------------
        // PAINTING (worker thread; row 0 is the bottom)
        // ---------------------------------------------------------------------
        private static Color32 Dye(Color c, float f = 1f)
        {
            return new Color32((byte)(Mathf.Clamp01(c.r * f) * 255f), (byte)(Mathf.Clamp01(c.g * f) * 255f), (byte)(Mathf.Clamp01(c.b * f) * 255f), 255);
        }

        private static void Blend(Color32[] pixels, int x, int y, Color c, float amount)
        {
            if (amount <= 0f || x < 0 || y < 0 || x >= Width || y >= Height) return;
            Color32 old = pixels[y * Width + x];
            amount = Mathf.Min(1f, amount);
            pixels[y * Width + x] = new Color32(
                (byte)(old.r + (Mathf.Clamp01(c.r) * 255f - old.r) * amount),
                (byte)(old.g + (Mathf.Clamp01(c.g) * 255f - old.g) * amount),
                (byte)(old.b + (Mathf.Clamp01(c.b) * 255f - old.b) * amount), 255);
        }

        private static void Disc(Color32[] pixels, Vector2 at, float radius, Color c, float amount)
        {
            int x0 = Mathf.FloorToInt(at.x - radius - 1f), x1 = Mathf.CeilToInt(at.x + radius + 1f), y0 = Mathf.FloorToInt(at.y - radius - 1f), y1 = Mathf.CeilToInt(at.y + radius + 1f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - at.x, dy = y + 0.5f - at.y;
                    Blend(pixels, x, y, c, Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy)) * amount);
                }
        }

        /// <summary>A box on the ground: its centre, half its size, and the direction of its long side.</summary>
        private void Box(Color32[] pixels, Vector2 center, Vector2 along, float halfLength, float halfWidth, Color c, float amount)
        {
            Vector2 at = Pixel(center), a = new Vector2(Vector2.Dot(along, _right), Vector2.Dot(along, _up)), b = new Vector2(-a.y, a.x);
            float hl = halfLength / _metres, hw = halfWidth / _metres, reach = hl + hw + 1f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(at.x - reach)), x1 = Mathf.Min(Width - 1, Mathf.CeilToInt(at.x + reach));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(at.y - reach)), y1 = Mathf.Min(Height - 1, Mathf.CeilToInt(at.y + reach));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var d = new Vector2(x + 0.5f - at.x, y + 0.5f - at.y);
                    float inside = Mathf.Min(hl - Mathf.Abs(Vector2.Dot(d, a)), hw - Mathf.Abs(Vector2.Dot(d, b)));
                    Blend(pixels, x, y, c, Mathf.Clamp01(inside + 0.5f) * amount);
                }
        }

        private void LineOfPlay(Color32[] pixels, Vector2[] line)
        {
            float carry = 9f;
            for (int i = 1; i < line.Length; i++)
            {
                Vector2 a = Pixel(line[i - 1]), b = Pixel(line[i]);
                float length = (b - a).magnitude;
                for (float s = carry; s < length; s += 9f)
                {
                    Disc(pixels, Vector2.Lerp(a, b, s / length), 1.25f, Color.white, 0.75f);
                    carry = s + 9f - length;
                }
            }
        }

        private void TeeMark(Color32[] pixels)
        {
            Vector2 tee = Flat(_hole.TeePos), way = (Flat(_hole.AimPoint) - tee).normalized;
            float least = 5f * _metres;
            Box(pixels, tee, way, Mathf.Max(2.1f, least * 1.5f), Mathf.Max(1.2f, least), new Color(0.15f, 0.17f, 0.18f), 0.8f);
            Box(pixels, tee, way, Mathf.Max(1.8f, least * 1.5f - _metres * 1.5f), Mathf.Max(0.9f, least - _metres * 1.5f), new Color(0.88f, 0.88f, 0.85f), 1f);
        }

        // In the order of ParkGround: sand, gravel, paved, green, path, fairway, forest, meadow, rough
        private static readonly Color[] GroundColors =
        {
            new Color(0.88f, 0.79f, 0.58f), new Color(0.60f, 0.58f, 0.55f), new Color(0.62f, 0.63f, 0.63f), new Color(0.55f, 0.80f, 0.36f), new Color(0.70f, 0.57f, 0.39f),
            new Color(0.40f, 0.66f, 0.26f), new Color(0.23f, 0.31f, 0.17f), new Color(0.47f, 0.56f, 0.24f), new Color(0.29f, 0.48f, 0.19f)
        };

        private Color32[] PaintPark()
        {
            var pixels = new Color32[Width * Height];
            var here = ParkGround.NewBuffer();
            var heights = new float[(Width + 1) * (Height + 1)];
            for (int y = 0; y <= Height; y++)
                for (int x = 0; x <= Width; x++)
                {
                    Vector2 w = World(x, y);
                    heights[y * (Width + 1) + x] = UltimateParkTerrain.HeightAt(w.x, w.y);
                }

            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    Vector2 w = World(x + 0.5f, y + 0.5f);
                    int k = y * (Width + 1) + x;
                    float h = heights[k], hx = heights[k + 1] - h, hy = heights[k + Width + 1] - h;
                    Color c;
                    if (UltimateParkTerrain.WaterAt(w.x, w.y, out float level) && h < level)
                    {
                        c = Color.Lerp(new Color(0.42f, 0.70f, 0.74f), new Color(0.16f, 0.42f, 0.55f), Mathf.Clamp01((level - h) * 2.2f));
                    }
                    else if (UltimateParkTerrain.InStadiumBlock(w.x, w.y))
                    {
                        c = new Color(0.45f, 0.47f, 0.50f);
                    }
                    else
                    {
                        c = GroundColors[ParkGround.ZoneAt(w.x, w.y, here)];
                        // Lit from the upper left, with a line every two metres of height
                        float light = 1f + Mathf.Clamp((hx * 0.75f - hy * 0.65f) / _metres, -0.36f, 0.30f);
                        bool contour = Mathf.Floor(h * 0.5f) != Mathf.Floor((h + hx) * 0.5f) || Mathf.Floor(h * 0.5f) != Mathf.Floor((h + hy) * 0.5f);
                        c *= contour ? light * 0.86f : light;
                    }
                    bool outside = w.x < UltimateParkTerrain.PlayMinX || w.x > UltimateParkTerrain.PlayMaxX || w.y < UltimateParkTerrain.PlayMinZ || w.y > UltimateParkTerrain.PlayMaxZ;
                    if (outside) c = Color.Lerp(c, new Color(0.30f, 0.16f, 0.15f), 0.45f) * ((x + y) % 12 < 6 ? 0.62f : 0.78f);
                    pixels[y * Width + x] = Dye(c);
                }
            }

            ParkDeck[] decks = UltimateParkLayout.Decks;
            for (int i = 0; i < decks.Length; i++)
            {
                Vector2 d = decks[i].B - decks[i].A;
                Box(pixels, (decks[i].A + decks[i].B) * 0.5f, d.normalized, d.magnitude * 0.5f, decks[i].HalfWidth, new Color(0.71f, 0.52f, 0.34f), 1f);
            }
            Solids(pixels);
            Trees(pixels);
            LineOfPlay(pixels, _hole.Line);
            TeeMark(pixels);
            return pixels;
        }

        private void Solids(Color32[] pixels)
        {
            float reach = _metres * Width * 0.6f;
            ParkSolid[] solids = UltimateParkLayout.Solids;
            for (int i = 0; i < solids.Length; i++)
            {
                ParkSolid s = solids[i];
                var at = new Vector2(s.Center.x, s.Center.z);
                if (s.Reach < 0.30f || (at - _middle).sqrMagnitude > reach * reach) continue;
                Color c = s.Stuff == ParkStuff.Wood ? new Color(0.47f, 0.33f, 0.22f) : s.Stuff == ParkStuff.Stone ? new Color(0.67f, 0.67f, 0.65f) : new Color(0.50f, 0.56f, 0.60f);
                if (s.Round) Disc(pixels, Pixel(at), Mathf.Max(0.9f, s.Half.x / _metres), c, 1f);
                else Box(pixels, at, new Vector2(s.Sin, s.Cos), s.Half.z, Mathf.Max(s.Half.x, _metres * 0.6f), c, 1f);
            }
        }

        private void Trees(Color32[] pixels)
        {
            float reach = _metres * Width * 0.6f;
            ParkTree[] trees = UltimateParkLayout.Trees;
            var near = new List<int>();
            for (int i = 0; i < trees.Length; i++)
                if ((Flat(trees[i].Pos) - _middle).sqrMagnitude < reach * reach) near.Add(i);
            near.Sort((a, b) => (trees[a].Pos.y + trees[a].Height).CompareTo(trees[b].Pos.y + trees[b].Height));
            for (int i = 0; i < near.Count; i++)
            {
                ParkTree t = trees[near[i]];
                Vector2 at = Pixel(Flat(t.Pos));
                float r = t.CrownRadius * 0.82f / _metres;
                Color c = ParkPlants.LeafColor(t.Kind, t.Variant);
                Disc(pixels, at + new Vector2(r * 0.18f, -r * 0.22f), r, new Color(0.05f, 0.09f, 0.05f), 0.45f);
                Disc(pixels, at, r, ParkMesh.Shade(c, 0.88f), 0.96f);
                Disc(pixels, at + new Vector2(-r * 0.22f, r * 0.25f), r * 0.55f, ParkMesh.Shade(c, 1.22f), 0.75f);
            }
        }

        private Color32[] PaintField()
        {
            var pixels = new Color32[Width * Height];
            float hw = UltimateRulesManager.FieldHalfWidth, hl = UltimateRulesManager.FieldHalfLength, end = UltimateRulesManager.EndzoneZThreshold;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    Vector2 w = World(x + 0.5f, y + 0.5f);
                    float ax = Mathf.Abs(w.x), az = Mathf.Abs(w.y), line = Mathf.Max(0.16f, _metres * 0.7f);
                    bool field = ax < hw && az < hl;
                    Color c = !field ? new Color(0.23f, 0.38f, 0.20f) : az < end ? new Color(0.36f, 0.61f, 0.25f) : w.y > 0f ? new Color(0.24f, 0.46f, 0.70f) : new Color(0.70f, 0.31f, 0.26f);
                    if (field && Mathf.Repeat(w.y, 8f) < 4f) c *= 0.93f;
                    bool white = (Mathf.Abs(ax - hw) < line && az < hl + line) || (Mathf.Abs(az - hl) < line && ax < hw + line) || (Mathf.Abs(az - end) < line && ax < hw);
                    if (white) c = new Color(0.94f, 0.95f, 0.93f);
                    pixels[y * Width + x] = Dye(c);
                }
            }
            LineOfPlay(pixels, new[] { Flat(_hole.TeePos), Flat(_hole.BasketPos) });
            TeeMark(pixels);
            return pixels;
        }
    }
}
