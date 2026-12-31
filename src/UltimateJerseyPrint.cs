using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    /// <summary>
    /// The player's name and number as a print on the jersey. The game's own texts are flat signs that
    /// hang behind the athlete. Here their letters lie on the back of the shirt, whichever of the body
    /// builds wears it, and bend with it.
    /// </summary>
    public sealed class UltimateJerseyPrint : MonoBehaviour
    {
        private const float OffTheCloth = 0.004f;   // the print lies this far above the shirt
        private const float Piece = 0.016f;         // letters are cut into pieces of this size, so that they follow the back
        private const float Fills = 0.94f;          // a line takes up to this much of the back's width
        private const float Narrowest = 0.7f;       // a longer line gets narrower letters down to this, then smaller ones

        /// <summary>One line of print: the height of its foot over the chest bone and the height of its capitals.</summary>
        private sealed class Line
        {
            public TMP_Text Text;
            public float Foot, Tall;
            public string Said;
        }

        private readonly List<Line> _lines = new List<Line>();
        private Transform _chest;
        private SkinnedMeshRenderer[] _shirts;
        private SkinnedMeshRenderer _shirt;         // the one the print lies on now
        private SkinnedMeshRenderer _print;
        private Mesh _mesh;

        /// <summary>Takes over the two flat signs. They stay as they are if there is no shirt to print on.</summary>
        public void Initialize(Transform body, Transform chest, Transform username, Transform number)
        {
            _chest = chest;
            Add(username, 0.041f, 0.055f);
            Add(number, -0.215f, 0.2f);

            var shirts = new List<SkinnedMeshRenderer>();
            foreach (Transform part in transform)
            {
                var shirt = part.name.StartsWith("Torso_", System.StringComparison.Ordinal) ? part.GetComponent<SkinnedMeshRenderer>() : null;
                if (shirt != null && Cloth.Of(shirt, chest) != null) shirts.Add(shirt);
            }
            _shirts = shirts.ToArray();

            if (_lines.Count == 0 || _shirts.Length == 0)
            {
                enabled = false;
                return;
            }

            // Next to the athlete rather than in it: what colours the athlete's parts must leave the print alone
            var print = new GameObject("UltimateJerseyPrint");
            print.layer = _shirts[0].gameObject.layer;
            print.transform.SetParent(body, false);
            _mesh = new Mesh { name = "UltimateJerseyPrint" };
            _mesh.MarkDynamic();
            _print = print.AddComponent<SkinnedMeshRenderer>();
            _print.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _print.receiveShadows = false;

            foreach (Line line in _lines)
            {
                line.Text.enabled = false;
                foreach (Renderer sign in line.Text.GetComponentsInChildren<Renderer>(true)) sign.enabled = false;
            }
        }

        private void Add(Transform sign, float foot, float tall)
        {
            TMP_Text text = sign != null ? sign.GetComponent<TMP_Text>() : null;
            if (text != null) _lines.Add(new Line { Text = text, Foot = foot, Tall = tall });
        }

        private void LateUpdate()
        {
            SkinnedMeshRenderer shirt = null;
            for (int i = 0; i < _shirts.Length && shirt == null; i++)
            {
                if (_shirts[i] != null && _shirts[i].gameObject.activeInHierarchy) shirt = _shirts[i];
            }

            _print.enabled = shirt != null && shirt.enabled;    // the own body is hidden in first person
            if (shirt == null) return;

            bool changed = shirt != _shirt;
            for (int i = 0; i < _lines.Count; i++)
            {
                TMP_Text text = _lines[i].Text;
                string says = text != null && text.gameObject.activeInHierarchy ? text.text : null;
                if (says == _lines[i].Said) continue;
                _lines[i].Said = says;
                changed = true;
            }

            if (!changed) return;
            _shirt = shirt;
            Print();
        }

        private void OnDisable()
        {
            if (_print != null) _print.enabled = false;
        }

        private void OnDestroy()
        {
            if (_print != null) Destroy(_print.gameObject);
            if (_mesh != null) Destroy(_mesh);
        }

        // ------------------------------------------------------------------------------ printing

        private readonly List<Vector3> _points = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Vector4> _atlas = new List<Vector4>();
        private readonly List<Vector2> _face = new List<Vector2>();
        private readonly List<Color32> _colors = new List<Color32>();
        private readonly List<BoneWeight> _weights = new List<BoneWeight>();
        private readonly List<Material> _inks = new List<Material>();
        private readonly List<List<int>> _triangles = new List<List<int>>();

        private void Print()
        {
            _points.Clear(); _normals.Clear(); _atlas.Clear(); _face.Clear(); _colors.Clear(); _weights.Clear();
            _inks.Clear(); _triangles.Clear();

            Cloth cloth = Cloth.Of(_shirt, _chest);
            foreach (Line line in _lines)
            {
                if (cloth != null && !string.IsNullOrEmpty(line.Said)) Lay(line, cloth);
            }

            Mesh shirt = _shirt.sharedMesh;
            _mesh.Clear();
            _mesh.SetVertices(_points);
            _mesh.SetNormals(_normals);
            _mesh.SetUVs(0, _atlas);
            _mesh.SetUVs(1, _face);
            _mesh.SetColors(_colors);
            _mesh.boneWeights = _weights.ToArray();
            _mesh.bindposes = shirt.bindposes;
            _mesh.subMeshCount = _triangles.Count;
            for (int i = 0; i < _triangles.Count; i++) _mesh.SetTriangles(_triangles[i], i);

            _print.bones = _shirt.bones;
            _print.rootBone = _shirt.rootBone;
            _print.sharedMesh = _mesh;
            _print.sharedMaterials = _inks.ToArray();
            Bounds around = _shirt.localBounds;
            around.Expand(around.size.magnitude);
            _print.localBounds = around;
        }

        /// <summary>One line of print. A line that is wider than the back gets narrower letters, and smaller ones if need be.</summary>
        private void Lay(Line line, Cloth cloth)
        {
            line.Text.ForceMeshUpdate(true, true);
            TMP_TextInfo info = line.Text.textInfo;
            if (info == null || info.characterCount == 0) return;

            // The line as the game's font sets it
            float left = float.MaxValue, right = float.MinValue, foot = 0f, tall = 0f;
            for (int i = 0; i < info.characterCount; i++)
            {
                TMP_CharacterInfo letter = info.characterInfo[i];
                if (!letter.isVisible || letter.fontAsset == null) continue;
                left = Mathf.Min(left, letter.origin);
                right = Mathf.Max(right, letter.xAdvance);
                foot = letter.baseLine;
                tall = Mathf.Max(tall, letter.fontAsset.faceInfo.capLine * letter.scale);
            }
            if (right <= left || tall <= 0f) return;

            // The size it gets on the shirt
            float size = line.Tall / tall;
            float fits = Mathf.Min(1f, cloth.Room(line.Foot, line.Foot + line.Tall) * 2f * Fills / ((right - left) * size));
            float narrower = Mathf.Max(fits, Narrowest), smaller = fits / narrower;
            float up = size * smaller, across = up * narrower;
            var from = new Vector2((left + right) * 0.5f, foot);
            float bottom = line.Foot + line.Tall * (1f - smaller) * 0.5f;
            float sharper = up / Mathf.Abs(line.Text.transform.localScale.y);   // the font's shader wants to know the size of the letters

            for (int i = 0; i < info.characterCount; i++)
            {
                TMP_CharacterInfo letter = info.characterInfo[i];
                if (!letter.isVisible) continue;
                TMP_MeshInfo drawn = info.meshInfo[letter.materialReferenceIndex];
                int v = letter.vertexIndex;
                if (drawn.vertices == null || v + 3 >= drawn.vertices.Length || drawn.material == null) continue;

                // The corners of a letter come in the order bottom left, top left, top right, bottom right
                var corners = new Vector2[4];
                for (int k = 0; k < 4; k++) corners[k] = new Vector2((drawn.vertices[v + k].x - from.x) * across, bottom + (drawn.vertices[v + k].y - from.y) * up);
                int columns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(corners[3].x - corners[0].x) / Piece), 1, 24), rows = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(corners[1].y - corners[0].y) / Piece), 1, 24);

                int first = _points.Count;
                for (int row = 0; row <= rows; row++)
                {
                    float h = (float)row / rows;
                    for (int column = 0; column <= columns; column++)
                    {
                        float w = (float)column / columns;
                        Vector2 at = Vector2.Lerp(Vector2.Lerp(corners[0], corners[3], w), Vector2.Lerp(corners[1], corners[2], w), h);
                        cloth.At(at.x, at.y, OffTheCloth, out Vector3 point, out Vector3 normal, out BoneWeight weight);
                        _points.Add(point);
                        _normals.Add(normal);
                        _weights.Add(weight);
                        Vector4 atlas = Vector4.Lerp(Vector4.Lerp(drawn.uvs0[v], drawn.uvs0[v + 3], w), Vector4.Lerp(drawn.uvs0[v + 1], drawn.uvs0[v + 2], w), h);
                        atlas.w *= sharper;
                        _atlas.Add(atlas);
                        _face.Add(Vector2.Lerp(Vector2.Lerp(drawn.uvs2[v], drawn.uvs2[v + 3], w), Vector2.Lerp(drawn.uvs2[v + 1], drawn.uvs2[v + 2], w), h));
                        _colors.Add(Color32.Lerp(Color32.Lerp(drawn.colors32[v], drawn.colors32[v + 3], w), Color32.Lerp(drawn.colors32[v + 1], drawn.colors32[v + 2], w), h));
                    }
                }

                List<int> triangles = TrianglesOf(drawn.material);
                for (int row = 0; row < rows; row++)
                {
                    for (int column = 0; column < columns; column++)
                    {
                        int low = first + row * (columns + 1) + column, high = low + columns + 1;
                        triangles.Add(low); triangles.Add(high); triangles.Add(high + 1);
                        triangles.Add(high + 1); triangles.Add(low + 1); triangles.Add(low);
                    }
                }
            }
        }

        /// <summary>Letters the game's font lacks come from another font with a material of its own.</summary>
        private List<int> TrianglesOf(Material ink)
        {
            int index = _inks.IndexOf(ink);
            if (index < 0)
            {
                index = _inks.Count;
                _inks.Add(ink);
                _triangles.Add(new List<int>());
            }
            return _triangles[index];
        }

        // ------------------------------------------------------------------------------ the shirt

        /// <summary>
        /// The back of one shirt as a grid seen from behind, in the space of the chest bone (z points
        /// forward, so the back has the lowest z).
        /// </summary>
        private sealed class Cloth
        {
            private const float Cell = 0.01f;
            private const int Columns = 51, Rows = 49, Middle = 25;
            private const float Left = -0.25f, Bottom = -0.33f;
            private const float TurnsAway = 1.3f;   // the sides of the body start where the back runs forward this steeply
            private const float Armpit = 0f, BetweenSleeves = 0.12f;    // above the armpits, a moving sleeve covers the shirt from here on

            private static readonly Dictionary<Mesh, Cloth> Known = new Dictionary<Mesh, Cloth>();

            private readonly float[] _depth = new float[Columns * Rows];
            private readonly float[] _along = new float[Columns * Rows];     // the way over the cloth from the middle of the back
            private readonly int[] _triangle = new int[Columns * Rows];
            private readonly float[] _room = new float[Rows];                // how far to the side there is room for print

            private readonly Vector3[] _corners;
            private readonly int[] _triangles;
            private readonly BoneWeight[] _weights;
            private readonly Matrix4x4 _toMesh;

            public static Cloth Of(SkinnedMeshRenderer shirt, Transform chest)
            {
                Mesh mesh = shirt.sharedMesh;
                if (mesh == null) return null;
                if (Known.TryGetValue(mesh, out Cloth cloth)) return cloth;

                // Switching the mod off unloads its models
                foreach (Mesh gone in new List<Mesh>(Known.Keys)) if (gone == null) Known.Remove(gone);

                int bone = System.Array.IndexOf(shirt.bones, chest);
                if (bone >= 0 && mesh.isReadable && bone < mesh.bindposes.Length)
                {
                    cloth = new Cloth(mesh, mesh.bindposes[bone]);
                    if (cloth._room[Rows / 2] <= 0f) cloth = null;
                }
                Known[mesh] = cloth;
                return cloth;
            }

            private Cloth(Mesh mesh, Matrix4x4 toChest)
            {
                _toMesh = toChest.inverse;
                _triangles = mesh.triangles;
                _weights = mesh.boneWeights;
                _corners = mesh.vertices;
                for (int i = 0; i < _corners.Length; i++) _corners[i] = toChest.MultiplyPoint3x4(_corners[i]);
                for (int i = 0; i < _triangle.Length; i++) _triangle[i] = -1;

                for (int t = 0; t < _triangles.Length; t += 3) See(t);
                for (int row = 0; row < Rows; row++) Measure(row);
                FillEmptyRows();
            }

            /// <summary>Marks what is seen of one triangle from behind.</summary>
            private void See(int t)
            {
                Vector3 a = _corners[_triangles[t]], b = _corners[_triangles[t + 1]], c = _corners[_triangles[t + 2]];
                int from = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - Left) / Cell)), to = Mathf.Min(Columns - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - Left) / Cell));
                int low = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - Bottom) / Cell)), high = Mathf.Min(Rows - 1, Mathf.FloorToInt((Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - Bottom) / Cell));
                for (int row = low; row <= high; row++)
                {
                    for (int column = from; column <= to; column++)
                    {
                        Vector3 part;
                        if (!Parts(a, b, c, Left + column * Cell, Bottom + row * Cell, out part) || part.x < -0.001f || part.y < -0.001f || part.z < -0.001f) continue;
                        float z = a.z * part.x + b.z * part.y + c.z * part.z;
                        int cell = row * Columns + column;
                        if (_triangle[cell] >= 0 && _depth[cell] <= z) continue;
                        _depth[cell] = z;
                        _triangle[cell] = t;
                    }
                }
            }

            /// <summary>How much of each corner there is in a point of the triangle, seen from behind.</summary>
            private static bool Parts(Vector3 a, Vector3 b, Vector3 c, float x, float y, out Vector3 part)
            {
                float whole = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                part = Vector3.zero;
                if (Mathf.Abs(whole) < 1e-9f) return false;
                part.x = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / whole;
                part.y = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / whole;
                part.z = 1f - part.x - part.y;
                return true;
            }

            /// <summary>Walks from the middle of the back to both sides. Beyond the cloth its edge simply goes on.</summary>
            private void Measure(int row)
            {
                int start = row * Columns + Middle;
                if (_triangle[start] < 0) return;

                float room = float.MaxValue, widest = Bottom + row * Cell > Armpit ? BetweenSleeves : float.MaxValue;
                for (int side = -1; side <= 1; side += 2)
                {
                    float reach = -1f;
                    for (int i = 1; i <= Middle; i++)
                    {
                        int cell = start + side * i, before = cell - side;
                        bool ends = _triangle[cell] < 0;
                        if (ends)
                        {
                            _triangle[cell] = _triangle[before];
                            _depth[cell] = _depth[before];
                        }
                        float forward = _depth[cell] - _depth[before];
                        if (reach < 0f && (ends || forward > Cell * TurnsAway || i * Cell > widest + 0.001f)) reach = Mathf.Abs(_along[before]);
                        _along[cell] = _along[before] + side * Mathf.Sqrt(Cell * Cell + forward * forward);
                    }
                    room = Mathf.Min(room, reach < 0f ? Mathf.Abs(_along[start + side * Middle]) : reach);
                }
                _room[row] = room;
            }

            private void FillEmptyRows()
            {
                int first = 0, last = Rows - 1;
                while (first < Rows - 1 && _room[first] <= 0f) first++;
                while (last > 0 && _room[last] <= 0f) last--;
                for (int row = 0; row < Rows; row++)
                {
                    int from = Mathf.Clamp(row, first, Mathf.Max(first, last));
                    if (from == row) continue;
                    System.Array.Copy(_depth, from * Columns, _depth, row * Columns, Columns);
                    System.Array.Copy(_along, from * Columns, _along, row * Columns, Columns);
                    System.Array.Copy(_triangle, from * Columns, _triangle, row * Columns, Columns);
                    _room[row] = _room[from];
                }
            }

            /// <summary>How far from the middle a line of print between two heights may reach.</summary>
            public float Room(float bottom, float top)
            {
                int low = Mathf.Clamp(Mathf.FloorToInt((bottom - Bottom) / Cell), 0, Rows - 1), high = Mathf.Clamp(Mathf.CeilToInt((top - Bottom) / Cell), 0, Rows - 1);
                float room = _room[low];
                for (int row = low + 1; row <= high; row++) room = Mathf.Min(room, _room[row]);
                return room;
            }

            /// <summary>The place on the cloth this far from the middle of the back, measured over the cloth, and this high.</summary>
            public void At(float along, float y, float above, out Vector3 point, out Vector3 normal, out BoneWeight weight)
            {
                float up = Mathf.Clamp((y - Bottom) / Cell, 0f, Rows - 1.001f);
                int row = (int)up;
                float x = Mathf.Lerp(Across(row, along), Across(row + 1, along), up - row);

                float slopeX = (Depth(x + Cell, y) - Depth(x - Cell, y)) / (2f * Cell), slopeY = (Depth(x, y + Cell) - Depth(x, y - Cell)) / (2f * Cell);
                normal = new Vector3(slopeX, slopeY, -1f).normalized;
                point = _toMesh.MultiplyPoint3x4(new Vector3(x, y, Depth(x, y)) + normal * above);
                normal = _toMesh.MultiplyVector(normal).normalized;
                weight = WeightAt(x, y);
            }

            private float Across(int row, float along)
            {
                int side = along < 0f ? -1 : 1, cell = row * Columns + Middle;
                for (int i = 1; i <= Middle; i++)
                {
                    float before = _along[cell + side * (i - 1)], here = _along[cell + side * i];
                    if (Mathf.Abs(here) < Mathf.Abs(along) && i < Middle) continue;
                    return side * (i - 1 + Mathf.InverseLerp(before, here, along)) * Cell;
                }
                return 0f;
            }

            private float Depth(float x, float y)
            {
                float across = Mathf.Clamp((x - Left) / Cell, 0f, Columns - 1.001f), up = Mathf.Clamp((y - Bottom) / Cell, 0f, Rows - 1.001f);
                int column = (int)across, row = (int)up, cell = row * Columns + column;
                float w = across - column;
                return Mathf.Lerp(Mathf.Lerp(_depth[cell], _depth[cell + 1], w), Mathf.Lerp(_depth[cell + Columns], _depth[cell + Columns + 1], w), up - row);
            }

            // A corner has up to four bones, so a point between three corners has up to twelve
            private static readonly int[] Bones = new int[12];
            private static readonly float[] Shares = new float[12];
            private static int _count;

            private BoneWeight WeightAt(float x, float y)
            {
                int column = Mathf.Clamp(Mathf.RoundToInt((x - Left) / Cell), 0, Columns - 1), row = Mathf.Clamp(Mathf.RoundToInt((y - Bottom) / Cell), 0, Rows - 1);
                int t = Mathf.Max(0, _triangle[row * Columns + column]);
                int a = _triangles[t], b = _triangles[t + 1], c = _triangles[t + 2];
                Vector3 part;
                if (!Parts(_corners[a], _corners[b], _corners[c], x, y, out part)) part = new Vector3(1f, 0f, 0f);
                part = new Vector3(Mathf.Clamp01(part.x), Mathf.Clamp01(part.y), Mathf.Clamp01(part.z));

                _count = 0;
                Share(_weights[a], part.x);
                Share(_weights[b], part.y);
                Share(_weights[c], part.z);

                // The four bones with the most say
                float total = 0f;
                for (int i = 0; i < 4 && i < _count; i++)
                {
                    int most = i;
                    for (int j = i + 1; j < _count; j++) if (Shares[j] > Shares[most]) most = j;
                    int bone = Bones[i]; Bones[i] = Bones[most]; Bones[most] = bone;
                    float share = Shares[i]; Shares[i] = Shares[most]; Shares[most] = share;
                    total += Shares[i];
                }
                for (int i = _count; i < 4; i++) { Bones[i] = 0; Shares[i] = 0f; }
                if (total <= 0f) { Shares[0] = total = 1f; }

                return new BoneWeight
                {
                    boneIndex0 = Bones[0], weight0 = Shares[0] / total,
                    boneIndex1 = Bones[1], weight1 = Shares[1] / total,
                    boneIndex2 = Bones[2], weight2 = Shares[2] / total,
                    boneIndex3 = Bones[3], weight3 = Shares[3] / total
                };
            }

            private static void Share(BoneWeight corner, float part)
            {
                Share(corner.boneIndex0, corner.weight0 * part);
                Share(corner.boneIndex1, corner.weight1 * part);
                Share(corner.boneIndex2, corner.weight2 * part);
                Share(corner.boneIndex3, corner.weight3 * part);
            }

            private static void Share(int bone, float share)
            {
                if (share <= 0f) return;
                for (int i = 0; i < _count; i++)
                {
                    if (Bones[i] != bone) continue;
                    Shares[i] += share;
                    return;
                }
                Bones[_count] = bone;
                Shares[_count++] = share;
            }
        }
    }
}
