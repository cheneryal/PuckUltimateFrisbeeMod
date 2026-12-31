using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    /// <summary>The best rounds on one course, kept in warmup_records.json.</summary>
    [Serializable]
    public sealed class GolfCourseRecord
    {
        public string Course = "";
        public int BestVsPar = 999;
        public float BestSeconds = 0f;
        public string BestHolder = "";
        public float FastestSeconds = 0f;
        public int FastestVsPar = 999;
        public string FastestHolder = "";
    }

    // =========================================================================
    // DISC GOLF ROUNDS IN THE PARK
    // =========================================================================
    // What the park courses need beyond the short course on the field: a lie where the disc comes to rest,
    // penalty strokes, a limit per hole, the way back to the stadium, and records for every course.
    // =========================================================================
    public static partial class UltimateWarmupPlayground
    {
        /// <summary>Sent instead of a course to leave the round.</summary>
        public const byte LeaveGolf = 255;

        /// <summary>After this many strokes on a park hole the disc is picked up and the round goes on.</summary>
        public const int MostStrokes = 10;

        // ---------------------------------------------------------------------
        // RECORDS
        // ---------------------------------------------------------------------
        private static GolfCourseRecord[] NewGolfRecords()
        {
            DiscGolfCourse[] courses = UltimateDiscGolfCourses.All;
            var records = new GolfCourseRecord[courses.Length];
            for (int i = 0; i < records.Length; i++) records[i] = new GolfCourseRecord { Course = courses[i].RecordKey };
            return records;
        }

        private static List<string> SaveCourseRecords()
        {
            var saved = new List<string>();
            for (int c = 0; c < GolfRecords.Length; c++) saved.Add(JsonUtility.ToJson(GolfRecords[c]));
            return saved;
        }

        private static void LoadCourseRecords(List<string> saved)
        {
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++)
            {
                GolfCourseRecord record = string.IsNullOrEmpty(saved[i]) ? null : JsonUtility.FromJson<GolfCourseRecord>(saved[i]);
                if (record == null) continue;
                for (int c = 0; c < GolfRecords.Length; c++)
                    if (GolfRecords[c].Course == record.Course) GolfRecords[c] = record;
            }
        }

        private static void WriteGolfRecords(FastBufferWriter writer)
        {
            writer.WriteValueSafe((byte)GolfRecords.Length);
            for (int i = 0; i < GolfRecords.Length; i++)
            {
                GolfCourseRecord r = GolfRecords[i];
                writer.WriteValueSafe(r.BestVsPar);
                writer.WriteValueSafe(r.BestSeconds);
                writer.WriteValueSafe(r.BestHolder ?? "");
                writer.WriteValueSafe(r.FastestSeconds);
                writer.WriteValueSafe(r.FastestVsPar);
                writer.WriteValueSafe(r.FastestHolder ?? "");
            }
        }

        private static void ReadGolfRecords(FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte count);
            for (int i = 0; i < count; i++)
            {
                GolfCourseRecord r = i < GolfRecords.Length ? GolfRecords[i] : new GolfCourseRecord();
                reader.ReadValueSafe(out r.BestVsPar);
                reader.ReadValueSafe(out r.BestSeconds);
                reader.ReadValueSafe(out r.BestHolder);
                reader.ReadValueSafe(out r.FastestSeconds);
                reader.ReadValueSafe(out r.FastestVsPar);
                reader.ReadValueSafe(out r.FastestHolder);
            }
        }

        private static void WriteScores(FastBufferWriter writer, byte[] scores)
        {
            for (int i = 0; i < 18; i++) writer.WriteValueSafe(scores != null && i < scores.Length ? scores[i] : (byte)0);
        }

        private static void ReadScores(FastBufferReader reader, byte[] scores)
        {
            for (int i = 0; i < 18; i++)
            {
                reader.ReadValueSafe(out byte s);
                scores[i] = s;
            }
        }

        // ---------------------------------------------------------------------
        // WHERE TO
        // ---------------------------------------------------------------------
        public static bool IsOnParkCourse(ulong clientId)
        {
            return clientId != ulong.MaxValue && _serverGolfSessions.TryGetValue(clientId, out var sess) && sess != null && sess.Active && sess.Course.InPark;
        }

        /// <summary>What to play for from here: the next bend of the fairway, or the basket once it is in reach.</summary>
        public static Vector3 NextTarget(DiscGolfHole hole, Vector3 from)
        {
            Vector2[] line = hole.Line;
            if (line == null) return hole.BasketPos;
            var here = new Vector2(from.x, from.z);
            if ((line[line.Length - 1] - here).magnitude < 48f) return hole.BasketPos;
            for (int i = 1; i < line.Length - 1; i++)
            {
                bool passed = (line[i] - here).magnitude < 15f || Vector2.Dot(line[i] - here, line[i] - line[i - 1]) < 0f;
                if (!passed) return new Vector3(line[i].x, UltimateParkTerrain.HeightAt(line[i].x, line[i].y), line[i].y);
            }
            return hole.BasketPos;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ---------------------------------------------------------------------
        // FROM UltimateGolfPhysics
        // ---------------------------------------------------------------------
        private static bool TryGetRound(Puck disc, UltimateRulesManager.DiscFlightState ds, out Player golfer, out PlayerDiscGolfSession sess)
        {
            golfer = ds.LastThrower;
            sess = null;
            return golfer != null && _serverGolfSessions.TryGetValue(golfer.OwnerClientId, out sess) &&
                   sess.Active && sess.NextHoleAdvanceAt < 0f && sess.ActiveCourseDisc == disc;
        }

        public static void OnServerGolfDiscRested(Puck disc, UltimateRulesManager.DiscFlightState ds, Vector3 spot)
        {
            if (!TryGetRound(disc, ds, out Player golfer, out PlayerDiscGolfSession sess)) return;
            ds.WarmupTelemetrySent = true;
            sess.CurrentLiePos = spot;
            if (PickUpAtLimit(golfer, sess)) return;

            float left = FlatDistance(spot, sess.Hole.BasketPos);
            ServerSendTelemetryCard(golfer.OwnerClientId, $"{FlatDistance(ds.ReleaseOrigin, spot):F0}m THROW", $"{Surface(spot)} • {left:F0}m to the basket", "#4a9eff");
            ServerSendDiscGolfState(golfer.OwnerClientId, sess);
            ServerBroadcastAllGolfVisuals();
        }

        public static void OnServerGolfDiscLost(Puck disc, UltimateRulesManager.DiscFlightState ds, Vector3 spot, bool water)
        {
            if (!TryGetRound(disc, ds, out Player golfer, out PlayerDiscGolfSession sess)) return;
            ds.WarmupTelemetrySent = true;
            sess.HoleStrokes++;
            sess.CurrentLiePos = spot;
            if (PickUpAtLimit(golfer, sess)) return;

            float left = FlatDistance(spot, sess.Hole.BasketPos);
            ServerSendTelemetryCard(golfer.OwnerClientId, water ? "IN THE WATER! +1" : "OUT OF BOUNDS! +1", $"Play on from where it went in • {left:F0}m to the basket", water ? "#3498db" : "#e74c3c");
            ServerSendDiscGolfState(golfer.OwnerClientId, sess);
            ServerBroadcastAllGolfVisuals();
        }

        /// <summary>On the field too, the next throw is from where the disc stopped, not from where it first touched down.</summary>
        public static void OnServerWarmupDiscRested(Puck disc, UltimateRulesManager.DiscFlightState ds, Vector3 spot)
        {
            if (!NetworkRoles.IsServer || !TryGetRound(disc, ds, out Player golfer, out PlayerDiscGolfSession sess)) return;
            if (sess.Course.InPark || !sess.HasThrownOnHole) return;
            sess.CurrentLiePos = new Vector3(spot.x, 0.1f, spot.z);
            ServerSendDiscGolfState(golfer.OwnerClientId, sess);
        }

        private static string Surface(Vector3 spot)
        {
            float floor = UltimateParkLayout.FloorAt(spot.x, spot.y, spot.z, out _, out bool deck);
            if (deck) return "On the bridge";
            if (spot.y > floor + 0.2f) return "Up on something";
            switch (ParkGround.ZoneAt(spot.x, spot.z))
            {
                case ParkGround.Sand: return "In the sand";
                case ParkGround.Green: return "On the green";
                case ParkGround.Fairway: return "On the fairway";
                case ParkGround.Forest: return "In the woods";
                case ParkGround.Meadow: return "In the meadow";
                case ParkGround.Rough: return "In the rough";
                default: return "On the path";
            }
        }

        private static bool PickUpAtLimit(Player golfer, PlayerDiscGolfSession sess)
        {
            if (sess.HoleStrokes < MostStrokes) return false;
            sess.HoleStrokes = MostStrokes;
            sess.TotalStrokes += MostStrokes;
            sess.TotalParCompleted += sess.Hole.Par;
            sess.Scores[sess.HoleIndex] = MostStrokes;
            sess.NextHoleAdvanceAt = Time.time + 3f;
            ServerSendTelemetryCard(golfer.OwnerClientId, $"{MostStrokes} STROKES: PICKED UP", $"On to the next hole • Total: {FormatScoreVsPar(sess.TotalStrokes - sess.TotalParCompleted)}", "#e67e22");
            ServerSendDiscGolfState(golfer.OwnerClientId, sess);
            ServerBroadcastAllGolfVisuals();
            return true;
        }

        // ---------------------------------------------------------------------
        // BACK TO THE STADIUM
        // ---------------------------------------------------------------------
        private static void ServerLeaveGolf(Player player, PlayerDiscGolfSession sess)
        {
            Puck disc = sess.ActiveCourseDisc;
            ReleaseSessionDisc(sess);
            sess.Active = false;
            _serverGolfSessions.Remove(player.OwnerClientId);
            if (sess.Course.InPark) ServerBringBackToField(player, disc);
            ServerSendDiscGolfState(player.OwnerClientId, null);
            ServerBroadcastAllGolfVisuals();
        }

        /// <summary>Puts a golfer back on the field with the disc in hand. Without a player only the disc comes back.</summary>
        private static void ServerBringBackToField(Player player, Puck disc)
        {
            bool here = player != null && player.IsCharacterSpawned && player.PlayerBody != null;
            if (here)
            {
                PlayerSpawning_EndzoneGoalLines_Patches.GetGoalLineSpawnForPlayer(player, out Vector3 spot, out Quaternion look);
                player.PlayerBody.Server_Unfreeze();
                UltimateRulesManager.TeleportPlayerBody(player.PlayerBody, spot, look);
            }
            if (disc == null || disc.Rigidbody == null) return;
            if (here && player.Stick != null && !IsDiscHeldByOtherPlayer(disc, player.OwnerClientId, out _))
                Puck_UltimatePhysicsAndCatch_Patch.ServerGiveWarmupDiscToPlayer(disc, player);
            else if (!IsDiscHeldByAnyPlayer(disc, out _))
                Puck_UltimatePhysicsAndCatch_Patch.ServerParkWarmupDisc(disc, new Vector3(
                    UnityEngine.Random.Range(-10f, 10f), UltimateVisualTuning.DiscHalfThickness + 0.01f, UnityEngine.Random.Range(-12f, 12f)));
        }

        /// <summary>The warmup is over: nobody stays behind in the park.</summary>
        private static void ServerBringEveryoneBack()
        {
            foreach (var entry in _serverGolfSessions.ToList())
            {
                if (entry.Value == null || !entry.Value.Active || !entry.Value.Course.InPark) continue;
                Player golfer = PlayerRegistry.GetPlayerByClientId(entry.Key);
                if (golfer != null && golfer.PlayerBody != null)
                {
                    // Most of the time the face-off has already put them on their goal line
                    Vector3 at = golfer.PlayerBody.transform.position;
                    if (UltimateParkTerrain.InStadiumBlock(at.x, at.z)) golfer = null;
                }
                ServerBringBackToField(golfer, entry.Value.ActiveCourseDisc);
            }
        }

        // ---------------------------------------------------------------------
        // SOUNDS AND SIGHTS
        // ---------------------------------------------------------------------
        public static void ServerBroadcastParkEvent(ParkEventKind kind, Vector3 position, Vector3 direction, float strength)
        {
            EnsureNetworkRegistered();
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null) return;

            using (var writer = new FastBufferWriter(40, Allocator.Temp))
            {
                writer.WriteValueSafe(OpServerParkEvent);
                writer.WriteValueSafe((byte)kind);
                writer.WriteValueSafe(position);
                writer.WriteValueSafe(direction);
                writer.WriteValueSafe(strength);
                nm.CustomMessagingManager.SendNamedMessageToAll(WarmupMessageName, writer, kind >= ParkEventKind.Water ? NetworkDelivery.Reliable : NetworkDelivery.Unreliable);
            }
        }
    }
}
