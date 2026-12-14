// A new port's first install cut short (a crash, a power cut, the window killed) leaves a folder in ports\ that no entry
// describes. A note written before the folder is created says what was being installed: at the next start the launcher
// shows it and offers to install it again from the same ZIP or to take the half-written folder away. Nothing is removed
// without the user's choice, and only folders the launcher itself started.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    public sealed class PendingInstall
    {
        public string Id, Rel, Name, Zip, Sha256, Release, Tag, Engine, Args, Started;
        public bool Orphan;   // a folder in ports\ with no note and no entry (left by a version before 2.0.1)
        public bool CanResume => !Orphan && Zip != null && File.Exists(Zip);
    }

    public sealed partial class PortRegistry
    {
        string PendingDir => Path.Combine(UserData, "installazioni-in-corso");
        string PendingFile(string id) => Path.Combine(PendingDir, id + ".txt");

        void MarkPending(PendingInstall p)
        {
            Directory.CreateDirectory(PendingDir);
            var lines = new[] { "id\t" + p.Id, "root\t" + p.Rel, "name\t" + p.Name, "zip\t" + p.Zip, "sha256\t" + p.Sha256, "release\t" + p.Release, "tag\t" + p.Tag,
                "engine\t" + p.Engine, "args\t" + p.Args, "started\t" + DateTime.Now.ToString("s", CultureInfo.InvariantCulture), "end" };
            var tmp = PendingFile(p.Id) + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var b = new UTF8Encoding(false).GetBytes(string.Join("\n", lines.Select(l => l.Replace("\r", " ").Replace("\n", " "))) + "\n");
                fs.Write(b, 0, b.Length); fs.Flush(true);
            }
            SafeWrite.Commit(tmp, PendingFile(p.Id));
        }

        void ClearPending(string id) { try { File.Delete(PendingFile(id)); } catch (Exception e) { Log("pending note " + id + ": " + e.Message); } }

        static PendingInstall ReadPending(string file)
        {
            var d = new Dictionary<string, string>();
            var lines = File.ReadAllText(file, Encoding.UTF8).Split('\n').Where(l => l.Length > 0).ToList();
            if (lines.Count == 0 || lines[lines.Count - 1] != "end") return null;
            foreach (var l in lines) { int t = l.IndexOf('\t'); if (t > 0) d[l.Substring(0, t)] = l.Substring(t + 1); }
            string G(string k) => d.TryGetValue(k, out var v) && v.Length > 0 ? v : null;
            var p = new PendingInstall { Id = G("id"), Rel = G("root"), Name = G("name"), Zip = G("zip"), Sha256 = G("sha256"), Release = G("release"), Tag = G("tag"), Engine = G("engine"), Args = G("args"), Started = G("started") };
            return p.Id == null || p.Rel == null ? null : p;
        }

        HashSet<string> PendingRoots()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(PendingDir))
                foreach (var f in Directory.GetFiles(PendingDir, "*.txt"))
                    try { var p = ReadPending(f); if (p != null) set.Add(p.Rel); } catch (Exception) { }
            return set;
        }

        // New installs left halfway, and folders in ports\ that belong to no port. Notes whose port got registered (the crash
        // came after the last step) and notes whose folder is already gone are tidied here.
        public List<PendingInstall> Interrupted()
        {
            var list = new List<PendingInstall>();
            lock (sync)
            {
                if (Directory.Exists(PendingDir))
                    foreach (var f in Directory.GetFiles(PendingDir, "*.txt"))
                    {
                        PendingInstall p = null;
                        try { p = ReadPending(f); } catch (Exception e) { Log("pending note unreadable: " + e.Message); }
                        if (p == null || Find(p.Id) != null || !Directory.Exists(Path.Combine(Root, p.Rel)) || !SafeZip.IsUnder(Path.Combine(Root, p.Rel), PortsDir))
                        { try { File.Delete(f); } catch { } continue; }
                        list.Add(p);
                    }
                if (Directory.Exists(PortsDir))
                    foreach (var d in Directory.GetDirectories(PortsDir))
                    {
                        var name = Path.GetFileName(d);
                        if (name.StartsWith(".")) continue;
                        var rel = "ports" + Path.DirectorySeparatorChar + name;
                        if (State.Ports.Any(p => !p.Builtin && string.Equals(Path.GetFullPath(RootOf(p)).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))) continue;
                        if (list.Any(p => string.Equals(p.Rel, rel, StringComparison.OrdinalIgnoreCase))) continue;
                        list.Add(new PendingInstall { Id = name, Rel = rel, Name = name, Orphan = true });
                    }
            }
            return list;
        }

        // The half-written folder goes (taken out in one move, then deleted) and the note with it. Refused for anything
        // that is a registered port or lies outside ports\.
        public void Discard(PendingInstall p)
        {
            var root = Path.Combine(Root, p.Rel);
            if (!SafeZip.IsUnder(root, PortsDir) || Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(PortsDir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Cartella fuori da ports\\: non rimossa.");
            lock (sync)
                if (State.Ports.Any(e => !e.Builtin && SafeZip.IsUnder(RootOf(e), root)) || State.Ports.Any(e => !e.Builtin && SafeZip.IsUnder(root, RootOf(e))))
                    throw new InvalidOperationException("La cartella appartiene a un port installato: non rimossa.");
            using (InstallLock.Take(root))
                if (Directory.Exists(root))
                {
                    try { FileLocks.WaitFree(new[] { root }); }
                    catch (FileHeldException h) { throw new PackageException(ProblemKind.Locked, "Cartella non rimossa: " + h.Describe(root) + ". Chiudi quel programma e riprova.", h); }
                    var gone = Path.Combine(PortsDir, "." + Path.GetFileName(root) + "-rimozione-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                    FileLocks.Retry(() => Directory.Move(root, gone), root);
                    try { Directory.Delete(gone, true); } catch (Exception e) { Log("discarded folder not fully deleted: " + e.Message); }
                }
            ClearPending(p.Id);
            Log("interrupted install " + p.Id + " discarded");
        }

        // Folders taken out by a removal that was cut before deleting them, and ports whose removal stopped between the move
        // and the registry: finished. Returns the names of the ports whose removal is now complete.
        public List<string> FinishRemovals()
        {
            var done = new List<string>();
            if (!Directory.Exists(PortsDir)) return done;
            var gone = Directory.GetDirectories(PortsDir, ".*-rimozione-*").ToList();
            lock (sync)
            {
                foreach (var p in State.Ports.Where(p => !p.Builtin && !Directory.Exists(RootOf(p))).ToList())
                {
                    if (!gone.Any(g => Path.GetFileName(g).StartsWith("." + Path.GetFileName(RootOf(p)) + "-rimozione-", StringComparison.OrdinalIgnoreCase))) continue;
                    State.Ports = State.Ports.Where(x => x != p).ToList();
                    if (State.Active == p.Id) State.Active = State.Ports.FirstOrDefault()?.Id;
                    // as Remove does after the move: the port's own saves are kept aside, its state goes
                    try { KeepSaves(p, null); if (Directory.Exists(StateDir(p.Id))) Directory.Delete(StateDir(p.Id), true); }
                    catch (Exception e) { Log("finishing removal of " + p.Id + ": " + e.Message); }
                    done.Add(p.Display);
                }
                if (done.Count > 0) SaveLocked();
            }
            foreach (var g in gone)
                try { Directory.Delete(g, true); } catch (Exception e) { Log("leftover removal " + Path.GetFileName(g) + ": " + e.Message); }
            return done;
        }
    }
}
