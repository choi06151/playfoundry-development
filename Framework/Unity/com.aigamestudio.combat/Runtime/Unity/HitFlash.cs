using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Combat
{
    /// <summary>
    /// Shows a colour for a moment when the object is hit. Uses a MaterialPropertyBlock, so no material copies are created; the block is removed
    /// afterwards, because renderers with a block leave the SRP Batcher.
    /// </summary>
    public sealed class HitFlash : MonoBehaviour
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), LegacyColor = Shader.PropertyToID("_Color");
        [SerializeField] private Color color = Color.white;
        [SerializeField, Min(0.01f)] private float seconds = 0.08f;

        private Damageable _target;
        private Renderer[] _renderers;
        private readonly List<Color> _spriteColors = new List<Color>();
        private MaterialPropertyBlock _block;
        private float _left;

        public bool Flashing => _left > 0;

        private void Awake()
        {
            _target = GetComponentInParent<Damageable>();
            _renderers = GetComponentsInChildren<Renderer>(true);
            _block = new MaterialPropertyBlock();
        }
        private void OnEnable() { if (_target != null) _target.Health.HitTaken += OnHit; }
        private void OnDisable() { if (_target != null) _target.Health.HitTaken -= OnHit; if (_left > 0) Restore(); }
        private void OnHit(Hit h, HitResult r) { if (r.Landed) Flash(); }

        public void Flash()
        {
            if (_left <= 0)
            {
                _spriteColors.Clear();
                foreach (var r in _renderers)
                {
                    if (r is SpriteRenderer s) { _spriteColors.Add(s.color); s.color = color; continue; }
                    _block.SetColor(BaseColor, color);
                    _block.SetColor(LegacyColor, color);
                    r.SetPropertyBlock(_block);
                }
            }
            _left = seconds;
        }

        private void Update() { if (_left > 0 && (_left -= Time.unscaledDeltaTime) <= 0) Restore(); }

        private void Restore()
        {
            _left = 0;
            int k = 0;
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                if (r is SpriteRenderer s) { if (k < _spriteColors.Count) s.color = _spriteColors[k++]; } else r.SetPropertyBlock(null);
            }
        }
    }
}
