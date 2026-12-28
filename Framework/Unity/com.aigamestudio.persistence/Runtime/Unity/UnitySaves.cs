using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace AIGameStudio.Persistence
{
    public static class UnitySaves
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void AIGS_SyncFiles();
#endif
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };

        /// <summary>
        /// JSON saves under persistentDataPath/saves. With IL2CPP stripping keep the saved types: put [Preserve] on them or list them in link.xml.
        /// </summary>
        public static SaveStore<T> Create<T>(int version, string folder = "saves")
        {
            var files = new DiskFiles(Path.Combine(Application.persistentDataPath, folder));
#if UNITY_WEBGL && !UNITY_EDITOR
            files.Flushed = AIGS_SyncFiles;
#endif
            return new SaveStore<T>(files, version, d => JsonConvert.SerializeObject(d, Settings), s => JsonConvert.DeserializeObject<T>(s, Settings));
        }
    }
}
