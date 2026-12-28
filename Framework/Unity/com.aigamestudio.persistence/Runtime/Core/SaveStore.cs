using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AIGameStudio.Persistence
{
    /// <summary>Where the bytes go. Disk for players, memory for tests, something else for cloud saves.</summary>
    public interface ISaveFiles
    {
        bool Exists(string name);
        string Read(string name);
        /// <summary>Must be complete before it returns.</summary>
        void Write(string name, string text);
        /// <summary>Replaces <paramref name="to"/> in one step.</summary>
        void Move(string from, string to);
        void Copy(string from, string to);
        void Delete(string name);
    }

    public sealed class DiskFiles : ISaveFiles
    {
        private readonly string _dir;
        /// <summary>Called after each change. WebGL needs it to flush its virtual file system to IndexedDB.</summary>
        public Action Flushed;
        public DiskFiles(string dir) { _dir = dir; Directory.CreateDirectory(dir); }
        private string P(string n) => Path.Combine(_dir, n);
        public bool Exists(string n) => File.Exists(P(n));
        public string Read(string n) => File.ReadAllText(P(n), Encoding.UTF8);
        public void Write(string n, string text)
        {
            using (var f = new FileStream(P(n), FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var b = Encoding.UTF8.GetBytes(text);
                f.Write(b, 0, b.Length);
                f.Flush(true);
            }
            Flushed?.Invoke();
        }
        public void Move(string from, string to)
        {
            if (File.Exists(P(to))) File.Replace(P(from), P(to), null); else File.Move(P(from), P(to));
            Flushed?.Invoke();
        }
        public void Copy(string from, string to) { File.Copy(P(from), P(to), true); Flushed?.Invoke(); }
        public void Delete(string n) { File.Delete(P(n)); Flushed?.Invoke(); }
    }

    public sealed class MemoryFiles : ISaveFiles
    {
        public readonly Dictionary<string, string> Files = new Dictionary<string, string>();
        /// <summary>Throws before the given operation, to test a crash in the middle of saving.</summary>
        public Func<string, string, bool> FailOn;
        private void Check(string op, string n) { if (FailOn != null && FailOn(op, n)) throw new IOException($"simulated crash: {op} {n}"); }
        public bool Exists(string n) => Files.ContainsKey(n);
        public string Read(string n) => Files[n];
        public void Write(string n, string t) { if (FailOn != null && FailOn("write", n)) { Files[n] = t.Substring(0, t.Length / 2); throw new IOException("simulated crash while writing"); } Files[n] = t; }
        public void Move(string a, string b) { Check("move", b); Files[b] = Files[a]; Files.Remove(a); }
        public void Copy(string a, string b) { Check("copy", b); Files[b] = Files[a]; }
        public void Delete(string n) => Files.Remove(n);
    }

    public enum LoadStatus { Ok, NotFound, RecoveredFromBackup, Corrupt, TooNew }

    public readonly struct LoadResult<T>
    {
        public readonly LoadStatus Status; public readonly T Data; public readonly string Problem;
        public LoadResult(LoadStatus s, T data, string problem = null) { Status = s; Data = data; Problem = problem; }
        public bool HasData => Status == LoadStatus.Ok || Status == LoadStatus.RecoveredFromBackup;
    }

    /// <summary>
    /// Versioned saves in slots. A save is written to a temporary file, the old one becomes the backup, then the new one is moved in place: whichever
    /// step is interrupted, one complete file remains. The checksum detects damage. It is not protection against cheating, because the player owns the device.
    /// </summary>
    public sealed class SaveStore<T>
    {
        private readonly ISaveFiles _files;
        private readonly Func<T, string> _write;
        private readonly Func<string, T> _read;
        private readonly int _version;
        private readonly Dictionary<int, Func<string, string>> _migrations = new Dictionary<int, Func<string, string>>();

        public SaveStore(ISaveFiles files, int version, Func<T, string> write, Func<string, T> read)
        {
            _files = files; _version = version; _write = write; _read = read;
        }

        /// <summary>Turns the body of version <paramref name="from"/> into the body of version from + 1.</summary>
        public SaveStore<T> Migrate(int from, Func<string, string> step) { _migrations.Add(from, step); return this; }

        private static string MainFile(string slot) => Clean(slot) + ".save";
        private static string Backup(string slot) => Clean(slot) + ".bak";
        private static string Clean(string slot)
        {
            if (string.IsNullOrEmpty(slot)) throw new ArgumentException("slot is empty");
            foreach (char c in slot) if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) throw new ArgumentException($"slot '{slot}' may contain only letters, digits, '_' and '-'");
            return slot;
        }

        public bool Exists(string slot) => _files.Exists(MainFile(slot)) || _files.Exists(Backup(slot));

        public void Save(string slot, T data)
        {
            string body = _write(data), temp = Clean(slot) + ".tmp";
            _files.Write(temp, $"AIGS1 {_version} {Checksum(body)}\n{body}");
            // A damaged main file must not replace a good backup.
            if (_files.Exists(MainFile(slot)) && TryOpen(MainFile(slot), out _, out _, out _)) _files.Copy(MainFile(slot), Backup(slot));
            _files.Move(temp, MainFile(slot));
        }

        public LoadResult<T> Load(string slot)
        {
            bool main = _files.Exists(MainFile(slot)), backup = _files.Exists(Backup(slot));
            if (!main && !backup) return new LoadResult<T>(LoadStatus.NotFound, default);
            string problem = "the main file is missing";
            if (main)
            {
                var r = Open(MainFile(slot));
                if (r.Status == LoadStatus.Ok || r.Status == LoadStatus.TooNew) return r;
                problem = r.Problem;
            }
            if (backup)
            {
                var r = Open(Backup(slot));
                if (r.Status == LoadStatus.Ok) return new LoadResult<T>(LoadStatus.RecoveredFromBackup, r.Data, problem);
            }
            return new LoadResult<T>(LoadStatus.Corrupt, default, problem);
        }

        public void Delete(string slot)
        {
            foreach (var f in new[] { MainFile(slot), Backup(slot), Clean(slot) + ".tmp" }) if (_files.Exists(f)) _files.Delete(f);
        }

        private LoadResult<T> Open(string file)
        {
            if (!TryOpen(file, out int version, out string body, out string problem)) return new LoadResult<T>(LoadStatus.Corrupt, default, problem);
            if (version > _version) return new LoadResult<T>(LoadStatus.TooNew, default, $"the save has version {version}, this game reads up to {_version}");
            try
            {
                for (int v = version; v < _version; v++)
                    body = _migrations.TryGetValue(v, out var step) ? step(body) : throw new InvalidOperationException($"no migration from version {v}");
                return new LoadResult<T>(LoadStatus.Ok, _read(body));
            }
            catch (Exception e) { return new LoadResult<T>(LoadStatus.Corrupt, default, e.Message); }
        }

        private bool TryOpen(string file, out int version, out string body, out string problem)
        {
            version = 0; body = null; problem = null;
            string text;
            try { text = _files.Read(file); } catch (IOException e) { problem = e.Message; return false; }
            int nl = text.IndexOf('\n');
            var head = nl > 0 ? text.Substring(0, nl).Split(' ') : new string[0];
            if (head.Length != 3 || head[0] != "AIGS1" || !int.TryParse(head[1], out version)) { problem = "the header is damaged"; return false; }
            body = text.Substring(nl + 1);
            if (Checksum(body) == head[2]) return true;
            problem = "the checksum does not match";
            return false;
        }

        private static string Checksum(string s)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 16).Replace("-", "").ToLowerInvariant();
        }
    }

    /// <summary>Decides when to autosave: after a change, at most once per interval.</summary>
    public sealed class AutoSave
    {
        private readonly Action _save; private readonly float _interval; private float _since; private bool _dirty;
        public AutoSave(Action save, float intervalSeconds) { _save = save; _interval = intervalSeconds; }
        public void MarkDirty() => _dirty = true;
        public void Tick(float dt) { _since += dt; if (_dirty && _since >= _interval) Now(); }
        /// <summary>Call when the app is paused or closed.</summary>
        public void Now() { if (!_dirty) return; _save(); _dirty = false; _since = 0; }
    }
}
