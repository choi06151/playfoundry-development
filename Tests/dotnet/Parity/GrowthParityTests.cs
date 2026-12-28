using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using AIGameStudio.Progression;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

/// <summary>The game must show the numbers that Design Studio balanced. The expected values come from its Python simulator (Tests/parity/make_cases.py).</summary>
public sealed class GrowthParityTests
{
    private static readonly JObject Data = JObject.Parse(File.ReadAllText(Path.Combine(Here(), "cases.json")));
    private static string Here([CallerFilePath] string f = "") => Path.GetDirectoryName(f);
    public static IEnumerable<int> Cases() => Enumerable.Range(0, ((JArray)Data["cases"]).Count);

    [TestCaseSource(nameof(Cases))]
    public void SameNumbersAsTheSimulator(int i)
    {
        var c = Data["cases"][i];
        var def = GrowthJson.Read(Data["growth"].ToString());
        var g = new GrowthGame(def);
        g.Load(new GrowthState { Stage = (int)c["stage"], PrestigePoints = ((BigNum)(double)c["points"]).ToString(), Levels = c["levels"].ToObject<Dictionary<string, int>>() }, System.DateTime.UtcNow);
        void Same(JToken expected, BigNum actual, string what) => Assert.AreEqual((double)expected, actual.ToDouble(), 1e-9 * System.Math.Max(1, System.Math.Abs((double)expected)), what);
        foreach (var s in (JObject)c["stats"]) Same(s.Value, g.Stat(s.Key), s.Key);
        Same(c["dps"], g.Dps((double)c["clicks"]), "damage per second");
        Same(c["income"], g.IdleRate((double)c["clicks"]), "income per second");
        Same(c["hp"], GrowthMath.EnemyHp(def.Stages, g.Stage), "enemy health");
        Same(c["reward"], GrowthMath.EnemyReward(def.Stages, g.Stage), "enemy reward");
        Assert.AreEqual((bool)c["boss"], GrowthMath.IsBoss(def.Stages, g.Stage));
        foreach (var k in (JObject)c["costs"]) Same(k.Value, g.Cost(k.Key), "cost of " + k.Key);
        Same(c["prestige"], GrowthMath.PrestigePoints(def.Prestige, (double)c["lifetime"]), "prestige points");
    }
}

// GrowthJson is engine code only because of this attribute; a stand-in lets the test read the data with the same class that the game uses.
namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)] public sealed class PreserveAttribute : System.Attribute { }
}
