using UnityEngine;
using UnityEngine.AI;

namespace AIGameStudio.AI
{
    /// <summary>Moves a NavMeshAgent when the scene has a NavMesh and walks straight otherwise, so prototypes run before a level is baked.</summary>
    public sealed class ChaseMover : MonoBehaviour
    {
        [SerializeField] private float speed = 3.5f, repathSeconds = 0.25f;
        private NavMeshAgent _agent;
        private CharacterController _cc;
        private float _repath;
        public float Speed { get => speed; set { speed = value; if (_agent) _agent.speed = value; } }
        public bool UsesNavMesh => _agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh;

        private void Awake() { TryGetComponent(out _agent); TryGetComponent(out _cc); if (_agent) _agent.speed = speed; }

        public void MoveTo(Vector3 target)
        {
            if (UsesNavMesh)
            {
                if ((_repath -= Time.deltaTime) > 0) return;
                _repath = repathSeconds;
                _agent.isStopped = false;
                _agent.SetDestination(target);
                return;
            }
            var to = target - transform.position;
            to.y = 0;
            if (to.sqrMagnitude < 0.01f) return;
            var v = to.normalized * speed;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 540 * Time.deltaTime);
            if (_cc) _cc.SimpleMove(v); else transform.position += v * Time.deltaTime;
        }
        public void Stop() { _repath = 0; if (UsesNavMesh) _agent.isStopped = true; }
    }
}
