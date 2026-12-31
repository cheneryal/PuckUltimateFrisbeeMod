using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // LEAVES, CHIPS, DROPS AND SMOKE
    // =========================================================================
    // What a disc knocks loose on the park courses, and the sounds that go with it. The server says what was
    // hit and how hard; everything here only happens on this client. All pieces share one mesh that is
    // rewritten while something is in the air, and is switched off otherwise.
    // =========================================================================
    public sealed class UltimateParkEffects : MonoBehaviour
    {
        private enum Shape : byte { Leaf, Chip, Drop, Ring, Puff }

        private struct Bit
        {
            public Shape Shape;
            public Vector3 Pos, Vel, Axis;
            public float Angle, Turn;       // degrees, degrees per second
            public float Size, Grow;        // metres, and how many times larger it gets
            public float Age, Life;
            public float Drag, Fall;
            public float Floor;             // it lies down here
            public Vector2 Uv;
        }

        private struct Corner
        {
            public Vector3 P, N;
            public Vector2 U;
        }

        private struct Boom
        {
            public float At;
            public Vector3 Pos;
        }

        private const int Most = 260;
        private const int MostCorners = 9000;
        private const float SeenWithin = 150f;
        private const float SpeedOfSound = 343f;

        private static UltimateParkEffects _instance;

        private readonly List<Bit> _bits = new List<Bit>(Most);
        private readonly List<Boom> _booms = new List<Boom>(4);
        private readonly Corner[] _corners = new Corner[MostCorners];
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private GameObject _flash;
        private float _flashUntil;
        private float _nextBirdAt;

        // ---------------------------------------------------------------------
        // FROM THE SERVER
        // ---------------------------------------------------------------------
        /// <summary>direction: away from what was hit, or for the chains and the gun the way it goes.</summary>
        public static void Play(ParkEventKind kind, Vector3 at, Vector3 direction, float strength)
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            float far = (cam.transform.position - at).magnitude;

            Sound(kind, at, strength, far);
            if (kind == ParkEventKind.Chains)
            {
                UltimateBasketView basket = UltimateBasketView.Nearest(at, 2.5f);
                if (basket != null) basket.Hit(direction, strength);
                return;
            }

            UltimateParkEffects fx = Ensure();
            if (fx == null) return;
            if (kind == ParkEventKind.Gun)
            {
                fx._booms.Add(new Boom { At = Time.time + far / SpeedOfSound, Pos = at });
                fx.Shot(at, direction.normalized);
                return;
            }
            if (far > SeenWithin) return;
            switch (kind)
            {
                case ParkEventKind.Ground: fx.Turf(at, direction, strength); break;
                case ParkEventKind.Wood: fx.Chips(at, direction, strength, new Color(0.45f, 0.31f, 0.21f), 5); break;
                case ParkEventKind.Stone: fx.Chips(at, direction, strength, new Color(0.60f, 0.60f, 0.59f), 4); break;
                case ParkEventKind.Leaves: fx.Foliage(at, direction, strength); break;
                case ParkEventKind.Skip: fx.Splash(at, direction, strength, 0.45f); break;
                case ParkEventKind.Water: fx.Splash(at, direction, strength, 1f); break;
            }
        }

        private static void Sound(ParkEventKind kind, Vector3 at, float strength, float far)
        {
            float s;
            switch (kind)
            {
                case ParkEventKind.Ground:
                    s = Mathf.Clamp01(strength / 9f);
                    Near(UltimateSoundType.GroundHit, at, 0.22f + 0.45f * s, 1.05f - 0.10f * s, 45f, far);
                    break;
                case ParkEventKind.Wood:
                    s = Mathf.Clamp01(strength / 18f);
                    Near(UltimateSoundType.TrunkHit, at, 0.35f + 0.65f * s, 1.10f - 0.16f * s, 120f, far);
                    break;
                case ParkEventKind.Stone:
                    s = Mathf.Clamp01(strength / 18f);
                    Near(UltimateSoundType.StoneHit, at, 0.35f + 0.60f * s, 1.10f - 0.15f * s, 110f, far);
                    break;
                case ParkEventKind.Metal:
                    s = Mathf.Clamp01(strength / 18f);
                    Near(UltimateSoundType.MetalHit, at, 0.35f + 0.60f * s, 1.05f - 0.10f * s, 120f, far);
                    break;
                case ParkEventKind.Leaves:
                    s = Mathf.Clamp01(strength / 20f);
                    Near(UltimateSoundType.Leaves, at, 0.20f + 0.45f * s, 0.95f + 0.15f * s, 75f, far);
                    break;
                case ParkEventKind.Skip:
                    Near(UltimateSoundType.Splash, at, 0.45f, 1.55f, 90f, far);
                    break;
                case ParkEventKind.Water:
                    s = Mathf.Clamp01(strength / 16f);
                    Near(UltimateSoundType.Splash, at, 0.55f + 0.45f * s, 1.12f - 0.14f * s, 130f, far);
                    break;
                case ParkEventKind.Chains:
                    s = Mathf.Clamp01(strength / 20f);
                    Near(UltimateSoundType.Chains, at, 0.60f + 0.40f * s, 1.04f - 0.06f * s, 170f, far);
                    break;
            }
        }

        /// <summary>The game's sounds are never quite silent far away, so what is out of range is not started.</summary>
        private static void Near(UltimateSoundType type, Vector3 at, float volume, float pitch, float range, float far)
        {
            if (far < range) UltimateAudioManager.PlayLocal3DSound(type, at, volume, pitch, range);
        }

        internal static UltimateParkEffects Ensure()
        {
            if (_instance != null) return _instance;
            if (!UltimatePark.Exists || !ParkMaterials.Ensure()) return null;
            var go = new GameObject("UltimatePark_Effects");
            go.transform.SetParent(UltimatePark.Root, false);
            _instance = go.AddComponent<UltimateParkEffects>();
            return _instance;
        }

        private void Awake()
        {
            _mesh = new Mesh { name = "UltimatePark_Effects" };
            _mesh.MarkDynamic();
            _mesh.SetVertexBufferParams(MostCorners,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            var order = new ushort[MostCorners];
            for (int i = 0; i < order.Length; i++) order[i] = (ushort)i;
            _mesh.SetIndexBufferParams(MostCorners, IndexFormat.UInt16);
            _mesh.SetIndexBufferData(order, 0, 0, MostCorners, Quiet);
            _mesh.subMeshCount = 1;

            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = ParkMaterials.Solid;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.enabled = false;
            _nextBirdAt = Time.time + 5f;
        }

        private void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
            if (_instance == this) _instance = null;
        }

        // ---------------------------------------------------------------------
        // WHAT FLIES OFF
        // ---------------------------------------------------------------------
        private void Add(Bit b)
        {
            if (_bits.Count >= Most) _bits.RemoveAt(0);
            if (b.Axis == Vector3.zero) b.Axis = Random.onUnitSphere;
            b.Angle = Random.Range(0f, 360f);
            _bits.Add(b);
        }

        private static Vector2 Tint(Color c, float spread)
        {
            return ParkMesh.Uv(ParkMesh.Shade(c, Random.Range(1f - spread, 1f + spread)));
        }

        private void Turf(Vector3 at, Vector3 normal, float speed)
        {
            Color color;
            int count;
            float size = 0.030f;
            switch (ParkGround.ZoneAt(at.x, at.z))
            {
                case ParkGround.Sand: color = new Color(0.82f, 0.72f, 0.53f); count = 16; size = 0.022f; break;
                case ParkGround.Gravel: color = new Color(0.58f, 0.56f, 0.53f); count = 7; size = 0.020f; break;
                case ParkGround.Paved: return;
                case ParkGround.Path: color = new Color(0.55f, 0.42f, 0.27f); count = 9; size = 0.020f; break;
                case ParkGround.Forest: color = new Color(0.36f, 0.27f, 0.16f); count = 8; break;
                case ParkGround.Green: color = new Color(0.34f, 0.62f, 0.22f); count = 6; size = 0.024f; break;
                default: color = new Color(0.27f, 0.54f, 0.17f); count = 8; break;
            }
            float s = Mathf.Clamp01(speed / 9f);
            count = Mathf.CeilToInt(count * (0.4f + 0.6f * s));
            for (int i = 0; i < count; i++)
            {
                Add(new Bit
                {
                    Shape = Shape.Chip,
                    Pos = at,
                    Vel = normal * Random.Range(0.8f, 2.6f) * (0.5f + s) + Random.insideUnitSphere * (0.5f + 1.3f * s),
                    Turn = Random.Range(-700f, 700f),
                    Size = size * Random.Range(0.6f, 1.4f),
                    Grow = 1f,
                    Life = Random.Range(0.6f, 1.3f),
                    Drag = 0.9f,
                    Fall = 9.81f,
                    Floor = at.y,
                    Uv = Tint(color, 0.18f)
                });
            }
        }

        private void Chips(Vector3 at, Vector3 normal, float speed, Color color, int least)
        {
            float s = Mathf.Clamp01(speed / 18f);
            int count = least + Mathf.RoundToInt(8f * s);
            float floor = UltimatePark.FloorUnder(at);
            for (int i = 0; i < count; i++)
            {
                Add(new Bit
                {
                    Shape = Shape.Chip,
                    Pos = at + Random.insideUnitSphere * 0.05f,
                    Vel = normal * Random.Range(0.8f, 3.4f) * (0.5f + s) + Random.insideUnitSphere * (0.8f + 1.2f * s),
                    Turn = Random.Range(-900f, 900f),
                    Size = Random.Range(0.014f, 0.036f),
                    Grow = 1f,
                    Life = Random.Range(1.0f, 2.2f),
                    Drag = 0.8f,
                    Fall = 9.81f,
                    Floor = floor,
                    Uv = Tint(color, 0.25f)
                });
            }
        }

        private void Foliage(Vector3 at, Vector3 back, float speed)
        {
            // Leaves of the tree it went into
            UltimateParkLayout.TreesNear(at.x, at.z, out int[] list, out int from, out int to);
            int kind = ParkPlants.Cedar, variant = 0;
            float best = float.MaxValue;
            for (int i = from; i < to; i++)
            {
                ParkTree t = UltimateParkLayout.Trees[list[i]];
                float dx = t.Pos.x - at.x, dz = t.Pos.z - at.z, d = (dx * dx + dz * dz) / (t.CrownRadius * t.CrownRadius);
                if (d >= best) continue;
                best = d;
                kind = t.Kind;
                variant = t.Variant;
            }
            bool broad = kind == ParkPlants.Maple || kind == ParkPlants.Birch;
            Color color = ParkPlants.LeafColor(kind, variant);
            float floor = UltimatePark.FloorUnder(at);
            int count = 5 + Mathf.RoundToInt(9f * Mathf.Clamp01(speed / 22f));
            for (int i = 0; i < count; i++)
            {
                Add(new Bit
                {
                    Shape = Shape.Leaf,
                    Pos = at + Random.insideUnitSphere * 0.35f,
                    Vel = -back * speed * Random.Range(0.02f, 0.16f) + Random.insideUnitSphere * 1.3f,
                    Turn = Random.Range(-420f, 420f),
                    Size = kind == ParkPlants.Maple ? Random.Range(0.07f, 0.12f) : broad ? Random.Range(0.035f, 0.06f) : Random.Range(0.045f, 0.085f),
                    Grow = 1f,
                    Life = Random.Range(2.4f, 5.0f),
                    Drag = 2.6f,
                    Fall = broad ? 2.6f : 4.2f,
                    Floor = floor,
                    Uv = Tint(color, 0.22f)
                });
            }
        }

        private void Splash(Vector3 at, Vector3 direction, float speed, float much)
        {
            float s = (0.45f + 0.55f * Mathf.Clamp01(speed / 16f)) * much;
            Color water = new Color(0.80f, 0.91f, 0.95f);
            int drops = Mathf.RoundToInt(34f * s);
            for (int i = 0; i < drops; i++)
            {
                float a = Random.Range(0f, Mathf.PI * 2f), rush = Random.Range(0.3f, 1f);
                Add(new Bit
                {
                    Shape = Shape.Drop,
                    Pos = at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.16f,
                    Vel = new Vector3(Mathf.Cos(a) * 1.7f * rush, Random.Range(1.6f, 5.2f), Mathf.Sin(a) * 1.7f * rush) * (0.55f + 0.6f * s),
                    Turn = Random.Range(-300f, 300f),
                    Size = Random.Range(0.020f, 0.052f),
                    Grow = 0.6f,
                    Life = 2.5f,
                    Drag = 0.25f,
                    Fall = 9.81f,
                    Floor = at.y - 0.08f,
                    Uv = Tint(water, 0.08f)
                });
            }
            int rings = much > 0.6f ? 3 : 1;
            for (int i = 0; i < rings; i++)
            {
                Add(new Bit
                {
                    Shape = Shape.Ring,
                    Pos = new Vector3(at.x, at.y + 0.055f, at.z),
                    Axis = Vector3.up,
                    Size = (1.1f + 0.9f * i) * (0.6f + 0.6f * s),
                    Grow = 1f,
                    Age = -0.22f * i,
                    Life = 1.5f + 0.35f * i,
                    Floor = -100f,
                    Uv = ParkMesh.Uv(new Color(0.62f, 0.80f, 0.86f))
                });
            }
        }

        // ---------------------------------------------------------------------
        // THE GUN
        // ---------------------------------------------------------------------
        private void Shot(Vector3 muzzle, Vector3 way)
        {
            if (_flash == null)
            {
                var burst = new ParkMesh();
                burst.Blob(new Vector3(0f, 0f, 0.45f), new Vector3(0.38f, 0.38f, 0.85f), true, 0.30f, 5, new Color(1f, 0.93f, 0.62f), new Color(1f, 0.62f, 0.18f));
                Mesh shape = ParkPack.From(burst).Upload("UltimatePark_GunFlash");
                _flash = new GameObject("UltimatePark_GunFlash");
                _flash.transform.SetParent(transform, false);
                _flash.AddComponent<UltimateParkMeshOwner>().Mesh = shape;
                _flash.AddComponent<MeshFilter>().sharedMesh = shape;
                MeshRenderer r = _flash.AddComponent<MeshRenderer>();
                r.sharedMaterial = ParkMaterials.Glow;
                r.shadowCastingMode = ShadowCastingMode.Off;
                Light glow = _flash.AddComponent<Light>();
                glow.type = LightType.Point;
                glow.color = new Color(1f, 0.78f, 0.42f);
                glow.range = 22f;
                glow.intensity = 9f;
            }
            _flash.transform.position = muzzle;
            _flash.transform.rotation = Quaternion.LookRotation(way, Vector3.up);
            _flash.SetActive(true);
            _flashUntil = Time.time + 0.09f;

            for (int i = 0; i < 30; i++)
            {
                float reach = Random.Range(0f, 1f);
                Add(new Bit
                {
                    Shape = Shape.Puff,
                    Pos = muzzle + way * reach * 0.6f + Random.insideUnitSphere * 0.15f,
                    Vel = way * Mathf.Lerp(3f, 19f, reach) + Random.insideUnitSphere * 1.6f,
                    Turn = Random.Range(-40f, 40f),
                    Size = Random.Range(0.45f, 0.95f) * (0.7f + 0.5f * reach),
                    Grow = 1.9f,
                    Age = -reach * 0.05f,
                    Life = Random.Range(2.6f, 5.2f),
                    Drag = 2.7f,
                    Fall = -0.28f,
                    Floor = -100f,
                    Uv = ParkMesh.Uv(ParkMesh.Shade(new Color(0.93f, 0.92f, 0.90f), Random.Range(0.80f, 1.04f)))
                });
            }
        }

        // ---------------------------------------------------------------------
        // EVERY FRAME
        // ---------------------------------------------------------------------
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        private void LateUpdate()
        {
            float now = Time.time;
            if (_flash != null && _flash.activeSelf && now > _flashUntil) _flash.SetActive(false);
            for (int i = _booms.Count - 1; i >= 0; i--)
            {
                if (now < _booms[i].At) continue;
                UltimateAudioManager.PlayLocal3DSound(UltimateSoundType.Gun, _booms[i].Pos, 1f, 1f, 900f);
                _booms.RemoveAt(i);
            }
            Birds(now);

            if (_bits.Count == 0)
            {
                if (_renderer.enabled) _renderer.enabled = false;
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector3 wind = UltimateWindManager.CurrentWindVelocity;
            Bounds around = new Bounds(_bits[0].Pos, Vector3.one);
            int k = 0;
            for (int i = _bits.Count - 1; i >= 0; i--)
            {
                Bit b = _bits[i];
                b.Age += dt;
                if (b.Age > b.Life)
                {
                    _bits.RemoveAt(i);
                    continue;
                }
                if (b.Age > 0f && Move(ref b, dt, wind))
                {
                    _bits.RemoveAt(i);
                    continue;
                }
                _bits[i] = b;
                if (b.Age <= 0f) continue;
                around.Encapsulate(new Bounds(b.Pos, Vector3.one * (b.Size * b.Grow * 2f + 0.5f)));
                if (k + 60 <= MostCorners) Draw(b, ref k);
            }
            _renderer.enabled = k > 0;
            if (k == 0) return;
            _mesh.SetVertexBufferData(_corners, 0, 0, k, 0, Quiet);
            _mesh.SetSubMesh(0, new SubMeshDescriptor(0, k), Quiet);
            _mesh.bounds = around;
        }

        /// <summary>True when the piece is done.</summary>
        private static bool Move(ref Bit b, float dt, Vector3 wind)
        {
            if (b.Shape == Shape.Ring) return false;
            Vector3 air = b.Shape == Shape.Leaf || b.Shape == Shape.Puff ? wind * 0.6f : Vector3.zero;
            b.Vel += (air - b.Vel) * Mathf.Min(1f, b.Drag * dt);
            b.Vel.y -= b.Fall * dt;
            b.Pos += b.Vel * dt;
            b.Angle += b.Turn * dt;
            if (b.Pos.y > b.Floor) return false;
            if (b.Shape == Shape.Drop) return true;
            // It stays where it landed until its time is over
            b.Pos.y = b.Floor + 0.012f;
            b.Vel = Vector3.zero;
            b.Turn = 0f;
            b.Fall = 0f;
            b.Drag = 0f;
            b.Floor = -1000f;
            if (b.Shape == Shape.Leaf)
            {
                b.Axis = Vector3.up;
                if (b.Life > b.Age + 1.6f) b.Life = b.Age + 1.6f;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // SHAPES
        // ---------------------------------------------------------------------
        private void Face(ref int k, Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector2 uv)
        {
            _corners[k++] = new Corner { P = a, N = n, U = uv };
            _corners[k++] = new Corner { P = b, N = n, U = uv };
            _corners[k++] = new Corner { P = c, N = n, U = uv };
        }

        private static readonly Vector3[] Tetra = { new Vector3(1f, 1f, 1f), new Vector3(1f, -1f, -1f), new Vector3(-1f, 1f, -1f), new Vector3(-1f, -1f, 1f) };
        private static readonly int[] TetraFaces = { 0, 1, 2, 0, 3, 1, 0, 2, 3, 1, 3, 2 };

        private void Draw(Bit b, ref int k)
        {
            float t = b.Age / b.Life;
            float leaving = Mathf.Clamp01((1f - t) * 5f);
            Quaternion q = Quaternion.AngleAxis(b.Angle, b.Axis);
            switch (b.Shape)
            {
                case Shape.Leaf:
                {
                    // Two halves folded along the middle, seen from both sides
                    float s = b.Size * leaving;
                    Vector3 tip = b.Pos + q * new Vector3(0f, 0f, s), root = b.Pos - q * new Vector3(0f, 0f, s);
                    Vector3 left = b.Pos + q * new Vector3(-s * 0.55f, s * 0.22f, 0f), right = b.Pos + q * new Vector3(s * 0.55f, s * 0.22f, 0f), up = q * Vector3.up;
                    if (up.y < 0f) up = -up;
                    Face(ref k, root, left, tip, up, b.Uv);
                    Face(ref k, root, tip, left, up, b.Uv);
                    Face(ref k, root, tip, right, up, b.Uv);
                    Face(ref k, root, right, tip, up, b.Uv);
                    break;
                }
                case Shape.Chip:
                case Shape.Drop:
                {
                    float s = b.Size * leaving;
                    // Drops stretch along their way
                    Vector3 pull = b.Shape == Shape.Drop ? b.Vel * 0.016f : Vector3.zero;
                    for (int f = 0; f < 12; f += 3)
                    {
                        Vector3 p0 = q * (Tetra[TetraFaces[f]] * s), p1 = q * (Tetra[TetraFaces[f + 1]] * s), p2 = q * (Tetra[TetraFaces[f + 2]] * s);
                        p0 += pull * (Vector3.Dot(p0, pull) > 0f ? 1f : -1f);
                        p1 += pull * (Vector3.Dot(p1, pull) > 0f ? 1f : -1f);
                        p2 += pull * (Vector3.Dot(p2, pull) > 0f ? 1f : -1f);
                        Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                        Face(ref k, b.Pos + p0, b.Pos + p1, b.Pos + p2, n, b.Uv);
                    }
                    break;
                }
                case Shape.Ring:
                {
                    // Runs outwards and gets thinner until it is gone
                    float open = 1f - (1f - t) * (1f - t), r1 = b.Size * (0.15f + 0.85f * open), r0 = r1 - 0.09f * (1f - t) * Mathf.Min(1f, t * 8f);
                    const int parts = 16;
                    for (int i = 0; i < parts; i++)
                    {
                        float a0 = i * Mathf.PI * 2f / parts, a1 = (i + 1) * Mathf.PI * 2f / parts;
                        Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                        Face(ref k, b.Pos + d0 * r0, b.Pos + d1 * r1, b.Pos + d0 * r1, Vector3.up, b.Uv);
                        Face(ref k, b.Pos + d0 * r0, b.Pos + d1 * r0, b.Pos + d1 * r1, Vector3.up, b.Uv);
                    }
                    break;
                }
                case Shape.Puff:
                {
                    float grow = 1f - (1f - t) * (1f - t), fade = t < 0.45f ? 1f : 1f - (t - 0.45f) / 0.55f;
                    float s = b.Size * Mathf.Lerp(0.35f, b.Grow, grow) * Mathf.Sqrt(Mathf.Clamp01(fade));
                    ParkMesh.Ball(out Vector3[] v, out int[] faces);
                    for (int f = 0; f < faces.Length; f += 3)
                    {
                        Vector3 p0 = q * v[faces[f]], p1 = q * v[faces[f + 1]], p2 = q * v[faces[f + 2]];
                        Face(ref k, b.Pos + p0 * s, b.Pos + p1 * s, b.Pos + p2 * s, (p0 + p1 + p2).normalized, b.Uv);
                    }
                    break;
                }
            }
        }

        // ---------------------------------------------------------------------
        // BIRDS
        // ---------------------------------------------------------------------
        /// <summary>Now and then a bird sings in one of the trees nearby, but not during matches on the field.</summary>
        private void Birds(float now)
        {
            if (now < _nextBirdAt) return;
            _nextBirdAt = now + Random.Range(3.5f, 11f);
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            if (UltimateParkTerrain.StadiumDistance(eye.x, eye.z) < 12f || !UltimateParkTerrain.InPlayArea(eye.x, eye.z)) return;

            float a = Random.Range(0f, Mathf.PI * 2f), r = Random.Range(8f, 34f);
            UltimateParkLayout.TreesNear(eye.x + Mathf.Cos(a) * r, eye.z + Mathf.Sin(a) * r, out int[] list, out int from, out int to);
            if (from == to) return;
            ParkTree tree = UltimateParkLayout.Trees[list[Random.Range(from, to)]];
            UltimateAudioManager.PlayLocal3DSound(UltimateSoundType.Bird, tree.Pos + Vector3.up * tree.Height * 0.7f, Random.Range(0.10f, 0.26f), Random.Range(0.9f, 1.15f), 70f);
        }
    }
}
