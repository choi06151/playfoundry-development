using System.Collections.Generic;
using AIGameStudio.Progression;
using AIGameStudio.Signals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game
{
    /// <summary>Placeholder screen: money, a full screen tap area and one button per upgrade.</summary>
    public sealed class MarbleHud : MonoBehaviour
    {
        [SerializeField] private MarbleGame game;
        private Text _money;
        private float _refresh;
        private readonly List<(UpgradeDef def, Button button, Text label)> _rows = new List<(UpgradeDef, Button, Text)>();

        private void Start()
        {
            if (GameSignals.HasScreens) { enabled = false; return; }
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.transform.SetParent(transform);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var s = canvas.GetComponent<CanvasScaler>();
            s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            s.referenceResolution = new Vector2(1280, 720);
            s.matchWidthOrHeight = 1;
            if (EventSystem.current == null) new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform);

            RectTransform Box(string name, Transform parent, Vector2 min, Vector2 max, Color color)
            {
                var i = new GameObject(name, typeof(Image)).GetComponent<Image>();
                i.color = color;
                i.rectTransform.SetParent(parent, false);
                i.rectTransform.anchorMin = min; i.rectTransform.anchorMax = max;
                i.rectTransform.offsetMin = i.rectTransform.offsetMax = Vector2.zero;
                return i.rectTransform;
            }
            Text Label(Transform parent, int size, TextAnchor align)
            {
                var t = new GameObject("Label", typeof(Text)).GetComponent<Text>();
                t.font = font; t.fontSize = size; t.alignment = align; t.color = Color.white; t.raycastTarget = false;
                t.rectTransform.SetParent(parent, false);
                t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
                t.rectTransform.offsetMin = new Vector2(16, 8); t.rectTransform.offsetMax = new Vector2(-16, -8);
                return t;
            }

            var tap = Box("Tap", canvas.transform, Vector2.zero, new Vector2(0.7f, 1), Color.clear).gameObject.AddComponent<Button>();
            tap.transition = Selectable.Transition.None;
            tap.onClick.AddListener(() =>
            {
                var mouse = UnityEngine.InputSystem.Pointer.current;
                game.DropAt(mouse == null ? 0 : Camera.main.ScreenToWorldPoint(mouse.position.ReadValue()).x);
            });
            _money = Label(canvas.transform, 32, TextAnchor.UpperLeft);

            var panel = Box("Upgrades", canvas.transform, new Vector2(0.72f, 0), Vector2.one, new Color(0.08f, 0.1f, 0.14f, 0.9f));
            float y = 0.98f;
            foreach (var u in game.Growth.Def.Upgrades)
            {
                var row = Box(u.Id, panel, new Vector2(0.05f, y - 0.14f), new Vector2(0.95f, y), new Color(0.2f, 0.32f, 0.48f));
                y -= 0.16f;
                var button = row.gameObject.AddComponent<Button>();
                string id = u.Id;
                button.onClick.AddListener(() => { game.Growth.TryBuy(id); _refresh = 0; });
                _rows.Add((u, button, Label(row, 22, TextAnchor.MiddleCenter)));
            }
        }

        private void Update()
        {
            if ((_refresh -= Time.unscaledDeltaTime) > 0) return;
            _refresh = 0.1f;
            var g = game.Growth;
            _money.text = $"{g.Money.Format()}\nMarbles {game.Live}/{game.MaxMarbles}   Tap the board to drop";
            foreach (var r in _rows)
            {
                bool max = r.def.MaxLevel.HasValue && g.Level(r.def.Id) >= r.def.MaxLevel.Value;
                r.button.interactable = g.CanBuy(r.def.Id);
                r.label.text = $"{r.def.Name}  Lv {g.Level(r.def.Id)}\n{(max ? "MAX" : g.Cost(r.def.Id).Format())}";
            }
        }
    }
}
