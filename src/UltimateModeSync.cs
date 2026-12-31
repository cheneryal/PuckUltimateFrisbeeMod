using System;
using Unity.Collections;
using Unity.Netcode;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // KEEPS THE CLIENTS IN THE SAME GAME AS THE SERVER
    // =========================================================================
    //   server -> client   ULTIMATE/Mode    frisbee is on or off. Said to everyone when it changes, and to whoever joins
    //                                       right after the server has told them which level to load, so the arena
    //                                       is a field from the moment they see it
    //   client -> server   ULTIMATE/Ready   "I have switched", or "which is it?" from somebody who hasn't been told
    //
    // The server answers the second with everything that somebody who has just switched can't know yet.
    // =========================================================================
    public static class UltimateModeSync
    {
        private const string ModeMessage = "ULTIMATE/Mode";
        private const string ReadyMessage = "ULTIMATE/Ready";
        private const byte Version = 1;
        private const byte Off = 0, On = 1, Unknown = 2;

        private static CustomMessagingManager _registeredCmm;
        private static NetworkSceneManager _scenes;
        private static bool _told;
        private static bool _asked;

        private static NetworkManager Net => NetworkManager.Singleton;

        public static void Tick()
        {
            NetworkManager nm = Net;
            if (nm == null || !nm.IsListening || nm.CustomMessagingManager == null)
            {
                if (_registeredCmm != null) LeaveSession();
                return;
            }
            if (_registeredCmm != nm.CustomMessagingManager) JoinSession(nm);
            if (!nm.IsServer && nm.IsConnectedClient && !_told && !_asked)
            {
                _asked = true;
                Send(ReadyMessage, NetworkManager.ServerClientId, Unknown);
            }
        }

        private static void JoinSession(NetworkManager nm)
        {
            if (_registeredCmm != null) LeaveSession();
            _registeredCmm = nm.CustomMessagingManager;
            if (nm.IsServer)
            {
                _registeredCmm.RegisterNamedMessageHandler(ReadyMessage, OnReady);
                _scenes = nm.SceneManager;
                if (_scenes != null) _scenes.OnSynchronize += SendMode;
                return;
            }
            _registeredCmm.RegisterNamedMessageHandler(ModeMessage, OnMode);
            // Versions without game modes only ever played frisbee. Their wind gives them away: a server of today says
            // which game it is before it sends any, and then this is the wind manager's message.
            if (!UltimateMode.Active) _registeredCmm.RegisterNamedMessageHandler(UltimateWindManager.WindMessageName, OnWindOfOldServer);
        }

        /// <summary>The session is over, or the mod is being switched off.</summary>
        public static void LeaveSession()
        {
            if (_registeredCmm != null)
            {
                _registeredCmm.UnregisterNamedMessageHandler(ReadyMessage);
                _registeredCmm.UnregisterNamedMessageHandler(ModeMessage);
                if (!UltimateMode.Active) _registeredCmm.UnregisterNamedMessageHandler(UltimateWindManager.WindMessageName);
            }
            if (_scenes != null) _scenes.OnSynchronize -= SendMode;
            _registeredCmm = null;
            _scenes = null;
            _told = false;
            _asked = false;
            UltimateMode.Stop();
            UltimateGameModes.EndSession();
        }

        private static void Send(string message, ulong target, byte what)
        {
            using (var writer = new FastBufferWriter(2, Allocator.Temp))
            {
                writer.WriteValueSafe(Version);
                writer.WriteValueSafe(what);
                _registeredCmm.SendNamedMessage(message, target, writer);
            }
        }

        // ---------------------------------------------------------------------
        // SERVER
        // ---------------------------------------------------------------------
        public static void Announce()
        {
            NetworkManager nm = Net;
            if (nm == null || !nm.IsServer || !nm.IsListening || nm.ShutdownInProgress) return;
            if (_registeredCmm != nm.CustomMessagingManager) JoinSession(nm);
            foreach (ulong client in nm.ConnectedClientsIds) SendMode(client);
        }

        private static void SendMode(ulong client)
        {
            if (client != NetworkManager.ServerClientId) Send(ModeMessage, client, UltimateMode.Active ? On : Off);
        }

        private static void OnReady(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte _);
            reader.ReadValueSafe(out byte what);
            if (what == Unknown)
            {
                SendMode(sender);
                return;
            }
            // Changed again in the meantime: that message is on its way, and will be answered as well
            if ((what == On) != UltimateMode.Active) return;
            SynchronizedObjectManager objects = UnityEngine.Object.FindFirstObjectByType<SynchronizedObjectManager>();
            if (objects != null) objects.Server_ForceSynchronizeClientId(sender);
            if (!UltimateMode.Active) return;
            UltimateNetworkSync.ServerSyncActiveHoldersToClient(sender);
            UltimateAppearanceManager.ServerSendAllAppearancesToClient(sender);
            UltimateWarmupPlayground.RequestResync();
        }

        // ---------------------------------------------------------------------
        // CLIENT
        // ---------------------------------------------------------------------
        // Right here and not in the next frame, because the messages behind this one spawn players and discs.
        private static void OnMode(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte _);
            reader.ReadValueSafe(out byte what);
            _told = true;
            if (what == On) UltimateMode.Start();
            else UltimateMode.Stop();
            Send(ReadyMessage, NetworkManager.ServerClientId, what);
        }

        private static void OnWindOfOldServer(ulong sender, FastBufferReader reader)
        {
            if (_told || UltimateMode.Active) return;
            _told = true;
            UltimateFrisbeePlugin.ModLogger.Info("The server has an older version of the mod, which plays nothing but frisbee.");
            UltimateMode.Start();
        }
    }
}
