using System.Collections.Generic;
using UnityEngine;

namespace AIGameStudio.Signals
{
    /// <summary>Screens or sounds of another studio in this scene. A game's play test asks them whether they really work, without knowing who made them.</summary>
    public interface ISignalDelivery
    {
        /// <summary>What a player would notice right now. Empty when everything works.</summary>
        IEnumerable<string> Problems();
    }

    public static class SignalDeliveries
    {
        /// <summary>Problems of everything delivered into the loaded scenes. Also empty when nothing was delivered.</summary>
        public static List<string> Problems()
        {
            var all = new List<string>();
            foreach (var b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)) if (b is ISignalDelivery d) all.AddRange(d.Problems());
            return all;
        }
    }
}
