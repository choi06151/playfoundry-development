using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace AIGameStudio.Signals.Tests
{
    public class SignalTests
    {
        private readonly List<string> _log = new List<string>();
        private void Log(string key, object value) => _log.Add(key);

        [SetUp] public void Open() { GameSignals.Reset(); _log.Clear(); GameSignals.Changed += Log; }
        [TearDown] public void Close() { GameSignals.Changed -= Log; GameSignals.Reset(); }

        private static List<Dictionary<string, object>> Rows(double cost) => new List<Dictionary<string, object>> { new Dictionary<string, object> { ["id"] = "a", ["cost"] = cost, ["level"] = 3 } };

        [Test] public void EqualValues_AreNotSentAgain()
        {
            GameSignals.Set("wallet.gold", 5); GameSignals.Set("wallet.gold", 5.0); GameSignals.Set("wallet.gold", 6);
            GameSignals.Set("list", Rows(1)); GameSignals.Set("list", Rows(1)); GameSignals.Set("list", Rows(2));
            CollectionAssert.AreEqual(new[] { "wallet.gold", "wallet.gold", "list", "list" }, _log);
            Assert.AreEqual(6, GameSignals.Number("wallet.gold")); Assert.AreEqual(3.0, GameSignals.Rows("list")[0]["level"], "integers become numbers of one kind");
        }

        [Test] public void InfiniteNumbers_AreLimited()
        {
            GameSignals.Set("x", double.PositiveInfinity); Assert.AreEqual(1e300, GameSignals.Number("x"));
            GameSignals.Set("x", double.NaN); Assert.AreEqual(0, GameSignals.Number("x"));
        }

        [Test] public void Commands_AnswerAndLeave()
        {
            Func<string, string, bool> old = (_, __) => false, now = (a, i) => a == "2" && i == "row";
            GameSignals.Handle("buy", old); GameSignals.Handle("buy", now);
            GameSignals.Unhandle("buy", old);
            Assert.IsTrue(GameSignals.Send("buy", "2", "row"), "the owner that left must not take the new handler with it");
            Assert.IsFalse(GameSignals.Send("buy"));
            GameSignals.Unhandle("buy", now);
            LogAssert.Expect(LogType.Warning, "[Signals] the game has no command 'buy'");
            Assert.IsFalse(GameSignals.Send("buy", "2", "row"));
        }

        [Test] public void WhatScreensWrite_IsNotTheGames()
        {
            using var log = new SignalRecorder();
            GameSignals.ScreenKeys.Add("ship.slot"); GameSignals.Set("ship.slot", "@slot.lens"); GameSignals.Set("settings.language", "@lang.name"); GameSignals.Set("result.title", "@result.victory");
            CollectionAssert.AreEquivalent(new[] { "state 'result.title' happened but is not declared", "text '@result.victory' happened but is not declared" }, log.Differences(SignalManifest.Read("{}")));
        }

        [Test] public void Cues_AreRemembered_WithoutAListener() { GameSignals.Cue("combat.enemy.destroy"); CollectionAssert.Contains(GameSignals.CuesSeen, "combat.enemy.destroy"); }
    }
}
