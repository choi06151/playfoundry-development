using UnityEngine;

namespace AIGameStudio.Feedback
{
    /// <summary>
    /// Moves a float or colour property of the renderers below this object for a short time (glow, dissolve amount, highlight), through a
    /// MaterialPropertyBlock, so no material is copied. The block is removed afterwards. The shader must have the property.
    /// </summary>
    public sealed class MaterialPulse : MonoBehaviour
    {
        private Renderer[] _renderers;
        private MaterialPropertyBlock _block;
        private Pulse _pulse;
        private int _id;
        private float _from, _to, _t;
        private Color _fromColor, _toColor;
        private bool _isColor;

        public bool Playing { get; private set; }

        private void Awake() { _renderers = GetComponentsInChildren<Renderer>(true); _block = new MaterialPropertyBlock(); }

        public void Play(string property, float from, float to, Pulse pulse) { _id = Shader.PropertyToID(property); _from = from; _to = to; _isColor = false; Begin(pulse); }
        public void Play(string property, Color from, Color to, Pulse pulse) { _id = Shader.PropertyToID(property); _fromColor = from; _toColor = to; _isColor = true; Begin(pulse); }

        private void Begin(Pulse pulse) { _pulse = pulse; _t = 0; Playing = true; Apply(); }

        private void Update()
        {
            if (!Playing) return;
            _t += Time.deltaTime;
            if (_t >= _pulse.Length) Stop(); else Apply();
        }

        public void Stop()
        {
            Playing = false;
            foreach (var r in _renderers) if (r != null) r.SetPropertyBlock(null);
        }

        private void Apply()
        {
            float k = _pulse.At(_t);
            if (_isColor) _block.SetColor(_id, Color.LerpUnclamped(_fromColor, _toColor, k)); else _block.SetFloat(_id, Mathf.LerpUnclamped(_from, _to, k));
            foreach (var r in _renderers) if (r != null) r.SetPropertyBlock(_block);
        }

        private void OnDisable() { if (Playing) Stop(); }
    }
}
