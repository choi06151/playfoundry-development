using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>
    /// Lets automation look at a finished build: "-aigsScreenshot file.png" saves the screen after a few seconds. Without the argument nothing is created.
    /// </summary>
    public sealed class PlayerProbe : MonoBehaviour
    {
        private string _file;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            if (Application.isEditor || Application.platform == RuntimePlatform.WebGLPlayer) return;
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-aigsScreenshot");
            if (i < 0 || i + 1 >= args.Length) return;
            var probe = new GameObject("PlayerProbe").AddComponent<PlayerProbe>();
            probe._file = args[i + 1];
            DontDestroyOnLoad(probe.gameObject);
        }

        private IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(3);
            yield return new WaitForEndOfFrame();
            var t = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(_file, t.EncodeToPNG());
            Destroy(t);
        }
    }
}
