using UnityEngine;

namespace AIGameStudio.Gameplay
{
    public enum CameraMode { SideView2D, TopDown, ThirdPerson }

    /// <summary>One small follow camera with shake. For blends, dolly tracks or several live cameras use Cinemachine instead.</summary>
    public sealed class CameraRig : MonoBehaviour
    {
        [SerializeField] private Transform target;
        [SerializeField] private CameraMode mode = CameraMode.SideView2D;
        [SerializeField] private Vector3 offset = new Vector3(0, 1, -10);
        [SerializeField, Min(0)] private float smoothTime = 0.12f;
        [Header("Side view limits (world units, ignored when min = max)")]
        [SerializeField] private Vector2 boundsMin, boundsMax;
        [Header("Third person")]
        [SerializeField] private float distance = 6, minPitch = -20, maxPitch = 65, sensitivity = 0.12f;
        [SerializeField] private LayerMask obstacles = 1;
        [Header("Shake")]
        [SerializeField, Range(0, 1)] private float shakeAmount = 1;

        private Vector3 _position, _velocity;
        private float _yaw, _pitch = 20, _trauma;

        public Transform Target { get => target; set { target = value; Snap(); } }
        public float Yaw => _yaw;
        /// <summary>0..1, an accessibility setting.</summary>
        public float ShakeAmount { get => shakeAmount; set => shakeAmount = Mathf.Clamp01(value); }
        /// <summary>Direction of the camera on the ground plane, for camera relative movement.</summary>
        public Quaternion PlanarRotation => Quaternion.Euler(0, _yaw, 0);

        private void Start() { _yaw = transform.eulerAngles.y; Snap(); }

        public void Look(Vector2 delta)
        {
            _yaw += delta.x * sensitivity;
            _pitch = Mathf.Clamp(_pitch - delta.y * sensitivity, minPitch, maxPitch);
        }

        public void Shake(float trauma) => _trauma = Mathf.Clamp01(_trauma + trauma);
        public void Snap() { if (target == null) return; _velocity = Vector3.zero; _position = Wanted(out _); }

        private Vector3 Wanted(out Vector3 pivot)
        {
            pivot = target.position + (mode == CameraMode.ThirdPerson ? new Vector3(0, offset.y, 0) : Vector3.zero);
            if (mode != CameraMode.ThirdPerson)
            {
                var p = target.position + offset;
                if (mode == CameraMode.SideView2D && boundsMax != boundsMin) { p.x = Mathf.Clamp(p.x, boundsMin.x, boundsMax.x); p.y = Mathf.Clamp(p.y, boundsMin.y, boundsMax.y); }
                return p;
            }
            var back = Quaternion.Euler(_pitch, _yaw, 0) * Vector3.back;
            float d = Physics.SphereCast(pivot, 0.25f, back, out var hit, distance, obstacles, QueryTriggerInteraction.Ignore) ? hit.distance : distance;
            return pivot + back * d;
        }

        private void LateUpdate()
        {
            if (target == null) return;
            var want = Wanted(out var pivot);
            // Third person follows the pivot rigidly; smoothing there would let the camera cut through walls.
            _position = mode == CameraMode.ThirdPerson ? want : Vector3.SmoothDamp(_position, want, ref _velocity, smoothTime);
            if (mode == CameraMode.ThirdPerson) transform.rotation = Quaternion.LookRotation(pivot - _position);
            else if (mode == CameraMode.TopDown) transform.rotation = Quaternion.LookRotation(-offset);
            _trauma = Mathf.Max(0, _trauma - Time.unscaledDeltaTime * 1.6f);
            float s = _trauma * _trauma * shakeAmount * 0.5f, t = Time.unscaledTime * 28;
            transform.position = _position + transform.right * ((Mathf.PerlinNoise(t, 0) - 0.5f) * 2 * s) + transform.up * ((Mathf.PerlinNoise(0, t) - 0.5f) * 2 * s);
        }
    }

    public interface IInteractable
    {
        string Prompt { get; }
        bool CanInteract(GameObject who);
        void Interact(GameObject who);
    }
}
