using UnityEngine;

namespace AIGameStudio.Gameplay
{
    /// <summary>Applies <see cref="PlatformerMotor"/> to a Rigidbody2D. Ground is checked with a short cast of the collider, so slopes and edges work.</summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
    public sealed class PlatformerBody2D : MonoBehaviour
    {
        [SerializeField] private PlatformerConfig config = new PlatformerConfig();
        [SerializeField] private LayerMask groundLayers = 1;
        [SerializeField, Range(0.3f, 1)] private float minGroundNormalY = 0.6f;

        private readonly RaycastHit2D[] _hits = new RaycastHit2D[8];
        private Rigidbody2D _body;
        private PlatformerMotor _motor;

        public PlatformerConfig Config => config;
        public PlatformerMotor Motor => _motor ??= new PlatformerMotor(config);
        public bool Grounded { get; private set; }
        /// <summary>-1..1, set by the player or by an AI.</summary>
        public float MoveInput { get; set; }

        private void Awake()
        {
            _body = GetComponent<Rigidbody2D>();
            _body.gravityScale = 0;                                        // the motor owns gravity
            _body.freezeRotation = true;
            _body.interpolation = RigidbodyInterpolation2D.Interpolate;
            _body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        }

        private void FixedUpdate()
        {
            Grounded = Touches(Vector2.down);
            Motor.Tick(Time.fixedDeltaTime, MoveInput, Grounded, Motor.VelocityY > 0 && Touches(Vector2.up));
            _body.linearVelocity = new Vector2(Motor.VelocityX, Motor.VelocityY);
        }

        private bool Touches(Vector2 direction)
        {
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(groundLayers);
            int n = _body.Cast(direction, filter, _hits, 0.04f);
            for (int i = 0; i < n; i++) if (Vector2.Dot(_hits[i].normal, -direction) >= minGroundNormalY) return true;
            return false;
        }

        public void Teleport(Vector2 position) { _body.position = position; transform.position = position; _body.linearVelocity = Vector2.zero; Motor.Stop(); }
    }
}
