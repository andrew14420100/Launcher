// A port's checkup: what is wrong, in words a player understands, and the safe fix when there is one. It only reads,
// except two temporary files that test whether the port's folders can be written; fixes are the UI's, and always asked.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    public enum DiagLevel { Ok, Info, Warn, Error }

    public sealed class DiagFinding
    {
        public string Area, Title, Detail, Fix;   // Fix: reinstall | restore | authorize | folder | space | close | vcredist | null
        public DiagLevel Level;
        public override string ToString() => Level + " " + Area + ": " + Title + (Detail != null ? " (" + Detail + ")" : "");
    }

    public sealed class DiagEnv
    {
        public string GameExe, CacheBase;
        public Func<string, long> Free = Packaging.PackageInstaller.FreeBytes;
        public bool EngineRunning;
        public HardwareFacts Facts;
        public List<string> SystemDirs = new List<string>();
        public bool Os64 = Environment.Is64BitOperatingSystem;
    }

    public sealed partial class PortRegistry
    {
        public const long SpaceLow = 10L << 30, SpaceCritical = 2L << 30;

        public List<DiagFinding> Diagnose(PortEntry p, DiagEnv env, Action<int, int> progress = null)
        {
            var f = new List<DiagFinding>();
            Action<string, DiagLevel, string, string, string> add = (area, lvl, title, detail, fix) => f.Add(new DiagFinding { Area = area, Level = lvl, Title = title, Detail = detail, Fix = fix });
            var root = RootOf(p); var bin = BinOf(p); var exe = ExeOf(p);
            bool hasVersions = !p.Builtin && SafeVersions(p) > 0;

            // files
            if (exe == null || !File.Exists(exe))
                add("File", DiagLevel.Error, "Programma del motore mancante", "Non c'è " + (p.Engine ?? "il programma") + " in " + bin + ". Un antivirus potrebbe averlo messo in quarantena.", hasVersions ? "restore" : "reinstall");
            var manifest = Path.Combine(bin, "manifest.sha256");
            if (File.Exists(manifest))
            {
                var lines = File.ReadAllLines(manifest).Where(l => l.Length > 66).ToList();
                var bad = new List<string>(); int i = 0;
                foreach (var l in lines)
                {
                    var hash = l.Substring(0, 64); var rel = l.Substring(64).Trim();
                    progress?.Invoke(++i, lines.Count);
                    if (Packaging.InstallLayout.BinPreferences.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
                    var file = Path.Combine(bin, rel);
                    if (!File.Exists(file)) bad.Add(rel + " mancante");
                    else if (!Sha256Text.Same(Sha256Text.OfFile(file), hash)) bad.Add(rel + " modificato");
                }
                if (bad.Count == 0) add("File", DiagLevel.Ok, "File del motore integri", lines.Count + " file uguali a quelli installati.", null);
                else add("File", DiagLevel.Error, bad.Count + (bad.Count == 1 ? " file del motore diverso" : " file del motore diversi") + " da quelli installati",
                    string.Join(", ", bad.Take(6)) + (bad.Count > 6 ? "…" : "") + ". Un file danneggiato o sostituito fa chiudere il gioco o lo rende instabile.", hasVersions ? "restore" : "reinstall");
            }
            else add("File", DiagLevel.Info, "Integrità non verificabile", "Il port non ha l'elenco dei suoi file (manifest.sha256): è stato installato da una versione precedente del launcher.", null);

            // dependencies and architecture
            var pe = exe != null && File.Exists(exe) ? PeInfo.Read(exe) : null;
            if (pe != null)
            {
                if (pe.Arch != null && pe.Arch != "x64") add("Architettura", DiagLevel.Error, "Programma " + pe.Arch, "Il launcher avvia solo motori x64.", "reinstall");
                else if (!env.Os64) add("Architettura", DiagLevel.Error, "Windows a 32 bit", "Il motore è x64 e richiede Windows a 64 bit.", null);
                else add("Architettura", DiagLevel.Ok, "x64 su Windows a 64 bit", null, null);
                var needed = new List<string>(pe.Imports);
                var prof = p.ProfileId != null ? Catalog.Profiles.FirstOrDefault(x => x.Id == p.ProfileId) : null;
                needed.AddRange(prof?.Dependencies ?? new List<string>());
                var missing = needed.Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(d => !d.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase))
                    .Where(d => !File.Exists(Path.Combine(bin, d)) && !File.Exists(Path.Combine(Path.GetDirectoryName(exe), d)) && !env.SystemDirs.Any(s => File.Exists(Path.Combine(s, d)))).ToList();
                if (missing.Count == 0) add("Dipendenze", DiagLevel.Ok, "Librerie presenti", pe.Imports.Count + " librerie richieste dal motore.", null);
                else
                {
                    bool vc = missing.Any(d => d.StartsWith("vcruntime", StringComparison.OrdinalIgnoreCase) || d.StartsWith("msvcp", StringComparison.OrdinalIgnoreCase));
                    add("Dipendenze", DiagLevel.Error, "Librerie mancanti", string.Join(", ", missing) + (vc ? ". Le installano i Visual C++ Redistributable x64 di Microsoft." : ". Non sono nel port né in Windows."), vc ? "vcredist" : "reinstall");
                }
            }

            // settings files the runtime names
            foreach (var c in p.Runtime?.Config ?? new List<string>())
            {
                var file = Path.Combine(root, c.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file)) { add("Configurazione", DiagLevel.Warn, Path.GetFileName(c) + " assente", "Il motore lo ricreerà con i valori predefiniti, se lo prevede.", null); continue; }
                try
                {
                    var text = File.ReadAllText(file);
                    if (text.IndexOf('\0') >= 0) add("Configurazione", DiagLevel.Error, Path.GetFileName(c) + " danneggiato", "Il file contiene dati non testuali: spesso succede dopo uno spegnimento improvviso.", "folder");
                }
                catch (Exception e) { add("Configurazione", DiagLevel.Error, Path.GetFileName(c) + " non leggibile", e.Message, "folder"); }
            }
            if (p.Runtime != null)
            {
                var bad = RuntimePolicy.Validate(p.Runtime);
                if (bad.Count > 0) add("Configurazione", DiagLevel.Error, "Descrizione dell'avvio non valida", string.Join("; ", bad), "reinstall");
            }

            // permissions
            var data = DataDirFor(p);
            foreach (var (what, dir) in new[] { ("cartella del port", root), ("cartella dei dati", data) })
            {
                var why = Writable(dir);
                if (why != null) add("Permessi", DiagLevel.Error, "Non si può scrivere nella " + what, dir + ": " + why + ". Succede con cartelle protette (Programmi) o in sola lettura: sposta il launcher in una cartella tua.", "folder");
            }
            if (!f.Any(x => x.Area == "Permessi")) add("Permessi", DiagLevel.Ok, "Cartelle scrivibili", null, null);

            // space
            var cache = CacheDirFor(p, env.CacheBase ?? Path.Combine(Root, "cache"));
            foreach (var (what, dir) in new[] { ("del port", root), ("della cache degli shader", cache) })
            {
                long free = env.Free(dir);
                if (free < 0) continue;
                if (free < SpaceCritical) add("Spazio", DiagLevel.Error, "Disco " + what + " quasi pieno", Size(free) + " liberi. Il motore può chiudersi mentre scrive la cache o i salvataggi.", "space");
                else if (free < SpaceLow) add("Spazio", DiagLevel.Warn, "Poco spazio sul disco " + what, Size(free) + " liberi: la cache degli shader può superare i 10 GB.", "space");
            }
            if (!f.Any(x => x.Area == "Spazio")) add("Spazio", DiagLevel.Ok, "Spazio su disco sufficiente", null, null);

            // hardware the description asks for
            var miss = (env.Facts ?? new HardwareFacts()).Missing(p.Runtime?.Requirements);
            if (miss.Count > 0) add("Hardware", DiagLevel.Warn, "Requisiti dichiarati non soddisfatti", string.Join("; ", miss) + ".", null);

            // shader cache
            if (Directory.Exists(cache))
            {
                var why = Writable(cache);
                if (why != null) add("Cache shader", DiagLevel.Error, "Cache degli shader non scrivibile", cache + ": " + why, "folder");
                else add("Cache shader", DiagLevel.Ok, "Cache degli shader", cache, null);
            }
            else add("Cache shader", DiagLevel.Info, "Cache degli shader non ancora creata", "Il motore la crea alla prima partita: il primo avvio può essere più lento.", null);

            // conflicts
            if (env.EngineRunning) add("Conflitti", DiagLevel.Warn, "Un motore è già in esecuzione", "Chiudilo prima di giocare o di aggiornare: due motori sugli stessi file si danneggiano a vicenda.", "close");
            var same = State.Ports.Where(o => o != p && string.Equals(RootOf(o), root, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count > 0) add("Conflitti", DiagLevel.Error, "Cartella condivisa con " + string.Join(", ", same.Select(o => o.Display)), "Due port registrati nella stessa cartella si sovrascrivono a vicenda.", "reinstall");
            if (NeedsConsent(p)) add("Conflitti", DiagLevel.Warn, "Autorizzazione da dare", "Il port non si avvia finché non autorizzi: " + string.Join("; ", RuntimePolicy.ConsentItems(p.Runtime)) + ".", "authorize");
            if (Isolated(p) == false && p.SaveFormat != null && SaveCompatible(p).Any(o => Isolated(o) == false && !string.Equals(FormatKeyOf(o), FormatKeyOf(p), StringComparison.OrdinalIgnoreCase)))
                add("Conflitti", DiagLevel.Warn, "Salvataggi in comune con un formato diverso", "Separa i salvataggi in Avvio e salvataggi.", null);
            if (!f.Any(x => x.Area == "Conflitti")) add("Conflitti", DiagLevel.Ok, "Nessun conflitto", null, null);
            return f;
        }

        static string FormatKeyOf(PortEntry p) => p.SaveFormat ?? (p.Contract == Contract.Larp ? "larp" : "port:" + p.Id);

        int SafeVersions(PortEntry p)
        {
            try { return Versions(p).Count(v => !v.Current); } catch { return 0; }
        }

        // null when a file can be created and removed in the folder (created when missing); otherwise why not
        static string Writable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".gimzzy-scrittura-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return null;
            }
            catch (UnauthorizedAccessException) { return "accesso negato"; }
            catch (Exception e) { return e.Message; }
        }

        static string Size(long b) => b >= (1L << 30) ? (b / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " GB" : (b >> 20) + " MB";
    }
}
