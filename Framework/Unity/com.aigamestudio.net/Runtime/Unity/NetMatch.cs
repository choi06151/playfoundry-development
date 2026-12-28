using System;
using Unity.Netcode;
using UnityEngine;

namespace AIGameStudio.Net
{
    /// <summary>Shows the server's <see cref="MatchFlow"/> to everyone.</summary>
    public sealed class NetMatch : NetworkBehaviour
    {
        [SerializeField] private int minPlayers = 2;
        [SerializeField] private float countdown = 3, length;

        private readonly NetworkVariable<MatchPhase> _phase = new NetworkVariable<MatchPhase>();
        private readonly NetworkVariable<float> _left = new NetworkVariable<float>();
        private MatchFlow _flow;

        public MatchPhase Phase => _phase.Value;
        public float TimeLeft => _left.Value;
        public event Action<MatchPhase> Changed;

        public override void OnNetworkSpawn()
        {
            if (IsServer) _flow = new MatchFlow(minPlayers, countdown, length);
            _phase.OnValueChanged += Raise;
        }

        public override void OnNetworkDespawn() => _phase.OnValueChanged -= Raise;
        private void Raise(MatchPhase before, MatchPhase after) => Changed?.Invoke(after);
        public void Finish() { if (IsServer) _flow?.Finish(); }

        private void Update()
        {
            if (!IsSpawned || !IsServer) return;
            _flow.Tick(Time.deltaTime, NetworkManager.ConnectedClientsIds.Count);
            _phase.Value = _flow.Phase;
            _left.Value = Mathf.Ceil(_flow.TimeLeft);
        }
    }
}
