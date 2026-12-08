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

    public class SaveBackup { public string File, Profile, TitleId, Reason; public DateTime Date; public DateTime? Saved; public int Files; public long Bytes; public bool Auto; }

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
        internal static string SharedSaveTarget(string titleId, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !Title.IsMatch(titleId ?? "")) return null;
            var target = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            var user = Path.GetDirectoryName(target);
            var saves = string.IsNullOrEmpty(user) ? null : Path.GetDirectoryName(user);
            if (string.IsNullOrEmpty(saves) || !Guidish.IsMatch(Path.GetFileName(target)) ||
                !string.Equals(Path.GetFileName(user), EngineUser, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(saves), "saves", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(Path.GetDirectoryName(saves)), titleId, StringComparison.OrdinalIgnoreCase))
                return null;
            return target;
        }

        public static string SharedSaveTarget(string titleId) =>
            SharedSaveTarget(titleId, new IniFile(P.LauncherIni).Get("shared_save_dir"));

        public static string SavesDir(string titleId)
        {
            var shared = SharedSaveTarget(titleId);
            return shared == null ? Path.Combine(P.Data, titleId, "saves") :
                Path.GetDirectoryName(Path.GetDirectoryName(shared));
        }
        public static string ActiveProfile { get { return Get("profilo", "Principale"); } }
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
        public static DateTime? LastSave(string titleId) { var s = Current(titleId); return s.Slots.Count == 0 ? (DateTime?)null : s.Newest; }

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
            var src = SavesDir(titleId);
            if (!Directory.Exists(src) || !Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Any()) return null;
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
                    w.Write("title = " + titleId + "\nprofile = " + ActiveProfile + "\ndate = " + now.ToString("o") + "\nreason = " + reason + "\nauto = " + (auto ? "1" : "0") + "\nfiles = " + files + "\nbytes = " + bytes + "\nsaved = " + saved.Ticks + "\n");
            }
            File.Move(tmp, zip);
            // The archive must read back whole before it counts as a backup.
            using (var z = ZipFile.OpenRead(zip)) if (z.Entries.Count(e => e.FullName.StartsWith("saves/")) != files) throw new IOException("Backup incompleto: " + zip);
            Log.W("saves backup " + name + " (" + reason + ", " + files + " file)");
            if (auto) Prune();
            return new SaveBackup { File = zip, Profile = ActiveProfile, TitleId = titleId, Reason = reason, Date = now, Files = files, Bytes = bytes, Auto = auto };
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
                                switch (m.Groups[1].Value) { case "title": b.TitleId = v; break; case "profile": b.Profile = v; break; case "reason": b.Reason = v; break; case "files": int.TryParse(v, out b.Files); break; case "saved": long t; if (long.TryParse(v, out t)) b.Saved = new DateTime(t); break; case "date": DateTime d; if (DateTime.TryParse(v, out d)) b.Date = d; break; }
                            }
                    }
                }
                catch { b.Reason = "archivio non leggibile"; }
                list.Add(b);
            }
            return list.OrderByDescending(b => b.Date).ToList();
        }

        // Automatic backup before a session: only when something changed since the newest backup.
        public static SaveBackup AutoBackup(string titleId)
        {
            if (Get("backup_auto", "on") != "on") return null;
            var last = LastSave(titleId); if (last == null) return null;
            var newest = List().FirstOrDefault(b => b.TitleId == null || b.TitleId.Equals(titleId, StringComparison.OrdinalIgnoreCase));
            // unchanged since the newest backup: it already holds the latest save (older backups without "saved" compare by date)
            if (newest != null && (newest.Saved ?? newest.Date) >= last.Value && newest.Profile == ActiveProfile) return null;
            return Backup(titleId, "automatico prima dell'avvio", true);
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
        static void Swap(string titleId, string stage)
        {
            var dst = SavesDir(titleId); Directory.CreateDirectory(Path.GetDirectoryName(dst));
            var aside = dst + ".prima-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
            if (Directory.Exists(dst)) Directory.Move(dst, aside);
            try { Directory.Move(stage, dst); }
            catch { if (Directory.Exists(aside)) Directory.Move(aside, dst); throw; }
            if (Directory.Exists(aside)) Directory.Delete(aside, true);
        }

        public enum ImportMode { Replace, NewProfile }
        public static string Import(SaveSet set, string titleId, ImportMode mode, string profileName = null)
        {
            var why = Incompatible(set, titleId); if (why != null) throw new InvalidDataException(why);
            var bak = Backup(titleId, "prima dell'importazione", false);
            var stage = Stage(set);
            if (mode == ImportMode.Replace)
            {
                Swap(titleId, stage);
                Log.W("saves imported (replace) from " + set.SavesRoot);
                return "Importati " + set.Slots.Count + " salvataggi nel profilo «" + ActiveProfile + "»." + (bak != null ? " I precedenti sono nel backup " + Path.GetFileName(bak.File) + "." : "");
            }
            var name = CleanProfile(profileName);
            var pdir = Path.Combine(Profiles, Safe(name));
            if (Directory.Exists(pdir) || name.Equals(ActiveProfile, StringComparison.OrdinalIgnoreCase)) { Directory.Delete(stage, true); throw new InvalidOperationException("Esiste già un profilo «" + name + "»."); }
            Directory.CreateDirectory(pdir);
            Directory.Move(stage, Path.Combine(pdir, titleId)); File.WriteAllText(Path.Combine(pdir, "nome.txt"), name, new UTF8Encoding(false));
            Log.W("saves imported as profile " + name + " from " + set.SavesRoot);
            return "Creato il profilo «" + name + "» con " + set.Slots.Count + " salvataggi. Selezionalo per usarlo.";
        }
        public static string Restore(string zip, string titleId)
        {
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
                var set = Find(tmp);
                var why = Incompatible(set, titleId); if (why != null) throw new InvalidDataException(why);
                Backup(titleId, "prima del ripristino", false);
                var stage = Stage(set);
                Swap(titleId, stage);
                Log.W("saves restored from " + Path.GetFileName(zip));
                return "Ripristinati " + set.Slots.Count + " salvataggi (ultimo del " + set.Newest.ToString("dd/MM/yyyy HH:mm") + ").";
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // ---------- profiles: the active one is in saves\, the others aside in Salvataggi\profili ----------
        public static string CleanProfile(string n)
        {
            n = new string((n ?? "").Where(c => !char.IsControl(c) && Path.GetInvalidFileNameChars().All(x => x != c)).ToArray()).Trim();
            if (n.Length == 0 || n.Length > 40) throw new ArgumentException("Nome del profilo non valido (da 1 a 40 caratteri).");
            return n;
        }
        public static List<string> ProfileNames()
        {
            var list = new List<string> { ActiveProfile };
            if (Directory.Exists(Profiles))
                foreach (var d in Directory.GetDirectories(Profiles))
                {
                    var f = Path.Combine(d, "nome.txt"); var n = File.Exists(f) ? File.ReadAllText(f).Trim() : Path.GetFileName(d);
                    if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
                }
            return list;
        }
        static string ProfileDir(string name)
        {
            if (!Directory.Exists(Profiles)) return null;
            foreach (var d in Directory.GetDirectories(Profiles))
            {
                var f = Path.Combine(d, "nome.txt"); var n = File.Exists(f) ? File.ReadAllText(f).Trim() : Path.GetFileName(d);
                if (n.Equals(name, StringComparison.OrdinalIgnoreCase)) return d;
            }
            return null;
        }
        public static void NewProfile(string name, string titleId)
        {
            name = CleanProfile(name);
            if (ProfileNames().Contains(name, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Esiste già un profilo «" + name + "».");
            var d = Path.Combine(Profiles, Safe(name) + "-" + DateTime.Now.ToString("HHmmssfff")); Directory.CreateDirectory(Path.Combine(d, titleId));
            File.WriteAllText(Path.Combine(d, "nome.txt"), name, new UTF8Encoding(false));
        }
        public static void SwitchProfile(string name, string titleId)
        {
            if (name.Equals(ActiveProfile, StringComparison.OrdinalIgnoreCase)) return;
            var target = ProfileDir(name) ?? throw new DirectoryNotFoundException("Profilo «" + name + "» non trovato.");
            Backup(titleId, "cambio profilo", false);
            var cur = SavesDir(titleId); var incoming = Path.Combine(target, titleId);
            var park = Path.Combine(Profiles, Safe(ActiveProfile) + "-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
            Directory.CreateDirectory(park); File.WriteAllText(Path.Combine(park, "nome.txt"), ActiveProfile, new UTF8Encoding(false));
            if (Directory.Exists(cur)) Directory.Move(cur, Path.Combine(park, titleId));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cur));
                if (Directory.Exists(incoming)) Directory.Move(incoming, cur); else Directory.CreateDirectory(cur);
            }
            catch
            {
                if (Directory.Exists(Path.Combine(park, titleId)) && !Directory.Exists(cur)) Directory.Move(Path.Combine(park, titleId), cur);
                throw;
            }
            // Other titles' saves of the profile coming in stay in its folder; an empty one goes.
            if (!Directory.EnumerateFileSystemEntries(target).Any(e => !e.EndsWith("nome.txt"))) Directory.Delete(target, true);
            Set("profilo", name);
            Log.W("saves profile -> " + name);
        }
    }
}
