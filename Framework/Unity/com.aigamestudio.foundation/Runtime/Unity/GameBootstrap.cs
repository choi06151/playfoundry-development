using System.Threading;
using UnityEngine;

namespace AIGameStudio.Foundation
{
    /// <summary>
    /// The one place of a scene where services are created and wired. Runs before other scripts; Update ticks the services and OnDestroy disposes them.
    /// Small games can hold their rules directly in the subclass.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public abstract class GameBootstrap : MonoBehaviour
    {
        public ServiceHost Services { get; private set; }

        protected abstract void Compose(ServiceHost services);
        protected virtual void OnStarted() { }

        protected virtual void Awake()
        {
            Services = new ServiceHost();
            Compose(Services);
            Services.Start();
            OnStarted();
        }

        protected virtual void Update() => Services.Tick(Time.deltaTime);
        protected virtual void OnDestroy() => Services?.Dispose();
    }

    public static class SceneFlow
    {
        /// <summary>Loads a scene and reports 0..1. Cancelling stops the waiting, not the load: Unity cannot abort a scene load.</summary>
        public static async Awaitable Load(string scene, System.Action<float> progress = null, CancellationToken cancel = default)
        {
            var op = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(scene);
            if (op == null) throw new System.ArgumentException($"scene '{scene}' is not in the build settings");
            while (!op.isDone)
            {
                progress?.Invoke(Mathf.Clamp01(op.progress / 0.9f));
                await Awaitable.NextFrameAsync(cancel);
            }
            progress?.Invoke(1);
        }
    }
}
