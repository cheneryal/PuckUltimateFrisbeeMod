using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // DISC GOLF COURSES
    // =========================================================================
    // The 18-hole Stadium course is the original one and lies inside the field. The park courses lie on the
    // land around the stadium: the Cedar Nine in the woods to the west, the Lagoon Nine around the water to
    // the east, and both together as a full 18.
    // =========================================================================
    public sealed class DiscGolfHole
    {
        public string Name;
        public int Par;
        public Vector3 TeePos;
        public Vector3 BasketPos;
        public float BasketHeight = 1.35f; // centre of the chains above the ground

        // Park holes only
        public bool InPark;
        public int Number;                 // 1..18 on the full park course
        public Vector2[] Line;             // tee, bends, basket (x, z)
        public float HalfWidth = 13f;      // half the width of the gap in the trees
        public string Tip = "";

        /// <summary>Playing length along the fairway in metres.</summary>
        public float Length
        {
            get
            {
                if (Line == null || Line.Length < 2)
                    return Vector2.Distance(new Vector2(TeePos.x, TeePos.z), new Vector2(BasketPos.x, BasketPos.z));
                float sum = 0f;
                for (int i = 1; i < Line.Length; i++) sum += Vector2.Distance(Line[i - 1], Line[i]);
                return sum;
            }
        }

        /// <summary>Where to look from the tee: the first bend, or the basket on a straight hole.</summary>
        public Vector3 AimPoint => (Line != null && Line.Length > 2) ? new Vector3(Line[1].x, 0f, Line[1].y) : BasketPos;
    }

    public sealed class DiscGolfCourse
    {
        public byte Id;
        public string Name;
        public string Blurb;
        public string RecordKey;
        public bool InPark;
        public DiscGolfHole[] Holes;

        /// <summary>The number on the hole's sign: in the park the second nine goes from 10 to 18.</summary>
        public int NumberOf(int index)
        {
            DiscGolfHole hole = Holes[Mathf.Clamp(index, 0, Holes.Length - 1)];
            return hole.InPark ? hole.Number : index + 1;
        }

        public int Par
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Holes.Length; i++) sum += Holes[i].Par;
                return sum;
            }
        }

        public float Length
        {
            get
            {
                float sum = 0f;
                for (int i = 0; i < Holes.Length; i++) sum += Holes[i].Length;
                return sum;
            }
        }
    }

    public static class UltimateDiscGolfCourses
    {
        public const byte StadiumId = 0;
        public const byte CedarId = 1;
        public const byte LagoonId = 2;
        public const byte FullParkId = 3;

        // 18-Hole Stadium Course (Front 9 Par 21 + Back 9 Par 21 = Par 42)
        public static readonly DiscGolfHole[] StadiumHoles = new DiscGolfHole[]
        {
            // --- FRONT 9 ---
            new DiscGolfHole { Name = "Warmup Ace Run",     Par = 2, TeePos = new Vector3(0f, 0f, -14f),   BasketPos = new Vector3(0f, 0f, 10f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Left Sideline Bend", Par = 2, TeePos = new Vector3(11f, 0f, -18f),  BasketPos = new Vector3(-13f, 0f, 14f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Forehand Alley",     Par = 2, TeePos = new Vector3(-12f, 0f, -16f), BasketPos = new Vector3(13f, 0f, 16f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Blue Corner Pylon",  Par = 3, TeePos = new Vector3(-10f, 0f, -22f), BasketPos = new Vector3(14f, 0f, 38f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Crosswind Test",     Par = 2, TeePos = new Vector3(-15f, 0f, 4f),   BasketPos = new Vector3(15f, 0f, 6f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Sky Basket",         Par = 2, TeePos = new Vector3(0f, 0f, 22f),    BasketPos = new Vector3(0f, 0f, -4f),    BasketHeight = 3.35f },
            new DiscGolfHole { Name = "The Big Huck",       Par = 3, TeePos = new Vector3(0f, 0f, -32f),   BasketPos = new Vector3(0f, 0f, 32f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Red Endzone Island", Par = 2, TeePos = new Vector3(12f, 0f, 12f),   BasketPos = new Vector3(-8f, 0f, -36f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Front-9 Finale",     Par = 3, TeePos = new Vector3(-13f, 0f, -36f), BasketPos = new Vector3(12f, 0f, 34f),   BasketHeight = 1.35f },

            // --- BACK 9 ---
            new DiscGolfHole { Name = "Midfield Quickdraw", Par = 2, TeePos = new Vector3(14f, 0f, 18f),   BasketPos = new Vector3(-4f, 0f, 4f),    BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Hammer Loft",        Par = 2, TeePos = new Vector3(-12f, 0f, -8f),  BasketPos = new Vector3(10f, 0f, 12f),   BasketHeight = 3.85f },
            new DiscGolfHole { Name = "Sideline Slicer",    Par = 2, TeePos = new Vector3(15f, 0f, -34f),  BasketPos = new Vector3(15f, 0f, 14f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Backhand Sweeper",   Par = 2, TeePos = new Vector3(-15f, 0f, 34f),  BasketPos = new Vector3(-15f, 0f, -14f), BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Endzone Diagonal",   Par = 3, TeePos = new Vector3(-14f, 0f, 42f),  BasketPos = new Vector3(14f, 0f, -26f),  BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Elevated Corner",    Par = 2, TeePos = new Vector3(12f, 0f, -26f),  BasketPos = new Vector3(-12f, 0f, -42f), BasketHeight = 3.15f },
            new DiscGolfHole { Name = "Goal-Line Thread",   Par = 3, TeePos = new Vector3(-14f, 0f, -42f), BasketPos = new Vector3(10f, 0f, 22f),   BasketHeight = 1.35f },
            new DiscGolfHole { Name = "Tower Ace Run",      Par = 2, TeePos = new Vector3(0f, 0f, 38f),    BasketPos = new Vector3(0f, 0f, 14f),    BasketHeight = 4.10f },
            new DiscGolfHole { Name = "Full-Field Monster", Par = 3, TeePos = new Vector3(-14f, 0f, -44f), BasketPos = new Vector3(14f, 0f, 44f),   BasketHeight = 1.35f }
        };

        // Heights of tees and baskets come from the terrain, see UltimateParkTerrain.EnsureBuilt.
        public static readonly DiscGolfHole[] ParkHoles = new DiscGolfHole[]
        {
            // --- CEDAR NINE ---
            Park(1,  "First Tracks",      3, 15f, "Golf discs fly farther. Find your range.",              P(-56, -14), P(-120, -54)),
            Park(2,  "Beaver Creek",      4, 13f, "Lay up at the corner, past the creek.",    P(-84, -82), P(-78, -150), P(-142, -190)),
            Park(3,  "Grouse Grind",      3, 12f, "All uphill. Throw harder than it looks.",  P(-168, -200), P(-200, -122)),
            Park(4,  "Lookout Drop",      3, 14f, "All downhill. Take some power off.",       P(-184, -100), P(-146, -22)),
            Park(5,  "Hollow Tree",       3, 12f, "Through the tree, or bend one around it.", P(-168, 0), P(-198, 72)),
            Park(6,  "Third Beach",       4, 13f, "Dogleg right around the big rocks.",       P(-202, 100), P(-196, 176), P(-118, 188)),
            Park(7,  "Cathedral Cedars",  3, 11f, "Keep it low and straight.",                P(-134, 162), P(-158, 78)),
            Park(8,  "Burrard Bend",      4, 13f, "Sharp dogleg left. Short is safe.",        P(-140, 54), P(-72, 34), P(-62, 108)),
            Park(9,  "Lions Gate",        3, 15f, "Under the bridge and up the hill.",        P(-64, 136), P(12, 184)),

            // --- LAGOON NINE ---
            Park(10, "Brockton Point",    3, 14f, "Straight at the lighthouse.",              P(40, 192), P(122, 188)),
            Park(11, "Seawall",           4, 13f, "The wall on the left is out of bounds.",   P(150, 190), P(186, 150), P(188, 72)),
            Park(12, "Lost Lagoon",       3, 12f, "Island green. Water all around.",          P(186, 44), P(122, 20)),
            Park(13, "Nine O'Clock Gun",  4, 12f, "Lagoon left, trees right.",                P(64, 96), P(60, 20), P(62, -34)),
            Park(14, "Heron Cove",        3, 13f, "Carry the corner of the lagoon.",          P(72, -62), P(156, -46)),
            Park(15, "English Bay",       5, 13f, "The long one. Mind the pond.",             P(188, -46), P(194, -150), P(98, -198)),
            Park(16, "Little Mountain",   3, 12f, "Uphill to a raised basket.",               P(72, -184), P(116, -114)),
            Park(17, "Granville Slide",   4, 13f, "Down the hill, then left.",                P(96, -92), P(52, -102), P(34, -186)),
            Park(18, "Home Field",        4, 13f, "Finish at the stadium gate.",              P(6, -204), P(-30, -150), P(2, -84))
        };

        public static readonly DiscGolfCourse[] All = new DiscGolfCourse[]
        {
            new DiscGolfCourse { Id = StadiumId,  Name = "Stadium 18",   Blurb = "Short course on the field",     RecordKey = "stadium", InPark = false, Holes = StadiumHoles },
            new DiscGolfCourse { Id = CedarId,    Name = "Cedar Nine",   Blurb = "Hills and tall trees",          RecordKey = "cedar",   InPark = true,  Holes = Slice(ParkHoles, 0, 9) },
            new DiscGolfCourse { Id = LagoonId,   Name = "Lagoon Nine",  Blurb = "Water and the skyline",         RecordKey = "lagoon",  InPark = true,  Holes = Slice(ParkHoles, 9, 9) },
            new DiscGolfCourse { Id = FullParkId, Name = "Full Park 18", Blurb = "Both nines in one round",       RecordKey = "park",    InPark = true,  Holes = ParkHoles }
        };

        public static DiscGolfCourse Get(int id)
        {
            return (id >= 0 && id < All.Length) ? All[id] : All[0];
        }

        public static DiscGolfHole GetHole(int courseId, int holeIndex)
        {
            DiscGolfHole[] holes = Get(courseId).Holes;
            return holes[Mathf.Clamp(holeIndex, 0, holes.Length - 1)];
        }

        private static Vector2 P(float x, float z) => new Vector2(x, z);

        private static DiscGolfHole Park(int number, string name, int par, float halfWidth, string tip, params Vector2[] line)
        {
            Vector2 tee = line[0];
            Vector2 basket = line[line.Length - 1];
            return new DiscGolfHole
            {
                Name = name,
                Par = par,
                Number = number,
                InPark = true,
                HalfWidth = halfWidth,
                Tip = tip,
                Line = line,
                TeePos = new Vector3(tee.x, 0f, tee.y),
                BasketPos = new Vector3(basket.x, 0f, basket.y),
                BasketHeight = number == 16 ? 2.45f : 1.35f
            };
        }

        private static DiscGolfHole[] Slice(DiscGolfHole[] from, int start, int count)
        {
            var part = new DiscGolfHole[count];
            for (int i = 0; i < count; i++) part[i] = from[start + i];
            return part;
        }
    }
}
