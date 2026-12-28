using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;

namespace AIGameStudio.Net.PlayTests
{
    /// <summary>
    /// A real host and a real client over UDP on this computer, in one process. Both sides live in the same scene, so objects are told apart by their
    /// NetworkManager.
    /// </summary>
    public class NetPlayTests
    {
        private const ushort Port = 47777;
        private readonly List<GameObject> _made = new List<GameObject>();
        private GameObject _player;

        [SetUp] public void MakePrefab()
        {
            _player = New("PlayerPrefab");
            var no = _player.AddComponent<NetworkObject>();
            // A prefab made in code has no id; the editor would normally give it one.
            typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(no, 4711u);
            _player.AddComponent<PredictedMover>();
            _player.AddComponent<NetHealth>();
            _player.SetActive(false);
        }

        [UnityTearDown] public IEnumerator Clean()
        {
            foreach (var s in UnityEngine.Object.FindObjectsByType<NetSession>(FindObjectsSortMode.None).OrderBy(s => s.Net.IsServer)) s.Stop();
            yield return new WaitForSecondsRealtime(0.3f);
            foreach (var o in UnityEngine.Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)) UnityEngine.Object.Destroy(o.gameObject);
            foreach (var g in _made) if (g != null) UnityEngine.Object.Destroy(g);
            _made.Clear();
            yield return null;
        }

        private GameObject New(string name) { var g = new GameObject(name); _made.Add(g); return g; }

        private NetSession Session(string name)
        {
            var g = New(name);
            var net = g.AddComponent<NetworkManager>();
            var transport = g.AddComponent<UnityTransport>();
            net.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false, ForceSamePrefabs = false };
            net.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = _player });
            net.NetworkConfig.PlayerPrefab = _player;
            return g.AddComponent<NetSession>();
        }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done()) { Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what); yield return null; }
        }

        private static T On<T>(NetSession side, ulong owner) where T : NetworkBehaviour =>
            UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None).FirstOrDefault(x => x.IsSpawned && x.NetworkManager == side.Net && x.OwnerClientId == owner);

        private IEnumerator Connect(NetSession host, NetSession client)
        {
            // An inactive prefab is copied inactive; wake the copies.
            _player.SetActive(true);
            Assert.IsTrue(host.StartHost(Port, "host-secret"), "host");
            Assert.IsTrue(client.StartClient("127.0.0.1", Port, "client-secret"), "client");
            yield return Until(() => client.Net.IsConnectedClient && On<PredictedMover>(client, client.Net.LocalClientId) != null && On<PredictedMover>(host, client.Net.LocalClientId) != null, 10, "connection and player objects");
        }

        [UnityTest] public IEnumerator Client_Moves_AndServerAgrees()
        {
            var host = Session("host"); var client = Session("client");
            yield return Connect(host, client);
            ulong id = client.Net.LocalClientId;
            var mine = On<PredictedMover>(client, id); var onServer = On<PredictedMover>(host, id);
            Vector3 from = mine.transform.position;
            mine.Move = Vector2.right;
            yield return new WaitForSecondsRealtime(1);
            mine.Move = Vector2.zero;
            yield return Until(() => (mine.transform.position - onServer.transform.position).magnitude < 0.05f, 5, "client and server position");
            Assert.Greater(onServer.transform.position.x - from.x, 3.5f, "the server moved the player");
            Assert.Less(onServer.transform.position.x - from.x, 6.5f, "not faster than the speed allows");
        }

        [UnityTest] public IEnumerator Server_OwnsHealth_AndSeatSurvivesReconnect()
        {
            var host = Session("host"); var client = Session("client");
            yield return Connect(host, client);
            ulong id = client.Net.LocalClientId;
            var server = On<NetHealth>(host, id); var seen = On<NetHealth>(client, id);
            Assert.IsFalse(seen.Damage(10), "a client cannot damage");
            Assert.IsTrue(server.Damage(30));
            yield return Until(() => Mathf.Approximately(seen.Current, 70), 3, "health on the client");

            int seat = host.Roster.SeatOf(id).Value;
            client.Stop();
            yield return Until(() => host.Roster.Connected == 1 && !client.Net.ShutdownInProgress, 5, "disconnect");
            Assert.AreEqual(2, host.Roster.Reserved);
            Assert.IsTrue(client.StartClient("127.0.0.1", Port, "client-secret"));
            yield return Until(() => client.Net.IsConnectedClient, 10, "reconnect");
            Assert.AreEqual(seat, host.Roster.SeatOf(client.Net.LocalClientId));
        }

        [UnityTest] public IEnumerator WrongVersion_IsRefused()
        {
            var host = Session("host"); var client = Session("client");
            _player.SetActive(true);
            Assert.IsTrue(host.StartHost(Port, "host-secret"));
            typeof(NetSession).GetField("version", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(client, "old");
            Assert.IsTrue(client.StartClient("127.0.0.1", Port, "client-secret"));
            yield return Until(() => !client.Net.IsListening, 10, "refusal");
            Assert.AreEqual(JoinResult.WrongVersion.ToString(), client.Net.DisconnectReason);
            Assert.AreEqual(1, host.Roster.Reserved);
        }
    }
}
