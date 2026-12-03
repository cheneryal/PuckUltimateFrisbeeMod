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
        // FULL-SHAFT 3D ARM & HAND CONTROLLER (Stick)
        // =========================================================================
        public class CustomArmController : MonoBehaviour
        {
            public Stick Stick;
            public Transform CustomArmInstance;
            public Transform ProceduralArmCylinder;
            public Transform ProceduralHandPalm;

            // Measured automatically from your CustomArmHandPrefab's Renderer bounds!
            public float NativeModelLength = 1.0f;
            public int LongestLocalAxis = 2; // 0 = X, 1 = Y, 2 = Z
            public Vector3 NativeModelCenterOffset = Vector3.zero;

            // --- First-Person Finger-Squeeze Grip Animation ---
            private class FingerBoneBinding
            {
                public Transform Bone;
                public Transform ChildTip;
                public Quaternion RestLocalRot;
                public bool IsThumb;
                public int SegmentIndex;     // 1 = proximal/knuckle, 2 = middle, 3 = distal/tip
                public float FingerStagger;  // Slight natural wrap difference from index -> pinky
            }

            private struct BlendShapeBinding
            {
                public SkinnedMeshRenderer Renderer;
                public int ShapeIndex;
            }

            private class ProceduralHandMeshBinding
            {
                public MeshFilter Filter;
                public Mesh RuntimeMesh;
                public Vector3[] BaseVerts;
                public Vector3[] WorkVerts;
                public float[] FingerWeights;
                public float[] ThumbWeights;
                public Vector3 LocalFingerDir;
                public Vector3 LocalPalmUp;
                public Vector3 LocalThumbSide;
                public Vector3 KnuckleAxisLocal;
                public Vector3 KnuckleLineOrigin;
                public Vector3 ThumbBaseOrigin;
                public bool Calibrated;
                public bool CalibratedIsLeft;
            }

            private readonly List<FingerBoneBinding> _fingerBones = new List<FingerBoneBinding>();
            private readonly List<BlendShapeBinding> _gripBlendShapes = new List<BlendShapeBinding>();
            private readonly List<ProceduralHandMeshBinding> _proceduralHandMeshes = new List<ProceduralHandMeshBinding>();
            private bool _gripRigInitialized = false;

            private float _gripAmount = 0f;
            private float _releaseOpenPulse = 0f;
            private bool _wasLocalArmedLastFrame = false;
            private float _lastAppliedMeshGrip = -999f;

            public void CalibrateCustomArmBounds()
            {
                if (CustomArmInstance == null) return;

                // Prevent Unity from frustum-culling the 1st-person rigged arm when the
                // Forearm root bone sits near or behind the camera!
                foreach (var smr in CustomArmInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.updateWhenOffscreen = true;
                }

                Quaternion savedRot = CustomArmInstance.rotation;
                Vector3 savedPos = CustomArmInstance.position;
                Vector3 savedScale = CustomArmInstance.localScale;

                CustomArmInstance.position = Vector3.zero;
                CustomArmInstance.rotation = Quaternion.identity;
                CustomArmInstance.localScale = Vector3.one;

                Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
                bool hasBounds = false;
                foreach (var r in CustomArmInstance.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds rb;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        Mesh baked = new Mesh();
                        smr.BakeMesh(baked, true);
                        baked.RecalculateBounds();
                        Bounds localB = baked.bounds;

                        // BakeMesh(..., true) already includes world scale, so only apply position & rotation
                        Matrix4x4 toRoot = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                        Vector3 c = toRoot.MultiplyPoint3x4(localB.center);
                        Vector3 e = localB.extents;
                        Vector3 ax = toRoot.MultiplyVector(new Vector3(e.x, 0f, 0f));
                        Vector3 ay = toRoot.MultiplyVector(new Vector3(0f, e.y, 0f));
                        Vector3 az = toRoot.MultiplyVector(new Vector3(0f, 0f, e.z));
                        Vector3 ext = new Vector3(
                            Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                            Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                            Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));

                        rb = new Bounds(c, ext * 2f);
                        UnityEngine.Object.Destroy(baked);
                    }
                    else
                    {
                        rb = r.bounds;
                    }

                    if (!hasBounds) { combined = rb; hasBounds = true; }
                    else combined.Encapsulate(rb);
                }

                if (hasBounds)
                {
                    Vector3 size = combined.size;
                    if (size.x >= size.y && size.x >= size.z) { LongestLocalAxis = 0; NativeModelLength = Mathf.Max(0.1f, size.x); }
                    else if (size.y >= size.x && size.y >= size.z) { LongestLocalAxis = 1; NativeModelLength = Mathf.Max(0.1f, size.y); }
                    else { LongestLocalAxis = 2; NativeModelLength = Mathf.Max(0.1f, size.z); }

                    NativeModelCenterOffset = combined.center;
                }

                CustomArmInstance.position = savedPos;
                CustomArmInstance.rotation = savedRot;
                CustomArmInstance.localScale = savedScale;

                InitializeGripRig();
            }

            private void InitializeGripRig()
            {
                if (_gripRigInitialized || CustomArmInstance == null) return;
                _gripRigInitialized = true;

                _fingerBones.Clear();
                _gripBlendShapes.Clear();
                _proceduralHandMeshes.Clear();

                // 1. Detect any rigged finger/thumb bones (SkinnedMeshRenderer bones or child transforms)
                var seenTransforms = new HashSet<Transform>();
                var candidateTransforms = new List<Transform>();

                foreach (var smr in CustomArmInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh != null)
                    {
                        int shapeCount = smr.sharedMesh.blendShapeCount;
                        for (int s = 0; s < shapeCount; s++)
                        {
                            string sName = smr.sharedMesh.GetBlendShapeName(s).ToLowerInvariant();
                            if (sName.Contains("grip") || sName.Contains("grab") || sName.Contains("squeeze") ||
                                sName.Contains("fist") || sName.Contains("curl") || sName.Contains("pinch") ||
                                sName.Contains("hold") || sName.Contains("close") || sName.Contains("clench"))
                            {
                                _gripBlendShapes.Add(new BlendShapeBinding { Renderer = smr, ShapeIndex = s });
                            }
                        }
                    }

                    if (smr.bones != null)
                    {
                        for (int b = 0; b < smr.bones.Length; b++)
                        {
                            if (smr.bones[b] != null && seenTransforms.Add(smr.bones[b]))
                                candidateTransforms.Add(smr.bones[b]);
                        }
                    }
                }

                foreach (var t in CustomArmInstance.GetComponentsInChildren<Transform>(true))
                {
                    if (t != null && t != CustomArmInstance && seenTransforms.Add(t))
                        candidateTransforms.Add(t);
                }

                for (int i = 0; i < candidateTransforms.Count; i++)
                {
                    Transform t = candidateTransforms[i];
                    string lower = t.name.ToLowerInvariant();

                    if (lower.Contains("band") || lower.Contains("wrist") || lower.Contains("palm") ||
                        lower.Contains("forearm") || lower.Contains("arm") || lower.Contains("elbow") ||
                        lower.Contains("shoulder") || lower.Contains("end") || lower.Contains("tip") ||
                        lower.Contains("nub"))
                    {
                        continue;
                    }

                    bool isThumb = lower.Contains("thumb");
                    bool isIndex = lower.Contains("index") || lower.Contains("pointer");
                    bool isMiddle = lower.Contains("middle");
                    bool isRing = lower.Contains("ring");
                    bool isPinky = lower.Contains("pinky") || lower.Contains("little");
                    bool isGenericFinger = lower.Contains("finger") || lower.Contains("digit");

                    if (!isThumb && !isIndex && !isMiddle && !isRing && !isPinky && !isGenericFinger)
                        continue;

                    int segIndex = 1;
                    if (lower.Contains("3") || lower.Contains("distal")) segIndex = 3;
                    else if (lower.Contains("2") || lower.Contains("inter")) segIndex = 2;

                    float stagger = 1.0f;
                    if (isIndex) stagger = 0.85f;
                    else if (isMiddle) stagger = 0.95f;
                    else if (isRing) stagger = 1.05f;
                    else if (isPinky) stagger = 1.15f;

                    Transform childTip = t.childCount > 0 ? t.GetChild(0) : null;
                    _fingerBones.Add(new FingerBoneBinding
                    {
                        Bone = t,
                        ChildTip = childTip,
                        RestLocalRot = t.localRotation,
                        IsThumb = isThumb,
                        SegmentIndex = segIndex,
                        FingerStagger = stagger
                    });
                }

                // 2. Fallback for static (non-rigged) hand meshes: clone readable MeshFilter(s) for knuckle-hinge finger curl
                if (_fingerBones.Count == 0 && _gripBlendShapes.Count == 0)
                {
                    foreach (var mf in CustomArmInstance.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf == null) continue;
                        if (mf.gameObject.name.IndexOf("Band", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        Mesh srcMesh = mf.sharedMesh;
                        if (srcMesh == null || !srcMesh.isReadable || srcMesh.vertexCount < 8) continue;

                        try
                        {
                            Mesh runtimeMesh = UnityEngine.Object.Instantiate(srcMesh);
                            runtimeMesh.name = srcMesh.name + "_GripInstance";
                            runtimeMesh.MarkDynamic();
                            mf.sharedMesh = runtimeMesh;

                            Vector3[] baseVerts = runtimeMesh.vertices;
                            _proceduralHandMeshes.Add(new ProceduralHandMeshBinding
                            {
                                Filter = mf,
                                RuntimeMesh = runtimeMesh,
                                BaseVerts = baseVerts,
                                WorkVerts = new Vector3[baseVerts.Length],
                                FingerWeights = new float[baseVerts.Length],
                                ThumbWeights = new float[baseVerts.Length],
                                Calibrated = false
                            });
                        }
                        catch { }
                    }
                }
            }

            private void CalibrateProceduralHandMesh(ProceduralHandMeshBinding b, Vector3 bladeTip, Quaternion aimRot, bool isLeft)
            {
                if (b == null || b.Filter == null || b.BaseVerts == null || b.BaseVerts.Length == 0) return;

                Transform mfTrans = b.Filter.transform;
                Vector3[] verts = b.BaseVerts;

                // Axis along the arm length in this mesh's local space
                Vector3 axisLocal = (LongestLocalAxis == 0) ? Vector3.right
                                  : (LongestLocalAxis == 1) ? Vector3.up
                                  : Vector3.forward;

                float minProj = float.MaxValue;
                float maxProj = float.MinValue;
                for (int i = 0; i < verts.Length; i++)
                {
                    float p = Vector3.Dot(verts[i], axisLocal);
                    if (p < minProj) minProj = p;
                    if (p > maxProj) maxProj = p;
                }

                float span = Mathf.Max(0.001f, maxProj - minProj);
                Vector3 minWorld = mfTrans.TransformPoint(axisLocal * minProj);
                Vector3 maxWorld = mfTrans.TransformPoint(axisLocal * maxProj);

                // Whichever end of the mesh sits closer to bladeTip is guaranteed to be the fingertips!
                bool maxIsTip = Vector3.SqrMagnitude(maxWorld - bladeTip) <= Vector3.SqrMagnitude(minWorld - bladeTip);
                b.LocalFingerDir = maxIsTip ? axisLocal : -axisLocal;

                float tipProj = maxIsTip ? maxProj : -minProj;
                float baseProj = maxIsTip ? minProj : -maxProj;

                // Convert world palm-up (+aimRot.up) and inner thumb side into mesh local space (handles mirroring!)
                Vector3 worldPalmUp = aimRot * Vector3.up;
                Vector3 worldThumbSide = aimRot * (isLeft ? Vector3.right : Vector3.left);

                Vector3 localPalmUp = mfTrans.InverseTransformVector(worldPalmUp);
                localPalmUp = Vector3.ProjectOnPlane(localPalmUp, b.LocalFingerDir);
                if (localPalmUp.sqrMagnitude < 0.0001f) localPalmUp = Vector3.up;
                b.LocalPalmUp = localPalmUp.normalized;

                Vector3 localThumbSide = mfTrans.InverseTransformVector(worldThumbSide);
                localThumbSide = Vector3.ProjectOnPlane(localThumbSide, b.LocalFingerDir);
                if (localThumbSide.sqrMagnitude < 0.0001f)
                    localThumbSide = Vector3.Cross(b.LocalPalmUp, b.LocalFingerDir);
                b.LocalThumbSide = localThumbSide.normalized;

                // Rotating +LocalFingerDir by a POSITIVE angle around KnuckleAxisLocal curls fingers UP toward +LocalPalmUp
                b.KnuckleAxisLocal = Vector3.Cross(b.LocalFingerDir, b.LocalPalmUp).normalized;

                // Compute distal hand centroid (front 28% of the arm) to locate knuckles & thumb side
                Vector3 distalSum = Vector3.zero;
                int distalCount = 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    float u = (Vector3.Dot(verts[i], b.LocalFingerDir) - baseProj) / span;
                    if (u >= 0.72f)
                    {
                        distalSum += verts[i];
                        distalCount++;
                    }
                }
                Vector3 distalCenter = (distalCount > 0) ? (distalSum / distalCount) : (b.LocalFingerDir * (baseProj + span * 0.85f));

                float maxAbsLat = 0.01f;
                for (int i = 0; i < verts.Length; i++)
                {
                    float u = (Vector3.Dot(verts[i], b.LocalFingerDir) - baseProj) / span;
                    if (u >= 0.72f)
                    {
                        float latAbs = Mathf.Abs(Vector3.Dot(verts[i] - distalCenter, b.LocalThumbSide));
                        if (latAbs > maxAbsLat) maxAbsLat = latAbs;
                    }
                }

                float knuckleProj = baseProj + span * 0.77f;
                float thumbBaseProj = baseProj + span * 0.68f;
                float centerProj = Vector3.Dot(distalCenter, b.LocalFingerDir);

                b.KnuckleLineOrigin = distalCenter + b.LocalFingerDir * (knuckleProj - centerProj);
                b.ThumbBaseOrigin = distalCenter + b.LocalFingerDir * (thumbBaseProj - centerProj) + b.LocalThumbSide * (maxAbsLat * 0.65f);

                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    float u = (Vector3.Dot(v, b.LocalFingerDir) - baseProj) / span;

                    if (u < 0.66f)
                    {
                        b.FingerWeights[i] = 0f;
                        b.ThumbWeights[i] = 0f;
                        continue;
                    }

                    float latNorm = Vector3.Dot(v - distalCenter, b.LocalThumbSide) / maxAbsLat;

                    // Thumb zone: inner/thumb side between wrist-base and mid-hand
                    float thumbLatW   = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.62f, latNorm));
                    float thumbAlongW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.68f, 0.78f, u))
                                        * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.86f, 0.95f, u)));
                    float tw = thumbLatW * thumbAlongW;

                    // Four-finger zone: past the knuckles, smoothly excluding the thumb mask
                    float fingerAlongW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.77f, 0.98f, u));
                    float fw = fingerAlongW * (1f - tw * 0.90f);

                    b.ThumbWeights[i] = tw;
                    b.FingerWeights[i] = fw;
                }

                Array.Copy(b.BaseVerts, b.WorkVerts, b.BaseVerts.Length);
                b.Calibrated = true;
                b.CalibratedIsLeft = isLeft;
            }

            private void UpdateGripVisuals(Vector3 bladeTip, Quaternion aimRot, bool isLeft)
            {
                if (CustomArmInstance == null) return;
                if (!_gripRigInitialized) InitializeGripRig();

                float effectiveGrip = _gripAmount - _releaseOpenPulse;
                float clampedBlendGrip = Mathf.Clamp01(_gripAmount);

                // Tier 1: BlendShapes
                for (int i = 0; i < _gripBlendShapes.Count; i++)
                {
                    var bs = _gripBlendShapes[i];
                    if (bs.Renderer != null)
                    {
                        bs.Renderer.SetBlendShapeWeight(bs.ShapeIndex, clampedBlendGrip * 100f);
                    }
                }

                // Tier 2: Rigged Finger/Thumb Bones (per-joint frisbee power grip)
                if (_fingerBones.Count > 0)
                {
                    for (int i = 0; i < _fingerBones.Count; i++)
                    {
                        var fb = _fingerBones[i];
                        if (fb.Bone == null) continue;

                        if (Mathf.Abs(effectiveGrip) < 0.001f)
                        {
                            fb.Bone.localRotation = fb.RestLocalRot;
                            continue;
                        }

                        float baseDeg;
                        if (fb.IsThumb)
                        {
                            float segScale = (fb.SegmentIndex == 1) ? 0.45f : (fb.SegmentIndex == 2 ? 1.0f : 1.25f);
                            baseDeg = UltimateVisualTuning.ThumbCurlDeg * segScale;
                        }
                        else
                        {
                            if (fb.SegmentIndex == 1)
                                baseDeg = UltimateVisualTuning.FingerKnuckleCurlDeg;
                            else if (fb.SegmentIndex == 2)
                                baseDeg = UltimateVisualTuning.FingerMidCurlDeg * fb.FingerStagger;
                            else
                                baseDeg = UltimateVisualTuning.FingerTipCurlDeg * fb.FingerStagger;
                        }

                        float curlDeg = baseDeg * effectiveGrip;
                        fb.Bone.localRotation = fb.RestLocalRot * Quaternion.Euler(curlDeg, 0f, 0f);
                    }
                    return;
                }

                // Tier 3: Static Mesh Procedural Knuckle-Hinge Finger & Thumb Squeeze
                if (_proceduralHandMeshes.Count > 0)
                {
                    bool anyNeedsCalib = false;
                    for (int i = 0; i < _proceduralHandMeshes.Count; i++)
                    {
                        var pm = _proceduralHandMeshes[i];
                        if (!pm.Calibrated || pm.CalibratedIsLeft != isLeft)
                        {
                            CalibrateProceduralHandMesh(pm, bladeTip, aimRot, isLeft);
                            anyNeedsCalib = true;
                        }
                    }

                    if (!anyNeedsCalib && Mathf.Abs(effectiveGrip - _lastAppliedMeshGrip) < 0.002f)
                        return;

                    _lastAppliedMeshGrip = effectiveGrip;

                    float pinchLinearScale = NativeModelLength * 0.014f;

                    for (int m = 0; m < _proceduralHandMeshes.Count; m++)
                    {
                        var pm = _proceduralHandMeshes[m];
                        if (pm.RuntimeMesh == null || !pm.Calibrated) continue;

                        Vector3[] baseVerts = pm.BaseVerts;
                        Vector3[] workVerts = pm.WorkVerts;
                        float[] fwArr = pm.FingerWeights;
                        float[] twArr = pm.ThumbWeights;

                        if (Mathf.Abs(effectiveGrip) < 0.002f)
                        {
                            Array.Copy(baseVerts, workVerts, baseVerts.Length);
                        }
                        else
                        {
                            Vector3 knuckleAxis = pm.KnuckleAxisLocal;
                            Vector3 knuckleOrigin = pm.KnuckleLineOrigin;
                            Vector3 thumbOrigin = pm.ThumbBaseOrigin;
                            Vector3 palmUp = pm.LocalPalmUp;
                            Vector3 thumbSide = pm.LocalThumbSide;

                            for (int i = 0; i < baseVerts.Length; i++)
                            {
                                float fw = fwArr[i];
                                float tw = twArr[i];

                                if (fw <= 0.001f && tw <= 0.001f)
                                {
                                    workVerts[i] = baseVerts[i];
                                    continue;
                                }

                                Vector3 v = baseVerts[i];

                                if (fw > 0.001f)
                                {
                                    // Hinge around the knuckle line so fingers curl upward/inward around the rim
                                    float latCoord = Vector3.Dot(v - knuckleOrigin, knuckleAxis);
                                    Vector3 pivot = knuckleOrigin + knuckleAxis * latCoord;
                                    Quaternion curlRot = Quaternion.AngleAxis(32f * effectiveGrip * fw, knuckleAxis);
                                    v = pivot + curlRot * (v - pivot);
                                    v += palmUp * (pinchLinearScale * effectiveGrip * fw);
                                }

                                if (tw > 0.001f)
                                {
                                    // Press thumb downward onto the top of the disc & slightly inward toward palm
                                    Quaternion thumbRot = Quaternion.AngleAxis(-22f * effectiveGrip * tw, knuckleAxis);
                                    v = thumbOrigin + thumbRot * (v - thumbOrigin);
                                    v -= thumbSide * (pinchLinearScale * 0.85f * effectiveGrip * tw);
                                }

                                workVerts[i] = v;
                            }
                        }

                        pm.RuntimeMesh.vertices = workVerts;
                        pm.RuntimeMesh.RecalculateNormals();
                    }
                }
            }

            private void OnDestroy()
            {
                for (int i = 0; i < _proceduralHandMeshes.Count; i++)
                {
                    if (_proceduralHandMeshes[i].RuntimeMesh != null)
                    {
                        UnityEngine.Object.Destroy(_proceduralHandMeshes[i].RuntimeMesh);
                    }
                }
                _proceduralHandMeshes.Clear();
            }

            private PlayerTeam _appliedBandTeam = PlayerTeam.None;

            public void UpdateWristbandTeamColor(PlayerTeam team)
            {
                if (CustomArmInstance == null || team == _appliedBandTeam) return;
                if (team != PlayerTeam.Blue && team != PlayerTeam.Red) return;

                _appliedBandTeam = team;

                // Vibrant Blue or Red wristband color matching the team
                Color bandColor = (team == PlayerTeam.Blue)
                    ? new Color(0.18f, 0.52f, 0.92f, 1f)   // Team Blue
                    : new Color(0.90f, 0.22f, 0.20f, 1f);  // Team Red

                foreach (Renderer rend in CustomArmInstance.GetComponentsInChildren<Renderer>(true))
                {
                    bool isBandObject = rend.gameObject.name.IndexOf("Band", StringComparison.OrdinalIgnoreCase) >= 0;
                    Material[] mats = rend.materials;
                    bool modified = false;

                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material mat = mats[i];
                        if (mat == null) continue;

                        if (isBandObject || mat.name.IndexOf("Stylized_Band_Mat", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", bandColor);
                            if (mat.HasProperty("_Color")) mat.SetColor("_Color", bandColor);
                            mat.color = bandColor;
                            modified = true;
                        }
                    }

                    if (modified)
                    {
                        rend.materials = mats;
                    }
                }
            }

            private void LateUpdate()
            {
                if (Stick == null) return;

                if (Stick.StickMesh != null)
                {
                    foreach (var r in Stick.StickMesh.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.enabled) r.enabled = false;
                    }
                }

                Player ownerPlayer = Stick.Player;
                if (ownerPlayer != null)
                {
                    UpdateWristbandTeamColor(UltimateRulesManager.GetTeam(ownerPlayer));
                }

                bool hasFullBodyRig = UltimateAssetLoader.CustomPlayerPrefab != null &&
                                    ownerPlayer != null &&
                                    ownerPlayer.PlayerBody != null &&
                                    ownerPlayer.PlayerBody.GetComponentInChildren<UltimatePlayerMarker>(true) != null;

                bool showFirstPersonArm = !hasFullBodyRig ||
                    UltimatePlayerIKBridge.IsLocalPlayerInFirstPerson(ownerPlayer, ownerPlayer.PlayerBody);

                if (CustomArmInstance != null && CustomArmInstance.gameObject.activeSelf != showFirstPersonArm)
                {
                    CustomArmInstance.gameObject.SetActive(showFirstPersonArm);
                }
                if (!showFirstPersonArm) return;

                bool isLeft = ownerPlayer != null && ownerPlayer.Handedness != null && ownerPlayer.Handedness.Value == PlayerHandedness.Left;

                // --- Smooth LMB Grip-Squeeze & Release-Snap Animation State ---
                bool isLocalOwner = ownerPlayer != null && ownerPlayer.IsLocalPlayer;
                bool isLocalHolding = isLocalOwner && UltimateLocalThrowTelemetry.IsHoldingDisc;
                bool isLocalArmed = isLocalHolding && UltimateLocalThrowTelemetry.IsArmed;

                if (_wasLocalArmedLastFrame && !isLocalArmed)
                {
                    // Brief tactile open-hand release snap when LMB is released
                    _releaseOpenPulse = 0.28f;
                }
                _wasLocalArmedLastFrame = isLocalArmed;

                float dt = Mathf.Max(0.0001f, Time.deltaTime);
                if (_releaseOpenPulse > 0f)
                {
                    _releaseOpenPulse = Mathf.MoveTowards(_releaseOpenPulse, 0f, dt * 1.9f);
                }

                float targetGrip = 0f;
                if (isLocalArmed)
                {
                    // Tight finger squeeze while LMB is held, intensifying slightly with throw power
                    targetGrip = Mathf.Lerp(0.88f, 1.0f, UltimateLocalThrowTelemetry.Power01);
                }
                else if (isLocalHolding)
                {
                    // Light relaxed resting hold before squeezing LMB
                    targetGrip = 0.15f;
                }

                float gripSpeed = (targetGrip > _gripAmount) ? 16f : 12f;
                _gripAmount = Mathf.Lerp(_gripAmount, targetGrip, 1f - Mathf.Exp(-dt * gripSpeed));
                if (Mathf.Abs(_gripAmount - targetGrip) < 0.001f) _gripAmount = targetGrip;

                Vector3 bladeTip = UltimateRulesManager.GetHandWorldPosition(Stick, out Vector3 shaftStart, out Vector3 shaftDir);
                float armSpanDistance = Mathf.Clamp(Vector3.Distance(bladeTip, shaftStart), 0.45f, 1.35f);

                Quaternion lookRot = Quaternion.LookRotation(shaftDir, Vector3.up);
                float wristRoll = Stick.BladeAngle * UltimateVisualTuning.WristRollMultiplier;
                Quaternion aimRot = lookRot * Quaternion.Euler(0f, 0f, wristRoll);

                // Subtle wrist-tighten & tuck into the disc rim while squeezing LMB
                float squeezeVisual = Mathf.Clamp01((_gripAmount - 0.15f) / 0.85f);
                Quaternion gripWristNudge = Quaternion.Euler(
                    (1.8f * squeezeVisual) - (2.5f * _releaseOpenPulse),
                    0f,
                    (isLeft ? -2.2f : 2.2f) * squeezeVisual);
                Vector3 gripPosNudge = new Vector3(isLeft ? 0.004f : -0.004f, -0.004f, 0.008f) * squeezeVisual;

                if (CustomArmInstance != null)
                {
                    Quaternion finalRot = aimRot * gripWristNudge * Quaternion.Euler(UltimateVisualTuning.ArmRotationOffset);

                    float targetWorldLen = armSpanDistance * UltimateVisualTuning.ArmLengthMultiplier * 1.45f;
                    float lengthScale = targetWorldLen / Mathf.Max(0.1f, NativeModelLength);
                    float widthScale = (1.15f / Mathf.Max(0.1f, NativeModelLength)) * 0.55f * UltimateVisualTuning.ArmThicknessMultiplier;

                    Vector3 scaleVec = new Vector3(widthScale, widthScale, widthScale);
                    if (LongestLocalAxis == 0) scaleVec.x = lengthScale;
                    else if (LongestLocalAxis == 1) scaleVec.y = lengthScale;
                    else scaleVec.z = lengthScale;

                    if (isLeft) scaleVec.x = -scaleVec.x;

                    CustomArmInstance.localScale = scaleVec;
                    CustomArmInstance.rotation = finalRot;

                    Vector3 worldCenterOffset = finalRot * Vector3.Scale(NativeModelCenterOffset, scaleVec);

                    Vector3 desiredCenterPos = bladeTip - (shaftDir * (targetWorldLen * 0.35f)) + (aimRot * (UltimateVisualTuning.ArmPositionOffset + gripPosNudge));
                    CustomArmInstance.position = desiredCenterPos - worldCenterOffset;

                    // Apply finger-squeeze deformation/curl after the arm transform is placed in world space
                    UpdateGripVisuals(bladeTip, aimRot, isLeft);
                }
                else if (ProceduralArmCylinder != null && ProceduralHandPalm != null)
                {
                    ProceduralArmCylinder.position = Vector3.Lerp(shaftStart, bladeTip, 0.5f);
                    ProceduralArmCylinder.rotation = aimRot * Quaternion.Euler(90f, 0f, 0f);
                    ProceduralArmCylinder.localScale = new Vector3(0.11f, armSpanDistance * 0.45f, 0.11f);

                    ProceduralHandPalm.position = bladeTip + (aimRot * gripPosNudge);
                    ProceduralHandPalm.rotation = aimRot * gripWristNudge;
                    ProceduralHandPalm.localScale = new Vector3(
                        0.22f * (1f - 0.10f * squeezeVisual),
                        0.08f * (1f - 0.22f * squeezeVisual),
                        0.26f * (1f - 0.14f * squeezeVisual));
                }
            }
        }

        [HarmonyPatch(typeof(Stick), "OnNetworkPostSpawn")]
        public static class Stick_ArmAndHandVisuals_Patch
        {
            [HarmonyPostfix]
            public static void Postfix(Stick __instance)
            {
                try
                {
                    if (__instance.StickMesh != null)
                    {
                        foreach (var renderer in __instance.StickMesh.GetComponentsInChildren<Renderer>(true))
                        {
                            renderer.enabled = false;
                        }
                    }

                    foreach (var col in __instance.GetComponentsInChildren<Collider>(true))
                    {
                        col.enabled = false;
                    }

                    if (__instance.transform.Find("UltimateArmRig") == null)
                    {
                        GameObject rigRoot = new GameObject("UltimateArmRig");
                        rigRoot.transform.SetParent(__instance.transform, false);
                        rigRoot.transform.localPosition = Vector3.zero;
                        rigRoot.transform.localRotation = Quaternion.identity;
                        rigRoot.transform.localScale = Vector3.one;

                        var controller = rigRoot.AddComponent<CustomArmController>();
                        controller.Stick = __instance;

                        if (UltimateAssetLoader.CustomArmHandPrefab != null)
                        {
                            GameObject customArm = UnityEngine.Object.Instantiate(UltimateAssetLoader.CustomArmHandPrefab, rigRoot.transform);
                            customArm.name = "CustomArmInstance";
                            foreach (var col in customArm.GetComponentsInChildren<Collider>(true))
                                UnityEngine.Object.Destroy(col);

                            UltimateAssetLoader.SmoothMeshNormals(customArm);
                            UltimateAssetLoader.ApplyRuntimeMaterials(customArm, 0.15f, true);

                            controller.CustomArmInstance = customArm.transform;
                            controller.CalibrateCustomArmBounds();
                            if (__instance.Player != null && __instance.Player.PlayerBody != null)
                            {
                                var skinSync = __instance.Player.PlayerBody.GetComponentInChildren<UltimateSkinAndTeamSync>(true);
                                if (skinSync != null) skinSync.ApplyCustomization(force: true);
                            }
                        }
                        else
                        {
                            GameObject armObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                            armObj.name = "UltimateForearm";
                            UnityEngine.Object.Destroy(armObj.GetComponent<Collider>());
                            armObj.transform.SetParent(rigRoot.transform, true);

                            GameObject handObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                            handObj.name = "UltimateHandPalm";
                            UnityEngine.Object.Destroy(handObj.GetComponent<Collider>());
                            handObj.transform.SetParent(rigRoot.transform, false);

                            Shader std = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
                            var armMat = new Material(std) { color = new Color(0.2f, 0.22f, 0.25f) };
                            var handMat = new Material(std) { color = new Color(0.95f, 0.8f, 0.68f) };

                            armObj.GetComponent<MeshRenderer>().material = armMat;
                            handObj.GetComponent<MeshRenderer>().material = handMat;

                            controller.ProceduralArmCylinder = armObj.transform;
                            controller.ProceduralHandPalm = handObj.transform;
                        }
                    }
                }
                catch (Exception ex)
                {
                    UltimateFrisbeePlugin.ModLogger.Error($"Error setting up Arm/Hand visuals: {ex}");
                }
            }
        }

        // =========================================================================
        // ZERO-JITTER HELD DISC CLIENT LOCK & SELF-HEALING DISC VISUALS (Puck)
        // =========================================================================
        public class ClientDiscFollower : MonoBehaviour
        {
            public Puck Disc;
            public Transform CustomDiscVisual;
            public PuckElevationIndicator ElevationIndicator;
            private float _visualSpinAngle = 0f;
            private Vector3 _lastFrameWorldPos = Vector3.zero;
            private float _smoothedWorldSpeed = 0f;
            private float _visualWobble = 0f;
            private bool _wasHeldLastFrame = false;
            public static float GetMinimumCenterHeightForRotation(Quaternion rot)
            {
                Vector3 discNormal = rot * Vector3.up;
                float cosTilt = Mathf.Clamp(Mathf.Abs(discNormal.y), 0f, 1f);
                float sinTilt = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTilt * cosTilt));
                return (UltimateVisualTuning.DiscWorldRadius * sinTilt) + (UltimateVisualTuning.DiscHalfThickness * cosTilt) + 0.01f;
            }
            public void EnsureCustomDiscVisual()
            {
                if (Disc == null) return;

                // Keep vanilla PuckElevationIndicator permanently hidden so it never doubles up with our ground shadow/ring
                if (ElevationIndicator != null && ElevationIndicator.IsVisible)
                {
                    ElevationIndicator.IsVisible = false;
                }

                // If CustomFrisbeePrefab is loaded, ensure it is instantiated on this Puck and vanilla puck mesh is hidden!
                if (UltimateAssetLoader.CustomFrisbeePrefab != null)
                {
                    if (CustomDiscVisual == null)
                    {
                        Transform existing = Disc.transform.Find("CustomFrisbeeMesh");
                        if (existing != null)
                        {
                            CustomDiscVisual = existing;
                        }
                        else
                        {
                            var customDisc = UnityEngine.Object.Instantiate(UltimateAssetLoader.CustomFrisbeePrefab, Disc.transform);
                            customDisc.name = "CustomFrisbeeMesh";
                            foreach (var col in customDisc.GetComponentsInChildren<Collider>(true))
                                UnityEngine.Object.Destroy(col);
                            UltimateAssetLoader.SmoothMeshNormals(customDisc);
                            UltimateAssetLoader.ApplyRuntimeMaterials(customDisc, 0.65f);
                            CustomDiscVisual = customDisc.transform;
                        }
                    }

                    // Disable real-time directional shadow casting on ALL disc renderers so only our straight-down shadow renders,
                    // and hide vanilla puck + PuckElevationIndicator renderers.
                    foreach (var r in Disc.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                        {
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        }

                        if (CustomDiscVisual != null && (r.transform == CustomDiscVisual || r.transform.IsChildOf(CustomDiscVisual)))
                        {
                            if (!r.enabled) r.enabled = true;
                            continue;
                        }

                        if (r.enabled) r.enabled = false;
                    }

                    Disc.transform.localScale = Vector3.one;
                    CustomDiscVisual.localPosition = Vector3.zero;
                    Quaternion wobbleRot = Quaternion.identity;
                    if (_visualWobble > 0.02f)
                    {
                        float t = Time.time * 42f;
                        float amp = _visualWobble * 15f;
                        wobbleRot = Quaternion.Euler(Mathf.Sin(t) * amp, 0f, Mathf.Cos(t * 1.13f) * amp);
                    }
                    CustomDiscVisual.localRotation = wobbleRot * Quaternion.Euler(0f, _visualSpinAngle, 0f) * Quaternion.Euler(UltimateVisualTuning.DiscMeshRotationOffset);
                    CustomDiscVisual.localScale = Vector3.one * UltimateVisualTuning.DiscMeshScale;
                }
                else
                {
                    // Fallback if no custom prefab: flatten vanilla puck into a disc shape & disable angled sun shadow
                    foreach (var r in Disc.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.GetComponentInParent<PuckElevationIndicator>() != null)
                        {
                            if (r.enabled) r.enabled = false;
                            continue;
                        }
                        if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                        {
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                    }
                    Disc.transform.localScale = new Vector3(2.2f, 0.35f, 2.2f);
                }
            }

            public static void ComputeHandGripTransform(Player holder, sbyte throwStyle, out Vector3 discPos, out Quaternion discRot)
            {
                Stick stick = holder.Stick;
                bool isLeft = holder.Handedness != null && holder.Handedness.Value == PlayerHandedness.Left;

                // Check if this player is being viewed in 3rd-Person with our Full-Body Athlete Rig!
                bool isFirstPersonLocal = UltimatePlayerIKBridge.IsLocalPlayerInFirstPerson(holder, holder.PlayerBody);
                UltimatePlayerIKBridge ikBridge = (!isFirstPersonLocal && holder.PlayerBody != null)
                    ? holder.PlayerBody.GetComponentInChildren<UltimatePlayerIKBridge>(false)
                    : null;

                if (ikBridge != null && ikBridge.TryGetVisualHandGrip(out Vector3 palmWorldPos, out Quaternion handAimRot))
                {
                    // 3RD-PERSON VIEW: Lock the disc directly to the 3D Athlete's actual Hand Bone!
                    Vector3 thirdPersonOffset = new Vector3(isLeft ? 0.04f : -0.04f, 0.02f, 0.14f);
                    discPos = palmWorldPos + (handAimRot * thirdPersonOffset);
                    discRot = handAimRot * Quaternion.Euler(UltimateVisualTuning.HeldDiscPitchOffset);
                }
                else
                {
                    // 1ST-PERSON VIEW (or fallback): Use the 1st-person floating arm tip
                    Vector3 bladeTip = UltimateRulesManager.GetHandWorldPosition(stick, out _, out Vector3 shaftDir);

                    Quaternion lookRot = Quaternion.LookRotation(shaftDir, Vector3.up);
                    float wristRoll = stick.BladeAngle * UltimateVisualTuning.WristRollMultiplier;
                    Quaternion handGripRot = lookRot * Quaternion.Euler(0f, 0f, wristRoll);

                    Vector3 localOffset = UltimateVisualTuning.HeldDiscHandOffset;
                    if (isLeft) localOffset.x = -localOffset.x;

                    discPos = bladeTip + (handGripRot * localOffset);
                    discRot = handGripRot * Quaternion.Euler(UltimateVisualTuning.HeldDiscPitchOffset);
                }

                float minY = GetMinimumCenterHeightForRotation(discRot);
                if (discPos.y < minY) discPos.y = minY;
            }

            private static bool _showTunerGUI = false;

            private void Update()
            {
                if (UnityEngine.InputSystem.Keyboard.current != null &&
                    UnityEngine.InputSystem.Keyboard.current.f8Key.wasPressedThisFrame)
                {
                    _showTunerGUI = !_showTunerGUI;
                }

                if (!_showTunerGUI || UnityEngine.InputSystem.Keyboard.current == null) return;

                var kb = UnityEngine.InputSystem.Keyboard.current;
                float step = 0.01f * Time.deltaTime * 8f;
                float rotStep = 25f * Time.deltaTime;

                // Live keyboard nudging while F8 Tuner is open:
                // Arrow Up/Down = Z (Forward/Back along fingers)
                // PageUp/PageDown (or I/K) = Y (Up/Down above fingers)
                // Arrow Left/Right = X (Left/Right toward thumb)
                // [ and ] = Pitch angle of disc in hand
                if (kb.upArrowKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.z += step;
                if (kb.downArrowKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.z -= step;
                if (kb.rightArrowKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.x += step;
                if (kb.leftArrowKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.x -= step;
                if (kb.pageUpKey.isPressed || kb.iKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.y += step;
                if (kb.pageDownKey.isPressed || kb.kKey.isPressed) UltimateVisualTuning.HeldDiscHandOffset.y -= step;
                if (kb.leftBracketKey.isPressed) UltimateVisualTuning.HeldDiscPitchOffset.x -= rotStep;
                if (kb.rightBracketKey.isPressed) UltimateVisualTuning.HeldDiscPitchOffset.x += rotStep;
            }

            private void OnGUI()
            {
                if (!_showTunerGUI) return;

                GUI.Box(new Rect(20, 120, 430, 600), "ULTIMATE VISUAL TUNER (F8 to Hide)");
                int y = 148;

                GUI.Label(new Rect(35, y, 390, 22), "Keys: Arrows = X/Z | I/K (PgUp/Dn) = Y Height | [ / ] = Pitch");
                y += 26;

                Vector3 off = UltimateVisualTuning.HeldDiscHandOffset;
                GUI.Label(new Rect(35, y, 165, 20), $"Disc Offset X: {off.x:F3}");
                off.x = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), off.x, -0.35f, 0.35f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Disc Offset Y: {off.y:F3}");
                off.y = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), off.y, -0.25f, 0.35f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Disc Offset Z: {off.z:F3}");
                off.z = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), off.z, -0.10f, 0.60f);
                UltimateVisualTuning.HeldDiscHandOffset = off;
                y += 24;

                Vector3 pitch = UltimateVisualTuning.HeldDiscPitchOffset;
                GUI.Label(new Rect(35, y, 165, 20), $"Disc Pitch X: {pitch.x:F1}°");
                pitch.x = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), pitch.x, -60f, 45f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Disc Roll Z: {pitch.z:F1}°");
                pitch.z = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), pitch.z, -45f, 45f);
                UltimateVisualTuning.HeldDiscPitchOffset = pitch;
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Horiz Reach: {UltimateVisualTuning.ArmHorizontalCompression:F2}");
                UltimateVisualTuning.ArmHorizontalCompression = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ArmHorizontalCompression, 0.35f, 1.0f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Max Horiz (m): {UltimateVisualTuning.ArmMaxHorizontalReach:F2}");
                UltimateVisualTuning.ArmMaxHorizontalReach = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ArmMaxHorizontalReach, 0.50f, 1.60f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Vert/High Reach: {UltimateVisualTuning.ArmVerticalMultiplier:F2}");
                UltimateVisualTuning.ArmVerticalMultiplier = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ArmVerticalMultiplier, 0.80f, 2.00f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Arm Length: {UltimateVisualTuning.ArmLengthMultiplier:F2}");
                UltimateVisualTuning.ArmLengthMultiplier = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ArmLengthMultiplier, 0.30f, 1.20f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Arm Thickness: {UltimateVisualTuning.ArmThicknessMultiplier:F2}");
                UltimateVisualTuning.ArmThicknessMultiplier = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ArmThicknessMultiplier, 0.5f, 2.5f);
                y += 28;

                Vector3 armRot = UltimateVisualTuning.ArmRotationOffset;
                GUI.Label(new Rect(35, y, 165, 20), $"Arm Rot X: {armRot.x:F1}°");
                armRot.x = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), armRot.x, -180f, 180f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Arm Rot Y: {armRot.y:F1}°");
                armRot.y = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), armRot.y, -180f, 180f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Arm Rot Z: {armRot.z:F1}°");
                armRot.z = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), armRot.z, -180f, 180f);
                UltimateVisualTuning.ArmRotationOffset = armRot;
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Knuckle _1: {UltimateVisualTuning.FingerKnuckleCurlDeg:F1}°");
                UltimateVisualTuning.FingerKnuckleCurlDeg = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.FingerKnuckleCurlDeg, -25f, 35f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Mid Joint _2: {UltimateVisualTuning.FingerMidCurlDeg:F1}°");
                UltimateVisualTuning.FingerMidCurlDeg = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.FingerMidCurlDeg, -15f, 55f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Tip Joint _3: {UltimateVisualTuning.FingerTipCurlDeg:F1}°");
                UltimateVisualTuning.FingerTipCurlDeg = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.FingerTipCurlDeg, -15f, 65f);
                y += 24;

                GUI.Label(new Rect(35, y, 165, 20), $"Thumb Curl: {UltimateVisualTuning.ThumbCurlDeg:F1}°");
                UltimateVisualTuning.ThumbCurlDeg = GUI.HorizontalSlider(new Rect(205, y + 4, 215, 20), UltimateVisualTuning.ThumbCurlDeg, -30f, 35f);
                y += 24;

                string codeSnippet = $"HReach={UltimateVisualTuning.ArmHorizontalCompression:F2}f | MaxH={UltimateVisualTuning.ArmMaxHorizontalReach:F2}f | VMult={UltimateVisualTuning.ArmVerticalMultiplier:F2}f | ArmLen={UltimateVisualTuning.ArmLengthMultiplier:F2}f";
                GUI.TextField(new Rect(35, y, 395, 22), codeSnippet);
            }

            private void LateUpdate()
            {
                if (Disc == null) return;

                bool isReplayDisc = Disc.IsReplay != null && Disc.IsReplay.Value;

                ulong discNetId = (Disc.NetworkObject != null) ? Disc.NetworkObjectId : 0UL;
                ulong holderId = ulong.MaxValue;
                sbyte syncedStyle = UltimateNetworkSync.ClientSyncedThrowStyle;
                float syncedWobble = UltimateNetworkSync.ClientSyncedFlightWobble;

                if (!isReplayDisc)
                {
                    if (UltimateNetworkSync.ClientDiscStates.TryGetValue(discNetId, out var syncEntry))
                    {
                        holderId = syncEntry.HolderClientId;
                        syncedStyle = syncEntry.ThrowStyle;
                        syncedWobble = syncEntry.FlightWobble;
                    }
                    else if (!UltimateRulesManager.IsWarmup)
                    {
                        holderId = UltimateNetworkSync.ClientSyncedHolderId;
                    }
                }

                

                bool isHeld = (holderId != ulong.MaxValue && MonoBehaviourSingleton<PlayerManager>.Instance != null);

                float dt = Mathf.Max(0.0001f, Time.deltaTime);
                float instantSpeed = Vector3.Distance(Disc.transform.position, _lastFrameWorldPos) / dt;
                _lastFrameWorldPos = Disc.transform.position;
                _smoothedWorldSpeed = Mathf.Lerp(_smoothedWorldSpeed, instantSpeed, Mathf.Clamp01(dt * 12f));

                float minY = GetMinimumCenterHeightForRotation(Disc.transform.rotation);
                bool isAirborne = !isHeld && (Disc.transform.position.y > minY + 0.03f);

                if (!isHeld && (isAirborne || _smoothedWorldSpeed > 0.25f))
                {
                    if (isHeld)
                    {
                        _visualSpinAngle = 0f;
                        _smoothedWorldSpeed = 0f;
                        _visualWobble = 0f;
                    }
                    else
                    {
                        if (_wasHeldLastFrame)
                        {
                            _visualWobble = syncedWobble;
                        }
                        else if (isAirborne)
                        {
                            _visualWobble = Mathf.MoveTowards(_visualWobble, 0f, dt * 0.28f);
                        }
                        else
                        {
                            _visualWobble = 0f;
                        }
                    }
                    _wasHeldLastFrame = isHeld;
                    sbyte spinSign = syncedStyle == 0 ? (sbyte)1 : syncedStyle;
                    float speedFactor = isAirborne
                        ? Mathf.Clamp01(Mathf.Max(0.45f, _smoothedWorldSpeed / 15f))
                        : Mathf.Clamp01(_smoothedWorldSpeed / 10f);

                    float spinDegPerSec = Mathf.Lerp(540f, 1600f, speedFactor) * spinSign;
                    _visualSpinAngle = (_visualSpinAngle + spinDegPerSec * Time.deltaTime) % 360f;
                }
                else if (isHeld)
                {
                    _visualSpinAngle = 0f;
                    _smoothedWorldSpeed = 0f;
                }

                EnsureCustomDiscVisual();

                if (!isHeld)
                {
                    if (Disc.transform.position.y < minY)
                    {
                        Vector3 p = Disc.transform.position;
                        p.y = minY;
                        Disc.transform.position = p;
                    }
                    UpdateGroundShadow(false); 
                    return;
                }

                Player holder = MonoBehaviourSingleton<PlayerManager>.Instance.GetPlayerByClientId(holderId);
                if (holder == null || !holder.IsCharacterSpawned || holder.Stick == null || holder.PlayerBody == null)
                {
                    UpdateGroundShadow(false);
                    return;
                }

                if (ElevationIndicator != null && ElevationIndicator.IsVisible)
                {
                    ElevationIndicator.IsVisible = false;
                }

                ComputeHandGripTransform(holder, syncedStyle, out Vector3 gripPos, out Quaternion discRot);

                Disc.transform.SetPositionAndRotation(gripPos, discRot);
                if (NetworkRoles.IsServer && Disc.Rigidbody != null)
                {
                    Disc.Rigidbody.position = gripPos;
                    Disc.Rigidbody.rotation = discRot;
                }
                UpdateGroundShadow(true);
            }
            
        // --- NATURAL STRAIGHT-DOWN CIRCULAR SHADOW ---
        private static Texture2D _sharedShadowTex;
        private static Mesh _sharedShadowMesh;

        private GameObject _groundShadowObj;
        private MeshRenderer _groundShadowRenderer;
        private Material _groundShadowMat;

        private static Texture2D GetOrCreateShadowTexture()
        {
            if (_sharedShadowTex != null) return _sharedShadowTex;

            const int size = 128;
            _sharedShadowTex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            _sharedShadowTex.wrapMode = TextureWrapMode.Clamp;

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    // Soft natural penumbra: solid core fading smoothly to 0 before the mesh edge
                    float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.38f, 0.96f, dist));
                    _sharedShadowTex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            _sharedShadowTex.Apply();
            return _sharedShadowTex;
        }

        // Procedural 36-sided flat circular disc mesh (diameter = 1.0, facing +Y) with radial vertex-alpha feathering.
        // Guarantees a smooth, natural circular shadow even if a shader ignores textures or vertex colors.
        private static Mesh GetOrCreateSoftShadowMesh()
        {
            if (_sharedShadowMesh != null) return _sharedShadowMesh;

            const int segments = 36;
            const float innerRadius = 0.28f; // Solid umbra core (56% of diameter)
            const float outerRadius = 0.50f; // Outer penumbra edge (100% of diameter)

            int vertCount = 1 + segments * 2;
            Vector3[] verts = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            Vector2[] uvs = new Vector2[vertCount];
            Color[] colors = new Color[vertCount];

            // Center vertex
            verts[0] = Vector3.zero;
            normals[0] = Vector3.up;
            uvs[0] = new Vector2(0.5f, 0.5f);
            colors[0] = new Color(1f, 1f, 1f, 1f);

            for (int i = 0; i < segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                int innerIdx = 1 + i;
                verts[innerIdx] = new Vector3(cos * innerRadius, 0f, sin * innerRadius);
                normals[innerIdx] = Vector3.up;
                uvs[innerIdx] = new Vector2(0.5f + cos * (innerRadius / outerRadius) * 0.5f, 0.5f + sin * (innerRadius / outerRadius) * 0.5f);
                colors[innerIdx] = new Color(1f, 1f, 1f, 0.88f);

                int outerIdx = 1 + segments + i;
                verts[outerIdx] = new Vector3(cos * outerRadius, 0f, sin * outerRadius);
                normals[outerIdx] = Vector3.up;
                uvs[outerIdx] = new Vector2(0.5f + cos * 0.5f, 0.5f + sin * 0.5f);
                colors[outerIdx] = new Color(1f, 1f, 1f, 0f);
            }

            // Inner fan (segments * 3) + outer feathered skirt (segments * 6)
            int[] tris = new int[segments * 9];
            int t = 0;
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                int inCur = 1 + i;
                int inNext = 1 + next;
                int outCur = 1 + segments + i;
                int outNext = 1 + segments + next;

                // Winding faces +Y (visible from above)
                tris[t++] = 0;
                tris[t++] = inNext;
                tris[t++] = inCur;

                tris[t++] = inCur;
                tris[t++] = outNext;
                tris[t++] = outCur;

                tris[t++] = inCur;
                tris[t++] = inNext;
                tris[t++] = outNext;
            }

            _sharedShadowMesh = new Mesh();
            _sharedShadowMesh.name = "UltimateSoftShadowDiscMesh";
            _sharedShadowMesh.vertices = verts;
            _sharedShadowMesh.normals = normals;
            _sharedShadowMesh.uv = uvs;
            _sharedShadowMesh.colors = colors;
            _sharedShadowMesh.triangles = tris;
            _sharedShadowMesh.RecalculateBounds();
            return _sharedShadowMesh;
        }

        private void EnsureGroundShadow()
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer || _groundShadowObj != null) return;

            _groundShadowObj = new GameObject("UltimateDiscGroundShadow");

            MeshFilter mf = _groundShadowObj.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateSoftShadowMesh();

            _groundShadowRenderer = _groundShadowObj.AddComponent<MeshRenderer>();
            _groundShadowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _groundShadowRenderer.receiveShadows = false;

            Shader shadowShader = Shader.Find("Sprites/Default")
                               ?? Shader.Find("Universal Render Pipeline/Unlit")
                               ?? Shader.Find("Universal Render Pipeline/Particles/Unlit")
                               ?? Shader.Find("Particles/Standard Unlit");

            if (shadowShader != null)
            {
                Texture2D shadowTex = GetOrCreateShadowTexture();
                _groundShadowMat = new Material(shadowShader);

                // Bind BOTH _BaseMap (URP) and _MainTex (Built-in/Sprites) so the circular gradient always applies
                _groundShadowMat.mainTexture = shadowTex;
                if (_groundShadowMat.HasProperty("_BaseMap")) _groundShadowMat.SetTexture("_BaseMap", shadowTex);
                if (_groundShadowMat.HasProperty("_MainTex")) _groundShadowMat.SetTexture("_MainTex", shadowTex);

                Color initCol = new Color(0f, 0f, 0f, 0.65f);
                _groundShadowMat.color = initCol;
                if (_groundShadowMat.HasProperty("_BaseColor")) _groundShadowMat.SetColor("_BaseColor", initCol);
                if (_groundShadowMat.HasProperty("_Color")) _groundShadowMat.SetColor("_Color", initCol);

                // Full URP transparent pipeline setup
                if (_groundShadowMat.HasProperty("_Surface")) _groundShadowMat.SetFloat("_Surface", 1f);
                if (_groundShadowMat.HasProperty("_Blend")) _groundShadowMat.SetFloat("_Blend", 0f);
                if (_groundShadowMat.HasProperty("_AlphaClip")) _groundShadowMat.SetFloat("_AlphaClip", 0f);
                if (_groundShadowMat.HasProperty("_SrcBlend")) _groundShadowMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (_groundShadowMat.HasProperty("_DstBlend")) _groundShadowMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (_groundShadowMat.HasProperty("_ZWrite")) _groundShadowMat.SetFloat("_ZWrite", 0f);
                _groundShadowMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _groundShadowMat.SetOverrideTag("RenderType", "Transparent");
                _groundShadowMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

                _groundShadowRenderer.material = _groundShadowMat;
            }
        }

        private void UpdateGroundShadow(bool isHeld)
        {
            if (UltimateFrisbeePlugin.IsHeadlessServer || Disc == null) return;
            EnsureGroundShadow();
            if (_groundShadowObj == null) return;

            bool shouldShow = Disc.gameObject.activeInHierarchy;
            if (_groundShadowObj.activeSelf != shouldShow)
            {
                _groundShadowObj.SetActive(shouldShow);
            }
            if (!shouldShow) return;

            float groundY = Level_GrassStadiumSetup_Patch.VisualGroundSurfaceY;
            Vector3 discPos = Disc.transform.position;
            float height = Mathf.Max(0f, discPos.y - groundY);

            // Sit 1.6cm above the grass (above painted lines, below resting discs)
            _groundShadowObj.transform.position = new Vector3(discPos.x, groundY + 0.016f, discPos.z);

            // Natural elliptical foreshortening when the disc is tilted/bladed
            Vector3 discUp = Disc.transform.up;
            float flatness = Mathf.Clamp01(Mathf.Abs(discUp.y));
            Vector3 horizTilt = new Vector3(discUp.x, 0f, discUp.z);
            float yaw = (horizTilt.sqrMagnitude > 0.0001f)
                ? Mathf.Atan2(horizTilt.x, horizTilt.z) * Mathf.Rad2Deg
                : Disc.transform.eulerAngles.y;

            // Mesh already lies flat in XZ facing +Y
            _groundShadowObj.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            // Widens and softens gently with altitude while staying clearly readable on high throws
            float heightT = Mathf.Clamp01(height / 16f);
            float majorDiameter = Mathf.Lerp(0.58f, 1.32f, heightT);
            float minorDiameter = majorDiameter * Mathf.Lerp(0.52f, 1.0f, flatness);
            _groundShadowObj.transform.localScale = new Vector3(majorDiameter, 1f, minorDiameter);

            if (_groundShadowMat != null)
            {
                float alpha = Mathf.Lerp(0.76f, 0.36f, heightT);
                if (isHeld) alpha *= 0.60f;
                Color col = new Color(0f, 0f, 0f, alpha);
                _groundShadowMat.color = col;
                if (_groundShadowMat.HasProperty("_BaseColor")) _groundShadowMat.SetColor("_BaseColor", col);
                if (_groundShadowMat.HasProperty("_Color")) _groundShadowMat.SetColor("_Color", col);
            }
        }

        private void OnDisable()
        {
            if (_groundShadowObj != null) _groundShadowObj.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_groundShadowObj != null) UnityEngine.Object.Destroy(_groundShadowObj);
            if (_groundShadowMat != null) UnityEngine.Object.Destroy(_groundShadowMat);
        }

        [HarmonyPatch(typeof(Puck), "OnNetworkPostSpawn")]
        public static class Puck_DiscSetup_Patch
        {
            private static readonly FieldInfo _indicatorField = AccessTools.Field(typeof(Puck), "verticalityIndicator");
            private static readonly FieldInfo _maxDistField = AccessTools.Field(typeof(PuckElevationIndicator), "maximumDistance");

            [HarmonyPostfix]
            public static void Postfix(Puck __instance)
            {
                UltimateNetworkSync.EnsureRegistered();

                if (__instance.StickCollider != null)
                {
                    __instance.StickCollider.enabled = false;
                }

                if (__instance.IceCollider != null && MonoBehaviourSingleton<PlayerManager>.Instance != null)
                {
                    foreach (var p in MonoBehaviourSingleton<PlayerManager>.Instance.GetPlayers(true))
                    {
                        if (p.PlayerBody != null)
                        {
                            foreach (var bodyCol in p.PlayerBody.GetComponentsInChildren<Collider>(true))
                            {
                                Physics.IgnoreCollision(__instance.IceCollider, bodyCol, true);
                                // Let the Frisbee fly freely through/over the sideline fences for Outside-In (OI) curves!
                                Level_GrassStadiumSetup_Patch.IgnoreFenceCollisionsForDisc(__instance);
                            }
                        }
                    }
                }

                var indicator = _indicatorField?.GetValue(__instance) as PuckElevationIndicator;
                if (indicator != null)
                {
                    indicator.IsVisible = false;
                }

                var follower = __instance.GetComponent<ClientDiscFollower>();
                if (follower == null)
                {
                    follower = __instance.gameObject.AddComponent<ClientDiscFollower>();
                }
                follower.Disc = __instance;
                follower.ElevationIndicator = indicator;
                follower.EnsureCustomDiscVisual();
            }
        }

        [HarmonyPatch(typeof(Puck), "OnNetworkDespawn")]
        public static class Puck_OnNetworkDespawn_Cleanup_Patch
        {
            [HarmonyPrefix]
            public static void Prefix(Puck __instance)
            {
                if (__instance == null) return;

                // Never let a replay puck despawn wipe live possession!
                if (__instance.IsReplay != null && __instance.IsReplay.Value) return;

                ulong discNetId = (__instance.NetworkObject != null) ? __instance.NetworkObjectId : 0UL;
                UltimateNetworkSync.OnDiscDespawned(discNetId);

                Player despawnedHolder = null;
                if (UltimateRulesManager.DiscStates.TryGetValue(__instance, out var ds))
                {
                    despawnedHolder = ds.Holder;
                    UltimateRulesManager.DiscStates.Remove(__instance);
                }

                if (NetworkRoles.IsServer)
                {
                    if (despawnedHolder == null && !UltimateRulesManager.IsWarmup && UltimateRulesManager.Holder != null)
                    {
                        despawnedHolder = UltimateRulesManager.Holder;
                    }

                    if (despawnedHolder != null)
                    {
                        if (despawnedHolder.PlayerBody != null)
                        {
                            despawnedHolder.PlayerBody.Server_Unfreeze();
                        }

                        UltimateRulesManager.ClearPivotAnchor(despawnedHolder.OwnerClientId);

                        if (UltimateRulesManager.WindupTrackers.TryGetValue(despawnedHolder.OwnerClientId, out var tracker))
                        {
                            tracker.Reset();
                        }

                        if (UltimateRulesManager.Holder == despawnedHolder)
                        {
                            UltimateRulesManager.Holder = null;
                            UltimateRulesManager.IsHolderPivotLocked = false;
                        }

                        // Notify all clients so they immediately exit the held-disc state
                        UltimateNetworkSync.ServerBroadcastHolderState(null, 0, __instance);
                    }
                }
            }
        }
    }
}
