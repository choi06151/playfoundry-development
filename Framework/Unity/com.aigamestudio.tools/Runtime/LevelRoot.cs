using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>Root of a level that came from World Studio. Game code asks it for positions instead of searching by name.</summary>
    public sealed class LevelRoot : MonoBehaviour
    {
        public string LevelName, MapType, ContentHash;
        public Vector3 Spawn, Goal;

        public List<LevelMarker> Markers(string kind)
        {
            var r = new List<LevelMarker>();
            foreach (var m in GetComponentsInChildren<LevelMarker>()) if (m.Kind == kind) r.Add(m);
            return r;
        }
    }
}
