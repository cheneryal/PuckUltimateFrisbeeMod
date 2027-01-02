using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    public static class UltimateBotAI
    {
        public struct BotThrowPlan
        {
            public bool Valid;
            public Vector3 LaunchHorizDir;
            public float LaunchSpeed;
            public float LaunchPitchDeg;
            public float InitialRollDeg;
            public float NormalizedPower;
            public float Wobble;
            public UltimateThrowType ThrowType;
            public float SpinSign;
        }

        private enum ThrowPhase : byte
        {
            Scanning = 0,
            Windup = 1,
            Releasing = 2
        }

        private sealed class BotBrain
        {
            public ulong ClientId;
            public bool IsHandler;
            public int SlotIndex;

            // Cutting state
            public Vector3 CutTarget;
            public float CutUntil;
            public bool CutIsDeep;
            public float NextCutThink;

            // Defense matchup
            public ulong GuardTargetId = ulong.MaxValue;
            public float NextMatchupThink;

            // Warmup calm-catch state
            public ulong WarmupPartnerId = ulong.MaxValue;
            public ulong WarmupLastThrowerId = ulong.MaxValue;
            public float WarmupHoldPause = 1.6f;

            // Throw state machine
            public ThrowPhase ThrowPhase = ThrowPhase.Scanning;
            public float ThrowPhaseStart;
            public ulong ThrowTargetId = ulong.MaxValue;
            public Vector3 ThrowTargetSpot;
            public sbyte PivotSide;
            public UltimateThrowType PlannedThrowType = UltimateThrowType.Backhand;
            public BotThrowPlan PendingPlan;

            // Action cooldowns
            public float LastDiveAt = -99f;
            public float LastSkyJumpAt = -99f;
            public float GroundPickupWigglePhase;
            public float PickupPitchDeg = 38f;
            public float PickupYawDeg = 0f;
            public float PickupStartedAt = -1f;
            public bool PickupLoggedStuck = false;
        }

        private static readonly Dictionary<ulong, BotBrain> _brains = new Dictionary<ulong, BotBrain>();
        private static readonly Dictionary<ulong, BotThrowPlan> _pendingThrowOverrides = new Dictionary<ulong, BotThrowPlan>();
        private static readonly Dictionary<ulong, float> _lastWarmupThrowToHumanAt = new Dictionary<ulong, float>();
        private static readonly List<Player> _playersBuf = new List<Player>(16);
        private static readonly List<Puck> _pucksBuf = new List<Puck>(8);

        // Cached flight prediction per tick (recomputed once per FixedUpdate for match disc)
        private static Vector3 _matchInterceptPos;
        private static float _matchInterceptTime;
        private static bool _matchHasIntercept;
        private static float _lastMatchPredictTime = -1f;

        public static void Reset()
        {
            _brains.Clear();
            _pendingThrowOverrides.Clear();
            _lastWarmupThrowToHumanAt.Clear();
            _matchHasIntercept = false;
            _lastMatchPredictTime = -1f;
        }

        public static void ForgetBot(ulong clientId)
        {
            _brains.Remove(clientId);
            _pendingThrowOverrides.Remove(clientId);
        }

        internal static void StageBotThrowPlan(ulong clientId, BotThrowPlan plan)
        {
            _pendingThrowOverrides[clientId] = plan;
        }

        public static bool TryConsumeBotThrowPlan(Player thrower, out BotThrowPlan plan)
        {
            plan = default;
            if (thrower == null || !UltimateBotIdentity.IsBot(thrower)) return false;

            if (_pendingThrowOverrides.TryGetValue(thrower.OwnerClientId, out BotThrowPlan stored) && stored.Valid)
            {
                _pendingThrowOverrides.Remove(thrower.OwnerClientId);
                plan = stored;
                return true;
            }
            return false;
        }

        public static void ServerFixedUpdate(IEnumerable<Player> bots)
        {
            GamePhase phase = GlobalStateManager.GameState.Phase;
            bool isWarmup = UltimateRulesManager.IsWarmup;
            bool isLiveMatch = (phase == GamePhase.Play);

            var rawPlayers = PlayerRegistry.GetPlayers(false);
            _playersBuf.Clear();
            for (int i = 0; i < rawPlayers.Count; i++) _playersBuf.Add(rawPlayers[i]);

            var rawPucks = PuckRegistry.GetPucks(false);
            _pucksBuf.Clear();
            for (int i = 0; i < rawPucks.Count; i++) _pucksBuf.Add(rawPucks[i]);

            if (!isWarmup && !isLiveMatch)
            {
                foreach (var bot in bots)
                {
                    if (bot != null) IdleBot(bot);
                }
                return;
            }

            if (isWarmup)
            {
                TickWarmup(bots, _playersBuf, _pucksBuf);
                return;
            }

            Puck matchDisc = _pucksBuf.FirstOrDefault(p => p != null && p.IsSpawned && !p.IsReplay);
            if (matchDisc == null)
            {
                foreach (var bot in bots)
                {
                    if (bot != null) IdleBot(bot);
                }
                return;
            }

            TickMatch(bots, _playersBuf, matchDisc);
        }

        // =====================================================================
        // MATCH AI (FULL ULTIMATE FRISBEE GAMEPLAY)
        // =====================================================================
        private static void TickMatch(IEnumerable<Player> bots, List<Player> allPlayers, Puck disc)
        {
            UpdateMatchDiscPrediction(disc);

            Player holder = UltimateRulesManager.Holder;
            bool isPullPlay = UltimateRulesManager.IsPullPlay;
            bool isAirborne = UltimateRulesManager.IsDiscInFlight && !UltimateRulesManager.IsDiscTumblingOnGround;
            bool isGrounded = holder == null && !isAirborne;
            PlayerTeam offTeam = UltimateRulesManager.OffensiveTeam;
            PlayerTeam pullTeam = UltimateRulesManager.PullingTeam;

            Player designatedPicker = null;
            if (isGrounded)
            {
                PlayerTeam pickupTeam = isPullPlay ? pullTeam : offTeam;
                designatedPicker = FindClosestPlayerOnTeam(allPlayers, pickupTeam, disc.transform.position, preferRealIfClose: true);
            }

            Player designatedMarker = null;
            if (holder != null && !isPullPlay && holder.PlayerBody != null)
            {
                designatedMarker = FindDesignatedMarker(holder, allPlayers);
            }

            var blueOrder = GetTeamRoster(allPlayers, PlayerTeam.Blue);
            var redOrder = GetTeamRoster(allPlayers, PlayerTeam.Red);

            foreach (Player bot in bots)
            {
                if (!IsControllableBot(bot)) continue;

                BotBrain brain = GetBrain(bot, bot.Team == PlayerTeam.Blue ? blueOrder : redOrder);

                if (holder == bot)
                {
                    TickBotThrower(bot, brain, disc, allPlayers, isWarmup: false);
                    continue;
                }

                ResetThrowBrain(bot, brain);

                PlayerTeam myTeam = UltimateRulesManager.GetTeam(bot);

                if (isPullPlay)
                {
                    if (myTeam == pullTeam && isGrounded && designatedPicker == bot)
                    {
                        RunToGroundPickup(bot, brain, disc.transform.position, sprintFar: true);
                    }
                    else
                    {
                        HoldGoalLinePosition(bot, brain, myTeam, disc.transform.position);
                    }
                    continue;
                }

                if (isAirborne)
                {
                    TickAirbornePlay(bot, brain, disc, allPlayers, myTeam == offTeam);
                    continue;
                }

                if (isGrounded)
                {
                    if (designatedPicker == bot && (offTeam == PlayerTeam.None || myTeam == offTeam))
                    {
                        RunToGroundPickup(bot, brain, disc.transform.position, sprintFar: true);
                    }
                    else if (myTeam == offTeam)
                    {
                        RunOffenseWithoutDisc(bot, brain, disc.transform.position, null, allPlayers);
                    }
                    else
                    {
                        RunDefense(bot, brain, disc.transform.position, null, null, allPlayers);
                    }
                    continue;
                }

                if (holder != null && holder.PlayerBody != null)
                {
                    Vector3 discPos = holder.PlayerBody.transform.position;
                    if (myTeam == UltimateRulesManager.GetTeam(holder))
                    {
                        RunOffenseWithoutDisc(bot, brain, discPos, holder, allPlayers);
                    }
                    else
                    {
                        RunDefense(bot, brain, discPos, holder, designatedMarker, allPlayers);
                    }
                }
            }
        }

        // =====================================================================
        // WARMUP AI (CALM, RELAXED CATCH LANES — NO FIRING SQUAD CHAOS!)
        // =====================================================================
        private static void TickWarmup(IEnumerable<Player> bots, List<Player> allPlayers, List<Puck> pucks)
        {
            var freeDiscs = new List<Puck>();
            for (int i = 0; i < pucks.Count; i++)
            {
                Puck p = pucks[i];
                if (p == null || !p.IsSpawned || p.IsReplay) continue;
                var ds = UltimateRulesManager.GetDiscState(p);
                if (ds.DiscGolfOwnerClientId != ulong.MaxValue || ds.IsJackpotDisc) continue;
                if (Mathf.Abs(p.transform.position.x) > 20f || Mathf.Abs(p.transform.position.z) > 46f) continue;
                freeDiscs.Add(p);
            }

            // Build deterministic sorted list of controllable bots so we can pair them into calm catch lanes
            var botList = new List<Player>();
            foreach (Player b in bots)
            {
                if (IsControllableBot(b)) botList.Add(b);
            }
            botList.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));

            // Count how many free discs are currently active among bots (held or flying from a bot)
            int botActiveDiscs = 0;
            for (int i = 0; i < freeDiscs.Count; i++)
            {
                var ds = UltimateRulesManager.GetDiscState(freeDiscs[i]);
                if ((ds.Holder != null && UltimateBotIdentity.IsBot(ds.Holder)) ||
                    (ds.IsDiscInFlight && !ds.IsDiscTumblingOnGround && ds.LastThrower != null && UltimateBotIdentity.IsBot(ds.LastThrower)))
                {
                    botActiveDiscs++;
                }
            }

            // Keep warmup chill: at most 1 disc per pair of bots (max 3-4 discs flying at once instead of 10!)
            int maxBotDiscs = Mathf.Clamp((botList.Count + 1) / 2, 1, 3);
            var claimedGroundDiscs = new HashSet<Puck>();

            for (int idx = 0; idx < botList.Count; idx++)
            {
                Player bot = botList[idx];
                BotBrain brain = GetBrain(bot, null);
                brain.SlotIndex = idx;

                // Assign calm catch partner (0<->1, 2<->3, 4<->5, ...)
                int partnerIdx = (idx % 2 == 0) ? idx + 1 : idx - 1;
                if (partnerIdx >= 0 && partnerIdx < botList.Count)
                    brain.WarmupPartnerId = botList[partnerIdx].OwnerClientId;
                else
                    brain.WarmupPartnerId = ulong.MaxValue;

                // 1. Holding a warmup disc -> relaxed pause, then gentle pass to partner (or human if human threw to us)
                Puck heldDisc = FindWarmupDiscHeldBy(bot, freeDiscs);
                if (heldDisc != null)
                {
                    var ds = UltimateRulesManager.GetDiscState(heldDisc);
                    if (ds.LastThrower != null && ds.LastThrower != bot)
                    {
                        brain.WarmupLastThrowerId = ds.LastThrower.OwnerClientId;
                    }
                    TickBotThrower(bot, brain, heldDisc, allPlayers, isWarmup: true);
                    continue;
                }

                ResetThrowBrain(bot, brain);
                Vector3 botPos = bot.PlayerBody.transform.position;

                // 2. Catch an incoming disc actually flying near THIS bot (never steal from a human!)
                Puck incomingDisc = null;
                Vector3 interceptPos = Vector3.zero;
                float bestDist = 11.5f;

                for (int i = 0; i < freeDiscs.Count; i++)
                {
                    Puck d = freeDiscs[i];
                    var ds = UltimateRulesManager.GetDiscState(d);
                    if (ds.Holder != null || !ds.IsDiscInFlight || ds.IsDiscTumblingOnGround) continue;
                    if (ds.LastThrower == bot && (Time.time - ds.ReleaseTime) < 0.7f) continue;

                    if (PredictDiscIntercept(d, ds.ActiveFlightSpinSign, out Vector3 landPt, out _))
                    {
                        float dist = FlatDistance(botPos, landPt);
                        if (dist < bestDist && !IsHumanCloserToPoint(allPlayers, landPt, dist + 2.5f, excludePlayer: ds.LastThrower))
                        {
                            bestDist = dist;
                            incomingDisc = d;
                            interceptPos = landPt;
                        }
                    }
                }

                if (incomingDisc != null)
                {
                    // Jog calmly to catch (no frantic sprinting or diving in warmup)
                    MoveBot(bot, ClampInsideStadium(interceptPos), lookAt: incomingDisc.transform.position, sprint: false, arriveDist: 0.45f);
                    AimHandAtWorldPoint(bot, FlatDistance(botPos, incomingDisc.transform.position) < 5.5f
                        ? incomingDisc.transform.position
                        : (interceptPos + Vector3.up * 1.15f));
                    continue;
                }

                // 3. Only pick up an idle grounded disc if our calm cap allows it and no human is nearby
                if (botActiveDiscs < maxBotDiscs)
                {
                    Puck groundDisc = null;
                    float bestGroundDist = 14f;

                    for (int i = 0; i < freeDiscs.Count; i++)
                    {
                        Puck d = freeDiscs[i];
                        if (claimedGroundDiscs.Contains(d)) continue;
                        var ds = UltimateRulesManager.GetDiscState(d);
                        if (ds.Holder != null || (ds.IsDiscInFlight && !ds.IsDiscTumblingOnGround)) continue;

                        // Never touch a disc near a human player
                        if (IsHumanCloserToPoint(allPlayers, d.transform.position, 6.0f)) continue;

                        float dist = FlatDistance(botPos, d.transform.position);
                        if (dist < bestGroundDist)
                        {
                            bestGroundDist = dist;
                            groundDisc = d;
                        }
                    }

                    if (groundDisc != null)
                    {
                        claimedGroundDiscs.Add(groundDisc);
                        botActiveDiscs++;
                        RunToGroundPickup(bot, brain, groundDisc.transform.position, sprintFar: false);
                        continue;
                    }
                }

                // 4. Stand calmly in our warmup catch lane facing our partner (or nearby human holding a disc)
                int pairIdx = idx / 2;
                bool sideA = (idx % 2 == 0);
                float laneZ = ((pairIdx % 4) - 1.5f) * 12.0f;
                float laneX = sideA ? -9.5f : 9.5f;
                Vector3 laneSpot = new Vector3(laneX, 0f, laneZ);

                Vector3 lookTarget = new Vector3(-laneX, 0f, laneZ);
                Player partner = brain.WarmupPartnerId != ulong.MaxValue
                    ? PlayerRegistry.GetPlayerByClientId(brain.WarmupPartnerId)
                    : null;
                if (partner != null && partner.PlayerBody != null)
                {
                    lookTarget = partner.PlayerBody.transform.position;
                }

                MoveBot(bot, laneSpot, lookAt: lookTarget, sprint: false, arriveDist: 1.5f);
                AimHandNeutral(bot, lookTarget + Vector3.up * 1.25f);
            }
        }

        // =====================================================================
        // THROWER AI (PIVOT, SCAN, WINDUP, PUMP FAKE, SOLVED RELEASE)
        // =====================================================================
        private static void TickBotThrower(Player bot, BotBrain brain, Puck disc, List<Player> allPlayers, bool isWarmup)
        {
            ulong id = bot.OwnerClientId;
            PlayerBody body = bot.PlayerBody;
            Vector3 myPos = body.transform.position;
            bool isPull = !isWarmup && UltimateRulesManager.IsPullPlay;

            // Keep human clutch flag off for bots; we fire ServerExecuteBotThrow directly on release
            UltimateDiveMod.ClientThrowClutchHeld[id] = false;

            bool pivotLocked = isWarmup
                ? UltimateRulesManager.GetDiscState(disc).IsHolderPivotLocked
                : UltimateRulesManager.IsHolderPivotLocked;

            if (!pivotLocked && !isPull)
            {
                ClearMovementInputs(bot, stop: true);
                return;
            }

            float catchTime = isWarmup ? UltimateRulesManager.GetDiscState(disc).CatchTime : UltimateRulesManager.CatchTime;
            float holdElapsed = Time.time - catchTime;
            float minReadTime = isPull ? 0.55f : (isWarmup ? brain.WarmupHoldPause : 0.45f);

            Player marker = (!isWarmup && !isPull) ? UltimateRulesManager.ActiveMarker : null;

            switch (brain.ThrowPhase)
            {
                case ThrowPhase.Scanning:
                {
                    ClearMovementInputs(bot, stop: false);

                    float attackDirZ = AttackDirectionZ(UltimateRulesManager.GetTeam(bot));
                    Vector3 scanLook = myPos + new Vector3(0f, 0f, attackDirZ * 15f);

                    if (holdElapsed < minReadTime)
                    {
                        FacePoint(bot, scanLook);
                        AimHandNeutral(bot, scanLook + Vector3.up * 1.25f);
                        return;
                    }

                    if (isPull)
                    {
                        float targetZ = (UltimateRulesManager.GetTeam(bot) == PlayerTeam.Blue) ? -25f : 25f;
                        Vector3 downfieldCenter = new Vector3(0f, 1.3f, targetZ);

                        // Finish turning downfield before winding up the pull
                        FacePoint(bot, downfieldCenter);
                        Vector3 toPull = downfieldCenter - myPos;
                        toPull.y = 0f;
                        float faceErr = Vector3.Angle(
                            Vector3.ProjectOnPlane(body.transform.forward, Vector3.up),
                            toPull.normalized);

                        if (faceErr > 32f && holdElapsed < 2.2f)
                        {
                            AimHandNeutral(bot, downfieldCenter);
                            return;
                        }

                        Vector3 pullTarget = new Vector3(UnityEngine.Random.Range(-5.5f, 5.5f), 1.3f, targetZ);
                        BeginBotWindup(bot, brain, pullTarget, ulong.MaxValue, marker, isPull: true, isWarmup: false);
                        return;
                    }

                    if (TrySelectThrowTarget(bot, brain, allPlayers, isWarmup, holdElapsed, out Player targetPlayer, out Vector3 leadSpot))
                    {
                        if (isWarmup && UltimateBotIdentity.IsRealPlayer(targetPlayer))
                        {
                            _lastWarmupThrowToHumanAt[targetPlayer.OwnerClientId] = Time.time;
                        }
                        BeginBotWindup(bot, brain, leadSpot, targetPlayer.OwnerClientId, marker, isPull: false, isWarmup: isWarmup);
                        return;
                    }

                    FacePoint(bot, scanLook);
                    if (!isWarmup)
                    {
                        sbyte lookPivot = (sbyte)(Mathf.Sin(Time.time * 2.2f + brain.SlotIndex) >= 0f ? 1 : -1);
                        UltimateDiveMod.ClientStrafeState[id] = lookPivot;
                        AimHandForThrowSide(bot, lookPivot > 0 ? UltimateThrowType.Forehand : UltimateThrowType.Backhand, windupPhase01: 0.2f);
                    }
                    else
                    {
                        UltimateDiveMod.ClientStrafeState[id] = 0;
                        AimHandNeutral(bot, scanLook + Vector3.up * 1.25f);
                    }
                    break;
                }

                case ThrowPhase.Windup:
                {
                    float elapsed = Time.time - brain.ThrowPhaseStart;
                    float windupDur = isPull ? 0.34f : 0.24f;

                    if (!isPull && brain.ThrowTargetId != ulong.MaxValue)
                    {
                        Player target = PlayerRegistry.GetPlayerByClientId(brain.ThrowTargetId);
                        if (target != null && target.IsCharacterSpawned && target.PlayerBody != null)
                        {
                            if (!isWarmup && elapsed > 0.10f && elapsed < 0.18f && UltimateRulesManager.StallCount < 6.5f && holdElapsed < 4.5f)
                            {
                                float laneClear = MeasureLaneClearance(myPos, target.PlayerBody.transform.position, bot, target, allPlayers);
                                if (laneClear < 0.65f)
                                {
                                    brain.ThrowPhase = ThrowPhase.Scanning;
                                    return;
                                }
                            }

                            brain.ThrowTargetSpot = ComputeLeadSpot(myPos, target, isWarmup);
                        }
                    }

                    FacePoint(bot, brain.ThrowTargetSpot);
                    UltimateDiveMod.ClientStrafeState[id] = isWarmup ? (sbyte)0 : brain.PivotSide;
                    bot.PlayerInput.MoveInput.ServerValue = Vector2.zero;

                    float t = Mathf.Clamp01(elapsed / windupDur);
                    AimHandForThrowSide(bot, brain.PlannedThrowType, windupPhase01: t);

                    if (elapsed >= windupDur)
                    {
                        brain.PendingPlan = SolveBotThrow(
                            bot,
                            disc.transform.position,
                            brain.ThrowTargetSpot,
                            brain.PlannedThrowType,
                            isPull,
                            isWarmup);
                        brain.ThrowPhase = ThrowPhase.Releasing;
                        brain.ThrowPhaseStart = Time.time;
                    }
                    break;
                }

                case ThrowPhase.Releasing:
                {
                    float elapsed = Time.time - brain.ThrowPhaseStart;
                    FacePoint(bot, brain.ThrowTargetSpot);
                    UltimateDiveMod.ClientStrafeState[id] = isWarmup ? (sbyte)0 : brain.PivotSide;

                    AimHandAtWorldPoint(bot, brain.ThrowTargetSpot);

                    if (elapsed >= 0.06f)
                    {
                        BotThrowPlan plan = brain.PendingPlan;
                        brain.ThrowPhase = ThrowPhase.Scanning;
                        brain.WarmupHoldPause = UnityEngine.Random.Range(1.4f, 2.3f);
                        brain.WarmupLastThrowerId = ulong.MaxValue;

                        Puck_UltimatePhysicsAndCatch_Patch.ServerExecuteBotThrow(disc, bot, plan);
                    }
                    break;
                }
            }
        }

        private static void BeginBotWindup(
            Player bot,
            BotBrain brain,
            Vector3 targetSpot,
            ulong targetClientId,
            Player marker,
            bool isPull,
            bool isWarmup)
        {
            Vector3 myPos = bot.PlayerBody.transform.position;
            Vector3 toTarget = targetSpot - myPos;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            Vector3 targetDir = dist > 0.01f ? (toTarget / dist) : bot.PlayerBody.transform.forward;

            bool isLeft = bot.Handedness == PlayerHandedness.Left;
            float domSign = isLeft ? -1f : 1f;

            sbyte pivotSide = 0;
            if (marker != null && marker.PlayerBody != null)
            {
                Vector3 rightOfThrow = Vector3.Cross(Vector3.up, targetDir);
                float markerSide = Vector3.Dot(marker.PlayerBody.transform.position - myPos, rightOfThrow);
                pivotSide = (sbyte)(markerSide >= 0f ? -1 : 1);
            }
            else if (!isPull && !isWarmup)
            {
                pivotSide = (sbyte)(UnityEngine.Random.value < 0.5f ? 1 : -1);
            }

            UltimateThrowType throwType;
            if (isPull)
            {
                throwType = UltimateThrowType.Backhand;
            }
            else if (!isWarmup && UltimateRulesManager.StallCount >= 6.5f && dist > 10f && dist < 28f && UnityEngine.Random.value < 0.25f)
            {
                throwType = UltimateThrowType.Hammer;
            }
            else if (isWarmup)
            {
                throwType = (UnityEngine.Random.value < 0.6f) ? UltimateThrowType.Backhand : UltimateThrowType.Forehand;
            }
            else
            {
                bool forehandSide = (pivotSide * domSign) > 0f;
                throwType = forehandSide ? UltimateThrowType.Forehand : UltimateThrowType.Backhand;
            }

            brain.ThrowPhase = ThrowPhase.Windup;
            brain.ThrowPhaseStart = Time.time;
            brain.ThrowTargetId = targetClientId;
            brain.ThrowTargetSpot = targetSpot;
            brain.PivotSide = pivotSide;
            brain.PlannedThrowType = throwType;
        }

        private static bool TrySelectThrowTarget(
            Player thrower,
            BotBrain brain,
            List<Player> allPlayers,
            bool isWarmup,
            float holdElapsed,
            out Player bestTarget,
            out Vector3 bestLeadSpot)
        {
            bestTarget = null;
            bestLeadSpot = Vector3.zero;

            Vector3 myPos = thrower.PlayerBody.transform.position;

            if (isWarmup)
            {
                // 1. If a human just threw this disc to us, toss it calmly right back to them!
                if (brain.WarmupLastThrowerId != ulong.MaxValue)
                {
                    Player lastHuman = PlayerRegistry.GetPlayerByClientId(brain.WarmupLastThrowerId);
                    if (IsValidWarmupHumanTarget(thrower, lastHuman, myPos))
                    {
                        bestTarget = lastHuman;
                        bestLeadSpot = ComputeLeadSpot(myPos, lastHuman, isWarmup: true);
                        return true;
                    }
                }

                // 2. If our designated warmup bot partner is free, play calm catch with them
                if (brain.WarmupPartnerId != ulong.MaxValue)
                {
                    Player partner = PlayerRegistry.GetPlayerByClientId(brain.WarmupPartnerId);
                    if (partner != null && partner != thrower && partner.IsCharacterSpawned && partner.PlayerBody != null &&
                        !UltimateNetworkSync.IsPlayerHoldingAnyDisc(partner.OwnerClientId))
                    {
                        float d = FlatDistance(myPos, partner.PlayerBody.transform.position);
                        if (d >= 5f && d <= 32f)
                        {
                            bestTarget = partner;
                            bestLeadSpot = ComputeLeadSpot(myPos, partner, isWarmup: true);
                            return true;
                        }
                    }
                }

                // 3. Otherwise, optionally throw to an idle human on the field (max 1 throw every 4s per human!)
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (!IsValidWarmupHumanTarget(thrower, p, myPos)) continue;

                    if (_lastWarmupThrowToHumanAt.TryGetValue(p.OwnerClientId, out float lastAt) && (Time.time - lastAt) < 4.5f)
                        continue;

                    bestTarget = p;
                    bestLeadSpot = ComputeLeadSpot(myPos, p, isWarmup: true);
                    return true;
                }

                // 4. Fallback: any free bot in range
                float bestBotDist = float.MaxValue;
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    Player p = allPlayers[i];
                    if (p == null || p == thrower || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                    if (!UltimateBotIdentity.IsBot(p)) continue;
                    if (UltimateNetworkSync.IsPlayerHoldingAnyDisc(p.OwnerClientId)) continue;

                    float d = FlatDistance(myPos, p.PlayerBody.transform.position);
                    if (d >= 6f && d <= 30f && d < bestBotDist)
                    {
                        bestBotDist = d;
                        bestTarget = p;
                        bestLeadSpot = ComputeLeadSpot(myPos, p, isWarmup: true);
                    }
                }
                return bestTarget != null;
            }

            // MATCH PLAY: teammates only
            PlayerTeam myTeam = UltimateRulesManager.GetTeam(thrower);
            float attackDirZ = AttackDirectionZ(myTeam);
            // Even without a marker, relax thresholds over holdElapsed so bots never freeze holding the disc
            float pressure = Mathf.Max(UltimateRulesManager.StallCount, holdElapsed * 0.95f);
            bool desperate = pressure >= 5.5f;
            float bestScore = desperate ? -999f : 2.0f;

            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == thrower || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (UltimateRulesManager.GetTeam(p) != myTeam) continue;

                Vector3 leadPos = ComputeLeadSpot(myPos, p, isWarmup: false);
                float dist = FlatDistance(myPos, leadPos);

                if (dist < 3.0f || dist > 56f) continue;
                if (UltimateRulesManager.IsPositionOutOfBounds(leadPos)) continue;

                float openness = DistanceToNearestOpponent(leadPos, myTeam, allPlayers);
                float laneClear = MeasureLaneClearance(myPos, leadPos, thrower, p, allPlayers);

                float minOpen = pressure >= 3.5f ? 1.25f : 1.95f;
                float minLane = pressure >= 3.5f ? 0.65f : 0.90f;
                if (!desperate && (openness < minOpen || laneClear < minLane))
                    continue;

                float yardGain = (leadPos.z - myPos.z) * attackDirZ;
                bool inAttackingEndzone = (myTeam == PlayerTeam.Blue)
                    ? (leadPos.z <= -UltimateRulesManager.EndzoneZThreshold + 0.5f)
                    : (leadPos.z >= UltimateRulesManager.EndzoneZThreshold - 0.5f);

                float scoreVal = 0f;
                scoreVal += Mathf.Clamp(openness, 0f, 10f) * 2.8f;
                scoreVal += Mathf.Clamp(laneClear, 0f, 6f) * 2.0f;
                scoreVal += Mathf.Clamp(yardGain, -12f, 38f) * 0.55f;

                if (inAttackingEndzone && openness > 2.2f) scoreVal += 32f;
                if (UltimateBotIdentity.IsRealPlayer(p)) scoreVal += 7.5f;
                if (pressure >= 4.8f && dist <= 16f && openness >= 2.2f) scoreVal += 10f;
                if (dist > 34f && openness < 5.5f) scoreVal -= 14f;

                if (scoreVal > bestScore)
                {
                    bestScore = scoreVal;
                    bestTarget = p;
                    bestLeadSpot = leadPos;
                }
            }

            return bestTarget != null;
        }

        private static bool IsValidWarmupHumanTarget(Player thrower, Player human, Vector3 myPos)
        {
            if (human == null || human == thrower || !UltimateBotIdentity.IsRealPlayer(human)) return false;
            if (!human.IsCharacterSpawned || human.PlayerBody == null) return false;
            if (UltimateNetworkSync.IsPlayerHoldingAnyDisc(human.OwnerClientId)) return false;
            if (UltimateWarmupPlayground.IsPlayerInDiscGolf(human.OwnerClientId)) return false;

            Vector3 pPos = human.PlayerBody.transform.position;
            if (Mathf.Abs(pPos.x) > 19f || Mathf.Abs(pPos.z) > 42f) return false;

            float d = FlatDistance(myPos, pPos);
            if (d < 5.5f || d > 28f) return false;

            // Never throw if another bot is already winding up to throw to this human
            foreach (var kvp in _brains)
            {
                if (kvp.Key == thrower.OwnerClientId) continue;
                if (kvp.Value.ThrowPhase != ThrowPhase.Scanning && kvp.Value.ThrowTargetId == human.OwnerClientId)
                    return false;
            }

            return true;
        }

        private static Vector3 ComputeLeadSpot(Vector3 fromPos, Player receiver, bool isWarmup)
        {
            Vector3 pos = receiver.PlayerBody.transform.position;
            Vector3 vel = receiver.PlayerBody.Rigidbody != null ? receiver.PlayerBody.Rigidbody.linearVelocity : Vector3.zero;
            vel.y = 0f;

            float dist = FlatDistance(fromPos, pos);
            float avgSpeed = Mathf.Lerp(11.5f, 22.5f, Mathf.Clamp01((dist - 6f) / 38f));
            float leadTime = Mathf.Clamp(dist / avgSpeed, 0.15f, isWarmup ? 0.9f : 1.75f);

            Vector3 lead = pos + vel * (leadTime * (isWarmup ? 0.55f : 0.72f));

            float maxX = UltimateRulesManager.FieldHalfWidth - 1.2f;
            float maxZ = UltimateRulesManager.FieldHalfLength - 1.4f;
            lead.x = Mathf.Clamp(lead.x, -maxX, maxX);
            lead.z = Mathf.Clamp(lead.z, -maxZ, maxZ);
            lead.y = 1.25f;
            return lead;
        }

        // =====================================================================
        // OFFENSE (WITHOUT DISC): HANDLER RESETS + ALTERNATING CUTS
        // =====================================================================
        private static void RunOffenseWithoutDisc(
            Player bot,
            BotBrain brain,
            Vector3 discPos,
            Player holder,
            List<Player> allPlayers)
        {
            PlayerTeam myTeam = UltimateRulesManager.GetTeam(bot);
            float attackDirZ = AttackDirectionZ(myTeam);
            Vector3 myPos = bot.PlayerBody.transform.position;
            float stall = UltimateRulesManager.StallCount;

            if (brain.IsHandler)
            {
                float sideSign = (discPos.x >= 0f) ? -1f : 1f;
                if (brain.SlotIndex % 2 == 1) sideSign = -sideSign;

                float lateralDist = 9.5f;
                float backOffset = (stall >= 4.0f) ? -2.5f : -5.5f;
                if (stall >= 5.0f)
                {
                    float phase = Mathf.Sin(Time.time * 2.0f + brain.SlotIndex);
                    backOffset = phase > 0f ? 2.5f : -5.0f;
                }

                Vector3 resetSpot = ClampInsideField(new Vector3(
                    discPos.x + sideSign * lateralDist,
                    0f,
                    discPos.z + attackDirZ * backOffset));

                bool sprint = stall >= 4.0f || FlatDistance(myPos, resetSpot) > 5f;
                MoveBot(bot, resetSpot, lookAt: discPos, sprint: sprint, arriveDist: 1.5f);
                AimHandNeutral(bot, discPos + Vector3.up * 1.2f);
                return;
            }

            int cutterIdx = Mathf.Max(0, brain.SlotIndex - 2);
            int cyclePhase = Mathf.FloorToInt(Time.time / 3.2f) % 3;
            bool isMyTurnToCut = (cutterIdx % 3 == cyclePhase) || (stall >= 5.5f);

            if (Time.time >= brain.NextCutThink || Time.time >= brain.CutUntil || FlatDistance(myPos, brain.CutTarget) < 2.0f)
            {
                brain.NextCutThink = Time.time + 0.6f;

                float goalLineZ = (myTeam == PlayerTeam.Blue)
                    ? -UltimateRulesManager.EndzoneZThreshold
                    : UltimateRulesManager.EndzoneZThreshold;
                float distToGoal = (goalLineZ - discPos.z) * attackDirZ;

                if (isMyTurnToCut)
                {
                    brain.CutUntil = Time.time + UnityEngine.Random.Range(2.2f, 3.2f);
                    float openSide = (cutterIdx % 2 == 0) ? 1f : -1f;
                    if (Mathf.Abs(discPos.x) > 8f) openSide = -Mathf.Sign(discPos.x);

                    if (distToGoal <= 16f)
                    {
                        float ezDepth = UnityEngine.Random.Range(3.5f, 12.5f);
                        float ezX = openSide * UnityEngine.Random.Range(4.5f, 13.5f);
                        brain.CutTarget = ClampInsideField(new Vector3(ezX, 0f, goalLineZ + attackDirZ * ezDepth));
                        brain.CutIsDeep = true;
                    }
                    else
                    {
                        float defDist = DistanceToNearestOpponent(myPos, myTeam, allPlayers);
                        bool goDeep = (cutterIdx == 1 && distToGoal > 20f) || (defDist < 3.0f && UnityEngine.Random.value < 0.45f);
                        brain.CutIsDeep = goDeep;

                        float cutZ = goDeep
                            ? discPos.z + attackDirZ * UnityEngine.Random.Range(24f, 36f)
                            : discPos.z + attackDirZ * UnityEngine.Random.Range(9.5f, 17.5f);
                        float cutX = Mathf.Clamp(discPos.x + openSide * UnityEngine.Random.Range(5.5f, 13.5f), -15.5f, 15.5f);
                        brain.CutTarget = ClampInsideField(new Vector3(cutX, 0f, cutZ));
                    }
                }
                else
                {
                    brain.CutUntil = Time.time + 1.2f;
                    brain.CutIsDeep = false;
                    float stackDepth = 15f + cutterIdx * 7.5f;
                    float stackX = Mathf.Clamp(discPos.x * 0.25f + (cutterIdx - 1) * 1.8f, -8f, 8f);
                    brain.CutTarget = ClampInsideField(new Vector3(stackX, 0f, discPos.z + attackDirZ * stackDepth));
                }
            }

            if (FlatDistance(brain.CutTarget, discPos) < 5.5f)
            {
                brain.CutTarget = ClampInsideField(discPos + new Vector3(0f, 0f, attackDirZ * 10f));
            }

            bool shouldSprint = isMyTurnToCut || FlatDistance(myPos, brain.CutTarget) > 7.5f;
            Vector3 lookTarget = (brain.CutIsDeep && FlatDistance(myPos, brain.CutTarget) > 5f) ? brain.CutTarget : discPos;
            MoveBot(bot, brain.CutTarget, lookAt: lookTarget, sprint: shouldSprint, arriveDist: 1.4f);
            AimHandNeutral(bot, discPos + Vector3.up * 1.25f);
        }

        // =====================================================================
        // DEFENSE: SINGLE LEGAL MARKER + MAN-TO-MAN (ZERO DOUBLE-TEAM!)
        // =====================================================================
        private static void RunDefense(
            Player bot,
            BotBrain brain,
            Vector3 discPos,
            Player holder,
            Player designatedMarker,
            List<Player> allPlayers)
        {
            PlayerTeam myTeam = UltimateRulesManager.GetTeam(bot);
            Vector3 myPos = bot.PlayerBody.transform.position;

            if (holder != null && designatedMarker == bot && holder.PlayerBody != null)
            {
                Vector3 holderPos = holder.PlayerBody.transform.position;
                float opponentAttackZ = AttackDirectionZ(UltimateRulesManager.GetTeam(holder));

                Vector3 guardDir = new Vector3(0f, 0f, opponentAttackZ);
                Vector3 forceSide = Vector3.right * (holderPos.x >= 0f ? -0.35f : 0.35f);
                Vector3 markOffset = (guardDir + forceSide).normalized * 2.15f;
                Vector3 markSpot = ClampInsideField(holderPos + markOffset);

                bool far = FlatDistance(myPos, markSpot) > 2.8f;
                MoveBot(bot, markSpot, lookAt: holderPos, sprint: far, arriveDist: 0.35f);

                Vector3 contestPt = holder.Stick != null
                    ? UltimateRulesManager.GetHandWorldPosition(holder.Stick)
                    : (holderPos + Vector3.up * 1.2f);
                AimHandAtWorldPoint(bot, contestPt);
                return;
            }

            Player assignment = ResolveDefenseAssignment(bot, brain, holder, allPlayers);
            if (assignment != null && assignment.PlayerBody != null)
            {
                Vector3 oppPos = assignment.PlayerBody.transform.position;
                Vector3 oppVel = assignment.PlayerBody.Rigidbody != null ? assignment.PlayerBody.Rigidbody.linearVelocity : Vector3.zero;
                oppVel.y = 0f;

                float oppAttackZ = AttackDirectionZ(UltimateRulesManager.GetTeam(assignment));
                Vector3 toDisc = discPos - oppPos;
                toDisc.y = 0f;
                Vector3 cushionDir = toDisc.sqrMagnitude > 0.1f
                    ? (toDisc.normalized * 0.55f + new Vector3(0f, 0f, oppAttackZ * 0.45f)).normalized
                    : new Vector3(0f, 0f, oppAttackZ);

                Vector3 guardSpot = oppPos + oppVel * 0.15f + cushionDir * 2.25f;

                if (holder != null && holder.PlayerBody != null)
                {
                    Vector3 holderPos = holder.PlayerBody.transform.position;
                    float safeRadius = UltimateRulesManager.DoubleTeamRadius + 1.15f;
                    Vector3 fromHolder = guardSpot - holderPos;
                    fromHolder.y = 0f;
                    if (fromHolder.magnitude < safeRadius && FlatDistance(oppPos, holderPos) > 2.8f)
                    {
                        Vector3 pushDir = fromHolder.sqrMagnitude > 0.01f ? fromHolder.normalized : new Vector3(0f, 0f, oppAttackZ);
                        guardSpot = holderPos + pushDir * safeRadius;
                    }
                }

                guardSpot = ClampInsideField(guardSpot);
                bool sprint = FlatDistance(myPos, guardSpot) > 3.2f || oppVel.magnitude > 4.5f;
                MoveBot(bot, guardSpot, lookAt: (FlatDistance(myPos, guardSpot) > 4.5f ? guardSpot : discPos), sprint: sprint, arriveDist: 0.7f);
                AimHandNeutral(bot, discPos + Vector3.up * 1.25f);
                return;
            }

            float defendZ = (myTeam == PlayerTeam.Blue) ? 16f : -16f;
            Vector3 zoneSpot = ClampInsideField(new Vector3((brain.SlotIndex - 2) * 5f, 0f, defendZ));
            MoveBot(bot, zoneSpot, lookAt: discPos, sprint: false, arriveDist: 2.0f);
            AimHandNeutral(bot, discPos + Vector3.up * 1.25f);
        }

        private static Player ResolveDefenseAssignment(Player bot, BotBrain brain, Player holder, List<Player> allPlayers)
        {
            PlayerTeam myTeam = UltimateRulesManager.GetTeam(bot);
            Player existing = brain.GuardTargetId != ulong.MaxValue ? PlayerRegistry.GetPlayerByClientId(brain.GuardTargetId) : null;

            bool existingValid = existing != null
                                 && existing != holder
                                 && existing.IsCharacterSpawned
                                 && existing.PlayerBody != null
                                 && UltimateRulesManager.AreOpponents(bot, existing);

            if (existingValid && Time.time < brain.NextMatchupThink)
                return existing;

            brain.NextMatchupThink = Time.time + 0.9f;

            var opponents = new List<Player>();
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == holder || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (!UltimateRulesManager.AreOpponents(bot, p)) continue;
                opponents.Add(p);
            }

            if (opponents.Count == 0)
            {
                brain.GuardTargetId = ulong.MaxValue;
                return null;
            }

            var alreadyClaimed = new HashSet<ulong>();
            foreach (var kvp in _brains)
            {
                if (kvp.Key == bot.OwnerClientId) continue;
                Player otherBot = PlayerRegistry.GetPlayerByClientId(kvp.Key);
                if (otherBot != null && UltimateRulesManager.GetTeam(otherBot) == myTeam && kvp.Value.GuardTargetId != ulong.MaxValue)
                {
                    alreadyClaimed.Add(kvp.Value.GuardTargetId);
                }
            }

            Vector3 myPos = bot.PlayerBody.transform.position;
            Player best = null;
            float bestMetric = float.MaxValue;

            for (int i = 0; i < opponents.Count; i++)
            {
                Player opp = opponents[i];
                float d = FlatDistance(myPos, opp.PlayerBody.transform.position);
                if (alreadyClaimed.Contains(opp.OwnerClientId)) d += 25f;
                if (opp == existing) d -= 3.0f;
                if (d < bestMetric)
                {
                    bestMetric = d;
                    best = opp;
                }
            }

            brain.GuardTargetId = best != null ? best.OwnerClientId : ulong.MaxValue;
            return best;
        }

        // =====================================================================
        // AIRBORNE DISC PLAY (CATCHES, INTERCEPTIONS, LAYOUTS & SKY JUMPS)
        // =====================================================================
        private static void TickAirbornePlay(Player bot, BotBrain brain, Puck disc, List<Player> allPlayers, bool isOffense)
        {
            Vector3 targetPt = _matchHasIntercept ? _matchInterceptPos : disc.transform.position;
            Vector3 myPos = bot.PlayerBody.transform.position;
            float distToTarget = FlatDistance(myPos, targetPt);

            if (UltimateRulesManager.IsCurrentThrowPull &&
                !UltimateRulesManager.WasTippedInFlight &&
                UltimateRulesManager.GetTeam(bot) == UltimateRulesManager.PullingTeam)
            {
                Vector3 coverSpot = ClampInsideField(new Vector3(
                    Mathf.Lerp(myPos.x, targetPt.x, 0.35f),
                    0f,
                    Mathf.Lerp(myPos.z, targetPt.z, 0.75f)));
                MoveBot(bot, coverSpot, lookAt: targetPt, sprint: true, arriveDist: 2.0f);
                AimHandNeutral(bot, disc.transform.position);
                return;
            }

            int closerTeammates = 0;
            PlayerTeam myTeam = UltimateRulesManager.GetTeam(bot);
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == bot || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (UltimateRulesManager.GetTeam(p) != myTeam) continue;
                if (p == UltimateRulesManager.LastThrower && !UltimateRulesManager.WasTippedInFlight) continue;

                if (FlatDistance(p.PlayerBody.transform.position, targetPt) < distToTarget - 0.5f)
                    closerTeammates++;
            }

            if (closerTeammates < 2 && distToTarget < 32f)
            {
                ChaseAirborneDisc(bot, brain, disc, targetPt, allowDive: true);
            }
            else if (isOffense)
            {
                RunOffenseWithoutDisc(bot, brain, targetPt, null, allPlayers);
            }
            else
            {
                RunDefense(bot, brain, targetPt, null, null, allPlayers);
            }
        }

        private static void ChaseAirborneDisc(Player bot, BotBrain brain, Puck disc, Vector3 interceptPt, bool allowDive)
        {
            Vector3 myPos = bot.PlayerBody.transform.position;
            Vector3 discPos = disc.transform.position;
            float distToIntercept = FlatDistance(myPos, interceptPt);
            float distToDiscNow = FlatDistance(myPos, discPos);

            Vector3 runTarget = ClampInsideField(interceptPt);
            bool sprint = distToIntercept > 1.8f;
            Vector3 lookTarget = (distToDiscNow < 6.5f) ? discPos : runTarget;

            MoveBot(bot, runTarget, lookAt: lookTarget, sprint: sprint, arriveDist: 0.45f);

            Vector3 handTarget = (distToDiscNow < 5.5f) ? discPos : (interceptPt + Vector3.up * 1.15f);
            AimHandAtWorldPoint(bot, handTarget);

            if (!allowDive) return;

            PlayerBody body = bot.PlayerBody;
            if (body.HasFallen || UltimateDiveMod.IsPlayerDiving(bot) || !body.IsGrounded) return;

            float heightAboveGround = discPos.y - myPos.y;
            if (distToDiscNow < 2.2f && heightAboveGround > 2.05f && heightAboveGround < 3.15f &&
                Time.time - brain.LastSkyJumpAt > 1.8f && body.Stamina >= UltimateDiveMod.SkyJumpStaminaCost)
            {
                brain.LastSkyJumpAt = Time.time;
                UltimateDiveMod.LastCrouchTime[bot.NetworkObjectId] = Time.time;
                UltimateDiveMod.ServerTrySkyJump(bot);
                return;
            }

            Rigidbody discRb = disc.Rigidbody;
            bool descending = discRb != null && discRb.linearVelocity.y < -0.5f;
            if (descending && distToDiscNow >= 1.5f && distToDiscNow <= 3.6f &&
                discPos.y >= 0.35f && discPos.y <= 1.65f &&
                Time.time - brain.LastDiveAt > 2.6f &&
                body.Stamina >= UltimateDiveMod.MinStaminaForDive + 0.05f)
            {
                brain.LastDiveAt = Time.time;
                FacePoint(bot, discPos);
                bot.PlayerInput.MoveInput.ServerValue = new Vector2(0f, 1f);
                UltimateDiveMod.ClientStrafeState[bot.OwnerClientId] = 0;
                UltimateDiveMod.TryStartDiveNow(bot.PlayerInput);
            }
        }

        // =====================================================================
        // GROUND PICKUP & PRE-PULL LINEUP
        // =====================================================================
        private static void RunToGroundPickup(Player bot, BotBrain brain, Vector3 discPos, bool sprintFar)
        {
            PlayerBody body = bot.PlayerBody;
            PlayerInput input = bot.PlayerInput;
            if (body == null || input == null || bot.Stick == null) return;

            Vector3 myPos = body.transform.position;
            Vector3 toDisc = discPos - myPos;
            toDisc.y = 0f;
            float bodyDist = toDisc.magnitude;

            // Phase 1: Sprint/jog over to the disc
            if (bodyDist > 1.85f)
            {
                brain.PickupStartedAt = -1f;
                brain.PickupLoggedStuck = false;
                brain.PickupPitchDeg = 36f;
                brain.PickupYawDeg = 0f;
                MoveBot(bot, discPos, lookAt: discPos, sprint: sprintFar && bodyDist > 3.5f, arriveDist: 0.25f);
                AimHandNeutral(bot, discPos);
                return;
            }

            // Phase 2: Closed-loop hand guidance straight onto discPos
            if (brain.PickupStartedAt < 0f)
            {
                brain.PickupStartedAt = Time.time;
                brain.PickupLoggedStuck = false;
                brain.PickupPitchDeg = 38f;
                brain.PickupYawDeg = 0f;
            }

            float elapsed = Time.time - brain.PickupStartedAt;
            Vector3 handPos = UltimateRulesManager.GetHandWorldPosition(bot.Stick);

            // Steer the BODY to eliminate the exact horizontal gap between the actual hand and the disc
            Vector3 handToDisc = discPos - handPos;
            handToDisc.y = 0f;
            float handHorizErr = handToDisc.magnitude;

            FacePoint(bot, discPos);

            body.Server_Unfreeze();
            if (bot.Stick.Rigidbody != null)
            {
                bot.Stick.Rigidbody.isKinematic = false;
                bot.Stick.Rigidbody.constraints = RigidbodyConstraints.None;
            }

            if (handHorizErr > 0.16f)
            {
                Vector3 stepDir = handToDisc / handHorizErr;
                Vector3 bodyFwd = Vector3.ProjectOnPlane(body.transform.forward, Vector3.up);
                bodyFwd = bodyFwd.sqrMagnitude > 0.001f ? bodyFwd.normalized : Vector3.forward;
                Vector3 bodyRight = Vector3.Cross(Vector3.up, bodyFwd);

                float fwd = Mathf.Clamp(Vector3.Dot(stepDir, bodyFwd) * 1.4f, -0.85f, 0.85f);
                float right = Vector3.Dot(stepDir, bodyRight);

                // Gently scale down speed when very close so we don't overshoot back and forth
                float slowScale = Mathf.Clamp01(handHorizErr / 0.55f);
                input.MoveInput.ServerValue = new Vector2(0f, fwd * Mathf.Lerp(0.35f, 1.0f, slowScale));
                input.SprintInput.ServerValue = false;
                input.StopInput.ServerValue = false;
                UltimateDiveMod.ClientStrafeState[bot.OwnerClientId] = (sbyte)(Mathf.Abs(right) > 0.25f ? Mathf.Sign(right) : 0);
            }
            else
            {
                input.MoveInput.ServerValue = Vector2.zero;
                input.SprintInput.ServerValue = false;
                input.StopInput.ServerValue = true;
                UltimateDiveMod.ClientStrafeState[bot.OwnerClientId] = 0;
            }

            // Closed-loop stick pitch & yaw so handPos.y lands cleanly inside [discPos.y - 0.10, discPos.y + 0.25]
            Vector2 minAngle = input.MinimumStickRaycastOriginAngle;
            Vector2 maxAngle = input.MaximumStickRaycastOriginAngle;

            Vector3 localDisc = body.transform.InverseTransformPoint(discPos);
            Vector3 localHand = body.transform.InverseTransformPoint(handPos);

            float lateralErr = localDisc.x - localHand.x;
            brain.PickupYawDeg = Mathf.Clamp(brain.PickupYawDeg + lateralErr * 140f * Time.fixedDeltaTime, -55f, 55f);

            float targetHandY = discPos.y + 0.08f;
            float heightErr = handPos.y - targetHandY; // > 0 means hand is too high, < 0 means hand is too low

            if (heightErr > 0.06f)
            {
                brain.PickupPitchDeg = Mathf.MoveTowards(brain.PickupPitchDeg, maxAngle.x, 150f * Time.fixedDeltaTime);
            }
            else if (heightErr < -0.14f)
            {
                brain.PickupPitchDeg = Mathf.MoveTowards(brain.PickupPitchDeg, minAngle.x, 150f * Time.fixedDeltaTime);
            }

            // Crouch if the stick is already pitched near max downward angle and the hand is still above the pickup window
            bool needCrouch = heightErr > 0.22f && brain.PickupPitchDeg >= maxAngle.x - 4f;
            input.SlideInput.ServerValue = needCrouch;

            // Sweep slightly if stuck > 1.2s so edge-case angles always cross the pickup sphere
            float sweepPitch = brain.PickupPitchDeg;
            float sweepYaw = brain.PickupYawDeg;
            if (elapsed > 1.2f)
            {
                brain.GroundPickupWigglePhase += Time.fixedDeltaTime * 5.0f;
                sweepPitch = Mathf.Lerp(maxAngle.x * 0.45f, maxAngle.x, 0.5f + 0.5f * Mathf.Sin(brain.GroundPickupWigglePhase));
                sweepYaw += Mathf.Sin(brain.GroundPickupWigglePhase * 1.7f) * 18f;
                input.SlideInput.ServerValue = Mathf.Sin(brain.GroundPickupWigglePhase) > 0f;

                if (!brain.PickupLoggedStuck && elapsed > 2.8f)
                {
                    brain.PickupLoggedStuck = true;
                    UltimateFrisbeePlugin.ModLogger.Info(
                        $"[BotPickupDiag] {bot.Username} bodyDist={bodyDist:F2} handHorizErr={handHorizErr:F2} " +
                        $"handY={handPos.y:F2} discY={discPos.y:F2} pitch={sweepPitch:F1} maxPitch={maxAngle.x:F1}");
                }
            }

            SetStickAngle(bot, new Vector2(sweepPitch, sweepYaw));
        }

        private static void HoldGoalLinePosition(Player bot, BotBrain brain, PlayerTeam team, Vector3 discPos)
        {
            float goalZ = (team == PlayerTeam.Blue)
                ? (UltimateRulesManager.EndzoneZThreshold + 0.6f)
                : -(UltimateRulesManager.EndzoneZThreshold + 0.6f);
            float x = ((brain.SlotIndex % 5) - 2) * 5.2f;
            Vector3 spot = new Vector3(x, 0f, goalZ);
            Vector3 look = new Vector3(x, 0f, team == PlayerTeam.Blue ? -30f : 30f);

            MoveBot(bot, spot, lookAt: look, sprint: false, arriveDist: 0.7f);
            AimHandNeutral(bot, discPos + Vector3.up * 1.1f);
        }

        // =====================================================================
        // AERODYNAMIC FLIGHT SIMULATOR & THROW SOLVER
        // =====================================================================
        private static void UpdateMatchDiscPrediction(Puck disc)
        {
            if (Time.fixedTime == _lastMatchPredictTime) return;
            _lastMatchPredictTime = Time.fixedTime;

            if (!UltimateRulesManager.IsDiscInFlight || UltimateRulesManager.IsDiscTumblingOnGround || disc.Rigidbody == null)
            {
                _matchHasIntercept = false;
                return;
            }

            _matchHasIntercept = PredictDiscIntercept(
                disc,
                UltimateRulesManager.ActiveFlightSpinSign,
                out _matchInterceptPos,
                out _matchInterceptTime);
        }

        private static bool PredictDiscIntercept(Puck disc, float spinSign, out Vector3 interceptPos, out float interceptTime)
        {
            interceptPos = disc.transform.position;
            interceptTime = 0f;

            Rigidbody rb = disc.Rigidbody;
            if (rb == null || rb.isKinematic) return false;

            Vector3 pos = disc.transform.position;
            Vector3 vel = rb.linearVelocity;
            Vector3 discUp = disc.transform.up;
            Vector3 windVel = UltimateWindManager.CurrentWindVelocity * UltimateWindManager.AerodynamicWindScale;
            float gravityMag = Mathf.Abs(Physics.gravity.y);

            const float dt = 0.08f;
            Vector3 lastCatchable = pos;
            bool found = false;

            for (float t = dt; t <= 4.0f; t += dt)
            {
                StepDiscAerodynamics(ref pos, ref vel, discUp, windVel, spinSign, gravityMag, dt);

                if (pos.y <= 2.25f && pos.y >= 0.15f)
                {
                    lastCatchable = pos;
                    if (!found && pos.y <= 1.65f)
                    {
                        interceptPos = pos;
                        interceptTime = t;
                        found = true;
                        break;
                    }
                }

                if (pos.y <= 0.15f)
                {
                    interceptPos = new Vector3(pos.x, 0.25f, pos.z);
                    interceptTime = t;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                interceptPos = lastCatchable;
                interceptTime = 2.0f;
            }
            return true;
        }

        private static BotThrowPlan SolveBotThrow(
            Player bot,
            Vector3 launchPos,
            Vector3 targetPos,
            UltimateThrowType throwType,
            bool isPull,
            bool isWarmup)
        {
            bool isLeft = bot.Handedness == PlayerHandedness.Left;
            float spinSign = (throwType == UltimateThrowType.Backhand)
                ? (isLeft ? -1f : 1f)
                : (isLeft ? 1f : -1f);

            Vector3 windVel = UltimateWindManager.CurrentWindVelocity * UltimateWindManager.AerodynamicWindScale;
            Vector3 toTarget = targetPos - launchPos;
            toTarget.y = 0f;
            float dist = Mathf.Max(2.0f, toTarget.magnitude);
            Vector3 horizDir = toTarget / dist;

            float maxSpeed;
            switch (throwType)
            {
                case UltimateThrowType.Backhand: maxSpeed = 32.0f; break;
                case UltimateThrowType.Forehand: maxSpeed = 29.5f; break;
                case UltimateThrowType.Hammer:   maxSpeed = 27.0f; break;
                default:                         maxSpeed = 21.0f; break;
            }
            if (isPull) maxSpeed *= 1.12f;

            float estFlightTime = Mathf.Clamp(dist / Mathf.Lerp(11f, 23f, Mathf.Clamp01((dist - 5f) / 45f)), 0.35f, 3.6f);

            Vector3 windCompensated = targetPos - windVel * (estFlightTime * 0.28f);
            Vector3 aimVec = windCompensated - launchPos;
            aimVec.y = 0f;
            horizDir = aimVec.sqrMagnitude > 0.01f ? aimVec.normalized : horizDir;

            float speed = 15f;
            float pitchDeg = 8f;
            float rollDeg = 0f;

            if (isPull)
            {
                speed = Mathf.Clamp(22f + dist * 0.22f, 24f, maxSpeed * 0.94f);
                pitchDeg = 16.5f;
                rollDeg = (isLeft ? -1f : 1f) * 7f;

                float gravityMag = Mathf.Abs(Physics.gravity.y);
                for (int iter = 0; iter < 2; iter++)
                {
                    float simDist = SimulateThrowRange(launchPos, horizDir, speed, pitchDeg, spinSign, windVel, gravityMag, targetY: 0.4f);
                    if (simDist > 5.0f)
                    {
                        float ratio = Mathf.Clamp(dist / simDist, 0.72f, 1.25f);
                        speed = Mathf.Clamp(speed * Mathf.Lerp(1f, ratio, 0.75f), 19f, maxSpeed * 0.95f);
                    }
                }
            }
            else if (throwType == UltimateThrowType.Hammer)
            {
                speed = Mathf.Clamp(dist * 0.92f, 14f, maxSpeed * 0.90f);
                pitchDeg = Mathf.Clamp(22f + dist * 0.18f, 22f, 32f);
                rollDeg = (isLeft ? -1f : 1f) * 142f;
            }
            else
            {
                speed = Mathf.Clamp(8.2f + dist * 0.58f, 9.0f, maxSpeed * (isWarmup ? 0.65f : 0.92f));
                pitchDeg = Mathf.Clamp(4.5f + dist * 0.16f, 4.0f, 14.5f);
                rollDeg = 0f;

                float gravityMag = Mathf.Abs(Physics.gravity.y);
                for (int iter = 0; iter < 2; iter++)
                {
                    float simDist = SimulateThrowRange(launchPos, horizDir, speed, pitchDeg, spinSign, windVel, gravityMag, targetY: 1.25f);
                    if (simDist > 1.0f)
                    {
                        float ratio = Mathf.Clamp(dist / simDist, 0.72f, 1.32f);
                        speed = Mathf.Clamp(speed * Mathf.Lerp(1f, ratio, 0.75f), 8.5f, maxSpeed * (isWarmup ? 0.70f : 0.95f));
                    }
                }
            }

            float stall = (!isWarmup && !isPull) ? UltimateRulesManager.StallCount : 0f;
            float spreadDeg = isWarmup ? 1.5f : (isPull ? 3.5f : Mathf.Lerp(2.2f, 5.8f, Mathf.Clamp01(stall / 9f)));
            float yawNoise = UnityEngine.Random.Range(-spreadDeg, spreadDeg);
            horizDir = (Quaternion.Euler(0f, yawNoise, 0f) * horizDir).normalized;

            float wobble = isWarmup ? 0.03f : Mathf.Clamp01(UnityEngine.Random.Range(0.02f, 0.12f) + (stall > 6.5f ? 0.12f : 0f));
            float normPower = Mathf.Clamp01((speed - 7.0f) / Mathf.Max(1f, maxSpeed - 7.0f));

            return new BotThrowPlan
            {
                Valid = true,
                LaunchHorizDir = horizDir,
                LaunchSpeed = speed,
                LaunchPitchDeg = pitchDeg,
                InitialRollDeg = rollDeg,
                NormalizedPower = normPower,
                Wobble = wobble,
                ThrowType = throwType,
                SpinSign = spinSign
            };
        }

        private static float SimulateThrowRange(
            Vector3 startPos,
            Vector3 horizDir,
            float speed,
            float pitchDeg,
            float spinSign,
            Vector3 windVel,
            float gravityMag,
            float targetY)
        {
            Quaternion aimRot = Quaternion.LookRotation(horizDir, Vector3.up);
            Vector3 launchDir = (aimRot * Quaternion.Euler(-pitchDeg, 0f, 0f)) * Vector3.forward;
            float discPitch = Mathf.Clamp(pitchDeg * 0.45f + 2.0f, -4f, 16f);
            Vector3 discUp = (aimRot * Quaternion.Euler(-discPitch, 0f, 0f)) * Vector3.up;

            Vector3 pos = startPos;
            Vector3 vel = launchDir * speed;
            const float dt = 0.08f;

            for (float t = dt; t <= 4.0f; t += dt)
            {
                StepDiscAerodynamics(ref pos, ref vel, discUp, windVel, spinSign, gravityMag, dt);
                if (t > 0.20f && vel.y <= 0f && pos.y <= targetY)
                    return FlatDistance(startPos, pos);
                if (pos.y <= 0.15f)
                    return FlatDistance(startPos, pos);
            }
            return FlatDistance(startPos, pos);
        }

        private static void StepDiscAerodynamics(
            ref Vector3 pos,
            ref Vector3 vel,
            Vector3 discUp,
            Vector3 windVel,
            float spinSign,
            float gravityMag,
            float dt)
        {
            Vector3 airVel = vel - windVel;
            Vector3 horizAir = new Vector3(airVel.x, 0f, airVel.z);
            float horizAirSpeed = horizAir.magnitude;
            float totalAirSpeed = airVel.magnitude;

            Vector3 accel = Vector3.down * gravityMag;

            if (totalAirSpeed > 0.35f)
            {
                Vector3 airDir = airVel / totalAirSpeed;
                bool inverted = discUp.y < -0.1f;
                Vector3 effUp = inverted ? -discUp : discUp;

                float sinAlpha = -Vector3.Dot(airDir, effUp);
                float aoaDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(sinAlpha, -1f, 1f)) * Mathf.Rad2Deg, -12f, 24f);
                float baseGlide = inverted ? 0.62f : 0.84f;
                float speedLift = Mathf.Clamp01(horizAirSpeed / 8.0f);
                float horizGroundSpeed = new Vector2(vel.x, vel.z).magnitude;
                float headwindBonus = Mathf.Clamp((horizAirSpeed - horizGroundSpeed) * 0.035f, -0.12f, 0.18f);

                float lift = gravityMag * Mathf.Clamp((baseGlide + aoaDeg * 0.019f + headwindBonus) * speedLift, 0.10f, 1.16f);
                if (vel.y > 0.5f) lift *= Mathf.Clamp01(1f - vel.y / 13.5f);

                float drag = 0.155f + Mathf.Max(0f, aoaDeg) * 0.009f;
                Vector3 dragAccel = -airVel * drag;
                Vector3 windBelly = effUp * (Vector3.Dot(windVel, effUp) * 0.32f);

                Vector3 horizDir = horizAirSpeed > 0.2f ? (horizAir / horizAirSpeed) : Vector3.forward;
                Vector3 rightHoriz = Vector3.Cross(Vector3.up, horizDir);
                Vector3 curve = rightHoriz * (Vector3.Dot(effUp, rightHoriz) * horizAirSpeed * 0.48f);

                if (horizAirSpeed > 0.5f && horizAirSpeed < 8.5f)
                {
                    curve += (-rightHoriz * spinSign) * (Mathf.Clamp01((8.5f - horizAirSpeed) / 8.5f) * 1.45f);
                }

                accel += Vector3.up * lift + dragAccel + windBelly + curve;
            }

            vel += accel * dt;
            pos += vel * dt;
        }

        // =====================================================================
        // LOCOMOTION & HAND CONTROL PRIMITIVES
        // =====================================================================
        private static void MoveBot(Player bot, Vector3 targetPos, Vector3 lookAt, bool sprint, float arriveDist)
        {
            PlayerBody body = bot.PlayerBody;
            PlayerInput input = bot.PlayerInput;
            if (body == null || input == null || body.Rigidbody == null || body.Rigidbody.isKinematic) return;

            body.Server_Unfreeze();
            if (bot.Stick != null && bot.Stick.Rigidbody != null)
            {
                bot.Stick.Rigidbody.isKinematic = false;
                bot.Stick.Rigidbody.constraints = RigidbodyConstraints.None;
            }

            Vector3 myPos = body.transform.position;
            Vector3 toTarget = targetPos - myPos;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;

            Vector3 faceSpot = (sprint && dist > 3.5f) ? targetPos : lookAt;
            FacePoint(bot, faceSpot);

            if (dist <= arriveDist)
            {
                ClearMovementInputs(bot, stop: true);
                return;
            }

            Vector3 moveDir = toTarget / dist;
            Vector3 bodyFwd = Vector3.ProjectOnPlane(body.transform.forward, Vector3.up);
            bodyFwd = bodyFwd.sqrMagnitude > 0.001f ? bodyFwd.normalized : Vector3.forward;
            Vector3 bodyRight = Vector3.Cross(Vector3.up, bodyFwd);

            float fwdComp = Vector3.Dot(moveDir, bodyFwd);
            float rightComp = Vector3.Dot(moveDir, bodyRight);

            float fwdInput = Mathf.Abs(fwdComp) > 0.12f ? Mathf.Clamp(fwdComp * 1.35f, -1f, 1f) : 0f;
            sbyte strafeInput = (sbyte)(Mathf.Abs(rightComp) > 0.30f ? Mathf.Sign(rightComp) : 0);

            bool shouldSprint = sprint
                                && fwdInput > 0.55f
                                && dist > 2.2f
                                && body.Stamina > (body.IsSprinting ? 0.06f : 0.22f);

            input.MoveInput.ServerValue = new Vector2(0f, fwdInput);
            input.SprintInput.ServerValue = shouldSprint;
            input.StopInput.ServerValue = false;
            input.SlideInput.ServerValue = false;
            input.TrackInput.ServerValue = false;
            input.LookInput.ServerValue = false;
            UltimateDiveMod.ClientStrafeState[bot.OwnerClientId] = strafeInput;
        }

        private static void FacePoint(Player bot, Vector3 worldTarget)
        {
            if (bot?.PlayerBody == null) return;
            Vector3 delta = worldTarget - bot.PlayerBody.transform.position;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.001f) return;

            float yaw = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            UltimateDiveMod.ClientDesiredYawActive[bot.OwnerClientId] = true;
            UltimateDiveMod.ClientDesiredYaw[bot.OwnerClientId] = yaw;
            UltimateDiveMod.ClientTurnState[bot.OwnerClientId] = 0;
        }

        private static void AimHandAtWorldPoint(Player bot, Vector3 worldPoint)
        {
            if (bot?.PlayerBody == null || bot.PlayerInput == null) return;

            Vector3 local = bot.PlayerBody.transform.InverseTransformPoint(worldPoint);
            float horiz = Mathf.Max(0.25f, new Vector2(local.x, local.z).magnitude);
            float yawDeg = Mathf.Atan2(local.x, Mathf.Max(0.05f, local.z)) * Mathf.Rad2Deg;

            float pitchDeg = Mathf.Lerp(46f, -26f, Mathf.Clamp01((local.y - 0.10f) / 2.25f));
            if (horiz > 1.5f && local.y > 1.0f) pitchDeg = Mathf.Clamp(pitchDeg, -20f, 22f);

            SetStickAngle(bot, new Vector2(pitchDeg, Mathf.Clamp(yawDeg, -70f, 70f)));
        }

        private static void AimHandNeutral(Player bot, Vector3 worldLookPoint)
        {
            if (bot?.PlayerBody == null || bot.PlayerInput == null) return;
            Vector3 local = bot.PlayerBody.transform.InverseTransformPoint(worldLookPoint);
            float yawDeg = Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(0.1f, local.z)) * Mathf.Rad2Deg, -22f, 22f);
            SetStickAngle(bot, new Vector2(18f, yawDeg));
        }

        private static void AimHandForThrowSide(Player bot, UltimateThrowType throwType, float windupPhase01)
        {
            bool isLeft = bot.Handedness == PlayerHandedness.Left;
            float domSign = isLeft ? -1f : 1f;

            float pitch;
            float yaw;
            switch (throwType)
            {
                case UltimateThrowType.Forehand:
                    pitch = Mathf.Lerp(16f, 22f, windupPhase01);
                    yaw = domSign * Mathf.Lerp(28f, 62f, windupPhase01);
                    break;
                case UltimateThrowType.Hammer:
                    pitch = Mathf.Lerp(-14f, -26f, windupPhase01);
                    yaw = domSign * Mathf.Lerp(18f, 38f, windupPhase01);
                    break;
                default:
                    pitch = Mathf.Lerp(16f, 20f, windupPhase01);
                    yaw = -domSign * Mathf.Lerp(25f, 68f, windupPhase01);
                    break;
            }

            SetStickAngle(bot, new Vector2(pitch, yaw));
        }

        private static void SetStickAngle(Player bot, Vector2 angle)
        {
            PlayerInput input = bot?.PlayerInput;
            if (input == null) return;

            Vector2 min = input.MinimumStickRaycastOriginAngle;
            Vector2 max = input.MaximumStickRaycastOriginAngle;
            Vector2 clamped = new Vector2(
                Mathf.Clamp(angle.x, min.x, max.x),
                Mathf.Clamp(angle.y, min.y, max.y));

            input.StickRaycastOriginAngleInput.ServerValue = clamped;
            input.BladeAngleInput.ServerValue = 0;
            input.ExtendLeftInput.ServerValue = false;
            input.ExtendRightInput.ServerValue = false;
        }

        private static void ClearMovementInputs(Player bot, bool stop)
        {
            if (bot?.PlayerInput == null) return;
            var input = bot.PlayerInput;
            input.MoveInput.ServerValue = Vector2.zero;
            input.SprintInput.ServerValue = false;
            input.StopInput.ServerValue = stop;
            input.SlideInput.ServerValue = false;
            input.LateralLeftInput.ServerValue = false;
            input.LateralRightInput.ServerValue = false;
            input.TrackInput.ServerValue = false;
            input.LookInput.ServerValue = false;
            UltimateDiveMod.ClientStrafeState[bot.OwnerClientId] = 0;
        }

        private static void IdleBot(Player bot)
        {
            if (bot == null) return;
            ClearMovementInputs(bot, stop: true);
            UltimateDiveMod.ClientThrowClutchHeld[bot.OwnerClientId] = false;
            UltimateDiveMod.ClientDesiredYawActive[bot.OwnerClientId] = false;
            UltimateDiveMod.ClientTurnState[bot.OwnerClientId] = 0;
        }

        private static void ResetThrowBrain(Player bot, BotBrain brain)
        {
            if (brain.ThrowPhase != ThrowPhase.Scanning)
            {
                brain.ThrowPhase = ThrowPhase.Scanning;
                brain.ThrowTargetId = ulong.MaxValue;
                _pendingThrowOverrides.Remove(bot.OwnerClientId);
            }
            UltimateDiveMod.ClientThrowClutchHeld[bot.OwnerClientId] = false;
        }

        // =====================================================================
        // HELPER QUERIES
        // =====================================================================
        private static bool IsControllableBot(Player bot)
        {
            return bot != null
                   && bot.IsSpawned
                   && bot.IsCharacterSpawned
                   && bot.PlayerBody != null
                   && bot.PlayerInput != null
                   && bot.Stick != null
                   && !bot.IsReplay;
        }

        private static BotBrain GetBrain(Player bot, List<Player> teamRoster)
        {
            ulong id = bot.OwnerClientId;
            if (!_brains.TryGetValue(id, out BotBrain brain))
            {
                brain = new BotBrain
                {
                    ClientId = id,
                    WarmupHoldPause = UnityEngine.Random.Range(1.4f, 2.3f)
                };
                _brains[id] = brain;
            }

            if (teamRoster != null)
            {
                int idx = teamRoster.IndexOf(bot);
                if (idx >= 0)
                {
                    brain.SlotIndex = idx;
                    brain.IsHandler = idx < 2;
                }
            }
            else if (brain.SlotIndex == 0)
            {
                brain.SlotIndex = (int)(id % 10UL);
            }

            return brain;
        }

        private static List<Player> GetTeamRoster(List<Player> allPlayers, PlayerTeam team)
        {
            var list = new List<Player>();
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p != null && p.IsCharacterSpawned && UltimateRulesManager.GetTeam(p) == team)
                    list.Add(p);
            }
            list.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));
            return list;
        }

        private static Player FindClosestPlayerOnTeam(List<Player> allPlayers, PlayerTeam team, Vector3 point, bool preferRealIfClose)
        {
            Player best = null;
            float bestDist = float.MaxValue;
            Player bestHuman = null;
            float bestHumanDist = float.MaxValue;
            bool humanMovingToDisc = false;

            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (team != PlayerTeam.None && UltimateRulesManager.GetTeam(p) != team) continue;

                Vector3 pos = p.PlayerBody.transform.position;
                float d = FlatDistance(pos, point);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }

                if (preferRealIfClose && UltimateBotIdentity.IsRealPlayer(p) && d < bestHumanDist)
                {
                    bestHumanDist = d;
                    bestHuman = p;

                    Vector3 vel = p.PlayerBody.Rigidbody != null ? p.PlayerBody.Rigidbody.linearVelocity : Vector3.zero;
                    vel.y = 0f;
                    Vector3 toPt = point - pos;
                    toPt.y = 0f;
                    humanMovingToDisc = toPt.sqrMagnitude > 0.01f && Vector3.Dot(vel, toPt.normalized) > 1.0f;
                }
            }

            // If disc has been sitting untouched > 3.5s, always let a bot grab it to avoid Delay of Game
            bool urgentPickup = UltimateRulesManager.DiscStationaryStartTime > 0f &&
                                (Time.time - UltimateRulesManager.DiscStationaryStartTime) > 3.5f;

            if (!urgentPickup && preferRealIfClose && bestHuman != null &&
                (bestHumanDist <= 3.2f || (bestHumanDist <= 7.5f && humanMovingToDisc)))
            {
                return bestHuman;
            }

            return best;
        }

        private static Player FindDesignatedMarker(Player holder, List<Player> allPlayers)
        {
            Vector3 holderPos = holder.PlayerBody.transform.position;

            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (!UltimateRulesManager.AreOpponents(holder, p)) continue;
                if (UltimateBotIdentity.IsRealPlayer(p) &&
                    FlatDistance(p.PlayerBody.transform.position, holderPos) <= UltimateRulesManager.MarkerRadius + 2.0f)
                {
                    return p;
                }
            }

            Player best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (!UltimateRulesManager.AreOpponents(holder, p)) continue;

                float d = FlatDistance(p.PlayerBody.transform.position, holderPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best;
        }

        private static Puck FindWarmupDiscHeldBy(Player bot, List<Puck> freeDiscs)
        {
            for (int i = 0; i < freeDiscs.Count; i++)
            {
                var ds = UltimateRulesManager.GetDiscState(freeDiscs[i]);
                if (ds.Holder == bot) return freeDiscs[i];
            }
            return null;
        }

        private static bool IsHumanCloserToPoint(List<Player> allPlayers, Vector3 pt, float maxDist, Player excludePlayer = null)
        {
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == excludePlayer || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (!UltimateBotIdentity.IsRealPlayer(p)) continue;
                if (FlatDistance(p.PlayerBody.transform.position, pt) <= maxDist) return true;
            }
            return false;
        }

        private static float DistanceToNearestOpponent(Vector3 point, PlayerTeam myTeam, List<Player> allPlayers)
        {
            float best = 99f;
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                PlayerTeam t = UltimateRulesManager.GetTeam(p);
                if (t == myTeam || (t != PlayerTeam.Blue && t != PlayerTeam.Red)) continue;

                float d = FlatDistance(p.PlayerBody.transform.position, point);
                if (d < best) best = d;
            }
            return best;
        }

        private static float MeasureLaneClearance(
            Vector3 from,
            Vector3 to,
            Player thrower,
            Player receiver,
            List<Player> allPlayers)
        {
            Vector2 a = new Vector2(from.x, from.z);
            Vector2 b = new Vector2(to.x, to.z);
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.01f) return 0f;

            float minClearance = 99f;
            for (int i = 0; i < allPlayers.Count; i++)
            {
                Player p = allPlayers[i];
                if (p == null || p == thrower || p == receiver || !p.IsCharacterSpawned || p.PlayerBody == null) continue;
                if (!UltimateRulesManager.AreOpponents(thrower, p)) continue;

                Vector3 pos = p.PlayerBody.transform.position;
                Vector2 pt = new Vector2(pos.x, pos.z);
                float t = Vector2.Dot(pt - a, ab) / lenSq;
                if (t < 0.14f || t > 0.98f) continue;

                Vector2 closest = a + ab * t;
                float dist = Vector2.Distance(pt, closest);
                if (dist < minClearance) minClearance = dist;
            }
            return minClearance;
        }

        private static float AttackDirectionZ(PlayerTeam team) => (team == PlayerTeam.Blue) ? -1f : 1f;

        private static Vector3 ClampInsideField(Vector3 p)
        {
            float maxX = UltimateRulesManager.FieldHalfWidth - 1.0f;
            float maxZ = UltimateRulesManager.FieldHalfLength - 1.2f;
            return new Vector3(Mathf.Clamp(p.x, -maxX, maxX), p.y, Mathf.Clamp(p.z, -maxZ, maxZ));
        }

        private static Vector3 ClampInsideStadium(Vector3 p)
        {
            return new Vector3(Mathf.Clamp(p.x, -16.5f, 16.5f), p.y, Mathf.Clamp(p.z, -34f, 34f));
        }

        private static float FlatDistance(Vector3 a, Vector3 b) =>
            new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }
}