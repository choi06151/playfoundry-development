using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Tells the fight's state to whoever shows it and carries out the commands of screens. Assets/Game/Data/signals.json lists all of it.</summary>
    public sealed class ActionSignals : SignalSource
    {
        [SerializeField] private ActionGame game;
        [SerializeField] private PlayerInputSource input;
        [SerializeField] private TimeControl time;
        [SerializeField] private CameraRig rig;
        [SerializeField, Tooltip("Seconds between the end of the fight and the result screen")] private float resultDelay = 0.8f;

        private double _dealt, _taken, _seconds;
        private bool _shown;

        private void Start()
        {
            game.Player.HitLanded += OnDealt;
            game.Player.Damageable.Health.HitTaken += OnTaken;
            game.Restarted += OnRestart;
            Command("use_skill", (skill, _) => Use(skill));
            Command("retry", (_, __) => { game.Restart(); GameSignals.CloseScreens(); PushSoon(); return true; });
            Command("continue", (_, __) => { GameSignals.CloseScreens(); return true; });
            Command("quit", Quit);
            Push();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (game == null) return;
            game.Restarted -= OnRestart;
            if (game.Player == null) return;
            game.Player.HitLanded -= OnDealt;
            game.Player.Damageable.Health.HitTaken -= OnTaken;
        }

        private void OnDealt(HitResult r) => _dealt += r.Total;
        private void OnTaken(Hit h, HitResult r) => _taken += r.Total;
        private void OnRestart() { _dealt = _taken = _seconds = 0; _shown = false; }

        private bool Use(string skill)
        {
            if (game.State != FightState.Fighting) return false;
            string action = skill == "skills.q" ? PlayerInputSource.Attack : skill == "skills.w" ? PlayerInputSource.Jump : skill == "skills.e" ? PlayerInputSource.Dash : null;
            if (action == null) return false;
            input.PressVirtual(action);
            return true;
        }

        protected override void Update()
        {
            bool fighting = game.State == FightState.Fighting;
            if (fighting) _seconds += Time.deltaTime;
            if (GameSignals.HasScreens) time.Paused = fighting && GameSignals.ScreenCoversGame;
            if (!fighting && !_shown && game.SinceEnd >= resultDelay) { _shown = true; Push(); GameSignals.Open("result"); }
            base.Update();
        }

        protected override void Push()
        {
            var p = game.Player;
            var h = p.Damageable.Health;
            Vitals(h.Current, h.Max);
            GameSignals.Set("combat_intensity", game.State != FightState.Fighting ? 0 : game.Boss.Brain.PhaseIndex > 0 ? 0.9 : 0.6);                // music and mixer of Audio Studio follow this name
            GameSignals.Set("run.time", System.Math.Floor(_seconds));
            GameSignals.Set("run.damage", _dealt);
            float dash = p.Body.Motor.DashCooldownLeft;
            GameSignals.Set("player.dodges", new List<Dictionary<string, object>> { Row("dash", ("color", dash > 0 ? "disabled" : "energy")) });
            Skill("q", "slash", 0, 0);
            Skill("w", "arrow_up", 0, 0);
            Skill("e", "dash", dash, p.Body.Config.DashCooldown);

            var boss = game.Boss;
            GameSignals.Set("boss.name", boss.Title);
            GameSignals.Set("boss.hp01", boss.Damageable.Health.Fraction);
            GameSignals.Set("boss.warning", boss.Brain.Step == BossStep.Telegraph);
            GameSignals.Set("boss.phases", Enumerable.Range(0, boss.PhaseCount).Select(i => Row(i.ToString(), ("color", i < boss.Brain.PhaseIndex ? "disabled" : "accent"))).ToList());
            rig.ShakeAmount = GameSignals.Has("settings.shake") && !GameSignals.Flag("settings.shake") ? 0 : 1;
            if (game.State == FightState.Fighting) return;
            GameSignals.Set("result.title", game.State == FightState.Won ? "@result.victory" : "@result.defeat");
            GameSignals.Set("result.sub", boss.Title);
            GameSignals.Set("result.boss_left", boss.Damageable.Health.Fraction);
            GameSignals.Set("result.stats", new List<Dictionary<string, object>> { Stat("@stat.time", Clock(_seconds)), Stat("@stat.dealt", _dealt.ToString("0")), Stat("@stat.taken", _taken.ToString("0")) });
        }
    }
}
