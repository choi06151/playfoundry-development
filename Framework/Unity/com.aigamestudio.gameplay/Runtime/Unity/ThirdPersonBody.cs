using System;
using UnityEngine;

namespace AIGameStudio.Gameplay
{
    [Serializable]
    public sealed class ThirdPersonConfig
    {
        public float Speed = 5.5f, SprintSpeed = 8, Acceleration = 40, TurnDegreesPerSecond = 720;
        public float JumpHeight = 1.3f, Gravity = 22;
        public float DashDistance = 4.5f, DashDuration = 0.2f, DashCooldown = 0.8f;
        [Tooltip("Seconds after the last ground contact in which the body still counts as grounded")] public float CoyoteTime = 0.1f;
    }

    /// <summary>
    /// CharacterController movement in world space. Whoever controls it converts input relative to the camera. A CharacterController is used instead of
    /// a Rigidbody because it handles steps and slopes and does not slide; use a Rigidbody only when the character must be pushed by physics.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class ThirdPersonBody : MonoBehaviour
    {
        [SerializeField] private ThirdPersonConfig config = new ThirdPersonConfig();

        private CharacterController _cc;
        private Vector3 _planar, _dashDirection, _push;
        private float _vertical, _dashLeft, _dashCooldown, _air = float.MaxValue;

        public ThirdPersonConfig Config => config;
        /// <summary>World direction on the ground plane, length 0..1.</summary>
        public Vector3 MoveInput { get; set; }
        public bool Sprint { get; set; }
        /// <summary>When set, the body turns here instead of to the movement direction.</summary>
        public Vector3? FaceDirection { get; set; }
        public bool Dashing => _dashLeft > 0;
        public float DashCooldownLeft => _dashCooldown;
        /// <summary>CharacterController.isGrounded drops out in many frames when the frame rate is high, because the body then moves less than its skin. The grace time hides that and forgives a late jump.</summary>
        public bool Grounded => _air <= config.CoyoteTime;
        public float PlanarSpeed => _planar.magnitude;
        public event Action Dashed, Jumped;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _cc.minMoveDistance = 0;                                         // the default drops moves under 1 mm, so above some thousand frames per second the body would stand still
        }

        public bool TryJump()
        {
            if (!Grounded || Dashing) return false;
            _air = float.MaxValue;
            _vertical = Mathf.Sqrt(2 * config.Gravity * config.JumpHeight);
            Jumped?.Invoke();
            return true;
        }

        public bool TryDash(Vector3 direction)
        {
            if (Dashing || _dashCooldown > 0) return false;
            direction.y = 0;
            _dashDirection = direction.sqrMagnitude > 0.01f ? direction.normalized : transform.forward;
            _dashLeft = config.DashDuration;
            _dashCooldown = config.DashCooldown;
            Dashed?.Invoke();
            return true;
        }

        public void Knockback(Vector3 velocity) => _push = velocity;

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            _dashCooldown = Mathf.Max(0, _dashCooldown - dt);
            var move = Vector3.ClampMagnitude(new Vector3(MoveInput.x, 0, MoveInput.z), 1);
            _planar = Vector3.MoveTowards(_planar, move * (Sprint ? config.SprintSpeed : config.Speed), config.Acceleration * dt);
            bool contact = _cc.isGrounded && _vertical < 0;
            float before = contact ? -2 : _vertical;                                                // a small downward speed keeps contact on slopes
            _vertical = contact ? -2 : _vertical - config.Gravity * dt;
            Vector3 v;
            if (_dashLeft > 0)
            {
                v = _dashDirection * (config.DashDistance / config.DashDuration * Mathf.Min(1, _dashLeft / dt));
                _dashLeft -= dt;
                _vertical = before = 0;
            }
            else v = _planar + _push;
            _push = Vector3.MoveTowards(_push, Vector3.zero, 30 * dt);
            _cc.Move((v + Vector3.up * ((before + _vertical) / 2)) * dt);                          // the mean speed gives the same jump height at every frame rate
            _air = _cc.isGrounded && _vertical <= 0 ? 0 : Mathf.Min(_air, 1e6f) + dt;
            var face = _dashLeft > 0 ? _dashDirection : FaceDirection ?? _planar;
            face.y = 0;
            if (face.sqrMagnitude > 0.05f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face), config.TurnDegreesPerSecond * dt);
        }

        public void Teleport(Vector3 position)
        {
            _cc.enabled = false;                                             // an enabled controller overwrites the transform
            transform.position = position;
            _cc.enabled = true;
            _planar = _push = Vector3.zero;
            _vertical = _dashLeft = 0;
            _air = float.MaxValue;
        }
    }
}
