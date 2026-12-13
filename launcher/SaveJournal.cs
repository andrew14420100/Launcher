// GIMZZY Launcher (unofficial) - the saves' on-disk journal. Every operation that moves a saves folder (a profile change,
// an import or a restore put in place) is written down before its first rename; a crash or a power cut at any point leaves
// the journal, and the next start finishes the operation or undoes it from what is actually on disk. Nothing here copies,
// converts or deletes a save: folders are only renamed, on the same drive.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GimzzyLauncher
{
    public sealed class SaveSwitchPlan
    {
        public string Title, From, To, Scope;
        public string Current;   // the saves folder the game reads
        public string Park;      // new profile folder that receives the current saves
        public string Target;    // the folder of the profile coming in
        public string Incoming => Path.Combine(Target, Title);
        public string Parked => Path.Combine(Park, Title);
    }

    public static class SaveJournal
    {
        public const string NameFile = "nome.txt", ScopeFile = "ambito.txt";

        // Test hooks. Step is called with each step's name just before it runs (throwing there is a failure, undone at once);
        // at the step named by CrashAt the operation stops dead, leaving disk and journal as a crash or a power cut would.
        public static Action<string> Step;
        public static string CrashAt;

        // ---------- profile change ----------
        public static void Switch(string journal, SaveSwitchPlan p, Action<string> setActive)
        {
            Check(p);
            if (!SameDrive(p.Current, p.Park))
                throw new IOException("I salvataggi di questo port sono su un'altra unità rispetto ai profili: il cambio di profilo non è possibile senza copiarli.");
            bool hadCur = Directory.Exists(p.Current), hadIn = Directory.Exists(p.Incoming);
            Write(journal, new[] { "op\tswitch", "title\t" + p.Title, "from\t" + p.From, "to\t" + p.To, "scope\t" + (p.Scope ?? ""),
                "current\t" + p.Current, "park\t" + p.Park, "target\t" + p.Target, "had_current\t" + (hadCur ? 1 : 0), "had_incoming\t" + (hadIn ? 1 : 0) });
            try
            {
                if (Cut("park")) return;
                Directory.CreateDirectory(p.Park);
                WriteName(p.Park, p.From, p.Scope);
                if (Cut("move-out")) return;
                if (hadCur) Directory.Move(p.Current, p.Parked);
                if (Cut("move-in")) return;
                Directory.CreateDirectory(Path.GetDirectoryName(p.Current));
                if (hadIn) Directory.Move(p.Incoming, p.Current); else Directory.CreateDirectory(p.Current);
            }
            catch
            {
                try { UndoSwitch(p, hadCur, setActive); File.Delete(journal); } catch (Exception) { }
                throw;
            }
            if (Cut("name")) return;
            setActive(p.To);
            if (Cut("tidy")) return;
            Tidy(p.Target);
            File.Delete(journal);
        }

        static void UndoSwitch(SaveSwitchPlan p, bool hadCur, Action<string> setActive)
        {
            // the incoming saves may already be in place: back to their profile first
            if (Directory.Exists(p.Current) && !Directory.Exists(p.Incoming) && (!hadCur || Directory.Exists(p.Parked)) && Directory.Exists(p.Target))
                Directory.Move(p.Current, p.Incoming);
            if (hadCur && !Directory.Exists(p.Current) && Directory.Exists(p.Parked)) Directory.Move(p.Parked, p.Current);
            Tidy(p.Park);
            setActive(p.From);
        }

        // A profile folder holding nothing but its name goes; a folder with saves is never deleted.
        static void Tidy(string dir)
        {
            if (!Directory.Exists(dir)) return;
            if (Directory.EnumerateFileSystemEntries(dir).All(e => { var n = Path.GetFileName(e); return n == NameFile || n == ScopeFile; }))
                Directory.Delete(dir, true);
        }

        public static void WriteName(string dir, string name, string scope)
        {
            File.WriteAllText(Path.Combine(dir, NameFile), name, new UTF8Encoding(false));
            if (!string.IsNullOrEmpty(scope)) File.WriteAllText(Path.Combine(dir, ScopeFile), scope, new UTF8Encoding(false));
        }

        // ---------- import or restore: a checked copy (stage) takes the place of the current saves ----------
        public static void Swap(string journal, string current, string stage)
        {
            if (!SameDrive(current, stage)) throw new IOException("La cartella temporanea e i salvataggi sono su unità diverse.");
            bool had = Directory.Exists(current);
            var aside = current + ".prima-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
            Write(journal, new[] { "op\tswap", "current\t" + current, "stage\t" + stage, "aside\t" + aside, "had_current\t" + (had ? 1 : 0) });
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(current));
                if (Cut("move-out")) return;
                if (had) Directory.Move(current, aside);
                if (Cut("move-in")) return;
                Directory.Move(stage, current);
            }
            catch
            {
                try { if (!Directory.Exists(current) && Directory.Exists(aside)) Directory.Move(aside, current); File.Delete(journal); } catch (Exception) { }
                throw;
            }
            if (Cut("tidy")) return;
            if (Directory.Exists(aside)) Directory.Delete(aside, true);
            File.Delete(journal);
        }

        // ---------- at start ----------
        // Finishes or undoes what the journal describes, from the state of the folders. Null when there is no journal;
        // a journal that does not read whole, or names folders outside the given roots, is left alone and reported.
        public static string Recover(string journal, IList<string> roots, Action<string> setActive, Action<string> log = null)
        {
            if (!File.Exists(journal)) return null;
            Dictionary<string, string> j;
            try { j = Read(journal); }
            catch (Exception e) { log?.Invoke("saves journal unreadable: " + e.Message); return Unreadable(journal); }
            string Get(string k) => j.TryGetValue(k, out var v) ? v : null;
            bool Inside(string path) => path != null && Path.IsPathRooted(path) && roots.Any(r => GimzzyLauncher.Packaging.SafeZip.IsUnder(path, r));
            switch (Get("op"))
            {
                case "switch":
                {
                    var p = new SaveSwitchPlan { Title = Get("title"), From = Get("from"), To = Get("to"), Scope = Get("scope"), Current = Get("current"), Park = Get("park"), Target = Get("target") };
                    if (string.IsNullOrEmpty(p.Title) || p.Title.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || string.IsNullOrEmpty(p.From) || string.IsNullOrEmpty(p.To)
                        || !Inside(p.Current) || !Inside(p.Park) || !Inside(p.Target)) return Unreadable(journal);
                    bool hadCur = Get("had_current") == "1", hadIn = Get("had_incoming") == "1";
                    bool cur = Directory.Exists(p.Current), parked = Directory.Exists(p.Parked), incoming = Directory.Exists(p.Incoming);
                    bool movedIn = cur && (hadIn ? !incoming : (!hadCur || parked));
                    if (movedIn)
                    {
                        setActive(p.To);
                        Tidy(p.Target);
                        File.Delete(journal);
                        log?.Invoke("saves journal: profile change to " + p.To + " finished");
                        return "Il cambio del profilo dei salvataggi era stato interrotto ed è stato completato: è in uso «" + p.To + "», i salvataggi di «" + p.From + "» sono nel loro profilo.";
                    }
                    UndoSwitch(p, hadCur, setActive);
                    File.Delete(journal);
                    log?.Invoke("saves journal: profile change to " + p.To + " undone");
                    return "Il cambio del profilo dei salvataggi era stato interrotto ed è stato annullato: è ancora in uso «" + p.From + "», con i suoi salvataggi.";
                }
                case "swap":
                {
                    string current = Get("current"), stage = Get("stage"), aside = Get("aside");
                    if (!Inside(current) || !Inside(stage) || !Inside(aside) || !Path.GetFileName(aside).StartsWith(Path.GetFileName(current) + ".prima-", StringComparison.Ordinal)) return Unreadable(journal);
                    if (Directory.Exists(current) && !Directory.Exists(stage))
                    {
                        // the checked copy is in place: the old saves (also in the backup taken before) go
                        if (Directory.Exists(aside)) Directory.Delete(aside, true);
                        File.Delete(journal);
                        log?.Invoke("saves journal: swap finished");
                        return "Un'importazione o un ripristino dei salvataggi era stato interrotto all'ultimo passo ed è stato completato. I salvataggi di prima sono nel backup creato prima dell'operazione.";
                    }
                    if (!Directory.Exists(current) && Directory.Exists(aside)) Directory.Move(aside, current);
                    if (Directory.Exists(stage)) Directory.Delete(stage, true);
                    File.Delete(journal);
                    log?.Invoke("saves journal: swap undone");
                    return "Un'importazione o un ripristino dei salvataggi era stato interrotto ed è stato annullato: i salvataggi di prima sono al loro posto.";
                }
                default: return Unreadable(journal);
            }
        }

        static string Unreadable(string journal)
            => "Il registro di un'operazione sui salvataggi interrotta non è leggibile (" + journal + "): nessuna cartella è stata toccata. Controlla i profili in Salvataggi.";

        static void Check(SaveSwitchPlan p)
        {
            foreach (var s in new[] { p.Title, p.From, p.To, p.Current, p.Park, p.Target })
                if (string.IsNullOrEmpty(s) || s.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0) throw new ArgumentException("Operazione sui salvataggi non valida.");
        }

        static bool SameDrive(string a, string b)
            => string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

        static bool Cut(string step) { Step?.Invoke(step); return step == CrashAt; }

        // Whole or nothing: the journal is written aside, flushed to the disk, then put in place.
        static void Write(string journal, IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(journal));
            var tmp = journal + ".tmp";
            var bytes = new UTF8Encoding(false).GetBytes(string.Join("\n", lines) + "\nend\n");
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (File.Exists(journal)) File.Delete(journal);
            File.Move(tmp, journal);
        }

        static Dictionary<string, string> Read(string journal)
        {
            var lines = File.ReadAllText(journal, Encoding.UTF8).Split('\n').Where(l => l.Length > 0).ToList();
            if (lines.Count == 0 || lines[lines.Count - 1] != "end") throw new InvalidDataException("registro incompleto");
            var d = new Dictionary<string, string>();
            foreach (var l in lines.Take(lines.Count - 1))
            {
                int t = l.IndexOf('\t'); if (t <= 0) throw new InvalidDataException("riga non valida");
                d[l.Substring(0, t)] = l.Substring(t + 1);
            }
            return d;
        }
    }
}
