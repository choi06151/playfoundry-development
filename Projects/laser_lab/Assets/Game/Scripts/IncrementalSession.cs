using System;
using System.Collections.Generic;
using System.Linq;
using AIGameStudio.Foundation;
using AIGameStudio.Inventory;
using AIGameStudio.Persistence;
using AIGameStudio.Progression;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace Game
{
    public sealed class PartsData
    {
        public List<string> Slots = new List<string>();
        public List<ItemDef> Items = new List<ItemDef>();
        public List<SynergyDef> Synergies = new List<SynergyDef>();
        public Dictionary<string, string> StartMounted = new Dictionary<string, string>();
        public List<LootEntry> BossDrops = new List<LootEntry>();
        public OverdriveDef Overdrive;
        public List<AchievementDef> Achievements = new List<AchievementDef>();

        public static PartsData Read(string json) => JsonConvert.DeserializeObject<PartsData>(json, new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new SnakeCaseNamingStrategy { ProcessDictionaryKeys = false } },
            Converters = { new StringEnumConverter() },
        });
    }

    public sealed class SaveData
    {
        public GrowthState Growth = new GrowthState();
        public List<ItemInstance> Bag = new List<ItemInstance>();
        public Dictionary<string, ItemInstance> Mounted = new Dictionary<string, ItemInstance>();
        public int LootMisses;
        public ulong RngState, RngInc;
        public AchievementState Achievements = new AchievementState();
    }

    /// <summary>
    /// The whole game without graphics: growth, laser parts, enemy health, saving. The scene only shows it and forwards input, so tests and a balance
    /// check can play hours of it in a moment.
    /// </summary>
    public sealed class IncrementalSession : ITickable, IDisposable
    {
        public const string Slot = "main";
        private readonly SaveStore<SaveData> _saves;
        private readonly IClock _clock;
        private readonly AutoSave _auto;
        private readonly LootTable _loot;
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>();     // to count how many levels one purchase added
        private Rng _rng;
        private float _pulse, _spawnWait, _bossLeft;

        public GrowthGame Growth { get; }
        public ItemCatalog Catalog { get; }
        public Bag Bag { get; }
        public Loadout Laser { get; }
        public StatSheet LaserStats { get; } = new StatSheet().Base("damage", 1).Base("rate", 1).Base("beams", 1);
        public BigNum OfflineReward { get; }
        public Overdrive Overdrive { get; }
        public Achievements Achievements { get; }
        public LoadStatus LoadStatus { get; }

        public BigNum EnemyHealth { get; private set; }
        public BigNum EnemyMaxHealth { get; private set; }
        public bool EnemyAlive => EnemyHealth.Sign > 0;
        public bool IsBoss => GrowthMath.IsBoss(Growth.Def.Stages, Growth.Stage);
        public float BossTimeLeft => _bossLeft;

        /// <summary>Damage and whether it was critical.</summary>
        public event Action<BigNum, bool> Pulsed;
        public event Action EnemySpawned, EnemyDied, BossFailed;
        public event Action<ItemDef> PartDropped;

        public IncrementalSession(GrowthDef growth, PartsData parts, SaveStore<SaveData> saves, IClock clock, ulong seed)
        {
            if (growth.Stages == null) throw new ArgumentException("this game needs 'stages' in the growth data");
            _saves = saves; _clock = clock;
            Growth = new GrowthGame(growth);
            Catalog = new ItemCatalog(parts.Items);
            Bag = new Bag(Catalog, 60);
            Laser = new Loadout(Catalog, LaserStats, parts.Slots, parts.Synergies);
            _loot = new LootTable(parts.BossDrops);
            Overdrive = new Overdrive(parts.Overdrive);
            Achievements = new Achievements(parts.Achievements);
            _rng = new Rng(seed);
            _auto = new AutoSave(Save, 10);

            var loaded = saves.Load(Slot);
            LoadStatus = loaded.Status;
            if (loaded.HasData)
            {
                Bag.Load(loaded.Data.Bag);
                foreach (var orphan in Laser.Load(loaded.Data.Mounted)) Bag.Add(orphan.DefId, orphan.Count);
                _loot.Misses = loaded.Data.LootMisses;
                _rng = Rng.Restore((loaded.Data.RngState, loaded.Data.RngInc));
                OfflineReward = Growth.Load(loaded.Data.Growth, clock.UtcNow);
                Achievements.Load(loaded.Data.Achievements);
            }
            else
                foreach (var m in parts.StartMounted)
                {
                    Bag.Add(m.Value);
                    string problem = Laser.Mount(Bag, Bag.Items.First(i => i.DefId == m.Value).InstanceId, m.Key);
                    if (problem != null) throw new ArgumentException($"start_mounted {m.Key}: {problem}");
                }
            SnapshotLevels();
            Achievements.ReachStage(Growth.Stage);
            Growth.StageChanged += _ => Achievements.ReachStage(Growth.Stage);
            Growth.Purchased += (id, _) => { CountUpgrades(id); _auto.MarkDirty(); };
            Laser.Changed += _auto.MarkDirty;
            Spawn();
        }

        public BigNum PulseDamage => Growth.Stat("power") * Growth.Stat("attack") * LaserStats["damage"] * Math.Max(1, Math.Round(LaserStats["beams"]));
        public double PulsesPerSecond => Growth.Stat("attack_speed").ToDouble() * LaserStats["rate"] * Overdrive.RateMultiplier;

        /// <summary>Only the player's button calls this. Does nothing unless the heat is full.</summary>
        public bool StartOverdrive() => Overdrive.TryStart();

        public void Tick(float dt)
        {
            Growth.Tick(dt);
            _auto.Tick(dt);
            // A long frame is cut where the overdrive or the overheat ends, so neither lasts longer than its data says.
            do
            {
                float step = Overdrive.Step(dt);
                Fight(step);
                Overdrive.Tick(step);
                dt -= step;
            }
            while (dt > 0);
        }

        private void Fight(float dt)
        {
            if (!EnemyAlive)
            {
                if ((_spawnWait -= dt) <= 0) Spawn();
                return;
            }
            if (IsBoss && Growth.Def.Stages.BossTimeLimitS.HasValue && (_bossLeft -= dt) <= 0)
            {
                Growth.BossFailed();
                EnemyHealth = BigNum.Zero;
                BossFailed?.Invoke();
                Spawn();
                return;
            }
            _pulse += dt * (float)Math.Min(1000, PulsesPerSecond);
            int pulses = (int)_pulse;
            _pulse -= pulses;
            for (int i = 0; i < Math.Min(pulses, 50) && EnemyAlive; i++) Pulse();
        }

        private void Pulse()
        {
            bool crit = _rng.Chance(Growth.Stat("crit_chance").ToDouble());
            var damage = PulseDamage * (crit ? Growth.Stat("crit_mult") : BigNum.One);
            EnemyHealth = BigNum.Max(0, EnemyHealth - damage);
            Overdrive.OnPulse();
            Pulsed?.Invoke(damage, crit);
            if (EnemyAlive) return;
            bool boss = IsBoss;
            Growth.EnemyKilled();
            Achievements.AddKill();
            _auto.MarkDirty();
            EnemyDied?.Invoke();
            _spawnWait = (float)Growth.Def.Stages.KillOverheadS;
            if (!boss) return;
            var drop = _loot.Roll(_rng);
            if (drop.count > 0 && Bag.Add(drop.item, drop.count) == 0) PartDropped?.Invoke(Catalog[drop.item]);
        }

        private void Spawn()
        {
            EnemyMaxHealth = EnemyHealth = GrowthMath.EnemyHp(Growth.Def.Stages, Growth.Stage);
            _bossLeft = (float)(Growth.Def.Stages.BossTimeLimitS ?? 0);
            EnemySpawned?.Invoke();
        }

        /// <summary>Mounts the first unused part that fits an empty socket. A placeholder until UI Studio delivers a parts screen.</summary>
        public string MountFirstFitting()
        {
            foreach (var path in Laser.OpenPaths())
            {
                if (Laser[path] != null) continue;
                var part = Bag.Items.FirstOrDefault(i => Catalog[i.DefId].Slot == Loadout.SlotName(path));
                if (part != null && Laser.Mount(Bag, part.InstanceId, path) == null) return part.DefId;
            }
            return null;
        }

        public bool Prestige()
        {
            if (!Growth.TryPrestige()) return false;
            SnapshotLevels();
            Overdrive.Reset();
            Spawn();
            Save();
            return true;
        }

        /// <summary>Pays the reward of a completed achievement once, and saves at once.</summary>
        public bool ClaimAchievement(string id)
        {
            if (!Achievements.TryClaim(id, out double reward)) return false;
            Growth.Gain(new BigNum(reward, 0));
            Save();
            return true;
        }

        private void SnapshotLevels()
        {
            foreach (var u in Growth.Def.Upgrades) _levels[u.Id] = Growth.Level(u.Id);
        }

        private void CountUpgrades(string id)
        {
            int level = Growth.Level(id);
            _levels.TryGetValue(id, out int before);
            _levels[id] = level;
            Achievements.AddUpgrades(level - before);
        }

        public void Save()
        {
            var rng = _rng.Save();
            _saves.Save(Slot, new SaveData
            {
                Growth = Growth.Save(_clock.UtcNow), Bag = Bag.Items.ToList(), Mounted = Laser.Mounted.ToDictionary(p => p.Key, p => p.Value),
                LootMisses = _loot.Misses, RngState = rng.state, RngInc = rng.inc, Achievements = Achievements.State,
            });
        }

        public void Dispose() => Save();
    }
}
