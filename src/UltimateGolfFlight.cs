using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    public enum GolfContact : byte { Ground, Wood, Stone, Metal, Leaves, Skip, Water }

    public struct GolfEvent
    {
        public GolfContact Kind;
        public Vector3 Pos;
        public Vector3 Normal;
        public float Speed;         // how hard, in m/s
    }

    /// <summary>A disc between two physics steps.</summary>
    public struct GolfDisc
    {
        public Vector3 From;        // where the last step left it
        public Vector3 Pos;
        public Vector3 Vel;
        public Vector3 Up;
        public Vector3 Spin;        // radians per second
        public float Wobble;
        public bool Dropping;       // knocked out of its flight: it falls, the air no longer carries it
        public bool OnGround;
        public Vector3 Floor;       // the way up from what it lies on
        public int Tree;            // the last crown it flew into
        public uint Luck;
    }

    // =========================================================================
    // A DISC MEETS THE PARK
    // =========================================================================
    // Trunks, branches, rocks, slopes and water, checked along the whole path between two physics steps, so
    // even a full-power throw can't slip through a thin tree. Only maths in here: game objects, sounds and
    // scores are the business of UltimateGolfPhysics.
    // =========================================================================
    public static class UltimateGolfFlight
    {
        public const float Radius = 0.24f;
        public const float HalfThickness = 0.035f;

        private const float Stride = 0.12f;         // metres between two checks
        private const float HardLanding = 0.6f;     // slower than this it just lies or slides
        private const float Leaving = 0.3f;         // faster than this it only brushed something on its way up
        private const float DeckThickness = 0.28f;

        // By kind of ground, in the order of ParkGround: sand, gravel, paved, green, path, fairway, forest, meadow, rough
        private static readonly float[] Friction = { 14f, 8f, 3.5f, 5f, 4.5f, 5.5f, 7f, 7.5f, 8f };
        private static readonly float[] Keep = { 0.60f, 0.88f, 1.05f, 1f, 1f, 1f, 0.92f, 0.90f, 0.88f };

        /// <summary>How far the disc reaches from its centre in a direction.</summary>
        public static float Reach(Vector3 up, Vector3 direction)
        {
            float c = Mathf.Abs(Vector3.Dot(up, direction));
            return Radius * Mathf.Sqrt(Mathf.Max(0f, 1f - c * c)) + HalfThickness * c;
        }

        /// <summary>Degrees between the plate and a surface, 0 (flat on it) to 90 (on its edge).</summary>
        public static float Tilt(Vector3 up, Vector3 normal)
        {
            return Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Vector3.Dot(up, normal)))) * Mathf.Rad2Deg;
        }

        private static float Next(ref uint luck)
        {
            luck = luck * 1664525u + 1013904223u;
            return (luck >> 8) / 16777216f;
        }

        public static void Step(ref GolfDisc d, float dt, List<GolfEvent> events)
        {
            d.OnGround = false;
            Vector3 path = d.Pos - d.From;
            float length = path.magnitude;
            int parts = Mathf.Clamp(Mathf.CeilToInt(length / Stride), 1, 40);
            Vector3 q = d.From, part = path / parts;
            for (int i = 0; i < parts; i++)
            {
                Vector3 before = q;
                q += part;
                Branches(ref d, q, ref part, length / parts, events);
                if (Solids(ref d, ref q, before, events)) break;
                if (Water(ref d, ref q, before, events)) break;
                if (Floor(ref d, ref q, before, events)) break;
            }
            d.Pos = q;
            if (d.OnGround) Slide(ref d, dt);
            else if (d.Dropping) d.Vel *= 1f - 0.35f * dt;
            d.From = d.Pos;
        }

        // ---------------------------------------------------------------------
        // BRANCHES
        // ---------------------------------------------------------------------
        private static bool InCrown(ref ParkTree t, Vector3 q)
        {
            float y = q.y - t.Pos.y, low = t.CrownLow, high = t.Height;
            if (y < low || y > high) return false;
            float r = t.CrownRadius;
            if (t.Conifer) r *= 1f - (y - low) / (high - low);
            else
            {
                float h = (y - low) / (high - low) * 2f - 1f;
                r *= Mathf.Sqrt(Mathf.Max(0f, 1f - h * h));
            }
            float dx = q.x - t.Pos.x, dz = q.z - t.Pos.z;
            return dx * dx + dz * dz < r * r;
        }

        private static void Branches(ref GolfDisc d, Vector3 q, ref Vector3 part, float metres, List<GolfEvent> events)
        {
            ParkTree[] trees = UltimateParkLayout.Trees;
            UltimateParkLayout.TreesNear(q.x, q.z, out int[] list, out int from, out int to);
            for (int i = from; i < to; i++)
            {
                int index = list[i];
                if (!InCrown(ref trees[index], q)) continue;
                float keep = Mathf.Exp(-(trees[index].Conifer ? 0.26f : 0.22f) * metres);
                d.Vel *= keep;
                part *= keep;
                if (index == d.Tree) continue;

                // In between the first twigs: a little push to one side
                d.Tree = index;
                float speed = d.Vel.magnitude;
                events.Add(new GolfEvent { Kind = GolfContact.Leaves, Pos = q, Normal = -d.Vel / Mathf.Max(0.1f, speed), Speed = speed });
                Vector3 side = Vector3.Cross(Vector3.up, d.Vel);
                float push = (Next(ref d.Luck) - 0.5f) * 0.16f;
                d.Vel += side * push;
                d.Vel.y -= speed * Next(ref d.Luck) * 0.06f;
                d.Wobble = Mathf.Max(d.Wobble, 0.35f);
            }
        }

        // ---------------------------------------------------------------------
        // TRUNKS, ROCKS, WALLS
        // ---------------------------------------------------------------------
        private static bool Solids(ref GolfDisc d, ref Vector3 q, Vector3 before, List<GolfEvent> events)
        {
            ParkSolid[] solids = UltimateParkLayout.Solids;
            UltimateParkLayout.SolidsNear(q.x, q.z, out int[] list, out int from, out int to);
            bool stop = false;
            for (int round = 0; round < 3; round++)
            {
                int hit = -1;
                float depth = 0f;
                Vector3 normal = Vector3.up;
                for (int i = from; i < to; i++)
                {
                    if (!solids[list[i]].Discs || !Touch(ref solids[list[i]], q, before, d.Up, out Vector3 n, out float into) || into <= depth) continue;
                    hit = list[i];
                    depth = into;
                    normal = n;
                }
                if (hit < 0) break;

                q += normal * (depth + 0.001f);
                float toward = -Vector3.Dot(d.Vel, normal);
                if (toward > HardLanding)
                {
                    HitSolid(ref d, q, normal, toward, solids[hit].Stuff, events);
                    stop = true;
                    continue;
                }
                if (toward > 0f) d.Vel += normal * toward;
                if (normal.y > 0.6f && toward > -Leaving)
                {
                    d.OnGround = true;
                    d.Floor = normal;
                }
            }
            return stop;
        }

        /// <summary>Does the disc reach into this shape, and which way is out?</summary>
        private static bool Touch(ref ParkSolid s, Vector3 q, Vector3 before, Vector3 up, out Vector3 normal, out float depth)
        {
            normal = Vector3.up;
            depth = 0f;
            float dx = q.x - s.Center.x, dy = q.y - s.Center.y, dz = q.z - s.Center.z;
            float tall = Reach(up, Vector3.up);
            if (Mathf.Abs(dy) > s.Half.y + tall) return false;

            if (s.Round)
            {
                float far = Mathf.Max(s.Half.x, s.Half.z) + Radius;
                float d2 = dx * dx + dz * dz;
                if (d2 > far * far) return false;

                if (s.Dome)
                {
                    float a = s.Half.x, b = s.Half.y;
                    Vector3 n = new Vector3(dx / (a * a), dy / (b * b), dz / (a * a));
                    float len = n.magnitude;
                    n = len > 1e-5f ? n / len : Vector3.up;
                    float reach = Reach(up, n);
                    a += reach;
                    b += reach;
                    float f = Mathf.Sqrt(d2 / (a * a) + dy * dy / (b * b));
                    if (f >= 1f) return false;
                    n = new Vector3(dx / (a * a), dy / (b * b), dz / (a * a));
                    len = n.magnitude;
                    normal = len > 1e-5f ? n / len : Vector3.up;
                    Vector3 off = new Vector3(dx, dy, dz);
                    depth = f > 0.05f ? Vector3.Dot(off, normal) * (1f / f - 1f) : b;
                    return depth > 0f;
                }

                float dist = Mathf.Sqrt(d2), high = s.Center.y + s.Half.y;
                float r = Mathf.Lerp(s.Half.x, s.Half.z, (dy + s.Half.y) / (2f * s.Half.y));
                Vector3 side = dist > 1e-4f ? new Vector3(dx / dist, 0f, dz / dist) : Vector3.forward;
                float into = r + Reach(up, side) - dist;
                if (into <= 0f) return false;
                if (dist < r && before.y - tall > high - 0.05f)
                {
                    depth = high + tall - q.y;
                    return depth > 0f;
                }
                normal = side;
                depth = into;
                return true;
            }

            // A box, turned around its own middle
            float lx = dx * s.Cos - dz * s.Sin, lz = dx * s.Sin + dz * s.Cos;
            Vector3 ax = new Vector3(s.Cos, 0f, -s.Sin), az = new Vector3(s.Sin, 0f, s.Cos);
            float px = s.Half.x + Reach(up, ax) - Mathf.Abs(lx);
            if (px <= 0f) return false;
            float pz = s.Half.z + Reach(up, az) - Mathf.Abs(lz);
            if (pz <= 0f) return false;
            float py = s.Half.y + tall - Mathf.Abs(dy);
            if (py <= 0f) return false;
            bool above = dy > 0f && before.y - tall > s.Center.y + s.Half.y - 0.05f && Mathf.Abs(lx) < s.Half.x && Mathf.Abs(lz) < s.Half.z;
            if (above || (py < px && py < pz))
            {
                normal = dy >= 0f ? Vector3.up : Vector3.down;
                depth = py;
            }
            else if (px < pz)
            {
                normal = lx >= 0f ? ax : -ax;
                depth = px;
            }
            else
            {
                normal = lz >= 0f ? az : -az;
                depth = pz;
            }
            return true;
        }

        private static void HitSolid(ref GolfDisc d, Vector3 q, Vector3 normal, float toward, ParkStuff stuff, List<GolfEvent> events)
        {
            float speed = d.Vel.magnitude;
            float bounce = stuff == ParkStuff.Wood ? 0.28f : stuff == ParkStuff.Stone ? 0.35f : 0.30f;
            bool glancing = toward < speed * 0.35f;
            Vector3 along = d.Vel + normal * toward;
            Vector3 touch = q - normal * Reach(d.Up, normal);
            d.Vel = along * (glancing ? 0.86f : 0.75f) + normal * (toward * bounce);

            events.Add(new GolfEvent
            {
                Kind = stuff == ParkStuff.Wood ? GolfContact.Wood : stuff == ParkStuff.Stone ? GolfContact.Stone : GolfContact.Metal,
                Pos = touch,
                Normal = normal,
                Speed = toward
            });

            if (glancing || toward < 4f)
            {
                d.Wobble = Mathf.Max(d.Wobble, 0.5f);
                return;
            }
            d.Dropping = true;
            Vector3 axis = new Vector3(Next(ref d.Luck) - 0.5f, (Next(ref d.Luck) - 0.5f) * 0.4f, Next(ref d.Luck) - 0.5f) * 1.4f;
            d.Spin = Limit(d.Spin * 0.3f + (axis + Vector3.Cross(normal, Vector3.up) * 0.35f) * toward, 12f);
        }

        private static Vector3 Limit(Vector3 v, float most)
        {
            float m = v.magnitude;
            return m > most ? v * (most / m) : v;
        }

        // ---------------------------------------------------------------------
        // WATER
        // ---------------------------------------------------------------------
        private static bool Water(ref GolfDisc d, ref Vector3 q, Vector3 before, List<GolfEvent> events)
        {
            if (!UltimateParkTerrain.WaterAt(q.x, q.z, out float level)) return false;
            float below = Reach(d.Up, Vector3.up);
            if (q.y - below > level || OnDeck(q, before)) return false;

            float down = -d.Vel.y, flat = Mathf.Sqrt(d.Vel.x * d.Vel.x + d.Vel.z * d.Vel.z);
            if (!d.Dropping && flat > 14f && down < flat * 0.2f && Tilt(d.Up, Vector3.up) < 16f)
            {
                // Fast and flat it skips like a stone
                events.Add(new GolfEvent { Kind = GolfContact.Skip, Pos = new Vector3(q.x, level, q.z), Normal = Vector3.up, Speed = flat });
                q.y = level + below + 0.02f;
                d.Vel = new Vector3(d.Vel.x * 0.72f, Mathf.Max(0f, down) * 0.55f + 0.7f, d.Vel.z * 0.72f);
                d.Wobble = Mathf.Max(d.Wobble, 0.35f);
                return true;
            }
            events.Add(new GolfEvent { Kind = GolfContact.Water, Pos = new Vector3(q.x, level, q.z), Normal = Vector3.up, Speed = d.Vel.magnitude });
            return true;
        }

        private static bool OnDeck(Vector3 q, Vector3 before)
        {
            ParkDeck[] decks = UltimateParkLayout.Decks;
            for (int i = 0; i < decks.Length; i++)
                if (decks[i].Over(q.x, q.z, out float top) && before.y > top - 0.05f) return true;
            return false;
        }

        // ---------------------------------------------------------------------
        // THE GROUND
        // ---------------------------------------------------------------------
        private static bool Floor(ref GolfDisc d, ref Vector3 q, Vector3 before, List<GolfEvent> events)
        {
            float ground = UltimateParkTerrain.HeightAt(q.x, q.z);
            Vector3 n = UltimateParkTerrain.NormalAt(q.x, q.z);
            bool deck = false;
            ParkDeck[] decks = UltimateParkLayout.Decks;
            for (int i = 0; i < decks.Length; i++)
            {
                if (!decks[i].Over(q.x, q.z, out float top) || top <= ground) continue;
                if (before.y > top - 0.05f)
                {
                    ground = top;
                    n = Vector3.up;
                    deck = true;
                    continue;
                }
                float room = top - DeckThickness - (q.y + Reach(d.Up, Vector3.up));
                if (room >= 0f || top - DeckThickness < ground + 0.3f) continue;
                q.y += room;
                if (d.Vel.y < HardLanding) continue;
                HitSolid(ref d, q, Vector3.down, d.Vel.y, ParkStuff.Wood, events);
                return true;
            }

            float into = Reach(d.Up, n) - (q.y - ground) * n.y;
            if (into < -0.012f) return false;
            if (into > 0f) q.y += into / n.y;
            float toward = -Vector3.Dot(d.Vel, n);
            if (toward < -Leaving) return false;
            d.OnGround = true;
            d.Floor = n;
            if (toward <= HardLanding)
            {
                if (toward > 0f) d.Vel += n * toward;
                return false;
            }

            // Crow's landing, with the slope for the ground: the steeper the disc, the higher it jumps
            int zone = deck ? ParkGround.Path : ParkGround.ZoneAt(q.x, q.z);
            float tilt = Tilt(d.Up, n);
            Vector3 along = d.Vel + n * toward;
            float speed = along.magnitude;
            float bounce = Mathf.Lerp(0.18f, 0.42f, Mathf.Clamp01(tilt / 55f)) * (zone == ParkGround.Sand ? 0.4f : 1f);
            bool edge = speed > 1.8f && tilt > 8f;
            if (edge)
            {
                Vector3 rim = -n - d.Up * Vector3.Dot(-n, d.Up);
                float len = rim.magnitude;
                rim = len > 0.01f ? rim * (Radius / len) : Vector3.zero;
                Vector3 roll = Vector3.Cross(n, along / speed) * (speed * Mathf.Sin(tilt * Mathf.Deg2Rad) * 1.35f);
                d.Spin = Limit(d.Spin + Vector3.Cross(rim, n * (speed * 0.65f)) + roll, 14f);
            }
            d.Vel = along * ((edge ? 0.78f : 0.86f) * Keep[zone]) + n * Mathf.Max(0.15f, toward * bounce);
            events.Add(new GolfEvent { Kind = GolfContact.Ground, Pos = q, Normal = n, Speed = Mathf.Max(toward, speed * 0.5f) });
            return true;
        }

        private static void Slide(ref GolfDisc d, float dt)
        {
            float speed = d.Vel.magnitude;
            float tilt = Tilt(d.Up, d.Floor);
            float friction = Friction[ParkGround.ZoneAt(d.Pos.x, d.Pos.z)];
            if (tilt > 25f) friction *= 0.5f; // on its edge it rolls
            float slower = (friction + speed * 0.8f) * dt;
            d.Vel = speed > slower ? d.Vel * (1f - slower / speed) : Vector3.zero;

            // Nearly out of speed: it falls over onto its flat side
            if (speed < 3.5f && tilt > 2f)
            {
                Vector3 target = Vector3.Dot(d.Up, d.Floor) >= 0f ? d.Floor : -d.Floor;
                d.Spin = (d.Spin + Vector3.Cross(d.Up, target) * (12f * dt)) * (1f - 3.5f * dt);
            }
        }

        // ---------------------------------------------------------------------
        // WHERE A PLAYER CAN STAND
        // ---------------------------------------------------------------------
        /// <summary>In bounds: inside the fence, off the stadium's block and this side of the seawall.</summary>
        public static bool InBounds(float x, float z)
        {
            return UltimateParkTerrain.InPlayArea(x, z) && x < UltimateParkLayout.SeawallX(z) - 0.9f;
        }

        /// <summary>In bounds and dry, with some room to spare on every side.</summary>
        public static bool Playable(float x, float z, float margin)
        {
            if (!Dry(x, z)) return false;
            return margin <= 0f || (Dry(x + margin, z) && Dry(x - margin, z) && Dry(x, z + margin) && Dry(x, z - margin));
        }

        private static bool Dry(float x, float z) => InBounds(x, z) && !UltimateParkTerrain.WaterAt(x, z, out _);

        /// <summary>Is a round body free of trunks, rocks and walls here?</summary>
        public static bool Clear(float x, float z, float floor, float radius)
        {
            ParkSolid[] solids = UltimateParkLayout.Solids;
            UltimateParkLayout.SolidsNear(x, z, out int[] list, out int from, out int to);
            for (int i = from; i < to; i++)
            {
                ParkSolid s = solids[list[i]];
                if (!s.Players || s.Center.y - s.Half.y > floor + 1.9f || s.Center.y + s.Half.y < floor + 0.15f) continue;
                float dx = x - s.Center.x, dz = z - s.Center.z;
                if (s.Round)
                {
                    float r = Mathf.Max(s.Half.x, s.Half.z) + radius;
                    if (dx * dx + dz * dz < r * r) return false;
                    continue;
                }
                float ox = Mathf.Max(0f, Mathf.Abs(dx * s.Cos - dz * s.Sin) - s.Half.x), oz = Mathf.Max(0f, Mathf.Abs(dx * s.Sin + dz * s.Cos) - s.Half.z);
                if (ox * ox + oz * oz < radius * radius) return false;
            }
            return true;
        }

        /// <summary>The nearest place to throw from: just behind the lie if there is room, otherwise around it.</summary>
        public static Vector3 StandingSpot(Vector3 lie, Vector3 target)
        {
            Vector2 back = new Vector2(lie.x - target.x, lie.z - target.z);
            float angle = back.sqrMagnitude > 0.01f ? Mathf.Atan2(back.y, back.x) : 0f;
            float[] rings = { 0.5f, 0.9f, 1.4f, 2f, 2.8f, 3.8f, 5f };
            for (int r = 0; r < rings.Length; r++)
            {
                for (int k = 0; k < 13; k++)
                {
                    // Straight behind first, then a bit to the left, a bit to the right and so on
                    float a = angle + ((k & 1) == 0 ? k / 2 : -(k / 2 + 1)) * (Mathf.PI / 6f);
                    float x = lie.x + Mathf.Cos(a) * rings[r], z = lie.z + Mathf.Sin(a) * rings[r];
                    if (!Playable(x, z, 0.3f)) continue;
                    float floor = UltimateParkLayout.FloorAt(x, lie.y + 0.4f, z, out _, out _);
                    if (Mathf.Abs(floor - lie.y) > 2.5f || !Clear(x, z, floor, 0.55f)) continue;
                    return new Vector3(x, floor, z);
                }
            }
            return new Vector3(lie.x, UltimateParkLayout.FloorAt(lie.x, lie.y + 0.4f, lie.z, out _, out _), lie.z);
        }
    }
}
