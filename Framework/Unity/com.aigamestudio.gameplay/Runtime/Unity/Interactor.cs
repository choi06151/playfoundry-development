using UnityEngine;

namespace AIGameStudio.Gameplay
{
    /// <summary>Offers the nearest usable object around the player.</summary>
    public sealed class Interactor : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float range = 1.8f;
        [SerializeField] private bool is2D;
        [SerializeField] private LayerMask layers = ~0;
        private static readonly Collider[] Found3D = new Collider[32];
        private static readonly Collider2D[] Found2D = new Collider2D[32];

        public IInteractable Current { get; private set; }

        private void FixedUpdate()
        {
            IInteractable best = null;
            float bestD = float.MaxValue;
            int n;
            if (is2D) { var f = new ContactFilter2D { useTriggers = true }; f.SetLayerMask(layers); n = Physics2D.OverlapCircle(transform.position, range, f, Found2D); }
            else n = Physics.OverlapSphereNonAlloc(transform.position, range, Found3D, layers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Component c = is2D ? Found2D[i] : (Component)Found3D[i];
                var x = c.GetComponentInParent<IInteractable>();
                float d = (c.transform.position - transform.position).sqrMagnitude;
                if (x != null && d < bestD && x.CanInteract(gameObject)) { best = x; bestD = d; }
            }
            Current = best;
        }

        public bool TryInteract()
        {
            if (Current == null || !Current.CanInteract(gameObject)) return false;
            Current.Interact(gameObject);
            return true;
        }
    }
}
