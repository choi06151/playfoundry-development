using System.Collections.Generic;
using AIGameStudio.Combat;
using AIGameStudio.Goals;
using AIGameStudio.Inventory;
using AIGameStudio.Runs;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace Game
{
    public sealed class PlayerData { public double Health = 100, Damage = 10, Rate = 3, Speed = 5, Shots = 1, Pierce; }
    public sealed class EnemyData { public double Health = 20, Speed = 2, Damage = 8, Scale = 1; }

    public sealed class RunData
    {
        public RunDef Run;
        public PlayerData Player = new PlayerData();
        public List<SkillDef> Skills = new List<SkillDef>();
        public Dictionary<string, EnemyData> Enemies = new Dictionary<string, EnemyData>();
        /// <summary>Room kind to enemy kinds and counts.</summary>
        public Dictionary<string, Dictionary<string, int>> Rooms = new Dictionary<string, Dictionary<string, int>>();
        public double FloorHealthGrowth = 1.2;
        public List<ItemDef> Relics = new List<ItemDef>();

        public static RunData Read(string json) => JsonConvert.DeserializeObject<RunData>(json, new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new SnakeCaseNamingStrategy { ProcessDictionaryKeys = false } },
            Converters = { new StringEnumConverter() },
            ObjectCreationHandling = ObjectCreationHandling.Replace,       // otherwise the default perk rooms are added to the ones in the file
        });
    }

    public sealed class SaveData
    {
        /// <summary>Null between runs.</summary>
        public RunState Run;
        public double Health;
        public List<string> Relics = new List<string>();
        public GoalState Goals = new GoalState();
    }
}
