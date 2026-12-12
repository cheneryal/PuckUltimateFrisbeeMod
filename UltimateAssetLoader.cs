using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // CUSTOM 3D ASSETBUNDLE LOADER
    // =========================================================================
    public static class UltimateAssetLoader
    {
        private static AssetBundle _bundle;
        public static GameObject CustomArmHandPrefab;
        public static GameObject CustomFrisbeePrefab;
        public static GameObject CustomGrassFieldPrefab;
        public static GameObject CustomPlayerPrefab;

        public static void LoadAssets(string folderPath)
        {
            try
            {
                if (string.IsNullOrEmpty(folderPath)) return;
                string bundlePath = Path.Combine(folderPath, "ultimate_assets.bundle");
                if (!File.Exists(bundlePath))
                {
                    UltimateFrisbeePlugin.ModLogger.Info("No ultimate_assets.bundle found at: " + bundlePath);
                    return;
                }

                // If bundle was already loaded in memory, reuse or unload first
                foreach (var loadedBundle in AssetBundle.GetAllLoadedAssetBundles())
                {
                    if (loadedBundle != null && loadedBundle.name.Contains("ultimate"))
                    {
                        _bundle = loadedBundle;
                        break;
                    }
                }

                if (_bundle == null)
                {
                    _bundle = AssetBundle.LoadFromFile(bundlePath);
                }

                if (_bundle == null) return;

                CustomArmHandPrefab = _bundle.LoadAsset<GameObject>("ArmHandPrefab");
                CustomFrisbeePrefab = _bundle.LoadAsset<GameObject>("FrisbeeDiscPrefab");
                CustomGrassFieldPrefab = _bundle.LoadAsset<GameObject>("GrassFieldPrefab");
                CustomPlayerPrefab = _bundle.LoadAsset<GameObject>("UltimatePlayerPrefab")
                  ?? _bundle.LoadAsset<GameObject>("Character")
                  ?? _bundle.LoadAsset<GameObject>("skater");

                TrackBundleAssets();

                UltimateFrisbeePlugin.ModLogger.Info(
                    $"AssetBundle Loaded: Arm={CustomArmHandPrefab != null}, Disc={CustomFrisbeePrefab != null}, " +
                    $"Grass={CustomGrassFieldPrefab != null}, Player={CustomPlayerPrefab != null}");
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"Failed loading ultimate_assets.bundle: {ex}");
            }
        }

        private static readonly HashSet<Shader> _bundleShaders = new HashSet<Shader>();
        private static readonly HashSet<Material> _bundleMaterials = new HashSet<Material>();
        private static Material _cachedTemplateMaterial;
        private static Texture2D _cachedProceduralTurfTex;
        private static Color _cachedTurfBaseGreen;
        private static Color _cachedTurfTipGreen;
        private static float _cachedTurfStripeContrast;

        private static void TrackBundleAssets()
        {
            _bundleShaders.Clear();
            _bundleMaterials.Clear();

            if (_bundle != null)
            {
                try
                {
                    foreach (Shader sh in _bundle.LoadAllAssets<Shader>())
                    {
                        if (sh != null) _bundleShaders.Add(sh);
                    }
                    foreach (Material mat in _bundle.LoadAllAssets<Material>())
                    {
                        if (mat != null)
                        {
                            _bundleMaterials.Add(mat);
                            if (mat.shader != null) _bundleShaders.Add(mat.shader);
                        }
                    }
                }
                catch (Exception ex)
                {
                    UltimateFrisbeePlugin.ModLogger.Warning($"Could not enumerate bundle shaders/materials: {ex.Message}");
                }
            }

            GameObject[] prefabs = { CustomArmHandPrefab, CustomFrisbeePrefab, CustomGrassFieldPrefab, CustomPlayerPrefab };
            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null) continue;
                foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    Material[] sharedMats = r.sharedMaterials;
                    if (sharedMats == null) continue;
                    foreach (Material m in sharedMats)
                    {
                        if (m == null) continue;
                        _bundleMaterials.Add(m);
                        if (m.shader != null) _bundleShaders.Add(m.shader);
                    }
                }
            }

            if (_cachedTemplateMaterial != null &&
                (_cachedTemplateMaterial.shader == null || _bundleShaders.Contains(_cachedTemplateMaterial.shader)))
            {
                _cachedTemplateMaterial = null;
            }
        }

        private static bool IsModOwnedTransform(Transform t)
        {
            while (t != null)
            {
                string n = t.name;
                if (!string.IsNullOrEmpty(n) &&
                    (n.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("GrassTurf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("CustomGrass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("CornerWindsock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("FrisbeeDisc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     n.IndexOf("ArmHand", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
                t = t.parent;
            }
            return false;
        }

        private static int ScoreNativeTemplateCandidate(Material candidate)
        {
            if (candidate == null || candidate.shader == null) return -1;
            Shader sh = candidate.shader;
            if (!sh.isSupported) return -1;
            if (_bundleMaterials.Contains(candidate) || _bundleShaders.Contains(sh)) return -1;

            string shName = sh.name ?? string.Empty;
            if (shName == "Hidden/InternalErrorShader") return -1;
            if (shName.IndexOf("Particles", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("Sprite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.Contains("UI") ||
                shName.IndexOf("Decal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("TextMeshPro", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("TMP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("Skybox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return -1;
            }

            bool isLitLike = shName == "Universal Render Pipeline/Lit" ||
                             shName == "Universal Render Pipeline/Simple Lit" ||
                             shName == "Standard" ||
                             shName.IndexOf("Lit", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isLitLike) return -1;

            bool isTransparent = (candidate.HasProperty("_Surface") && candidate.GetFloat("_Surface") >= 0.5f) ||
                                 candidate.renderQueue >= 2500;
            bool isAlphaClipped = candidate.HasProperty("_AlphaClip") && candidate.GetFloat("_AlphaClip") >= 0.5f;
            bool hasTexProp = candidate.HasProperty("_BaseMap") || candidate.HasProperty("_MainTex");

            int score = 0;
            if (shName == "Universal Render Pipeline/Lit") score += 100;
            else if (shName == "Universal Render Pipeline/Simple Lit") score += 80;
            else if (shName == "Standard") score += 60;
            else score += 40;

            if (shName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shName.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                score -= 25;
            }

            if (hasTexProp) score += 30;
            if (!isTransparent) score += 20;
            if (!isAlphaClipped) score += 10;
            if (!candidate.HasProperty("_BumpMap") || candidate.GetTexture("_BumpMap") == null) score += 5;
            if (!candidate.HasProperty("_EmissionMap") || candidate.GetTexture("_EmissionMap") == null) score += 3;

            return score;
        }

        public static bool NeedsNativeMaterialReplacement(Material mat)
        {
            if (mat == null || mat.shader == null || !mat.shader.isSupported) return true;
            if (mat.shader.name == "Hidden/InternalErrorShader" || mat.shader.name == "Standard") return true;

            // AssetBundle was compiled for Windows DX11/DX12.
            // Any Mac (Metal) or Linux/OpenGL/Vulkan client MUST use a native game material!
            var api = SystemInfo.graphicsDeviceType;
            bool isWindowsDirectX = (api == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ||
                                     api == UnityEngine.Rendering.GraphicsDeviceType.Direct3D12);
            return !isWindowsDirectX;
        }

        private static void SanitizeTemplateMaterial(Material mat)
        {
            if (mat == null) return;
            mat.name = "Ultimate_NativeTemplateMat";

            string[] texProps =
            {
                "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap",
                "_OcclusionMap", "_EmissionMap", "_DetailAlbedoMap", "_DetailNormalMap",
                "_SpecGlossMap", "_ParallaxMap", "_DetailMask"
            };
            foreach (string prop in texProps)
            {
                if (mat.HasProperty(prop))
                {
                    mat.SetTexture(prop, null);
                    mat.SetTextureScale(prop, Vector2.one);
                    mat.SetTextureOffset(prop, Vector2.zero);
                }
            }
            mat.mainTexture = null;
            mat.mainTextureScale = Vector2.one;
            mat.mainTextureOffset = Vector2.zero;

            string[] disableKeywords =
            {
                "_NORMALMAP", "_EMISSION", "_METALLICSPECGLOSSMAP",
                "_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT", "_ALPHAPREMULTIPLY_ON",
                "_DETAIL_MULX2", "_DETAIL_SCALED", "_OCCLUSIONMAP"
            };
            foreach (string kw in disableKeywords)
            {
                mat.DisableKeyword(kw);
            }

            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") >= 0.5f)
            {
                mat.SetFloat("_Surface", 0f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                mat.renderQueue = -1;
                mat.SetOverrideTag("RenderType", "Opaque");
            }
        }

        public static Material GetNativeTemplateMaterial()
        {
            if (_cachedTemplateMaterial != null &&
                _cachedTemplateMaterial.shader != null &&
                _cachedTemplateMaterial.shader.isSupported &&
                !_bundleShaders.Contains(_cachedTemplateMaterial.shader))
            {
                return _cachedTemplateMaterial;
            }
            _cachedTemplateMaterial = null;

            if (_bundleShaders.Count == 0 && _bundle != null)
            {
                TrackBundleAssets();
            }

            Material bestCandidate = null;
            int bestScore = -1;

            void ScanRenderers<T>() where T : Renderer
            {
                foreach (var r in UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r == null || IsModOwnedTransform(r.transform)) continue;
                    Material[] sharedMats = r.sharedMaterials;
                    if (sharedMats == null) continue;

                    for (int i = 0; i < sharedMats.Length; i++)
                    {
                        Material candidate = sharedMats[i];
                        int score = ScoreNativeTemplateCandidate(candidate);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCandidate = candidate;
                        }
                    }
                }
            }

            ScanRenderers<MeshRenderer>();
            if (bestCandidate == null)
            {
                ScanRenderers<SkinnedMeshRenderer>();
            }

            if (bestCandidate != null)
            {
                _cachedTemplateMaterial = new Material(bestCandidate);
                SanitizeTemplateMaterial(_cachedTemplateMaterial);
                UltimateFrisbeePlugin.ModLogger.Info(
                    $"[Materials] Selected native template: mat='{bestCandidate.name}', shader='{bestCandidate.shader.name}', " +
                    $"score={bestScore}, hasBaseMap={_cachedTemplateMaterial.HasProperty("_BaseMap")}, " +
                    $"hasMainTex={_cachedTemplateMaterial.HasProperty("_MainTex")}, api={SystemInfo.graphicsDeviceType}");
                return _cachedTemplateMaterial;
            }

            string[] fallbackNames =
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Standard"
            };
            foreach (string shName in fallbackNames)
            {
                Shader fallbackShader = Shader.Find(shName);
                if (fallbackShader != null && fallbackShader.isSupported && !_bundleShaders.Contains(fallbackShader))
                {
                    _cachedTemplateMaterial = new Material(fallbackShader);
                    SanitizeTemplateMaterial(_cachedTemplateMaterial);
                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"[Materials] Selected Shader.Find fallback template: shader='{fallbackShader.name}', api={SystemInfo.graphicsDeviceType}");
                    return _cachedTemplateMaterial;
                }
            }

            UltimateFrisbeePlugin.ModLogger.Warning($"[Materials] No supported native Lit template material found for api={SystemInfo.graphicsDeviceType}");
            return _cachedTemplateMaterial;
        }

        private static float Hash2D(int ix, int iy, int seed)
        {
            unchecked
            {
                uint h = (uint)(ix * 374761393 + iy * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) * (1f / 16777216f);
            }
        }

        private static float PeriodicValueNoise(float u, float v, int px, int py, int seed)
        {
            float x = u * px;
            float y = v * py;
            int ix = (int)x;
            int iy = (int)y;
            float fx = x - ix;
            float fy = y - iy;
            float sx = fx * fx * (3f - 2f * fx);
            float sy = fy * fy * (3f - 2f * fy);

            int x0 = ix % px;
            if (x0 < 0) x0 += px;
            int x1 = x0 + 1;
            if (x1 >= px) x1 -= px;

            int y0 = iy % py;
            if (y0 < 0) y0 += py;
            int y1 = y0 + 1;
            if (y1 >= py) y1 -= py;

            float n00 = Hash2D(x0, y0, seed);
            float n10 = Hash2D(x1, y0, seed);
            float n01 = Hash2D(x0, y1, seed);
            float n11 = Hash2D(x1, y1, seed);

            float nx0 = n00 + (n10 - n00) * sx;
            float nx1 = n01 + (n11 - n01) * sx;
            return nx0 + (nx1 - nx0) * sy;
        }

        /// <summary>
        /// Builds a seamlessly tileable 1024x1024 procedural turf texture matching M_UltimateTurf's
        /// Custom/ProceduralTurfField shader (mower stripes, organic turf patches, and blade grain)
        /// for non-DirectX platforms (Linux Vulkan/OpenGL, macOS Metal) where DXBC shaders cannot run.
        /// </summary>
        public static Texture2D GetOrCreateProceduralTurfTexture(Color baseGreen, Color tipGreen, float stripeContrast)
        {
            if (_cachedProceduralTurfTex != null &&
                _cachedTurfBaseGreen == baseGreen &&
                _cachedTurfTipGreen == tipGreen &&
                Mathf.Approximately(_cachedTurfStripeContrast, stripeContrast))
            {
                return _cachedProceduralTurfTex;
            }

            const int size = 1024;
            const float invSize = 1f / size;
            const float twoPi = Mathf.PI * 2f;

            Color baseLin = baseGreen.linear;
            Color tipLin = tipGreen.linear;
            float contrastAmp = Mathf.Clamp(stripeContrast, 0f, 0.35f) * 1.35f;

            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = y * invSize;
                int rowOffset = y * size;

                for (int x = 0; x < size; x++)
                {
                    float u = x * invSize;

                    // Coprime periods avoid visible grid repetition across the 110m stadium field
                    float p1 = PeriodicValueNoise(u, v, 3, 2, 11);
                    float p2 = PeriodicValueNoise(u, v, 7, 5, 23);
                    float patch = p1 * 0.55f + p2 * 0.45f;

                    float m1 = PeriodicValueNoise(u, v, 19, 17, 37);
                    float m2 = PeriodicValueNoise(u, v, 43, 41, 53);
                    float clump = m1 * 0.55f + m2 * 0.45f;

                    // Anisotropic mower-brushed blade tufts + sharp pixel-level blade grain
                    float b1 = PeriodicValueNoise(u, v, 112, 80, 71);
                    float b2 = PeriodicValueNoise(u, v, 224, 224, 89);
                    float b3 = Hash2D(x, y, 107);
                    float blades = b1 * 0.30f + b2 * 0.42f + b3 * 0.28f;

                    float t = 0.20f + (patch - 0.5f) * 0.22f + (clump - 0.5f) * 0.34f + blades * 0.58f;
                    if (t < 0f) t = 0f;
                    else if (t > 1f) t = 1f;

                    // Periodic alternating 5m mower stripes along V (1.0 V = 10m = 1 stripe pair on Field.fbx)
                    float vJitter = v + (clump - 0.5f) * 0.005f + (b1 - 0.5f) * 0.003f;
                    float sv = Mathf.Sin(vJitter * twoPi);
                    float stripeSigned = Mathf.Clamp(sv * 18f, -1f, 1f);
                    stripeSigned = stripeSigned * (1.5f - 0.5f * stripeSigned * stripeSigned);

                    float r = baseLin.r + (tipLin.r - baseLin.r) * t;
                    float g = baseLin.g + (tipLin.g - baseLin.g) * t;
                    float b = baseLin.b + (tipLin.b - baseLin.b) * t;

                    float sMul = 1f + stripeSigned * contrastAmp;
                    r *= sMul * (1f + stripeSigned * 0.035f);
                    g *= sMul;
                    b *= sMul * (1f - stripeSigned * 0.025f);

                    if (b3 > 0.93f)
                    {
                        float fleck = (b3 - 0.93f) * (1f / 0.07f);
                        r += fleck * 0.022f;
                        g += fleck * 0.020f;
                    }

                    byte rb = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(r)) * 255f), 0, 255);
                    byte gb = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(g)) * 255f), 0, 255);
                    byte bb = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(b)) * 255f), 0, 255);
                    pixels[rowOffset + x] = new Color32(rb, gb, bb, 255);
                }
            }

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = "Ultimate_ProceduralTurfFallbackTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                mipMapBias = -0.25f
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);

            if (_cachedProceduralTurfTex != null)
            {
                UnityEngine.Object.Destroy(_cachedProceduralTurfTex);
            }

            _cachedProceduralTurfTex = tex;
            _cachedTurfBaseGreen = baseGreen;
            _cachedTurfTipGreen = tipGreen;
            _cachedTurfStripeContrast = stripeContrast;
            return tex;
        }

        public static Material ConvertBundleMaterialToNative(Material bundleMat, float smoothness, bool isGrass = false)
        {
            if (bundleMat == null) return null;

            // If on Windows DX11/12 and the bundle's shader is already valid, keep the original material untouched!
            if (!NeedsNativeMaterialReplacement(bundleMat))
            {
                if (bundleMat.HasProperty("_Smoothness")) bundleMat.SetFloat("_Smoothness", smoothness);
                if (bundleMat.HasProperty("_Glossiness")) bundleMat.SetFloat("_Glossiness", smoothness);
                if (bundleMat.HasProperty("_Metallic")) bundleMat.SetFloat("_Metallic", 0f);
                return bundleMat;
            }

            Material template = GetNativeTemplateMaterial();
            if (template == null) return bundleMat;

            Color origColor = Color.white;
            if (bundleMat.HasProperty("_BaseColor")) origColor = bundleMat.GetColor("_BaseColor");
            else if (bundleMat.HasProperty("_Color")) origColor = bundleMat.GetColor("_Color");
            else origColor = bundleMat.color;

            Texture origTex = null;
            Vector2 texScale = Vector2.one;
            Vector2 texOffset = Vector2.zero;

            if (bundleMat.HasProperty("_BaseMap") && bundleMat.GetTexture("_BaseMap") != null)
            {
                origTex = bundleMat.GetTexture("_BaseMap");
                texScale = bundleMat.GetTextureScale("_BaseMap");
                texOffset = bundleMat.GetTextureOffset("_BaseMap");
            }
            else if (bundleMat.HasProperty("_MainTex") && bundleMat.GetTexture("_MainTex") != null)
            {
                origTex = bundleMat.GetTexture("_MainTex");
                texScale = bundleMat.GetTextureScale("_MainTex");
                texOffset = bundleMat.GetTextureOffset("_MainTex");
            }
            else if (bundleMat.mainTexture != null)
            {
                origTex = bundleMat.mainTexture;
                texScale = bundleMat.mainTextureScale;
                texOffset = bundleMat.mainTextureOffset;
            }

            string bundleShaderName = bundleMat.shader != null ? bundleMat.shader.name : string.Empty;
            bool isProceduralTurf = isGrass || bundleShaderName.IndexOf("ProceduralTurf", StringComparison.OrdinalIgnoreCase) >= 0;

            // On Linux (Vulkan/OpenGL) and macOS (Metal), Custom/ProceduralTurfField's DXBC bytecode
            // cannot run, so generate a high-res procedural turf texture using the bundle material's
            // own palette and stripe parameters instead of falling back to flat solid green.
            if (isProceduralTurf && origTex == null)
            {
                Color baseGreen = bundleMat.HasProperty("_BaseGreen")
                    ? bundleMat.GetColor("_BaseGreen")
                    : new Color(0.10f, 0.28f, 0.08f, 1f);
                Color tipGreen = bundleMat.HasProperty("_TipGreen")
                    ? bundleMat.GetColor("_TipGreen")
                    : new Color(0.26f, 0.54f, 0.15f, 1f);
                float stripeContrast = bundleMat.HasProperty("_StripeContrast")
                    ? bundleMat.GetFloat("_StripeContrast")
                    : 0.12f;
                float stripeWidth = bundleMat.HasProperty("_StripeWidth")
                    ? bundleMat.GetFloat("_StripeWidth")
                    : 5.0f;

                origTex = GetOrCreateProceduralTurfTexture(baseGreen, tipGreen, stripeContrast);
                // Field.fbx UVs map 1.0 UV unit to 10.0m; 1 tile contains 2 alternating stripes.
                float vScale = 10.0f / Mathf.Max(1.0f, stripeWidth * 2.0f);
                texScale = new Vector2(1.0f, vScale);
                texOffset = Vector2.zero;
                origColor = Color.white;
            }

            Material nativeMat = new Material(template)
            {
                name = bundleMat.name
            };

            nativeMat.color = origColor;
            if (nativeMat.HasProperty("_BaseColor")) nativeMat.SetColor("_BaseColor", origColor);
            if (nativeMat.HasProperty("_Color")) nativeMat.SetColor("_Color", origColor);

            if (origTex != null)
            {
                nativeMat.mainTexture = origTex;
                nativeMat.mainTextureScale = texScale;
                nativeMat.mainTextureOffset = texOffset;
                if (nativeMat.HasProperty("_BaseMap"))
                {
                    nativeMat.SetTexture("_BaseMap", origTex);
                    nativeMat.SetTextureScale("_BaseMap", texScale);
                    nativeMat.SetTextureOffset("_BaseMap", texOffset);
                }
                if (nativeMat.HasProperty("_MainTex"))
                {
                    nativeMat.SetTexture("_MainTex", origTex);
                    nativeMat.SetTextureScale("_MainTex", texScale);
                    nativeMat.SetTextureOffset("_MainTex", texOffset);
                }
            }

            if (nativeMat.HasProperty("_Smoothness")) nativeMat.SetFloat("_Smoothness", smoothness);
            if (nativeMat.HasProperty("_Glossiness")) nativeMat.SetFloat("_Glossiness", smoothness);
            if (nativeMat.HasProperty("_Metallic")) nativeMat.SetFloat("_Metallic", 0f);

            return nativeMat;
        }

        public static void ApplyRuntimeMaterials(GameObject instance, float smoothness, bool disableReceiveShadows = false)
        {
            if (instance == null || UltimateFrisbeePlugin.IsHeadlessServer) return;

            foreach (Renderer rend in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (disableReceiveShadows)
                {
                    rend.receiveShadows = false;
                }

                Material[] mats = rend.materials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    mats[i] = ConvertBundleMaterialToNative(mats[i], smoothness, false);
                }
                rend.materials = mats;
            }
        }

        public static void SmoothMeshNormals(GameObject root, float maxWeldAngle = 45f)
        {
            if (root == null) return;
            float cosThreshold = Mathf.Cos(maxWeldAngle * Mathf.Deg2Rad);

            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                Mesh mesh = mf.mesh;
                // First let Unity recalculate clean face/vertex normals
                mesh.RecalculateNormals();

                Vector3[] verts = mesh.vertices;
                Vector3[] normals = mesh.normals;
                if (verts == null || normals == null || verts.Length != normals.Length) continue;

                var posGroups = new Dictionary<Vector3Int, List<int>>();
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3Int key = new Vector3Int(
                        Mathf.RoundToInt(verts[i].x * 10000f),
                        Mathf.RoundToInt(verts[i].y * 10000f),
                        Mathf.RoundToInt(verts[i].z * 10000f));

                    if (!posGroups.TryGetValue(key, out var list))
                    {
                        list = new List<int>(4);
                        posGroups[key] = list;
                    }
                    list.Add(i);
                }

                Vector3[] smoothed = new Vector3[normals.Length];
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3Int key = new Vector3Int(
                        Mathf.RoundToInt(verts[i].x * 10000f),
                        Mathf.RoundToInt(verts[i].y * 10000f),
                        Mathf.RoundToInt(verts[i].z * 10000f));

                    Vector3 n = normals[i];
                    Vector3 sum = Vector3.zero;
                    foreach (int otherIdx in posGroups[key])
                    {
                        // Only average normals if the angle between faces is < maxWeldAngle
                        if (Vector3.Dot(n, normals[otherIdx]) >= cosThreshold)
                            sum += normals[otherIdx];
                    }
                    smoothed[i] = sum.sqrMagnitude > 0.0001f ? sum.normalized : n;
                }

                mesh.normals = smoothed;
                mesh.RecalculateTangents();
                mf.mesh = mesh;
            }
        }

        public static void UnloadAssets()
        {
            if (_cachedTemplateMaterial != null)
            {
                UnityEngine.Object.Destroy(_cachedTemplateMaterial);
                _cachedTemplateMaterial = null;
            }
            if (_cachedProceduralTurfTex != null)
            {
                UnityEngine.Object.Destroy(_cachedProceduralTurfTex);
                _cachedProceduralTurfTex = null;
            }
            _bundleShaders.Clear();
            _bundleMaterials.Clear();

            if (_bundle != null)
            {
                _bundle.Unload(false); // Unload(false) so active scene instances don't lose their meshes!
                _bundle = null;
            }
        }
    }
}