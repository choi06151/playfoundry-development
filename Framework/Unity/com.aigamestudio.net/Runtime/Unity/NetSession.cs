using System;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace AIGameStudio.Net
{
    /// <summary>
    /// Starts a listen server, a dedicated server or a client, and lets the server decide who gets in (version, free seat, reconnect secret).
    /// The NetworkManager stays the owner of connections; this only answers its approval request.
    /// </summary>
    [RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
    public sealed class NetSession : MonoBehaviour
    {
        [SerializeField] private int maxPlayers = 4;
        [SerializeField] private float reconnectSeconds = 30;
        [SerializeField] private string version = "";

        private NetworkManager _net;
        private UnityTransport _transport;

        public NetworkManager Net => _net != null ? _net : _net = GetComponent<NetworkManager>();
        private UnityTransport Transport => _transport != null ? _transport : _transport = GetComponent<UnityTransport>();
        public string Version => string.IsNullOrEmpty(version) ? Application.version : version;
        public Roster Roster { get; private set; }

        public bool StartHost(ushort port, string secret) { Prepare(secret); Transport.SetConnectionData("127.0.0.1", port, "0.0.0.0"); return Net.StartHost(); }
        public bool StartServer(ushort port) { Prepare(null); Transport.SetConnectionData("127.0.0.1", port, "0.0.0.0"); return Net.StartServer(); }
        /// <param name="secret">Made once by the game and kept on this device; it wins back the same seat after a lost connection.</param>
        public bool StartClient(string address, ushort port, string secret) { Prepare(secret); Transport.SetConnectionData(address, port); return Net.StartClient(); }
        public void Stop() { if (Net.IsListening) Net.Shutdown(); }

        private void Prepare(string secret)
        {
            if (Net.NetworkConfig.NetworkTransport == null) Net.NetworkConfig.NetworkTransport = Transport;
            Roster = new Roster(maxPlayers, Version, reconnectSeconds);
            Net.NetworkConfig.ConnectionApproval = true;
            Net.NetworkConfig.ConnectionData = secret == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(Version + "\n" + secret);
            Net.ConnectionApprovalCallback = Approve;
            Net.OnClientDisconnectCallback -= Left;
            Net.OnClientDisconnectCallback += Left;
        }

        private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            var parts = request.Payload == null || request.Payload.Length > 256 ? Array.Empty<string>() : Encoding.UTF8.GetString(request.Payload).Split('\n');
            var result = parts.Length == 2 ? Roster.Join(request.ClientNetworkId, parts[0], parts[1], Time.realtimeSinceStartupAsDouble, out _) : JoinResult.BadRequest;
            response.Approved = result == JoinResult.Accepted || result == JoinResult.Rejoined;
            response.Reason = response.Approved ? "" : result.ToString();
            response.CreatePlayerObject = response.Approved && Net.NetworkConfig.PlayerPrefab != null;
        }

        private void Left(ulong client) { if (Net.IsServer) Roster?.Left(client, Time.realtimeSinceStartupAsDouble); }
        private void Update() { if (_net != null && _net.IsServer) Roster?.Expire(Time.realtimeSinceStartupAsDouble); }
        private void OnDestroy() { if (_net != null) _net.OnClientDisconnectCallback -= Left; }
    }
}
