using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Progression;
using AIGameStudio.Signals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Game
{
    /// <summary>Tells the board's state to whoever shows it and carries out the commands of screens. Assets/Game/Data/signals.json lists all of it.</summary>
    public sealed class MarbleSignals : SignalSource
    {
        [SerializeField] private MarbleGame game;

        private void Start()
        {
            if (GameSignals.HasScreens && Camera.main != null)
            {   // the board stands left of the built-in HUD; delivered screens frame the middle and cover the bottom
                Camera.main.orthographicSize = 8.5f;
                Camera.main.transform.position = new Vector3(-2.67f, -0.9f, -10);
            }
            game.Growth.Purchased += OnPurchased;
            Command("purchase_upgrade", (_, id) => game.Growth.Def.Upgrades.Any(u => u.Id == id) && game.Growth.TryBuy(id, Count(id)));
            Command("claim_offline", (_, __) => { GameSignals.CloseScreens(); return true; });                            // the money was added while loading
            Push();
            if (game.OfflineReward.Sign > 0) GameSignals.Open("offline_reward");
        }

        protected override void OnDestroy() { base.OnDestroy(); if (game != null && game.Growth != null) game.Growth.Purchased -= OnPurchased; }

        private void OnPurchased(string id, int count) { GameSignals.Cue("reward.upgrade.success"); PushSoon(); }

        /// <summary>"1", "10" or "max", chosen on the screen.</summary>
        private int Count(string id)
        {
            string a = GameSignals.Text("upgrade.amount", "1");
            return a == "max" ? Math.Max(1, game.Growth.MaxAffordable(id)) : int.TryParse(a, out int n) && n > 0 ? n : 1;
        }

        /// <summary>A tap beside every button drops a marble there. The placeholder HUD has a button for that.</summary>
        protected override void Update()
        {
            base.Update();
            var p = Pointer.current;
            if (!GameSignals.HasScreens || GameSignals.ScreenCoversGame || p == null || !p.press.wasPressedThisFrame) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            game.DropAt(Camera.main.ScreenToWorldPoint(p.position.ReadValue()).x);
        }

        protected override void Push()
        {
            var g = game.Growth;
            GameSignals.Set("wallet.gold", g.Money.ToDouble());
            GameSignals.Set("wallet.gold_rate", game.IncomePerSecond);
            GameSignals.Set("currency_tier", Math.Floor(Math.Log10(1 + g.Money.ToDouble()) / 3));                    // sounds of Audio Studio grow with it
            GameSignals.Set("marbles.live", game.Live);
            GameSignals.Set("marbles.max", game.MaxMarbles);
            GameSignals.Set("offline.gold", game.OfflineReward.ToDouble());
            GameSignals.Set("offline.seconds", game.SecondsAway);
            var open = g.Def.Upgrades.Where(u => g.IsOpen(u.Unlock)).ToList();
            GameSignals.Set("quick", open.Where(u => !Full(u)).Take(3).Select(Upgrade).ToList());
            GameSignals.Set("upgrades", open.Select(Upgrade).ToList());
        }

        private bool Full(UpgradeDef u) => u.MaxLevel.HasValue && game.Growth.Level(u.Id) >= u.MaxLevel.Value;

        private Dictionary<string, object> Upgrade(UpgradeDef u)
        {
            var g = game.Growth;
            int n = Count(u.Id);
            string effect = string.Join("  ", u.Effects.Select(e => e.Op == "mult" ? $"×{e.Value:0.##}" : e.Stat == "crit_chance" ? $"+{e.Value * 100:0.#}%" : $"+{e.Value:0.##}"));
            string icon = (u.Effects.Count > 0 ? u.Effects[0].Stat : "") switch { "income_per_click" => "coin", "attack_speed" => "speed", "crit_chance" => "star", "income_mult" => "gem", _ => "plus" };
            return Row(u.Id, ("icon", icon), ("name", u.Name), ("short", u.Name), ("level", g.Level(u.Id)), ("effect", Full(u) ? "MAX" : effect), ("cost", Full(u) ? 0 : g.Cost(u.Id, n).ToDouble()), ("affordable", g.CanBuy(u.Id, n)));
        }
    }
}
