using Unity.Netcode;
using UnityEngine;

namespace AIGameStudio.Net
{
    /// <summary>
    /// Server authoritative movement with client prediction. The owner moves at once and sends inputs; the server applies them at a bounded rate and
    /// publishes the result; the owner corrects itself and the other players see the object a little in the past. No physics collisions: a game with
    /// obstacles must give <see cref="Step"/> the same collision rule on both sides.
    /// </summary>
    public class PredictedMover : NetworkBehaviour
    {
        public struct State : INetworkSerializable
        {
            public uint Input;
            public double Time;
            public Vector3 Position;
            public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
            {
                s.SerializeValue(ref Input); s.SerializeValue(ref Time); s.SerializeValue(ref Position);
            }
        }

        [SerializeField] private float speed = 5;
        [SerializeField, Min(0)] private float interpolationDelay = 0.1f;
        [SerializeField, Min(0)] private float historySeconds = 1;

        private const int Repeat = 4;                                        // every message carries the last inputs again, against packet loss
        private readonly NetworkVariable<State> _state = new NetworkVariable<State>();
        private readonly uint[] _ticks = new uint[Repeat];
        private readonly Vector2[] _inputs = new Vector2[Repeat];
        private Predictor<Vector3, Vector2> _predict;
        private InputQueue<Vector2> _queue;
        private SnapshotBuffer<Vector3> _history;
        private Vector2 _move;

        /// <summary>The owner sets this from its input system, length at most 1.</summary>
        public Vector2 Move { get => _move; set => _move = Vector2.ClampMagnitude(value, 1); }
        public Vector3 ServerPosition => _state.Value.Position;
        public int Corrections => _predict?.Corrections ?? 0;

        protected virtual Vector3 Step(Vector3 from, Vector2 input) => from + new Vector3(input.x, 0, input.y) * (speed * Time.fixedDeltaTime);

        public override void OnNetworkSpawn()
        {
            _history = new SnapshotBuffer<Vector3>(Vector3.LerpUnclamped, historySeconds);
            if (IsServer)
            {
                _queue = new InputQueue<Vector2>(1.0 / Time.fixedDeltaTime);
                _state.Value = new State { Position = transform.position, Time = NetworkManager.ServerTime.Time };
            }
            else if (IsOwner) _predict = new Predictor<Vector3, Vector2>(transform.position, Step, (a, b) => (a - b).sqrMagnitude < 0.0001f);
            _state.OnValueChanged += Received;
        }

        public override void OnNetworkDespawn() => _state.OnValueChanged -= Received;

        private void Received(State before, State now)
        {
            if (IsServer) return;
            if (IsOwner) { if (_predict != null && _predict.Confirm(now.Input, now.Position)) transform.position = _predict.State; }
            else _history.Add(now.Time, now.Position);
        }

        private void FixedUpdate()
        {
            if (!IsSpawned) return;
            if (IsServer)
            {
                if (IsOwner) transform.position = Step(transform.position, Move);
                else _queue.Drain(Time.fixedDeltaTime, i => transform.position = Step(transform.position, i));
                double now = NetworkManager.ServerTime.Time;
                _history.Add(now, transform.position);
                _state.Value = new State { Input = _queue.LastApplied, Time = now, Position = transform.position };
            }
            else if (IsOwner && _predict != null)
            {
                uint tick = _predict.Apply(Move);
                transform.position = _predict.State;
                int slot = (int)(tick % Repeat);
                _ticks[slot] = tick; _inputs[slot] = Move;
                SendRpc((uint[])_ticks.Clone(), (Vector2[])_inputs.Clone());
            }
        }

        private void Update()
        {
            if (!IsSpawned || IsServer || IsOwner) return;
            if (_history.TryAt(NetworkManager.ServerTime.Time - interpolationDelay, out var p)) transform.position = p;
        }

        /// <summary>Server only: where this object was at that server time, for hit checks against what the shooter saw.</summary>
        public Vector3 PositionAt(double serverTime, double maxRewind = 0.25)
        {
            double t = SnapshotBuffer<Vector3>.RewindTime(NetworkManager.ServerTime.Time, serverTime, maxRewind);
            return IsServer && _history.TryAt(t, out var p) ? p : transform.position;
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        private void SendRpc(uint[] ticks, Vector2[] inputs, RpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != OwnerClientId || ticks == null || inputs == null || ticks.Length != Repeat || inputs.Length != Repeat) return;
            var order = new[] { 0, 1, 2, 3 };
            System.Array.Sort((uint[])ticks.Clone(), order);
            foreach (int i in order)
                if (ticks[i] != 0 && !float.IsNaN(inputs[i].x) && !float.IsNaN(inputs[i].y)) _queue.Receive(ticks[i], Vector2.ClampMagnitude(inputs[i], 1));
        }
    }
}
