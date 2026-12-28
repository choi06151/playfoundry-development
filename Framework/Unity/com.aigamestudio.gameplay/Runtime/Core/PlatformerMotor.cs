using System;

namespace AIGameStudio.Gameplay
{
    /// <summary>Remembers a button press for a short time, so a jump pressed just before landing still happens.</summary>
    public struct InputBuffer
    {
        private float _left;
        public void Press(float window) => _left = window;
        public bool Pending => _left > 0;
        public void Tick(float dt) { if (_left > 0) _left -= dt; }
        public bool Consume() { if (_left <= 0) return false; _left = 0; return true; }
        public void Clear() => _left = 0;
    }

    /// <summary>Feel of a side-view character in units a designer can measure: tiles and seconds, not forces.</summary>
    [Serializable]
    public sealed class PlatformerConfig
    {
        public float Speed = 7, Acceleration = 70, Deceleration = 80, AirControl = 0.7f;
        public float JumpHeight = 3, TimeToApex = 0.38f;
        /// <summary>Gravity factor while falling, and after the button is released early.</summary>
        public float FallGravity = 1.6f, CutGravity = 2.6f;
        public float MaxFallSpeed = 20;
        public int AirJumps = 1;
        public float CoyoteTime = 0.1f, JumpBuffer = 0.12f;
        public float DashDistance = 4, DashDuration = 0.16f, DashCooldown = 0.6f;
        public float KnockbackControlLock = 0.18f;

        public float Gravity => 2 * JumpHeight / (TimeToApex * TimeToApex);
        public float JumpSpeed => Gravity * TimeToApex;
    }

    /// <summary>
    /// Velocity rules of a 2D character without engine types, so jump height and dash length are unit tested. The Unity component supplies
    /// ground contact and applies the velocity.
    /// </summary>
    public sealed class PlatformerMotor
    {
        private readonly PlatformerConfig _c;
        private float _coyote, _dashLeft, _dashCooldown, _lock;
        private int _airJumps;
        private bool _jumpHeld, _rising;
        private InputBuffer _jump;

        public float VelocityX { get; private set; }
        public float VelocityY { get; private set; }
        /// <summary>1 = right, -1 = left.</summary>
        public int Facing { get; private set; } = 1;
        public bool Dashing => _dashLeft > 0;
        public float DashCooldownLeft => Math.Max(0, _dashCooldown);
        public bool DashReady => _dashCooldown <= 0 && !Dashing;
        public event Action Jumped, Dashed, Landed;
        private bool _wasGrounded = true;

        public PlatformerMotor(PlatformerConfig config) { _c = config; _airJumps = config.AirJumps; }

        public void PressJump() { _jump.Press(_c.JumpBuffer); _jumpHeld = true; }
        public void ReleaseJump() => _jumpHeld = false;

        public bool TryDash(int direction)
        {
            if (!DashReady || _lock > 0 || _c.DashDuration <= 0) return false;
            if (direction != 0) Facing = Math.Sign(direction);
            _dashLeft = _c.DashDuration;
            _dashCooldown = _c.DashCooldown;
            Dashed?.Invoke();
            return true;
        }

        public void Knockback(float vx, float vy)
        {
            _dashLeft = 0; _lock = _c.KnockbackControlLock; _rising = false;
            VelocityX = vx; VelocityY = vy;
        }

        public void Stop() { VelocityX = VelocityY = 0; _dashLeft = _lock = 0; _jump.Clear(); _rising = false; }

        /// <param name="move">-1..1</param>
        public void Tick(float dt, float move, bool grounded, bool ceiling = false)
        {
            _dashCooldown = Math.Max(0, _dashCooldown - dt);
            _lock = Math.Max(0, _lock - dt);
            _jump.Tick(dt);
            if (grounded && VelocityY <= 0.01f)
            {
                if (!_wasGrounded) Landed?.Invoke();
                _coyote = _c.CoyoteTime;
                _airJumps = _c.AirJumps;
                _wasGrounded = true;
            }
            else { _coyote -= dt; _wasGrounded = false; }

            if (_dashLeft > 0)
            {
                float t = Math.Min(dt, _dashLeft);
                VelocityX = Facing * _c.DashDistance / _c.DashDuration * (t / dt);       // the last step is scaled, so the distance is exact
                VelocityY = 0;
                _dashLeft -= dt;
                if (_dashLeft > 1e-6f) return;
                _dashLeft = 0;
                return;
            }

            if (_lock <= 0)
            {
                move = Math.Max(-1, Math.Min(1, move));
                if (Math.Abs(move) > 0.01f) Facing = Math.Sign(move);
                float target = move * _c.Speed, rate = (Math.Abs(target) > 0.01f ? _c.Acceleration : _c.Deceleration) * (grounded ? 1 : _c.AirControl);
                VelocityX = Toward(VelocityX, target, rate * dt);
            }

            if (_jump.Pending && _lock <= 0 && (_coyote > 0 || _airJumps > 0))
            {
                if (_coyote <= 0) _airJumps--;
                _jump.Consume();
                _coyote = 0;
                VelocityY = _c.JumpSpeed;
                _rising = true;
                Jumped?.Invoke();
                return;
            }

            if (ceiling && VelocityY > 0) VelocityY = 0;
            if (grounded && VelocityY <= 0) { VelocityY = 0; _rising = false; return; }
            if (VelocityY <= 0) _rising = false;
            float g = _c.Gravity * (VelocityY <= 0 ? _c.FallGravity : _rising && !_jumpHeld ? _c.CutGravity : 1);
            VelocityY = Math.Max(-_c.MaxFallSpeed, VelocityY - g * dt);
        }

        private static float Toward(float v, float target, float step) => Math.Abs(target - v) <= step ? target : v + Math.Sign(target - v) * step;
    }
}
