// Ports: GIMZZY, LARP, LarpCity and any other build of a game engine, installed side by side and chosen before playing.
//
// Layout under the launcher's folder:
//   bin\                       the port that came with the package (kept where it always was: the updater and the fixes use it)
//   ports\<id>\bin\            every other port, each with its own options.ini and backups (ports\<id>\UserData\backups)
//   UserData\ports.json        which ports are installed, which one plays, whose engine settings are in place
//   UserData\ports\<id>\       what the launcher keeps per port: the engine's own default options, the profile of its program
//
// What a port can do is read from the port itself, never from a list written for one version: the options its engine reads
// (the LARP_* variables and --flags named in its program), the settings described in its bin\settings-template.ini, the
// files listed in its manifest. Changing port or version puts the new engine's defaults in place (the old files go to
// a backup); saves, the launcher's preferences and the user's content are never touched.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    // How the launcher starts a port's engine. larp: "<engine> run <game exe> --execute" with LARP_DATA_DIR and LARP_CACHE_DIR,
    // the contract of the larp family (GIMZZY, LARP, LarpCity). custom: the arguments the user confirmed in the guided setup.
    public static class Contract { public const string Larp = "larp", Custom = "custom"; }

    [DataContract]
    public sealed class EngineProfile
    {
        [DataMember] public long Size;
        [DataMember] public long Modified;                 // UTC ticks of the program file
        [DataMember] public string Sha256;
        [DataMember] public List<string> Env = new List<string>();     // LARP_* variables named in the program
        [DataMember] public List<string> Flags = new List<string>();   // --options named in the program
        [DataMember] public List<string> Keys = new List<string>();    // of the words asked for, those the program contains
        [DataMember] public bool Gimzzy;                    // "GIMZZY build" attribution
        [DataMember] public string EmbeddedVersion;
        [DataMember] public int Reader;                     // EngineScanner.Version that read it: an older reading is redone
        public bool HasEnv(string name) { return Env.Contains(name, StringComparer.Ordinal); }
        public bool HasFlag(string flag) { return Flags.Contains(flag, StringComparer.Ordinal); }
        public bool HasKey(string key) { return Keys.Contains(key, StringComparer.Ordinal); }
        public bool LarpContract => HasEnv("LARP_DATA_DIR") || HasEnv("LARP_CACHE_DIR");
    }

    [DataContract]
    public sealed class PortEntry
    {
        [DataMember] public string Id;
        [DataMember] public string Name;
        [DataMember] public string Version;
        [DataMember] public string Root;        // "." for the port in the launcher's own bin\, else "ports\<id>"
        [DataMember] public string Engine;      // program file name inside bin\
        [DataMember] public string Contract;
        [DataMember] public string Args;        // custom contract: arguments, with {game_exe} and {game_dir}
        [DataMember] public bool Verified;      // started and answered (larp: --version; custom: a session that lasted)
        [DataMember] public string VerifiedNote;
        [DataMember] public string Source;      // ZIP it was installed from
        [DataMember] public string Sha256;      // of that ZIP, computed at install
        [DataMember] public string Installed;   // ISO date
        [DataMember] public EngineProfile Profile;
        [DataMember] public string ProfileId;       // the catalog profile its structure matched, if any
        [DataMember] public string Family;
        [DataMember] public string FamilySource;
        [DataMember] public string Provenance;      // ufficiale | pubblicato | locale | sconosciuta, for the ZIP it came from
        [DataMember] public string ProvenanceNote;
        [DataMember] public string Arch;
        [DataMember] public string Kind;            // full | update: how the version in place arrived
        [DataMember] public List<string> Env;       // NAME=value the profile or the package's manifest asks for
        [DataMember] public string Release;         // owner/repo on GitHub it was imported from, to look for updates
        [DataMember] public string Homepage;
        // EmitDefaultValue false: a register written before this field existed must come back unchanged when the
        // launcher rewrites it over an older profile (no "UpdateRepo": null appearing in the user's ports.json);
        // a declared repository is written and read back as before.
        [DataMember(EmitDefaultValue = false)] public string UpdateRepo;   // repository the package declares for its updates, when it declares one
        [DataMember] public RuntimeSpec Runtime;        // from the profile or the package's manifest
        [DataMember] public string RuntimeConsent;      // fingerprint of the runtime description the user allowed
        [DataMember] public string SaveFormat;          // ports with the same format may share saves
        [DataMember] public string SavesMode;           // shared | isolated; null: shared (ports installed before 2.0)
        [DataMember] public string ReleaseTag;          // the GitHub release the version in place came from
        [DataMember] public string Channel;             // null: stable releases only; "prerelease": pre-releases too
        [DataMember] public string GpuVariant;          // null: this PC's card; nvidia | amd | intel | generic
        public bool Builtin => Root == ".";
        // No version declared is shown as no version, never as a made-up one ("0.0.0", "sconosciuta").
        public string Display => Name + (string.IsNullOrEmpty(Version) || Version == "0.0.0" || Version == "sconosciuta" || Version == "?" ? "" : " " + Version);
        // Settings written for one engine are not left to another: a different port or version is a different signature.
        // The program alone changing (GIMZZY's fixes rebuild it, the chosen icons are written into it) keeps the settings.
        public string Signature => Id + "|" + Regex.Replace(Version ?? "?", @"\+.*$", "");
    }

    [DataContract]
    public sealed class PortsState
    {
        [DataMember] public int Schema = 1;
        [DataMember] public string Active;
        [DataMember] public List<PortEntry> Ports = new List<PortEntry>();
        [DataMember] public string SettingsFor;    // signature of the engine whose settings are in place
        [DataMember] public string LastRun;        // signature of the engine that last ran the game
    }

    public enum PortMatch { New, Update, Reinstall, Older }

    // What an archive would do: install a new port or replace the version of one already there.
    public sealed class PortProposal
    {
        public string Id, Name;
        public string NameSource;
        public PortMatch Match;
        public PortEntry Existing;
        public bool Recognized;     // the engine follows a contract the launcher knows; otherwise the guided setup asks how to start it
        public string Contract;
        public bool Update;         // an incremental package, applied over the installed version of Existing
        public string Args;         // a custom contract's arguments, when a profile or the manifest gives them
        public RuntimeSpec Runtime; // a runtime description from the manifest or the matching profile
        public PortAnalysis Analysis;
    }

    public static class PortIdentity
    {
        static readonly Regex Version = new Regex(@"[-_ .]*v?\d+(\.\d+){0,3}.*$", RegexOptions.IgnoreCase);
        static readonly Regex Noise = new Regex(@"[-_ .]+(win(dows)?(64|32)?|x64|x86|amd64|full|release|portable|build|setup|pkg|package|port)$", RegexOptions.IgnoreCase);

        // The installed port a manifest speaks of: ports are registered under IdOf(name), so a declared id such as
        // "collaudo-alfa" is read the same way, then the name; null when none is installed.
        public static PortEntry Match(IEnumerable<PortEntry> installed, PortManifest m)
        {
            if (m == null || installed == null) return null;
            var list = installed as IList<PortEntry> ?? installed.ToList();
            foreach (var id in new[] { m.Id, IdOf(m.Id), IdOf(m.Name) })
                if (!string.IsNullOrEmpty(id) && list.FirstOrDefault(p => p.Id == id) is PortEntry e) return e;
            return null;
        }

        public static string IdOf(string name)
        {
            var id = Regex.Replace((name ?? "").ToLowerInvariant(), "[^a-z0-9]", "");
            if (id.Contains("gimzzy")) return "gimzzy";
            return id.Length == 0 ? null : id.Length > 40 ? id.Substring(0, 40) : id;
        }

        // A readable name from a folder or file name: "LarpCity_v1.2.0-win64" → "LarpCity", "larp-0.5.0" → "LARP".
        public static string NameFrom(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var n = Path.GetFileNameWithoutExtension(text.TrimEnd('/', '\\'));
            if (n.Length == 0) n = text;
            n = Version.Replace(n, "");
            for (int i = 0; i < 3; i++) n = Noise.Replace(n, "");
            n = n.Trim(' ', '-', '_', '.');
            if (n.Length < 2) return null;
            if (n.Equals("larp", StringComparison.OrdinalIgnoreCase)) return "LARP";
            return n.Length > 40 ? n.Substring(0, 40) : n;
        }

        public static (string name, string from) Of(PackagePlan plan)
        {
            if (!string.IsNullOrWhiteSpace(plan.DeclaredName)) return (Clean(plan.DeclaredName), "bin\\version.ini");
            if (plan.HasAttribution) return ("GIMZZY", "attribuzione \"GIMZZY build\" nel motore");
            if (plan.Container != null) { var c = NameFrom(plan.Container.Split('/').Last()); if (c != null) return (c, "cartella \"" + plan.Container + "\""); }
            var z = NameFrom(Path.GetFileName(plan.Zip ?? "")); if (z != null) return (z, "nome del file");
            return (NameFrom(plan.EngineName) ?? "Port", "nome del programma");
        }

        static string Clean(string s) { s = Regex.Replace(s.Trim(), @"\s+", " "); return s.Length > 40 ? s.Substring(0, 40) : s; }
    }

    public static class EngineScanner
    {
        static readonly Regex EnvRx = new Regex(@"LARP_[A-Z0-9_]{2,48}", RegexOptions.CultureInvariant);

        // 3: compilers pack string constants end to end, with nothing between them ("LARP_WINDOW_TITLELARP_ICON_SMALL"), and
        // command-line parsers keep long options without their dashes ("console"): the names the launcher knows are looked
        // for inside the text, and runs of variables are split where the next one starts. One pass over the file, on its
        // printable text only, with the SHA-256 computed from the same reads.
        public const int Version = 3;
        static readonly Regex NextVar = new Regex("(?<=.)(?=LARP_)", RegexOptions.CultureInvariant);

        // Reads the program as bytes, never runs or loads it. keys: words whose presence matters (settings, options);
        // names: variables (LARP_…) and options (--…) the launcher can pass.
        public static EngineProfile Scan(string exe, IEnumerable<string> keys = null, IEnumerable<string> names = null)
        {
            var fi = new FileInfo(exe);
            var p = new EngineProfile { Size = fi.Length, Modified = fi.LastWriteTimeUtc.Ticks, Reader = Version };
            var env = new HashSet<string>(StringComparer.Ordinal); var flags = new HashSet<string>(StringComparer.Ordinal); var found = new HashSet<string>(StringComparer.Ordinal);
            var m = new Matcher();
            foreach (var n in (names ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)).Distinct())
            {
                var name = n; var look = n.StartsWith("--") ? n.Substring(2) : n;
                if (look.Length >= Matcher.Prefix) m.Add(look, false, () => (name.StartsWith("--") ? flags : env).Add(name));
            }
            var shortKeys = new List<string>();
            foreach (var k in (keys ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrEmpty(k) && k.Length <= 64).Distinct())
            {
                var key = k;
                if (k.Length < Matcher.Prefix) shortKeys.Add(k); else m.Add(k, k.Length < 6, () => found.Add(key));
            }
            var markers = new PackageInspector.VersionMarkers();
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                using (var s = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
                    foreach (var text in ExeText.Chunks(s, (b, n) => sha.TransformBlock(b, 0, n, null, 0)))
                    {
                        foreach (Match x in EnvRx.Matches(text)) foreach (var v in NextVar.Split(x.Value)) if (v.Length >= 7) env.Add(v);
                        m.Run(text);
                        foreach (var k in shortKeys) if (!found.Contains(k) && WholeWord(text, k)) found.Add(k);
                        if (!p.Gimzzy && text.Contains("GIMZZY build")) p.Gimzzy = true;
                        markers.Read(text);
                    }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                p.Sha256 = Sha256Text.ToHex(sha.Hash);
            }
            p.EmbeddedVersion = markers.Result;
            p.Env = env.OrderBy(x => x, StringComparer.Ordinal).ToList();
            p.Flags = flags.OrderBy(x => x, StringComparer.Ordinal).ToList();
            p.Keys = found.OrderBy(x => x, StringComparer.Ordinal).ToList();
            return p;
        }

        // Many words looked for in one pass: candidates are picked by their first four characters, so the time depends on
        // the text, not on how many words are searched. A word is reported once.
        sealed class Matcher
        {
            public const int Prefix = 4;
            readonly Dictionary<long, List<(string word, bool whole, Action hit)>> byPrefix = new Dictionary<long, List<(string, bool, Action)>>();
            readonly bool[] firstTwo = new bool[128 * 128];
            readonly HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);
            static long Key(string t, int i) { return t[i] | (long)t[i + 1] << 16 | (long)t[i + 2] << 32 | (long)t[i + 3] << 48; }
            public void Add(string word, bool whole, Action hit)
            {
                if (word.Any(c => c >= 128)) return;
                var k = Key(word, 0);
                if (!byPrefix.TryGetValue(k, out var l)) byPrefix[k] = l = new List<(string, bool, Action)>();
                l.Add((word, whole, hit));
                firstTwo[word[0] + word[1] * 128] = true;
            }
            public void Run(string t)
            {
                if (byPrefix.Count == 0) return;
                for (int i = 0, end = t.Length - Prefix; i <= end; i++)
                {
                    char a = t[i], b = t[i + 1];
                    if (a >= 128 || b >= 128 || !firstTwo[a + b * 128]) continue;
                    if (!byPrefix.TryGetValue(Key(t, i), out var l)) continue;
                    foreach (var (word, whole, hit) in l)
                    {
                        if (done.Contains(word) || i + word.Length > t.Length || string.CompareOrdinal(t, i, word, 0, word.Length) != 0) continue;
                        if (whole && ((i > 0 && IsWordChar(t[i - 1])) || (i + word.Length < t.Length && IsWordChar(t[i + word.Length])))) continue;
                        done.Add(word); hit();
                    }
                }
            }
        }

        static bool WholeWord(string text, string word)
        {
            int i = 0;
            while ((i = text.IndexOf(word, i, StringComparison.Ordinal)) >= 0)
            {
                bool before = i == 0 || !IsWordChar(text[i - 1]);
                bool after = i + word.Length >= text.Length || !IsWordChar(text[i + word.Length]);
                if (before && after) return true;
                i += word.Length;
            }
            return false;
        }
        static bool IsWordChar(char c) { return char.IsLetterOrDigit(c) || c == '_'; }

        public static bool Current(EngineProfile p, string exe)
        {
            if (p == null || !File.Exists(exe)) return false;
            var fi = new FileInfo(exe);
            return p.Reader == Version && fi.Length == p.Size && fi.LastWriteTimeUtc.Ticks == p.Modified;
        }
    }

    public sealed partial class PortRegistry
    {
        public readonly string Root;           // the launcher's folder
        public PortsState State { get; private set; } = new PortsState();
        public Action<string> Log = s => { };
        // Installs, probes and the end of a session change the list from other threads while the window reads it: every change
        // is made under this lock, and the list of ports is replaced, never modified, so a reader never sees it half-changed.
        readonly object sync = new object();

        public PortRegistry(string root) { Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar); }

        public string UserData => Path.Combine(Root, "UserData");
        public string File_ => Path.Combine(UserData, "ports.json");
        public string PortsDir => Path.Combine(Root, "ports");
        public string StateDir(string id) => Path.Combine(UserData, "ports", id);
        public string RootOf(PortEntry e) => e.Builtin ? Root : Path.Combine(Root, e.Root);
        public string BinOf(PortEntry e) => Path.Combine(RootOf(e), "bin");
        public string ExeOf(PortEntry e) => PackageInstaller.EngineIn(BinOf(e), e.Engine);
        public InstallLayout LayoutOf(PortEntry e) => new InstallLayout(RootOf(e)) { Free = FreeSpace };
        public PortEntry Active => State.Ports.FirstOrDefault(p => p.Id == State.Active) ?? State.Ports.FirstOrDefault();
        public PortEntry Find(string id) => State.Ports.FirstOrDefault(p => p.Id == id);

        // ---------- load and save ----------
        public PortRegistry Load() { lock (sync) return LoadLocked(); }
        PortRegistry LoadLocked()
        {
            State = new PortsState();
            LoadCatalog();
            bool fresh = !File.Exists(File_);
            try
            {
                if (File.Exists(File_))
                    using (var s = File.OpenRead(File_)) State = (PortsState)new DataContractJsonSerializer(typeof(PortsState)).ReadObject(s) ?? new PortsState();
            }
            catch (Exception e)
            {
                // a damaged list is set aside and rebuilt from what is installed: ports are found again on disk
                Log("ports.json unreadable, rebuilt: " + e.Message);
                try { File.Copy(File_, File_ + ".danneggiato-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), true); } catch { }
                State = new PortsState();
            }
            if (State.Ports == null) State.Ports = new List<PortEntry>();
            Discover();
            // first start of a launcher that knows ports, over an existing install: the settings in place are this engine's own
            if (fresh && Active != null && State.SettingsFor == null)
            {
                State.SettingsFor = State.LastRun = Active.Signature;
                try { SaveLocked(); } catch (Exception e) { Log("ports.json not saved: " + e.Message); }
            }
            return this;
        }

        public void Save() { lock (sync) SaveLocked(); }
        void SaveLocked()
        {
            Directory.CreateDirectory(UserData);
            var tmp = File_ + ".new";
            using (var s = File.Create(tmp))
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(s, Encoding.UTF8, true, true, "  "))
                new DataContractJsonSerializer(typeof(PortsState)).WriteObject(w, State);
            SafeWrite.Commit(tmp, File_);
        }

        // The package's own bin\ and every ports\<id>\bin\ are ports, listed or not; listed ports whose folder is gone are dropped.
        void Discover()
        {
            bool changed = false;
            var list = new List<PortEntry>(State.Ports);
            changed |= list.RemoveAll(p => p.Id == null || p.Root == null || ExeOf(p) == null) > 0;
            State.Ports = list;
            var builtinExe = PackageInstaller.EngineIn(Path.Combine(Root, "bin"));
            if (builtinExe != null && !list.Any(p => p.Builtin))
            {
                list.Insert(0, Describe(".", builtinExe, null)); changed = true;
            }
            if (Directory.Exists(PortsDir))
            {
                var pending = PendingRoots();
                foreach (var d in Directory.EnumerateDirectories(PortsDir))
                {
                    if (Path.GetFileName(d).StartsWith(".")) continue;   // a removal left half-way
                    var rel = "ports" + Path.DirectorySeparatorChar + Path.GetFileName(d);
                    if (list.Any(p => string.Equals(p.Root, rel, StringComparison.OrdinalIgnoreCase))) continue;
                    if (pending.Contains(rel)) continue;                 // a first install cut short: offered again, never taken as a port
                    var exe = PackageInstaller.EngineIn(Path.Combine(d, "bin"));
                    if (exe == null) continue;
                    list.Add(Describe(rel, exe, Path.GetFileName(d))); changed = true;
                }
            }
            foreach (var p in list) changed |= RefreshLocked(p);
            if (State.Active == null || Find(State.Active) == null) { State.Active = State.Ports.FirstOrDefault()?.Id; changed = true; }
            if (changed) try { SaveLocked(); } catch (Exception e) { Log("ports.json not saved: " + e.Message); }
        }

        PortEntry Describe(string rel, string exe, string folderId)
        {
            var bin = Path.GetDirectoryName(exe);
            var e = new PortEntry { Root = rel, Engine = Path.GetFileName(exe), Installed = DateTime.Now.ToString("s", CultureInfo.InvariantCulture) };
            e.Version = PackageInstaller.InstalledVersion(new InstallLayout(Path.GetDirectoryName(bin)));
            e.Profile = ScanSafe(exe);
            string name = null;
            var vi = Path.Combine(bin, "version.ini");
            if (File.Exists(vi)) { var m = Regex.Match(File.ReadAllText(vi), @"(?im)^\s*(?:name|product|port)\s*=\s*([^;#\r\n]+?)\s*$"); if (m.Success) name = m.Groups[1].Value.Trim().Trim('"', '\''); }
            if (name == null && e.Profile?.Gimzzy == true) name = "GIMZZY";
            if (name == null && folderId != null) name = folderId;
            if (name == null) name = PortIdentity.NameFrom(e.Engine) ?? "Port";
            e.Name = name;
            e.Id = UniqueId(folderId ?? PortIdentity.IdOf(name) ?? "port");
            e.Contract = (e.Profile?.LarpContract ?? false) || e.Engine.Equals("larp.exe", StringComparison.OrdinalIgnoreCase) ? Contract.Larp : Contract.Custom;
            return e;
        }

        string UniqueId(string id)
        {
            if (Find(id) == null) return id;
            for (int i = 2; ; i++) if (Find(id + i) == null) return id + i;
        }

        // The program changed on disk (updated, fixed, restored): read its version and what it supports again.
        public bool Refresh(PortEntry p) { lock (sync) return RefreshLocked(p); }
        bool RefreshLocked(PortEntry p)
        {
            var exe = ExeOf(p);
            if (exe == null) return false;
            bool changed = false;
            if (!EngineScanner.Current(p.Profile, exe)) { p.Profile = ScanSafe(exe); changed = true; }
            if (changed || p.ProfileId == null && p.Family == null) changed |= MatchProfile(p, exe);
            var v = PackageInstaller.InstalledVersion(LayoutOf(p));
            if (v != p.Version) { p.Version = v; p.Verified = false; p.VerifiedNote = null; changed = true; }
            return changed;
        }

        // Words the profile records the presence of: the options the launcher knows how to present, and every key a template describes.
        public static readonly List<string> KnownKeys = new List<string>();
        // Variables and options the launcher can pass to an engine.
        public static readonly List<string> KnownNames = new List<string>();
        EngineProfile ScanSafe(string exe)
        {
            try { return EngineScanner.Scan(exe, KnownKeys, KnownNames); }
            catch (Exception e) { Log("engine scan " + exe + ": " + e.Message); return null; }
        }

        // ---------- what an archive is ----------
        public PortProposal Propose(PackagePlan plan, string asPortId = null, PortAnalysis analysis = null)
        {
            var (name, from) = PortIdentity.Of(plan);
            var m = analysis?.Manifest;
            ApplyManifestVersion(plan, m);   // the preview and the match below see the manifest's version, not a guess
            if (!string.IsNullOrWhiteSpace(m?.Name)) { name = m.Name.Trim(); from = m.Path; }
            if (asPortId == null && m != null && (m.Id != null || plan.IsUpdate)) asPortId = (PortIdentity.Match(State.Ports, m) ?? Find(PortIdentity.IdOf(name) ?? ""))?.Id;
            // a new port registers under the id its manifest declares (normalized as ids are), so the next
            // package of the same port, naming the same id, finds it instead of installing beside it
            var id = PortIdentity.IdOf(m?.Id) ?? PortIdentity.IdOf(name) ?? "port";
            var prop = new PortProposal { Id = id, Name = name, NameSource = from };
            prop.Existing = asPortId != null ? Find(asPortId) : Find(id);
            if (prop.Existing != null)
            {
                prop.Id = prop.Existing.Id;
                int c = plan.Version == null ? 1 : Semver.Compare(plan.Version, prop.Existing.Version);
                prop.Match = c > 0 ? PortMatch.Update : c == 0 ? PortMatch.Reinstall : PortMatch.Older;
            }
            else prop.Match = PortMatch.New;
            prop.Analysis = analysis;
            prop.Update = plan.IsUpdate;
            var declared = m?.Contract ?? analysis?.Profile?.Contract;
            if (plan.IsUpdate && prop.Existing != null) { prop.Recognized = true; prop.Contract = prop.Existing.Contract; }
            else if (declared != null) { prop.Recognized = true; prop.Contract = declared; }
            else
            {
                prop.Recognized = plan.EngineName.Equals("larp.exe", StringComparison.OrdinalIgnoreCase) || plan.HasAttribution;
                prop.Contract = prop.Recognized ? Contract.Larp : (prop.Existing?.Contract ?? Contract.Custom);
            }
            if (declared == Contract.Custom && !string.IsNullOrWhiteSpace(m?.Args ?? analysis?.Profile?.Args)) prop.Args = m?.Args ?? analysis.Profile.Args;
            prop.Runtime = m?.Runtime ?? analysis?.Profile?.Runtime;
            // a runtime that says how it starts is known, whatever its program is called
            if (prop.Runtime?.Launches == true && !(plan.IsUpdate && prop.Existing != null)) { prop.Recognized = true; prop.Contract = declared ?? Contract.Custom; }
            return prop;
        }

        // Installs (or updates) a port from a ZIP whose SHA-256 the launcher computed when it was chosen. The installer works in a
        // staging folder, keeps a backup of what it replaces and puts it back if anything fails; a new port's folder is removed.
        public (PortEntry port, InstallResult result) Install(string zip, string sha256, PortProposal prop, string preferredEngine, string customArgs,
            Func<bool> running, Action<InstallProgress> progress, CancellationToken ct = default(CancellationToken), string release = null, string releaseTag = null)
        {
            var a = prop.Analysis;
            bool update = prop.Update;
            if (update && prop.Existing == null) throw new PackageException(ProblemKind.Structure, "Questo è un aggiornamento incrementale: va applicato a un port già installato. Installa prima il pacchetto completo (FULL).");
            if (a != null && a.Conflicts.Count > 0) throw new PackageException(ProblemKind.Structure, "Pacchetto non installabile: " + string.Join("; ", a.Conflicts) + ".");
            bool isNew = prop.Existing == null;
            var id = isNew ? UniqueId(prop.Id) : prop.Existing.Id;
            var rel = isNew ? "ports" + Path.DirectorySeparatorChar + id : prop.Existing.Root;
            var root = rel == "." ? Root : Path.Combine(Root, rel);
            if (isNew && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
                throw new PackageException(ProblemKind.Structure, "La cartella " + rel + " esiste già e non è un port registrato: spostala o rinominala, poi riprova.");
            // a first install is noted before its folder exists: cut short, the next start knows what the folder is
            if (isNew) MarkPending(new PendingInstall { Id = id, Rel = rel, Name = prop.Name, Zip = Path.GetFullPath(zip), Sha256 = sha256, Release = release, Tag = releaseTag, Engine = preferredEngine, Args = customArgs });
            Directory.CreateDirectory(root);
            InstallResult result; PackagePlan plan = null;
            try
            {
                result = PackageInstaller.Install(zip, sha256, new InstallLayout(root) { Free = FreeSpace }, running, progress, p =>
                {
                    plan = p;
                    if (a?.Manifest != null)
                    {
                        p.Delete.AddRange(a.Manifest.Delete);
                        ApplyManifestVersion(p, a.Manifest);   // safety net, with the same normalization as the preview
                    }
                    ApplyPeVersion(p, a);   // the preview's last-resort version, so install and preview agree
                    if (p.IsUpdate && p.Version == null) return "L'aggiornamento non dichiara la versione a cui porta il port (version.ini o port.json): non viene applicato, per non confondere la versione installata.";
                    if (p.IsUpdate && p.Delete.Any(d => d.Equals(p.EngineName, StringComparison.OrdinalIgnoreCase))) return "L'aggiornamento chiede di eliminare il programma del motore: rifiutato.";
                    return null;
                }, Log, ct, preferredEngine, update ? prop.Existing.Engine : null);
            }
            catch
            {
                if (isNew) try { Directory.Delete(root, true); ClearPending(id); } catch (Exception e) { Log("new port folder not removed: " + e.Message); }
                throw;
            }
            lock (sync)
            {
            var entry = prop.Existing ?? new PortEntry { Id = id, Root = rel };
            entry.Name = isNew ? prop.Name : entry.Name;
            entry.Engine = plan.EngineName;
            entry.Contract = prop.Contract;
            if (entry.Contract == Contract.Custom && (customArgs ?? prop.Args) != null) entry.Args = customArgs ?? prop.Args;
            entry.Source = Path.GetFileName(zip); entry.Sha256 = sha256;
            entry.Kind = plan.IsUpdate ? "update" : "full";
            if (a != null)
            {
                // A package that arrived from a GitHub release is never stored as a local import, whatever
                // the analysis guessed from where the file was sitting.
                entry.Provenance = a.Provenance == Provenance.Official ? "ufficiale"
                    : a.Provenance == Provenance.Published ? "pubblicato"
                    : a.Provenance == Provenance.Local && release == null ? "locale" : "sconosciuta";
                entry.ProvenanceNote = a.ProvenanceNote;
                if (a.Arch != null) entry.Arch = a.Arch;
                var env = new List<string>(a.Profile?.Env ?? new List<string>()); env.AddRange(a.Manifest?.Env ?? new List<string>());
                if (!plan.IsUpdate || env.Count > 0) entry.Env = env;
                if (a.Manifest?.Homepage != null) entry.Homepage = a.Manifest.Homepage;
                if (a.Manifest?.UpdateRepository != null) entry.UpdateRepo = a.Manifest.UpdateRepository;
                // a package that declares where its updates live is tied to that repository for good, so the next
                // versions arrive from its GitHub releases instead of another ZIP picked by hand; an association the
                // user already made is never replaced by what a later package declares
                if (entry.Release == null && a.Manifest?.UpdateRepository != null) entry.Release = a.Manifest.UpdateRepository;
                if (a.Family != null) { entry.Family = a.Family; entry.FamilySource = a.FamilySource; }
            }
            if (release != null) entry.Release = release;
            if (prop.Runtime != null || !plan.IsUpdate)
            {
                if (RuntimePolicy.Fingerprint(prop.Runtime) != RuntimePolicy.Fingerprint(entry.Runtime)) entry.RuntimeConsent = null;   // changed: asked again
                entry.Runtime = prop.Runtime;
            }
            entry.SaveFormat = entry.Runtime?.SaveFormat ?? (entry.Contract == Contract.Larp ? "larp" : entry.SaveFormat);
            if (isNew) entry.SavesMode = entry.SaveFormat == "larp" ? "shared" : "isolated";
            entry.Installed = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
            entry.Profile = null; entry.Verified = false; entry.VerifiedNote = null;
            RefreshLocked(entry);
            if (isNew) State.Ports = State.Ports.Concat(new[] { entry }).ToList();
            if (!plan.IsUpdate) SaveDefaults(entry, zip, plan);
            SaveChangelogLocked(entry, entry.Version, plan.Notes, a?.Manifest?.Changelog);
            SaveLocked();
            }
            if (isNew) ClearPending(id);
            var installed = Find(id);
            if (installed != null) Prune(installed, KeepVersions);
            return (installed, result);
        }

        // The engine's own options.ini from the archive, kept so "back to defaults" means this version's defaults.
        public void SaveDefaults(PortEntry e, string zip, PackagePlan plan)
        {
            if (plan == null) return;
            try
            {
                var dir = StateDir(e.Id); Directory.CreateDirectory(dir);
                var target = Path.Combine(dir, "options-predefinite.ini");
                var item = plan.RootFiles.FirstOrDefault(f => f.rel.Equals("options.ini", StringComparison.OrdinalIgnoreCase));
                if (item.item == null) { if (File.Exists(target)) File.Delete(target); return; }
                using (var z = ZipFile.OpenRead(zip))
                {
                    var entry = z.GetEntry(item.item.Path) ?? z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(item.item.Path, StringComparison.OrdinalIgnoreCase));
                    if (entry == null || entry.Length > 1 << 20) return;
                    using (var src = entry.Open()) using (var dst = File.Create(target)) src.CopyTo(dst);
                }
            }
            catch (Exception ex) { Log("default options of " + e.Id + " not kept: " + ex.Message); }
        }

        // ---------- choosing ----------
        public void Activate(string id)
        {
            lock (sync)
            {
                var p = Find(id) ?? throw new InvalidOperationException("Port non installato: " + id);
                State.Active = p.Id;
                SaveLocked();
            }
        }

        // The engine settings in place belong to another port or version: the caller backs them up and puts the new defaults.
        public bool SettingsStale => Active != null && State.SettingsFor != Active.Signature;
        public bool FirstRunOfThisEngine => Active != null && State.LastRun != Active.Signature;

        // Moves the given settings files into a dated backup folder and writes the new engine's defaults where it has them.
        // Returns the backup folder, or null when there was nothing to move.
        public string ResetSettings(IEnumerable<(string file, string defaults)> files) { lock (sync) return ResetLocked(files); }
        string ResetLocked(IEnumerable<(string file, string defaults)> files)
        {
            var a = Active ?? throw new InvalidOperationException("Nessun port installato.");
            string backup = null;
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            foreach (var (file, defaults) in files)
            {
                if (File.Exists(file))
                {
                    backup = backup ?? Path.Combine(UserData, "backups", "impostazioni-motore", stamp + "_" + Safe(State.SettingsFor ?? "precedenti"));
                    Directory.CreateDirectory(backup);
                    var name = Path.GetFileName(file); var target = Path.Combine(backup, name);
                    for (int i = 2; File.Exists(target); i++) target = Path.Combine(backup, Path.GetFileNameWithoutExtension(name) + "-" + i + Path.GetExtension(name));
                    File.Copy(file, target);
                    File.Delete(file);
                }
                if (defaults != null && File.Exists(defaults)) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.Copy(defaults, file, true); }
            }
            State.SettingsFor = a.Signature;
            SaveLocked();
            Log("engine settings reset for " + a.Signature + (backup != null ? ", previous in " + backup : ""));
            return backup;
        }

        public void MarkRun(bool ok, string note)
        {
            lock (sync)
            {
                var a = Active; if (a == null) return;
                State.LastRun = a.Signature;
                if (ok && !a.Verified) { a.Verified = true; a.VerifiedNote = note; }
                SaveLocked();
            }
        }

        public void MarkVerified(PortEntry p, bool ok, string note)
        {
            lock (sync)
            {
                // a probe that answers after the port was updated or removed says nothing about what is installed now
                if (!State.Ports.Contains(p)) return;
                p.Verified = ok; p.VerifiedNote = note; SaveLocked();
            }
        }

        // Removes a port the user installed (never the package's own bin\). Saves and settings are not in its folder.
        // Returns the folder where the port's own saves were kept, or null when it had none.
        public string Remove(string id)
        {
            var p = Find(id) ?? throw new InvalidOperationException("Port non installato: " + id);
            if (p.Builtin) throw new InvalidOperationException("Il port incluso nel pacchetto non si rimuove: si aggiorna con un nuovo ZIP.");
            var root = RootOf(p);
            if (!SafeZip.IsUnder(root, PortsDir)) throw new InvalidOperationException("Cartella del port fuori da ports\\: non rimossa.");
            string kept = null;
            using (InstallLock.Take(root))
                if (Directory.Exists(root))
                {
                    // a file still open (the game, an antivirus scan) would leave a half-deleted port: wait, then take the folder
                    // out in one move, and only then delete it
                    try { FileLocks.WaitFree(new[] { root }); }
                    catch (FileHeldException h) { throw new PackageException(ProblemKind.Locked, "Port non rimosso: " + h.Describe(root) + ". Chiudi quel programma e riprova: non è stato cancellato nulla.", h); }
                    kept = KeepSaves(p, root);
                    var gone = Path.Combine(PortsDir, "." + id + "-rimozione-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                    FileLocks.Retry(() => Directory.Move(root, gone), root);
                    try { Directory.Delete(gone, true); } catch (Exception e) { Log("removed port folder not fully deleted: " + e.Message); }
                }
            lock (sync)
            {
                State.Ports = State.Ports.Where(x => x != p).ToList();
                if (State.Active == id) State.Active = State.Ports.FirstOrDefault()?.Id;
                var isolated = KeepSaves(p, null); kept = kept ?? isolated;
                try { if (Directory.Exists(StateDir(id))) Directory.Delete(StateDir(id), true); } catch { }
                SaveLocked();
            }
            return kept;
        }

        // Saves never go with a removed port: its own saves folder (isolated, or declared inside the port's folder) is moved
        // to UserData\port-rimossi\<id>-<date> first. Shared saves are not the port's and stay where they are.
        string KeepSaves(PortEntry p, string root)
        {
            var places = new List<string>();
            if (root == null) places.Add(IsolatedDataDir(p));
            else if (p.Runtime?.Saves != null)
            {
                try
                {
                    var c = ContextFor(p, null, "");
                    if (SafeZip.IsUnder(c.SavesDir, root)) places.Add(c.SavesDir);
                }
                catch { }
            }
            string kept = null;
            foreach (var d in places.Where(d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any()))
            {
                kept = kept ?? Path.Combine(UserData, "port-rimossi", p.Id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(kept);
                var target = Path.Combine(kept, root == null ? "data" : "saves");
                FileLocks.Retry(() => Directory.Move(d, target), d);
                Log("port " + p.Id + ": saves kept in " + target);
            }
            return kept;
        }

        // Where a port's compiled shaders go: the package's port keeps the cache it always had; every other port its own folder,
        // so caches written by different engines never mix and none is deleted to make room for another.
        public string CacheDirFor(PortEntry p, string baseCache) => p == null || p.Builtin ? baseCache : Path.Combine(baseCache, "ports", p.Id);

        // The program's arguments for a custom contract, with the game's paths in place.
        public static List<string> ExpandArgs(string template, string gameExe, string gameDir)
        {
            var list = new List<string>();
            foreach (Match m in Regex.Matches(template ?? "", "\"([^\"]*)\"|(\\S+)"))
            {
                var a = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                list.Add(a.Replace("{game_exe}", gameExe ?? "").Replace("{game_dir}", gameDir ?? ""));
            }
            return list;
        }

        // Starts a port's own program with the given arguments, without a window, and returns its exit code and output.
        public static (int exit, string output) RunProgram(string exe, IEnumerable<string> args, string workDir, int timeoutMs)
        {
            var psi = new ProcessStartInfo(exe, GimzzyLauncher.SelfUpdate.CommandLine.Join(args))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workDir ?? Path.GetDirectoryName(exe) };
            using (var p = Process.Start(psi))
            {
                var outText = p.StandardOutput.ReadToEndAsync(); var errText = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (-1, "nessuna risposta in " + timeoutMs / 1000 + " s"); }
                return (p.ExitCode, Regex.Replace(outText.Result + "\n" + errText.Result, @"\x1b\[[0-9;]*m", "").Trim());
            }
        }

        // the engines started only to ask their version: not a game, and over in a moment
        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> probes = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
        public static bool IsProbe(int pid) => probes.ContainsKey(pid);

        // Starts "<engine> --version" (larp contract) and reports whether it answered.
        public static (bool ok, string note) Probe(string exe, int timeoutMs = 30000)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, "--version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) };
                using (var p = Process.Start(psi))
                try
                {
                    probes[p.Id] = true;
                    var outText = p.StandardOutput.ReadToEndAsync(); var errText = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (false, "il motore non ha risposto in " + timeoutMs / 1000 + " s"); }
                    var text = (outText.Result + "\n" + errText.Result).Trim();
                    var last = text.Split('\n').Select(l => Regex.Replace(l, @"\x1b\[[0-9;]*m", "").Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                    return p.ExitCode == 0 ? (true, "risponde: " + (last.Length > 120 ? last.Substring(0, 120) + "…" : last)) : (false, "uscita " + p.ExitCode + (last.Length > 0 ? ": " + last : ""));
                }
                finally { probes.TryRemove(p.Id, out _); }
            }
            catch (Exception e) { return (false, e.Message); }
        }

        static string Safe(string v) { return Regex.Replace(v ?? "", "[^0-9A-Za-z.-]", "_"); }
    }
}
