using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEngine.Scripting;

[assembly: Preserve]

namespace AIGameStudio.Progression
{
    /// <summary>Reads Design Studio's growth simulation input (snake_case JSON). Simulation-only fields such as players and seed are ignored.</summary>
    public static class GrowthJson
    {
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new SnakeCaseNamingStrategy { ProcessDictionaryKeys = false } },
            NullValueHandling = NullValueHandling.Ignore,
        };

        /// <summary>Accepts the growth object itself or a game_spec.json that has it under simulations.growth.</summary>
        public static GrowthDef Read(string json)
        {
            var root = JObject.Parse(json);
            var growth = root["simulations"]?["growth"] ?? root;
            if (growth["upgrades"] == null) throw new JsonException("the JSON has no 'upgrades'");
            return JsonConvert.DeserializeObject<GrowthDef>(growth.ToString(Formatting.None), Settings);
        }
    }
}
