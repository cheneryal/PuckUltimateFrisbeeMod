using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // WHAT STANDS WHERE IN THE PARK
    // =========================================================================
    // Trees, props, landmarks and the shapes that discs and players bump into. Worked out once from fixed
    // numbers, so the server and every client get the same park without sending any of it.
    // =========================================================================
    public struct ParkTree
    {
        public Vector3 Pos;
        public byte Kind;
        public byte Variant;
        public float Scale;
        public float Yaw;

        public float TrunkRadius => ParkPlants.TrunkRadius[Kind] * Scale;
        public float Height => ParkPlants.Height[Kind] * Scale;
        public float CrownLow => ParkPlants.CrownLow[Kind] * Scale;
        public float CrownRadius => ParkPlants.CrownRadius[Kind] * Scale;
        public bool Conifer => Kind != ParkPlants.Maple && Kind != ParkPlants.Birch;
    }

    public enum ParkPropKind : byte
    {
        Rock, Stump, Log, Driftwood, Bush, Reeds, LilyPad, Step,
        Bench, Bin, PicnicTable, Lamp, Fence, Seawall, Curb,
        RowBoat, Goose, GooseGrazing, GooseSwimming, Heron, Lion, BeaverLodge, FirePit
    }

    public struct ParkProp
    {
        public ParkPropKind Kind;
        public Vector3 Pos;
        public float Yaw;
        public float Size;
        public float Rise;
        public int Seed;
    }

    public enum ParkLandmarkKind : byte { HollowTree, Lighthouse, LionsGate, Gun, Bridge, Lookout, FinishGate, MapBoard }

    public struct ParkLandmark
    {
        public ParkLandmarkKind Kind;
        public Vector3 Pos;
        public float Yaw;
        public int Deck;    // bridges: index into Decks
    }

    /// <summary>A floor above the ground: bridges, the dock, the lookout.</summary>
    public struct ParkDeck
    {
        public Vector2 A, B;
        public float HalfWidth, Y0, Y1, Arch;
        public bool Railing;

        public float HeightAt(float t) => Mathf.Lerp(Y0, Y1, t) + Arch * Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);

        public bool Over(float x, float z, out float y)
        {
            Vector2 d = B - A;
            float len2 = d.sqrMagnitude;
            float px = x - A.x, pz = z - A.y;
            float t = (px * d.x + pz * d.y) / len2;
            y = 0f;
            if (t < 0f || t > 1f) return false;
            if (Mathf.Abs(px * d.y - pz * d.x) / Mathf.Sqrt(len2) > HalfWidth) return false;
            y = HeightAt(t);
            return true;
        }
    }

    public enum ParkStuff : byte { Wood, Stone, Metal }

    /// <summary>Something solid: an upright round post that can get thinner, a dome, or a box turned about the vertical.</summary>
    public struct ParkSolid
    {
        public Vector3 Center;
        public Vector3 Half;    // round: x = radius at the foot, z = radius at the top, y = half the height
        public float Sin, Cos;
        public bool Round, Dome;
        public bool Players, Discs;
        public ParkStuff Stuff;

        public float Reach => Round ? Mathf.Max(Half.x, Half.z) : Mathf.Sqrt(Half.x * Half.x + Half.z * Half.z);
    }

    public static class UltimateParkLayout
    {
        public static ParkTree[] Trees;
        public static ParkProp[] Props;
        public static ParkLandmark[] Landmarks;
        public static ParkDeck[] Decks;
        public static ParkSolid[] Solids;

        public static readonly Vector3 Fountain = new Vector3(136f, 0.92f, 60f);

        private const float HashCell = 8f;
        private const int HashX = 56, HashZ = 56;
        private static int[] _solidStart, _solidList, _crownStart, _crownList;
        private static bool _built;

        private static float H(int a, int b, int seed) => UltimateParkTerrain.Hash(a, b, seed);

        public static Vector3 Ground(float x, float z) => new Vector3(x, UltimateParkTerrain.HeightAt(x, z), z);

        /// <summary>A point by a hole's first stretch: metres from the tee, and to the right of the line.</summary>
        public static Vector2 Along(int number, float along, float right, int segment = 0)
        {
            Vector2[] line = UltimateDiscGolfCourses.ParkHoles[number - 1].Line;
            Vector2 d = (line[segment + 1] - line[segment]).normalized;
            return line[segment] + d * along + new Vector2(d.y, -d.x) * right;
        }

        public static float YawOf(Vector2 direction) => Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;

        private static float LineYaw(int number, int segment = 0)
        {
            Vector2[] line = UltimateDiscGolfCourses.ParkHoles[number - 1].Line;
            return YawOf(line[segment + 1] - line[segment]);
        }

        /// <summary>From a hole's bend towards the inside of the corner.</summary>
        private static Vector2 InsideCorner(int number, float distance)
        {
            Vector2[] line = UltimateDiscGolfCourses.ParkHoles[number - 1].Line;
            Vector2 inward = (line[2] - line[1]).normalized - (line[1] - line[0]).normalized;
            return line[1] + inward.normalized * distance;
        }

        public static void EnsureBuilt()
        {
            if (_built) return;
            _built = true;
            UltimateParkTerrain.EnsureBuilt();

            var trees = new List<ParkTree>(2400);
            var props = new List<ParkProp>(2400);
            var marks = new List<ParkLandmark>(16);
            var decks = new List<ParkDeck>(4);
            var solids = new List<ParkSolid>(4000);
            var keepClear = new List<Vector3>(); // x, z, radius

            PlaceLandmarks(marks, decks, solids, keepClear);
            PlaceHoleFeatures(trees, props, keepClear);
            PlaceFurniture(props, keepClear);
            PlaceShores(props, decks);
            GrowForest(trees, keepClear);
            ScatterUndergrowth(props, trees, keepClear);

            for (int i = 0; i < trees.Count; i++) TrunkSolid(trees[i], solids);
            for (int i = 0; i < props.Count; i++) PropSolid(props[i], solids);
            for (int h = 0; h < 18; h++) HoleSolids(UltimateDiscGolfCourses.ParkHoles[h], solids);

            Trees = trees.ToArray();
            Props = props.ToArray();
            Landmarks = marks.ToArray();
            Decks = decks.ToArray();
            Solids = solids.ToArray();
            BuildHash();
        }

        // ---------------------------------------------------------------------
        // LANDMARKS
        // ---------------------------------------------------------------------
        private static void PlaceLandmarks(List<ParkLandmark> marks, List<ParkDeck> decks, List<ParkSolid> solids, List<Vector3> clear)
        {
            // 2: footbridge beside the creek crossing
            AddBridge(marks, decks, solids, clear, new Vector2(-69.5f, -104f), new Vector2(-70.5f, -129f), 1.0f, 1.1f, true);
            // 12: off the island
            AddBridge(marks, decks, solids, clear, new Vector2(108.8f, 21.4f), new Vector2(76.2f, 27f), 1.1f, 1.5f, true);
            // 14: dock
            AddBridge(marks, decks, solids, clear, new Vector2(85.6f, -38f), new Vector2(95.5f, -37f), 0.95f, 0f, false);

            // 5: the hollow tree, open along the line of play
            Vector2 p = Along(5, 27f, 0f);
            float yaw = LineYaw(5);
            Vector3 at = Ground(p.x, p.y);
            at.y = LowestAround(p, 3f) + 0.1f;
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.HollowTree, Pos = at, Yaw = yaw });
            clear.Add(new Vector3(p.x, p.y, 8f));
            for (int i = 0; i < 24; i++)
            {
                float a = i * Mathf.PI / 12f;
                Vector3 local = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ParkProps.HollowRadius - 0.25f);
                bool arch = Mathf.Abs(local.x) < ParkProps.HollowArchHalf - 0.05f;
                float from = arch ? ParkProps.HollowArchTop : -0.8f, to = 9.2f;
                AddRound(solids, Local(at, yaw, local) + Vector3.up * from, to - from, 0.42f, 0.36f, ParkStuff.Wood);
            }

            // 9: the little Lions Gate
            p = Along(9, 34f, 0f);
            yaw = LineYaw(9);
            at = new Vector3(p.x, LowestAround(p, 15f) + 0.35f, p.y);
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.LionsGate, Pos = at, Yaw = yaw });
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * ParkProps.GateHalf;
                for (int e = -1; e <= 1; e += 2)
                {
                    AddBox(solids, Local(at, yaw, new Vector3(x, ParkProps.GateTower * 0.5f, e * 1.2f)), new Vector3(0.5f, ParkProps.GateTower, 0.8f), yaw, ParkStuff.Metal);
                    AddBox(solids, Local(at, yaw, new Vector3(x, -0.1f, e * 1.45f)), new Vector3(1.15f, 2.1f, 1.15f), yaw, ParkStuff.Stone);
                }
                AddBox(solids, Local(at, yaw, new Vector3(x, 9.2f, 0f)), new Vector3(0.34f, 9f, 2.2f), yaw, ParkStuff.Metal);
                AddBox(solids, Local(at, yaw, new Vector3(s * (ParkProps.GateHalf + 7f), 2.3f, 0f)), new Vector3(1.7f, 6.2f, 3f), yaw, ParkStuff.Stone);
                Vector3 edge = Local(at, yaw, new Vector3(x, 0f, 0f));
                clear.Add(new Vector3(edge.x, edge.z, 5f));
                edge = Local(at, yaw, new Vector3(s * (ParkProps.GateHalf + 7f), 0f, 0f));
                clear.Add(new Vector3(edge.x, edge.z, 4.5f));
            }
            AddBox(solids, Local(at, yaw, new Vector3(0f, ParkProps.GateDeck - 0.3f, 0f)), new Vector3(ParkProps.GateHalf * 2f + 12f, 0.75f, 2.2f), yaw, ParkStuff.Metal, false);

            // 10: the lighthouse behind the basket
            p = Along(10, 82.1f + 10.5f, 0f);
            at = Ground(p.x, p.y);
            at.y = LowestAround(p, 2.6f) + 0.3f;
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.Lighthouse, Pos = at, Yaw = LineYaw(10) + 180f });
            clear.Add(new Vector3(p.x, p.y, 9f));
            AddRound(solids, at - Vector3.up * 0.6f, 1.15f, 2.7f, 2.5f, ParkStuff.Stone);
            AddRound(solids, at + Vector3.up * 0.5f, 9.9f, 1.75f, 1.05f, ParkStuff.Stone);

            // 13: the gun, looking out over the lagoon
            p = new Vector2(81.5f, 61f);
            at = Ground(p.x, p.y);
            at.y = HighestAround(p, 2.3f) - 0.12f;
            yaw = 96f;
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.Gun, Pos = at, Yaw = yaw });
            clear.Add(new Vector3(p.x, p.y, 7f));
            AddBox(solids, at, new Vector3(3.4f, 0.5f, 4.4f), yaw, ParkStuff.Stone);
            AddBox(solids, at + Vector3.up * 0.95f, new Vector3(1.3f, 1.4f, 3.2f), yaw, ParkStuff.Metal);
            AddBox(solids, at + Vector3.up * 3.35f, new Vector3(3.9f, 0.7f, 4.9f), yaw, ParkStuff.Wood, false);
            for (int i = 0; i < 4; i++)
                AddRound(solids, Local(at, yaw, new Vector3((i & 1) == 0 ? -1.5f : 1.5f, 0f, i < 2 ? -2f : 2f)), 3f, 0.11f, 0.11f, ParkStuff.Wood);

            // 4: lookout beside the tee
            p = Along(4, -0.5f, -6.4f);
            at = Ground(p.x, p.y);
            at.y = HighestAround(p, 1.8f) - 0.12f;
            yaw = LineYaw(4);
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.Lookout, Pos = at, Yaw = yaw });
            clear.Add(new Vector3(p.x, p.y, 5.5f));
            Vector3 back = Local(at, yaw, new Vector3(0f, 0f, -1.6f)), front = Local(at, yaw, new Vector3(0f, 0f, 1.6f));
            decks.Add(new ParkDeck { A = new Vector2(back.x, back.z), B = new Vector2(front.x, front.z), HalfWidth = 2.1f, Y0 = at.y + 0.35f, Y1 = at.y + 0.35f });
            AddBox(solids, Local(at, yaw, new Vector3(0f, 0.85f, 1.6f)), new Vector3(4.2f, 1.1f, 0.12f), yaw, ParkStuff.Wood);
            AddBox(solids, Local(at, yaw, new Vector3(-2.1f, 0.85f, 0f)), new Vector3(0.12f, 1.1f, 3.2f), yaw, ParkStuff.Wood);
            AddBox(solids, Local(at, yaw, new Vector3(2.1f, 0.85f, 0f)), new Vector3(0.12f, 1.1f, 3.2f), yaw, ParkStuff.Wood);

            // 18: finish at the stadium
            p = new Vector2(1.6f, -72.5f);
            at = Ground(p.x, p.y);
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.FinishGate, Pos = at, Yaw = 180f + YawOf(new Vector2(2f, 15f)) });
            yaw = marks[marks.Count - 1].Yaw;
            for (int s = -1; s <= 1; s += 2)
                AddBox(solids, Local(at, yaw, new Vector3(s * 3.3f, 2.2f, 0f)), new Vector3(0.34f, 5f, 0.34f), yaw, ParkStuff.Wood);
            AddBox(solids, Local(at, yaw, new Vector3(0f, 4.15f, 0f)), new Vector3(7f, 1.2f, 0.24f), yaw, ParkStuff.Wood, false);

            // Map of the park by the first tee
            p = Along(1, -5.2f, -5.6f);
            Vector2 look = Along(1, -1f, 0f) - p;
            at = Ground(p.x, p.y);
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.MapBoard, Pos = at, Yaw = YawOf(look) });
            AddBox(solids, at + Vector3.up * 1.4f, new Vector3(3.0f, 2.8f, 0.25f), YawOf(look), ParkStuff.Wood);
            clear.Add(new Vector3(p.x, p.y, 4f));
        }

        private static void AddBridge(List<ParkLandmark> marks, List<ParkDeck> decks, List<ParkSolid> solids, List<Vector3> clear, Vector2 a, Vector2 b, float halfWidth, float arch, bool railing)
        {
            float ya = UltimateParkTerrain.HeightAt(a.x, a.y) + 0.06f, yb = UltimateParkTerrain.HeightAt(b.x, b.y) + 0.06f;
            if (arch <= 0f) yb = ya = Mathf.Max(ya, 1.32f);
            var deck = new ParkDeck { A = a, B = b, HalfWidth = halfWidth, Y0 = ya, Y1 = yb, Arch = arch, Railing = railing };
            marks.Add(new ParkLandmark { Kind = ParkLandmarkKind.Bridge, Pos = new Vector3(a.x, 0f, a.y), Yaw = YawOf(b - a), Deck = decks.Count });
            decks.Add(deck);
            float yaw = YawOf(b - a), length = (b - a).magnitude;
            int parts = Mathf.CeilToInt(length / 3f);
            for (int i = 0; i < parts; i++)
            {
                float t = (i + 0.5f) / parts;
                Vector2 mid = Vector2.Lerp(a, b, t);
                Vector3 c = new Vector3(mid.x, deck.HeightAt(t), mid.y);
                clear.Add(new Vector3(mid.x, mid.y, 3f));
                if (!railing) continue;
                for (int s = -1; s <= 1; s += 2)
                    AddBox(solids, Local(c, yaw, new Vector3(s * halfWidth, 0.45f, 0f)), new Vector3(0.12f, 1.2f, length / parts + 0.05f), yaw, ParkStuff.Wood);
            }
        }

        // ---------------------------------------------------------------------
        // WHAT MAKES EACH HOLE ITS OWN
        // ---------------------------------------------------------------------
        private static void PlaceHoleFeatures(List<ParkTree> trees, List<ParkProp> props, List<Vector3> clear)
        {
            // 1 First Tracks: a lone maple left of the line
            AddTree(trees, clear, Along(1, 45f, -7.5f), ParkPlants.Maple, 2, 1.25f);

            // 2 Beaver Creek: lodge and gnawed stumps
            AddProp(props, ParkPropKind.BeaverLodge, new Vector2(-99f, -117f), 20f, 1f, 1, 0.55f);
            Vector2[] gnawed = { new Vector2(-104f, -107f), new Vector2(-95.5f, -107.5f), new Vector2(-98f, -127f), new Vector2(-107f, -126f), new Vector2(-90f, -106f) };
            for (int i = 0; i < gnawed.Length; i++) AddProp(props, ParkPropKind.Stump, gnawed[i], i * 70f, 0.26f + i * 0.03f, 300 + i);
            AddProp(props, ParkPropKind.Log, new Vector2(-101f, -104.5f), 65f, 0.28f, 310);

            // 3 Grouse Grind: staggered firs up the hill
            AddTree(trees, clear, Along(3, 29f, -4.8f), ParkPlants.Fir, 0, 1.05f);
            AddTree(trees, clear, Along(3, 45f, 5.2f), ParkPlants.Fir, 1, 1.15f);
            AddTree(trees, clear, Along(3, 61f, -5.8f), ParkPlants.Fir, 3, 0.95f);
            AddRocks(props, new Vector2(-206f, -112f), 5, 5f, 0.7f, 1.5f, 320);

            // 6 Third Beach: big rocks inside the corner, driftwood and a fire ring
            AddRocks(props, InsideCorner(6, 20f), 8, 6.5f, 1.4f, 3.0f, 340);
            Vector2 beach = new Vector2(-206f, 187f);
            AddProp(props, ParkPropKind.FirePit, beach, 0f, 1f, 1);
            for (int i = 0; i < 3; i++)
            {
                float a = i * 2.1f + 0.4f;
                AddProp(props, ParkPropKind.Driftwood, beach + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 2.7f, -a * Mathf.Rad2Deg, 0.30f, 350 + i);
            }
            clear.Add(new Vector3(beach.x, beach.y, 5f));

            // 7 Cathedral Cedars: an avenue of giants
            for (int i = 0; i < 7; i++)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    float along = 12.5f + i * 10.2f + (s > 0 ? 4.2f : 0f) + (H(i, s, 360) - 0.5f) * 2f;
                    AddTree(trees, clear, Along(7, along, s * (7.4f + H(i, s, 361) * 1.4f)), ParkPlants.Giant, i + (s > 0 ? 2 : 0), 0.92f + H(i, s, 362) * 0.2f);
                }
            }

            // 8 Burrard Bend: rock outcrop in the corner
            AddRocks(props, InsideCorner(8, 13.5f), 7, 5f, 1.7f, 3.3f, 370);

            // 9: lions by the bridge, on the side of the tee
            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 p = Along(9, 26.5f, s * 8.6f);
                AddProp(props, ParkPropKind.Lion, p, LineYaw(9) + 180f, 1f, 1);
                clear.Add(new Vector3(p.x, p.y, 4f));
            }

            // 13: open ground around the gun, a bench to watch from
            AddProp(props, ParkPropKind.Bench, new Vector2(77f, 53f), 80f, 1f, 1);

            // 14 Heron Cove
            AddProp(props, ParkPropKind.RowBoat, new Vector2(96f, -34.6f), 118f, 1f, 1, 0.92f - 0.13f);
            AddProp(props, ParkPropKind.Heron, new Vector2(93.5f, -52.5f), 40f, 1f, 1);

            // 15 English Bay: scattered trees on the second stretch, driftwood by the wall
            AddTree(trees, clear, Along(15, 34f, -5.5f, 1), ParkPlants.Birch, 0, 1.15f);
            AddTree(trees, clear, Along(15, 41f, 7.5f, 1), ParkPlants.Birch, 1, 1.0f);
            AddTree(trees, clear, Along(15, 66f, 5.0f, 1), ParkPlants.Maple, 0, 1.1f);
            for (int i = 0; i < 6; i++)
                AddProp(props, ParkPropKind.Driftwood, new Vector2(206.2f + H(i, 1, 380) * 1.6f, -146f + i * 13f + H(i, 2, 380) * 6f), H(i, 3, 380) * 50f - 25f, 0.26f + H(i, 4, 380) * 0.16f, 380 + i);

            // 16 Little Mountain: the basket stands on a cairn
            Vector3 cairn = UltimateDiscGolfCourses.ParkHoles[15].BasketPos;
            for (int ring = 0; ring < 3; ring++)
            {
                int n = 7 - ring * 2;
                for (int i = 0; i < n; i++)
                {
                    float a = (i + ring * 0.4f) * Mathf.PI * 2f / n, r = 1.02f - ring * 0.32f;
                    props.Add(new ParkProp { Kind = ParkPropKind.Rock, Pos = new Vector3(cairn.x + Mathf.Cos(a) * r, cairn.y + ring * 0.42f, cairn.z + Mathf.Sin(a) * r), Size = 0.52f - ring * 0.07f, Seed = 390 + ring * 10 + i, Rise = -1f });
                }
            }

            // 17 Granville Slide: a gate of two trees
            AddTree(trees, clear, Along(17, 25f, -4.3f), ParkPlants.Maple, 3, 1.05f);
            AddTree(trees, clear, Along(17, 26.5f, 4.6f), ParkPlants.Maple, 1, 1.1f);

            // 18 Home Field: the big maple inside the bend
            AddTree(trees, clear, InsideCorner(18, 9.5f), ParkPlants.Maple, 0, 1.75f);
        }

        // ---------------------------------------------------------------------
        // BENCHES, FENCES, THE SEAWALL
        // ---------------------------------------------------------------------
        private static void PlaceFurniture(List<ParkProp> props, List<Vector3> clear)
        {
            for (int n = 1; n <= 18; n++)
            {
                float yaw = LineYaw(n);
                AddProp(props, ParkPropKind.Bench, Along(n, -2.6f, -3.5f), yaw + 62f, 1f, n);
                if (n % 2 == 1) AddProp(props, ParkPropKind.Bin, Along(n, -4.4f, -2.6f), yaw, 1f, n);
            }

            // Tables on the meadows
            Vector2[] tables = { new Vector2(163f, -143f), new Vector2(158f, -137.5f), new Vector2(168.5f, -136f), new Vector2(52f, 60f), new Vector2(-56f, -40f), new Vector2(82f, 158f), new Vector2(87.5f, 154f) };
            for (int i = 0; i < tables.Length; i++)
            {
                AddProp(props, ParkPropKind.PicnicTable, tables[i], H(i, 1, 400) * 180f, 1f, i);
                clear.Add(new Vector3(tables[i].x, tables[i].y, 4.5f));
            }

            // Split-rail fence along the woods
            const float step = 3f;
            float west = UltimateParkTerrain.PlayMinX - 0.7f, south = UltimateParkTerrain.PlayMinZ - 0.7f, north = UltimateParkTerrain.PlayMaxZ + 0.7f, east = UltimateParkTerrain.PlayMaxX - 0.5f;
            int nz = Mathf.RoundToInt((north - south) / step), nx = Mathf.RoundToInt((east - west) / step);
            for (int i = 0; i < nz; i++) AddRun(props, ParkPropKind.Fence, new Vector2(west, south + i * step), new Vector2(west, south + (i + 1) * step), i);
            for (int i = 0; i < nx; i++)
            {
                AddRun(props, ParkPropKind.Fence, new Vector2(west + i * step, south), new Vector2(west + (i + 1) * step, south), 500 + i);
                AddRun(props, ParkPropKind.Fence, new Vector2(west + i * step, north), new Vector2(west + (i + 1) * step, north), 800 + i);
            }

            // Seawall, lamps and benches along the walk
            for (int i = 0; i < nz; i++)
            {
                float z0 = south + i * step, z1 = z0 + step;
                AddRun(props, ParkPropKind.Seawall, new Vector2(SeawallX(z0), z0), new Vector2(SeawallX(z1), z1), i);
            }
            for (int i = 0; i < 16; i++)
            {
                float z = -198f + i * 26f;
                AddProp(props, ParkPropKind.Lamp, new Vector2(UltimateParkTerrain.SeawallPathX(z) - 2.25f, z), 0f, 1f, i);
                if (i % 2 == 0) AddProp(props, ParkPropKind.Bench, new Vector2(UltimateParkTerrain.SeawallPathX(z + 9f) - 2.5f, z + 9f), 90f, 1f, 60 + i);
                if (i % 4 == 1) AddProp(props, ParkPropKind.Bin, new Vector2(UltimateParkTerrain.SeawallPathX(z + 2f) - 2.3f, z + 2f), 0f, 1f, 80 + i);
            }

            // The ring road around the stadium
            float bx = UltimateParkTerrain.BlockX, bz = UltimateParkTerrain.BlockZ;
            for (int i = 0; i < 32; i++)
            {
                float z = -bz + i * 4f;
                props.Add(new ParkProp { Kind = ParkPropKind.Curb, Pos = new Vector3(-bx, 0f, z), Yaw = 0f, Size = 4f, Seed = i });
                props.Add(new ParkProp { Kind = ParkPropKind.Curb, Pos = new Vector3(bx, 0f, z), Yaw = 0f, Size = 4f, Seed = 100 + i });
            }
            for (int i = 0; i < 22; i++)
            {
                float x = -bx + i * 4f;
                props.Add(new ParkProp { Kind = ParkPropKind.Curb, Pos = new Vector3(x, 0f, -bz), Yaw = 90f, Size = 4f, Seed = 200 + i });
                props.Add(new ParkProp { Kind = ParkPropKind.Curb, Pos = new Vector3(x, 0f, bz), Yaw = 90f, Size = 4f, Seed = 300 + i });
            }
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 5; i++) AddProp(props, ParkPropKind.Lamp, new Vector2(s * (bx + 4.5f), -56f + i * 28f), 0f, 1f, 20 + i);
                for (int i = 0; i < 2; i++) AddProp(props, ParkPropKind.Lamp, new Vector2(-22f + i * 44f, s * (bz + 4.5f)), 0f, 1f, 30 + i);
            }

            // Log steps where a path is steep
            Vector2[][] paths = UltimateParkTerrain.Paths;
            for (int p = 0; p < paths.Length; p++)
            {
                for (int k = 1; k < paths[p].Length; k++)
                {
                    Vector2 a = paths[p][k - 1], b = paths[p][k], d = (b - a).normalized;
                    float len = (b - a).magnitude;
                    for (float s = 0.5f; s < len; s += 1.25f)
                    {
                        Vector2 at = a + d * s;
                        float drop = UltimateParkTerrain.HeightAt(at.x + d.x, at.y + d.y) - UltimateParkTerrain.HeightAt(at.x - d.x, at.y - d.y);
                        if (Mathf.Abs(drop) > 0.30f) AddProp(props, ParkPropKind.Step, at, YawOf(d), 1.9f, p * 100 + (int)(s * 4f));
                    }
                }
            }
        }

        public static float SeawallX(float z) => UltimateParkTerrain.SeawallPathX(z) + 2.15f;

        private static void AddRun(List<ParkProp> props, ParkPropKind kind, Vector2 a, Vector2 b, int seed)
        {
            Vector3 at = Ground(a.x, a.y);
            float rise = UltimateParkTerrain.HeightAt(b.x, b.y) - at.y;
            props.Add(new ParkProp { Kind = kind, Pos = at, Yaw = YawOf(b - a), Rise = rise, Size = (b - a).magnitude, Seed = seed });
        }

        // ---------------------------------------------------------------------
        // WATER'S EDGE
        // ---------------------------------------------------------------------
        private static void PlaceShores(List<ParkProp> props, List<ParkDeck> decks)
        {
            for (int b = 0; b < UltimateParkTerrain.Basins.Length; b++)
            {
                UltimateParkTerrain.Basin basin = UltimateParkTerrain.Basins[b];
                float around = Mathf.PI * (basin.Radius.x + basin.Radius.y);
                int n = Mathf.RoundToInt(around / 1.25f);
                for (int i = 0; i < n; i++)
                {
                    float a = i * Mathf.PI * 2f / n;
                    if (!FindShore(b, a, -0.55f - H(i, b, 410) * 0.7f, out Vector2 p)) continue;
                    float thick = UltimateParkTerrain.Noise(p.x / 9f, p.y / 9f, 411);
                    if (NearDeck(decks, p, 2.2f)) continue;
                    if (thick > 0.52f && H(i, b, 412) < 0.8f)
                        AddProp(props, ParkPropKind.Reeds, p, H(i, b, 413) * 360f, 1.0f + H(i, b, 414) * 0.75f, b * 1000 + i);
                    else if (H(i, b, 415) < 0.13f)
                        AddProp(props, ParkPropKind.Rock, p, 0f, 0.35f + H(i, b, 416) * 0.6f, b * 1000 + i);
                    if (thick > 0.45f && H(i, b, 417) < 0.42f && FindShore(b, a, -2.2f - H(i, b, 418) * 3.5f, out Vector2 q) && UltimateParkTerrain.WaterAt(q.x, q.y, out float level) && !NearDeck(decks, q, 1.8f))
                        props.Add(new ParkProp { Kind = ParkPropKind.LilyPad, Pos = new Vector3(q.x, level + 0.05f, q.y), Yaw = H(i, b, 419) * 360f, Size = 0.26f + H(i, b, 420) * 0.26f, Seed = b * 1000 + i });
                }
            }

            // Rocks and reeds around the island
            for (int i = 0; i < 26; i++)
            {
                float a = i * Mathf.PI * 2f / 26f + H(i, 1, 430) * 0.2f;
                Vector2 c = UltimateParkTerrain.Basins[0].Island;
                Vector2 p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (UltimateParkTerrain.Basins[0].IslandRadius + 0.2f + H(i, 2, 430) * 1.2f);
                if (NearDeck(decks, p, 2.4f)) continue;
                if (H(i, 3, 430) < 0.45f) AddProp(props, ParkPropKind.Rock, p, 0f, 0.35f + H(i, 4, 430) * 0.55f, 4300 + i);
                else if (H(i, 3, 430) < 0.62f) AddProp(props, ParkPropKind.Reeds, p, a * 57f, 1.0f, 4300 + i);
            }

            // Geese on the grass and on the water
            Vector2[] flocks = { new Vector2(178.5f, 63f), new Vector2(67f, 4f), new Vector2(160f, -66f) };
            for (int f = 0; f < flocks.Length; f++)
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 2.4f, r = 0.8f + i * 0.62f;
                    AddProp(props, H(i, f, 440) < 0.5f ? ParkPropKind.GooseGrazing : ParkPropKind.Goose, flocks[f] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, H(i, f, 441) * 360f, 0.92f + H(i, f, 442) * 0.2f, i);
                }
        }

        private static bool NearDeck(List<ParkDeck> decks, Vector2 p, float distance)
        {
            for (int i = 0; i < decks.Count; i++)
            {
                Vector2 d = decks[i].B - decks[i].A;
                float t = Mathf.Clamp01(Vector2.Dot(p - decks[i].A, d) / d.sqrMagnitude);
                if ((decks[i].A + d * t - p).magnitude < distance) return true;
            }
            return false;
        }

        /// <summary>The point at a given distance from the water's edge, looking out from the middle of a basin.</summary>
        private static bool FindShore(int basin, float angle, float distance, out Vector2 point)
        {
            UltimateParkTerrain.Basin b = UltimateParkTerrain.Basins[basin];
            Vector2 d = new Vector2(Mathf.Cos(angle) * b.Radius.x, Mathf.Sin(angle) * b.Radius.y);
            float lo = 0.55f, hi = 1.45f;
            for (int i = 0; i < 14; i++)
            {
                float mid = (lo + hi) * 0.5f;
                Vector2 p = b.Center + d * mid;
                if (UltimateParkTerrain.ShoreDistance(basin, p.x, p.y) < distance) lo = mid;
                else hi = mid;
            }
            point = b.Center + d * lo;
            // Where two bays meet there is no shore
            for (int o = 0; o < UltimateParkTerrain.Basins.Length; o++)
                if (o != basin && UltimateParkTerrain.ShoreDistance(o, point.x, point.y) < distance - 0.6f) return false;
            return true;
        }

        // ---------------------------------------------------------------------
        // WOODS
        // ---------------------------------------------------------------------
        private static bool Blocked(List<Vector3> clear, float x, float z, float extra)
        {
            for (int i = 0; i < clear.Count; i++)
            {
                float dx = x - clear[i].x, dz = z - clear[i].y, r = clear[i].z + extra;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        private static void GrowForest(List<ParkTree> trees, List<Vector3> clear)
        {
            const float step = 6.2f;
            float x0 = UltimateParkTerrain.MinX + 1.5f, z0 = UltimateParkTerrain.MinZ + 1.5f;
            int nx = Mathf.FloorToInt((UltimateParkTerrain.MaxX - 1.5f - x0) / step), nz = Mathf.FloorToInt((UltimateParkTerrain.MaxZ - 1.5f - z0) / step);
            for (int gz = 0; gz < nz; gz++)
            {
                for (int gx = 0; gx < nx; gx++)
                {
                    float x = x0 + (gx + 0.5f + (H(gx, gz, 450) - 0.5f) * 0.78f) * step;
                    float z = z0 + (gz + 0.5f + (H(gx, gz, 451) - 0.5f) * 0.78f) * step;
                    if (UltimateParkTerrain.StadiumDistance(x, z) < 9f) continue;
                    float forest = UltimateParkTerrain.Forest(x, z), luck = H(gx, gz, 452);
                    bool woods = forest > 0.5f;
                    if (woods ? luck > 0.92f : (forest < 0.12f || luck > 0.06f)) continue;
                    if (x > 197.5f) continue; // the walk
                    if (UltimateParkTerrain.CorridorDistance(x, z) < 1.2f) continue;
                    if (UltimateParkTerrain.PathDistance(x, z) < 1.1f || UltimateParkTerrain.TeeDistance(x, z) < 4f || UltimateParkTerrain.GreenDistance(x, z) < 4f) continue;
                    if (UltimateParkTerrain.WaterAt(x, z, out _) || UltimateParkTerrain.HeightAt(x, z) < 1.15f && NearShore(x, z)) continue;
                    if (OnFenceLine(x, z) || Blocked(clear, x, z, 0f)) continue;

                    // Groves: neighbours are mostly of one kind
                    float grove = UltimateParkTerrain.Noise(x / 27f, z / 27f, 453) * 0.75f + H(gx, gz, 454) * 0.25f;
                    float wet = x > 30f ? 0.16f : 0f;
                    byte kind;
                    if (grove < 0.24f + wet) kind = (byte)(H(gx, gz, 455) < 0.55f ? ParkPlants.Birch : ParkPlants.Maple);
                    else if (grove < 0.34f + wet) kind = ParkPlants.Maple;
                    else if (grove < 0.60f + wet * 0.5f) kind = ParkPlants.Cedar;
                    else kind = ParkPlants.Fir;
                    if (!woods && kind == ParkPlants.Fir) kind = ParkPlants.Maple;
                    float old = new Vector2(x + 146f, z - 120f).magnitude;
                    float scale = 0.82f + H(gx, gz, 456) * 0.5f;
                    if (old < 62f && H(gx, gz, 457) < 0.34f) { kind = ParkPlants.Giant; scale = 0.78f + H(gx, gz, 456) * 0.32f; }

                    trees.Add(new ParkTree { Pos = Ground(x, z), Kind = kind, Variant = (byte)(H(gx, gz, 458) * 3.99f), Scale = scale, Yaw = H(gx, gz, 459) * 360f });
                }
            }
        }

        private static bool NearShore(float x, float z)
        {
            for (int i = 0; i < UltimateParkTerrain.Basins.Length; i++)
                if (UltimateParkTerrain.ShoreDistance(i, x, z) < 2.5f) return true;
            return false;
        }

        private static bool OnFenceLine(float x, float z)
        {
            float west = Mathf.Abs(x - (UltimateParkTerrain.PlayMinX - 0.7f)), south = Mathf.Abs(z - (UltimateParkTerrain.PlayMinZ - 0.7f)), north = Mathf.Abs(z - (UltimateParkTerrain.PlayMaxZ + 0.7f));
            return Mathf.Min(west, Mathf.Min(south, north)) < 0.8f;
        }

        private static void ScatterUndergrowth(List<ParkProp> props, List<ParkTree> trees, List<Vector3> clear)
        {
            const float step = 7.4f;
            int nx = (int)((UltimateParkTerrain.PlayMaxX - UltimateParkTerrain.PlayMinX) / step), nz = (int)((UltimateParkTerrain.PlayMaxZ - UltimateParkTerrain.PlayMinZ) / step);
            for (int gz = 0; gz < nz; gz++)
            {
                for (int gx = 0; gx < nx; gx++)
                {
                    float x = UltimateParkTerrain.PlayMinX + (gx + 0.15f + H(gx, gz, 460) * 0.7f) * step;
                    float z = UltimateParkTerrain.PlayMinZ + (gz + 0.15f + H(gx, gz, 461) * 0.7f) * step;
                    if (x > 196f || UltimateParkTerrain.StadiumDistance(x, z) < 6f) continue;
                    float forest = UltimateParkTerrain.Forest(x, z), luck = H(gx, gz, 462);
                    if (UltimateParkTerrain.CorridorDistance(x, z) < 0.3f || UltimateParkTerrain.PathDistance(x, z) < 1.0f || UltimateParkTerrain.TeeDistance(x, z) < 3f) continue;
                    if (UltimateParkTerrain.WaterAt(x, z, out _) || Blocked(clear, x, z, -1f) || NearTrunk(trees, x, z, 1.0f)) continue;
                    var p = new Vector2(x, z);
                    int seed = gz * 100 + gx;
                    float size = H(gx, gz, 463), yaw = H(gx, gz, 464) * 360f;
                    if (forest > 0.5f)
                    {
                        if (luck < 0.085f) AddProp(props, ParkPropKind.Rock, p, yaw, 0.35f + size * size * 1.3f, seed);
                        else if (luck < 0.24f) AddProp(props, ParkPropKind.Bush, p, yaw, 0.55f + size * 0.5f, seed);
                        else if (luck < 0.285f) AddProp(props, ParkPropKind.Stump, p, yaw, 0.28f + size * 0.3f, seed);
                        else if (luck < 0.335f) AddProp(props, ParkPropKind.Log, p, yaw, 0.20f + size * 0.2f, seed);
                    }
                    else
                    {
                        if (luck < 0.03f) AddProp(props, ParkPropKind.Rock, p, yaw, 0.3f + size * size * 0.8f, seed);
                        else if (luck < 0.03f + forest * 0.22f) AddProp(props, ParkPropKind.Bush, p, yaw, 0.5f + size * 0.45f, seed);
                    }
                }
            }
        }

        private static bool NearTrunk(List<ParkTree> trees, float x, float z, float gap)
        {
            for (int i = 0; i < trees.Count; i++)
            {
                float dx = trees[i].Pos.x - x, dz = trees[i].Pos.z - z, r = trees[i].TrunkRadius + gap;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // SMALL HELPERS
        // ---------------------------------------------------------------------
        private static void AddTree(List<ParkTree> trees, List<Vector3> clear, Vector2 p, int kind, int variant, float scale)
        {
            trees.Add(new ParkTree { Pos = Ground(p.x, p.y), Kind = (byte)kind, Variant = (byte)(variant & 3), Scale = scale, Yaw = H((int)p.x, (int)p.y, 470) * 360f });
            clear.Add(new Vector3(p.x, p.y, 3.4f));
        }

        private static void AddProp(List<ParkProp> props, ParkPropKind kind, Vector2 p, float yaw, float size, int seed, float height = -100f)
        {
            Vector3 at = Ground(p.x, p.y);
            if (height > -50f) at.y = height;
            props.Add(new ParkProp { Kind = kind, Pos = at, Yaw = yaw, Size = size, Seed = seed });
        }

        private static void AddRocks(List<ParkProp> props, Vector2 middle, int count, float spread, float small, float large, int seed)
        {
            for (int i = 0; i < count; i++)
            {
                float a = i * 2.4f + H(i, seed, 471), r = spread * Mathf.Sqrt(i / (float)count);
                AddProp(props, ParkPropKind.Rock, middle + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, 0f, Mathf.Lerp(large, small, i / (float)count + H(i, seed, 472) * 0.15f), seed + i);
            }
        }

        private static float LowestAround(Vector2 p, float r)
        {
            float low = UltimateParkTerrain.HeightAt(p.x, p.y);
            for (int i = 0; i < 12; i++) low = Mathf.Min(low, UltimateParkTerrain.HeightAt(p.x + Mathf.Cos(i * 0.5236f) * r, p.y + Mathf.Sin(i * 0.5236f) * r));
            return low;
        }

        private static float HighestAround(Vector2 p, float r)
        {
            float high = UltimateParkTerrain.HeightAt(p.x, p.y);
            for (int i = 0; i < 12; i++) high = Mathf.Max(high, UltimateParkTerrain.HeightAt(p.x + Mathf.Cos(i * 0.5236f) * r, p.y + Mathf.Sin(i * 0.5236f) * r));
            return high;
        }

        public static Vector3 Local(Vector3 origin, float yaw, Vector3 p)
        {
            float a = yaw * Mathf.Deg2Rad, s = Mathf.Sin(a), c = Mathf.Cos(a);
            return new Vector3(origin.x + p.x * c + p.z * s, origin.y + p.y, origin.z - p.x * s + p.z * c);
        }

        // ---------------------------------------------------------------------
        // SOLID SHAPES
        // ---------------------------------------------------------------------
        private static void AddRound(List<ParkSolid> list, Vector3 foot, float height, float r0, float r1, ParkStuff stuff, bool players = true, bool dome = false)
        {
            list.Add(new ParkSolid { Round = true, Dome = dome, Center = foot + Vector3.up * (height * 0.5f), Half = new Vector3(r0, height * 0.5f, r1), Cos = 1f, Players = players, Discs = true, Stuff = stuff });
        }

        private static void AddBox(List<ParkSolid> list, Vector3 center, Vector3 size, float yaw, ParkStuff stuff, bool players = true, bool discs = true)
        {
            float a = yaw * Mathf.Deg2Rad;
            list.Add(new ParkSolid { Center = center, Half = size * 0.5f, Sin = Mathf.Sin(a), Cos = Mathf.Cos(a), Players = players, Discs = discs, Stuff = stuff });
        }

        private static void TrunkSolid(ParkTree t, List<ParkSolid> list)
        {
            float r = t.TrunkRadius;
            float top = t.Conifer ? t.Height * 0.84f : t.CrownLow + (t.Height - t.CrownLow) * 0.35f;
            AddRound(list, t.Pos - Vector3.up * 0.4f, top + 0.4f, r * 1.12f, r * (t.Conifer ? 0.30f : 0.62f), ParkStuff.Wood);
        }

        private static void PropSolid(ParkProp p, List<ParkSolid> list)
        {
            switch (p.Kind)
            {
                case ParkPropKind.Rock:
                    if (p.Size < 0.30f) return;
                    RockSize(p, out Vector3 r, out float middle);
                    AddRound(list, p.Pos + Vector3.up * (middle - r.y), r.y * 2f, (r.x + r.z) * 0.5f, (r.x + r.z) * 0.5f, ParkStuff.Stone, p.Size > 0.55f, true);
                    return;
                case ParkPropKind.Stump:
                    AddRound(list, p.Pos - Vector3.up * 0.2f, StumpHeight(p) + 0.2f, p.Size * 1.2f, p.Size, ParkStuff.Wood);
                    return;
                case ParkPropKind.Log:
                case ParkPropKind.Driftwood:
                    AddBox(list, p.Pos + Vector3.up * p.Size * 0.8f, new Vector3(p.Size * 1.8f, p.Size * 1.8f, LogLength(p)), p.Yaw, ParkStuff.Wood);
                    return;
                case ParkPropKind.Bench:
                    AddBox(list, Local(p.Pos, p.Yaw, new Vector3(0f, 0.24f, 0f)), new Vector3(1.75f, 0.50f, 0.52f), p.Yaw, ParkStuff.Wood);
                    AddBox(list, Local(p.Pos, p.Yaw, new Vector3(0f, 0.72f, -0.29f)), new Vector3(1.75f, 0.50f, 0.12f), p.Yaw, ParkStuff.Wood);
                    return;
                case ParkPropKind.Bin:
                    AddRound(list, p.Pos, 0.95f, 0.30f, 0.28f, ParkStuff.Metal);
                    return;
                case ParkPropKind.PicnicTable:
                    AddBox(list, p.Pos + Vector3.up * 0.39f, new Vector3(0.95f, 0.78f, 2.1f), p.Yaw, ParkStuff.Wood);
                    AddBox(list, p.Pos + Vector3.up * 0.23f, new Vector3(1.85f, 0.47f, 2.1f), p.Yaw, ParkStuff.Wood);
                    return;
                case ParkPropKind.Lamp:
                    AddRound(list, p.Pos, 4f, 0.10f, 0.07f, ParkStuff.Metal);
                    return;
                case ParkPropKind.Seawall:
                    AddBox(list, Local(p.Pos, p.Yaw, new Vector3(0f, 0.30f + p.Rise * 0.5f, p.Size * 0.5f)), new Vector3(0.66f, 1.12f, p.Size + 0.06f), p.Yaw, ParkStuff.Stone, false);
                    return;
                case ParkPropKind.Lion:
                    AddBox(list, p.Pos + Vector3.up * 0.35f, new Vector3(1.4f, 1.2f, 3f), p.Yaw, ParkStuff.Stone);
                    AddBox(list, Local(p.Pos, p.Yaw, new Vector3(0f, 1.4f, 0.1f)), new Vector3(0.9f, 1f, 2.3f), p.Yaw, ParkStuff.Stone);
                    return;
                case ParkPropKind.BeaverLodge:
                    AddRound(list, p.Pos - Vector3.up * 0.8f, 1.9f, 1.75f, 1.75f, ParkStuff.Wood, true, true);
                    return;
                case ParkPropKind.RowBoat:
                    AddBox(list, p.Pos + Vector3.up * 0.2f, new Vector3(1.3f, 0.6f, 3.7f), p.Yaw, ParkStuff.Wood);
                    return;
            }
        }

        private static void HoleSolids(DiscGolfHole hole, List<ParkSolid> list)
        {
            AddRound(list, hole.BasketPos, hole.BasketHeight + 0.95f, 0.05f, 0.05f, ParkStuff.Metal, true);
            SignPlace(hole, out Vector3 pos, out float yaw);
            AddBox(list, pos + Vector3.up * 1.0f, new Vector3(1.6f, 2f, 0.16f), yaw, ParkStuff.Wood);
        }

        /// <summary>The board with the map of a hole: right of the pad, turned to whoever stands on it.</summary>
        public static void SignPlace(DiscGolfHole hole, out Vector3 pos, out float yaw)
        {
            Vector2 p = Along(hole.Number, 1.7f, 3.05f), pad = Along(hole.Number, -0.9f, 0f);
            pos = Ground(p.x, p.y);
            yaw = YawOf(pad - p);
        }

        // Sizes that the shapes and the solids have to agree on
        public static void RockSize(ParkProp p, out Vector3 radius, out float middle)
        {
            float s = p.Size;
            radius = new Vector3(s * (0.8f + H(p.Seed, 3, 160) * 0.5f), s * (0.5f + H(p.Seed, 4, 160) * 0.35f), s * (0.8f + H(p.Seed, 5, 160) * 0.5f));
            middle = radius.y * 0.35f;
        }

        public static float StumpHeight(ParkProp p) => 0.35f + H(p.Seed, 6, 160) * 0.35f;
        public static float LogLength(ParkProp p) => 2.6f + H(p.Seed, 7, 160) * 2.6f;

        // ---------------------------------------------------------------------
        // LOOKING THINGS UP
        // ---------------------------------------------------------------------
        /// <summary>The mouth of the Nine O'Clock Gun.</summary>
        public static Vector3 GunMuzzle => GunPoint(new Vector3(0f, 1.36f, 1.74f));
        public static Vector3 GunDirection => GunPoint(new Vector3(0f, 0.09f, 1f)) - GunPoint(Vector3.zero);

        private static Vector3 GunPoint(Vector3 local)
        {
            EnsureBuilt();
            for (int i = 0; i < Landmarks.Length; i++)
                if (Landmarks[i].Kind == ParkLandmarkKind.Gun) return Local(Landmarks[i].Pos, Landmarks[i].Yaw, local);
            return local;
        }

        private static int CellOf(float x, float z)
        {
            int cx = Mathf.Clamp((int)((x - UltimateParkTerrain.MinX) / HashCell), 0, HashX - 1);
            int cz = Mathf.Clamp((int)((z - UltimateParkTerrain.MinZ) / HashCell), 0, HashZ - 1);
            return cz * HashX + cx;
        }

        private static void BuildHash()
        {
            Fill(Solids.Length, i => Solids[i].Center, i => Solids[i].Reach + 0.6f, out _solidStart, out _solidList);
            Fill(Trees.Length, i => Trees[i].Pos, i => Trees[i].CrownRadius * 1.1f + 0.3f, out _crownStart, out _crownList);
        }

        private static void Fill(int count, System.Func<int, Vector3> where, System.Func<int, float> reach, out int[] start, out int[] list)
        {
            var cells = new List<int>[HashX * HashZ];
            for (int i = 0; i < count; i++)
            {
                Vector3 p = where(i);
                float r = reach(i);
                int x0 = Mathf.Clamp((int)((p.x - r - UltimateParkTerrain.MinX) / HashCell), 0, HashX - 1), x1 = Mathf.Clamp((int)((p.x + r - UltimateParkTerrain.MinX) / HashCell), 0, HashX - 1);
                int z0 = Mathf.Clamp((int)((p.z - r - UltimateParkTerrain.MinZ) / HashCell), 0, HashZ - 1), z1 = Mathf.Clamp((int)((p.z + r - UltimateParkTerrain.MinZ) / HashCell), 0, HashZ - 1);
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        int c = cz * HashX + cx;
                        if (cells[c] == null) cells[c] = new List<int>(8);
                        cells[c].Add(i);
                    }
            }
            start = new int[cells.Length + 1];
            var all = new List<int>(count * 2);
            for (int c = 0; c < cells.Length; c++)
            {
                start[c] = all.Count;
                if (cells[c] != null) all.AddRange(cells[c]);
            }
            start[cells.Length] = all.Count;
            list = all.ToArray();
        }

        /// <summary>Solids that can be touched near this spot: indices list[from..to).</summary>
        public static void SolidsNear(float x, float z, out int[] list, out int from, out int to)
        {
            int c = CellOf(x, z);
            list = _solidList;
            from = _solidStart[c];
            to = _solidStart[c + 1];
        }

        public static void TreesNear(float x, float z, out int[] list, out int from, out int to)
        {
            int c = CellOf(x, z);
            list = _crownList;
            from = _crownStart[c];
            to = _crownStart[c + 1];
        }

        /// <summary>The floor under a point at height y: the land, or a bridge if the point is above it.</summary>
        public static float FloorAt(float x, float y, float z, out Vector3 normal, out bool deck)
        {
            float ground = UltimateParkTerrain.HeightAt(x, z);
            normal = UltimateParkTerrain.NormalAt(x, z);
            deck = false;
            if (Decks == null) return ground;
            for (int i = 0; i < Decks.Length; i++)
            {
                if (!Decks[i].Over(x, z, out float top) || y < top - 0.35f || top < ground) continue;
                ground = top;
                normal = Vector3.up;
                deck = true;
            }
            return ground;
        }
    }
}
