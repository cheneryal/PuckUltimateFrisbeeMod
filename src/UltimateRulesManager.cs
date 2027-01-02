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
    // ULTIMATE FRISBEE RULES, MOTION THROWING & STATE ENGINE
    // =========================================================================
    public enum UltimateThrowType : byte
    {
        Backhand = 0,
        Forehand = 1,
        Hammer = 2,
        Scoober = 3
    }

    public static class UltimateRulesManager
    {
        // Regulation Ultimate Field Dimensions (100m long x 37m wide, 18m deep Endzones)
        public static float FieldHalfLength = 50.0f;
        public static float EndzoneZThreshold = 32.0f;
        public static float FieldHalfWidth = 18.5f;
        public static float BrickMarkZ = 14.0f;
        public static float MarkerRadius = 4.5f;
        public static float DoubleTeamRadius = 4.5f;           // Matches MarkerRadius so there is no unpoliced gap
        public static float DoubleTeamGuardOtherRadius = 2.5f; // Tighter exemption when genuinely guarding another cutter
        public static float DoubleTeamPushSpeed = 14.0f;       // Firm outward push out of the double-team perimeter
        public static float DoubleTeamResetGrace = 1.0f;       // Keeps stall pinned at 0 for 1s after double team clears
        public static float DiscSpaceRadius = 1.65f;      // Min horizontal center-to-center distance (~1 disc space between torsos)
        public static float DiscSpacePushSpeed = 7.5f;    // Smooth radial separation speed so catches/pivots don't teleport defenders
        public static float MarkBlockHandRadius = 0.50f;  // Slightly tighter handblock radius on point-blank mark blocks

        // Momentum Carry-Over ("2-3 Step Grace Period") after catching on the run
        public static float CatchMomentumGraceDuration = 0.65f;
        public static float CatchMomentumDecelRate = 13.5f;
        public static bool IsHolderPivotLocked = false;
        public static Vector3 CatchInitialSpot = Vector3.zero;
        public static bool CaughtInCentralZone = false;

        // Active Pivot Stepping / Lunge around the planted pivot foot
        public static float PivotMaxRadius = 0.85f;
        public static float PivotLungeSpeed = 4.4f;
        public static Vector3 PivotAnchorPos = Vector3.zero;
        public static readonly Dictionary<ulong, Vector3> PlayerPivotAnchors = new Dictionary<ulong, Vector3>();

        // Possession & Disc State
        public static Player Holder = null;
        public static Player GoalCelebrationHolder = null;
        public static Puck GoalCelebrationDisc = null;
        public static Player LastThrower = null;
        public static Player SecondLastThrower = null;
        public static PlayerTeam OffensiveTeam = PlayerTeam.None;
        public static PlayerTeam PullingTeam = PlayerTeam.Blue;
        public static bool IsPullPlay = false;
        public static bool IsCurrentThrowPull = false;
        public static bool IsDiscInFlight = false;
        public static UltimateThrowType ActiveFlightThrowType = UltimateThrowType.Backhand;
        public static bool IsDiscTumblingOnGround = false;
        public static float ActiveFlightSpinSign = 1f;
        public static float ActiveFlightWobble = 0f;
        public static float FirstGroundTouchTime = 0f;
        public static bool WasTippedInFlight = false;
        public static bool WasDefensiveBlock = false;
        public static Player LastDeflector = null;
        public static float LastDeflectionTime = 0f;
        public static GamePhase LastObservedPhase = GamePhase.None;
        public static PlayerTeam LastTurnoverTeam = PlayerTeam.None;

        // Out-of-Bounds Crossing Tracking
        public static Vector3 LastInBoundsFlightPos = Vector3.zero;
        public static bool WentOutOfBoundsInFlight = false;

        // Timers, Stall Count & Double-Team Tracking
        public static float CatchTime = 0f;
        public static float ReleaseTime = 0f;
        public static float StallCount = 0f;
        public static float StallDuration = 10.0f;
        public static int LastStallAnnounced = 0;
        public static Player ActiveMarker = null;
        public static float LastDoubleTeamWarningTime = 0f;
        public static float DoubleTeamPenaltyUntil = 0f;
        public static bool IsDoubleTeamActive = false;

        // Pre-Stall / Delay of Game Tracking
        public static float DiscStationaryStartTime = 0f;
        public static int LastPreStallAnnounced = 0;
        public static int LastPullHoldAnnounced = 0;
        public static float PreStallDuration = 12.0f;
        public static float PullPreStallDuration = 15.0f;
        public static bool IsDiscForceGrounded = false;
        public static Vector3 ForcedGroundSpot = Vector3.zero;
        public static float GroundPickupUnlockTime = 0f;

        public static bool TryGetPivotAnchor(ulong clientId, out Vector3 anchor)
        {
            return PlayerPivotAnchors.TryGetValue(clientId, out anchor);
        }

        public static void SetPivotAnchor(ulong clientId, Vector3 anchor)
        {
            PlayerPivotAnchors[clientId] = anchor;
            PivotAnchorPos = anchor;
        }

        public static void ClearPivotAnchor(ulong clientId)
        {
            PlayerPivotAnchors.Remove(clientId);
        }

        public static float GetPivotExtension01(Player holder)
        {
            if (holder == null || holder.PlayerBody == null) return 0f;
            if (!PlayerPivotAnchors.TryGetValue(holder.OwnerClientId, out Vector3 anchor)) return 0f;
            Vector3 d = holder.PlayerBody.transform.position - anchor;
            d.y = 0f;
            return Mathf.Clamp01(d.magnitude / Mathf.Max(0.1f, PivotMaxRadius));
        }

        // Per-Disc state so multiple discs in Warmup can fly, tumble, and be held independently
        public class DiscFlightState
        {
            public Player Holder = null;
            public Player LastThrower = null;
            public Player SecondLastThrower = null;
            public bool IsDiscInFlight = false;
            public bool IsDiscTumblingOnGround = false;
            public UltimateThrowType ActiveFlightThrowType = UltimateThrowType.Backhand;
            public float ActiveFlightSpinSign = 1f;
            public float ActiveFlightWobble = 0f;
            public float FirstGroundTouchTime = 0f;
            public bool WasTippedInFlight = false;
            public bool WasDefensiveBlock = false;
            public Player LastDeflector = null;
            public float LastDeflectionTime = 0f;
            public float CatchTime = 0f;
            public float ReleaseTime = 0f;
            public Vector3 LastInBoundsFlightPos = Vector3.zero;
            public bool WentOutOfBoundsInFlight = false;
            public bool IsHolderPivotLocked = false;
            public Vector3 CatchInitialSpot = Vector3.zero;
            public Vector3 PivotAnchorPos = Vector3.zero;
            public bool CaughtInCentralZone = false;
            public bool IsDiscForceGrounded = false;
            public Vector3 ForcedGroundSpot = Vector3.zero;
            public float GroundPickupUnlockTime = 0f;
            public Vector3 ReleaseOrigin = Vector3.zero;
            public Vector3 PrevFlightPos = Vector3.zero;
            public float PeakSpeedMs = 0f;
            public float MaxHeightY = 0f;
            public bool IsAutoPass = false;
            public bool WarmupTelemetrySent = false;
            public float InitialReleaseWobble = 0f;
            public ulong DiscGolfOwnerClientId = ulong.MaxValue;
            public int WarmupRallyStreak = 0;
            public bool IsJackpotDisc = false;
            public bool WasJackpotDouble = false;

            // Disc golf in the park (UltimateGolfPhysics)
            public bool GolfTracked = false;
            public Vector3 GolfFrom = Vector3.zero;
            public Vector3 GolfDry = Vector3.zero;      // the last playable ground it flew over
            public bool GolfDropping = false;
            public int GolfTree = -1;
            public uint GolfLuck = 1;
            public float GolfSlowFor = 0f;
            public float GolfFieldDrag = 0f;            // the drag it has on the field
        }

        public static readonly Dictionary<Puck, DiscFlightState> DiscStates = new Dictionary<Puck, DiscFlightState>();

        public static DiscFlightState GetDiscState(Puck disc)
        {
            if (disc == null) return new DiscFlightState();
            if (!DiscStates.TryGetValue(disc, out var state))
            {
                state = new DiscFlightState();
                DiscStates[disc] = state;
            }
            return state;
        }

        public static float SprintStaminaDrainMultiplier = 0.25f;

        public static Vector3 GetHandWorldPosition(Stick stick, out Vector3 shoulderAnchor, out Vector3 shaftDir)
        {
            if (stick == null)
            {
                shoulderAnchor = Vector3.zero;
                shaftDir = Vector3.forward;
                return Vector3.zero;
            }

            Player ownerPlayer = stick.Player;
            PlayerBody body = stick.PlayerBody != null ? stick.PlayerBody : (ownerPlayer != null ? ownerPlayer.PlayerBody : null);
            bool isLeft = ownerPlayer != null && ownerPlayer.Handedness == PlayerHandedness.Left;

            Vector3 rawBladeTip = stick.BladeHandlePosition;
            Vector3 rawShaftStart = stick.ShaftHandlePosition;

            if (body != null)
            {
                Vector3 shoulderWorld = body.transform.TransformPoint(new Vector3(isLeft ? -0.28f : 0.28f, 0.52f, 0.06f));
                shoulderAnchor = Vector3.Lerp(rawShaftStart, shoulderWorld, 0.65f);
            }
            else
            {
                shoulderAnchor = rawShaftStart;
            }

            Vector3 rawDelta = rawBladeTip - shoulderAnchor;

            Vector3 horizDelta = new Vector3(rawDelta.x, 0f, rawDelta.z);
            float horizDist = horizDelta.magnitude;
            if (horizDist > 0.001f)
            {
                float compressedHoriz = Mathf.Min(
                    horizDist * UltimateVisualTuning.ArmHorizontalCompression,
                    UltimateVisualTuning.ArmMaxHorizontalReach
                );
                horizDelta = (horizDelta / horizDist) * compressedHoriz;
            }

            float vertDelta = rawDelta.y * UltimateVisualTuning.ArmVerticalMultiplier;

            Vector3 rawShaftVec = rawBladeTip - rawShaftStart;
            if (rawShaftVec.sqrMagnitude > 0.01f)
            {
                Vector3 rawShaftDir = rawShaftVec.normalized;
                if (rawShaftDir.y > 0.05f)
                {
                    vertDelta += rawShaftDir.y * 0.45f * UltimateVisualTuning.ArmVerticalMultiplier;
                }
            }
            
            float aimPitchX = 0f;
                if (NetworkRoles.IsServer && ownerPlayer != null && ownerPlayer.PlayerInput != null)
                {
                    aimPitchX = ownerPlayer.PlayerInput.StickRaycastOriginAngleInput.ServerValue.x;
                }
                else if (ownerPlayer != null && ownerPlayer.IsLocalPlayer && ownerPlayer.PlayerInput != null)
                {
                    aimPitchX = ownerPlayer.PlayerInput.StickRaycastOriginAngleInput.ClientValue.x;
                }
                else if (rawShaftVec.sqrMagnitude > 0.001f)
                {
                    // B1692: StickRaycastOriginAngleInput is server-only for remote players; derive pitch from replicated stick shaft
                    Vector3 shaftNorm = rawShaftVec.normalized;
                    aimPitchX = -Mathf.Asin(Mathf.Clamp(shaftNorm.y, -1f, 1f)) * Mathf.Rad2Deg;
                }

                if (aimPitchX < 0f)
                {
                    float overheadFactor = Mathf.Clamp01(-aimPitchX / 30f);
                    vertDelta += overheadFactor * 0.55f * UltimateVisualTuning.ArmVerticalMultiplier;
                    horizDelta *= Mathf.Lerp(1.0f, 0.78f, overheadFactor);
                }
            

            Vector3 finalDelta = new Vector3(horizDelta.x, vertDelta, horizDelta.z);
            if (finalDelta.sqrMagnitude < 0.005f)
            {
                shaftDir = body != null ? body.transform.forward : stick.transform.forward;
                return shoulderAnchor + shaftDir * 0.55f;
            }

            shaftDir = finalDelta.normalized;
            return shoulderAnchor + finalDelta;
        }

        public static Vector3 GetHandWorldPosition(Stick stick)
        {
            return GetHandWorldPosition(stick, out _, out _);
        }

        public static Vector3 LastDiscFramePos = Vector3.zero;

        public static PlayerTeam GetTeam(Player player)
        {
            if (player == null) return PlayerTeam.None;
            return player.Team;
        }

        public static bool AreOpponents(Player a, Player b)
        {
            PlayerTeam teamA = GetTeam(a);
            PlayerTeam teamB = GetTeam(b);
            return (teamA == PlayerTeam.Blue && teamB == PlayerTeam.Red) ||
                   (teamA == PlayerTeam.Red && teamB == PlayerTeam.Blue);
        }

        // Motion-Based LMB Throw Trackers per Player
        public static Dictionary<ulong, ThrowMotionTracker> WindupTrackers = new Dictionary<ulong, ThrowMotionTracker>();

        public static object ActiveGameModeInstance = null;
        private static MethodInfo _scoreGoalMethod;

        public class ThrowMotionTracker
        {
            // Live-tunable effort multiplier (1.0 = realistic default, >1.0 = requires harder whip, <1.0 = easier)
            public static float WhipEffortScale = 0.90f;

            // Live-tunable swing-to-release direction influence (lateral side vector on release)
            public static float SwingSideInfluence = 0.90f;      // Higher = stronger pull along lateral swing
            public static float MaxSwingDeflectionDeg = 42.0f;   // Max horizontal release angle offset from aim
            public static float SwingDirectionDeadzone = 0.35f;  // Ignores tiny hand jitter below this m/s

            // Peak hold grace windows so normal aim-and-release timing (and network ping)
            // never collapses a mid-range throw into a soft floater.
            private const float WhipPeakHoldSeconds = 0.18f;
            private const float WhipPostHoldDecayRate = 1.85f;
            private const float TravelPeakHoldSeconds = 0.24f;
            private const float TravelPostHoldDecayRate = 0.55f;
            private const float SwingPeakHoldSeconds = 0.11f;

            public bool IsArmed = false;
            public bool RequireFreshLmbPress = false;
            public float ArmStartTime = 0f;

            public bool HasCommittedOverhead = false;
            public UltimateThrowType CommittedOverheadType = UltimateThrowType.Hammer;

            public Vector3 PrevLocalHand = Vector3.zero;
            public Vector3 PrevWorldHandPos = Vector3.zero;
            public Vector3 PrevBodyPos = Vector3.zero;
            public Vector3 SmoothedLocalVel = Vector3.zero;
            public Vector3 PrevSmoothedLocalVel = Vector3.zero;
            public Vector3 SmoothedHorizWorldVel = Vector3.zero;
            public Vector3 SmoothedReleaseSwingVel = Vector3.zero;
            public Vector3 ReleaseSwingVector = Vector3.zero;
            public Vector2 PrevStickAngle = Vector2.zero;
            public float SmoothedAngularSpeed = 0f;
            public float PrevBladeAngle = 0f;

            public float StrokeDistance = 0f;
            public float PeakTravel = 0f;
            public float CoilSweepDeg = 0f;
            public float PeakCoil = 0f;
            public float PeakWhip = 0f;
            public float PeakAngularWhip = 0f;
            public float SmoothedOffPlane = 0f;
            public float SmoothedJerk = 0f;
            public float EstimatedWobble = 0f;
            public float VerticalReleaseVel = 0f;

            private Vector3 _deepestCoilHand = Vector3.zero;
            private Vector2 _deepestCoilAngle = Vector2.zero;
            private float _lastWhipPeakTime = -999f;
            private float _lastAngularWhipPeakTime = -999f;
            private float _lastTravelPeakTime = -999f;
            private float _lastSwingPeakTime = -999f;
            private float _lastOverheadActiveTime = -999f;
            private UltimateThrowType _lastThrowType = UltimateThrowType.Backhand;

            public void OnCatchOrPickup(Player holder)
            {
                Reset();
                bool lmbHeldOnCatch = holder != null &&
                                      UltimateDiveMod.ClientThrowClutchHeld.TryGetValue(holder.OwnerClientId, out bool held) &&
                                      held;
                RequireFreshLmbPress = lmbHeldOnCatch;
            }

            public void CancelArm()
            {
                Reset();
                RequireFreshLmbPress = true;
            }

            public void BeginArm(PlayerBody body, Stick stick, Vector2 stickAngle, float bladeAngle, UltimateThrowType throwType)
            {
                Reset();
                IsArmed = true;
                ArmStartTime = Time.time;
                _lastThrowType = throwType;

                if (throwType == UltimateThrowType.Hammer || throwType == UltimateThrowType.Scoober)
                {
                    HasCommittedOverhead = true;
                    CommittedOverheadType = throwType;
                    _lastOverheadActiveTime = Time.time;
                }

                if (body != null && stick != null)
                {
                    Vector3 worldHand = GetHandWorldPosition(stick);
                    PrevWorldHandPos = worldHand;
                    PrevBodyPos = body.transform.position;
                    PrevLocalHand = body.transform.InverseTransformPoint(worldHand);
                }
                _deepestCoilHand = PrevLocalHand;
                PrevStickAngle = stickAngle;
                _deepestCoilAngle = stickAngle;
                PrevBladeAngle = bladeAngle;
                _lastWhipPeakTime = Time.time;
                _lastAngularWhipPeakTime = Time.time;
                _lastTravelPeakTime = Time.time;
                _lastSwingPeakTime = Time.time;
            }

            public UltimateThrowType ResolveThrowTypeDuringArm(Player holder, UltimateThrowType detectedType, ref float spinSign)
            {
                if (!IsArmed || holder == null || holder.PlayerBody == null || holder.Stick == null)
                {
                    return detectedType;
                }

                bool isLeft = holder.Handedness == PlayerHandedness.Left;

                if (detectedType == UltimateThrowType.Hammer || detectedType == UltimateThrowType.Scoober)
                {
                    HasCommittedOverhead = true;
                    CommittedOverheadType = detectedType;
                    _lastOverheadActiveTime = Time.time;
                    return detectedType;
                }

                // Keep Hammer committed through the natural downward follow-through arc so whipping
                // past -11 deg pitch doesn't abruptly convert a Hammer into a Forehand right before release.
                if (HasCommittedOverhead && CommittedOverheadType == UltimateThrowType.Hammer)
                {
                    Vector2 stickAngle = holder.PlayerInput != null
                        ? (NetworkRoles.IsServer
                            ? holder.PlayerInput.StickRaycastOriginAngleInput.ServerValue
                            : holder.PlayerInput.StickRaycastOriginAngleInput.ClientValue)
                        : Vector2.zero;

                    Vector3 localHand = holder.PlayerBody.transform.InverseTransformPoint(GetHandWorldPosition(holder.Stick));
                    float domSign = isLeft ? -1f : 1f;
                    float sideX = localHand.x * domSign;

                    bool activeStroke = (PeakTravel >= 0.12f || PeakWhip >= 0.16f || PeakAngularWhip >= 0.22f ||
                                         (Time.time - _lastOverheadActiveTime) <= 0.35f);
                    if (activeStroke && stickAngle.x <= 16f && sideX >= -0.14f)
                    {
                        spinSign = isLeft ? 1f : -1f;
                        return UltimateThrowType.Hammer;
                    }

                    HasCommittedOverhead = false;
                }

                return detectedType;
            }

            public void UpdateArm(
                PlayerBody body,
                Stick stick,
                Vector2 currentStickAngle,
                float bladeAngle,
                bool isLeftHanded,
                UltimateThrowType throwType,
                float pivotExtension01,
                float dt)
            {
                if (!IsArmed || body == null || stick == null) return;
                dt = Mathf.Clamp(dt, 0.002f, 0.05f);

                Vector3 worldHand = GetHandWorldPosition(stick);
                Vector3 bodyPos = body.transform.position;
                Vector3 localHand = body.transform.InverseTransformPoint(worldHand);
                Vector3 handStep = localHand - PrevLocalHand;
                Vector3 rawLocalVel = Vector3.ClampMagnitude(handStep / dt, 14.0f);

                // World-space hand swing velocity relative to the body's pivot (captures BOTH arm sweep & torso turn)
                Vector3 relWorldStep = (worldHand - PrevWorldHandPos) - (bodyPos - PrevBodyPos);
                relWorldStep.y = 0f;
                Vector3 rawWorldSwingVel = Vector3.ClampMagnitude(relWorldStep / dt, 14.0f);
                PrevWorldHandPos = worldHand;
                PrevBodyPos = bodyPos;

                float swingAlpha = 1f - Mathf.Exp(-dt * 22f);
                SmoothedReleaseSwingVel = Vector3.Lerp(SmoothedReleaseSwingVel, rawWorldSwingVel, swingAlpha);

                // Hold peak release swing briefly for crisp finger-lift/ping timing,
                // but snap immediately on direction reversal (windup -> forward whip)
                float curSwingSpd = SmoothedReleaseSwingVel.magnitude;
                float heldSwingSpd = ReleaseSwingVector.magnitude;
                bool swingReversed = curSwingSpd > 0.45f && heldSwingSpd > 0.45f &&
                                     Vector3.Dot(SmoothedReleaseSwingVel / curSwingSpd, ReleaseSwingVector / heldSwingSpd) < 0.25f;

                if (swingReversed || curSwingSpd >= heldSwingSpd)
                {
                    ReleaseSwingVector = SmoothedReleaseSwingVel;
                    _lastSwingPeakTime = Time.time;
                }
                else if ((Time.time - _lastSwingPeakTime) > SwingPeakHoldSeconds)
                {
                    ReleaseSwingVector = Vector3.Lerp(ReleaseSwingVector, SmoothedReleaseSwingVel, 1f - Mathf.Exp(-dt * 12f));
                }

                // Framerate-independent exponential smoothing (~65ms velocity window)
                float velAlpha = 1f - Mathf.Exp(-dt * 15f);
                PrevSmoothedLocalVel = SmoothedLocalVel;
                SmoothedLocalVel = Vector3.Lerp(SmoothedLocalVel, rawLocalVel, velAlpha);

                float worldAlpha = 1f - Mathf.Exp(-dt * 18f);
                Vector3 worldVel = body.transform.TransformDirection(SmoothedLocalVel);
                worldVel.y = 0f;
                SmoothedHorizWorldVel = Vector3.Lerp(SmoothedHorizWorldVel, worldVel, worldAlpha);
                VerticalReleaseVel = Mathf.Lerp(VerticalReleaseVel, SmoothedLocalVel.y, velAlpha);

                Vector2 angleDelta = currentStickAngle - PrevStickAngle;
                float rawAngularSpeed = Mathf.Min(angleDelta.magnitude / dt, 1100f);
                SmoothedAngularSpeed = Mathf.Lerp(SmoothedAngularSpeed, rawAngularSpeed, velAlpha);

                // If player switched sides before committing to a forward stroke, re-anchor windup cleanly
                if (throwType != _lastThrowType)
                {
                    if (StrokeDistance < 0.14f)
                    {
                        _deepestCoilHand = localHand;
                        _deepestCoilAngle = currentStickAngle;
                    }
                    _lastThrowType = throwType;
                }

                // +1 for right-handed (forehand is +X, backhand is -X), -1 for left-handed
                float domSign = isLeftHanded ? -1f : 1f;
                float crossBodyX = -localHand.x * domSign;
                float domSideX = localHand.x * domSign;
                float rearPull = Mathf.Max(0f, 0.42f - localHand.z);

                // Detect genuine windup motion using raw velocity (zero lag at reversal apex)
                float rawWindupSpeed = 0f;
                switch (throwType)
                {
                    case UltimateThrowType.Backhand:
                        rawWindupSpeed = Mathf.Max(0f, -rawLocalVel.z) + Mathf.Max(0f, -rawLocalVel.x * domSign) * 0.85f;
                        break;
                    case UltimateThrowType.Forehand:
                        rawWindupSpeed = Mathf.Max(0f, -rawLocalVel.z) +
                                         (rawLocalVel.z <= 0.15f ? Mathf.Max(0f, rawLocalVel.x * domSign) * 0.55f : 0f);
                        break;
                    case UltimateThrowType.Hammer:
                        rawWindupSpeed = Mathf.Max(0f, -rawLocalVel.z) + Mathf.Max(0f, rawLocalVel.y) * 0.75f;
                        break;
                    default: // Scoober
                        rawWindupSpeed = Mathf.Max(0f, -rawLocalVel.z) + Mathf.Max(0f, -rawLocalVel.x * domSign) * 0.75f;
                        break;
                }

                bool isWindingUp = rawWindupSpeed > 0.30f;
                if (isWindingUp)
                {
                    CoilSweepDeg = Mathf.Min(120f, CoilSweepDeg + angleDelta.magnitude);

                    if (rawWindupSpeed > 0.65f && StrokeDistance > 0.14f)
                    {
                        float rewindDecay = Mathf.Exp(-dt * 4.5f);
                        PeakWhip *= rewindDecay;
                        PeakTravel *= rewindDecay;
                        StrokeDistance = Mathf.MoveTowards(StrokeDistance, 0f, dt * 1.4f);
                        _deepestCoilHand = Vector3.Lerp(_deepestCoilHand, localHand, 1f - Mathf.Exp(-dt * 14f));
                        _deepestCoilAngle = Vector2.Lerp(_deepestCoilAngle, currentStickAngle, 1f - Mathf.Exp(-dt * 14f));
                    }
                }

                bool updatedDeepest = false;
                if (localHand.z < _deepestCoilHand.z)
                {
                    _deepestCoilHand.z = localHand.z;
                    updatedDeepest = true;
                }
                if (throwType == UltimateThrowType.Backhand || throwType == UltimateThrowType.Scoober)
                {
                    if (localHand.x * domSign < _deepestCoilHand.x * domSign)
                    {
                        _deepestCoilHand.x = localHand.x;
                        updatedDeepest = true;
                    }
                }
                else if (throwType == UltimateThrowType.Forehand)
                {
                    if (rawLocalVel.z <= 0.25f && localHand.x * domSign > _deepestCoilHand.x * domSign)
                    {
                        _deepestCoilHand.x = localHand.x;
                        updatedDeepest = true;
                    }
                }
                else if (throwType == UltimateThrowType.Hammer)
                {
                    if (localHand.y > _deepestCoilHand.y)
                    {
                        _deepestCoilHand.y = localHand.y;
                        updatedDeepest = true;
                    }
                    if (rawLocalVel.z <= 0.25f && localHand.x * domSign > _deepestCoilHand.x * domSign)
                    {
                        _deepestCoilHand.x = localHand.x;
                        updatedDeepest = true;
                    }
                }
                if (updatedDeepest)
                {
                    _deepestCoilHand.y = (throwType == UltimateThrowType.Hammer) ? _deepestCoilHand.y : localHand.y;
                    _deepestCoilAngle = currentStickAngle;
                }

                // 1. SPATIAL COIL
                float stanceCoil;
                switch (throwType)
                {
                    case UltimateThrowType.Backhand:
                        stanceCoil = Mathf.Clamp01(Mathf.Max(
                            (crossBodyX - 0.14f) / 0.54f,
                            (rearPull - 0.08f) / 0.42f));
                        break;

                    case UltimateThrowType.Forehand:
                        stanceCoil = Mathf.Clamp01(Mathf.Max(
                            (rearPull - 0.06f) / 0.36f,
                            ((domSideX - 0.30f) / 0.42f) * 0.60f + (rearPull / 0.34f) * 0.45f));
                        break;

                    case UltimateThrowType.Hammer:
                        float overheadLift = Mathf.Max(0f, localHand.y - 0.65f);
                        stanceCoil = Mathf.Clamp01((overheadLift / 0.48f) * 0.60f + (rearPull / 0.36f) * 0.55f);
                        break;

                    default: // Scoober
                        stanceCoil = Mathf.Clamp01(((crossBodyX - 0.12f) / 0.42f) * 0.60f + (rearPull / 0.34f) * 0.50f);
                        break;
                }

                float sweepCoil = Mathf.Clamp01(CoilSweepDeg / (throwType == UltimateThrowType.Backhand ? 70f : 50f));
                float instantCoil = Mathf.Clamp01(Mathf.Max(stanceCoil, sweepCoil * 0.90f));
                bool holdingStroke = (Time.time - _lastTravelPeakTime <= TravelPeakHoldSeconds) ||
                                     (Time.time - _lastWhipPeakTime <= WhipPeakHoldSeconds);
                float coilDecay = holdingStroke ? 0f : (dt * 0.08f);
                PeakCoil = Mathf.Max(instantCoil, PeakCoil - coilDecay);

                // 2. GEOMETRIC STROKE TRAVEL + DIRECTIONAL WHIP / SNAP
                float fwdVel = Mathf.Max(0f, SmoothedLocalVel.z);
                float sweepToDomVel = Mathf.Max(0f, SmoothedLocalVel.x * domSign);
                float sweepInwardVel = Mathf.Max(0f, -SmoothedLocalVel.x * domSign);

                Vector3 fromCoil = localHand - _deepestCoilHand;
                float forwardTravel;
                float directionalSpeed;
                float fullStrokeDist;
                float fullSweepDeg;
                float linearMaxSpeed;
                float angularMaxDegSec;

                switch (throwType)
                {
                    case UltimateThrowType.Backhand:
                        directionalSpeed = Mathf.Sqrt(fwdVel * fwdVel + sweepToDomVel * sweepToDomVel);
                        {
                            float tz = Mathf.Max(0f, fromCoil.z);
                            float tx = Mathf.Max(0f, fromCoil.x * domSign);
                            forwardTravel = Mathf.Sqrt(tz * tz + tx * tx);
                        }
                        fullStrokeDist = 0.90f;
                        fullSweepDeg = 72f;
                        linearMaxSpeed = 6.0f;
                        angularMaxDegSec = 580f;
                        break;

                    case UltimateThrowType.Forehand:
                        directionalSpeed = Mathf.Sqrt(fwdVel * fwdVel + (sweepInwardVel * 0.55f) * (sweepInwardVel * 0.55f));
                        {
                            float tz = Mathf.Max(0f, fromCoil.z);
                            float tx = Mathf.Max(0f, -fromCoil.x * domSign) * 0.50f;
                            forwardTravel = Mathf.Sqrt(tz * tz + tx * tx);
                        }
                        fullStrokeDist = 0.52f;
                        fullSweepDeg = 50f;
                        linearMaxSpeed = 5.4f;
                        angularMaxDegSec = 480f;
                        break;

                    case UltimateThrowType.Hammer:
                        {
                            float downVel = Mathf.Max(0f, -SmoothedLocalVel.y);
                            float hammerLatVel = Mathf.Max(sweepInwardVel * 0.85f, Mathf.Abs(SmoothedLocalVel.x) * 0.60f);
                            directionalSpeed = Mathf.Sqrt(fwdVel * fwdVel + downVel * downVel + hammerLatVel * hammerLatVel);

                            float tz = Mathf.Max(0f, fromCoil.z);
                            float ty = Mathf.Max(0f, -fromCoil.y) * 0.95f;
                            float tx = Mathf.Max(Mathf.Max(0f, -fromCoil.x * domSign) * 0.80f, Mathf.Abs(fromCoil.x) * 0.55f);
                            forwardTravel = Mathf.Sqrt(tz * tz + ty * ty + tx * tx);
                        }
                        fullStrokeDist = 0.34f;
                        fullSweepDeg = 28f;
                        linearMaxSpeed = 3.6f;
                        angularMaxDegSec = 310f;
                        break;

                    default: // Scoober
                        directionalSpeed = Mathf.Sqrt(fwdVel * fwdVel + (sweepToDomVel * 0.65f) * (sweepToDomVel * 0.65f));
                        {
                            float tz = Mathf.Max(0f, fromCoil.z);
                            float tx = Mathf.Max(0f, fromCoil.x * domSign) * 0.60f;
                            forwardTravel = Mathf.Sqrt(tz * tz + tx * tx);
                        }
                        fullStrokeDist = 0.44f;
                        fullSweepDeg = 44f;
                        linearMaxSpeed = 4.8f;
                        angularMaxDegSec = 440f;
                        break;
                }

                float effort = Mathf.Clamp(WhipEffortScale, 0.5f, 2.0f);

                if (forwardTravel >= StrokeDistance)
                {
                    StrokeDistance = forwardTravel;
                    _lastTravelPeakTime = Time.time;
                }
                else if (Time.time - _lastTravelPeakTime > TravelPeakHoldSeconds)
                {
                    StrokeDistance = Mathf.MoveTowards(StrokeDistance, forwardTravel, dt * 0.45f);
                }

                float angularTravelDeg = forwardTravel > 0.03f
                    ? Vector2.Distance(currentStickAngle, _deepestCoilAngle)
                    : 0f;

                float linearTravel01 = Mathf.Clamp01(StrokeDistance / (fullStrokeDist * effort));
                float angularTravel01 = Mathf.Clamp01(angularTravelDeg / (fullSweepDeg * effort));
                float instantTravel01 = Mathf.Clamp01(linearTravel01 * 0.65f + angularTravel01 * 0.35f);

                if (instantTravel01 >= PeakTravel)
                {
                    PeakTravel = instantTravel01;
                    _lastTravelPeakTime = Time.time;
                }
                else if (Time.time - _lastTravelPeakTime > TravelPeakHoldSeconds)
                {
                    PeakTravel = Mathf.MoveTowards(PeakTravel, instantTravel01, dt * TravelPostHoldDecayRate);
                }

                float linearScore = Mathf.Clamp01((directionalSpeed - 0.35f) / ((linearMaxSpeed * effort) - 0.35f));
                float angularScore = Mathf.Clamp01((SmoothedAngularSpeed - 30f) / ((angularMaxDegSec * effort) - 30f));
                float speedScore = Mathf.Clamp01(linearScore * 0.65f + angularScore * 0.35f);

                float travelGate = Mathf.Lerp(0.22f, 1.0f, Mathf.Pow(PeakTravel, 0.85f));
                float instantWhip = speedScore * travelGate;

                if (instantWhip >= PeakWhip)
                {
                    PeakWhip = instantWhip;
                    _lastWhipPeakTime = Time.time;
                }
                else if (Time.time - _lastWhipPeakTime > WhipPeakHoldSeconds)
                {
                    float whipDecay = Mathf.Exp(-dt * WhipPostHoldDecayRate);
                    PeakWhip = Mathf.Max(instantWhip, PeakWhip * whipDecay);
                }

                if (angularScore >= PeakAngularWhip)
                {
                    PeakAngularWhip = angularScore;
                    _lastAngularWhipPeakTime = Time.time;
                }
                else if (Time.time - _lastAngularWhipPeakTime > WhipPeakHoldSeconds)
                {
                    PeakAngularWhip = Mathf.Max(angularScore, PeakAngularWhip * Mathf.Exp(-dt * 2.5f));
                }

                // 3. OFF-AXIS TORQUE (WOBBLE) FROM SWING PLANE & JERKINESS
                float handSpeed = SmoothedLocalVel.magnitude;
                float wobbleAlpha = 1f - Mathf.Exp(-dt * 10f);
                if (handSpeed > 0.65f)
                {
                    float rollDeg = bladeAngle * UltimateVisualTuning.WristRollMultiplier;
                    Vector3 discLocalNormal = Quaternion.Euler(0f, 0f, rollDeg) * Vector3.up;

                    float offPlane = Mathf.Abs(Vector3.Dot(SmoothedLocalVel / handSpeed, discLocalNormal));
                    if (throwType == UltimateThrowType.Hammer || throwType == UltimateThrowType.Scoober)
                    {
                        offPlane = Mathf.Max(0f, offPlane - 0.25f) * 1.15f;
                    }
                    else
                    {
                        offPlane = Mathf.Max(0f, offPlane - 0.16f) * 1.25f;
                    }

                    SmoothedOffPlane = Mathf.Lerp(SmoothedOffPlane, Mathf.Clamp01(offPlane), wobbleAlpha);

                    float prevSpeed = PrevSmoothedLocalVel.magnitude;
                    if (prevSpeed > 0.75f)
                    {
                        float dirDot = Vector3.Dot(SmoothedLocalVel / handSpeed, PrevSmoothedLocalVel / prevSpeed);
                        float instantJerk = Mathf.Clamp01((0.45f - dirDot) / 1.1f);
                        SmoothedJerk = Mathf.Lerp(SmoothedJerk, instantJerk, 1f - Mathf.Exp(-dt * 9f));
                    }
                }
                else
                {
                    float settleAlpha = 1f - Mathf.Exp(-dt * 4f);
                    SmoothedOffPlane = Mathf.Lerp(SmoothedOffPlane, 0f, settleAlpha);
                    SmoothedJerk = Mathf.Lerp(SmoothedJerk, 0f, settleAlpha);
                }

                float typeWobbleSens;
                switch (throwType)
                {
                    case UltimateThrowType.Backhand: typeWobbleSens = 0.78f; break;
                    case UltimateThrowType.Forehand: typeWobbleSens = 1.18f; break;
                    case UltimateThrowType.Hammer:   typeWobbleSens = 1.05f; break;
                    default:                         typeWobbleSens = 0.88f; break;
                }

                float tentativePower = GetCombinedThrowPower(throwType, pivotExtension01);
                float pivotPenalty = Mathf.Max(0f, pivotExtension01 - 0.55f) * 0.42f * tentativePower;
                float powerScale = Mathf.Lerp(0.30f, 1.0f, Mathf.Clamp01((tentativePower - 0.18f) / 0.55f));

                EstimatedWobble = Mathf.Clamp01(
                    ((SmoothedOffPlane * 0.62f + SmoothedJerk * 0.48f) * typeWobbleSens * powerScale) + pivotPenalty
                );

                PrevLocalHand = localHand;
                PrevStickAngle = currentStickAngle;
                PrevBladeAngle = bladeAngle;
            }

            public float GetCombinedThrowPower(UltimateThrowType throwType, float pivotExtension01)
            {
                float gripHold01 = IsArmed ? Mathf.Clamp01((Time.time - ArmStartTime) / 0.18f) : 0f;
                float gripBase = Mathf.Lerp(0.09f, 0.15f, gripHold01);

                float strokeContribution = PeakTravel * (0.18f + 0.14f * PeakCoil);

                float whipContribution;
                switch (throwType)
                {
                    case UltimateThrowType.Backhand:
                        whipContribution = PeakWhip * (0.28f + 0.28f * PeakCoil);
                        break;

                    case UltimateThrowType.Forehand:
                        whipContribution = PeakWhip * (0.33f + 0.23f * PeakCoil);
                        break;

                    case UltimateThrowType.Hammer:
                        {
                            float hammerSnap = Mathf.Max(PeakWhip, PeakAngularWhip * Mathf.Lerp(0.45f, 1.0f, PeakTravel));
                            whipContribution = hammerSnap * (0.34f + 0.30f * PeakCoil);
                        }
                        break;

                    default: // Scoober
                        whipContribution = PeakWhip * (0.30f + 0.19f * PeakCoil);
                        break;
                }

                float rawPower = gripBase + strokeContribution + whipContribution;
                if (throwType == UltimateThrowType.Scoober)
                {
                    rawPower = Mathf.Min(0.78f, rawPower);
                }

                float balanceMult = Mathf.Lerp(1.0f, 0.90f, Mathf.Clamp01((pivotExtension01 - 0.55f) / 0.45f));
                return Mathf.Clamp01(rawPower * balanceMult);
            }

            public Vector3 ComputeReleaseHorizontalDirection(Vector3 baseAimForward)
            {
                baseAimForward.y = 0f;
                if (baseAimForward.sqrMagnitude < 0.001f) baseAimForward = Vector3.forward;
                baseAimForward.Normalize();

                Vector3 swingVel = ReleaseSwingVector.sqrMagnitude > SmoothedHorizWorldVel.sqrMagnitude
                    ? ReleaseSwingVector
                    : SmoothedHorizWorldVel;
                swingVel.y = 0f;

                if (swingVel.magnitude <= SwingDirectionDeadzone)
                {
                    return baseAimForward;
                }

                Vector3 baseRight = Vector3.Cross(Vector3.up, baseAimForward);
                float forwardComp = Vector3.Dot(swingVel, baseAimForward);
                float sideComp = Vector3.Dot(swingVel, baseRight);

                float absSide = Mathf.Abs(sideComp);
                if (absSide <= SwingDirectionDeadzone)
                {
                    return baseAimForward;
                }

                float effectiveSide = Mathf.Sign(sideComp) * (absSide - SwingDirectionDeadzone);

                if (forwardComp < -0.6f)
                {
                    float backswingDamp = Mathf.Lerp(1.0f, 0.30f, Mathf.Clamp01((-forwardComp - 0.6f) / 2.4f));
                    effectiveSide *= backswingDamp;
                }

                float forwardRef = 4.0f + Mathf.Max(0f, forwardComp) * 0.65f;
                Vector3 combinedDir = (baseAimForward * forwardRef) + (baseRight * (effectiveSide * SwingSideInfluence));

                float signedAngle = Vector3.SignedAngle(baseAimForward, combinedDir, Vector3.up);
                float clampedAngle = Mathf.Clamp(signedAngle, -MaxSwingDeflectionDeg, MaxSwingDeflectionDeg);
                return (Quaternion.Euler(0f, clampedAngle, 0f) * baseAimForward).normalized;
            }

            public void Reset()
            {
                IsArmed = false;
                HasCommittedOverhead = false;
                StrokeDistance = 0f;
                PeakTravel = 0f;
                CoilSweepDeg = 0f;
                PeakCoil = 0f;
                PeakWhip = 0f;
                PeakAngularWhip = 0f;
                SmoothedAngularSpeed = 0f;
                SmoothedOffPlane = 0f;
                SmoothedJerk = 0f;
                EstimatedWobble = 0f;
                VerticalReleaseVel = 0f;
                SmoothedLocalVel = Vector3.zero;
                PrevSmoothedLocalVel = Vector3.zero;
                SmoothedHorizWorldVel = Vector3.zero;
                SmoothedReleaseSwingVel = Vector3.zero;
                ReleaseSwingVector = Vector3.zero;
                _deepestCoilHand = Vector3.zero;
                _deepestCoilAngle = Vector2.zero;
                _lastWhipPeakTime = -999f;
                _lastAngularWhipPeakTime = -999f;
                _lastTravelPeakTime = -999f;
                _lastSwingPeakTime = -999f;
                _lastOverheadActiveTime = -999f;
            }
        }

        public static bool IsWarmup =>
            GlobalStateManager.GameState.Phase == GamePhase.Warmup ||
            GlobalStateManager.GameState.Phase == GamePhase.None;

        public static bool IsLiveDiscPhase
        {
            get
            {
                GamePhase phase = GlobalStateManager.GameState.Phase;
                return phase == GamePhase.Play || phase == GamePhase.Warmup || phase == GamePhase.None;
            }
        }

        public static void FreezeDisc(Puck disc, RigidbodyConstraints constraints = RigidbodyConstraints.FreezeAll)
        {
            if (disc != null && disc.Rigidbody != null)
            {
                disc.Rigidbody.constraints = constraints;
            }
        }

        public static void UnfreezeDisc(Puck disc)
        {
            if (disc != null && disc.Rigidbody != null)
            {
                disc.Rigidbody.constraints = RigidbodyConstraints.None;
            }
        }

        private static readonly FieldInfo StickShaftPidField = AccessTools.Field(typeof(Stick), "shaftHandlePIDController");
        private static readonly FieldInfo StickBladePidField = AccessTools.Field(typeof(Stick), "bladeHandlePIDController");

        /// <summary>The stick hangs behind the body on a spring and pushes back on it. Left behind by a long
        /// teleport it comes flying after its player, turns them away and can spin them for good.</summary>
        private static void BringStickAlong(Stick stick, Vector3 fromPos, Quaternion fromRot, Vector3 toPos, Quaternion toRot)
        {
            if (stick == null || stick.Rigidbody == null) return;
            Quaternion turn = toRot * Quaternion.Inverse(fromRot);
            Vector3 offset = stick.transform.position - fromPos;
            if (offset.sqrMagnitude > 16f) offset = Vector3.up; // it was already on its way somewhere
            Vector3 pos = toPos + turn * offset;
            Quaternion rot = turn * stick.transform.rotation;
            stick.transform.SetPositionAndRotation(pos, rot);
            stick.Rigidbody.position = pos;
            stick.Rigidbody.rotation = rot;
            if (!stick.Rigidbody.isKinematic)
            {
                stick.Rigidbody.linearVelocity = Vector3.zero;
                stick.Rigidbody.angularVelocity = Vector3.zero;
            }
            // Otherwise the springs take the jump for speed
            (StickShaftPidField?.GetValue(stick) as Vector3PIDController)?.Reset();
            (StickBladePidField?.GetValue(stick) as Vector3PIDController)?.Reset();
        }

        public static void TeleportPlayerBody(PlayerBody body, Vector3 position, Quaternion rotation)
        {
            if (body == null) return;
            if (body.Player != null) BringStickAlong(body.Player.Stick, body.transform.position, body.transform.rotation, position, rotation);
            body.transform.SetPositionAndRotation(position, rotation);
            if (body.Rigidbody != null)
            {
                body.Rigidbody.position = position;
                body.Rigidbody.rotation = rotation;
                if (!body.Rigidbody.isKinematic)
                {
                    body.Rigidbody.linearVelocity = Vector3.zero;
                    body.Rigidbody.angularVelocity = Vector3.zero;
                }
            }
        }

        public static void Initialize()
        {
            ResetPlayState();
        }

        public static void Dispose()
        {
            ResetPlayState();
            UltimateNetworkSync.Unregister();
            WindupTrackers.Clear();
            // The next game may be another kind of mode, with a ScoreGoal of its own
            ActiveGameModeInstance = null;
            _scoreGoalMethod = null;
            LastObservedPhase = GamePhase.None;
            PullingTeam = PlayerTeam.Blue;
            IsPullPlay = false;
        }

        public static void ResetPlayState()
        {
            if (Holder != null && Holder.PlayerBody != null && NetworkRoles.IsServer)
            {
                Holder.PlayerBody.Server_Unfreeze();
            }
            Holder = null;
            GoalCelebrationHolder = null;
            GoalCelebrationDisc = null;
            IsHolderPivotLocked = false;
            PlayerPivotAnchors.Clear();
            LastThrower = null;
            SecondLastThrower = null;
            IsDiscInFlight = false;
            IsDiscTumblingOnGround = false;
            IsCurrentThrowPull = false;
            ActiveFlightWobble = 0f;
            StallCount = 0f;
            LastStallAnnounced = 0;
            ActiveMarker = null;
            LastDoubleTeamWarningTime = 0f;
            IsDoubleTeamActive = false;
            DoubleTeamPenaltyUntil = 0f;
            WasTippedInFlight = false;
            WasDefensiveBlock = false;
            LastDeflector = null;
            LastDeflectionTime = 0f;
            LastTurnoverTeam = PlayerTeam.None;
            WentOutOfBoundsInFlight = false;
            DiscStationaryStartTime = 0f;
            LastPreStallAnnounced = 0;
            LastPullHoldAnnounced = 0;
            IsDiscForceGrounded = false;
            ForcedGroundSpot = Vector3.zero;
            GroundPickupUnlockTime = 0f;
            UltimateNetworkSync.ServerBroadcastHolderState(null, 0);

            foreach (var kvp in DiscStates)
            {
                if (kvp.Value.Holder != null && kvp.Value.Holder.PlayerBody != null && NetworkRoles.IsServer)
                {
                    kvp.Value.Holder.PlayerBody.Server_Unfreeze();
                }
            }
            DiscStates.Clear();
        }

        public static bool IsPositionOutOfBounds(Vector3 pos)
        {
            return Mathf.Abs(pos.x) >= FieldHalfWidth || Mathf.Abs(pos.z) >= FieldHalfLength;
        }

        public static UltimateThrowType DetermineThrowType(Player holder, out float spinSign)
        {
            spinSign = 1f;
            if (holder == null || holder.PlayerBody == null || holder.Stick == null)
                return UltimateThrowType.Backhand;

            bool isLeft = holder.Handedness == PlayerHandedness.Left;
            Vector2 stickAngle = holder.PlayerInput != null
                ? (NetworkRoles.IsServer
                    ? holder.PlayerInput.StickRaycastOriginAngleInput.ServerValue
                    : holder.PlayerInput.StickRaycastOriginAngleInput.ClientValue)
                : Vector2.zero;

            return DetermineThrowType(holder.PlayerBody, holder.Stick, stickAngle, isLeft, out spinSign);
        }

        public static UltimateThrowType DetermineThrowType(
            PlayerBody body,
            Stick stick,
            Vector2 stickAngle,
            bool isLeftHanded,
            out float spinSign)
        {
            spinSign = isLeftHanded ? -1f : 1f;
            if (body == null || stick == null) return UltimateThrowType.Backhand;

            Vector3 localHand = body.transform.InverseTransformPoint(GetHandWorldPosition(stick));
            float domSign = isLeftHanded ? -1f : 1f;
            float sideX = localHand.x * domSign;

            float effectiveRollDeg = stick.BladeAngle * UltimateVisualTuning.WristRollMultiplier;
            bool isInvertedOrOverhead = (stickAngle.x < -11f) || (Mathf.Abs(effectiveRollDeg) > 100f);

            if (isInvertedOrOverhead)
            {
                if (sideX >= -0.02f)
                {
                    spinSign = isLeftHanded ? 1f : -1f;
                    return UltimateThrowType.Hammer;
                }
                else
                {
                    spinSign = isLeftHanded ? 1f : -1f;
                    return UltimateThrowType.Scoober;
                }
            }

            bool isForehandSide = (sideX >= 0.03f) ||
                                  (sideX > -0.04f && (isLeftHanded ? effectiveRollDeg > 16f : effectiveRollDeg < -16f));

            if (isForehandSide)
            {
                spinSign = isLeftHanded ? 1f : -1f;
                return UltimateThrowType.Forehand;
            }

            spinSign = isLeftHanded ? -1f : 1f;
            return UltimateThrowType.Backhand;
        }

        public static bool IsInAttackingEndzone(Player player)
        {
            if (player == null || player.PlayerBody == null) return false;
            Vector3 pos = player.PlayerBody.transform.position;

            if (IsPositionOutOfBounds(pos)) return false;

            PlayerTeam? endzoneTeam = GetEndzoneTeamAtPosition(pos);
            if (endzoneTeam == null) return false;

            PlayerTeam playerTeam = GetTeam(player);
            return endzoneTeam.Value != playerTeam && (endzoneTeam.Value == PlayerTeam.Blue || endzoneTeam.Value == PlayerTeam.Red);
        }

        public static bool IsInDefendingEndzone(Player player)
        {
            if (player == null || player.PlayerBody == null) return false;
            Vector3 pos = player.PlayerBody.transform.position;

            if (IsPositionOutOfBounds(pos)) return false;

            PlayerTeam? endzoneTeam = GetEndzoneTeamAtPosition(pos);
            return endzoneTeam != null && endzoneTeam.Value == GetTeam(player);
        }

        public static PlayerTeam? GetEndzoneTeamAtPosition(Vector3 pos)
        {
            if (pos.z >= EndzoneZThreshold) return PlayerTeam.Blue;
            if (pos.z <= -EndzoneZThreshold) return PlayerTeam.Red;
            return null;
        }

        public static void BroadcastAnnouncement(string message, string color = "#ffe97f")
        {
            if (NetworkRoles.IsServer)
            {
                UltimateBroadcastPopupManager.ServerSendPopupAlert(message, color);
            }
        }

        public static void TriggerGoal(PlayerTeam scoringTeam, Player receiver, Player thrower, Player secondAssist, Puck disc)
        {
            if (ActiveGameModeInstance == null) return;
            if (_scoreGoalMethod == null)
            {
                _scoreGoalMethod = ActiveGameModeInstance.GetType().GetMethod("ScoreGoal", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }

            if (thrower == null || GetTeam(thrower) != scoringTeam || thrower == receiver)
            {
                thrower = null;
                secondAssist = null;
            }
            else if (secondAssist == null || GetTeam(secondAssist) != scoringTeam || secondAssist == receiver || secondAssist == thrower)
            {
                secondAssist = null;
            }

            PullingTeam = scoringTeam;
            ResetPlayState();

            if (receiver != null && disc != null)
            {
                GoalCelebrationHolder = receiver;
                GoalCelebrationDisc = disc;
                if (disc.Rigidbody != null)
                {
                    disc.Rigidbody.isKinematic = true;
                    FreezeDisc(disc, RigidbodyConstraints.FreezeAll);
                }
                UltimateNetworkSync.ServerBroadcastHolderState(receiver, 1, disc);
            }
            _scoreGoalMethod?.Invoke(ActiveGameModeInstance, new object[] { scoringTeam, receiver, thrower, secondAssist, disc });
        }
    }

    // =========================================================================
    // SERVER DISC PHYSICS, MOTION-BASED THROWS & RULES (Puck.FixedUpdate)
    // =========================================================================
    [HarmonyPatch(typeof(Puck), "FixedUpdate")]
    public static class Puck_UltimatePhysicsAndCatch_Patch
    {
        private static void LoadDiscState(UltimateRulesManager.DiscFlightState ds)
        {
            if (ds == null) return;
            UltimateRulesManager.Holder = ds.Holder;
            UltimateRulesManager.LastThrower = ds.LastThrower;
            UltimateRulesManager.SecondLastThrower = ds.SecondLastThrower;
            UltimateRulesManager.IsDiscInFlight = ds.IsDiscInFlight;
            UltimateRulesManager.IsDiscTumblingOnGround = ds.IsDiscTumblingOnGround;
            UltimateRulesManager.ActiveFlightThrowType = ds.ActiveFlightThrowType;
            UltimateRulesManager.ActiveFlightSpinSign = ds.ActiveFlightSpinSign;
            UltimateRulesManager.ActiveFlightWobble = ds.ActiveFlightWobble;
            UltimateRulesManager.FirstGroundTouchTime = ds.FirstGroundTouchTime;
            UltimateRulesManager.WasTippedInFlight = ds.WasTippedInFlight;
            UltimateRulesManager.WasDefensiveBlock = ds.WasDefensiveBlock;
            UltimateRulesManager.LastDeflector = ds.LastDeflector;
            UltimateRulesManager.LastDeflectionTime = ds.LastDeflectionTime;
            UltimateRulesManager.CatchTime = ds.CatchTime;
            UltimateRulesManager.ReleaseTime = ds.ReleaseTime;
            UltimateRulesManager.LastInBoundsFlightPos = ds.LastInBoundsFlightPos;
            UltimateRulesManager.WentOutOfBoundsInFlight = ds.WentOutOfBoundsInFlight;
            UltimateRulesManager.IsHolderPivotLocked = ds.IsHolderPivotLocked;
            UltimateRulesManager.CatchInitialSpot = ds.CatchInitialSpot;
            UltimateRulesManager.PivotAnchorPos = ds.PivotAnchorPos;
            UltimateRulesManager.CaughtInCentralZone = ds.CaughtInCentralZone;
            UltimateRulesManager.IsDiscForceGrounded = ds.IsDiscForceGrounded;
            UltimateRulesManager.ForcedGroundSpot = ds.ForcedGroundSpot;
            UltimateRulesManager.GroundPickupUnlockTime = ds.GroundPickupUnlockTime;
        }

        private static void SaveDiscState(UltimateRulesManager.DiscFlightState ds)
        {
            if (ds == null) return;
            ds.Holder = UltimateRulesManager.Holder;
            ds.LastThrower = UltimateRulesManager.LastThrower;
            ds.SecondLastThrower = UltimateRulesManager.SecondLastThrower;
            ds.IsDiscInFlight = UltimateRulesManager.IsDiscInFlight;
            ds.IsDiscTumblingOnGround = UltimateRulesManager.IsDiscTumblingOnGround;
            ds.ActiveFlightThrowType = UltimateRulesManager.ActiveFlightThrowType;
            ds.ActiveFlightSpinSign = UltimateRulesManager.ActiveFlightSpinSign;
            ds.ActiveFlightWobble = UltimateRulesManager.ActiveFlightWobble;
            ds.FirstGroundTouchTime = UltimateRulesManager.FirstGroundTouchTime;
            ds.WasTippedInFlight = UltimateRulesManager.WasTippedInFlight;
            ds.WasDefensiveBlock = UltimateRulesManager.WasDefensiveBlock;
            ds.LastDeflector = UltimateRulesManager.LastDeflector;
            ds.LastDeflectionTime = UltimateRulesManager.LastDeflectionTime;
            ds.CatchTime = UltimateRulesManager.CatchTime;
            ds.ReleaseTime = UltimateRulesManager.ReleaseTime;
            ds.LastInBoundsFlightPos = UltimateRulesManager.LastInBoundsFlightPos;
            ds.WentOutOfBoundsInFlight = UltimateRulesManager.WentOutOfBoundsInFlight;
            ds.IsHolderPivotLocked = UltimateRulesManager.IsHolderPivotLocked;
            ds.CatchInitialSpot = UltimateRulesManager.CatchInitialSpot;
            ds.PivotAnchorPos = UltimateRulesManager.PivotAnchorPos;
            ds.CaughtInCentralZone = UltimateRulesManager.CaughtInCentralZone;
            ds.IsDiscForceGrounded = UltimateRulesManager.IsDiscForceGrounded;
            ds.ForcedGroundSpot = UltimateRulesManager.ForcedGroundSpot;
            ds.GroundPickupUnlockTime = UltimateRulesManager.GroundPickupUnlockTime;
        }

        internal static void ServerGiveWarmupDiscToPlayer(Puck disc, Player player)
        {
            if (disc == null || player == null || !UltimateRulesManager.IsWarmup) return;
            var ds = UltimateRulesManager.GetDiscState(disc);
            LoadDiscState(ds);
            try
            {
                UltimateRulesManager.IsDiscInFlight = false;
                UltimateRulesManager.IsDiscTumblingOnGround = false;
                UltimateRulesManager.IsDiscForceGrounded = false;
                UltimateRulesManager.GroundPickupUnlockTime = 0f;
                HandlePlayerCatch(disc, player);
            }
            finally
            {
                SaveDiscState(ds);
                UltimateRulesManager.Holder = null;
            }
        }

        internal static void ServerLaunchWarmupAutoPass(
            Puck disc,
            Player targetPlayer,
            Vector3 origin,
            Vector3 velocity,
            Quaternion rotation,
            float spinSign)
        {
            if (disc == null || disc.Rigidbody == null || !UltimateRulesManager.IsWarmup) return;
            var ds = UltimateRulesManager.GetDiscState(disc);
            LoadDiscState(ds);
            try
            {
                Rigidbody rb = disc.Rigidbody;
                rb.isKinematic = false;
                UltimateRulesManager.UnfreezeDisc(disc);

                disc.transform.SetPositionAndRotation(origin, rotation);
                rb.position = origin;
                rb.rotation = rotation;
                rb.linearVelocity = velocity;
                rb.angularVelocity = Vector3.zero;

                UltimateRulesManager.Holder = null;
                UltimateRulesManager.LastThrower = null;
                UltimateRulesManager.SecondLastThrower = null;
                UltimateRulesManager.IsHolderPivotLocked = false;
                UltimateRulesManager.IsDiscInFlight = true;
                UltimateRulesManager.IsDiscTumblingOnGround = false;
                UltimateRulesManager.IsDiscForceGrounded = false;
                UltimateRulesManager.WasTippedInFlight = false;
                UltimateRulesManager.WasDefensiveBlock = false;
                UltimateRulesManager.LastDeflector = null;
                UltimateRulesManager.ActiveFlightThrowType = UltimateThrowType.Backhand;
                UltimateRulesManager.ActiveFlightSpinSign = spinSign;
                UltimateRulesManager.ActiveFlightWobble = 0.02f;
                UltimateRulesManager.ReleaseTime = Time.time;
                UltimateRulesManager.GroundPickupUnlockTime = 0f;

                ds.ReleaseOrigin = origin;
                ds.PrevFlightPos = origin;
                ds.PeakSpeedMs = velocity.magnitude;
                ds.MaxHeightY = origin.y;
                ds.IsAutoPass = true;
                ds.WarmupTelemetrySent = false;
                ds.InitialReleaseWobble = 0.02f;

                if (targetPlayer != null)
                {
                    UltimateNetworkSync.RecordPlayerDiscInteraction(targetPlayer, disc);
                }
                UltimateNetworkSync.ServerBroadcastHolderState(null, (sbyte)(spinSign >= 0f ? 1 : -1), disc, targetPlayer, 0.02f);
                UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Pickup, origin, 0.85f, 1.15f);
            }
            finally
            {
                SaveDiscState(ds);
                UltimateRulesManager.Holder = null;
            }
        }

        internal static void ServerParkWarmupDisc(Puck disc, Vector3 spot)
        {
            if (disc == null || disc.Rigidbody == null || !UltimateRulesManager.IsWarmup) return;
            var ds = UltimateRulesManager.GetDiscState(disc);
            LoadDiscState(ds);
            try
            {
                FlattenAndFreezeDiscOnGround(disc, disc.Rigidbody, spot);
            }
            finally
            {
                SaveDiscState(ds);
                UltimateRulesManager.Holder = null;
            }
        }

        internal static void ServerExecuteBotThrow(Puck disc, Player thrower, UltimateBotAI.BotThrowPlan plan)
        {
            if (disc == null || disc.Rigidbody == null || thrower == null || thrower.PlayerBody == null || thrower.Stick == null)
                return;

            bool isWarmup = UltimateRulesManager.IsWarmup;
            var ds = UltimateRulesManager.GetDiscState(disc);
            if (isWarmup) LoadDiscState(ds);
            try
            {
                if (UltimateRulesManager.Holder != thrower) return;

                ulong clientId = thrower.OwnerClientId;
                if (!UltimateRulesManager.WindupTrackers.TryGetValue(clientId, out var tracker))
                {
                    tracker = new UltimateRulesManager.ThrowMotionTracker();
                    UltimateRulesManager.WindupTrackers[clientId] = tracker;
                }

                UltimateBotAI.StageBotThrowPlan(clientId, plan);

                Vector2 stickAngle = thrower.PlayerInput != null
                    ? thrower.PlayerInput.StickRaycastOriginAngleInput.ServerValue
                    : Vector2.zero;
                bool isLeft = thrower.Handedness == PlayerHandedness.Left;

                ExecuteMotionThrow(
                    disc,
                    thrower,
                    tracker,
                    stickAngle,
                    plan.LaunchHorizDir,
                    plan.ThrowType,
                    plan.InitialRollDeg,
                    plan.SpinSign,
                    isLeft,
                    UltimateRulesManager.GetPivotExtension01(thrower));
            }
            catch (Exception ex)
            {
                UltimateFrisbeePlugin.ModLogger.Error($"ServerExecuteBotThrow error for {thrower.Username}: {ex}");
            }
            finally
            {
                SaveDiscState(ds);
                if (isWarmup) UltimateRulesManager.Holder = null;
            }
        }

        internal static void ServerReleaseWarmupHolder(Puck disc)
        {
            if (disc == null || !UltimateRulesManager.IsWarmup) return;
            var ds = UltimateRulesManager.GetDiscState(disc);
            LoadDiscState(ds);
            try
            {
                if (UltimateRulesManager.Holder != null)
                {
                    if (UltimateRulesManager.Holder.PlayerBody != null)
                        UltimateRulesManager.Holder.PlayerBody.Server_Unfreeze();
                    UltimateRulesManager.ClearPivotAnchor(UltimateRulesManager.Holder.OwnerClientId);
                    UltimateRulesManager.Holder = null;
                }
                UltimateRulesManager.IsHolderPivotLocked = false;
                UltimateNetworkSync.ServerBroadcastHolderState(null, 0, disc);
            }
            finally
            {
                SaveDiscState(ds);
                UltimateRulesManager.Holder = null;
            }
        }

        private static void EnforceDiscSpaceBuffer(Player holder, IEnumerable<Player> allPlayers)
        {
            if (holder == null || holder.PlayerBody == null || allPlayers == null) return;
            if (!UltimateRulesManager.IsHolderPivotLocked) return;

            float minDist = UltimateRulesManager.DiscSpaceRadius;
            if (minDist <= 0.01f) return;

            Vector3 holderPos = holder.PlayerBody.transform.position;

            foreach (var def in allPlayers)
            {
                if (def == null || def == holder || !def.IsCharacterSpawned || def.PlayerBody == null)
                    continue;

                if (!UltimateRulesManager.AreOpponents(holder, def))
                    continue;

                Vector3 defPos = def.PlayerBody.transform.position;
                Vector3 delta = defPos - holderPos;
                delta.y = 0f;

                float horizDist = delta.magnitude;
                if (horizDist >= minDist)
                    continue;

                Vector3 pushDir;
                if (horizDist > 0.001f)
                {
                    pushDir = delta / horizDist;
                }
                else
                {
                    pushDir = -def.PlayerBody.transform.forward;
                    pushDir.y = 0f;
                    if (pushDir.sqrMagnitude < 0.001f) pushDir = holder.PlayerBody.transform.forward;
                    pushDir.y = 0f;
                    pushDir = pushDir.sqrMagnitude > 0.001f ? pushDir.normalized : Vector3.forward;
                }

                // Smoothly slide marker out to the disc-space arc (with a hard floor so torsos never clip)
                float targetDist = Mathf.Max(
                    Mathf.MoveTowards(horizDist, minDist, UltimateRulesManager.DiscSpacePushSpeed * Time.fixedDeltaTime),
                    minDist - 0.35f
                );

                Vector3 legalPos = new Vector3(
                    holderPos.x + pushDir.x * targetDist,
                    defPos.y,
                    holderPos.z + pushDir.z * targetDist
                );

                def.PlayerBody.transform.position = legalPos;
                Rigidbody defRb = def.PlayerBody.Rigidbody;
                if (defRb != null)
                {
                    defRb.position = legalPos;

                    // Cancel only inward radial velocity so the marker can still strafe freely along the arc
                    if (!defRb.isKinematic)
                    {
                        Vector3 v = defRb.linearVelocity;
                        float inwardSpeed = Vector3.Dot(new Vector3(v.x, 0f, v.z), -pushDir);
                        if (inwardSpeed > 0f)
                        {
                            defRb.linearVelocity = v + pushDir * inwardSpeed;
                        }
                    }
                }
            }
        }

        private static float _lastWindTickTime = -1f;

        private static void UpdateGroundedDiscPreStall(Puck disc, Rigidbody rb)
        {
            if (UltimateRulesManager.IsWarmup || UltimateRulesManager.Holder != null || UltimateRulesManager.IsDiscInFlight)
            {
                UltimateRulesManager.DiscStationaryStartTime = 0f;
                UltimateRulesManager.LastPreStallAnnounced = 0;
                return;
            }

            PlayerTeam responsibleTeam = UltimateRulesManager.IsPullPlay
                ? UltimateRulesManager.PullingTeam
                : UltimateRulesManager.OffensiveTeam;

            if (responsibleTeam != PlayerTeam.Blue && responsibleTeam != PlayerTeam.Red)
                return;

            {
                bool hasActiveTeamMember = PlayerRegistry
                    .GetPlayers(false)
                    .Any(p => p != null && p.IsCharacterSpawned && UltimateRulesManager.GetTeam(p) == responsibleTeam);

                if (!hasActiveTeamMember)
                {
                    UltimateRulesManager.DiscStationaryStartTime = Time.time;
                    return;
                }
            }

            if (UltimateRulesManager.DiscStationaryStartTime <= 0f)
            {
                UltimateRulesManager.DiscStationaryStartTime = Time.time;
                UltimateRulesManager.LastPreStallAnnounced = 0;
            }

            float maxAllowedTime = UltimateRulesManager.IsPullPlay
                ? UltimateRulesManager.PullPreStallDuration
                : UltimateRulesManager.PreStallDuration;

            float elapsed = Time.time - UltimateRulesManager.DiscStationaryStartTime;
            int remainingSec = Mathf.CeilToInt(maxAllowedTime - elapsed);

            if (remainingSec <= 5 && remainingSec >= 1 && remainingSec != UltimateRulesManager.LastPreStallAnnounced)
            {
                if (remainingSec == 5 || remainingSec <= 3)
                {
                    UltimateRulesManager.LastPreStallAnnounced = remainingSec;
                    string actionText = UltimateRulesManager.IsPullPlay ? "pick up to Pull" : "pick up the disc";
                    UltimateRulesManager.BroadcastAnnouncement(
                        $"DELAY OF GAME WARNING: {responsibleTeam} has {remainingSec}s to {actionText}!",
                        "#f39c12");
                }
            }

            if (elapsed >= maxAllowedTime)
            {
                UltimateRulesManager.DiscStationaryStartTime = Time.time;
                UltimateRulesManager.LastPreStallAnnounced = 0;

                PlayerTeam? opposingTeam = PlayerUtils.GetOpposingTeam(responsibleTeam);
                if (opposingTeam == null) return;

                if (UltimateRulesManager.IsPullPlay)
                {
                    UltimateRulesManager.IsPullPlay = false;
                    UltimateRulesManager.IsCurrentThrowPull = false;
                    UltimateRulesManager.LastTurnoverTeam = responsibleTeam;
                    UltimateRulesManager.OffensiveTeam = opposingTeam.Value;

                    float attackingBrickZ = (opposingTeam.Value == PlayerTeam.Blue)
                        ? -UltimateRulesManager.BrickMarkZ
                        : UltimateRulesManager.BrickMarkZ;
                    Vector3 penaltySpot = new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, attackingBrickZ);

                    FlattenAndFreezeDiscOnGround(disc, rb, penaltySpot);
                    UltimateRulesManager.BroadcastAnnouncement(
                        $"DELAY OF GAME on {responsibleTeam} (Failed to Pull)! {opposingTeam.Value} awarded disc at Attacking Brick Mark!",
                        "#e74c3c");
                }
                else
                {
                    UltimateRulesManager.LastTurnoverTeam = responsibleTeam;
                    UltimateRulesManager.OffensiveTeam = opposingTeam.Value;
                    UltimateRulesManager.LastThrower = null;
                    UltimateRulesManager.SecondLastThrower = null;

                    UltimateRulesManager.BroadcastAnnouncement(
                        $"DELAY OF GAME! {responsibleTeam} failed to pick up the disc in {maxAllowedTime:F0}s -> TURNOVER! {opposingTeam.Value} Disc!",
                        "#e74c3c");
                }
            }
        }

        [HarmonyPostfix]
        public static void Postfix(Puck __instance)
        {
            if (!NetworkRoles.IsServer) return;
            if (__instance.IsReplay) return;

            Rigidbody rb = __instance.Rigidbody;
            if (rb == null) return;

            if (Time.fixedTime != _lastWindTickTime)
            {
                _lastWindTickTime = Time.fixedTime;
                UltimateWindManager.ServerFixedUpdate();
                UltimateWarmupPlayground.OnServerWarmupTick();
            }


            bool isWarmup = UltimateRulesManager.IsWarmup;
            var ds = UltimateRulesManager.GetDiscState(__instance);

            if (isWarmup)
            {
                LoadDiscState(ds);
            }

            try
            {
                GamePhase currentPhase = GlobalStateManager.GameState.Phase;
                if (currentPhase != GamePhase.None)
                {
                    if (currentPhase != UltimateRulesManager.LastObservedPhase)
                    {
                        GamePhase prevPhase = UltimateRulesManager.LastObservedPhase;
                        UltimateRulesManager.LastObservedPhase = currentPhase;
                        OnGamePhaseChanged(__instance, prevPhase, currentPhase);
                    }

                    if (currentPhase == GamePhase.FaceOff)
                    {
                        EnforceGoalLineLineup(__instance);
                        return;
                    }

                    if (!UltimateRulesManager.IsLiveDiscPhase)
                    {
                        if (__instance == UltimateRulesManager.GoalCelebrationDisc &&
                            UltimateRulesManager.GoalCelebrationHolder != null)
                        {
                            Player celebHolder = UltimateRulesManager.GoalCelebrationHolder;
                            if (celebHolder.IsCharacterSpawned && celebHolder.Stick != null && celebHolder.PlayerBody != null)
                            {
                                rb.isKinematic = true;
                                ClientDiscFollower.ComputeHandGripTransform(celebHolder, 1, out Vector3 gripPos, out Quaternion discRot);
                                rb.position = gripPos;
                                rb.rotation = discRot;
                                __instance.transform.SetPositionAndRotation(gripPos, discRot);
                            }
                            else
                            {
                                UltimateRulesManager.GoalCelebrationHolder = null;
                                UltimateRulesManager.GoalCelebrationDisc = null;
                                UltimateNetworkSync.ServerBroadcastHolderState(null, 0, __instance);
                            }
                        }
                        return;
                    }
                }

                if (!isWarmup && UltimateRulesManager.IsPullPlay)
                {
                    EnforcePrePullGoalLineOffsides();
                }

                // -----------------------------------------------------------------
                // A. IF DISC IS CURRENTLY HELD BY A PLAYER
                // -----------------------------------------------------------------
                if (UltimateRulesManager.Holder != null)
                {
                    Player holder = UltimateRulesManager.Holder;
                    if (!holder.IsCharacterSpawned || holder.Stick == null || holder.PlayerBody == null || holder.PlayerInput == null)
                    {
                        UltimateRulesManager.ClearPivotAnchor(holder != null ? holder.OwnerClientId : ulong.MaxValue);
                        UltimateRulesManager.Holder = null;
                        UltimateRulesManager.IsHolderPivotLocked = false;
                        UltimateNetworkSync.ServerBroadcastHolderState(null, 0, __instance);
                        rb.isKinematic = false;
                        UltimateRulesManager.UnfreezeDisc(__instance);
                        return;
                    }

                    float holdTime = Time.time - UltimateRulesManager.CatchTime;
                    Rigidbody bodyRb = holder.PlayerBody.Rigidbody;

                    // --- MOMENTUM CARRY-OVER GRACE PERIOD -> ACTIVE PIVOT LUNGE ---
                    if (!UltimateRulesManager.IsHolderPivotLocked)
                    {
                        Vector3 bodyVel = bodyRb != null ? bodyRb.linearVelocity : Vector3.zero;
                        Vector3 horizVel = new Vector3(bodyVel.x, 0f, bodyVel.z);
                        float horizSpeed = horizVel.magnitude;

                        if (holdTime < UltimateRulesManager.CatchMomentumGraceDuration && horizSpeed > 0.45f)
                        {
                            if (bodyRb != null && !bodyRb.isKinematic)
                            {
                                Vector3 newHorizVel = Vector3.MoveTowards(
                                    horizVel,
                                    Vector3.zero,
                                    UltimateRulesManager.CatchMomentumDecelRate * Time.fixedDeltaTime
                                );
                                bodyRb.linearVelocity = new Vector3(newHorizVel.x, bodyVel.y, newHorizVel.z);

                                Vector3 angVel = bodyRb.angularVelocity;
                                bodyRb.angularVelocity = new Vector3(0f, angVel.y, 0f);
                            }
                        }

                        bool isDiveSkid = UltimateDiveMod.PendingDiveCatchRecover.ContainsKey(holder.NetworkObjectId);
                        float maxGrace = isDiveSkid ? 0.85f : UltimateRulesManager.CatchMomentumGraceDuration;
                        float decelRate = isDiveSkid ? 6.5f : UltimateRulesManager.CatchMomentumDecelRate;

                        bool stillCarryingMomentum =
                            (holdTime < maxGrace && horizSpeed > 0.45f) ||
                            (!holder.PlayerBody.IsGrounded && holdTime < 0.90f);

                        if (stillCarryingMomentum)
                        {
                            if (bodyRb != null && !bodyRb.isKinematic)
                            {
                                if (holder.PlayerBody.IsGrounded)
                                {
                                    Vector3 newHorizVel = Vector3.MoveTowards(
                                        horizVel,
                                        Vector3.zero,
                                        decelRate * Time.fixedDeltaTime
                                    );
                                    bodyRb.linearVelocity = new Vector3(newHorizVel.x, bodyVel.y, newHorizVel.z);
                                }

                                Vector3 angVel = bodyRb.angularVelocity;
                                bodyRb.angularVelocity = new Vector3(0f, angVel.y, 0f);
                            }
                        }
                        else
                        {
                            UltimateRulesManager.IsHolderPivotLocked = true;
                            EstablishPivotAfterMomentumStop(holder, isWarmup);
                        }
                    }

                   rb.isKinematic = true;

                    ulong clientId = holder.OwnerClientId;
                    if (!UltimateRulesManager.WindupTrackers.TryGetValue(clientId, out var tracker))
                    {
                        tracker = new UltimateRulesManager.ThrowMotionTracker();
                        UltimateRulesManager.WindupTrackers[clientId] = tracker;
                    }

                    UltimateThrowType throwType = UltimateRulesManager.DetermineThrowType(holder, out float spinSign);
                    throwType = tracker.ResolveThrowTypeDuringArm(holder, throwType, ref spinSign);
                    sbyte spinByte = (sbyte)(spinSign >= 0f ? 1 : -1);

                    ulong discNetId = (__instance.NetworkObject != null) ? __instance.NetworkObjectId : 0UL;
                    if (!UltimateNetworkSync.ClientDiscStates.TryGetValue(discNetId, out var syncState) ||
                        syncState.HolderClientId != holder.OwnerClientId ||
                        syncState.ThrowStyle != spinByte)
                    {
                        UltimateNetworkSync.ServerBroadcastHolderState(holder, spinByte, __instance);
                    }

                    ClientDiscFollower.ComputeHandGripTransform(holder, spinByte, out Vector3 gripPos, out Quaternion discRot);

                    rb.position = gripPos;
                    rb.rotation = discRot;
                    __instance.transform.SetPositionAndRotation(gripPos, discRot);

                    Vector3 handPos = UltimateRulesManager.GetHandWorldPosition(holder.Stick);
                    Vector3 aimForward = (handPos - holder.PlayerBody.transform.position);
                    aimForward.y = 0f;
                    if (aimForward.sqrMagnitude < 0.001f) aimForward = holder.PlayerBody.transform.forward;
                    aimForward.Normalize();

                    float hyzerAngle = holder.Stick.BladeAngle * UltimateVisualTuning.WristRollMultiplier;

                    bool isLmbClutchHeld = UltimateDiveMod.ClientThrowClutchHeld.TryGetValue(clientId, out bool held) && held;
                    Vector2 currentStickAngle = holder.PlayerInput.StickRaycastOriginAngleInput.ServerValue;
                    bool isLeftHanded = holder.Handedness == PlayerHandedness.Left;
                    float pivotExt01 = UltimateRulesManager.GetPivotExtension01(holder);

                    PlayerBodyNetVars.SetIsSprinting(holder.PlayerBody, false);

                    // --- MARKER-BASED 10-SECOND STALL COUNT & DOUBLE-TEAM CHECK (runs BEFORE throw release) ---
                    if (!isWarmup && !UltimateRulesManager.IsPullPlay)
                    {
                        if (UpdateMarkerAndStallCount(__instance, holder, tracker, aimForward, rb))
                        {
                            return;
                        }
                    }
                    else if (!isWarmup && UltimateRulesManager.IsPullPlay && holdTime > 0.5f)
                    {
                        const float maxPullHoldTime = 15.0f;
                        int pullRemaining = Mathf.CeilToInt(maxPullHoldTime - holdTime);

                        if (pullRemaining <= 5 && pullRemaining >= 1 && pullRemaining != UltimateRulesManager.LastPullHoldAnnounced)
                        {
                            if (pullRemaining == 5 || pullRemaining <= 3)
                            {
                                UltimateRulesManager.LastPullHoldAnnounced = pullRemaining;
                                UltimateRulesManager.BroadcastAnnouncement($"PULL CLOCK: {pullRemaining}s to throw the Pull!", "#e67e22");
                            }
                        }

                        if (holdTime >= maxPullHoldTime)
                        {
                            UltimateRulesManager.LastPullHoldAnnounced = 0;
                            tracker.CancelArm();
                            holder.PlayerBody.Server_Unfreeze();
                            UltimateRulesManager.ClearPivotAnchor(holder.OwnerClientId);

                            PlayerTeam pullerTeam = UltimateRulesManager.GetTeam(holder);
                            PlayerTeam? receivingTeam = PlayerUtils.GetOpposingTeam(pullerTeam);

                            UltimateRulesManager.Holder = null;
                            UltimateRulesManager.IsHolderPivotLocked = false;
                            UltimateRulesManager.IsPullPlay = false;
                            UltimateRulesManager.IsCurrentThrowPull = false;
                            UltimateRulesManager.IsDiscInFlight = false;
                            UltimateRulesManager.IsDiscTumblingOnGround = false;
                            UltimateRulesManager.WasTippedInFlight = false;
                            UltimateRulesManager.WasDefensiveBlock = false;
                            UltimateRulesManager.LastDeflector = null;
                            UltimateRulesManager.ActiveMarker = null;
                            UltimateRulesManager.IsDoubleTeamActive = false;
                            UltimateRulesManager.DoubleTeamPenaltyUntil = 0f;
                            UltimateRulesManager.SecondLastThrower = null;
                            UltimateRulesManager.LastTurnoverTeam = pullerTeam;
                            UltimateRulesManager.OffensiveTeam = receivingTeam ?? PlayerTeam.None;
                            UltimateRulesManager.ReleaseTime = Time.time;
                            UltimateRulesManager.GroundPickupUnlockTime = Time.time + 0.45f;
                            UltimateNetworkSync.ServerBroadcastHolderState(null, 0, __instance);

                            float attackingBrickZ = (receivingTeam == PlayerTeam.Blue)
                                ? -UltimateRulesManager.BrickMarkZ
                                : UltimateRulesManager.BrickMarkZ;
                            Vector3 penaltySpot = new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, attackingBrickZ);

                            FlattenAndFreezeDiscOnGround(__instance, rb, penaltySpot, resetPreStallTimer: true);
                            UltimateRulesManager.BroadcastAnnouncement(
                                $"DELAY OF GAME on {pullerTeam} (Failed to Pull)! {UltimateRulesManager.OffensiveTeam} awarded disc at Attacking Brick Mark!",
                                "#e74c3c");
                            return;
                        }
                    }

                    // Guard against accidental throw if player caught the disc while holding LMB to track it
                    if (tracker.RequireFreshLmbPress)
                    {
                        if (!isLmbClutchHeld)
                        {
                            tracker.RequireFreshLmbPress = false;
                        }
                    }
                    else if (!tracker.IsArmed)
                    {
                        if (isLmbClutchHeld && holdTime > 0.08f)
                        {
                            tracker.BeginArm(holder.PlayerBody, holder.Stick, currentStickAngle, holder.Stick.BladeAngle, throwType);
                        }
                    }
                    else
                    {
                        if (isLmbClutchHeld)
                        {
                            tracker.UpdateArm(
                                holder.PlayerBody,
                                holder.Stick,
                                currentStickAngle,
                                holder.Stick.BladeAngle,
                                isLeftHanded,
                                throwType,
                                pivotExt01,
                                Time.fixedDeltaTime);
                        }
                        else
                        {
                            ExecuteMotionThrow(
                                __instance,
                                holder,
                                tracker,
                                currentStickAngle,
                                aimForward,
                                throwType,
                                hyzerAngle,
                                spinSign,
                                isLeftHanded,
                                pivotExt01);
                            return;
                        }
                    }

                    return;
                }

                if (UltimateRulesManager.IsDiscForceGrounded)
                {
                    FlattenAndFreezeDiscOnGround(__instance, rb, UltimateRulesManager.ForcedGroundSpot);
                }

                // -----------------------------------------------------------------
                // B. TRACK IN-BOUNDS FLIGHT CROSSING POINT FOR ACCURATE OOB SPOTS
                // -----------------------------------------------------------------
                Vector3 discPos = __instance.transform.position;
                bool isOutOfBounds = UltimateRulesManager.IsPositionOutOfBounds(discPos);

                if (UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround)
                {
                    if (!isOutOfBounds)
                    {
                        UltimateRulesManager.LastInBoundsFlightPos = discPos;
                        UltimateRulesManager.WentOutOfBoundsInFlight = false;
                    }
                    else
                    {
                        UltimateRulesManager.WentOutOfBoundsInFlight = true;
                    }
                }

                // -----------------------------------------------------------------
                // C. SWEPT HAND CATCH (LEVEL vs BLADED), ANTI-JUGGLE & GROUND PICKUP
                // -----------------------------------------------------------------
                float timeSinceRelease = Time.time - UltimateRulesManager.ReleaseTime;
                bool isAirborne = UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround;

                Vector3 vel = rb.linearVelocity;
                float discSpeed = vel.magnitude;
                Vector3 sweptStartPos = (timeSinceRelease > Time.fixedDeltaTime * 1.5f)
                    ? discPos - vel * Time.fixedDeltaTime
                    : discPos;

                {
                    var allPlayers = PlayerRegistry.GetPlayers(false);

                    Vector3 discUp = __instance.transform.up;
                    float discFlatness = Mathf.Clamp01(Mathf.Abs(discUp.y));
                    float bladeFactor = 1f - discFlatness;

                    // Tuning knobs for 50/50 arbitration & post-block separation:
                    const float SimultaneousOffenseTieWindow = 0.08f;   // 8 cm window where a true 50/50 goes to Offense (set 0f for pure closest-hand)
                    const float PostDefensiveBlockCatchLockout = 0.10f; // Brief lockout so a hand-blocked disc isn't instantly caught 1 tick later

                    bool inDefensiveBlockLockout = !isWarmup &&
                                                   UltimateRulesManager.WasDefensiveBlock &&
                                                   (Time.time - UltimateRulesManager.LastDeflectionTime < PostDefensiveBlockCatchLockout);

                    // Order-independent ground pickup candidate
                    Player bestGroundPicker = null;
                    float bestGroundDist = float.MaxValue;

                    // Order-independent airborne catch candidates
                    Player bestAnyCatcher = null;
                    float bestAnyCatchDist = float.MaxValue;
                    float bestAnyCatchT = float.MaxValue;

                    Player bestOffenseCatcher = null;
                    float bestOffenseCatchDist = float.MaxValue;
                    float bestOffenseCatchT = float.MaxValue;

                    // Order-independent airborne deflection fallback (only used if NO player cleanly catches this tick)
                    Player bestDeflector = null;
                    Vector3 bestDeflectCenter = Vector3.zero;
                    bool bestDeflectIsHand = false;
                    float bestDeflectDist = float.MaxValue;
                    float bestDeflectT = float.MaxValue;

                    foreach (Player player in allPlayers)
                    {
                        if (player == null || !player.IsCharacterSpawned || player.Stick == null || player.PlayerBody == null)
                            continue;
                            
                        if (isWarmup && !UltimateWarmupPlayground.CanPlayerInteractWithWarmupDisc(player, __instance, ds))
                            continue;

                        if (isWarmup && UltimateNetworkSync.IsPlayerHoldingAnyDisc(player.OwnerClientId))
                            continue;

                        PlayerTeam playerTeam = UltimateRulesManager.GetTeam(player);

                        Vector3 handPos = UltimateRulesManager.GetHandWorldPosition(player.Stick, out _, out Vector3 shaftDir);
                        Vector3 bodyBasePos = player.PlayerBody.transform.position;
                        bool isDiving = UltimateDiveMod.IsPlayerDiving(player);

                        Vector3 closestDiscPt = ClosestPointOnSegment(sweptStartPos, discPos, handPos, out float sweepT);
                        float sweptHandDist = Vector3.Distance(closestDiscPt, handPos);

                        Vector3 chestCatchPt = bodyBasePos + Vector3.up * 1.05f + player.PlayerBody.transform.forward * 0.25f;
                        float chestDist = Vector3.Distance(closestDiscPt, chestCatchPt);

                        // 1. GROUND PICKUP (requires intentionally placing your hand on the disc)
                        if (!isAirborne)
                        {
                            if (Time.time < UltimateRulesManager.GroundPickupUnlockTime)
                                continue;

                            if (player == UltimateRulesManager.LastThrower && timeSinceRelease < 0.35f)
                                continue;

                            const float GroundPickupHorizRadius = 0.42f; // Disc radius (0.24m) + hand palm (~0.18m)
                            const float GroundPickupMaxHeight   = 0.38f; // Hand must actually be lowered down to the disc

                            float horizHandDist = Vector2.Distance(
                                new Vector2(closestDiscPt.x, closestDiscPt.z),
                                new Vector2(handPos.x, handPos.z));

                            // Note: handPos.y can dip slightly below ground due to ArmVerticalMultiplier when reaching down
                            float handHeightOffset = handPos.y - closestDiscPt.y;
                            bool handAtDisc = (horizHandDist <= GroundPickupHorizRadius) &&
                                              (handHeightOffset <= GroundPickupMaxHeight) &&
                                              (handHeightOffset >= -0.45f);

                            if (handAtDisc)
                            {
                                bool canPickup = false;
                                if (isWarmup)
                                {
                                    canPickup = true;
                                }
                                else if (UltimateRulesManager.IsPullPlay)
                                {
                                    canPickup = (playerTeam == UltimateRulesManager.PullingTeam);
                                }
                                else
                                {
                                    bool isOnTurnoverTeam = (UltimateRulesManager.LastTurnoverTeam != PlayerTeam.None && playerTeam == UltimateRulesManager.LastTurnoverTeam);
                                    bool isThrowerAfterOwnTurnover = (UltimateRulesManager.IsDiscTumblingOnGround && player == UltimateRulesManager.LastThrower);

                                    if (!isOnTurnoverTeam && !isThrowerAfterOwnTurnover &&
                                        (UltimateRulesManager.OffensiveTeam == PlayerTeam.None || playerTeam == UltimateRulesManager.OffensiveTeam))
                                    {
                                        canPickup = true;
                                    }
                                }

                                if (canPickup)
                                {
                                    float groundMetric = sweptHandDist;
                                    if (groundMetric < bestGroundDist)
                                    {
                                        bestGroundDist = groundMetric;
                                        bestGroundPicker = player;
                                    }
                                }
                            }
                            continue;
                        }

                        // 2. AIRBORNE INTERACTIONS (collect all candidates first, resolve after loop)
                        if (player == UltimateRulesManager.LastThrower)
                        {
                            if (timeSinceRelease < 0.35f && !UltimateRulesManager.WasTippedInFlight)
                                continue;
                            if (UltimateRulesManager.WasDefensiveBlock)
                                continue;
                        }

                        if (!isWarmup && UltimateRulesManager.IsCurrentThrowPull && !UltimateRulesManager.WasTippedInFlight && playerTeam == UltimateRulesManager.PullingTeam)
                            continue;

                        bool canAttemptAirPlay = isWarmup ||
                                                 (player != UltimateRulesManager.LastThrower) ||
                                                 (UltimateRulesManager.WasTippedInFlight && !UltimateRulesManager.WasDefensiveBlock);

                        if (!canAttemptAirPlay)
                            continue;

                        bool isPointBlankMarkBlock = !isWarmup &&
                                                     UltimateRulesManager.LastThrower != null &&
                                                     UltimateRulesManager.AreOpponents(player, UltimateRulesManager.LastThrower) &&
                                                     timeSinceRelease < 0.22f &&
                                                     Vector3.Distance(bodyBasePos, UltimateRulesManager.LastThrower.PlayerBody.transform.position) < 3.2f;

                        Quaternion handAimRot = Quaternion.LookRotation(shaftDir, Vector3.up) *
                                                Quaternion.Euler(0f, 0f, player.Stick.BladeAngle * UltimateVisualTuning.WristRollMultiplier);
                        Vector3 handNormal = handAimRot * Vector3.up;
                        float handPlaneMatch = Mathf.Abs(Vector3.Dot(handNormal, discUp));

                        float baseCatchRadius = Mathf.Lerp(0.35f, 0.60f, Mathf.Pow(discFlatness, 0.85f));
                        float wristMatchBonus = bladeFactor * handPlaneMatch * 0.14f;
                        float speedPenalty = Mathf.Lerp(0f, 0.07f, Mathf.Clamp01((discSpeed - 12f) / 10f)) * bladeFactor;
                        float cleanCatchRadius = baseCatchRadius + wristMatchBonus - speedPenalty;
                        if (isDiving)
                        {
                            cleanCatchRadius += 0.28f;
                        }

                        bool isRecoveringOwnBobble = UltimateRulesManager.WasTippedInFlight &&
                                                     UltimateRulesManager.LastDeflector == player &&
                                                     (Time.time - UltimateRulesManager.LastDeflectionTime > 0.10f);
                        if (isRecoveringOwnBobble)
                        {
                            cleanCatchRadius = Mathf.Max(cleanCatchRadius, 0.64f);
                        }

                        bool caughtByHand = !inDefensiveBlockLockout && !isPointBlankMarkBlock && (sweptHandDist <= cleanCatchRadius);
                        bool caughtInBreadbasket = !inDefensiveBlockLockout && !isPointBlankMarkBlock && (discFlatness > 0.72f && chestDist <= 0.42f && sweptHandDist <= 0.80f);

                        if (caughtByHand || caughtInBreadbasket)
                        {
                            float catchMetric = caughtByHand ? sweptHandDist : Mathf.Min(sweptHandDist, chestDist + 0.15f);

                            if (bestAnyCatcher == null ||
                                catchMetric < bestAnyCatchDist - 0.015f ||
                                (Mathf.Abs(catchMetric - bestAnyCatchDist) <= 0.015f && sweepT < bestAnyCatchT))
                            {
                                bestAnyCatcher = player;
                                bestAnyCatchDist = catchMetric;
                                bestAnyCatchT = sweepT;
                            }

                            if (!isWarmup &&
                                UltimateRulesManager.OffensiveTeam != PlayerTeam.None &&
                                playerTeam == UltimateRulesManager.OffensiveTeam)
                            {
                                if (bestOffenseCatcher == null ||
                                    catchMetric < bestOffenseCatchDist - 0.015f ||
                                    (Mathf.Abs(catchMetric - bestOffenseCatchDist) <= 0.015f && sweepT < bestOffenseCatchT))
                                {
                                    bestOffenseCatcher = player;
                                    bestOffenseCatchDist = catchMetric;
                                    bestOffenseCatchT = sweepT;
                                }
                            }

                            // Clean catch candidates should not also be evaluated as tips
                            continue;
                        }

                        if (player == UltimateRulesManager.LastDeflector && (Time.time - UltimateRulesManager.LastDeflectionTime < 0.45f))
                            continue;

                        float outerTipRadius = isPointBlankMarkBlock
                            ? (UltimateRulesManager.MarkBlockHandRadius + bladeFactor * 0.06f + (isDiving ? 0.22f : 0f))
                            : (Mathf.Lerp(0.64f, 0.72f, bladeFactor) + (isDiving ? 0.25f : 0f));
                        if (sweptHandDist <= outerTipRadius)
                        {
                            bool betterHandTip = !bestDeflectIsHand ||
                                                 sweptHandDist < bestDeflectDist - 0.015f ||
                                                 (Mathf.Abs(sweptHandDist - bestDeflectDist) <= 0.015f && sweepT < bestDeflectT);

                            if (betterHandTip)
                            {
                                bestDeflector = player;
                                bestDeflectCenter = handPos;
                                bestDeflectIsHand = true;
                                bestDeflectDist = sweptHandDist;
                                bestDeflectT = sweepT;
                            }
                            continue;
                        }

                        float horizBodyDist = Vector2.Distance(
                            new Vector2(discPos.x, discPos.z),
                            new Vector2(bodyBasePos.x, bodyBasePos.z));
                        float relativeHeight = discPos.y - bodyBasePos.y;

                        if (!bestDeflectIsHand && horizBodyDist <= 0.45f && relativeHeight >= 0.05f && relativeHeight <= 1.70f)
                        {
                            if (horizBodyDist < bestDeflectDist)
                            {
                                bestDeflector = player;
                                bestDeflectCenter = bodyBasePos + Vector3.up * Mathf.Clamp(relativeHeight, 0.3f, 1.3f);
                                bestDeflectIsHand = false;
                                bestDeflectDist = horizBodyDist;
                                bestDeflectT = sweepT;
                            }
                        }
                    }

                    // --- RESOLVE WINNER AFTER EVALUATING ALL PLAYERS ---
                    if (!isAirborne)
                    {
                        if (bestGroundPicker != null)
                        {
                            HandlePlayerCatch(__instance, bestGroundPicker);
                            return;
                        }
                    }
                    else
                    {
                        if (bestAnyCatcher != null)
                        {
                            Player winningCatcher = bestAnyCatcher;

                            // Official Ultimate rule: true simultaneous 50/50 catch goes to Offense
                            if (!isWarmup &&
                                SimultaneousOffenseTieWindow > 0f &&
                                bestOffenseCatcher != null &&
                                bestOffenseCatcher != bestAnyCatcher &&
                                (bestOffenseCatchDist - bestAnyCatchDist) <= SimultaneousOffenseTieWindow)
                            {
                                winningCatcher = bestOffenseCatcher;
                            }

                            HandlePlayerCatch(__instance, winningCatcher);
                            return;
                        }

                        if (bestDeflector != null)
                        {
                            ApplyAirborneDeflection(__instance, rb, bestDeflector, bestDeflectCenter, isHandTip: bestDeflectIsHand, bladeFactor: bladeFactor);
                        }
                    }
                }

                // A disc on one of the park's courses flies by the park's rules: trees, slopes and water
                if (isWarmup && UltimateGolfPhysics.Tick(__instance, ds, rb))
                {
                    if (UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround && !ds.GolfDropping)
                    {
                        ApplyFrisbeeAerodynamics(__instance, rb);
                    }
                    return;
                }

                // -----------------------------------------------------------------
                // D. RIM GROUND COLLISION, TUMBLING, OOB PULLS & TURNOVER CHECK
                // -----------------------------------------------------------------
                float minCenterY = ClientDiscFollower.GetMinimumCenterHeightForRotation(__instance.transform.rotation)
                                 + UltimatePark.FloorUnder(discPos);
                bool rimTouchingGround = (discPos.y <= minCenterY + 0.025f);

                if (rimTouchingGround)
                {
                    ResolveRimGroundContactAndTumble(__instance, rb, minCenterY);
                }

                if (UltimateRulesManager.IsDiscInFlight)
                {
                    if (isOutOfBounds && rimTouchingGround)
                    {
                        UltimateRulesManager.IsDiscInFlight = false;
                        UltimateRulesManager.IsDiscTumblingOnGround = false;

                        Vector3 crossingSpot = UltimateRulesManager.WentOutOfBoundsInFlight
                            ? UltimateRulesManager.LastInBoundsFlightPos
                            : discPos;
                        if (isWarmup)
                        {
                            UltimateWarmupPlayground.OnServerWarmupDiscGrounded(__instance, ds);
                        }
                        if (isWarmup)
                        {
                            FlattenAndFreezeDiscOnGround(__instance, rb, GetWarmupSidelineReturnSpot(discPos));
                            return;
                        }

                        bool wasPull = UltimateRulesManager.IsCurrentThrowPull;
                        bool wasDroppedPull = wasPull && UltimateRulesManager.WasTippedInFlight &&
                                              UltimateRulesManager.LastDeflector != null &&
                                              UltimateRulesManager.GetTeam(UltimateRulesManager.LastDeflector) != UltimateRulesManager.PullingTeam;

                        AnnounceTurnover(isOutOfBounds: true, outOfBoundsCrossingSpot: crossingSpot);

                        Vector3 legalSpot = (wasPull && !wasDroppedPull)
                            ? GetOutOfBoundsPullSpot(crossingSpot, UltimateRulesManager.OffensiveTeam)
                            : GetLegalFieldSpotAfterTurnover(crossingSpot);

                        UltimateRulesManager.IsCurrentThrowPull = false;
                        FlattenAndFreezeDiscOnGround(__instance, rb, legalSpot);
                        return;
                    }

                    if (rimTouchingGround && timeSinceRelease > 0.08f && !UltimateRulesManager.IsDiscTumblingOnGround)
                    {
                        UltimateRulesManager.IsDiscTumblingOnGround = true;
                        UltimateRulesManager.FirstGroundTouchTime = Time.time;

                        if (isWarmup)
                        {
                            UltimateWarmupPlayground.OnServerWarmupDiscGrounded(__instance, ds);
                        }

                        if (!isWarmup)
                        {
                            bool wasPull = UltimateRulesManager.IsCurrentThrowPull;
                            bool wasDroppedPull = wasPull && UltimateRulesManager.WasTippedInFlight &&
                                                  UltimateRulesManager.LastDeflector != null &&
                                                  UltimateRulesManager.GetTeam(UltimateRulesManager.LastDeflector) != UltimateRulesManager.PullingTeam;
                            AnnounceTurnover(isOutOfBounds: false, outOfBoundsCrossingSpot: discPos);

                            if ((!wasPull || wasDroppedPull) && Mathf.Abs(discPos.z) > UltimateRulesManager.EndzoneZThreshold)
                            {
                                UltimateRulesManager.IsDiscInFlight = false;
                                UltimateRulesManager.IsDiscTumblingOnGround = false;
                                UltimateRulesManager.IsCurrentThrowPull = false;
                                FlattenAndFreezeDiscOnGround(__instance, rb, GetLegalFieldSpotAfterTurnover(discPos));
                                return;
                            }
                        }
                    }
                }

                if (UltimateRulesManager.IsDiscTumblingOnGround)
                {
                    if (isOutOfBounds)
                    {
                        UltimateRulesManager.IsDiscInFlight = false;
                        UltimateRulesManager.IsDiscTumblingOnGround = false;

                        if (isWarmup)
                        {
                            Vector3 sidelineSpot = GetWarmupSidelineReturnSpot(discPos);
                            FlattenAndFreezeDiscOnGround(__instance, rb, sidelineSpot);
                            UltimateWarmupPlayground.OnServerWarmupDiscRested(__instance, ds, sidelineSpot);
                            return;
                        }

                        bool wasPull = UltimateRulesManager.IsCurrentThrowPull;
                        bool wasDroppedPull = wasPull && UltimateRulesManager.WasTippedInFlight &&
                                              UltimateRulesManager.LastDeflector != null &&
                                              UltimateRulesManager.GetTeam(UltimateRulesManager.LastDeflector) != UltimateRulesManager.PullingTeam;
                        UltimateRulesManager.IsCurrentThrowPull = false;

                        if (wasPull && !wasDroppedPull)
                        {
                            Vector3 pullSpot = GetOutOfBoundsPullSpot(discPos, UltimateRulesManager.OffensiveTeam);
                            UltimateRulesManager.BroadcastAnnouncement($"PULL ROLLED OUT OF BOUNDS! Centered at (X=0, Z={pullSpot.z:F0}m) for {UltimateRulesManager.OffensiveTeam}!", "#ffe97f");
                            FlattenAndFreezeDiscOnGround(__instance, rb, pullSpot);
                        }
                        else
                        {
                            FlattenAndFreezeDiscOnGround(__instance, rb, GetLegalFieldSpotAfterTurnover(discPos));
                        }
                        return;
                    }

                    float speed = rb.linearVelocity.magnitude;
                    float tumbleTime = Time.time - UltimateRulesManager.FirstGroundTouchTime;
                    if ((speed < 0.35f && rimTouchingGround) || tumbleTime > 4.0f)
                    {
                        UltimateRulesManager.IsDiscInFlight = false;
                        UltimateRulesManager.IsDiscTumblingOnGround = false;
                        UltimateRulesManager.IsCurrentThrowPull = false;

                        Vector3 finalPos = __instance.transform.position;
                        Vector3 restSpot = isWarmup
                            ? GetWarmupSidelineReturnSpot(finalPos)
                            : GetLegalFieldSpotAfterTurnover(finalPos);

                        FlattenAndFreezeDiscOnGround(__instance, rb, restSpot);
                        if (isWarmup) UltimateWarmupPlayground.OnServerWarmupDiscRested(__instance, ds, restSpot);
                        return;
                    }
                }
                else if (UltimateRulesManager.IsDiscForceGrounded ||
                         (!UltimateRulesManager.IsDiscInFlight && rimTouchingGround && rb.linearVelocity.sqrMagnitude < 0.05f))
                {
                    bool waitingForPullPickup = UltimateRulesManager.IsPullPlay && UltimateRulesManager.Holder == null;
                    Vector3 restSpot = UltimateRulesManager.IsDiscForceGrounded
                        ? UltimateRulesManager.ForcedGroundSpot
                        : (waitingForPullPickup
                            ? new Vector3(discPos.x, UltimateVisualTuning.DiscHalfThickness + 0.01f, discPos.z)
                            : (isWarmup ? GetWarmupSidelineReturnSpot(discPos) : GetLegalFieldSpotAfterTurnover(discPos)));

                    FlattenAndFreezeDiscOnGround(__instance, rb, restSpot);

                    if (!isWarmup)
                    {
                        UpdateGroundedDiscPreStall(__instance, rb);
                    }
                    return;
                }

                // -----------------------------------------------------------------
                // E. FRISBEE AERODYNAMICS IN FLIGHT
                // -----------------------------------------------------------------
                if (isWarmup)
                {
                    UltimateWarmupPlayground.OnServerWarmupDiscFlightTick(__instance, ds, rb);
                }
                if (UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround)
                {
                    ApplyFrisbeeAerodynamics(__instance, rb);
                }
            }
            finally
            {
                SaveDiscState(ds);
                if (isWarmup)
                {
                    UltimateRulesManager.Holder = null;
                }
            }
        }

        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
        {
            return ClosestPointOnSegment(a, b, point, out _);
        }

        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point, out float t)
        {
            Vector3 ab = b - a;
            float sqrLen = ab.sqrMagnitude;
            if (sqrLen < 0.00001f)
            {
                t = 0f;
                return a;
            }
            t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / sqrLen);
            return a + ab * t;
        }

        private struct DoubleTeamCandidate
        {
            public Player Player;
            public Vector3 Pos;
            public float HorizDist;
            public bool InsideStrictRadius;
        }

        private static bool IsDefenderGuardingAnotherAttacker(
            Vector3 defPos,
            float defToHolderHorizDist,
            Player holder,
            PlayerTeam holderTeam,
            IEnumerable<Player> allPlayers)
        {
            foreach (var other in allPlayers)
            {
                if (other == null || other == holder || !other.IsCharacterSpawned || other.PlayerBody == null)
                    continue;

                if (UltimateRulesManager.GetTeam(other) != holderTeam)
                    continue;

                Vector3 toOther = other.PlayerBody.transform.position - defPos;
                toOther.y = 0f;
                float defToOtherDist = toOther.magnitude;

                // Must be tightly guarding the other attacker AND clearly closer to them than to the thrower
                if (defToOtherDist <= UltimateRulesManager.DoubleTeamGuardOtherRadius &&
                    defToOtherDist + 0.25f < defToHolderHorizDist)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool UpdateMarkerAndStallCount(
            Puck disc,
            Player holder,
            UltimateRulesManager.ThrowMotionTracker tracker,
            Vector3 aimForward,
            Rigidbody rb)
        {
            PlayerTeam holderTeam = UltimateRulesManager.GetTeam(holder);
            if (holderTeam != PlayerTeam.Blue && holderTeam != PlayerTeam.Red) return false;

            var allPlayers = PlayerRegistry.GetPlayers(false);
            Vector3 holderPos = holder.PlayerBody.transform.position;

            float dtRadius = UltimateRulesManager.DoubleTeamRadius;
            float dtPressCheckRadius = dtRadius + 0.35f;

            Player closestMarker = null;
            float closestMarkerDist = float.MaxValue;
            var activeDoubleTeamCandidates = new List<DoubleTeamCandidate>();

            foreach (var p in allPlayers)
            {
                if (p == null || p == holder || !p.IsCharacterSpawned || p.PlayerBody == null)
                    continue;

                if (!UltimateRulesManager.AreOpponents(holder, p))
                    continue;

                Vector3 defPos = p.PlayerBody.transform.position;
                Vector3 delta = defPos - holderPos;
                delta.y = 0f;
                float horizDist = delta.magnitude;

                bool withinMarker = horizDist <= UltimateRulesManager.MarkerRadius;
                bool withinStrictDt = dtRadius > 0.01f && horizDist <= dtRadius;
                bool withinPressDt = dtRadius > 0.01f && !withinStrictDt && horizDist <= dtPressCheckRadius;

                if (!withinMarker && !withinStrictDt && !withinPressDt)
                    continue;

                if (withinMarker && horizDist < closestMarkerDist)
                {
                    closestMarkerDist = horizDist;
                    closestMarker = p;
                }

                if (IsDefenderGuardingAnotherAttacker(defPos, horizDist, holder, holderTeam, allPlayers))
                    continue;

                if (withinStrictDt)
                {
                    activeDoubleTeamCandidates.Add(new DoubleTeamCandidate
                    {
                        Player = p,
                        Pos = defPos,
                        HorizDist = horizDist,
                        InsideStrictRadius = true
                    });
                }
                else if (withinPressDt && UltimateRulesManager.IsDoubleTeamActive)
                {
                    // Keep flagging a 2nd defender who continuously presses inward against the perimeter
                    Vector3 pushDir = horizDist > 0.001f ? (delta / horizDist) : -p.PlayerBody.transform.forward;
                    pushDir.y = 0f;
                    if (pushDir.sqrMagnitude > 0.001f) pushDir.Normalize();

                    float inwardSpeed = 0f;
                    if (p.PlayerBody.Rigidbody != null)
                    {
                        Vector3 v = p.PlayerBody.Rigidbody.linearVelocity;
                        inwardSpeed = Vector3.Dot(new Vector3(v.x, 0f, v.z), -pushDir);
                    }

                    if (inwardSpeed > 0.20f)
                    {
                        activeDoubleTeamCandidates.Add(new DoubleTeamCandidate
                        {
                            Player = p,
                            Pos = defPos,
                            HorizDist = horizDist,
                            InsideStrictRadius = false
                        });
                    }
                }
            }

            int strictCount = 0;
            int primaryIdx = -1;
            float primaryDist = float.MaxValue;

            for (int i = 0; i < activeDoubleTeamCandidates.Count; i++)
            {
                if (activeDoubleTeamCandidates[i].InsideStrictRadius)
                    strictCount++;

                if (activeDoubleTeamCandidates[i].HorizDist < primaryDist)
                {
                    primaryDist = activeDoubleTeamCandidates[i].HorizDist;
                    primaryIdx = i;
                }
            }

            // Prefer the actual primary marker (not a defender guarding another cutter)
            if (primaryIdx >= 0 && activeDoubleTeamCandidates[primaryIdx].HorizDist <= UltimateRulesManager.MarkerRadius)
            {
                closestMarker = activeDoubleTeamCandidates[primaryIdx].Player;
            }

            int illegalDoubleTeamers = 0;
            if (strictCount >= 1 && activeDoubleTeamCandidates.Count > 1)
            {
                float targetPerimeter = dtRadius + 0.12f;

                for (int i = 0; i < activeDoubleTeamCandidates.Count; i++)
                {
                    if (i == primaryIdx) continue;

                    illegalDoubleTeamers++;
                    var candidate = activeDoubleTeamCandidates[i];
                    Player def = candidate.Player;
                    Vector3 defPos = candidate.Pos;
                    float horizDist = candidate.HorizDist;

                    Vector3 pushDir = defPos - holderPos;
                    pushDir.y = 0f;
                    if (pushDir.sqrMagnitude < 0.001f) pushDir = -def.PlayerBody.transform.forward;
                    pushDir.y = 0f;
                    if (pushDir.sqrMagnitude < 0.001f) pushDir = Vector3.forward;
                    pushDir.Normalize();

                    if (horizDist < targetPerimeter)
                    {
                        float newDist = Mathf.MoveTowards(
                            horizDist,
                            targetPerimeter,
                            UltimateRulesManager.DoubleTeamPushSpeed * Time.fixedDeltaTime);

                        Vector3 legalPerimeterPos = new Vector3(
                            holderPos.x + pushDir.x * newDist,
                            defPos.y,
                            holderPos.z + pushDir.z * newDist);

                        def.PlayerBody.transform.position = legalPerimeterPos;
                        Rigidbody defRb = def.PlayerBody.Rigidbody;
                        if (defRb != null)
                        {
                            defRb.position = legalPerimeterPos;
                            if (!defRb.isKinematic)
                            {
                                Vector3 v = defRb.linearVelocity;
                                float inwardSpeed = Vector3.Dot(new Vector3(v.x, 0f, v.z), -pushDir);
                                if (inwardSpeed > 0f)
                                {
                                    defRb.linearVelocity = v + pushDir * inwardSpeed;
                                }
                            }
                        }
                    }
                    else if (def.PlayerBody.Rigidbody != null && !def.PlayerBody.Rigidbody.isKinematic)
                    {
                        Vector3 v = def.PlayerBody.Rigidbody.linearVelocity;
                        float inwardSpeed = Vector3.Dot(new Vector3(v.x, 0f, v.z), -pushDir);
                        if (inwardSpeed > 0f)
                        {
                            def.PlayerBody.Rigidbody.linearVelocity = v + pushDir * inwardSpeed;
                        }
                    }
                }
            }

            // Always enforce Disc Space around a pivoted thrower (even if a double-team is occurring)
            EnforceDiscSpaceBuffer(holder, allPlayers);

            if (illegalDoubleTeamers > 0)
            {
                bool wasAlreadyDoubleTeaming = UltimateRulesManager.IsDoubleTeamActive;
                bool hadStallToReset = UltimateRulesManager.StallCount >= 0.5f;

                UltimateRulesManager.IsDoubleTeamActive = true;
                UltimateRulesManager.DoubleTeamPenaltyUntil = Time.time + UltimateRulesManager.DoubleTeamResetGrace;
                UltimateRulesManager.StallCount = 0f;
                UltimateRulesManager.LastStallAnnounced = 0;
                UltimateRulesManager.ActiveMarker = closestMarker;

                if ((!wasAlreadyDoubleTeaming && hadStallToReset) ||
                    (Time.time - UltimateRulesManager.LastDoubleTeamWarningTime > 2.5f))
                {
                    UltimateRulesManager.LastDoubleTeamWarningTime = Time.time;
                    UltimateRulesManager.BroadcastAnnouncement(
                        $"DOUBLE TEAM! Stall RESET to 0 until 2nd defender clears {dtRadius:F1}m!",
                        "#f1c40f");
                }
                return false;
            }

            if (Time.time < UltimateRulesManager.DoubleTeamPenaltyUntil)
            {
                UltimateRulesManager.StallCount = 0f;
                UltimateRulesManager.LastStallAnnounced = 0;
                UltimateRulesManager.ActiveMarker = closestMarker;
                return false;
            }

            UltimateRulesManager.IsDoubleTeamActive = false;

            if (closestMarker != null)
            {
                UltimateRulesManager.ActiveMarker = closestMarker;
                UltimateRulesManager.StallCount += Time.fixedDeltaTime;
            }
            else
            {
                UltimateRulesManager.ActiveMarker = null;
                return false;
            }

            int stallSec = Mathf.FloorToInt(UltimateRulesManager.StallCount);
            if (stallSec >= 1 && stallSec < 10 && stallSec > UltimateRulesManager.LastStallAnnounced)
            {
                if (stallSec == 1 || stallSec == 5 || stallSec >= 7)
                {
                    UltimateRulesManager.LastStallAnnounced = stallSec;
                    string markerInfo = $" (Marked by #{closestMarker.Number})";
                    UltimateRulesManager.BroadcastAnnouncement($"STALL {stallSec}...{markerInfo}", "#e67e22");
                }
            }
            else if (UltimateRulesManager.StallCount >= UltimateRulesManager.StallDuration)
            {
                PlayerTeam? opp = PlayerUtils.GetOpposingTeam(holderTeam);
                UltimateRulesManager.BroadcastAnnouncement($"STALL 10! TURNOVER -> {opp} Disc!", "#e74c3c");

                tracker.CancelArm();
                holder.PlayerBody.Server_Unfreeze();
                UltimateRulesManager.ClearPivotAnchor(holder.OwnerClientId);

                UltimateRulesManager.Holder = null;
                UltimateRulesManager.IsHolderPivotLocked = false;
                UltimateRulesManager.IsDiscInFlight = false;
                UltimateRulesManager.IsDiscTumblingOnGround = false;
                UltimateRulesManager.IsCurrentThrowPull = false;
                UltimateRulesManager.IsPullPlay = false;
                UltimateRulesManager.ActiveFlightWobble = 0f;
                UltimateRulesManager.WasTippedInFlight = false;
                UltimateRulesManager.WasDefensiveBlock = false;
                UltimateRulesManager.LastDeflector = null;
                UltimateRulesManager.LastDeflectionTime = 0f;
                UltimateRulesManager.WentOutOfBoundsInFlight = false;
                UltimateRulesManager.ActiveMarker = null;
                UltimateRulesManager.IsDoubleTeamActive = false;
                UltimateRulesManager.DoubleTeamPenaltyUntil = 0f;
                UltimateRulesManager.SecondLastThrower = null;

                UltimateRulesManager.LastTurnoverTeam = holderTeam;
                UltimateRulesManager.OffensiveTeam = opp ?? PlayerTeam.None;
                UltimateRulesManager.LastThrower = holder;
                UltimateRulesManager.ReleaseTime = Time.time;
                UltimateRulesManager.StallCount = 0f;
                UltimateRulesManager.LastStallAnnounced = 0;

                // Brief pickup lockout so neither player insta-grabs or bounces it on the stall tick
                UltimateRulesManager.GroundPickupUnlockTime = Time.time + 0.45f;

                // Drop flat on the turf cleanly between thrower and marker (not inside either player's hand)
                Vector3 dropOffset = aimForward * 0.55f;
                if (closestMarker != null && closestMarker.PlayerBody != null)
                {
                    Vector3 toMarker = closestMarker.PlayerBody.transform.position - holderPos;
                    toMarker.y = 0f;
                    float distToMarker = toMarker.magnitude;
                    if (distToMarker > 0.05f)
                    {
                        dropOffset = (toMarker / distToMarker) * Mathf.Clamp(distToMarker * 0.45f, 0.35f, 0.65f);
                    }
                }

                Vector3 dropPos = GetLegalFieldSpotAfterTurnover(holderPos + dropOffset);

                // Broadcast spin = 0 so clients release grip immediately with a dead flat disc
                UltimateNetworkSync.ServerBroadcastHolderState(null, 0, disc);
                FlattenAndFreezeDiscOnGround(disc, rb, dropPos, resetPreStallTimer: true);
                UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.GroundHit, dropPos, 0.75f, 0.95f);
                return true;
            }

            return false;
        }

        private static void EstablishPivotAfterMomentumStop(Player holder, bool isWarmup)
        {
            if (UltimateDiveMod.PendingDiveCatchRecover.ContainsKey(holder.NetworkObjectId))
            {
                UltimateDiveMod.BeginSmoothDiveCatchStandUp(holder.PlayerBody);
            }
            if (holder == null || holder.PlayerBody == null) return;

            Vector3 legalPivot = holder.PlayerBody.transform.position;

            if (!isWarmup && !UltimateRulesManager.IsPullPlay)
            {
                float maxX = UltimateRulesManager.FieldHalfWidth - 0.35f;
                float goalLineZ = UltimateRulesManager.EndzoneZThreshold;

                bool slidOutOfBounds = UltimateRulesManager.IsPositionOutOfBounds(legalPivot);
                bool slidIntoEndzone = UltimateRulesManager.CaughtInCentralZone && Mathf.Abs(legalPivot.z) > goalLineZ;

                if (slidOutOfBounds || slidIntoEndzone || Mathf.Abs(legalPivot.z) > goalLineZ)
                {
                    legalPivot = new Vector3(
                        Mathf.Clamp(legalPivot.x, -maxX, maxX),
                        legalPivot.y,
                        Mathf.Clamp(legalPivot.z, -goalLineZ, goalLineZ));
                    UltimateRulesManager.TeleportPlayerBody(holder.PlayerBody, legalPivot, holder.PlayerBody.transform.rotation);
                }
            }

            // Unfreeze X/Z so PlayerBody_DiveAutoClearAndDrag_Patch drives the 0.85m Active Pivot Lunge
            holder.PlayerBody.Server_Unfreeze();
            UltimateRulesManager.SetPivotAnchor(holder.OwnerClientId, legalPivot);

            if (holder.PlayerBody.Rigidbody != null)
            {
                if (!holder.PlayerBody.Rigidbody.isKinematic)
                {
                Vector3 v = holder.PlayerBody.Rigidbody.linearVelocity;
                holder.PlayerBody.Rigidbody.linearVelocity = new Vector3(0f, v.y, 0f);
                }
            }
        }

        private static void EnforcePrePullGoalLineOffsides()
        {
            foreach (var player in PlayerRegistry.GetPlayers(false))
            {
                if (!player.IsCharacterSpawned || player.PlayerBody == null) continue;
                if (player == UltimateRulesManager.Holder) continue;

                Vector3 pos = player.PlayerBody.transform.position;
                float goalLineZ = UltimateRulesManager.EndzoneZThreshold;
                PlayerTeam pTeam = UltimateRulesManager.GetTeam(player);

                if (pTeam == PlayerTeam.Blue && pos.z < goalLineZ)
                {
                    pos.z = goalLineZ;
                    player.PlayerBody.transform.position = pos;
                    Rigidbody pRb = player.PlayerBody.Rigidbody;
                    if (pRb != null)
                    {
                        pRb.position = pos;
                        if (!pRb.isKinematic)
                        {
                            Vector3 v = pRb.linearVelocity;
                            if (v.z < 0f) pRb.linearVelocity = new Vector3(v.x, v.y, 0f);
                        }
                    }
                }
                else if (pTeam == PlayerTeam.Red && pos.z > -goalLineZ)
                {
                    pos.z = -goalLineZ;
                    player.PlayerBody.transform.position = pos;
                    Rigidbody pRb = player.PlayerBody.Rigidbody;
                    if (pRb != null)
                    {
                        pRb.position = pos;
                        if (!pRb.isKinematic)
                        {
                            Vector3 v = pRb.linearVelocity;
                            if (v.z > 0f) pRb.linearVelocity = new Vector3(v.x, v.y, 0f);
                        }
                    }
                }
            }
        }

        private static void OnGamePhaseChanged(Puck disc, GamePhase prevPhase, GamePhase newPhase)
        {
            UltimateBotManager.NotifyPhaseChanged();
            UltimateWarmupPlayground.OnServerPhaseChanged(newPhase);

            if (newPhase == GamePhase.Warmup)
            {
                UltimateRulesManager.ResetPlayState();
                UltimateRulesManager.IsPullPlay = false; // left on when a match ended before its pull
                foreach (var p in PlayerRegistry.GetPlayers(false))
                {
                    if (p != null && p.IsCharacterSpawned && p.PlayerBody != null)
                        p.PlayerBody.Server_Unfreeze();
                }
                if (disc != null && disc.Rigidbody != null)
                {
                    disc.Rigidbody.isKinematic = false;
                    UltimateRulesManager.UnfreezeDisc(disc);
                }
                return;
            }

            if (newPhase == GamePhase.FaceOff)
            {
                UltimateRulesManager.ResetPlayState();
                SetupPullDiscAndTeam(disc, isPlayStart: false);
                EnforceGoalLineLineup(disc);
                UltimateRulesManager.BroadcastAnnouncement($"Line up on the Goal Lines! {UltimateRulesManager.PullingTeam} will Pull!", "#ffe97f");
            }
            else if (newPhase == GamePhase.Play)
            {
                SetupPullDiscAndTeam(disc, isPlayStart: true);

                foreach (var p in PlayerRegistry.GetPlayers(false))
                {
                    if (p.IsCharacterSpawned && p.PlayerBody != null)
                        p.PlayerBody.Server_Unfreeze();
                }
                UltimateRulesManager.BroadcastAnnouncement($"PULL! {UltimateRulesManager.PullingTeam}: Pick up the disc behind your line and Pull!", "#2ecc71");
            }
            else if (UltimateRulesManager.GoalCelebrationHolder == null)
            {
                // Non-live phase without an active goal celebration (e.g., PeriodOver / GameOver)
                UltimateRulesManager.ResetPlayState();
            }
        }

        private static void EnforceGoalLineLineup(Puck disc)
        {
            var players = PlayerRegistry.GetPlayers(false);
            int blueIdx = 0, redIdx = 0;


            foreach (var player in players)
            {
                if (!player.IsCharacterSpawned || player.PlayerBody == null) continue;

                bool isBlue = (UltimateRulesManager.GetTeam(player) == PlayerTeam.Blue);
                float teamZ = isBlue ? UltimateRulesManager.EndzoneZThreshold : -UltimateRulesManager.EndzoneZThreshold;
                int idx = isBlue ? blueIdx++ : redIdx++;
                float xOffset = (idx - 1.5f) * 4.0f;

                Vector3 lineupPos = new Vector3(xOffset, 0.25f, teamZ);
                Quaternion lookCenter = Quaternion.LookRotation(new Vector3(0f, 0f, -Mathf.Sign(teamZ)), Vector3.up);
                if (Mathf.Abs(player.PlayerBody.transform.position.z - teamZ) > 1.5f)
                {
                    UltimateRulesManager.TeleportPlayerBody(player.PlayerBody, lineupPos, lookCenter);
                }
                if (player.PlayerBody.Rigidbody == null || player.PlayerBody.Rigidbody.constraints != (RigidbodyConstraints)10)
                {
                    player.PlayerBody.Server_Freeze((RigidbodyConstraints)10);
                }
            }

            float pullDiscZ = (UltimateRulesManager.PullingTeam == PlayerTeam.Blue)
                ? (UltimateRulesManager.EndzoneZThreshold + 4.0f)
                : -(UltimateRulesManager.EndzoneZThreshold + 4.0f);

            FlattenAndFreezeDiscOnGround(disc, disc.Rigidbody, new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, pullDiscZ));
        }

        private static void AnnounceTurnover(bool isOutOfBounds, Vector3 outOfBoundsCrossingSpot)
        {
            UltimateRulesManager.DiscStationaryStartTime = Time.time;
            UltimateRulesManager.LastPreStallAnnounced = 0;

            if (UltimateRulesManager.IsPullPlay || UltimateRulesManager.IsCurrentThrowPull)
            {
                UltimateRulesManager.IsPullPlay = false;

                PlayerTeam deflectorTeam = UltimateRulesManager.GetTeam(UltimateRulesManager.LastDeflector);
                if (UltimateRulesManager.WasTippedInFlight &&
                    UltimateRulesManager.LastDeflector != null &&
                    deflectorTeam != UltimateRulesManager.PullingTeam)
                {
                    UltimateRulesManager.LastTurnoverTeam = deflectorTeam;
                    UltimateRulesManager.OffensiveTeam = UltimateRulesManager.PullingTeam;
                    UltimateRulesManager.LastThrower = null;
                    UltimateRulesManager.SecondLastThrower = null;
                    UltimateRulesManager.WasDefensiveBlock = false;
                    UltimateRulesManager.BroadcastAnnouncement($"DROPPED PULL by {UltimateRulesManager.LastDeflector.Username}! TURNOVER -> {UltimateRulesManager.OffensiveTeam} Disc!", "#e74c3c");
                    return;
                }

                if (UltimateRulesManager.LastThrower != null)
                {
                    PlayerTeam throwerTeam = UltimateRulesManager.GetTeam(UltimateRulesManager.LastThrower);
                    UltimateRulesManager.LastTurnoverTeam = throwerTeam;
                    UltimateRulesManager.OffensiveTeam = PlayerUtils.GetOpposingTeam(throwerTeam) ?? PlayerTeam.None;
                }

                if (isOutOfBounds)
                {
                    Vector3 pullCenterSpot = GetOutOfBoundsPullSpot(outOfBoundsCrossingSpot, UltimateRulesManager.OffensiveTeam);
                    UltimateRulesManager.BroadcastAnnouncement($"PULL OUT OF BOUNDS! Centered at (X=0, Z={pullCenterSpot.z:F0}m) for {UltimateRulesManager.OffensiveTeam}!", "#ffe97f");
                }
                return;
            }

            if (UltimateRulesManager.LastThrower != null)
            {
                PlayerTeam throwerTeam = UltimateRulesManager.GetTeam(UltimateRulesManager.LastThrower);
                UltimateRulesManager.LastTurnoverTeam = throwerTeam;
                PlayerTeam? newOffense = PlayerUtils.GetOpposingTeam(throwerTeam);
                UltimateRulesManager.OffensiveTeam = newOffense ?? PlayerTeam.None;
                string reason = isOutOfBounds ? "OUT OF BOUNDS!" : "TURNOVER!";
                UltimateRulesManager.BroadcastAnnouncement($"{reason} {UltimateRulesManager.OffensiveTeam} Disc!", "#e74c3c");
            }
        }

        private static Vector3 GetOutOfBoundsPullSpot(Vector3 crossingSpot, PlayerTeam receivingTeam)
        {
            float goalLineZ = UltimateRulesManager.EndzoneZThreshold;
            float brickZ = (receivingTeam == PlayerTeam.Blue) ? UltimateRulesManager.BrickMarkZ : -UltimateRulesManager.BrickMarkZ;

            if (receivingTeam == PlayerTeam.Blue && crossingSpot.z >= goalLineZ)
                return new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, brickZ);
            if (receivingTeam == PlayerTeam.Red && crossingSpot.z <= -goalLineZ)
                return new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, brickZ);

            float centeredZ = Mathf.Clamp(crossingSpot.z, -goalLineZ, goalLineZ);
            return new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, centeredZ);
        }

        private static void ResolveRimGroundContactAndTumble(Puck disc, Rigidbody rb, float minCenterY)
        {
            if (rb == null || rb.isKinematic) return;
            Vector3 pos = disc.transform.position;
            Quaternion rot = disc.transform.rotation;

            if (pos.y < minCenterY)
            {
                pos.y = minCenterY;
                disc.transform.position = pos;
                rb.position = pos;
            }

            Vector3 vel = rb.linearVelocity;
            Vector3 horizVel = new Vector3(vel.x, 0f, vel.z);
            float horizSpeed = horizVel.magnitude;

            Vector3 discUp = rot * Vector3.up;
            Vector3 downInDiscPlane = Vector3.ProjectOnPlane(Vector3.down, discUp);
            Vector3 lowestRimOffset = (downInDiscPlane.sqrMagnitude > 0.0001f)
                ? downInDiscPlane.normalized * UltimateVisualTuning.DiscWorldRadius
                : Vector3.zero;

            float rimTiltAngle = Vector3.Angle(discUp, Vector3.up);
            if (rimTiltAngle > 90f) rimTiltAngle = 180f - rimTiltAngle;

            if (vel.y < -0.1f)
            {
                float restitution = Mathf.Lerp(0.18f, 0.42f, Mathf.Clamp01(rimTiltAngle / 55f));
                vel.y = Mathf.Max(0.15f, -vel.y * restitution);

                if (horizSpeed > 1.8f && rimTiltAngle > 8f)
                {
                    Vector3 rimContactTorque = Vector3.Cross(lowestRimOffset, Vector3.up * (horizSpeed * 0.65f));
                    Vector3 tumbleAxis = Vector3.Cross(Vector3.up, horizVel.normalized);
                    Vector3 forwardTumbleTorque = tumbleAxis * (horizSpeed * Mathf.Sin(rimTiltAngle * Mathf.Deg2Rad) * 1.35f);

                    rb.AddTorque(rimContactTorque + forwardTumbleTorque, ForceMode.VelocityChange);
                    vel.x *= 0.78f;
                    vel.z *= 0.78f;
                }
                else
                {
                    vel.x *= 0.86f;
                    vel.z *= 0.86f;
                }

                if (horizSpeed > 2.0f && Mathf.Abs(vel.y) > 0.35f)
                {
                    float hitVol = Mathf.Clamp01(horizSpeed / 14f) * 0.65f;
                    UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.GroundHit, pos, hitVol, UnityEngine.Random.Range(0.9f, 1.1f));
                }
                rb.linearVelocity = vel;
            }
            else
            {
                float turfFriction = (rimTiltAngle > 25f) ? 2.2f : 4.2f;
                rb.linearVelocity = new Vector3(
                    Mathf.MoveTowards(vel.x, 0f, turfFriction * Time.fixedDeltaTime),
                    Mathf.Max(0f, vel.y),
                    Mathf.MoveTowards(vel.z, 0f, turfFriction * Time.fixedDeltaTime)
                );

                if (horizSpeed < 3.5f && rimTiltAngle > 2f)
                {
                    Vector3 targetUp = (discUp.y >= 0f) ? Vector3.up : Vector3.down;
                    Vector3 flattenTorque = Vector3.Cross(discUp, targetUp) * (12.0f * Time.fixedDeltaTime);
                    rb.angularVelocity = (rb.angularVelocity + flattenTorque) * (1f - 3.5f * Time.fixedDeltaTime);
                }
            }
        }

        public static void EnsureValidPullingTeam()
        {
            if (UltimateRulesManager.PullingTeam != PlayerTeam.Blue && UltimateRulesManager.PullingTeam != PlayerTeam.Red)
            {
                UltimateRulesManager.PullingTeam = PlayerTeam.Blue;
            }

            var teamPlayers = PlayerRegistry.GetPlayers(false)
                .Where(p => p != null && p.IsCharacterSpawned && (UltimateRulesManager.GetTeam(p) == PlayerTeam.Blue || UltimateRulesManager.GetTeam(p) == PlayerTeam.Red))
                .ToList();

            if (teamPlayers.Count == 0) return;

            bool pullingTeamHasPlayers = teamPlayers.Any(p => UltimateRulesManager.GetTeam(p) == UltimateRulesManager.PullingTeam);
            if (!pullingTeamHasPlayers)
            {
                UltimateRulesManager.PullingTeam = UltimateRulesManager.GetTeam(teamPlayers[0]);
            }
        }

        public static void SetupPullDiscAndTeam(Puck disc, bool isPlayStart)
        {
            if (disc == null || disc.Rigidbody == null) return;

            EnsureValidPullingTeam();

            UltimateRulesManager.IsPullPlay = true;
            UltimateRulesManager.IsCurrentThrowPull = false;
            UltimateRulesManager.OffensiveTeam = UltimateRulesManager.PullingTeam;
            UltimateRulesManager.LastTurnoverTeam = PlayerTeam.None;
            UltimateRulesManager.LastThrower = null;
            UltimateRulesManager.SecondLastThrower = null;
            UltimateRulesManager.Holder = null;
            UltimateRulesManager.IsHolderPivotLocked = false;
            UltimateRulesManager.IsDiscInFlight = false;
            UltimateRulesManager.IsDiscTumblingOnGround = false;
            UltimateRulesManager.ActiveFlightWobble = 0f;
            UltimateRulesManager.WentOutOfBoundsInFlight = false;
            UltimateRulesManager.PlayerPivotAnchors.Clear();
            UltimateNetworkSync.ServerBroadcastClearAllHolders();
            UltimateNetworkSync.ServerBroadcastHolderState(null, 1, disc);

            float pullDiscZ = (UltimateRulesManager.PullingTeam == PlayerTeam.Blue)
                ? (UltimateRulesManager.EndzoneZThreshold + 4.0f)
                : -(UltimateRulesManager.EndzoneZThreshold + 4.0f);

            FlattenAndFreezeDiscOnGround(disc, disc.Rigidbody, new Vector3(0f, UltimateVisualTuning.DiscHalfThickness + 0.01f, pullDiscZ));
        }

        private static Vector3 GetLegalFieldSpotAfterTurnover(Vector3 rawSpot)
        {
            float maxX = UltimateRulesManager.FieldHalfWidth - 0.5f;
            float goalLineZ = UltimateRulesManager.EndzoneZThreshold;

            float legalX = Mathf.Clamp(rawSpot.x, -maxX, maxX);
            float legalZ = Mathf.Clamp(rawSpot.z, -goalLineZ, goalLineZ);

            return new Vector3(legalX, UltimateVisualTuning.DiscHalfThickness + 0.01f, legalZ);
        }

        private static bool IsOutsideFencePerimeter(Vector3 pos)
        {
            return Mathf.Abs(pos.x) > (UltimateRulesManager.FieldHalfWidth + 1.6f) ||
                   Mathf.Abs(pos.z) > (UltimateRulesManager.FieldHalfLength + 1.6f);
        }

        private static Vector3 GetWarmupSidelineReturnSpot(Vector3 rawSpot)
        {
            if (!IsOutsideFencePerimeter(rawSpot))
            {
                return new Vector3(rawSpot.x, UltimateVisualTuning.DiscHalfThickness + 0.01f, rawSpot.z);
            }

            float sidelineX = UltimateRulesManager.FieldHalfWidth - 0.5f;
            float backlineZ = UltimateRulesManager.FieldHalfLength - 0.5f;

            float legalX = Mathf.Clamp(rawSpot.x, -sidelineX, sidelineX);
            float legalZ = Mathf.Clamp(rawSpot.z, -backlineZ, backlineZ);

            return new Vector3(legalX, UltimateVisualTuning.DiscHalfThickness + 0.01f, legalZ);
        }

        internal static void FlattenAndFreezeDiscOnGround(Puck disc, Rigidbody rb, Vector3 groundSpot, bool resetPreStallTimer = false)
        {
            groundSpot.y = Mathf.Max(groundSpot.y, UltimateVisualTuning.DiscHalfThickness + 0.01f);
            Vector3 groundUp = UltimatePark.SlopeUnder(groundSpot);

            UltimateRulesManager.IsDiscForceGrounded = true;
            UltimateRulesManager.ForcedGroundSpot = groundSpot;
            UltimateRulesManager.IsDiscInFlight = false;
            UltimateRulesManager.IsDiscTumblingOnGround = false;
            UltimateRulesManager.WasDefensiveBlock = false;

            bool alreadyFrozenAtSpot =
                rb.isKinematic &&
                rb.constraints == RigidbodyConstraints.FreezeAll &&
                (disc.transform.position - groundSpot).sqrMagnitude < 0.0004f &&
                Vector3.Dot(disc.transform.up, groundUp) > 0.999f;

            if (!alreadyFrozenAtSpot)
            {
                Quaternion flatRot = Quaternion.FromToRotation(Vector3.up, groundUp) * Quaternion.Euler(0f, disc.transform.eulerAngles.y, 0f);
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
                rb.position = groundSpot;
                rb.rotation = flatRot;
                disc.transform.SetPositionAndRotation(groundSpot, flatRot);
                UltimateRulesManager.FreezeDisc(disc, RigidbodyConstraints.FreezeAll);
            }

            if (resetPreStallTimer || UltimateRulesManager.DiscStationaryStartTime <= 0f)
            {
                UltimateRulesManager.DiscStationaryStartTime = Time.time;
                UltimateRulesManager.LastPreStallAnnounced = 0;
            }
        }

        private static void ExecuteMotionThrow(
            Puck disc,
            Player thrower,
            UltimateRulesManager.ThrowMotionTracker tracker,
            Vector2 releaseStickAngle,
            Vector3 aimForward,
            UltimateThrowType throwType,
            float hyzerAngle,
            float spinSign,
            bool isLeftHanded,
            float pivotExtension01)
        {
            Rigidbody rb = disc.Rigidbody;
            thrower.PlayerBody.Server_Unfreeze();
            UltimateRulesManager.ClearPivotAnchor(thrower.OwnerClientId);
            rb.isKinematic = false;
            UltimateRulesManager.UnfreezeDisc(disc);

            float normalizedPower = tracker.GetCombinedThrowPower(throwType, pivotExtension01);
            float wobble = tracker.EstimatedWobble;
            float snapScore = tracker.PeakWhip;
            float vertReleaseVel = tracker.VerticalReleaseVel;
            Vector3 launchHorizDir = tracker.ComputeReleaseHorizontalDirection(aimForward);
            tracker.Reset();

            float maxTypeSpeed;
            switch (throwType)
            {
                case UltimateThrowType.Backhand: maxTypeSpeed = 32.0f; break;
                case UltimateThrowType.Forehand: maxTypeSpeed = 29.5f; break;
                case UltimateThrowType.Hammer:   maxTypeSpeed = 27.0f; break;
                default:                         maxTypeSpeed = 21.0f; break; // Scoober
            }

            // Replaced Pow(..., 1.18f) & 6.5f floor so mid-range throws feel linear and soft dumps still glide cleanly
            float powerCurve = Mathf.Pow(normalizedPower, 1.04f);
            float launchSpeed = Mathf.Lerp(7.0f, maxTypeSpeed, powerCurve);

            if (UltimateRulesManager.IsPullPlay)
            {
                launchSpeed *= 1.12f;
            }

            float verticalHandBonus = Mathf.Clamp(vertReleaseVel * 3.2f, -4.5f, 6.5f);
            float launchPitchDeg = Mathf.Clamp((20f - releaseStickAngle.x) * 0.55f + verticalHandBonus, -6f, 34f);

            if (throwType == UltimateThrowType.Hammer)
            {
                launchPitchDeg = Mathf.Max(launchPitchDeg, 22f);
            }
            else if (throwType == UltimateThrowType.Scoober)
            {
                launchPitchDeg = Mathf.Clamp(Mathf.Max(launchPitchDeg, 12f), 10f, 28f);
            }

            float domSign = isLeftHanded ? -1f : 1f;
            float initialRollDeg = Mathf.Clamp(hyzerAngle, -172f, 172f);

            if (UltimateBotAI.TryConsumeBotThrowPlan(thrower, out UltimateBotAI.BotThrowPlan botPlan))
            {
                launchHorizDir = botPlan.LaunchHorizDir;
                launchSpeed = botPlan.LaunchSpeed;
                launchPitchDeg = botPlan.LaunchPitchDeg;
                initialRollDeg = botPlan.InitialRollDeg;
                normalizedPower = botPlan.NormalizedPower;
                wobble = botPlan.Wobble;
                throwType = botPlan.ThrowType;
                spinSign = botPlan.SpinSign;
            }

            Quaternion aimYawRot = Quaternion.LookRotation(launchHorizDir, Vector3.up);
            Vector3 launchDir = (aimYawRot * Quaternion.Euler(-launchPitchDeg, 0f, 0f)) * Vector3.forward;
            launchDir.Normalize();

            float discHorizonPitchDeg = Mathf.Clamp(launchPitchDeg * 0.45f + 2.0f, -4f, 16f);

            if (throwType == UltimateThrowType.Hammer && Mathf.Abs(initialRollDeg) < 100f)
            {
                initialRollDeg = Mathf.Clamp((142f * domSign) + (hyzerAngle * 0.35f), -172f, 172f);
            }
            else if (throwType == UltimateThrowType.Scoober && Mathf.Abs(initialRollDeg) < 100f)
            {
                initialRollDeg = Mathf.Clamp((-150f * domSign) + (hyzerAngle * 0.35f), -172f, 172f);
            }

            Quaternion launchRot = aimYawRot * Quaternion.Euler(-discHorizonPitchDeg, 0f, initialRollDeg);

            Vector3 launchPos = disc.transform.position;
            float minSafeY = ClientDiscFollower.GetMinimumCenterHeightForRotation(launchRot) + 0.15f + UltimatePark.FloorUnder(launchPos);
            if (launchPos.y < minSafeY) launchPos.y = minSafeY;

            disc.transform.SetPositionAndRotation(launchPos, launchRot);
            rb.position = launchPos;
            rb.rotation = launchRot;
            rb.linearVelocity = launchDir * launchSpeed;
            rb.angularVelocity = Vector3.zero;

            UltimateRulesManager.ActiveFlightThrowType = throwType;
            UltimateRulesManager.ActiveFlightSpinSign = spinSign;
            UltimateRulesManager.ActiveFlightWobble = wobble;

            if (!UltimateRulesManager.IsPullPlay &&
                UltimateRulesManager.LastThrower != null &&
                UltimateRulesManager.GetTeam(UltimateRulesManager.LastThrower) == UltimateRulesManager.GetTeam(thrower))
            {
                UltimateRulesManager.SecondLastThrower = UltimateRulesManager.LastThrower;
            }
            else
            {
                UltimateRulesManager.SecondLastThrower = null;
            }
            UltimateRulesManager.LastThrower = thrower;
            UltimateRulesManager.Holder = null;
            UltimateRulesManager.IsHolderPivotLocked = false;
            UltimateRulesManager.IsDiscInFlight = true;
            UltimateRulesManager.IsDiscTumblingOnGround = false;
            UltimateRulesManager.WasTippedInFlight = false;
            UltimateRulesManager.WasDefensiveBlock = false;
            UltimateRulesManager.LastDeflector = null;
            UltimateRulesManager.WentOutOfBoundsInFlight = false;
            UltimateRulesManager.LastInBoundsFlightPos = launchPos;
            UltimateRulesManager.ReleaseTime = Time.time;
            UltimateRulesManager.StallCount = 0f;
            UltimateRulesManager.LastStallAnnounced = 0;
            UltimateRulesManager.IsDoubleTeamActive = false;
            UltimateRulesManager.DoubleTeamPenaltyUntil = 0f;
            UltimateRulesManager.DiscStationaryStartTime = 0f;
            UltimateRulesManager.LastPreStallAnnounced = 0;
            UltimateRulesManager.IsDiscForceGrounded = false;
            UltimateRulesManager.GroundPickupUnlockTime = 0f;

            sbyte spinByte = (sbyte)(spinSign >= 0f ? 1 : -1);

            Player warmupReceiver = null;
            if (UltimateRulesManager.IsWarmup)
            {
                float bestScore = float.MaxValue;
                foreach (var p in PlayerRegistry.GetPlayers(false))
                {
                    if (p == null || p == thrower || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                    if (UltimateNetworkSync.IsPlayerHoldingAnyDisc(p.OwnerClientId)) continue;

                    Vector3 toPlayer = p.PlayerBody.transform.position - launchPos;
                    toPlayer.y = 0f;
                    float dist = toPlayer.magnitude;
                    if (dist > 2.0f && dist < 65.0f)
                    {
                        float angle = Vector3.Angle(new Vector3(launchDir.x, 0f, launchDir.z), toPlayer.normalized);
                        if (angle < 28f && angle < bestScore)
                        {
                            bestScore = angle;
                            warmupReceiver = p;
                        }
                    }
                }
            }

            UltimateNetworkSync.RecordPlayerDiscInteraction(thrower, disc);
            UltimateNetworkSync.ServerBroadcastHolderState(null, spinByte, disc, warmupReceiver ?? thrower, wobble);
            if (UltimateRulesManager.IsWarmup)
            {
                UltimateWarmupPlayground.OnServerDiscThrown(
                    disc, UltimateRulesManager.GetDiscState(disc), thrower, launchPos, launchSpeed, throwType, wobble);
            }

            UltimateSoundType sfxType = UltimateAudioManager.SelectThrowSoundType(
                throwType, normalizedPower, wobble, launchPitchDeg, snapScore);
            float throwVol = Mathf.Lerp(0.55f, 1.0f, Mathf.Max(normalizedPower, wobble * 0.85f));
            float throwPitch = (sfxType == UltimateSoundType.ThrowWobble)
                ? Mathf.Lerp(0.92f, 1.08f, normalizedPower)
                : Mathf.Lerp(0.92f, 1.12f, normalizedPower);
            UltimateAudioManager.ServerBroadcastSound(sfxType, launchPos, throwVol, throwPitch);

            if (UltimateRulesManager.IsPullPlay)
            {
                PlayerTeam throwerTeam = UltimateRulesManager.GetTeam(thrower);
                UltimateRulesManager.IsCurrentThrowPull = true;
                UltimateRulesManager.IsPullPlay = false;
                UltimateRulesManager.OffensiveTeam = PlayerUtils.GetOpposingTeam(throwerTeam) ?? PlayerTeam.None;
                UltimateRulesManager.LastTurnoverTeam = throwerTeam;
                string qualityTag = wobble >= 0.42f ? "wobbly" : "clean";
                UltimateRulesManager.BroadcastAnnouncement(
                    $"{thrower.Username} pulls ({throwType}, {Mathf.RoundToInt(normalizedPower * 100f)}% {qualityTag})!",
                    "#ffe97f");
            }
            else
            {
                UltimateRulesManager.IsCurrentThrowPull = false;
            }
        }

        private static void ApplyAirborneDeflection(Puck disc, Rigidbody rb, Player deflector, Vector3 contactCenter, bool isHandTip, float bladeFactor = 0.5f)
        {
            bool isReceiverBobblingPull = !UltimateRulesManager.IsWarmup &&
                                          UltimateRulesManager.IsCurrentThrowPull &&
                                          UltimateRulesManager.GetTeam(deflector) != UltimateRulesManager.PullingTeam;

            bool isDefensivePlay = !isReceiverBobblingPull &&
                                   UltimateRulesManager.LastThrower != null &&
                                   UltimateRulesManager.AreOpponents(deflector, UltimateRulesManager.LastThrower);

            UltimateRulesManager.WasTippedInFlight = true;
            UltimateRulesManager.WasDefensiveBlock = isDefensivePlay;
            UltimateRulesManager.LastDeflector = deflector;
            UltimateRulesManager.LastDeflectionTime = Time.time;
            UltimateNetworkSync.RecordPlayerDiscInteraction(deflector, disc);
            UltimateNetworkSync.ServerBroadcastHolderState(null, (sbyte)(UltimateRulesManager.ActiveFlightSpinSign >= 0f ? 1 : -1), disc, deflector, 0.75f);

            Vector3 discPos = disc.transform.position;
            Vector3 incomingVel = rb.linearVelocity;
            float incomingSpeed = incomingVel.magnitude;

            Vector3 bounceNormal = (discPos - contactCenter);
            if (bounceNormal.sqrMagnitude < 0.001f)
                bounceNormal = -incomingVel.normalized;
            bounceNormal.Normalize();

            Vector3 playerVel = (deflector.PlayerBody != null && deflector.PlayerBody.Rigidbody != null)
                ? deflector.PlayerBody.Rigidbody.linearVelocity
                : Vector3.zero;

            Vector3 newVel;
            if (isDefensivePlay)
            {
                Vector3 lateralScatter = new Vector3(bounceNormal.x, 0f, bounceNormal.z);
                if (lateralScatter.sqrMagnitude < 0.001f) lateralScatter = deflector.PlayerBody.transform.forward;
                lateralScatter.Normalize();

                if (UltimateRulesManager.LastThrower != null && UltimateRulesManager.LastThrower.PlayerBody != null)
                {
                    Vector3 awayFromThrower = (discPos - UltimateRulesManager.LastThrower.PlayerBody.transform.position);
                    awayFromThrower.y = 0f;
                    if (awayFromThrower.sqrMagnitude > 0.01f)
                    {
                        lateralScatter = (lateralScatter + awayFromThrower.normalized * 1.2f).normalized;
                    }
                }

                float deadenedHorizSpeed = Mathf.Clamp(incomingSpeed * 0.18f, 1.0f, 3.0f);
                float downwardPlummetSpeed = isHandTip ? -5.5f : -4.5f;

                newVel = lateralScatter * deadenedHorizSpeed
                         + new Vector3(playerVel.x, 0f, playerVel.z) * 0.20f
                         + Vector3.up * downwardPlummetSpeed;
            }
            else if (isHandTip)
            {
                Vector3 carryDir = incomingVel.sqrMagnitude > 0.1f ? incomingVel.normalized : bounceNormal;
                float horizCarry = Mathf.Clamp(incomingSpeed * Mathf.Lerp(0.22f, 0.40f, bladeFactor), 1.2f, 4.2f);
                newVel = new Vector3(carryDir.x, 0f, carryDir.z).normalized * horizCarry
                         + bounceNormal * (1.2f * bladeFactor)
                         + playerVel * 0.45f
                         + Vector3.up * Mathf.Lerp(2.2f, 3.2f, bladeFactor);
            }
            else
            {
                Vector3 horizNormal = new Vector3(bounceNormal.x, 0f, bounceNormal.z);
                if (horizNormal.sqrMagnitude < 0.001f) horizNormal = deflector.PlayerBody.transform.forward;
                horizNormal.Normalize();

                float bounceSpeed = Mathf.Clamp(incomingSpeed * 0.28f, 1.5f, 4.0f);
                newVel = (horizNormal * bounceSpeed) + (playerVel * 0.35f) + (Vector3.up * 1.2f);
            }

            disc.transform.position = discPos + bounceNormal * 0.10f;
            rb.position = disc.transform.position;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = newVel;
            }

            Quaternion tipTilt = isDefensivePlay
                ? Quaternion.Euler(UnityEngine.Random.Range(40f, 68f), disc.transform.eulerAngles.y, UnityEngine.Random.Range(-55f, 55f))
                : Quaternion.Slerp(disc.transform.rotation, Quaternion.Euler(0f, disc.transform.eulerAngles.y, 0f), 0.55f);
            rb.MoveRotation(tipTilt);

            UltimateSoundType sfxType = isDefensivePlay ? UltimateSoundType.Block : UltimateSoundType.Bobble;
            float sfxPitch = isHandTip ? UnityEngine.Random.Range(1.02f, 1.12f) : UnityEngine.Random.Range(0.90f, 0.98f);
            float sfxVol = isDefensivePlay ? 1.0f : 0.85f;

            UltimateAudioManager.ServerBroadcastSound(sfxType, discPos, sfxVol, sfxPitch);

            if (!UltimateRulesManager.IsWarmup)
            {
                string playType = isHandTip
                    ? (isDefensivePlay ? "HAND BLOCK" : "BOBBLED")
                    : (isDefensivePlay ? "BODY BLOCK" : "BODY DEFLECTION");
                UltimateRulesManager.BroadcastAnnouncement($"{playType} by #{deflector.Number} {deflector.Username}!", "#f39c12");
            }
        }

        private static void HandlePlayerCatch(Puck disc, Player catcher)
        {
            bool wasInFlight = UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround;
            bool wasTipped = UltimateRulesManager.WasTippedInFlight;
            bool wasPull = UltimateRulesManager.IsCurrentThrowPull;
            Player previousThrower = UltimateRulesManager.LastThrower;
            Vector3 catcherPos = catcher.PlayerBody.transform.position;
            PlayerTeam catcherTeam = UltimateRulesManager.GetTeam(catcher);
            PlayerTeam prevThrowerTeam = UltimateRulesManager.GetTeam(previousThrower);

            if (!UltimateRulesManager.IsWarmup && wasInFlight && UltimateRulesManager.IsPositionOutOfBounds(catcherPos))
            {
                UltimateRulesManager.IsDiscInFlight = false;
                UltimateRulesManager.IsDiscTumblingOnGround = false;
                UltimateRulesManager.IsCurrentThrowPull = false;

                Vector3 crossingSpot = UltimateRulesManager.WentOutOfBoundsInFlight
                    ? UltimateRulesManager.LastInBoundsFlightPos
                    : catcherPos;

                if (wasPull)
                {
                    UltimateRulesManager.OffensiveTeam = catcherTeam;
                    UltimateRulesManager.LastTurnoverTeam = UltimateRulesManager.PullingTeam;
                    Vector3 pullSpot = GetOutOfBoundsPullSpot(crossingSpot, catcherTeam);
                    UltimateRulesManager.BroadcastAnnouncement($"PULL CAUGHT OUT OF BOUNDS! Centered at (X=0, Z={pullSpot.z:F0}m)!", "#ffe97f");
                    FlattenAndFreezeDiscOnGround(disc, disc.Rigidbody, pullSpot, resetPreStallTimer: true);
                }
                else
                {
                    UltimateRulesManager.LastTurnoverTeam = previousThrower != null ? prevThrowerTeam : catcherTeam;
                    UltimateRulesManager.OffensiveTeam = PlayerUtils.GetOpposingTeam(UltimateRulesManager.LastTurnoverTeam) ?? PlayerTeam.None;
                    UltimateRulesManager.BroadcastAnnouncement($"CAUGHT OUT OF BOUNDS by #{catcher.Number} {catcher.Username}! {UltimateRulesManager.OffensiveTeam} Disc!", "#e74c3c");
                    UltimateRulesManager.GroundPickupUnlockTime = Time.time + 0.40f;
                    FlattenAndFreezeDiscOnGround(disc, disc.Rigidbody, GetLegalFieldSpotAfterTurnover(crossingSpot), resetPreStallTimer: true);
                }
                return;
            }

            UltimateRulesManager.Holder = catcher;
            UltimateRulesManager.CatchTime = Time.time;
            UltimateRulesManager.CatchInitialSpot = catcherPos;
            UltimateRulesManager.CaughtInCentralZone = Mathf.Abs(catcherPos.z) < UltimateRulesManager.EndzoneZThreshold;
            UltimateRulesManager.StallCount = 0f;
            UltimateRulesManager.LastStallAnnounced = 0;
            UltimateRulesManager.ActiveMarker = null;
            UltimateRulesManager.IsDoubleTeamActive = false;
            UltimateRulesManager.DoubleTeamPenaltyUntil = 0f;
            UltimateRulesManager.IsDiscInFlight = false;
            UltimateRulesManager.IsDiscTumblingOnGround = false;
            UltimateRulesManager.ActiveFlightWobble = 0f;
            UltimateRulesManager.WasTippedInFlight = false;
            UltimateRulesManager.WasDefensiveBlock = false;
            UltimateRulesManager.LastDeflector = null;
            UltimateRulesManager.LastTurnoverTeam = PlayerTeam.None;
            UltimateRulesManager.LastPullHoldAnnounced = 0;
            UltimateRulesManager.DiscStationaryStartTime = 0f;
            UltimateRulesManager.LastPreStallAnnounced = 0;
            UltimateRulesManager.IsDiscForceGrounded = false;
            UltimateRulesManager.GroundPickupUnlockTime = 0f;

            if (!UltimateRulesManager.WindupTrackers.TryGetValue(catcher.OwnerClientId, out var tracker))
            {
                tracker = new UltimateRulesManager.ThrowMotionTracker();
                UltimateRulesManager.WindupTrackers[catcher.OwnerClientId] = tracker;
            }
            tracker.OnCatchOrPickup(catcher);

            

            bool wasDivingCatch = UltimateDiveMod.IsPlayerDiving(catcher) ||
                      catcher.PlayerBody.HasFallen;

            if (UltimateRulesManager.IsWarmup)
            {
                UltimateWarmupPlayground.OnServerWarmupDiscCaught(
                    disc, UltimateRulesManager.GetDiscState(disc), catcher, wasInFlight, wasDivingCatch, wasTipped);
            }

            if (wasDivingCatch)
            {
                // Let aerial/moving diving catches carry momentum forward before smoothly popping upright
                UltimateDiveMod.MarkDiveCatchMomentumGlide(catcher);
            }

            Rigidbody catcherRb = catcher.PlayerBody.Rigidbody;
            Vector3 currentVel = catcherRb != null ? catcherRb.linearVelocity : Vector3.zero;
            float horizSpeed = new Vector2(currentVel.x, currentVel.z).magnitude;

            if (wasInFlight && (horizSpeed > 0.65f || !catcher.PlayerBody.IsGrounded))
            {
                UltimateRulesManager.IsHolderPivotLocked = false;
                UltimateRulesManager.ClearPivotAnchor(catcher.OwnerClientId);
                if (catcherRb != null && !catcherRb.isKinematic)
                {
                    catcherRb.linearVelocity = new Vector3(currentVel.x * 0.85f, currentVel.y, currentVel.z * 0.85f);
                }
            }
            else
            {
                UltimateRulesManager.IsHolderPivotLocked = true;
                EstablishPivotAfterMomentumStop(catcher, UltimateRulesManager.IsWarmup);
            }

            disc.Rigidbody.isKinematic = true;
            UltimateRulesManager.FreezeDisc(disc, RigidbodyConstraints.FreezeAll);
            UltimateNetworkSync.ServerBroadcastHolderState(catcher, 1, disc);

            Vector3 catchSoundPos = UltimateRulesManager.GetHandWorldPosition(catcher.Stick);
            if (wasInFlight)
            {
                UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Catch, catchSoundPos, 0.95f, UnityEngine.Random.Range(0.94f, 1.06f));
            }
            else
            {
                UltimateAudioManager.ServerBroadcastSound(UltimateSoundType.Pickup, catchSoundPos, 0.70f, UnityEngine.Random.Range(0.95f, 1.05f));
            }

            if (UltimateRulesManager.IsPullPlay && !wasInFlight && UltimateRulesManager.LastThrower == null)
            {
                UltimateRulesManager.OffensiveTeam = catcherTeam;
                UltimateRulesManager.BroadcastAnnouncement($"#{catcher.Number} {catcher.Username} picked up the disc to Pull!", "#ffe97f");
                return;
            }

            if (!UltimateRulesManager.IsWarmup && wasInFlight && previousThrower != null)
            {
                if (UltimateRulesManager.AreOpponents(catcher, previousThrower))
                {
                    if (!wasPull)
                    {
                        if (UltimateRulesManager.IsInAttackingEndzone(catcher))
                        {
                            UltimateRulesManager.BroadcastAnnouncement($"CALLAHAN GOAL! Intercepted in the Endzone by #{catcher.Number} {catcher.Username}!", "#9b59b6");
                            UltimateRulesManager.TriggerGoal(catcherTeam, catcher, null, null, disc);
                            return;
                        }

                        UltimateRulesManager.BroadcastAnnouncement($"INTERCEPTION by #{catcher.Number} {catcher.Username}!", "#2ecc71");
                    }
                    else
                    {
                        UltimateRulesManager.BroadcastAnnouncement($"PULL CAUGHT by #{catcher.Number} {catcher.Username}!", "#2ecc71");
                    }

                    UltimateRulesManager.OffensiveTeam = catcherTeam;
                    UltimateRulesManager.LastThrower = null;
                    UltimateRulesManager.SecondLastThrower = null;
                    UltimateRulesManager.IsPullPlay = false;
                    UltimateRulesManager.IsCurrentThrowPull = false;

                    if (UltimateRulesManager.IsHolderPivotLocked)
                    {
                        WalkHolderToGoalLineIfInEndzone(catcher);
                    }
                    return;
                }
                else if (!UltimateRulesManager.IsPullPlay && !wasPull)
                {
                    if (wasTipped)
                    {
                        UltimateRulesManager.BroadcastAnnouncement($"SECOND-CHANCE CATCH off the tip by #{catcher.Number} {catcher.Username}!", "#2ecc71");
                    }

                    if (UltimateRulesManager.IsInAttackingEndzone(catcher))
                    {
                        UltimateRulesManager.BroadcastAnnouncement($"GOAL! Caught in the Endzone by #{catcher.Number} {catcher.Username}!", "#2ecc71");
                        UltimateRulesManager.TriggerGoal(catcherTeam, catcher, previousThrower, UltimateRulesManager.SecondLastThrower, disc);
                        return;
                    }
                }
            }

            if (!wasInFlight || (previousThrower != null && prevThrowerTeam != catcherTeam))
            {
                UltimateRulesManager.LastThrower = null;
                UltimateRulesManager.SecondLastThrower = null;
            }

            UltimateRulesManager.IsPullPlay = false;
            UltimateRulesManager.IsCurrentThrowPull = false;
            UltimateRulesManager.OffensiveTeam = UltimateRulesManager.IsWarmup ? PlayerTeam.None : catcherTeam;

            if (!UltimateRulesManager.IsWarmup && UltimateRulesManager.IsHolderPivotLocked)
            {
                WalkHolderToGoalLineIfInEndzone(catcher);
            }
        }

        private static void WalkHolderToGoalLineIfInEndzone(Player holder)
        {
            if (holder == null || holder.PlayerBody == null) return;
            if (UltimateRulesManager.IsPullPlay) return;

            Vector3 pos = holder.PlayerBody.transform.position;
            float goalLineZ = UltimateRulesManager.EndzoneZThreshold;
            float maxX = UltimateRulesManager.FieldHalfWidth - 0.35f;

            if (Mathf.Abs(pos.z) > goalLineZ || Mathf.Abs(pos.x) > maxX)
            {
                float clampedZ = Mathf.Clamp(pos.z, -goalLineZ, goalLineZ);
                float clampedX = Mathf.Clamp(pos.x, -maxX, maxX);
                Vector3 legalPivot = new Vector3(clampedX, pos.y, clampedZ);
                UltimateRulesManager.TeleportPlayerBody(holder.PlayerBody, legalPivot, holder.PlayerBody.transform.rotation);
                UltimateRulesManager.SetPivotAnchor(holder.OwnerClientId, legalPivot);
            }
        }

        private static void ApplyFrisbeeAerodynamics(Puck disc, Rigidbody rb)
        {
            if (rb == null || rb.isKinematic) return;
            rb.inertiaTensor = new Vector3(0.02f, 0.08f, 0.02f);
            rb.angularVelocity = Vector3.zero;

            float wobble = UltimateRulesManager.ActiveFlightWobble;
            if (wobble > 0.001f)
            {
                UltimateRulesManager.ActiveFlightWobble = Mathf.MoveTowards(wobble, 0f, Time.fixedDeltaTime * 0.28f);
            }

            Vector3 vel = rb.linearVelocity;
            Vector3 windVel = UltimateWindManager.CurrentWindVelocity * UltimateWindManager.AerodynamicWindScale;

            Vector3 airVel = vel - windVel;
            Vector3 horizAirVel = new Vector3(airVel.x, 0f, airVel.z);
            float horizAirSpeed = horizAirVel.magnitude;
            float totalAirSpeed = airVel.magnitude;

            Vector3 horizGroundVel = new Vector3(vel.x, 0f, vel.z);
            float horizGroundSpeed = horizGroundVel.magnitude;

            if (totalAirSpeed < 0.35f) return;

            Vector3 airVelDir = airVel / totalAirSpeed;
            Vector3 horizDir = (horizAirSpeed > 0.2f) ? (horizAirVel / horizAirSpeed) : disc.transform.forward;
            horizDir.y = 0f;
            if (horizDir.sqrMagnitude < 0.001f) horizDir = Vector3.forward;
            horizDir.Normalize();

            Vector3 discNormal = disc.transform.up;
            bool isInverted = discNormal.y < -0.1f;
            Vector3 effectiveNormal = isInverted ? -discNormal : discNormal;

            float sinAlpha = -Vector3.Dot(airVelDir, effectiveNormal);
            float aoaDeg = Mathf.Asin(Mathf.Clamp(sinAlpha, -1f, 1f)) * Mathf.Rad2Deg;
            float clampedAoA = Mathf.Clamp(aoaDeg, -12f, 24f);

            float gravityMag = Mathf.Abs(Physics.gravity.y);
            float baseGlideRatio = (isInverted ? 0.62f : 0.84f) - (wobble * 0.22f);
            float aoaLiftBonus = clampedAoA * 0.019f;

            float speedLiftFactor = Mathf.Clamp01(horizAirSpeed / 8.0f);
            float headwindPopupBonus = Mathf.Clamp((horizAirSpeed - horizGroundSpeed) * 0.035f, -0.12f, 0.18f);

            float verticalLiftAccel = gravityMag * Mathf.Clamp(
                (baseGlideRatio + aoaLiftBonus + headwindPopupBonus) * speedLiftFactor,
                0.10f,
                1.16f);

            if (vel.y > 0.5f)
            {
                verticalLiftAccel *= Mathf.Clamp01(1.0f - (vel.y / 13.5f));
            }
            Vector3 liftForce = Vector3.up * verticalLiftAccel;

            float linearDrag = 0.155f + Mathf.Max(0f, clampedAoA) * 0.009f + (wobble * 0.14f);
            Vector3 dragForce = -airVel * linearDrag;

            float crosswindBellyPush = Vector3.Dot(windVel, effectiveNormal);
            Vector3 windBellyForce = effectiveNormal * (crosswindBellyPush * (0.32f + wobble * 0.35f));

            Vector3 rightHoriz = Vector3.Cross(Vector3.up, horizDir);
            float bankLateralComponent = Vector3.Dot(effectiveNormal, rightHoriz);
            Vector3 bankCurveForce = rightHoriz * (bankLateralComponent * horizAirSpeed * 0.48f);

            if (horizAirSpeed > 0.5f && horizAirSpeed < 8.5f)
            {
                float spinSign = UltimateRulesManager.ActiveFlightSpinSign;
                Vector3 fadeDir = -rightHoriz * spinSign;
                float fadeStrength = Mathf.Clamp01((8.5f - horizAirSpeed) / 8.5f) * 1.45f;
                bankCurveForce += fadeDir * fadeStrength;
            }

            rb.AddForce(liftForce + dragForce + windBellyForce + bankCurveForce, ForceMode.Acceleration);

            if (horizGroundSpeed > 0.4f)
            {
                Vector3 lookHeading = (horizGroundVel + horizAirVel * 0.35f).normalized;
                Quaternion horizonLook = Quaternion.LookRotation(lookHeading, Vector3.up);
                Vector3 localUp = Quaternion.Inverse(horizonLook) * disc.transform.up;

                float currentRollDeg = Mathf.Atan2(-localUp.x, localUp.y) * Mathf.Rad2Deg;
                float currentPitchDeg = Mathf.Atan2(localUp.z, localUp.y) * Mathf.Rad2Deg;

                float targetPitchDeg = Mathf.Lerp(currentPitchDeg, -2.5f, Time.fixedDeltaTime * 1.8f);
                float fadeRollRate = (horizAirSpeed < 7.5f) ? (-UltimateRulesManager.ActiveFlightSpinSign * 4.5f * Time.fixedDeltaTime) : 0f;
                float targetRollDeg = Mathf.Lerp(currentRollDeg + fadeRollRate, 0f, Time.fixedDeltaTime * 0.15f);

                Quaternion targetFlightRot = horizonLook * Quaternion.Euler(targetPitchDeg, 0f, targetRollDeg);
                rb.MoveRotation(Quaternion.Slerp(disc.transform.rotation, targetFlightRot, Time.fixedDeltaTime * 8.0f));
            }
        }
    }

    // =========================================================================
    // GAME MODE HOOKS (Pull Lineups at +/- 32m Goal Lines)
    // =========================================================================
    [HarmonyPatch(typeof(PlayerBody), "ApplyCustomizations")]
    public static class PlayerBody_RemoveGoaliePads_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerBody __instance)
        {
            if (__instance.PlayerMesh != null)
            {
                __instance.PlayerMesh.SetLegPadsActive(false);
            }
        }
    }

    [HarmonyPatch(typeof(StandardGameMode<StandardGameModeConfig>), "HandleFaceOffStarted")]
    public static class StandardGameMode_OnFaceOffStarted_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(object __instance)
        {
            Level existingLevel = UnityEngine.Object.FindFirstObjectByType<Level>();
            if (existingLevel != null)
            {
                Level_GrassStadiumSetup_Patch.Postfix(existingLevel);
            }

            UltimateRulesManager.ActiveGameModeInstance = __instance;
            UltimateRulesManager.ResetPlayState();

            if (!NetworkRoles.IsServer) return;

            var players = PlayerRegistry.GetPlayers(false);
            int blueIdx = 0, redIdx = 0;

            foreach (var player in players)
            {
                if (!player.IsCharacterSpawned || player.PlayerBody == null) continue;

                PlayerTeam pTeam = UltimateRulesManager.GetTeam(player);
                float teamZ = (pTeam == PlayerTeam.Blue) ? UltimateRulesManager.EndzoneZThreshold : -UltimateRulesManager.EndzoneZThreshold;
                int idx = (pTeam == PlayerTeam.Blue) ? blueIdx++ : redIdx++;
                float xOffset = (idx - 1.5f) * 4.0f;

                Vector3 lineupPos = new Vector3(xOffset, 0.25f, teamZ);
                Quaternion lookCenter = Quaternion.LookRotation(new Vector3(0f, 0f, -Mathf.Sign(teamZ)), Vector3.up);

                UltimateRulesManager.TeleportPlayerBody(player.PlayerBody, lineupPos, lookCenter);
                player.PlayerBody.Server_Freeze((RigidbodyConstraints)10);
            }

            UltimateRulesManager.BroadcastAnnouncement($"Line up on the Goal Lines! {UltimateRulesManager.PullingTeam} will Pull!", "#ffe97f");
        }
    }

    [HarmonyPatch(typeof(PuckManager), "OnPucksForPhaseSpawnRequested")]
    public static class PuckManager_SingleDiscOnly_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(PuckManager __instance, PucksForPhaseSpawnRequested message)
        {
            if (!NetworkRoles.IsServer) return;

            GamePhase phase = message.Phase;
            var pucks = PuckRegistry.GetPucks(false).ToList();

            if (phase == GamePhase.Warmup)
            {
                UltimateRulesManager.ResetPlayState();
                UltimateRulesManager.IsPullPlay = false;

                foreach (var p in PlayerRegistry.GetPlayers(false))
                {
                    if (p != null && p.IsCharacterSpawned && p.PlayerBody != null)
                        p.PlayerBody.Server_Unfreeze();
                }

                for (int i = 0; i < pucks.Count; i++)
                {
                    if (pucks[i] == null || pucks[i].Rigidbody == null) continue;
                    pucks[i].Rigidbody.isKinematic = false;
                    UltimateRulesManager.UnfreezeDisc(pucks[i]);
                    float xSpread = ((i % 5) - 2) * 5.0f;
                    float zSpread = ((i / 5) - 1) * 8.0f;
                    Vector3 warmupSpot = new Vector3(xSpread, UltimateVisualTuning.DiscHalfThickness + 0.05f, zSpread);
                    pucks[i].Rigidbody.position = warmupSpot;
                    pucks[i].transform.position = warmupSpot;
                }
                return;
            }

            for (int i = 1; i < pucks.Count; i++)
            {
                if (pucks[i] != null)
                {
                    EventManager.Trigger(new PuckDespawnRequested(pucks[i]));
                }
            }

            Puck disc = pucks.FirstOrDefault();
            if (disc == null) return;

            if (phase == GamePhase.FaceOff || phase == GamePhase.Play)
            {
                Puck_UltimatePhysicsAndCatch_Patch.SetupPullDiscAndTeam(disc, isPlayStart: (phase == GamePhase.Play));
            }
        }
    }

    // =========================================================================
    // INTERCEPT STANDARD SPAWNS, ROLES & POSITION NAMES (1-6, ALL SKATERS)
    // =========================================================================
    [HarmonyPatch]
    public static class PlayerSpawning_EndzoneGoalLines_Patches
    {
        public static void GetGoalLineSpawnForPlayer(Player player, out Vector3 spawnPos, out Quaternion spawnRot)
        {
            bool isBlue = (UltimateRulesManager.GetTeam(player) == PlayerTeam.Blue);
            float goalLineZ = isBlue ? UltimateRulesManager.EndzoneZThreshold : -UltimateRulesManager.EndzoneZThreshold;

            float xOffset = UnityEngine.Random.Range(-10.0f, 10.0f);
            if (player != null && player.PlayerPosition != null)
            {
                xOffset = Mathf.Clamp(player.PlayerPosition.transform.position.x, -15f, 15f);
            }

            spawnPos = new Vector3(xOffset + UnityEngine.Random.Range(-0.75f, 0.75f), 0.25f, goalLineZ);
            spawnRot = Quaternion.LookRotation(new Vector3(0f, 0f, isBlue ? -1f : 1f), Vector3.up);
        }

        [HarmonyPatch(typeof(PlayerPosition), "Awake")]
        [HarmonyPrefix]
        public static void ForcePositionAttackerAwake(PlayerPosition __instance)
        {
            if (__instance == null) return;
            UltimateArena.Note(__instance);
            __instance.Role = PlayerRole.Attacker;
            __instance.Name = Level_GrassStadiumSetup_Patch.MapHockeyPositionNameToNumber(__instance.Name, 0);
        }

        [HarmonyPatch(typeof(PlayerPosition), "OnNetworkPostSpawn")]
        [HarmonyPrefix]
        public static void ForcePositionAttackerOnPostSpawn(PlayerPosition __instance)
        {
            if (__instance == null) return;
            UltimateArena.Note(__instance);
            __instance.Role = PlayerRole.Attacker;
            __instance.Name = Level_GrassStadiumSetup_Patch.MapHockeyPositionNameToNumber(__instance.Name, 0);
        }

        [HarmonyPatch(typeof(UIPositionSelect), "UpdatePosition")]
        [HarmonyPrefix]
        public static void EnsurePositionNumberBeforeUpdate(PlayerPosition playerPosition)
        {
            if (playerPosition == null) return;
            UltimateArena.Note(playerPosition);
            playerPosition.Role = PlayerRole.Attacker;
            playerPosition.Name = Level_GrassStadiumSetup_Patch.MapHockeyPositionNameToNumber(playerPosition.Name, 0);
        }

        [HarmonyPatch(typeof(Player), "Server_SetGameState")]
        [HarmonyPrefix]
        public static void ForceAttackerGameStateRole(ref PlayerRole? role)
        {
            if (role.HasValue && role.Value == PlayerRole.Goalie)
            {
                role = PlayerRole.Attacker;
            }
        }

        [HarmonyPatch(typeof(Player), "Server_SpawnCharacter")]
        [HarmonyPrefix]
        public static void OverrideSpawnCharacter(Player __instance, ref Vector3 position, ref Quaternion rotation, ref PlayerRole role)
        {
            role = PlayerRole.Attacker;
            if (__instance == null) return;
            PlayerTeam team = UltimateRulesManager.GetTeam(__instance);
            if (team == PlayerTeam.Blue || team == PlayerTeam.Red)
            {
                GetGoalLineSpawnForPlayer(__instance, out position, out rotation);
            }
        }

        [HarmonyPatch(typeof(Player), "Server_SpawnPlayerBody")]
        [HarmonyPrefix]
        public static void OverrideSpawnPlayerBody(Player __instance, ref Vector3 position, ref Quaternion rotation, ref PlayerRole role)
        {
            role = PlayerRole.Attacker;
            if (__instance == null) return;
            PlayerTeam team = UltimateRulesManager.GetTeam(__instance);
            if (team == PlayerTeam.Blue || team == PlayerTeam.Red)
            {
                GetGoalLineSpawnForPlayer(__instance, out position, out rotation);
            }
        }

        [HarmonyPatch(typeof(Player), "Server_SpawnStick")]
        [HarmonyPrefix]
        public static void OverrideSpawnStick(ref PlayerRole role)
        {
            role = PlayerRole.Attacker;
        }
    }

    // =========================================================================
    // SAFELY BLOCK MID-PLAY RESPAWN / POSITION SELECT
    // =========================================================================
    [HarmonyPatch]
    public static class PlayerController_BlockMidPlayRespawn_Patches
    {
        private static MethodBase _targetMethod;

        [HarmonyPrepare]
        public static bool Prepare()
        {
            string[] candidateMethods = new[]
            {
                "Client_RequestPositionSelectRpc",
                "OnPositionSelectActionPerformed",
                "OnPlayerPositionSelectRequested"
            };

            Type[] candidateTypes = new[] { typeof(Player), typeof(PlayerPosition) };

            foreach (var type in candidateTypes)
            {
                if (type == null) continue;
                foreach (var methodName in candidateMethods)
                {
                    var m = AccessTools.Method(type, methodName);
                    if (m != null)
                    {
                        _targetMethod = m;
                        return true;
                    }
                }
            }

            UltimateFrisbeePlugin.ModLogger.Info("Skipping BlockMidPlayRespawn patch (method not found on Player).");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => _targetMethod;

        [HarmonyPrefix]
        public static bool BlockPositionSelectDuringPlay()
        {
            if (GlobalStateManager.GameState.Phase == GamePhase.Play)
            {
                return false;
            }
            return true;
        }
    }
}