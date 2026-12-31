using System;
using System.Collections.Generic;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // PLAYERS AND DISCS FAR OUTSIDE THE RINK
    // =========================================================================
    // The game sends positions as 16-bit numbers that only reach from -25 to 25 m across and from -50 to 50 m
    // along the rink. Anything farther out sticks to that edge on every client, so nobody could be seen on the
    // disc golf courses around the stadium.
    //
    // Stretching the range would make every position three to nine times coarser, in matches too. Instead, a
    // far position is folded back into the range (the precision stays the same), and the message gets a short
    // tail that says roughly where each far object is. The client unfolds the position with it. Messages
    // without far objects are not touched at all, and the game itself never reads past the end of its own data.
    // =========================================================================
    public static class UltimateFarSync
    {
        private const float HalfRangeX = 25f;
        private const float HalfRangeZ = 50f;
        private const float PeriodX = 50f;
        private const float PeriodZ = 100f;

        // One signed byte per axis: 3 m steps reach 381 m, and half a step is far below half a period.
        private const float CoarseStep = 3f;
        private const uint TailMark = 0x9E46A35Cu;
        private const int TailEndBytes = 5;
        private const int BytesPerObject = 4;

        // Server: true positions of the objects that are out of range right now, by network object id
        private static readonly Dictionary<ushort, Vector2> _farObjects = new Dictionary<ushort, Vector2>();
        private static SynchronizedObjectData[] _lastDeltas;
        private static SynchronizedObjectData[] _lastReliables;
        private static byte[] _sendBuffer = new byte[2048];

        // Client: what the tail of the message being read right now says
        private static readonly Dictionary<ulong, Vector2> _received = new Dictionary<ulong, Vector2>();

        public static int FarObjectCount => _farObjects.Count;

        public static void Reset()
        {
            _farObjects.Clear();
            _received.Clear();
            _lastDeltas = null;
            _lastReliables = null;
        }

        private static bool IsServer
        {
            get
            {
                NetworkManager nm = NetworkManager.Singleton;
                return nm != null && nm.IsServer;
            }
        }

        public static float Fold(float value, float period)
        {
            return value - period * Mathf.Round(value / period);
        }

        public static float Unfold(float folded, float near, float period)
        {
            return folded + period * Mathf.Round((near - folded) / period);
        }

        // -----------------------------------------------------------------
        // SERVER
        // -----------------------------------------------------------------
        private static void NoteAndFold(ushort id, ref Vector3 position)
        {
            if (Mathf.Abs(position.x) <= HalfRangeX && Mathf.Abs(position.z) <= HalfRangeZ)
            {
                if (_farObjects.Count > 0) _farObjects.Remove(id);
                return;
            }

            _farObjects[id] = new Vector2(position.x, position.z);
            position.x = Fold(position.x, PeriodX);
            position.z = Fold(position.z, PeriodZ);
        }

        private static void AppendTail(ref SynchronizedObjectRecords records, SynchronizedObjectData[] sent)
        {
            if (_farObjects.Count == 0 || sent == null || records.Bytes == null) return;

            int count = 0;
            for (int i = 0; i < sent.Length; i++)
            {
                if (_farObjects.ContainsKey(sent[i].NetworkObjectId)) count++;
            }
            if (count == 0) return;
            if (count > 255) count = 255;

            int length = records.Length + count * BytesPerObject + TailEndBytes;
            if (_sendBuffer.Length < length) _sendBuffer = new byte[Mathf.Max(length, _sendBuffer.Length * 2)];
            Buffer.BlockCopy(records.Bytes, 0, _sendBuffer, 0, records.Length);

            int at = records.Length;
            int written = 0;
            for (int i = 0; i < sent.Length && written < count; i++)
            {
                ushort id = sent[i].NetworkObjectId;
                if (!_farObjects.TryGetValue(id, out Vector2 truePos)) continue;
                _sendBuffer[at++] = (byte)id;
                _sendBuffer[at++] = (byte)(id >> 8);
                _sendBuffer[at++] = ToCoarse(truePos.x);
                _sendBuffer[at++] = ToCoarse(truePos.y);
                written++;
            }
            _sendBuffer[at++] = (byte)written;
            _sendBuffer[at++] = unchecked((byte)TailMark);
            _sendBuffer[at++] = unchecked((byte)(TailMark >> 8));
            _sendBuffer[at++] = unchecked((byte)(TailMark >> 16));
            _sendBuffer[at++] = unchecked((byte)(TailMark >> 24));

            records.Bytes = _sendBuffer;
            records.Length = at;
        }

        private static byte ToCoarse(float value)
        {
            return unchecked((byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(value / CoarseStep), -127, 127));
        }

        private static float FromCoarse(byte value)
        {
            return unchecked((sbyte)value) * CoarseStep;
        }

        // -----------------------------------------------------------------
        // CLIENT
        // -----------------------------------------------------------------
        private static void ReadTail(SynchronizedObjectRecords records)
        {
            _received.Clear();
            byte[] b = records.Bytes;
            int end = records.Length;
            if (b == null || end > b.Length || end < 1 + BytesPerObject + TailEndBytes) return;

            uint mark = (uint)(b[end - 4] | (b[end - 3] << 8) | (b[end - 2] << 16) | (b[end - 1] << 24));
            if (mark != TailMark) return;

            int count = b[end - TailEndBytes];
            int at = end - TailEndBytes - count * BytesPerObject;
            if (count == 0 || at < 1) return;

            for (int i = 0; i < count; i++, at += BytesPerObject)
            {
                ulong id = (ulong)(b[at] | (b[at + 1] << 8));
                _received[id] = new Vector2(FromCoarse(b[at + 2]), FromCoarse(b[at + 3]));
            }
        }

        private static void UnfoldReceived(SynchronizedObject obj, ref Vector3 position)
        {
            if (_received.Count == 0 || obj == null) return;
            if (!_received.TryGetValue(obj.NetworkObjectId, out Vector2 near)) return;
            position.x = Unfold(position.x, near.x, PeriodX);
            position.z = Unfold(position.z, near.y, PeriodZ);
        }

        // -----------------------------------------------------------------
        // PATCHES
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SynchronizedObjectData), MethodType.Constructor,
            new Type[] { typeof(ulong), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector3) })]
        public static class Data_Fold_Patch
        {
            [HarmonyPrefix]
            public static void Prefix(ulong networkObjectId, ref Vector3 position)
            {
                NoteAndFold((ushort)networkObjectId, ref position);
            }
        }

        [HarmonyPatch(typeof(SynchronizedObjectSendBuffers))]
        public static class SendBuffers_Remember_Patch
        {
            [HarmonyPatch("TakeDeltas"), HarmonyPostfix]
            public static void TakeDeltasPostfix(SynchronizedObjectData[] __result) => _lastDeltas = __result;

            [HarmonyPatch("TakeReliables"), HarmonyPostfix]
            public static void TakeReliablesPostfix(SynchronizedObjectData[] __result) => _lastReliables = __result;
        }

        [HarmonyPatch(typeof(SynchronizedObjectManager))]
        public static class Manager_Tail_Patch
        {
            [HarmonyPatch("Server_SynchronizeObjectsRpc"), HarmonyPrefix]
            public static void TickPrefix(ref SynchronizedObjectRecords synchronizedObjectRecords)
            {
                if (IsServer) AppendTail(ref synchronizedObjectRecords, _lastDeltas);
                else ReadTail(synchronizedObjectRecords);
            }

            [HarmonyPatch("Server_ReliableSynchronizeObjectsRpc"), HarmonyPrefix]
            public static void ReliablePrefix(ref SynchronizedObjectRecords synchronizedObjectRecords)
            {
                if (IsServer) AppendTail(ref synchronizedObjectRecords, _lastReliables);
                else ReadTail(synchronizedObjectRecords);
            }
        }

        [HarmonyPatch(typeof(SynchronizedObject))]
        public static class Object_Unfold_Patch
        {
            [HarmonyPatch("Client_BufferSynchronizedObjectData"), HarmonyPrefix]
            public static void BufferPrefix(SynchronizedObject __instance, ref Vector3 position) => UnfoldReceived(__instance, ref position);

            [HarmonyPatch("Client_ApplyReliableSynchronizedObjectData"), HarmonyPrefix]
            public static void ApplyPrefix(SynchronizedObject __instance, ref Vector3 position) => UnfoldReceived(__instance, ref position);
        }
    }
}
