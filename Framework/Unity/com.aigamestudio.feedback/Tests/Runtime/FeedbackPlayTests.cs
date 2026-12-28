using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace AIGameStudio.Feedback.PlayTests
{
    public class FeedbackPlayTests
    {
        private GameObject _go;
        [SetUp] public void Make() => _go = new GameObject("fx");
        [TearDown] public void Clean() { Object.Destroy(_go); }

        [UnityTest] public IEnumerator ScreenFlash_ShowsAndGoesAway()
        {
            var f = _go.AddComponent<ScreenFlash>();
            f.Flash(Color.red, 0, 0.05f, 0.05f);
            Assert.Greater(f.Alpha, 0.3f);
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.AreEqual(0, f.Alpha);
        }

        [UnityTest] public IEnumerator MaterialPulse_RemovesItsBlock()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.transform.SetParent(_go.transform);
            var p = cube.AddComponent<MaterialPulse>(); var r = cube.GetComponent<Renderer>();
            p.Play("_BaseColor", Color.white, Color.red, new Pulse(0, 0.05f, 0.05f));
            Assert.IsTrue(r.HasPropertyBlock());
            yield return new WaitForSeconds(0.3f);
            Assert.IsFalse(p.Playing); Assert.IsFalse(r.HasPropertyBlock());
        }

        [UnityTest] public IEnumerator VfxBoard_ReusesEffects()
        {
            var prefab = new GameObject("spark", typeof(ParticleSystem)); prefab.transform.SetParent(_go.transform);
            var board = _go.AddComponent<VfxBoard>(); board.Register("hit", prefab, 0.05f);
            Assert.IsFalse(board.Play("unknown", Vector3.zero));
            Assert.IsTrue(board.Play("hit", Vector3.one)); Assert.AreEqual(1, board.Active);
            yield return new WaitForSeconds(0.2f);
            Assert.AreEqual(0, board.Active);
            int children = _go.transform.childCount;
            board.Play("hit", Vector3.zero);
            Assert.AreEqual(children, _go.transform.childCount, "the returned effect was taken again");
        }

        [UnityTest] public IEnumerator Trajectory_EndsOnTheGround()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.transform.SetParent(_go.transform);
            floor.transform.position = new Vector3(0, -0.5f, 0); floor.transform.localScale = new Vector3(100, 1, 100);
            var t = _go.AddComponent<TrajectoryPreview>();
            yield return new WaitForFixedUpdate();
            var end = t.Show(new Vector3(0, 1, 0), new Vector3(4, 2, 0), new Vector3(0, -10, 0), out bool hit);
            Assert.IsTrue(hit); Assert.AreEqual(0, end.y, 0.01f); Assert.Greater(end.x, 1.5f);
        }
    }
}
