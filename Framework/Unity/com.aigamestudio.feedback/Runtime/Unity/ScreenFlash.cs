using UnityEngine;
using UnityEngine.UI;

namespace AIGameStudio.Feedback
{
    /// <summary>A full screen tint above the game, for damage and rewards. It never blocks input. Keep the strength low: strong flashing can harm players.</summary>
    public sealed class ScreenFlash : MonoBehaviour
    {
        [SerializeField, Range(0, 1)] private float maxAlpha = 0.35f;
        private Image _image;
        private Pulse _pulse;
        private Color _color;
        private float _t;

        /// <summary>0..1, an accessibility setting.</summary>
        public float Intensity { get; set; } = 1;
        public float Alpha => _image == null ? 0 : _image.color.a;

        private void Awake()
        {
            var canvas = new GameObject("FlashCanvas", typeof(Canvas)).GetComponent<Canvas>();
            canvas.transform.SetParent(transform, false);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            _image = new GameObject("Flash", typeof(Image)).GetComponent<Image>();
            _image.rectTransform.SetParent(canvas.transform, false);
            _image.rectTransform.anchorMin = Vector2.zero; _image.rectTransform.anchorMax = Vector2.one;
            _image.rectTransform.offsetMin = _image.rectTransform.offsetMax = Vector2.zero;
            _image.raycastTarget = false;
            _image.enabled = false;
        }

        public void Flash(Color color, float fadeIn = 0.02f, float hold = 0.04f, float fadeOut = 0.2f)
        {
            _color = color; _pulse = new Pulse(fadeIn, hold, fadeOut); _t = 0;
            _image.enabled = true;
            Apply();
        }

        private void Update()
        {
            if (!_image.enabled) return;
            _t += Time.unscaledDeltaTime;
            if (_t >= _pulse.Length) { _image.enabled = false; _image.color = Color.clear; return; }
            Apply();
        }

        private void Apply() { var c = _color; c.a = maxAlpha * Intensity * _pulse.At(_t); _image.color = c; }
    }
}
