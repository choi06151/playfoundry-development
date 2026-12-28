using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Runs;
using AIGameStudio.Signals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game
{
    /// <summary>Placeholder screen built in code: status line and up to three cards. UI Studio replaces it; the game does not know it exists.</summary>
    public sealed class RogueHud : MonoBehaviour
    {
        [SerializeField] private RogueGame game;
        private Text _status, _title;
        private readonly List<(Button button, Text label)> _cards = new List<(Button, Text)>();

        public IReadOnlyList<Button> Cards => _cards.Select(c => c.button).ToList();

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
            s.matchWidthOrHeight = 0.5f;
            if (EventSystem.current == null) new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform);

            Text Label(Transform parent, Vector2 anchor, Vector2 position, Vector2 size, int fontSize)
            {
                var t = new GameObject("Label", typeof(Text)).GetComponent<Text>();
                t.font = font; t.fontSize = fontSize; t.alignment = TextAnchor.MiddleCenter; t.color = Color.white; t.raycastTarget = false;
                t.rectTransform.SetParent(parent, false);
                t.rectTransform.anchorMin = t.rectTransform.anchorMax = anchor;
                t.rectTransform.anchoredPosition = position; t.rectTransform.sizeDelta = size;
                return t;
            }

            _status = Label(canvas.transform, new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(1200, 40), 24);
            _title = Label(canvas.transform, new Vector2(0.5f, 0.5f), new Vector2(0, 160), new Vector2(900, 100), 36);
            for (int i = 0; i < 3; i++)
            {
                var image = new GameObject("Card" + i, typeof(Image), typeof(Button)).GetComponent<Image>();
                image.color = new Color(0.16f, 0.24f, 0.38f, 0.96f);
                image.rectTransform.SetParent(canvas.transform, false);
                image.rectTransform.sizeDelta = new Vector2(300, 170);
                image.rectTransform.anchoredPosition = new Vector2((i - 1) * 320, -20);
                var button = image.GetComponent<Button>();
                int index = i;
                button.onClick.AddListener(() => game.Choose(index));
                _cards.Add((button, Label(image.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(280, 150), 22)));
            }
        }

        private void LateUpdate()
        {
            var run = game.Run;
            if (run == null) return;
            var h = game.Player.Health;
            string skill = game.HasSkill ? game.Skills.CooldownLeft("nova") > 0 ? $"   Nova {game.Skills.CooldownLeft("nova"):0}s" : "   Nova ready" : "";
            _status.text = $"Floor {run.Floor}/{game.Data.Run.Route.Floors}   HP {h.Current:0}/{h.Max:0}   Enemies {game.Enemies.Count}   Relics {game.Relics.Items.Count}{skill}";
            _title.text = run.Phase == RunPhase.ChooseRoom ? "Choose a room" : run.Phase == RunPhase.ChoosePerk ? "Choose a perk" : run.Phase == RunPhase.Won ? "VICTORY\nJump for a new run" : run.Phase == RunPhase.Lost ? "DEFEATED\nJump for a new run" : "";
            int n = run.Phase == RunPhase.ChooseRoom ? run.RoomChoices.Count : run.Phase == RunPhase.ChoosePerk ? run.PerkChoices.Count : 0;
            for (int i = 0; i < _cards.Count; i++)
            {
                _cards[i].button.gameObject.SetActive(i < n);
                if (i >= n) continue;
                ((RectTransform)_cards[i].button.transform).anchoredPosition = new Vector2((i - (n - 1) * 0.5f) * 320, -20);     // centred, however many there are
                _cards[i].label.text = run.Phase == RunPhase.ChooseRoom ? run.RoomChoices[i].ToUpperInvariant() : $"{run.PerkChoices[i].Name}\n\n{run.PerkChoices[i].Text}";
            }
        }
    }
}
