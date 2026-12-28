using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Runs;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Tells the run's state to whoever shows it and carries out the commands of screens. Rooms and perks are both offered as "choices". Assets/Game/Data/signals.json lists all of it.</summary>
    public sealed class RogueSignals : SignalSource
    {
        private static readonly string[] Rarities = { "common", "uncommon", "rare", "epic", "legendary" };

        [SerializeField] private RogueGame game;
        [SerializeField] private TimeControl time;
        [SerializeField] private CameraRig rig;

        private RunDirector _run;
        private RunPhase _phase;
        private double _taken, _seconds;
        private int _roomEnemies;

        private void Start()
        {
            game.Player.Health.HitTaken += OnTaken;
            Command("choose_reward", (_, id) => int.TryParse(id, out int i) && i >= 0 && i < Offered && Choose(i));
            Command("reroll", (_, __) => { if (_run?.Phase != RunPhase.ChoosePerk || _run.RerollsLeft <= 0) return false; game.Reroll(); return Sent(); });
            Command("use_skill", (skill, _) => skill == "skills.q" && game.UseSkill() && Sent());
            Command("retry", (_, __) => { game.Restart(); GameSignals.CloseScreens(); return Sent(); });
            Command("continue", (_, __) => { GameSignals.CloseScreens(); return true; });
            Command("quit", Quit);
        }

        protected override void OnDestroy() { base.OnDestroy(); if (game != null && game.Player != null) game.Player.Health.HitTaken -= OnTaken; }

        private void OnTaken(Hit h, HitResult r) => _taken += r.Total;
        private bool Sent() { PushSoon(); return true; }
        private int Offered => _run == null ? 0 : _run.Phase == RunPhase.ChooseRoom ? _run.RoomChoices.Count : _run.Phase == RunPhase.ChoosePerk ? _run.PerkChoices.Count : 0;
        private bool Choose(int i) { game.Choose(i); return Sent(); }

        protected override void Update()
        {
            if (game.Run == null) return;
            if (_run != game.Run) { _run = game.Run; _taken = _seconds = 0; Follow(); }                                  // a new run
            else if (_phase != _run.Phase) Follow();
            bool fighting = _phase == RunPhase.InRoom;
            if (fighting) _seconds += Time.deltaTime;
            if (GameSignals.HasScreens) time.Paused = fighting && GameSignals.ScreenCoversGame;
            base.Update();
        }

        private void Follow()
        {
            _phase = _run.Phase;
            _roomEnemies = Mathf.Max(1, game.Enemies.Count);
            Push();
            if (_phase == RunPhase.InRoom) GameSignals.CloseScreens();
            else GameSignals.Open(_phase == RunPhase.Won || _phase == RunPhase.Lost ? "result" : "level_up");
        }

        protected override void Push()
        {
            if (_run == null) return;
            var h = game.Player.Health;
            Vitals(h.Current, h.Max);
            int floors = game.Data.Run.Route.Floors;
            GameSignals.Set("wave.index", _run.Floor);
            GameSignals.Set("wave.total", floors);
            GameSignals.Set("enemies.alive", game.Enemies.Count);
            GameSignals.Set("combat_intensity", _phase != RunPhase.InRoom ? 0.1 : _run.Room == "boss" ? 0.9 : 0.6);                             // music and mixer of Audio Studio follow this name
            GameSignals.Set("run.time", Math.Floor(_seconds));
            GameSignals.Set("player.exp01", _phase == RunPhase.InRoom ? 1 - game.Enemies.Count / (double)_roomEnemies : 0);           // the next card comes when the room is empty
            GameSignals.Set("player.level", game.Run.Build.Stacks.Values.Sum() + 1);
            var nova = game.Data.Skills.FirstOrDefault();
            if (game.HasSkill && nova != null) Skill("q", "nova", game.Skills.CooldownLeft(nova.SkillId), nova.Cooldown); else Skill("q", "lock", 1, 1);
            GameSignals.Set("choices", Choices());
            GameSignals.Set("choices.rerolls", _phase == RunPhase.ChoosePerk ? _run.RerollsLeft : 0);
            rig.ShakeAmount = GameSignals.Has("settings.shake") && !GameSignals.Flag("settings.shake") ? 0 : 1;
            if (_phase != RunPhase.Won && _phase != RunPhase.Lost) return;
            GameSignals.Set("result.title", _phase == RunPhase.Won ? "@result.victory" : "@result.defeat");
            GameSignals.Set("result.sub", $"{_run.Floor} / {floors}");
            GameSignals.Set("result.stats", new List<Dictionary<string, object>> { Stat("@stat.time", Clock(_seconds)), Stat("@stat.taken", _taken.ToString("0")) });
        }

        private List<Dictionary<string, object>> Choices()
        {
            if (_phase == RunPhase.ChoosePerk)
                return _run.PerkChoices.Select((p, i) => Row(i.ToString(), ("icon", Icon(p)), ("rarity", Math.Max(0, Array.IndexOf(Rarities, p.Rarity))), ("tag", p.Rarity.ToUpperInvariant()), ("name", p.Name), ("desc", p.Text))).ToList();
            if (_phase == RunPhase.ChooseRoom)
                return _run.RoomChoices.Select((r, i) => Row(i.ToString(), ("icon", r == "treasure" ? "gift" : r == "boss" || r == "elite" ? "skull" : "sword"), ("rarity", r == "boss" ? 4 : r == "elite" ? 3 : r == "treasure" ? 2 : 0),
                    ("tag", $"{_run.Floor} / {game.Data.Run.Route.Floors}"), ("name", char.ToUpperInvariant(r[0]) + r.Substring(1)), ("desc", Contents(r)))).ToList();
            return new List<Dictionary<string, object>>();
        }

        private string Contents(string room) => game.Data.Rooms.TryGetValue(room, out var enemies) ? string.Join(", ", enemies.Select(e => $"{e.Key} ×{e.Value}")) : "+1 relic";

        private static string Icon(PerkDef p)
        {
            if (p.Grants != "") return "nova";
            string stat = p.Modifiers.Count > 0 ? p.Modifiers[0].Stat : "";
            return stat switch { "damage" => "sword", "rate" => "speed", "speed" => "dash", "health" => "heart", "shots" => "burst", "pierce" => "missile", _ => "star" };
        }
    }
}
