using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AIGameStudio.Tools.Tests
{
    public class SceneAssemblerTests
    {
        private const string Dir = "Assets/AIGSTestTemp";

        [TearDown] public void Clean() { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene); AssetDatabase.DeleteAsset(Dir); }

        private static JObject Spec(string objects, string prefabs = "[]") => JObject.Parse(
            $"{{\"scene_name\":\"T\",\"path\":\"{Dir}/T.unity\",\"in_build\":false,\"prefabs\":{prefabs},\"objects\":{objects}}}");

        private static JObject Assemble(JObject s) => JObject.FromObject(SceneAssembler.Assemble(s));
        private static GameObject[] Marked() => Object.FindObjectsByType<AssembledObject>(FindObjectsSortMode.None).Select(a => a.gameObject).ToArray();

        private const string Base = @"[{""id"":""cam"",""components"":{""Camera"":{""orthographic"":true,""orthographicSize"":7}}},
            {""id"":""box"",""primitive"":""Cube"",""position"":[1,2,3],""components"":{""Rigidbody"":{""mass"":4},""HingeJoint"":{""m_ConnectedBody"":""@other:Rigidbody""}},""children"":[{""id"":""child"",""position"":[0,1,0]}]},
            {""id"":""other"",""components"":{""Rigidbody"":{""isKinematic"":true}}}]";

        [Test] public void Assemble_SetsFieldsAndReferences()
        {
            var r = Assemble(Spec(Base));
            Assert.AreEqual(4, (int)r["created"]); Assert.IsEmpty(r["problems"]);
            var box = Marked().Single(g => g.name == "box");
            Assert.AreEqual(new Vector3(1, 2, 3), box.transform.position); Assert.AreEqual(4, box.GetComponent<Rigidbody>().mass);
            Assert.AreEqual("other", box.GetComponent<HingeJoint>().connectedBody.name);
            Assert.AreEqual(7, Object.FindFirstObjectByType<Camera>().orthographicSize);
        }

        [Test] public void AssembleTwice_AddsNothing_KeepsHandMadeObjects_RemovesOrphans()
        {
            Assemble(Spec(Base));
            new GameObject("HandMade"); EditorSceneManager.SaveOpenScenes();
            var r = Assemble(Spec(Base));
            Assert.AreEqual(0, (int)r["created"]); Assert.AreEqual(4, (int)r["updated"]); Assert.AreEqual(4, Marked().Length); Assert.IsNotNull(GameObject.Find("HandMade"));
            r = Assemble(Spec(@"[{""id"":""cam"",""components"":{""Camera"":{}}}]"));
            Assert.AreEqual(1, Marked().Length); Assert.IsNotNull(GameObject.Find("HandMade"));
        }

        [Test] public void Prefab_KeepsInstancesAcrossRebuild()
        {
            string prefabs(int hp) => $"[{{\"path\":\"{Dir}/P.prefab\",\"primitive\":\"Sphere\",\"components\":{{\"Rigidbody\":{{\"mass\":{hp}}}}}}}]";
            string objects = $"[{{\"id\":\"cam\",\"components\":{{\"Camera\":{{}}}}}},{{\"id\":\"e1\",\"prefab\":\"{Dir}/P.prefab\",\"position\":[5,0,0]}},{{\"id\":\"e2\",\"prefab\":\"{Dir}/P.prefab\"}}]";
            Assemble(Spec(objects, prefabs(2)));
            var r = Assemble(Spec(objects, prefabs(9)));
            Assert.AreEqual(0, (int)r["created"], r.ToString());
            Assert.AreEqual(9, GameObject.Find("e1").GetComponent<Rigidbody>().mass); Assert.AreEqual(5, GameObject.Find("e1").transform.position.x);
            Assert.AreEqual(2, Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None).Length);
        }

        [TestCase(@"[{""id"":""a"",""components"":{""NoSuchThing"":{}}}]", "NoSuchThing")]
        [TestCase(@"[{""id"":""a"",""components"":{""Rigidbody"":{""masss"":1}}}]", "masss")]
        [TestCase(@"[{""id"":""a""},{""id"":""a""}]", "used twice")]
        [TestCase(@"[{""id"":""a"",""components"":{""HingeJoint"":{""m_ConnectedBody"":""@gone:Rigidbody""}}}]", "gone")]
        public void BadSpec_NamesTheProblem(string objects, string expected) => StringAssert.Contains(expected, Assert.Throws<StudioException>(() => Assemble(Spec(objects))).Message);

        [Test] public void PathsOutsideAssetsAreRefused() => Assert.Throws<StudioException>(() => Util.Asset("Assets/../../x"));
    }
}
