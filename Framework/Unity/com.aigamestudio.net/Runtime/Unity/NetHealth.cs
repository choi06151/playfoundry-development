using System;
using Unity.Netcode;
using UnityEngine;

namespace AIGameStudio.Net
{
    /// <summary>Health that only the server changes. Clients see the value; they cannot send damage through this component.</summary>
    public sealed class NetHealth : NetworkBehaviour
    {
        [SerializeField, Min(1)] private float max = 100;
        private readonly NetworkVariable<float> _current = new NetworkVariable<float>();

        public float Current => _current.Value;
        public float Max => max;
        public bool Dead => IsSpawned && _current.Value <= 0;
        public event Action<float, float> Changed;

        public override void OnNetworkSpawn()
        {
            if (IsServer) _current.Value = max;
            _current.OnValueChanged += Raise;
        }

        public override void OnNetworkDespawn() => _current.OnValueChanged -= Raise;
        private void Raise(float before, float after) => Changed?.Invoke(before, after);

        /// <summary>Server only. Returns true when the damage was applied.</summary>
        public bool Damage(float amount)
        {
            if (!IsSpawned || !IsServer || !(amount > 0) || _current.Value <= 0) return false;
            _current.Value = Mathf.Max(0, _current.Value - amount);
            return true;
        }

        public void Restore() { if (IsSpawned && IsServer) _current.Value = max; }
    }
}
