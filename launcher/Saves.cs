// GIMZZY Launcher (unofficial) - saves: path, profiles, import of old saves, backups and restore.
// The engine keeps saves in <data>\<TitleId>\saves\<user>\<config>\<container>~<hash>\v<N>\{manifest,0,1,...}.
// Saves live in UserData (never touched by engine updates); every import or restore makes a backup first.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GimzzyLauncher
{
    public class SaveSlot { public string Container, Version, Dir; public DateTime Modified; public long Bytes; }

    // A set of saves found somewhere: the folder holding the user folders, and what is inside.
    public class SaveSet
    {
        public string SavesRoot, TitleId; // TitleId null when the folder does not say it
        public List<SaveSlot> Slots = new List<SaveSlot>();
        public List<string> Users = new List<string>();
        public List<string> Problems = new List<string>();
        public DateTime Newest => Slots.Count == 0 ? DateTime.MinValue : Slots.Max(s => s.Modified);
        public bool Ok => Slots.Count > 0 && Problems.Count == 0;
    }

    // Port, PortName and Format say which runtime wrote the saves: backups from before 2.0 have none and come from the larp engine.
    public class SaveBackup
    {
        public string File, Profile, TitleId, Reason, Port, PortName, Format, Layout; public DateTime Date; public DateTime? Saved; public int Files; public long Bytes; public bool Auto;
        public string FormatOrLarp => string.IsNullOrEmpty(Format) ? "larp" : Format;
    }

    public static class Saves
    {
        public const string DefaultTitle = "7952987A";
        public const string EngineUser = "0009000000000001"; // the user id larp gives the game
        public static string Home => Path.Combine(P.UserData, "Salvataggi");
        public static string Profiles => Path.Combine(Home, "profili");
        public static string BackupDir => Path.Combine(Home, "backup");
        static string IniPath => Path.Combine(Home, "salvataggi.ini");
        static IniFile Ini() { return new IniFile(IniPath, "; GIMZZY Launcher - salvataggi: profilo attivo e opzioni dei backup\n"); }
        public static string Get(string k, string d) { return Ini().Get(k, d); }
        public static void Set(string k, string v) { Directory.CreateDirectory(Home); var i = Ini(); i.Set(k, v); i.Save(); }

        public static string TitleOf(GameInfo g) { return g != null && !string.IsNullOrEmpty(g.TitleId) ? g.TitleId.ToUpperInvariant() : DefaultTitle; }
        public static string SavesDir(string titleId) { return Path.Combine(P.Data, titleId, "saves"); }

        // Where the port in use keeps its saves: the engine's layout, or the folder its runtime description names (any layout).
        public static bool Generic => P.Port?.Runtime?.Saves != null;
        public static string Root(string titleId) => Generic ? P.Ports.ContextFor(P.Port, null, "").SavesDir : SavesDir(titleId);
        // Saves of runtimes with another format are not interchangeable: they are never restored, converted or moved across.
        public static string FormatKey(GimzzyLauncher.Porting.PortEntry p)
            => p == null ? "larp" : !string.IsNullOrEmpty(p.SaveFormat) ? p.SaveFormat : p.Contract == GimzzyLauncher.Porting.Contract.Larp ? "larp" : "port:" + p.Id;
        // Profiles belong to one saves folder: ports that keep their saves elsewhere (isolated, another format, their own
        // layout) have their own profiles. The shared folder of the larp format keeps the key and the folders of before 2.0.1.
        public static string Scope
        {
            get
            {
                var dir = Generic ? Root(null) : P.Data;
                var rel = Util.IsUnder(dir, P.UserData) ? dir.Substring(P.UserData.Length).Trim('\\') : dir;
                return rel.ToLowerInvariant().Replace('\\', '/');
            }
        }
        const string LegacyScope = "data";
        static string ProfileKey(string scope) => scope == LegacyScope ? "profilo" : "profilo@" + scope;
        public static string ActiveProfile { get { return Get(ProfileKey(Scope), "Principale"); } }
        static string Journal => Path.Combine(Home, "operazione-in-corso.txt");
        public static bool Busy(Runner run) { return (run != null && run.Running) || Runner.EngineAlreadyRunning(); }

        static readonly Regex Hex16 = new Regex("^[0-9A-Fa-f]{16}$"), Guidish = new Regex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$"),
            Container = new Regex("^[^~\\\\/]+~[0-9A-Fa-f]{16}$"), Ver = new Regex("^v[0-9]+$"), Title = new Regex("^[0-9A-Fa-f]{8}$");

        // The strings of a save manifest: u32 length + bytes each (name, name, then one per data blob).
        public static List<string> ReadManifest(string file)
        {
            var b = File.ReadAllBytes(file); var list = new List<string>(); int i = 0;
            while (i < b.Length)
            {
                if (i + 4 > b.Length) throw new InvalidDataException("manifest troncato");
                int n = BitConverter.ToInt32(b, i); i += 4;
                if (n < 0 || n > 4096 || i + n > b.Length) throw new InvalidDataException("manifest non valido");
                var s = Encoding.UTF8.GetString(b, i, n); i += n;
                if (s.Any(c => char.IsControl(c))) throw new InvalidDataException("manifest non valido");
                list.Add(s);
            }
            if (list.Count < 2) throw new InvalidDataException("manifest vuoto");
            return list;
        }

        // Looks for saves in any folder: the data folder, a title folder, saves, a user folder or a config folder.
        public static SaveSet Find(string dir)
        {
            var set = new SaveSet();
            if (!Directory.Exists(dir)) { set.Problems.Add("Cartella inesistente."); return set; }
            var manifests = new List<string>();
            var stack = new Stack<(string d, int depth)>(); stack.Push((Path.GetFullPath(dir), 0));
            while (stack.Count > 0 && manifests.Count < 5000)
            {
                var (d, depth) = stack.Pop();
                try
                {
                    var m = Path.Combine(d, "manifest"); if (File.Exists(m)) manifests.Add(m);
                    if (depth < 8) foreach (var s in Directory.GetDirectories(d)) stack.Push((s, depth + 1));
                }
                catch (UnauthorizedAccessException) { }
            }
            var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in manifests)
            {
                // ...\<user>\<config>\<container>~<hash>\v<N>\manifest
                var vdir = Path.GetDirectoryName(m); var cdir = Path.GetDirectoryName(vdir); var gdir = Path.GetDirectoryName(cdir); var udir = Path.GetDirectoryName(gdir);
                if (udir == null || !Ver.IsMatch(Path.GetFileName(vdir)) || !Container.IsMatch(Path.GetFileName(cdir)) || !Guidish.IsMatch(Path.GetFileName(gdir)) || !Hex16.IsMatch(Path.GetFileName(udir))) continue;
                var root = Path.GetDirectoryName(udir);
                if (!Util.IsUnder(root, dir) && !root.Equals(Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                string title = null;
                if (Path.GetFileName(root).Equals("saves", StringComparison.OrdinalIgnoreCase) && Title.IsMatch(Path.GetFileName(Path.GetDirectoryName(root) ?? ""))) title = Path.GetFileName(Path.GetDirectoryName(root)).ToUpperInvariant();
                roots[root] = title;
                if (set.SavesRoot == null) { set.SavesRoot = root; set.TitleId = title; }
                if (!root.Equals(set.SavesRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var user = Path.GetFileName(udir).ToUpperInvariant(); if (!set.Users.Contains(user)) set.Users.Add(user);
                var slot = new SaveSlot { Container = Path.GetFileName(cdir).Split('~')[0], Version = Path.GetFileName(vdir), Dir = vdir };
                var files = Directory.GetFiles(vdir); slot.Modified = files.Max(f => File.GetLastWriteTime(f)); slot.Bytes = files.Sum(f => new FileInfo(f).Length);
                try
                {
                    var names = ReadManifest(m);
                    for (int i = 0; i < names.Count - 2; i++) if (!File.Exists(Path.Combine(vdir, i.ToString()))) set.Problems.Add(slot.Container + ": manca il blocco dati " + i + " (" + names[i + 2] + ").");
                    if (!names[0].Equals(slot.Container, StringComparison.Ordinal)) set.Problems.Add(slot.Container + ": nome nel manifest diverso (" + names[0] + ").");
                }
                catch (Exception e) { set.Problems.Add(slot.Container + ": " + e.Message + "."); }
                set.Slots.Add(slot);
            }
            if (roots.Count > 1) set.Problems.Add("La cartella contiene salvataggi di " + roots.Count + " giochi o copie diverse: scegli la cartella di uno solo.");
            if (set.Slots.Count == 0 && set.Problems.Count == 0) set.Problems.Add("Nessun salvataggio del motore GIMZZY/larp trovato (struttura attesa: saves\\<utente>\\<configurazione>\\<nome>~<codice>\\v<N>\\manifest).");
            return set;
        }

        // The compatibility verdict for bringing a set into this package: null when fine.
        public static string Incompatible(SaveSet set, string titleId)
        {
            if (set.Slots.Count == 0) return set.Problems.FirstOrDefault() ?? "Nessun salvataggio trovato.";
            if (set.Problems.Count > 0) return "Salvataggi danneggiati o incompleti:\n• " + string.Join("\n• ", set.Problems.Take(8));
            if (set.TitleId != null && !set.TitleId.Equals(titleId, StringComparison.OrdinalIgnoreCase)) return "I salvataggi sono del titolo " + set.TitleId + ", il gioco configurato è " + titleId + ".";
            if (set.Users.Count > 1) return "La cartella contiene salvataggi di " + set.Users.Count + " utenti diversi: il motore ne usa uno solo.";
            return null;
        }

        public static SaveSet Current(string titleId) { var d = SavesDir(titleId); return Directory.Exists(d) ? Find(d) : new SaveSet { SavesRoot = d }; }
        public static DateTime? LastSave(string titleId)
        {
            if (Generic)
            {
                var d = Root(titleId);
                var files = Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTime).ToList() : new List<DateTime>();
                return files.Count == 0 ? (DateTime?)null : files.Max();
            }
            var s = Current(titleId); return s.Slots.Count == 0 ? (DateTime?)null : s.Newest;
        }

        // Old saves on this PC the user may want: other larp data folders.
        public static List<(string label, string dir)> KnownSources(string titleId)
        {
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var list = new List<(string, string)>();
            foreach (var c in new[] { ("Motore larp (dati predefiniti)", Path.Combine(la, "larp", "data")), ("CNF-Larp", Path.Combine(la, "CNF-Larp", "data")), ("GIMZZY (dati predefiniti)", Path.Combine(la, "GIMZZY", "data")) })
            {
                var d = Path.Combine(c.Item2, titleId, "saves");
                if (Directory.Exists(d) && !Util.IsUnder(d, P.Root) && Directory.EnumerateFiles(d, "manifest", SearchOption.AllDirectories).Any()) list.Add((c.Item1, d));
            }
            return list;
        }

        // ---------- backups ----------
        public static SaveBackup Backup(string titleId, string reason, bool auto)
        {
            var src = Root(titleId); bool generic = Generic;
            if (!Directory.Exists(src) || !Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Any()) return null;
            var port = P.Port; var format = FormatKey(port);
            Directory.CreateDirectory(BackupDir);
            var now = DateTime.Now;
            var name = "salvataggi-" + titleId + "-" + Safe(ActiveProfile) + "-" + now.ToString("yyyyMMdd-HHmmss-fff") + (auto ? "-auto" : "") + ".zip";
            var zip = Path.Combine(BackupDir, name); var tmp = zip + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            int files = 0; long bytes = 0; var saved = DateTime.MinValue;
            using (var fs = File.Create(tmp)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = "saves/" + f.Substring(src.Length + 1).Replace('\\', '/');
                    z.CreateEntryFromFile(f, rel, CompressionLevel.Optimal); files++; var fi = new FileInfo(f); bytes += fi.Length; if (fi.LastWriteTime > saved) saved = fi.LastWriteTime;
                }
                var info = z.CreateEntry("gimzzy-backup.ini");
                using (var w = new StreamWriter(info.Open(), new UTF8Encoding(false)))
                    w.Write("title = " + titleId + "\nprofile = " + ActiveProfile + "\ndate = " + now.ToString("o") + "\nreason = " + reason + "\nauto = " + (auto ? "1" : "0") + "\nfiles = " + files + "\nbytes = " + bytes + "\nsaved = " + saved.Ticks +
                        "\nport = " + (port?.Id ?? "") + "\nport_name = " + (port?.Display ?? "").Replace("\n", " ") + "\nformat = " + format + "\nlayout = " + (generic ? "generic" : "larp") + "\n");
            }
            File.Move(tmp, zip);
            // The archive must read back whole before it counts as a backup.
            using (var z = ZipFile.OpenRead(zip)) if (z.Entries.Count(e => e.FullName.StartsWith("saves/")) != files) throw new IOException("Backup incompleto: " + zip);
            Log.W("saves backup " + name + " (" + reason + ", " + files + " file)");
            if (auto) Prune();
            return new SaveBackup { File = zip, Profile = ActiveProfile, TitleId = titleId, Reason = reason, Date = now, Files = files, Bytes = bytes, Auto = auto, Port = port?.Id, PortName = port?.Display, Format = format, Layout = generic ? "generic" : "larp" };
        }
        static string Safe(string s) { return Regex.Replace(s ?? "", @"[^\w\-]+", "_").Trim('_'); }
        public static int KeepAuto { get { int n; return int.TryParse(Get("backup_auto_keep", "10"), out n) && n >= 1 ? n : 10; } }
        static void Prune()
        {
            foreach (var b in List().Where(b => b.Auto).Skip(KeepAuto)) try { File.Delete(b.File); } catch { }
        }
        public static List<SaveBackup> List()
        {
            var list = new List<SaveBackup>();
            if (!Directory.Exists(BackupDir)) return list;
            foreach (var f in Directory.GetFiles(BackupDir, "*.zip"))
            {
                var b = new SaveBackup { File = f, Date = File.GetLastWriteTime(f), Auto = f.EndsWith("-auto.zip"), Bytes = new FileInfo(f).Length };
                try
                {
                    using (var z = ZipFile.OpenRead(f))
                    {
                        var e = z.GetEntry("gimzzy-backup.ini");
                        if (e != null) using (var r = new StreamReader(e.Open()))
                            foreach (var l in r.ReadToEnd().Split('\n'))
                            {
                                var m = Regex.Match(l, @"^(\w+) = (.*)$"); if (!m.Success) continue;
                                var v = m.Groups[2].Value.Trim();
                                switch (m.Groups[1].Value) { case "title": b.TitleId = v; break; case "profile": b.Profile = v; break; case "reason": b.Reason = v; break; case "files": int.TryParse(v, out b.Files); break; case "saved": long t; if (long.TryParse(v, out t)) b.Saved = new DateTime(t); break; case "date": DateTime d; if (DateTime.TryParse(v, out d)) b.Date = d; break;
                                    case "port": b.Port = v.Length > 0 ? v : null; break; case "port_name": b.PortName = v.Length > 0 ? v : null; break; case "format": b.Format = v; break; case "layout": b.Layout = v; break; }
                            }
                    }
                }
                catch { b.Reason = "archivio non leggibile"; }
                list.Add(b);
            }
            return list.OrderByDescending(b => b.Date).ToList();
        }

        // Automatic backup before a session: only when something changed since the newest backup.
        public static SaveBackup AutoBackup(string titleId, string reason = "automatico prima dell'avvio", bool always = false)
        {
            if (!always && Get("backup_auto", "on") != "on") return null;
            var last = LastSave(titleId); if (last == null) return null;
            var newest = List().FirstOrDefault(b => b.TitleId == null || b.TitleId.Equals(titleId, StringComparison.OrdinalIgnoreCase));
            // unchanged since the newest backup: it already holds the latest save (older backups without "saved" compare by date)
            if (newest != null && (newest.Saved ?? newest.Date) >= last.Value && newest.Profile == ActiveProfile && newest.FormatOrLarp == FormatKey(P.Port) && newest.Port == P.Port?.Id) return null;
            return Backup(titleId, reason, true);
        }

        // ---------- import / restore ----------
        // Copies a found set into a fresh folder laid out for the engine (user folder renamed to the engine's user).
        static string Stage(SaveSet set)
        {
            var stage = Path.Combine(Home, "tmp", DateTime.Now.ToString("yyyyMMddHHmmssfff"));
            foreach (var slot in set.Slots)
            {
                var rel = slot.Dir.Substring(set.SavesRoot.Length + 1); // <user>\<config>\<container>\vN
                var parts = rel.Split('\\'); parts[0] = EngineUser;
                Util.CopyDir(slot.Dir, Path.Combine(stage, Path.Combine(parts)), false, null, System.Threading.CancellationToken.None);
            }
            var check = Find(stage);
            if (check.Slots.Count != set.Slots.Count || check.Problems.Count > 0) { try { Directory.Delete(stage, true); } catch { } throw new IOException("Copia dei salvataggi non riuscita: " + string.Join("; ", check.Problems)); }
            return stage;
        }
        // The current saves are replaced by the staged ones (the old ones are backed up first and kept until the swap is done).
        static void Swap(string titleId, string stage) { SaveJournal.Swap(Journal, Root(titleId), stage); }

        // An operation on the saves cut short by a crash or a power cut: finished or undone from its journal, before any
        // other. Copies left in the temporary folder by an interrupted import go too (the originals were never touched).
        public static string Recover(bool atStart = false)
        {
            lock (Gate) return RecoverLocked(atStart);
        }
        // One operation on the saves at a time, whatever thread asks.
        static readonly object Gate = new object();
        static string RecoverLocked(bool atStart)
        {
            string told = null;
            if (File.Exists(Journal))
            {
                var roots = new List<string> { P.UserData };
                var gen = Generic ? Root(null) : null;
                if (gen != null && !Util.IsUnder(gen, P.UserData)) roots.Add(Path.GetDirectoryName(gen));
                told = SaveJournal.Recover(Journal, roots, n => SetActive(n), Log.W);
            }
            var tmp = Path.Combine(Home, "tmp");
            if (atStart && !File.Exists(Journal) && Directory.Exists(tmp))
                foreach (var d in Directory.GetDirectories(tmp)) try { Directory.Delete(d, true); } catch (Exception e) { Log.W("saves tmp: " + e.Message); }
            return told;
        }
        static void SetActive(string name) => Set(ProfileKey(Scope), name);

        public enum ImportMode { Replace, NewProfile }
        public static string Import(SaveSet set, string titleId, ImportMode mode, string profileName = null)
        {
            lock (Gate) return ImportLocked(set, titleId, mode, profileName);
        }
        static string ImportLocked(SaveSet set, string titleId, ImportMode mode, string profileName)
        {
            if (Generic || FormatKey(P.Port) != "larp")
                throw new InvalidDataException((P.Port?.Display ?? "Il port in uso") + " non usa i salvataggi del motore GIMZZY/larp: il launcher non li converte. Passa a un port compatibile per importarli.");
            var why = Incompatible(set, titleId); if (why != null) throw new InvalidDataException(why);
            RecoverLocked(false);
            var bak = Backup(titleId, "prima dell'importazione", false);
            var stage = Stage(set);
            if (mode == ImportMode.Replace)
            {
                Swap(titleId, stage);
                Log.W("saves imported (replace) from " + set.SavesRoot);
                return "Importati " + set.Slots.Count + " salvataggi nel profilo «" + ActiveProfile + "»." + (bak != null ? " I precedenti sono nel backup " + Path.GetFileName(bak.File) + "." : "");
            }
            var name = CleanProfile(profileName);
            var pdir = Path.Combine(Profiles, Safe(name) + "-" + DateTime.Now.ToString("HHmmssfff"));
            if (ProfileNames().Contains(name, StringComparer.OrdinalIgnoreCase)) { Directory.Delete(stage, true); throw new InvalidOperationException("Esiste già un profilo «" + name + "»."); }
            Directory.CreateDirectory(pdir);
            SaveJournal.WriteName(pdir, name, Scope);    // named before the saves go in: a crash between leaves an empty profile, never nameless saves
            Directory.Move(stage, Path.Combine(pdir, titleId));
            Log.W("saves imported as profile " + name + " from " + set.SavesRoot);
            return "Creato il profilo «" + name + "» con " + set.Slots.Count + " salvataggi. Selezionalo per usarlo.";
        }
        public static string Restore(string zip, string titleId)
        {
            lock (Gate) return RestoreLocked(zip, titleId);
        }
        static string RestoreLocked(string zip, string titleId)
        {
            RecoverLocked(false);
            var tmp = Path.Combine(Home, "tmp", "ripristino-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
            Directory.CreateDirectory(tmp);
            try
            {
                using (var z = ZipFile.OpenRead(zip))
                    foreach (var e in z.Entries)
                    {
                        if (e.FullName.EndsWith("/") || e.FullName.EndsWith(@"\") || e.Name.Length == 0) continue;
                        var target = Path.GetFullPath(Path.Combine(tmp, e.FullName.Replace('/', '\\')));
                        if (!target.StartsWith(tmp + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Archivio non sicuro (percorso esterno): " + e.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)); e.ExtractToFile(target, true);
                    }
                var origin = ReadInfo(tmp);
                var why = CrossRuntime(origin);
                if (why != null) throw new InvalidDataException(why);
                if (Generic || origin.Layout == "generic")
                {
                    if (!(Generic && origin.Layout == "generic")) throw new InvalidDataException("Il backup e il port in uso tengono i salvataggi in modi diversi: il launcher non li converte.");
                    var files = Path.Combine(tmp, "saves");
                    if (!Directory.Exists(files) || !Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories).Any()) throw new InvalidDataException("Il backup non contiene salvataggi.");
                    Backup(titleId, "prima del ripristino", false);
                    var gstage = Path.Combine(Home, "tmp", "stage-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
                    Directory.Move(files, gstage);
                    Swap(titleId, gstage);
                    Log.W("saves restored (" + origin.FormatOrLarp + ") from " + Path.GetFileName(zip));
                    return "Ripristinati " + origin.Files + " file dei salvataggi di " + (origin.PortName ?? P.Port?.Display) + ".";
                }
                var set = Find(tmp);
                var why2 = Incompatible(set, titleId); if (why2 != null) throw new InvalidDataException(why2);
                Backup(titleId, "prima del ripristino", false);
                var stage = Stage(set);
                Swap(titleId, stage);
                Log.W("saves restored from " + Path.GetFileName(zip));
                return "Ripristinati " + set.Slots.Count + " salvataggi (ultimo del " + set.Newest.ToString("dd/MM/yyyy HH:mm") + ").";
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // The origin a backup records about itself (read from the extracted folder).
        static SaveBackup ReadInfo(string dir)
        {
            var b = new SaveBackup();
            var f = Path.Combine(dir, "gimzzy-backup.ini");
            if (!File.Exists(f)) return b;
            foreach (var l in File.ReadAllLines(f))
            {
                var m = Regex.Match(l, @"^(\w+) = (.*)$"); if (!m.Success) continue;
                var v = m.Groups[2].Value.Trim();
                switch (m.Groups[1].Value) { case "port": b.Port = v.Length > 0 ? v : null; break; case "port_name": b.PortName = v.Length > 0 ? v : null; break; case "format": b.Format = v; break; case "layout": b.Layout = v; break; case "files": int.TryParse(v, out b.Files); break; }
            }
            return b;
        }

        // Why a backup cannot go into the port in use: saves written by a runtime of another format. Null when they match.
        public static string CrossRuntime(SaveBackup b)
        {
            var mine = FormatKey(P.Port);
            if (b.FormatOrLarp.Equals(mine, StringComparison.OrdinalIgnoreCase)) return null;
            return "Questo backup viene da " + (b.PortName ?? "un altro port") + " (formato «" + b.FormatOrLarp.Replace("port:", "") + "»), il port in uso è " + (P.Port?.Display ?? "un altro") +
                ". Salvataggi di runtime diversi non sono intercambiabili: il launcher non li converte e non li sovrascrive. Per ripristinarlo usa " + (b.PortName ?? "il port da cui viene") + ".";
        }

        // A copy of a backup to a place the user chose; an existing file there is never replaced.
        public static void Export(SaveBackup b, string target)
        {
            if (File.Exists(target)) throw new IOException("Esiste già " + Path.GetFileName(target) + ": scegli un altro nome.");
            var tmp = target + ".tmp";
            File.Copy(b.File, tmp, true);
            File.Move(tmp, target);
        }

        // ---------- profiles: the active one is in saves\, the others aside in Salvataggi\profili ----------
        public static string CleanProfile(string n)
        {
            n = new string((n ?? "").Where(c => !char.IsControl(c) && Path.GetInvalidFileNameChars().All(x => x != c)).ToArray()).Trim();
            if (n.Length == 0 || n.Length > 40) throw new ArgumentException("Nome del profilo non valido (da 1 a 40 caratteri).");
            return n;
        }
        // The profiles of the saves folder in use, the active one first. A folder without ambito.txt is from before 2.0.1:
        // it belongs to the shared folder of the larp format, the only one profiles had then.
        public static List<string> ProfileNames()
        {
            var list = new List<string> { ActiveProfile };
            foreach (var (_, n) in ProfileDirs())
                if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
            return list;
        }
        static IEnumerable<(string dir, string name)> ProfileDirs()
        {
            if (!Directory.Exists(Profiles)) yield break;
            var scope = Scope;
            foreach (var d in Directory.GetDirectories(Profiles))
            {
                var sf = Path.Combine(d, SaveJournal.ScopeFile);
                var s = File.Exists(sf) ? File.ReadAllText(sf).Trim() : LegacyScope;
                if (!s.Equals(scope, StringComparison.OrdinalIgnoreCase)) continue;
                var f = Path.Combine(d, SaveJournal.NameFile);
                yield return (d, File.Exists(f) ? File.ReadAllText(f).Trim() : Path.GetFileName(d));
            }
        }
        static string ProfileDir(string name) => ProfileDirs().Where(p => p.name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.dir).FirstOrDefault();
        public static void NewProfile(string name, string titleId)
        {
            name = CleanProfile(name);
            if (ProfileNames().Contains(name, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Esiste già un profilo «" + name + "».");
            var d = Path.Combine(Profiles, Safe(name) + "-" + DateTime.Now.ToString("HHmmssfff")); Directory.CreateDirectory(Path.Combine(d, titleId));
            SaveJournal.WriteName(d, name, Scope);
        }
        // The saves in use go to a profile folder of their own and the chosen profile's take their place, through the
        // journal: a crash at any step is finished or undone at the next start, and the saves always keep their profile.
        public static void SwitchProfile(string name, string titleId)
        {
            lock (Gate) SwitchLocked(name, titleId);
        }
        static void SwitchLocked(string name, string titleId)
        {
            RecoverLocked(false);
            if (name.Equals(ActiveProfile, StringComparison.OrdinalIgnoreCase)) return;
            var target = ProfileDir(name) ?? throw new DirectoryNotFoundException("Profilo «" + name + "» non trovato.");
            // a profile from before 2.0.1 does not say which port wrote it: it goes in only if it holds saves of the larp layout
            var incoming = Path.Combine(target, titleId);
            if (!File.Exists(Path.Combine(target, SaveJournal.ScopeFile)) && Directory.Exists(incoming) && Directory.EnumerateFiles(incoming, "*", SearchOption.AllDirectories).Any() && Find(incoming).Slots.Count == 0)
                throw new InvalidDataException("Il profilo «" + name + "» contiene file che non sono salvataggi del motore GIMZZY/larp: probabilmente li ha scritti un altro port. Il launcher non li mette in uso qui; la cartella resta intatta in " + target + ".");
            Backup(titleId, "cambio profilo", false);
            var plan = new SaveSwitchPlan
            {
                Title = titleId, From = ActiveProfile, To = name, Scope = Scope, Current = Root(titleId), Target = target,
                Park = Path.Combine(Profiles, Safe(ActiveProfile) + "-" + DateTime.Now.ToString("yyyyMMddHHmmssfff")),
            };
            SaveJournal.Switch(Journal, plan, n => SetActive(n));
            Log.W("saves profile -> " + name + " (" + plan.Scope + ")");
        }
    }
}
