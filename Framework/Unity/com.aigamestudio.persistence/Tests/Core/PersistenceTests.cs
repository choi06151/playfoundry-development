using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace AIGameStudio.Persistence.Tests
{
    public class PersistenceTests
    {
        private static SaveStore<string> Store(ISaveFiles f, int version = 1) => new SaveStore<string>(f, version, s => s, s => s);

        [Test] public void SaveLoad_AndSlotsAreSeparate()
        {
            var s = Store(new MemoryFiles()); Assert.AreEqual(LoadStatus.NotFound, s.Load("a").Status);
            s.Save("a", "one"); s.Save("b", "둘"); Assert.AreEqual("one", s.Load("a").Data); Assert.AreEqual("둘", s.Load("b").Data);
            s.Delete("a"); Assert.IsFalse(s.Exists("a")); Assert.Throws<ArgumentException>(() => s.Save("../x", ""));
        }

        [TestCase("write", "s.tmp")] [TestCase("copy", "s.bak")] [TestCase("move", "s.save")]
        public void CrashAtAnyStep_KeepsTheLastCompleteSave(string op, string file)
        {
            var f = new MemoryFiles(); var s = Store(f); s.Save("s", "first"); s.Save("s", "second");
            f.FailOn = (o, n) => o == op && n == file; Assert.Throws<IOException>(() => s.Save("s", "third")); f.FailOn = null;
            var r = s.Load("s"); Assert.AreEqual(LoadStatus.Ok, r.Status); Assert.AreEqual("second", r.Data);
            s.Save("s", "fourth"); Assert.AreEqual("fourth", s.Load("s").Data);
        }

        [Test] public void DamagedFile_UsesBackup_AndDoesNotOverwriteIt()
        {
            var f = new MemoryFiles(); var s = Store(f); s.Save("s", "first"); s.Save("s", "second");
            f.Files["s.save"] = f.Files["s.save"].Replace("second", "secont");
            var r = s.Load("s"); Assert.AreEqual(LoadStatus.RecoveredFromBackup, r.Status); Assert.AreEqual("first", r.Data); StringAssert.Contains("checksum", r.Problem);
            string backup = f.Files["s.bak"]; s.Save("s", "third"); Assert.AreEqual(backup, f.Files["s.bak"]);
            f.Files["s.save"] = ""; f.Files["s.bak"] = "junk"; Assert.AreEqual(LoadStatus.Corrupt, s.Load("s").Status);
        }

        [Test] public void MigratesOldVersions_AndRefusesNewerOnes()
        {
            var f = new MemoryFiles(); Store(f, 1).Save("s", "v1");
            var s3 = Store(f, 3).Migrate(1, b => b + ">2").Migrate(2, b => b + ">3"); Assert.AreEqual("v1>2>3", s3.Load("s").Data);
            s3.Save("s", "new"); Assert.AreEqual(LoadStatus.TooNew, Store(f, 2).Load("s").Status);
            Store(f, 1).Save("q", "x"); var missing = Store(f, 2).Load("q"); Assert.AreEqual(LoadStatus.Corrupt, missing.Status); StringAssert.Contains("no migration", missing.Problem);
        }

        [Test] public void RealDisk()
        {
            string dir = Path.Combine(Path.GetTempPath(), "aigs_" + Guid.NewGuid().ToString("N"));
            try
            {
                var s = Store(new DiskFiles(dir)); s.Save("s", "a"); s.Save("s", "b"); Assert.AreEqual("b", s.Load("s").Data);
                Assert.AreEqual(2, Directory.GetFiles(dir).Length); File.WriteAllText(Directory.GetFiles(dir).First(p => p.EndsWith(".save")), "");
                Assert.AreEqual("a", s.Load("s").Data);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test] public void AutoSave_OnlyWhenDirty_AndAtMostOncePerInterval()
        {
            int n = 0; var a = new AutoSave(() => n++, 10); a.Tick(100); Assert.AreEqual(0, n); a.MarkDirty(); a.Tick(0); Assert.AreEqual(1, n);
            a.MarkDirty(); a.Tick(5); Assert.AreEqual(1, n); a.Now(); Assert.AreEqual(2, n);
        }
    }
}
