// Disk space of the ports: what is left behind by interrupted work and can go, and nothing else. Saves, settings, game
// files, kept versions and downloads in progress are never part of it; removing is always the user's choice.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    public sealed class Residue
    {
        public string Path, What; public long Bytes; public bool Folder;
    }

    public sealed partial class PortRegistry
    {
        public Func<string, long> FreeSpace;   // null: the real disk

        // Leftovers of interrupted installs, restores, removals and imports, and downloads abandoned for more than a week.
        // busy: paths in use right now (a download or an install in progress), never listed.
        public List<Residue> Residues(IEnumerable<string> busy = null, string tempDir = null)
        {
            var skip = new HashSet<string>((busy ?? Enumerable.Empty<string>()).Select(Full), StringComparer.OrdinalIgnoreCase);
            var list = new List<Residue>();
            Action<string, string, bool> add = (path, what, folder) =>
            {
                var fp = Full(path);
                if (skip.Contains(fp) || (fp.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && skip.Contains(fp.Substring(0, fp.Length - 5)))) return;
                list.Add(new Residue { Path = path, What = what, Folder = folder, Bytes = folder ? Bytes(path) : new FileInfo(path).Length });
            };
            var roots = new List<string> { Root };
            roots.AddRange(State.Ports.Where(p => !p.Builtin).Select(RootOf));
            foreach (var r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var updates = Path.Combine(r, "UserData", "updates");
                if (!Directory.Exists(updates)) continue;
                foreach (var d in Directory.GetDirectories(updates, "staging-*")) add(d, "installazione interrotta", true);
                foreach (var d in Directory.GetDirectories(updates, "restore-*")) add(d, "ripristino interrotto", true);
                foreach (var f in Directory.GetFiles(updates, "import-*.zip")) add(f, "cartella importata, già installata o annullata", false);
            }
            if (Directory.Exists(PortsDir))
                foreach (var d in Directory.GetDirectories(PortsDir, ".*-rimozione-*")) add(d, "port rimosso, cancellazione non completata", true);
            var tmp = Path.Combine(UserData, "Salvataggi", "tmp");
            if (Directory.Exists(tmp)) foreach (var d in Directory.GetDirectories(tmp)) add(d, "copia temporanea di salvataggi già importati o ripristinati", true);
            var downloads = Path.Combine(UserData, "downloads");
            if (Directory.Exists(downloads))
                foreach (var f in Directory.GetFiles(downloads, "*.part", SearchOption.AllDirectories).Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-7)))
                    add(f, "download lasciato a metà da più di una settimana", false);
            var t = tempDir ?? Path.GetTempPath();
            if (Directory.Exists(t))
                foreach (var f in Directory.GetFiles(t, "gimzzy-port-*.bin").Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddHours(-1)))
                    add(f, "file temporaneo dell'analisi di un pacchetto", false);
            return list;
        }

        // Removes what was listed, after checking each path is still one of the leftovers; returns the bytes freed.
        public long CleanResidues(IEnumerable<Residue> chosen, IEnumerable<string> busy = null, string tempDir = null)
        {
            var current = Residues(busy, tempDir).ToDictionary(r => Full(r.Path), StringComparer.OrdinalIgnoreCase);
            long freed = 0;
            foreach (var r in chosen)
            {
                if (!current.TryGetValue(Full(r.Path), out var still)) continue;
                try
                {
                    if (still.Folder) Directory.Delete(still.Path, true); else File.Delete(still.Path);
                    freed += still.Bytes;
                    Log("removed leftover " + still.Path + " (" + still.What + ")");
                }
                catch (Exception e) { Log("leftover not removed " + still.Path + ": " + e.Message); }
            }
            return freed;
        }

        static string Full(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar);
    }
}
