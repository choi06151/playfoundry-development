using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Inventory;
using AIGameStudio.Progression;
using AIGameStudio.Signals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Game
{
    /// <summary>Tells the session's state and events to whoever shows or plays them, and carries out their commands. Assets/Game/Data/signals.json lists all of it.</summary>
    public sealed class IncrementalSignals : SignalSource
    {
        private static readonly string[] Rarities = { "common", "uncommon", "rare", "epic", "legendary" };

        [SerializeField] private IncrementalGame game;
        [SerializeField] private Transform muzzle, enemy;

        private IncrementalSession _s;
        private string _selected = "";
        private int _stage;

        private void Start()
        {
            _s = game.Session;
            _stage = _s.Growth.Stage;
            _s.Pulsed += OnPulse;
            _s.EnemyDied += OnDied;
            _s.EnemySpawned += OnSpawn;
            _s.PartDropped += OnPart;
            _s.BossFailed += OnBossFailed;
            _s.Growth.Purchased += OnPurchased;
            _s.Growth.StageChanged += OnStage;

            Command("purchase_upgrade", (_, id) => Has(id) && _s.Growth.TryBuy(id, Count(id)) && Sent());
            Command("prestige", (_, __) =>
            {
                if (!_s.Prestige()) return false;
                GameSignals.Cue("reward.prestige");
                GameSignals.CloseScreens();
                return Sent();
            });
            Command("claim_offline", (_, __) => { GameSignals.Cue("reward.currency.gain"); GameSignals.CloseScreens(); return true; });       // the money was added while loading
            Command("select_item", (_, id) => { if (_s.Bag.Find(id) == null) return false; _selected = id; return Sent(); });
            Command("equip", (_, __) => Equip());

            Push();
            if (_s.OfflineReward.Sign > 0) GameSignals.Open("offline_reward");
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (_s == null) return;
            _s.Pulsed -= OnPulse;
            _s.EnemyDied -= OnDied;
            _s.EnemySpawned -= OnSpawn;
            _s.PartDropped -= OnPart;
            _s.BossFailed -= OnBossFailed;
            _s.Growth.Purchased -= OnPurchased;
            _s.Growth.StageChanged -= OnStage;
        }

        // --- what happens ---------------------------------------------------------------------------------------------

        private void OnPulse(BigNum damage, bool critical)
        {
            GameSignals.Cue("combat.laser.fire", muzzle.position);
            GameSignals.Cue(critical ? "combat.hit.critical" : "combat.enemy.hit", enemy.position);
        }
        private void OnDied() { GameSignals.Cue("combat.enemy.destroy", enemy.position); GameSignals.Cue("reward.currency.gain"); PushSoon(); }
        private void OnSpawn() { if (_s.IsBoss) GameSignals.Cue("combat.boss.appear", enemy.position); PushSoon(); }
        private void OnPart(ItemDef d) => GameSignals.Cue("reward.unlock");
        private void OnBossFailed() => GameSignals.Cue("combat.boss.escape");
        private void OnPurchased(string id, int count) { GameSignals.Cue("reward.upgrade.success"); PushSoon(); }
        private void OnStage(int stage) { if (stage > _stage) GameSignals.Cue("reward.stage.clear"); _stage = stage; }

        // --- commands -------------------------------------------------------------------------------------------------

        private bool Sent() { PushSoon(); return true; }
        private bool Has(string id) => _s.Growth.Def.Upgrades.Any(u => u.Id == id);
        /// <summary>"1", "10" or "max", chosen on the screen.</summary>
        private int Count(string id)
        {
            string a = GameSignals.Text("upgrade.amount", "1");
            return a == "max" ? Math.Max(1, _s.Growth.MaxAffordable(id)) : int.TryParse(a, out int n) && n > 0 ? n : 1;
        }

        private bool Equip()
        {
            var item = _s.Bag.Find(_selected);
            if (item == null) return false;
            string slot = _s.Catalog[item.DefId].Slot;
            var fitting = _s.Laser.OpenPaths().Where(p => Loadout.SlotName(p) == slot).ToList();
            string path = fitting.FirstOrDefault(p => _s.Laser[p] == null) ?? fitting.FirstOrDefault();                 // a free socket first, then exchange
            if (path == null || _s.Laser.Mount(_s.Bag, item.InstanceId, path) != null) return false;
            _selected = "";
            GameSignals.Cue("reward.part.equip");
            return Sent();
        }

        /// <summary>A tap beside every button is the player's own shot. The placeholder HUD has a button for that.</summary>
        protected override void Update()
        {
            base.Update();
            var p = Pointer.current;
            if (!GameSignals.HasScreens || GameSignals.ScreenCoversGame || p == null || !p.press.wasPressedThisFrame) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            _s.Growth.Click();
        }

        // --- state ----------------------------------------------------------------------------------------------------

        protected override void Push()
        {
            if (_s == null) return;
            var g = _s.Growth;
            GameSignals.Set("wallet.gold", g.Money.ToDouble());
            GameSignals.Set("wallet.gold_rate", g.PassiveIncome.ToDouble());
            GameSignals.Set("currency_tier", Math.Floor(Math.Log10(1 + g.Money.ToDouble()) / 3));                    // sounds of Audio Studio grow with it
            GameSignals.Set("weapon_level", g.Def.Upgrades.Where(u => Tab(u) == "laser").Sum(u => g.Level(u.Id)));
            GameSignals.Set("stage.index", g.Stage);
            GameSignals.Set("stage.progress", _s.IsBoss ? 0 : g.Kills / (double)g.Def.Stages.Enemies);
            GameSignals.Set("enemy.name", _s.IsBoss ? "BOSS" : "STAGE " + g.Stage);
            GameSignals.Set("enemy.hp", _s.EnemyHealth.ToDouble());
            GameSignals.Set("enemy.hp01", _s.EnemyAlive ? (_s.EnemyHealth / _s.EnemyMaxHealth).ToDouble() : 0);
            GameSignals.Set("laser.power", _s.PulseDamage.ToDouble());
            GameSignals.Set("laser.dps", _s.PulseDamage.ToDouble() * _s.PulsesPerSecond);

            var open = g.Def.Upgrades.Where(u => g.IsOpen(u.Unlock)).ToList();
            string tab = GameSignals.Text("upgrade.tab");
            GameSignals.Set("quick", open.Where(u => !Full(u)).Take(3).Select(Upgrade).ToList());
            GameSignals.Set("upgrades", open.Where(u => tab == "" || Tab(u) == tab).Select(Upgrade).ToList());

            double bonus = g.Def.Prestige?.BonusPerPoint ?? 0;
            GameSignals.Set("prestige.gain", g.PrestigeGain.ToDouble());
            GameSignals.Set("prestige.mult", 1 + g.PrestigePoints.ToDouble() * bonus);
            GameSignals.Set("prestige.mult_next", 1 + (g.PrestigePoints + g.PrestigeGain).ToDouble() * bonus);
            GameSignals.Set("prestige.ready", g.PrestigeGain.Sign > 0);
            GameSignals.Set("offline.gold", _s.OfflineReward.ToDouble());
            GameSignals.Set("offline.seconds", _s.SecondsAway);

            GameSignals.Set("ship.stats", new List<Dictionary<string, object>>
            {
                Stat("@stat.damage", _s.PulseDamage.Format()), Stat("@stat.rate", _s.PulsesPerSecond.ToString("0.##") + "/s"),
            });
            GameSignals.Set("parts", _s.Bag.Items.Select(i => { var d = _s.Catalog[i.DefId]; int r = Rarity(d); return Row(i.InstanceId, ("icon", Icon(d.Slot)), ("name", d.Name), ("rarity", r), ("stars", new string('★', r + 1)), ("level", i.Count > 1 ? i.Count.ToString() : "")); }).ToList());
            var s = _s.Bag.Find(_selected);
            var def = s == null ? null : _s.Catalog[s.DefId];
            GameSignals.Set("selected.icon", def == null ? "" : Icon(def.Slot));
            GameSignals.Set("selected.name", def?.Name ?? "");
            GameSignals.Set("selected.rarity", def == null ? 0 : Rarity(def));
            GameSignals.Set("selected.tag", def == null ? "" : def.Rarity.ToUpperInvariant());
            GameSignals.Set("selected.desc", def == null ? "" : string.Join("  ", def.Modifiers.Select(m => $"{m.Stat} {m.Op} {m.Value:0.##}")));
        }

        private bool Full(UpgradeDef u) => u.MaxLevel.HasValue && _s.Growth.Level(u.Id) >= u.MaxLevel.Value;

        private Dictionary<string, object> Upgrade(UpgradeDef u)
        {
            var g = _s.Growth;
            int n = Count(u.Id);
            return Row(u.Id, ("icon", StatIcon(u)), ("name", u.Name), ("short", u.Name), ("level", g.Level(u.Id)), ("effect", Full(u) ? "MAX" : string.Join("  ", u.Effects.Select(Effect))),
                ("cost", Full(u) ? 0 : g.Cost(u.Id, n).ToDouble()), ("affordable", g.CanBuy(u.Id, n)));
        }

        private static string Effect(EffectDef e) => e.Op == "mult" ? $"×{e.Value:0.##}" : e.Stat == "crit_chance" ? $"+{e.Value * 100:0.#}%" : $"+{e.Value:0.##}";
        private static string Tab(UpgradeDef u)
        {
            string s = u.Effects.Count > 0 ? u.Effects[0].Stat : "";
            return s == "power" || s.StartsWith("attack") || s.StartsWith("crit") ? "laser" : s == "income" || s.StartsWith("offline") ? "auto" : "unit";
        }
        private static string StatIcon(UpgradeDef u) => (u.Effects.Count > 0 ? u.Effects[0].Stat : "") switch
        {
            "attack" => "laser", "power" => "core", "attack_speed" => "speed", "crit_chance" => "crit", "crit_mult" => "lens", "income" => "coin", "income_per_click" => "gem", _ => "plus",
        };
        private static string Icon(string slot) => slot == "lens" || slot == "core" || slot == "barrel" || slot == "engine" || slot == "reactor" ? slot : "energy";
        private static int Rarity(ItemDef d) => Math.Max(0, Array.IndexOf(Rarities, d.Rarity));
    }
}
