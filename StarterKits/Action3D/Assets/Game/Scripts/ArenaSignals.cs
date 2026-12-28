using System.Collections.Generic;
using AIGameStudio.Combat;
using AIGameStudio.Gameplay;
using AIGameStudio.Signals;
using UnityEngine;

namespace Game
{
    /// <summary>Tells the arena's state to whoever shows it and carries out the commands of screens. Assets/Game/Data/signals.json lists all of it.</summary>
    public sealed class ArenaSignals : SignalSource
    {
        [SerializeField] private ArenaGame game;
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
            Command("use_skill", (skill, _) => Use(skill));
            Command("retry", (_, __) => { game.Restart(); GameSignals.CloseScreens(); PushSoon(); return true; });
            Command("continue", (_, __) => { GameSignals.CloseScreens(); return true; });
            Command("quit", Quit);
            game.Restarted += OnRestart;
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
            if (game.State != ArenaState.Fighting) return false;
            string action = skill == "skills.q" ? PlayerInputSource.Attack : skill == "skills.w" ? PlayerInputSource.Skill : skill == "skills.e" ? PlayerInputSource.Dash : skill == "skills.r" ? PlayerInputSource.Jump : null;
            if (action == null) return false;
            input.PressVirtual(action);
            return true;
        }

        protected override void Update()
        {
            bool fighting = game.State == ArenaState.Fighting;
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
            GameSignals.Set("wave.index", game.Waves.Wave);
            GameSignals.Set("wave.total", game.WaveCount);
            GameSignals.Set("enemies.alive", game.Waves.Alive);
            GameSignals.Set("combat_intensity", game.State == ArenaState.Fighting ? Mathf.Min(1, game.Waves.Alive * 0.15f) : 0);                // music and mixer of Audio Studio follow this name
            GameSignals.Set("run.time", System.Math.Floor(_seconds));
            GameSignals.Set("run.damage", _dealt);
            float dash = p.Body.DashCooldownLeft;
            GameSignals.Set("player.dodges", new List<Dictionary<string, object>> { Row("dash", ("color", dash > 0 ? "disabled" : "energy")) });
            Skill("q", "slash", 0, 0);
            Skill("w", "nova", p.Skills.CooldownLeft(game.Skill.SkillId), game.Skill.Cooldown);
            Skill("e", "dash", dash, p.Body.Config.DashCooldown);
            Skill("r", "arrow_up", 0, 0);
            rig.ShakeAmount = GameSignals.Has("settings.shake") && !GameSignals.Flag("settings.shake") ? 0 : 1;
            if (game.State == ArenaState.Fighting) return;
            GameSignals.Set("result.title", game.State == ArenaState.Won ? "@result.victory" : "@result.defeat");
            GameSignals.Set("result.sub", $"{game.Waves.Wave} / {game.WaveCount}");
            GameSignals.Set("result.stats", new List<Dictionary<string, object>> { Stat("@stat.time", Clock(_seconds)), Stat("@stat.dealt", _dealt.ToString("0")), Stat("@stat.taken", _taken.ToString("0")) });
        }
    }
}
