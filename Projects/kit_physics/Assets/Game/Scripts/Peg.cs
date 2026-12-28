using UnityEngine;

namespace Game
{
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class Peg : MonoBehaviour
    {
        private SpriteRenderer _sprite;
        private Color _base;
        private float _lit;

        private void Awake() { _sprite = GetComponent<SpriteRenderer>(); _base = _sprite.color; }
        public void Light() { _sprite.color = Color.white; _lit = 0.12f; }
        private void Update() { if (_lit > 0 && (_lit -= Time.deltaTime) <= 0) _sprite.color = _base; }
    }
}
