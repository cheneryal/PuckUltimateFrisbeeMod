using System.Collections.Generic;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // DISCS ON THE PARK COURSES (SERVER)
    // =========================================================================
    // Takes over from the normal disc tick for a golfer's disc in the park, from the throw until it lies
    // still, drops into the basket, or is lost in the water or out of bounds. The contacts themselves are
    // worked out in UltimateGolfFlight, the scores in UltimateWarmupPlayground.
    // =========================================================================
    public static class UltimateGolfPhysics
    {
        // Golf discs glide farther than the ones on the field (0.3), so the holes can be as long as real ones:
        // a full drive carries about 95 m.
        private const float GolfDrag = 0.1f;

        private const float LongestFlight = 15f;
        private const float LongestRoll = 6f;

        private static readonly List<GolfEvent> _events = new List<GolfEvent>(8);

        /// <summary>One physics step. False if this disc is not on a park course, so the normal rules apply.</summary>
        public static bool Tick(Puck disc, UltimateRulesManager.DiscFlightState ds, Rigidbody rb)
        {
            if (!UltimatePark.Exists || !UltimateWarmupPlayground.IsOnParkCourse(ds.DiscGolfOwnerClientId))
            {
                Untrack(ds, rb);
                return false;
            }
            if (rb.isKinematic)
            {
                Untrack(ds, rb);
                return true;
            }

            float now = Time.time, dt = Time.fixedDeltaTime;
            Vector3 pos = disc.transform.position;
            if (!ds.GolfTracked)
            {
                ds.GolfTracked = true;
                ds.GolfFieldDrag = rb.linearDamping;
                rb.linearDamping = GolfDrag;
                ds.GolfFrom = pos;
                ds.GolfTree = -1;
                ds.GolfSlowFor = 0f;
                ds.GolfLuck = (uint)Random.Range(1, int.MaxValue);
                if (rb.maxAngularVelocity < 14f) rb.maxAngularVelocity = 14f;
            }

            var d = new GolfDisc
            {
                From = ds.GolfFrom,
                Pos = pos,
                Vel = rb.linearVelocity,
                Up = disc.transform.up,
                Spin = rb.angularVelocity,
                Wobble = UltimateRulesManager.ActiveFlightWobble,
                Dropping = ds.GolfDropping,
                Tree = ds.GolfTree,
                Luck = ds.GolfLuck
            };
            _events.Clear();
            UltimateGolfFlight.Step(ref d, dt, _events);

            ds.GolfFrom = d.From;
            ds.GolfDropping = d.Dropping;
            ds.GolfTree = d.Tree;
            ds.GolfLuck = d.Luck;
            UltimateRulesManager.ActiveFlightWobble = d.Wobble;
            if ((d.Pos - pos).sqrMagnitude > 1e-10f)
            {
                disc.transform.position = d.Pos;
                rb.position = d.Pos;
            }
            rb.linearVelocity = d.Vel;
            rb.angularVelocity = d.Spin;

            UltimateWarmupPlayground.OnServerWarmupDiscFlightTick(disc, ds, rb);
            if (rb.isKinematic) return true; // in the basket

            bool wet = false;
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i].Kind == GolfContact.Water) wet = true;
                Announce(_events[i]);
            }
            bool inBounds = UltimateGolfFlight.InBounds(d.Pos.x, d.Pos.z);
            if (wet)
            {
                Lost(disc, ds, rb, true);
                return true;
            }
            if (inBounds && UltimateGolfFlight.Playable(d.Pos.x, d.Pos.z, 1f)) ds.GolfDry = d.Pos;

            if (!d.OnGround)
            {
                if (now - UltimateRulesManager.ReleaseTime > LongestFlight || FarOut(d.Pos)) Lost(disc, ds, rb, false);
                return true;
            }
            if (!inBounds)
            {
                Lost(disc, ds, rb, false);
                return true;
            }

            if (!UltimateRulesManager.IsDiscTumblingOnGround)
            {
                UltimateRulesManager.IsDiscInFlight = true;
                UltimateRulesManager.IsDiscTumblingOnGround = true;
                UltimateRulesManager.FirstGroundTouchTime = now;
            }
            ds.GolfSlowFor = d.Vel.magnitude < 0.35f ? ds.GolfSlowFor + dt : 0f;
            bool flat = UltimateGolfFlight.Tilt(d.Up, d.Floor) < 12f;
            if ((ds.GolfSlowFor > 0f && flat) || ds.GolfSlowFor > 0.5f || now - UltimateRulesManager.FirstGroundTouchTime > LongestRoll)
                Rest(disc, ds, rb, ref d);
            return true;
        }

        /// <summary>Back to the way the disc flies on the field.</summary>
        public static void Untrack(UltimateRulesManager.DiscFlightState ds, Rigidbody rb)
        {
            if (!ds.GolfTracked) return;
            ds.GolfTracked = false;
            ds.GolfDropping = false;
            if (rb != null) rb.linearDamping = ds.GolfFieldDrag;
        }

        private static bool FarOut(Vector3 p)
        {
            const float room = 60f;
            return p.x < UltimateParkTerrain.PlayMinX - room || p.x > UltimateParkTerrain.PlayMaxX + room ||
                   p.z < UltimateParkTerrain.PlayMinZ - room || p.z > UltimateParkTerrain.PlayMaxZ + room || p.y < -5f;
        }

        /// <summary>Where the middle of a disc is that lies flat on the ground here.</summary>
        public static Vector3 LyingAt(float x, float y, float z)
        {
            float floor = UltimateParkLayout.FloorAt(x, y, z, out Vector3 normal, out _);
            return new Vector3(x, floor + (UltimateVisualTuning.DiscHalfThickness + 0.01f) / Mathf.Max(0.3f, normal.y), z);
        }

        private static void Rest(Puck disc, UltimateRulesManager.DiscFlightState ds, Rigidbody rb, ref GolfDisc d)
        {
            Vector3 spot = LyingAt(d.Pos.x, d.Pos.y, d.Pos.z);
            // On a stump, a rock or a table
            float under = d.Pos.y - UltimateGolfFlight.Reach(d.Up, Vector3.up);
            if (under > spot.y + 0.10f) spot.y = under + UltimateVisualTuning.DiscHalfThickness + 0.01f;

            Untrack(ds, rb);
            Puck_UltimatePhysicsAndCatch_Patch.FlattenAndFreezeDiscOnGround(disc, rb, spot);
            UltimateWarmupPlayground.OnServerGolfDiscRested(disc, ds, spot);
        }

        /// <summary>Into the water or out of bounds: it comes back to where it was last seen over playable ground.</summary>
        private static void Lost(Puck disc, UltimateRulesManager.DiscFlightState ds, Rigidbody rb, bool water)
        {
            Vector3 spot = LyingAt(ds.GolfDry.x, ds.GolfDry.y, ds.GolfDry.z);
            Untrack(ds, rb);
            Puck_UltimatePhysicsAndCatch_Patch.FlattenAndFreezeDiscOnGround(disc, rb, spot);
            UltimateWarmupPlayground.OnServerGolfDiscLost(disc, ds, spot, water);
        }

        private static void Announce(GolfEvent e)
        {
            if (e.Kind == GolfContact.Ground && e.Speed < 1.2f) return;
            if (e.Speed < 0.8f) return;
            UltimateWarmupPlayground.ServerBroadcastParkEvent((ParkEventKind)(byte)e.Kind, e.Pos, e.Normal, e.Speed);
        }
    }

    /// <summary>Things everyone should see and hear. The first ones are the contacts of a disc, in the same order.</summary>
    public enum ParkEventKind : byte
    {
        Ground = GolfContact.Ground,
        Wood = GolfContact.Wood,
        Stone = GolfContact.Stone,
        Metal = GolfContact.Metal,
        Leaves = GolfContact.Leaves,
        Skip = GolfContact.Skip,
        Water = GolfContact.Water,
        Chains = 20,        // Pos = the middle of the chains, Dir = the way the disc flew
        Gun = 21            // Pos = the muzzle, Dir = the way it points
    }
}
