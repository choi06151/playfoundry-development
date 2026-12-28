using System.Collections.Generic;
using AIGameStudio.Progression;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game
{
    /// <summary>
    /// Plain uGUI screen built in code, so the kit is playable without UI assets. UI Studio replaces this class; the session does not know it exists.
    /// Texts are refreshed ten times per second instead of every frame to avoid garbage from string formatting.
    /// </summary>
    public sealed class IncrementalHud : MonoBehaviour
    {
        [SerializeField] private IncrementalGame game;

        private IncrementalSession _s;
        private Text _money, _stage, _notice, _prestige, _parts;
        private RectTransform _health, _heat;
        private Button _overdrive;
        private Text _overdriveLabel;
        private readonly List<(UpgradeDef def, Button button, Text label)> _rows = new List<(UpgradeDef, Button, Text)>();
        private readonly List<(AchievementDef def, Button button, Text label)> _goals = new List<(AchievementDef, Button, Text)>();
        private float _refresh, _noticeLeft;
        private int _bulk = 1;
        private Font _font;

        private void Start()
        {
            _s = game.Session;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.transform.SetParent(transform);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 1;
            if (EventSystem.current == null) new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule)).transform.SetParent(transform);
            var root = canvas.transform;

            var tap = Box(root, "Tap", new Vector2(0, 0), new Vector2(1, 1), new Color(0, 0, 0, 0)).gameObject.AddComponent<Button>();
            tap.transition = Selectable.Transition.None;
            tap.onClick.AddListener(() => _s.Growth.Click());

            _money = Label(root, new Vector2(0, 1), new Vector2(20, -14), 38, TextAnchor.UpperLeft);
            _stage = Label(root, new Vector2(0, 1), new Vector2(20, -64), 24, TextAnchor.UpperLeft);
            var bar = Box(root, "HealthBar", new Vector2(0, 1), new Vector2(0, 1), new Color(0, 0, 0, 0.5f));
            Place(bar, new Vector2(20, -104), new Vector2(420, 16));
            _health = Box(bar, "Fill", Vector2.zero, Vector2.one, new Color(0.95f, 0.4f, 0.35f));
            _notice = Label(root, new Vector2(0, 0), new Vector2(20, 60), 26, TextAnchor.LowerLeft);
            _parts = Label(root, new Vector2(0, 1), new Vector2(20, -130), 18, TextAnchor.UpperLeft);

            var heatBar = Box(root, "HeatBar", new Vector2(0, 0), new Vector2(0, 0), new Color(0, 0, 0, 0.5f));
            Place(heatBar, new Vector2(20, 184), new Vector2(300, 16));
            _heat = Box(heatBar, "Fill", Vector2.zero, Vector2.one, new Color(1f, 0.65f, 0.2f));
            var od = Box(root, "Overdrive", new Vector2(0, 0), new Vector2(0, 0), new Color(0.6f, 0.32f, 0.16f));
            Place(od, new Vector2(20, 112), new Vector2(300, 60));
            _overdrive = od.gameObject.AddComponent<Button>();
            _overdrive.onClick.AddListener(() => { if (_s.StartOverdrive()) _refresh = 0; });
            _overdriveLabel = Label(od, new Vector2(0.5f, 0.5f), Vector2.zero, 20, TextAnchor.MiddleCenter);

            var panel = Box(root, "Upgrades", new Vector2(1, 0), new Vector2(1, 1), new Color(0.08f, 0.1f, 0.14f, 0.92f));
            panel.pivot = new Vector2(1, 0.5f);
            panel.sizeDelta = new Vector2(400, 0);
            float y = -12;
            var bulk = Row(panel, ref y, 40, out var bulkLabel);
            bulkLabel.text = "Buy x1";
            bulk.onClick.AddListener(() => { _bulk = _bulk == 1 ? 10 : _bulk == 10 ? 0 : 1; bulkLabel.text = _bulk == 0 ? "Buy MAX" : "Buy x" + _bulk; });
            foreach (var u in _s.Growth.Def.Upgrades)
            {
                var b = Row(panel, ref y, 62, out var label);
                string id = u.Id;
                b.onClick.AddListener(() => Buy(id));
                _rows.Add((u, b, label));
            }
            Row(panel, ref y, 46, out var mount).onClick.AddListener(() => { var p = _s.MountFirstFitting(); Notice(p == null ? "No part fits a free socket" : "Mounted " + _s.Catalog[p].Name); });
            mount.text = "Mount part";
            Row(panel, ref y, 46, out _prestige).onClick.AddListener(() => { if (_s.Prestige()) Notice("Prestige!"); });

            var goals = Box(root, "Achievements", new Vector2(1, 1), new Vector2(1, 1), new Color(0.08f, 0.1f, 0.14f, 0.92f));
            Place(goals, new Vector2(-412, -14), new Vector2(300, _s.Achievements.All.Count * 66 + 16));
            float goalY = -12;
            foreach (var a in _s.Achievements.All)
            {
                var b = Row(goals, ref goalY, 58, out var label);
                var def = a;
                b.onClick.AddListener(() => Claim(def));
                _goals.Add((def, b, label));
            }

            _s.PartDropped += OnPart;
            _s.BossFailed += OnBossFailed;
            if (_s.OfflineReward.Sign > 0) Notice("Offline income: " + _s.OfflineReward.Format());
        }

        private void OnDestroy()
        {
            if (_s == null) return;
            _s.PartDropped -= OnPart;
            _s.BossFailed -= OnBossFailed;
        }

        private void OnPart(AIGameStudio.Inventory.ItemDef d) => Notice("Part found: " + d.Name);
        private void OnBossFailed() => Notice("The boss escaped. Get stronger!");
        private void Notice(string text) { _notice.text = text; _noticeLeft = 4; }
        private int Count(string id) => _bulk == 0 ? Mathf.Max(1, _s.Growth.MaxAffordable(id)) : _bulk;
        private void Buy(string id) { _s.Growth.TryBuy(id, Count(id)); _refresh = 0; }
        private void Claim(AchievementDef a)
        {
            if (!_s.ClaimAchievement(a.Id)) return;
            Notice("Reward: " + new BigNum(a.Reward, 0).Format());
            _refresh = 0;
        }

        private void Update()
        {
            if (_noticeLeft > 0 && (_noticeLeft -= Time.deltaTime) <= 0) _notice.text = "";
            _health.anchorMax = new Vector2(_s.EnemyAlive ? Mathf.Clamp01((float)(_s.EnemyHealth / _s.EnemyMaxHealth).ToDouble()) : 0, 1);
            var o = _s.Overdrive;
            _heat.anchorMax = new Vector2(o.MaxHeat > 0 ? Mathf.Clamp01((float)(o.Heat / o.MaxHeat)) : 0, 1);
            _overdrive.interactable = o.State == OverdriveState.Ready;
            if ((_refresh -= Time.unscaledDeltaTime) > 0) return;
            _refresh = 0.1f;
            var g = _s.Growth;
            _money.text = g.Money.Format() + "  (+" + g.PassiveIncome.Format() + "/s)";
            _stage.text = _s.IsBoss ? $"Stage {g.Stage}  BOSS  {_s.BossTimeLeft:0.0}s" : $"Stage {g.Stage}  {g.Kills}/{g.Def.Stages.Enemies}";
            _parts.text = $"Laser: {_s.PulseDamage.Format()} x {_s.PulsesPerSecond:0.##}/s   Parts: {_s.Laser.Mounted.Count}/{_s.Laser.OpenPaths().Count}   Spare: {_s.Bag.Items.Count}";
            foreach (var r in _rows)
            {
                bool open = g.IsOpen(r.def.Unlock);
                int n = Count(r.def.Id);
                bool max = r.def.MaxLevel.HasValue && g.Level(r.def.Id) >= r.def.MaxLevel.Value;
                r.button.interactable = g.CanBuy(r.def.Id, n);
                r.label.text = !open ? $"{r.def.Name}\nStage {r.def.Unlock.Stage}" : $"{r.def.Name}  Lv {g.Level(r.def.Id)}\n" + (max ? "MAX" : $"x{n}: {g.Cost(r.def.Id, n).Format()}");
            }
            _prestige.text = "Prestige  +" + g.PrestigeGain.Format();
            foreach (var a in _goals)
            {
                var status = _s.Achievements.Status(a.def.Id);
                a.button.interactable = status == AchievementStatus.Claimable;
                string state =
                    status == AchievementStatus.Claimed ? "Claimed" :
                    status == AchievementStatus.Claimable ? "Claim " + new BigNum(a.def.Reward, 0).Format() : "In progress";
                a.label.text = $"{a.def.Name}\n{_s.Achievements.Progress(a.def)}/{a.def.Target}  {state}";
            }
            _overdriveLabel.text =
                o.State == OverdriveState.Ready ? "OVERDRIVE READY" :
                o.State == OverdriveState.Active ? $"OVERDRIVE ACTIVE  {o.TimeLeft:0.0}s" :
                o.State == OverdriveState.Overheated ? $"OVERHEATED  {o.TimeLeft:0.0}s" :
                $"Charging  {o.Heat:0}/{o.MaxHeat:0}";
        }

        // --- tiny uGUI helpers ---
        private static RectTransform Box(Transform parent, string name, Vector2 min, Vector2 max, Color color)
        {
            var i = new GameObject(name, typeof(Image)).GetComponent<Image>();
            i.color = color;
            var r = i.rectTransform;
            r.SetParent(parent, false);
            r.anchorMin = min; r.anchorMax = max; r.offsetMin = r.offsetMax = Vector2.zero;
            return r;
        }
        private static void Place(RectTransform r, Vector2 position, Vector2 size) { r.pivot = r.anchorMin; r.anchoredPosition = position; r.sizeDelta = size; }
        private Text Label(Transform parent, Vector2 anchor, Vector2 position, int size, TextAnchor align)
        {
            var t = new GameObject("Label", typeof(Text)).GetComponent<Text>();
            t.font = _font; t.fontSize = size; t.alignment = align; t.color = Color.white; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            t.rectTransform.SetParent(parent, false);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = anchor;
            t.rectTransform.anchoredPosition = position;
            return t;
        }
        private Button Row(RectTransform panel, ref float y, float height, out Text label)
        {
            var r = Box(panel, "Button", new Vector2(0, 1), new Vector2(1, 1), new Color(0.2f, 0.32f, 0.48f));
            r.pivot = new Vector2(0.5f, 1);
            r.offsetMin = new Vector2(12, y - height);
            r.offsetMax = new Vector2(-12, y);
            y -= height + 8;
            label = Label(r, new Vector2(0.5f, 0.5f), Vector2.zero, 20, TextAnchor.MiddleCenter);
            return r.gameObject.AddComponent<Button>();
        }
    }
}
