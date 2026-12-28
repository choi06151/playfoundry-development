using System;
using AIGameStudio.Foundation;
using AIGameStudio.Persistence;
using AIGameStudio.Progression;
using UnityEngine;

namespace Game
{
    /// <summary>Scene entry point: reads the data, creates the session, saves on pause and quit.</summary>
    public sealed class IncrementalGame : GameBootstrap
    {
        /// <summary>Tests set this to keep the player's real save untouched.</summary>
        public static Func<SaveStore<SaveData>> SaveFactory = () => UnitySaves.Create<SaveData>(1);
        public static IClock Clock = new SystemClock();

        [SerializeField] private TextAsset growthData;
        [SerializeField] private TextAsset partsData;
        [SerializeField] private int seed = 12345;

        public IncrementalSession Session { get; private set; }

        protected override void Compose(ServiceHost services) =>
            Session = services.Add(new IncrementalSession(GrowthJson.Read(growthData.text), PartsData.Read(partsData.text), SaveFactory(), Clock, (ulong)seed));

        private void OnApplicationPause(bool paused) { if (paused) Session?.Save(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Session?.Save(); }        // WebGL gets no quit event when a tab closes
    }
}
