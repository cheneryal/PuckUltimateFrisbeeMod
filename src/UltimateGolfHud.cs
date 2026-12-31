using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // DISC GOLF ON SCREEN: COURSE PICKER, HOLE MAP, SCORECARD, MARKERS
    // =========================================================================
    // Part of the warmup card. Every block is written once and called twice: first only to find out how tall
    // it gets, then to draw it.
    // =========================================================================
    public partial class UltimateWarmupClientController
    {
        private const float PickerStays = 8f;
        private const float LeaveWithin = 2.5f;
        private const float ResultStays = 14f;

        private static readonly Color GolfGreen = new Color(0.24f, 0.90f, 0.52f);
        private static readonly Color ExitOrange = new Color(1f, 0.52f, 0.36f);
        private static readonly Color PinGold = new Color(1f, 0.86f, 0.25f);

        private bool _picking;
        private byte _pick = UltimateDiscGolfCourses.CedarId;
        private float _pickUntil;
        private float _leaveAskedAt = -100f;

        private bool _cardOpen;
        private float _resultUntil = -1f;
        private GolfResult _result;
        private bool _resultTaken;

        private float _panelBottom;     // of the warmup card, as it was drawn last
        private Texture2D _dotTex, _arrowTex;
        private GUIStyle _cellStyle, _mutedStyle, _lineStyle, _scoreStyle;
        private float _golfStyleScale = -1f;

        private sealed class GolfRow
        {
            public string Name;
            public Color Color;
            public byte[] Scores;
            public int Hole = -1;       // being played, -1 when done
            public bool Me;
        }

        private sealed class GolfResult
        {
            public DiscGolfCourse Course;
            public List<GolfRow> Rows;
            public float Seconds;
        }

        // ---------------------------------------------------------------------
        // KEYS
        // ---------------------------------------------------------------------
        /// <summary>True if a key belonged to the disc golf.</summary>
        private bool GolfKeys()
        {
            float now = Time.unscaledTime;
            bool golfing = UltimateWarmupPlayground.ClientGolfActive;
            if (golfing || now > _pickUntil) _picking = false;

            if (UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.GolfScorecard))
            {
                bool result = now < _resultUntil;
                if (golfing || result)
                {
                    _cardOpen = !_cardOpen && !result;
                    _resultUntil = -1f;
                    return true;
                }
            }
            if (_picking && UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.RecallDisc))
            {
                _picking = false;
                UltimateWarmupPlayground.ClientRequestDiscGolf(_pick);
                return true;
            }
            if (!UltimateKeybindManager.WasPressedThisFrame(UltimateBindAction.ToggleDiscGolf)) return false;

            if (golfing)
            {
                bool begun = UltimateWarmupPlayground.ClientGolfHasThrown || UltimateWarmupPlayground.ClientGolfHoleIndex > 0;
                if (begun && now - _leaveAskedAt > LeaveWithin)
                {
                    _leaveAskedAt = now;
                    UltimateWarmupPlayground.EnqueueClientToast("LEAVE THE ROUND?",
                        $"Press [{UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.ToggleDiscGolf)}] again to stop here.", "#e67e22", LeaveWithin);
                    return true;
                }
                UltimateWarmupPlayground.ClientRequestDiscGolf(UltimateWarmupPlayground.LeaveGolf);
                return true;
            }
            if (!UltimatePark.Exists)
            {
                UltimateWarmupPlayground.ClientRequestDiscGolf(UltimateDiscGolfCourses.StadiumId);
                return true;
            }
            if (_picking) _pick = (byte)((_pick + 1) % UltimateDiscGolfCourses.All.Length);
            _picking = true;
            _pickUntil = now + PickerStays;
            return true;
        }

        // ---------------------------------------------------------------------
        // SMALL HELPERS
        // ---------------------------------------------------------------------
        private void EnsureGolfStyles(float uiScale)
        {
            if (_dotTex == null)
            {
                const int n = 32;
                _dotTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
                _arrowTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
                var dot = new Color32[n * n];
                var arrow = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x - 15.5f, dy = y - 15.5f;
                        dot[y * n + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(15f - Mathf.Sqrt(dx * dx + dy * dy))));
                        // A pointer that looks up: two long sides, notched at the bottom
                        float side = 14.5f - (y - 1f) * 0.5f - Mathf.Abs(dx), notch = y - (8f - Mathf.Abs(dx) * 0.55f);
                        arrow[y * n + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(Mathf.Min(side, notch))));
                    }
                _dotTex.SetPixels32(dot);
                _dotTex.Apply(false, true);
                _arrowTex.SetPixels32(arrow);
                _arrowTex.Apply(false, true);
            }
            if (_cellStyle != null && Mathf.Abs(uiScale - _golfStyleScale) <= 0.02f) return;
            _golfStyleScale = uiScale;
            _cellStyle = new GUIStyle(_leaderboardNameStyle) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            _mutedStyle = new GUIStyle(_recordRowStyle) { fontSize = Mathf.RoundToInt(12f * uiScale), normal = { textColor = Shown(0.62f, 0.71f, 0.83f) } };
            _lineStyle = new GUIStyle(_leaderboardNameStyle) { fontSize = Mathf.RoundToInt(11f * uiScale) };
            _scoreStyle = new GUIStyle(_leaderboardNameStyle) { alignment = TextAnchor.MiddleRight };
        }

        /// <summary>The game draws a HUD colour darker than it is given. This one comes out as asked.</summary>
        private static Color Shown(float r, float g, float b) => new Color(r, g, b).gamma;

        private void DrawShape(Texture2D shape, Vector2 center, float size, Color color, float turn = 0f)
        {
            Matrix4x4 before = GUI.matrix;
            Color old = GUI.color;
            if (turn != 0f) GUIUtility.RotateAroundPivot(turn, center);
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - size * 0.5f, center.y - size * 0.5f, size, size), shape);
            GUI.color = old;
            GUI.matrix = before;
        }

        private static string ScoreColor(int vsPar) => vsPar < 0 ? "#69F0AE" : vsPar == 0 ? "#4FC3F7" : "#FF8A65";

        private static int VsPar(DiscGolfCourse course, byte[] scores, out int strokes, out int played)
        {
            int par = 0;
            strokes = 0;
            played = 0;
            for (int i = 0; i < course.Holes.Length; i++)
            {
                if (scores[i] == 0) continue;
                strokes += scores[i];
                par += course.Holes[i].Par;
                played++;
            }
            return strokes - par;
        }

        /// <summary>Everyone on this course, the best score first, and me with what my own card says.</summary>
        private static List<GolfRow> RowsOn(byte courseId)
        {
            ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;
            var rows = new List<GolfRow>();
            List<UltimateWarmupPlayground.ActiveGolferVisual> golfers = UltimateWarmupPlayground.ClientActiveGolfers;
            for (int i = 0; i < golfers.Count; i++)
            {
                if (golfers[i].CourseId != courseId) continue;
                bool mine = golfers[i].ClientId == me;
                rows.Add(new GolfRow
                {
                    Name = golfers[i].PlayerName,
                    Color = golfers[i].Color,
                    Scores = (byte[])(mine ? UltimateWarmupPlayground.ClientGolfScores : golfers[i].Scores).Clone(),
                    Hole = golfers[i].HoleIndex,
                    Me = mine
                });
            }
            DiscGolfCourse course = UltimateDiscGolfCourses.Get(courseId);
            rows.Sort((a, b) => VsPar(course, a.Scores, out _, out _).CompareTo(VsPar(course, b.Scores, out _, out _)));
            return rows;
        }

        private static Puck MyGolfDisc()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || nm.SpawnManager == null) return null;
            foreach (KeyValuePair<ulong, ulong> entry in UltimateWarmupPlayground.ClientDiscGolfOwners)
            {
                if (entry.Value != nm.LocalClientId) continue;
                if (nm.SpawnManager.SpawnedObjects.TryGetValue(entry.Key, out NetworkObject disc) && disc != null) return disc.GetComponent<Puck>();
            }
            return null;
        }

        /// <summary>In a round the marker with the distance shows the way to the disc, so nothing else has to.</summary>
        public static bool MarksGolfDisc(Puck disc)
        {
            return UltimateRulesManager.IsWarmup && UltimateWarmupPlayground.ClientGolfActive && disc == MyGolfDisc();
        }

        private static bool IsInHand(Puck disc)
        {
            return disc != null && UltimateNetworkSync.ClientDiscStates.TryGetValue(disc.NetworkObjectId, out var state) && state.HolderClientId != ulong.MaxValue;
        }

        // ---------------------------------------------------------------------
        // CHOOSING A COURSE
        // ---------------------------------------------------------------------
        private float DrawCoursePicker(float x, float y, float w, float uiScale, bool draw)
        {
            float top = y, rowH = Mathf.Round(46f * uiScale), gap = Mathf.Round(5f * uiScale), pad = Mathf.Round(10f * uiScale);
            DiscGolfCourse[] courses = UltimateDiscGolfCourses.All;
            GolfHoleMap.Prepare(courses[Mathf.Clamp(_pick, 0, courses.Length - 1)], 0);
            for (int i = 0; i < courses.Length; i++)
            {
                DiscGolfCourse c = courses[i];
                if (draw)
                {
                    bool on = i == _pick;
                    Rect row = new Rect(x, y, w, rowH);
                    DrawRect(row, on ? new Color(GolfGreen.r, GolfGreen.g, GolfGreen.b, 0.22f) : new Color(1f, 1f, 1f, 0.05f));
                    DrawBorder(row, on ? new Color(GolfGreen.r, GolfGreen.g, GolfGreen.b, 0.85f) : new Color(1f, 1f, 1f, 0.12f), on ? 1.5f : 1f);
                    float half = Mathf.Round(rowH * 0.5f), lift = Mathf.Round(3f * uiScale);
                    float metres = c.Length;
                    string size = $"PAR {c.Par}  •  {(metres >= 1000f ? $"{metres / 1000f:F1} km" : $"{metres:F0} m")}";
                    DrawShadowLabel(new Rect(x + pad, y + lift, w * 0.55f, half), c.Name, _bannerHeaderStyle, 1f, on ? Color.white : new Color(0.85f, 0.90f, 0.97f));
                    DrawShadowLabel(new Rect(x + w * 0.5f, y + lift, w * 0.5f - pad, half), size, _bannerTagStyle, 1f, on ? Color.white : new Color(0.86f, 0.88f, 0.92f));
                    GolfCourseRecord r = UltimateWarmupPlayground.GolfRecords[i];
                    string best = r.BestVsPar < 900 ? $"   Best {UltimateWarmupPlayground.FormatScoreVsPar(r.BestVsPar)}, {r.BestHolder}" : "";
                    DrawShadowLabel(new Rect(x + pad, y + half - lift, w - pad * 2f, half), c.Blurb + best, _mutedStyle, 1f, Color.white);
                }
                y += rowH + gap;
            }
            y += Mathf.Round(3f * uiScale);
            float keyH = Mathf.Round(29f * uiScale), between = Mathf.Round(8f * uiScale), cell = (w - between) * 0.5f;
            if (draw)
            {
                DrawKeyActionCell(new Rect(x, y, cell, keyH), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.ToggleDiscGolf), "Next Course", new Color(0.36f, 0.66f, 1f), uiScale);
                DrawKeyActionCell(new Rect(x + cell + between, y, cell, keyH), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.RecallDisc), "Tee Off", GolfGreen, uiScale, true);
                float left = Mathf.Clamp01((_pickUntil - Time.unscaledTime) / PickerStays);
                DrawRect(new Rect(x, y + keyH + Mathf.Round(4f * uiScale), w * left, Mathf.Round(2f * uiScale)), new Color(GolfGreen.r, GolfGreen.g, GolfGreen.b, 0.7f));
            }
            return y + keyH + Mathf.Round(6f * uiScale) - top;
        }

        // ---------------------------------------------------------------------
        // THE HOLE BEING PLAYED
        // ---------------------------------------------------------------------
        private float DrawGolfHole(float x, float y, float w, float uiScale, Color accent, bool draw)
        {
            float top = y, gap = Mathf.Round(8f * uiScale);
            byte courseId = UltimateWarmupPlayground.ClientGolfCourseId;
            DiscGolfHole hole = UltimateDiscGolfCourses.GetHole(courseId, UltimateWarmupPlayground.ClientGolfHoleIndex);

            float titleH = Mathf.Round(21f * uiScale);
            if (draw)
            {
                string high = hole.BasketHeight > 2f ? "  •  RAISED" : "";
                DrawShadowLabel(new Rect(x, y, w * 0.62f, titleH), hole.Name, _bannerHeaderStyle, 1f, Color.white);
                DrawShadowLabel(new Rect(x + w * 0.4f, y, w * 0.6f, titleH), $"PAR {hole.Par}  •  {hole.Length:F0} m{high}", _bannerTagStyle, 1f, Color.white);
            }
            y += titleH;

            int vsPar = UltimateWarmupPlayground.ClientGolfTotalVsPar;
            string line = $"<color=#9BB8DB>Strokes</color> <b>{UltimateWarmupPlayground.ClientGolfHoleStrokes}</b>   •   " +
                          $"<color=#9BB8DB>Total</color> <color={ScoreColor(vsPar)}><b>{UltimateWarmupPlayground.FormatScoreVsPar(vsPar)}</b></color>";
            float lineH = Mathf.Round(20f * uiScale);
            if (draw) GUI.Label(new Rect(x, y, w, lineH + 4f), line, _bodyRichStyle);
            y += lineH;
            if (!string.IsNullOrEmpty(hole.Tip))
            {
                float tipH = _mutedStyle.CalcHeight(new GUIContent(hole.Tip), w);
                if (draw) GUI.Label(new Rect(x, y, w, tipH + 2f), hole.Tip, _mutedStyle);
                y += tipH;
            }
            y += Mathf.Round(5f * uiScale);

            float mapH = Mathf.Round(w / GolfHoleMap.Aspect);
            if (draw) DrawHoleMap(new Rect(x, y, w, mapH), hole, courseId, uiScale, accent);
            y += mapH + gap;

            float keyH = Mathf.Round(29f * uiScale), between = Mathf.Round(6f * uiScale), cell = (w - between * 2f) / 3f;
            if (draw)
            {
                bool asked = Time.unscaledTime - _leaveAskedAt < LeaveWithin;
                DrawKeyActionCell(new Rect(x, y, cell, keyH), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.RecallDisc), "To Lie", accent, uiScale);
                DrawKeyActionCell(new Rect(x + cell + between, y, cell, keyH), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.GolfScorecard), "Card", new Color(0.36f, 0.66f, 1f), uiScale);
                DrawKeyActionCell(new Rect(x + (cell + between) * 2f, y, cell, keyH), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.ToggleDiscGolf), asked ? "Sure?" : "Leave", ExitOrange, uiScale, asked);
            }
            y += keyH;

            List<GolfRow> rows = RowsOn(courseId);
            if (rows.Count < 2) return y - top;
            y += gap;
            float rowH = Mathf.Round(22f * uiScale), pad = Mathf.Round(8f * uiScale);
            DiscGolfCourse course = UltimateDiscGolfCourses.Get(courseId);
            for (int i = 0; i < rows.Count && i < 5; i++)
            {
                if (draw)
                {
                    GolfRow g = rows[i];
                    int theirs = VsPar(course, g.Scores, out _, out int played);
                    DrawRect(new Rect(x, y, w, rowH - 2f), new Color(1f, 1f, 1f, g.Me ? 0.11f : 0.045f));
                    DrawRect(new Rect(x, y, Mathf.Round(4f * uiScale), rowH - 2f), g.Color);
                    DrawShadowLabel(new Rect(x + pad + 4f, y, w * 0.55f, rowH - 2f), g.Name, _leaderboardNameStyle, 1f, Color.white);
                    DrawShadowLabel(new Rect(x + w * 0.5f, y, w * 0.24f, rowH - 2f), $"Hole {course.NumberOf(g.Hole)}", _leaderboardNameStyle, 1f, Shown(0.64f, 0.73f, 0.86f));
                    ColorUtility.TryParseHtmlString(ScoreColor(theirs), out Color tone);
                    DrawShadowLabel(new Rect(x + w * 0.7f, y, w * 0.3f - pad, rowH - 2f), played == 0 ? "-" : UltimateWarmupPlayground.FormatScoreVsPar(theirs), _scoreStyle, 1f, Shown(tone.r, tone.g, tone.b));
                }
                y += rowH;
            }
            return y - top;
        }

        private void DrawHoleMap(Rect r, DiscGolfHole hole, byte courseId, float uiScale, Color accent)
        {
            GolfHoleMap map = GolfHoleMap.Of(hole);
            DrawRect(r, new Color(0.12f, 0.17f, 0.12f, 1f));
            if (map.Picture != null) GUI.DrawTexture(r, map.Picture);
            DrawBorder(r, new Color(1f, 1f, 1f, 0.35f), 1f);

            Vector2 On(Vector3 world)
            {
                Vector2 p = map.Place(world);
                return new Vector2(r.x + Mathf.Clamp(p.x, 0.012f, 0.988f) * r.width, r.y + Mathf.Clamp(p.y, 0.03f, 0.97f) * r.height);
            }

            // The basket
            Vector2 basket = On(hole.BasketPos);
            DrawShape(_dotTex, basket, 15f * uiScale, new Color(0f, 0f, 0f, 0.75f));
            DrawShape(_dotTex, basket, 12f * uiScale, PinGold);
            DrawShape(_dotTex, basket, 5f * uiScale, new Color(0.15f, 0.12f, 0.02f));

            NetworkManager nm = NetworkManager.Singleton;
            ulong me = nm != null ? nm.LocalClientId : ulong.MaxValue;
            List<UltimateWarmupPlayground.ActiveGolferVisual> golfers = UltimateWarmupPlayground.ClientActiveGolfers;
            for (int i = 0; i < golfers.Count; i++)
            {
                if (golfers[i].ClientId == me || UltimateDiscGolfCourses.GetHole(golfers[i].CourseId, golfers[i].HoleIndex) != hole) continue;
                Player other = PlayerRegistry.GetPlayerByClientId(golfers[i].ClientId);
                if (other == null || other.PlayerBody == null) continue;
                Vector2 at = On(other.PlayerBody.transform.position);
                DrawShape(_dotTex, at, 11f * uiScale, new Color(0f, 0f, 0f, 0.7f));
                DrawShape(_dotTex, at, 8f * uiScale, golfers[i].Color);
            }

            Puck disc = MyGolfDisc();
            if (disc != null && !IsInHand(disc))
            {
                Vector2 at = On(disc.transform.position);
                DrawShape(_dotTex, at, 11f * uiScale, Color.white);
                DrawShape(_dotTex, at, 8f * uiScale, accent);
            }

            Player self = PlayerRegistry.GetPlayerByClientId(me);
            Camera cam = Camera.main;
            if (self == null || self.PlayerBody == null || cam == null) return;
            Vector2 here = On(self.PlayerBody.transform.position);
            float heading = map.Heading(cam.transform.forward);
            DrawShape(_arrowTex, here, 20f * uiScale, new Color(0f, 0f, 0f, 0.8f), heading);
            DrawShape(_arrowTex, here, 14f * uiScale, Color.white, heading);
        }

        // ---------------------------------------------------------------------
        // RECORDS
        // ---------------------------------------------------------------------
        /// <summary>In a round the two records of that course, otherwise the best score on every course.</summary>
        private static void AddGolfRecords(List<string> lines)
        {
            DiscGolfCourse[] courses = UltimateDiscGolfCourses.All;
            for (int i = 0; i < courses.Length; i++)
            {
                GolfCourseRecord r = UltimateWarmupPlayground.GolfRecords[i];
                bool golfing = UltimateWarmupPlayground.ClientGolfActive;
                if (golfing && i != UltimateWarmupPlayground.ClientGolfCourseId) continue;
                if (r.BestVsPar < 900)
                {
                    string time = r.BestSeconds > 0f ? $" • {UltimateWarmupPlayground.FormatDuration(r.BestSeconds)}" : "";
                    lines.Add($"<color=#9BB8DB>{(golfing ? "Best Round" : courses[i].Name)}:</color>  <color=#69F0AE><b>{UltimateWarmupPlayground.FormatScoreVsPar(r.BestVsPar)}</b></color><color=#D8E6F8>{time} ({r.BestHolder})</color>");
                }
                if (golfing && r.FastestSeconds > 0f)
                    lines.Add($"<color=#9BB8DB>Fastest Round:</color>  <color=#4FC3F7><b>{UltimateWarmupPlayground.FormatDuration(r.FastestSeconds)}</b></color> <color=#D8E6F8>({UltimateWarmupPlayground.FormatScoreVsPar(r.FastestVsPar)}, {r.FastestHolder})</color>");
            }
        }

        // ---------------------------------------------------------------------
        // SCORECARD
        // ---------------------------------------------------------------------
        /// <summary>Called when something new came from the server: keeps the finished card for a while.</summary>
        private void WatchGolfRound()
        {
            if (!UltimateWarmupPlayground.ClientGolfActive)
            {
                _cardOpen = false;
                _resultTaken = false;
                return;
            }
            DiscGolfCourse course = UltimateDiscGolfCourses.Get(UltimateWarmupPlayground.ClientGolfCourseId);
            GolfHoleMap.Prepare(course, UltimateWarmupPlayground.ClientGolfHoleIndex + 1);
            bool done = true;
            for (int i = 0; i < course.Holes.Length; i++)
                if (UltimateWarmupPlayground.ClientGolfScores[i] == 0) done = false;
            if (!done)
            {
                _resultTaken = false;
                return;
            }
            if (_resultTaken) return;
            _resultTaken = true;
            _result = new GolfResult { Course = course, Rows = RowsOn(course.Id), Seconds = UltimateWarmupPlayground.ClientGolfElapsedBase };
            for (int i = 0; i < _result.Rows.Count; i++)
                if (_result.Rows[i].Me) _result.Rows[i].Hole = -1;
            _resultUntil = Time.unscaledTime + ResultStays;
            _cardOpen = false;
        }

        private void DrawScorecard(float uiScale)
        {
            bool result = _result != null && Time.unscaledTime < _resultUntil;
            if (!result && !(_cardOpen && UltimateWarmupPlayground.ClientGolfActive)) return;

            DiscGolfCourse course = result ? _result.Course : UltimateDiscGolfCourses.Get(UltimateWarmupPlayground.ClientGolfCourseId);
            List<GolfRow> rows = result ? _result.Rows : RowsOn(course.Id);
            int n = course.Holes.Length, shown = Mathf.Min(rows.Count, 10);
            bool two = n > 9;

            float pad = Mathf.Round(16f * uiScale), nameW = Mathf.Round(168f * uiScale), cellW = Mathf.Round((two ? 34f : 44f) * uiScale), sumW = Mathf.Round(46f * uiScale);
            float titleH = Mathf.Round(42f * uiScale), headH = Mathf.Round(22f * uiScale), rowH = Mathf.Round(31f * uiScale), footH = Mathf.Round(30f * uiScale);
            float w = pad * 2f + nameW + n * cellW + sumW * (two ? 4f : 2f), h = titleH + headH * 3f + rowH * shown + footH + pad;
            float free = Screen.width - Mathf.Round(414f * uiScale);
            Rect r = new Rect(Mathf.Round(free > w + 24f ? (free - w) * 0.5f : (Screen.width - w) * 0.5f), Mathf.Round(Screen.height * 0.2f), w, h);

            DrawRect(new Rect(r.x + 3f, r.y + 4f, r.width, r.height), new Color(0f, 0f, 0f, 0.45f));
            DrawRect(r, new Color(0.05f, 0.07f, 0.11f, 0.95f));
            DrawRect(new Rect(r.x, r.y, r.width, titleH), new Color(GolfGreen.r, GolfGreen.g, GolfGreen.b, 0.20f));
            DrawBorder(r, new Color(GolfGreen.r, GolfGreen.g, GolfGreen.b, 0.6f), 1.5f);

            string title = result ? $"{course.Name.ToUpperInvariant()}  •  ROUND COMPLETE" : course.Name.ToUpperInvariant();
            string right = result && _result.Seconds > 0f ? UltimateWarmupPlayground.FormatDuration(_result.Seconds) : $"PAR {course.Par}  •  {course.Length:F0} m";
            DrawShadowLabel(new Rect(r.x + pad, r.y, w * 0.6f, titleH), title, _bannerHeaderStyle, 1f, Color.white);
            DrawShadowLabel(new Rect(r.x + w * 0.5f, r.y, w * 0.5f - pad, titleH), right, _bannerTagStyle, 1f, Color.white);

            float x0 = r.x + pad + nameW, y = r.y + titleH;
            Color faint = Shown(0.64f, 0.73f, 0.86f);
            float ColumnX(int hole) => x0 + hole * cellW + (two && hole >= 9 ? sumW : 0f);
            float outX = x0 + 9 * cellW, inX = x0 + 18 * cellW + sumW, totalX = x0 + n * cellW + (two ? sumW * 2f : 0f);

            void Line(string name, System.Func<int, string> value, System.Func<int, int, string> sum, Color color)
            {
                DrawShadowLabel(new Rect(r.x + pad, y, nameW, headH), name, _lineStyle, 1f, faint);
                for (int i = 0; i < n; i++) DrawShadowLabel(new Rect(ColumnX(i), y, cellW, headH), value(i), _cellStyle, 1f, color);
                if (two)
                {
                    DrawShadowLabel(new Rect(outX, y, sumW, headH), sum(0, 9), _cellStyle, 1f, faint);
                    DrawShadowLabel(new Rect(inX, y, sumW, headH), sum(9, 18), _cellStyle, 1f, faint);
                }
                DrawShadowLabel(new Rect(totalX, y, sumW, headH), sum(0, n), _cellStyle, 1f, faint);
                y += headH;
            }
            string Sum(int from, int to, System.Func<int, float> of)
            {
                float s = 0f;
                for (int i = from; i < to; i++) s += of(i);
                return s.ToString("F0");
            }
            Line("HOLE", i => course.NumberOf(i).ToString(), (a, b) => a == 0 && b == 9 && two ? "OUT" : a == 9 ? "IN" : "TOT", Color.white);
            Line("METRES", i => course.Holes[i].Length.ToString("F0"), (a, b) => Sum(a, b, i => course.Holes[i].Length), faint);
            Line("PAR", i => course.Holes[i].Par.ToString(), (a, b) => Sum(a, b, i => course.Holes[i].Par), new Color(1f, 0.92f, 0.60f));
            DrawRect(new Rect(r.x + pad, y, w - pad * 2f, 1f), new Color(1f, 1f, 1f, 0.22f));
            y += Mathf.Round(3f * uiScale);

            for (int k = 0; k < shown; k++)
            {
                GolfRow g = rows[k];
                if (g.Me) DrawRect(new Rect(r.x + 2f, y, w - 4f, rowH), new Color(1f, 1f, 1f, 0.07f));
                DrawRect(new Rect(r.x + pad, y + rowH * 0.22f, Mathf.Round(5f * uiScale), rowH * 0.56f), g.Color);
                DrawShadowLabel(new Rect(r.x + pad + Mathf.Round(12f * uiScale), y, nameW - Mathf.Round(16f * uiScale), rowH), g.Name, _leaderboardNameStyle, 1f, Color.white);
                for (int i = 0; i < n; i++) DrawScore(new Rect(ColumnX(i), y, cellW, rowH), g, i, course.Holes[i].Par, uiScale);
                int vsPar = VsPar(course, g.Scores, out int strokes, out int played);
                if (two)
                {
                    DrawShadowLabel(new Rect(outX, y, sumW, rowH), Sum(0, 9, i => g.Scores[i]), _cellStyle, 1f, faint);
                    DrawShadowLabel(new Rect(inX, y, sumW, rowH), Sum(9, 18, i => g.Scores[i]), _cellStyle, 1f, faint);
                }
                DrawShadowLabel(new Rect(totalX, y, sumW, rowH), strokes.ToString(), _cellStyle, 1f, Color.white);
                ColorUtility.TryParseHtmlString(ScoreColor(vsPar), out Color tone);
                DrawShadowLabel(new Rect(totalX + sumW, y, sumW, rowH), played == 0 ? "-" : UltimateWarmupPlayground.FormatScoreVsPar(vsPar), _cellStyle, 1f, tone);
                y += rowH;
            }

            GolfCourseRecord record = UltimateWarmupPlayground.GolfRecords[course.Id];
            string best = record.BestVsPar < 900 ? $"Course record: {UltimateWarmupPlayground.FormatScoreVsPar(record.BestVsPar)} by {record.BestHolder}" : "No course record yet";
            float footY = r.yMax - footH - Mathf.Round(4f * uiScale);
            DrawShadowLabel(new Rect(r.x + pad, footY, w * 0.7f, footH), best, _leaderboardNameStyle, 1f, new Color(1f, 0.86f, 0.42f));
            float closeW = Mathf.Round(104f * uiScale);
            DrawKeyActionCell(new Rect(r.xMax - pad - closeW, footY, closeW, footH - Mathf.Round(3f * uiScale)), UltimateKeybindManager.GetDisplayLabel(UltimateBindAction.GolfScorecard), "Close", new Color(0.36f, 0.66f, 1f), uiScale);
        }

        /// <summary>Gold for two or more under par and for aces, green for one under, orange and red above.</summary>
        private void DrawScore(Rect cell, GolfRow g, int hole, int par, float uiScale)
        {
            int score = g.Scores[hole];
            if (score == 0)
            {
                if (hole == g.Hole) DrawShape(_dotTex, cell.center, 7f * uiScale, g.Color);
                return;
            }
            int d = score - par;
            float size = Mathf.Min(cell.width, cell.height) - Mathf.Round(5f * uiScale);
            var box = new Rect(cell.center.x - size * 0.5f, cell.center.y - size * 0.5f, size, size);
            Color text = Color.white;
            if (score == 1 || d <= -2)
            {
                DrawShape(_dotTex, box.center, size, new Color(1f, 0.80f, 0.16f));
                text = new Color(0.16f, 0.11f, 0f);
            }
            else if (d == -1) DrawShape(_dotTex, box.center, size, new Color(0.13f, 0.60f, 0.34f));
            else if (d == 1) DrawRect(box, new Color(0.86f, 0.46f, 0.14f, 0.85f));
            else if (d >= 2) DrawRect(box, new Color(0.78f, 0.20f, 0.18f, 0.9f));
            if (score == 1 || d <= -2) GUI.Label(box, $"<color=#2A1C00>{score}</color>", RichCell());
            else DrawShadowLabel(cell, score.ToString(), _cellStyle, 1f, text);
        }

        private GUIStyle _richCell;

        private GUIStyle RichCell()
        {
            if (_richCell == null || _richCell.fontSize != _cellStyle.fontSize) _richCell = new GUIStyle(_cellStyle) { richText = true };
            return _richCell;
        }

        // ---------------------------------------------------------------------
        // MARKERS IN THE WORLD
        // ---------------------------------------------------------------------
        private readonly List<Rect> _markers = new List<Rect>();

        private void DrawGolfWaypoints(float uiScale)
        {
            Camera cam = Camera.main;
            _markers.Clear();
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            if (UltimateWarmupPlayground.ClientGolfActive)
            {
                DiscGolfHole hole = UltimateDiscGolfCourses.GetHole(UltimateWarmupPlayground.ClientGolfCourseId, UltimateWarmupPlayground.ClientGolfHoleIndex);
                Puck disc = MyGolfDisc();
                bool inHand = disc == null || IsInHand(disc);
                if (hole.InPark && inHand)
                {
                    Vector3 next = UltimateWarmupPlayground.NextTarget(hole, eye);
                    float far = FlatDistance(eye, next);
                    if (next != hole.BasketPos && far > 9f)
                        DrawMarker(cam, next + Vector3.up * 2.2f, $"CORNER • {far:F0}m", _remoteWaypointStyle, new Color(0.75f, 0.93f, 1f), new Color(0.30f, 0.80f, 1f), uiScale, false);
                }
                if (!inHand && FlatDistance(eye, disc.transform.position) > 5f)
                {
                    Color c = UltimateWarmupPlayground.ClientGolfDiscColor;
                    DrawMarker(cam, disc.transform.position + Vector3.up * 0.7f, $"DISC • {FlatDistance(eye, disc.transform.position):F0}m", _remoteWaypointStyle, Color.Lerp(c, Color.white, 0.45f), c, uiScale, true);
                }

                // Next to the basket nobody needs to be told where it is
                Vector3 pin = PinTop(hole);
                float left = FlatDistance(eye, hole.BasketPos);
                if (left > 8f || Vector3.Dot(cam.transform.forward, hole.BasketPos - eye) < left * 0.5f)
                    DrawMarker(cam, pin, $"PIN • {left:F0}m • PAR {hole.Par}", _waypointStyle, Color.white, PinGold, uiScale, true);
            }
            foreach (HoleVisualInstance vis in _activeHoleVisuals.Values)
            {
                if (vis == null || vis.IsLocalHole || string.IsNullOrEmpty(vis.RemoteLabel) || FlatDistance(eye, vis.Hole.BasketPos) > 65f) continue;
                DrawMarker(cam, PinTop(vis.Hole), vis.RemoteLabel, _remoteWaypointStyle, vis.AccentColor, vis.AccentColor, uiScale, false);
            }
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static Vector3 PinTop(DiscGolfHole hole) => hole.BasketPos + Vector3.up * (hole.BasketHeight + ParkProps.PlateHeight + 0.35f);

        /// <summary>A label over a place. stay: at the edge of the screen it points to what is out of sight.</summary>
        private void DrawMarker(Camera cam, Vector3 world, string text, GUIStyle style, Color textColor, Color edge, float uiScale, bool stay)
        {
            Vector3 p = cam.WorldToScreenPoint(world);
            float w = Mathf.Round(style.CalcSize(new GUIContent(text)).x + 22f * uiScale), h = Mathf.Round(25f * uiScale);
            float x = p.x, y = Screen.height - p.y - h * 0.5f - 6f;
            bool behind = p.z <= 0.1f;
            if (behind)
            {
                if (!stay) return;
                x = Screen.width - x;
                y = Screen.height * 0.72f;
            }
            // The warmup card takes the right edge
            float left = Mathf.Round(26f * uiScale) + w * 0.5f, right = Screen.width - Mathf.Round(436f * uiScale) - w * 0.5f, topY = Screen.height * 0.16f, bottomY = Screen.height * 0.74f;
            int side = 0;
            if (stay)
            {
                if (behind) side = x < Screen.width * 0.5f ? -1 : 1;
                else if (x < 0f) side = -1;
                else if (x > Screen.width) side = 1;
                y = Mathf.Clamp(y, topY, bottomY);
                if (side == 0 && x > right && y < _panelBottom) side = 1;
                if (side != 0) x = side < 0 ? left : right;
            }
            else if (x < 0f || x > Screen.width) return;

            var r = new Rect(Mathf.Round(x - w * 0.5f), Mathf.Round(y - h * 0.5f), w, h);
            // Labels in the same direction are stacked instead of covering each other
            float gap = Mathf.Round(4f * uiScale);
            for (int i = 0; i < _markers.Count; i++)
            {
                if (r.xMax + gap < _markers[i].x || r.x - gap > _markers[i].xMax || r.yMax + gap <= _markers[i].y || r.y - gap >= _markers[i].yMax) continue;
                r.y = _markers[i].y - h - gap;
                i = -1;
            }
            _markers.Add(r);
            DrawRect(r, new Color(0.05f, 0.07f, 0.11f, 0.82f));
            DrawBorder(r, new Color(edge.r, edge.g, edge.b, 0.75f), 1.5f);
            DrawShadowLabel(r, text, style, 1f, textColor);
            if (side != 0) DrawShape(_arrowTex, new Vector2(side < 0 ? r.x - 12f * uiScale : r.xMax + 12f * uiScale, r.center.y), 17f * uiScale, edge, side * 90f);
        }
    }
}
