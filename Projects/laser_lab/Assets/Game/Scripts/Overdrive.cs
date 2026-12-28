using System;

namespace Game
{
    /// <summary>Numbers of the overdrive skill, read from the "overdrive" block of the parts data.</summary>
    public sealed class OverdriveDef
    {
        public double MaxHeat, HeatPerPulse, DurationSeconds, RateMultiplier, OverheatSeconds, OverheatRateMultiplier;
    }

    public enum OverdriveState { Charging, Ready, Active, Overheated }

    /// <summary>Heat and timers of the overdrive. Only the session changes it, and none of it is saved.</summary>
    public sealed class Overdrive
    {
        private const double Tolerance = 1e-5;       // float frame times do not add up to exactly the duration
        private readonly OverdriveDef _def;          // null: the data has no overdrive
        private bool _active, _overheated;
        private double _left;

        public double Heat { get; private set; }
        public double MaxHeat => _def?.MaxHeat ?? 0;
        /// <summary>Seconds left of the overdrive or the overheat, otherwise 0.</summary>
        public double TimeLeft => _left;
        public OverdriveState State =>
            _active ? OverdriveState.Active :
            _overheated ? OverdriveState.Overheated :
            _def != null && Heat >= _def.MaxHeat ? OverdriveState.Ready : OverdriveState.Charging;
        public double RateMultiplier => _active ? _def.RateMultiplier : _overheated ? _def.OverheatRateMultiplier : 1;

        public Overdrive(OverdriveDef def)
        {
            if (def != null && (def.MaxHeat <= 0 || def.HeatPerPulse <= 0 || def.DurationSeconds <= 0 || def.RateMultiplier <= 0
                                || def.OverheatSeconds <= 0 || def.OverheatRateMultiplier <= 0))
                throw new ArgumentException("every number in 'overdrive' must be above 0");
            _def = def;
        }

        internal bool TryStart()
        {
            if (State != OverdriveState.Ready) return false;
            _active = true;
            _left = _def.DurationSeconds;
            return true;
        }

        internal void OnPulse()
        {
            if (_def == null || _active || _overheated) return;
            Heat = Math.Min(_def.MaxHeat, Heat + _def.HeatPerPulse);
        }

        /// <summary>The part of a frame that runs with the current multiplier.</summary>
        internal float Step(float dt) => _active || _overheated ? Math.Min(dt, (float)_left) : dt;

        internal void Tick(float dt)
        {
            if (!_active && !_overheated) return;
            _left -= dt;
            if (_left > Tolerance)
            {
                if (_active) Heat = _def.MaxHeat * _left / _def.DurationSeconds;
                return;
            }
            if (_active)
            {
                _active = false;
                _overheated = true;
                _left = _def.OverheatSeconds;
                Heat = 0;
            }
            else
            {
                _overheated = false;
                _left = 0;
            }
        }

        internal void Reset()
        {
            _active = _overheated = false;
            _left = 0;
            Heat = 0;
        }
    }
}
