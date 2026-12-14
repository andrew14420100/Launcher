// GIMZZY Launcher (unofficial) - core: paths, settings, game detection, engine, hardware, updates, diagnostics.
// GPL-3.0-or-later, like the engine it starts. No game files, no DRM or licence circumvention.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Microsoft.Win32;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public static class AppInfo
    {
        // From Directory.Build.props, the one place the version is written (the release workflow checks the tag against it).
        public static readonly string LauncherVersion =
            ((System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(AppInfo).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion ?? "0.0.0";
        public const string Product = "GIMZZY Launcher";
        // The changes of ours an engine update must keep (checked against the update's manifest).
        public static readonly string[] RequiredFeatures =
            { "ps5-prompts", "dualsense-touchpad", "mouse-capture", "f2-mouse-release", "intro-option", "gimzzy-attribution" };
    }

    // Every path comes from the folder the launcher runs from: the package works on any drive.
    public static class P
    {
        public static readonly string Root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
        // The engine is the chosen port's: the package's own bin\ or ports\<id>\bin\ (see Ports.cs).
        static volatile PortRegistry ports;
        public static PortRegistry Ports
        {
            get
            {
                var r = ports; if (r != null) return r;
                // Built once; another thread asking meanwhile waits for it. Building must not reach P.Ports again on the same
                // thread (P.Port, P.FixRoot, Updater…): that would recurse until the stack is gone and the process ends silently.
                if (buildingPorts) throw new InvalidOperationException("registro dei port usato mentre viene creato");
                lock (portsGate)
                {
                    if (ports != null) return ports;
                    buildingPorts = true;
                    try { return ports = BuildPorts(); } finally { buildingPorts = false; }
                }
            }
        }
        static readonly object portsGate = new object();
        [ThreadStatic] static bool buildingPorts;
        static PortRegistry BuildPorts()
        {
            {
                var r = new PortRegistry(Root) { Log = Log.W };
                if (PortRegistry.KnownKeys.Count == 0) PortRegistry.KnownKeys.AddRange(EngineSettings.BuiltInKeys());
                if (PortRegistry.KnownNames.Count == 0)
                    PortRegistry.KnownNames.AddRange(Options.ReadAs.Values.Concat(Options.Reserved).Concat(Custom.EnvNames)
                        .Concat(new[] { "LARP_KEY_ICONS", "LARP_PROMPTS", "--execute" }).Where(n => !string.IsNullOrEmpty(n)).Distinct());
                try { r.Load(); } catch (Exception e) { Log.W("ports: " + e.Message); }
                return r;
            }
        }
        public static PortEntry Port => Ports.Active;
        public static string EngineRoot => Port != null ? Ports.RootOf(Port) : Root;

        // The one engine the fix system reads, catalogues, backs up and installs into. It used to read the
        // active port's engine and install into the GIMZZY port (or the root), so with another port active
        // the page showed one engine and silently fixed a different one. Now: the active port when it is a
        // larp/GIMZZY port, else the GIMZZY port wherever it is installed, else the package root.
        public sealed class FixTargetInfo
        {
            public PortEntry Port;          // null: the package root, no registered port
            public string Root, Exe;        // the port's folder and its engine program
            public bool IsActive;           // the target is the port that plays
            public string Name => Port != null ? Port.Display : "Pacchetto GIMZZY";
        }
        static bool IsFixablePort(PortEntry port)
        {
            if (port == null) return false;
            var exe = Ports.ExeOf(port) ?? Path.Combine(Ports.RootOf(port), "bin", port.Engine ?? "larp.exe");
            if (Path.GetFileName(exe).Equals("larp.exe", StringComparison.OrdinalIgnoreCase)) return true;
            if (port.Profile?.Gimzzy == true) return true;
            foreach (var id in new[] { port.Id, port.ProfileId, port.Family })
                if (id != null && (id.Equals("gimzzy", StringComparison.OrdinalIgnoreCase) || id.Equals("larp", StringComparison.OrdinalIgnoreCase))) return true;
            return false;
        }
        static FixTargetInfo TargetOf(PortEntry port)
        {
            var root = Ports.RootOf(port);
            var exe = Ports.ExeOf(port) ?? Path.Combine(root, "bin", port.Engine ?? "larp.exe");
            return new FixTargetInfo { Port = port, Root = root, Exe = exe, IsActive = Port != null && port.Id == Port.Id };
        }
        public static FixTargetInfo FixTarget
        {
            get
            {
                if (IsFixablePort(Port)) return TargetOf(Port);
                var gimzzy = Updater.GimzzyPort;
                if (gimzzy != null) return TargetOf(gimzzy);
                return new FixTargetInfo { Port = null, Root = Root, Exe = Path.Combine(Root, "bin", "larp.exe"), IsActive = Port == null };
            }
        }
        // Kept for the callers that only need the folder: it is the fix target's folder, never a different port's.
        public static string FixRoot => FixTarget.Root;
        public static string FixExe => FixTarget.Exe;
        public static string Bin => Path.Combine(EngineRoot, "bin");
        public static string Larp => (Port != null ? Ports.ExeOf(Port) : null) ?? Path.Combine(Bin, "larp.exe");
        public static string UserData => Path.Combine(Root, "UserData");
        public static string Logs => Path.Combine(UserData, "logs");
        // the saves folder of the port in use: shared with the ports of its save format, or its own (see PortIsolation)
        public static string Data => Ports.DataDirFor(Port);
        public static string Backups => Path.Combine(EngineRoot, "UserData", "backups");
        public static string Updates => Path.Combine(UserData, "updates");
        public static string Reports => Path.Combine(UserData, "reports");
        public static string LauncherIni => Path.Combine(UserData, "launcher.ini");
        public static string OptionsIni => Path.Combine(EngineRoot, "options.ini");
        public static string VersionIni => Path.Combine(Bin, "version.ini");
        public static string BinManifest => Path.Combine(Bin, "manifest.sha256");
        public static string SettingsTemplate => Path.Combine(Bin, "settings-template.ini");
        public static string PlayLog => Path.Combine(Logs, "play.log");
        public static string LauncherLog => Path.Combine(Logs, "launcher.log");

        public static string Resolve(string stored, string fallbackRel)
        {
            if (string.IsNullOrWhiteSpace(stored)) stored = fallbackRel;
            return Path.IsPathRooted(stored) ? Path.GetFullPath(stored) : Path.GetFullPath(Path.Combine(Root, stored));
        }
        // Inside the package: kept relative, so moving the folder keeps it. Elsewhere (another drive): absolute.
        public static string Store(string full)
        {
            full = Path.GetFullPath(full).TrimEnd('\\');
            string root = Root + "\\";
            if (full.Equals(Root, StringComparison.OrdinalIgnoreCase)) return ".";
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return full.Substring(root.Length);
            return full;
        }
        public static void EnsureDirs()
        {
            foreach (var d in new[] { UserData, Logs, Data, Backups, Updates, Reports }) Directory.CreateDirectory(d);
        }
    }

    public static class Log
    {
        static readonly object Sync = new object();
        public static void W(string msg)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(P.Logs);
                    var fi = new FileInfo(P.LauncherLog);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Delete(fi.FullName + ".old");
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Move(fi.FullName, fi.FullName + ".old");
                    File.AppendAllText(P.LauncherLog, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    public static class Util
    {
        public static string Size(long b)
        {
            if (b < 1024) return b + " B";
            double v = b; string[] u = { "KB", "MB", "GB", "TB" }; int i = -1;
            do { v /= 1024; i++; } while (v >= 1024 && i < u.Length - 1);
            return v.ToString(v >= 100 ? "0" : "0.0", Italian) + " " + u[i];
        }
        // sizes are read by people in an Italian interface: 3,4 GB whatever the language of Windows
        static readonly System.Globalization.CultureInfo Italian = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        public static long FreeBytes(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; } catch { return -1; }
        }
        public static (long bytes, long files) DirSize(string dir, CancellationToken ct = default(CancellationToken))
        {
            long b = 0, n = 0;
            if (!Directory.Exists(dir)) return (0, 0);
            var stack = new Stack<DirectoryInfo>(); stack.Push(new DirectoryInfo(dir));
            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                var d = stack.Pop();
                try
                {
                    foreach (var f in d.EnumerateFiles()) { b += f.Length; n++; }
                    foreach (var s in d.EnumerateDirectories())
                        if ((s.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(s);
                }
                catch { }
            }
            return (b, n);
        }
        public static string Sha256(string file)
        {
            return GimzzyLauncher.Packaging.Sha256Text.OfFile(file);   // 1 MB sequential reads, not the stream's 4 KB
        }
        public static int CompareVersions(string a, string b)
        {
            var pa = (a ?? "0").Split('.', '-', '+'); var pb = (b ?? "0").Split('.', '-', '+');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = 0, y = 0;
                if (i < pa.Length) int.TryParse(pa[i], out x);
                if (i < pb.Length) int.TryParse(pb[i], out y);
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }
        // Copies a folder; skipExisting reuses files already there (same name and size).
        public static (long files, long bytes) CopyDir(string from, string to, bool skipExisting, Action<long, long> progress, CancellationToken ct)
        {
            long n = 0, b = 0;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                string rel = f.Substring(from.TrimEnd('\\').Length + 1);
                string dst = Path.Combine(to, rel);
                var fi = new FileInfo(f);
                if (skipExisting && File.Exists(dst) && new FileInfo(dst).Length == fi.Length) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst, true);
                n++; b += fi.Length;
                if ((n & 255) == 0 && progress != null) progress(n, b);
            }
            progress?.Invoke(n, b);
            return (n, b);
        }
        public static bool IsUnder(string path, string dir)
        {
            path = Path.GetFullPath(path).TrimEnd('\\') + "\\"; dir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
        }
    }

    // key = value file with ; comments, kept as written; [sections] respected when adding a key.
    public class IniFile
    {
        public readonly string Path_;
        public List<string> Lines = new List<string>();
        static readonly Regex KeyLine = new Regex(@"^\s*([A-Za-z0-9_-]+)\s*=\s*(.*?)\s*$");
        public IniFile(string path, string templateText = null)
        {
            Path_ = path;
            if (File.Exists(path)) Lines = File.ReadAllLines(path).ToList();
            else if (templateText != null) Lines = templateText.Replace("\r\n", "\n").Split('\n').ToList();
        }
        public string Get(string key, string def = null)
        {
            // Older launchers could append duplicate fix switches. The last choice is the latest.
            foreach (var l in key.Contains("-") ? Enumerable.Reverse(Lines) : Lines)
            {
                if (l.TrimStart().StartsWith(";") || l.TrimStart().StartsWith("#")) continue;
                var m = KeyLine.Match(l);
                if (m.Success && m.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    var v = Regex.Replace(m.Groups[2].Value, @"\s*[;#].*$", "");
                    return v.Trim();
                }
            }
            return def;
        }
        public void Set(string key, string value, string section = null)
        {
            bool latestFirst = key.Contains("-");
            for (int offset = 0; offset < Lines.Count; offset++)
            {
                int i = latestFirst ? Lines.Count - 1 - offset : offset;
                if (Lines[i].TrimStart().StartsWith(";")) continue;
                var m = KeyLine.Match(Lines[i]);
                if (m.Success && m.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase)) { Lines[i] = key + " = " + value; return; }
            }
            if (section != null)
            {
                int at = Lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
                if (at < 0) { Lines.Add(""); Lines.Add("[" + section + "]"); Lines.Add(key + " = " + value); return; }
                int end = at + 1;
                while (end < Lines.Count && !Lines[end].Trim().StartsWith("[")) end++;
                Lines.Insert(end, key + " = " + value);
                return;
            }
            Lines.Add(key + " = " + value);
        }
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path_));
            string tmp = Path_ + ".new";
            File.WriteAllLines(tmp, Lines, new UTF8Encoding(false));
            SafeWrite.Commit(tmp, Path_);
        }
    }

    // The launcher's own memory: paths (relative where possible) and choices.
    public class Config
    {
        readonly IniFile ini;
        public Config() { ini = new IniFile(P.LauncherIni, "; GIMZZY Launcher - impostazioni del launcher (scritte automaticamente)\n"); }
        public string this[string key, string def = ""] { get { return ini.Get(key, def); } set { ini.Set(key, value); ini.Save(); } }
        public string GameDir { get { return P.Resolve(this["game_dir", "Game"], "Game"); } set { this["game_dir"] = P.Store(value); } }
        public string CacheDir { get { return P.Resolve(this["cache_dir", "cache"], "cache"); } set { this["cache_dir"] = P.Store(value); } }
        public string GameExe { get { return this["game_exe", ""]; } set { this["game_exe"] = value; } }
        public bool Flag(string key, bool def) { var v = this[key, def ? "on" : "off"]; return v == "on" || v == "1" || v == "true"; }
        public void SetFlag(string key, bool v) { this[key] = v ? "on" : "off"; }
    }

    // options.ini: what the engine is started with (the GIMZZY package's own file, extended).
    public static class Options
    {
        public static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>
        {
            { "frame_rate", "60" }, { "stream_budget", "default" }, { "recording_threads", "default" },
            { "audio_gain", "1" }, { "audio_reverb", "on" }, { "keyboard", "off" }, { "mouse_sensitivity", "default" },
            { "shader_wait", "full" }, { "card_budget", "default" }, { "perf_overlay", "off" }, { "mouse_invert_y", "off" },
            { "dlss_preset", "default" }, { "cores", "fast" }, { "dstorage_cache_gb", "default" },
        };
        public static IniFile Load() { return new IniFile(P.OptionsIni, "; Opzioni di avvio del motore, lette a ogni avvio.\n"); }

        // How the engine reads each option: a variable or a --flag. An option is offered only if the chosen port's program names it.
        public static readonly Dictionary<string, string> ReadAs = new Dictionary<string, string>
        {
            { "frame_rate", "LARP_FRAME_RATE" }, { "stream_budget", "--stream-budget" }, { "recording_threads", "LARP_SUBRENDER_WORKERS" },
            { "audio_gain", "LARP_DSP_GAIN" }, { "audio_reverb", "LARP_DSP_CONVOLVE" }, { "keyboard", "LARP_KEYBOARD" }, { "mouse_sensitivity", "LARP_MOUSE_SENS" },
            { "shader_wait", "LARP_PIPELINE_WAIT" }, { "card_budget", "--card-budget" }, { "perf_overlay", "LARP_PERF_OVERLAY" }, { "mouse_invert_y", "LARP_MOUSE_INVERT_Y" },
            { "dlss_preset", "LARP_DLSS_PRESET" }, { "cores", "LARP_CORES" }, { "dstorage_cache_gb", "LARP_DSTORAGE_CACHE_GB" },
            { "resolution", "LARP_RESOLUTION" }, { "console", "--console" }, { "mfg_unlocker", "LARP_MFG_UNLOCKER" },
        };
        // Variables the launcher sets itself (paths), never offered as options.
        public static readonly HashSet<string> Reserved = new HashSet<string> { "LARP_DATA_DIR", "LARP_CACHE_DIR", "LARP_DLSS_PATH", "LARP_FSR_PATH" };
        public static bool Has(string key)
        {
            string how; if (!ReadAs.TryGetValue(key, out how)) return true;
            var prof = P.Port?.Profile;
            if (prof == null) return P.Port == null || P.Port.Contract == Contract.Larp; // program not readable: the family's options
            return how.StartsWith("--") ? prof.HasFlag(how) : prof.HasEnv(how);
        }
        // Variables the program reads that the launcher has no page for: offered as they are in the advanced options.
        public static List<string> OtherVariables()
        {
            var prof = P.Port?.Profile; if (prof == null) return new List<string>();
            var known = new HashSet<string>(ReadAs.Values);
            var elsewhere = new HashSet<string>(Custom.EnvNames.Concat(FixSwitches.Map.Select(m => m.env)).Concat(new[] { "LARP_KEY_ICONS", "LARP_PROMPTS" }));
            return prof.Env.Where(v => !known.Contains(v) && !Reserved.Contains(v) && !elsewhere.Contains(v)).ToList();
        }
        public static string Get(string key) { return Load().Get(key, Defaults.ContainsKey(key) ? Defaults[key] : "default"); }
        public static void Set(string key, string value) { var i = Load(); i.Set(key, value); i.Save(); }
        public static bool SupportsExtendedFrameRates(string version) { return P.Port == null || P.Port.Id != "gimzzy" || Semver.Compare(version, "4.0.0") >= 0; }
        public static string Validate(IniFile i, string engineVersion = null)
        {
            Func<string, string> g = k => (i.Get(k, Defaults[k]) ?? Defaults[k]).ToLowerInvariant();
            var fps = g("frame_rate");
            if (SupportsExtendedFrameRates(engineVersion ?? Updater.Installed().version))
            {
                if (fps != "default" && (!Regex.IsMatch(fps, @"^[0-9]{2,3}$") || !int.TryParse(fps, out int limit) || limit < 30 || limit > 144))
                    return "frame_rate deve essere default o un numero intero da 30 a 144";
            }
            else if (!new[] { "30", "40", "60" }.Contains(fps)) return "frame_rate deve essere 30, 40 o 60";
            if (!Regex.IsMatch(g("stream_budget"), @"^(default|[1-9][0-9]{0,6})$")) return "stream_budget deve essere default o un numero di MB";
            if (!Regex.IsMatch(g("recording_threads"), @"^(default|[5-8])$")) return "recording_threads deve essere default o da 5 a 8";
            if (!Regex.IsMatch(g("audio_gain"), @"^(default|[0-4](\.[0-9]+)?)$")) return "audio_gain deve essere default o da 0 a 4.9";
            if (!new[] { "on", "off" }.Contains(g("audio_reverb"))) return "audio_reverb deve essere on oppure off";
            if (!new[] { "on", "off" }.Contains(g("keyboard"))) return "keyboard deve essere on oppure off";
            if (!Regex.IsMatch(g("mouse_sensitivity"), @"^(default|0\.[0-9]{1,6})$")) return "mouse_sensitivity deve essere default o un numero come 0.0015";
            if (!new[] { "full", "skip" }.Contains(g("shader_wait"))) return "shader_wait deve essere full oppure skip";
            if (!Regex.IsMatch(g("card_budget"), @"^(default|[1-9][0-9]{2,6})$")) return "card_budget deve essere default o un numero di MB";
            if (!Regex.IsMatch(g("dstorage_cache_gb"), @"^(default|[1-9][0-9]{0,4})$")) return "dstorage_cache_gb deve essere default o un numero di GB";
            if (!new[] { "fast", "title", "free" }.Contains(g("cores"))) return "cores deve essere fast, title o free";
            if (!Regex.IsMatch(g("dlss_preset"), @"^(default|[a-o])$")) return "dlss_preset deve essere default o una lettera da A a O";
            return null;
        }
    }

    // A folder of the user's own authorized content: found through its MicrosoftGame.Config.
    public class GameInfo
    {
        public string Dir, Exe, ExeName, Title, TitleId, Version, Publisher, Problem;
        public bool Ok => Problem == null;

        public static GameInfo Detect(string dir, string preferredExe)
        {
            var g = new GameInfo { Dir = dir };
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { g.Problem = "La cartella dei contenuti non esiste: " + dir; return g; }
            // The config beside the game's executable, in the folder or up to two levels below it.
            string cfg = null;
            foreach (var depth in new[] { 0, 1, 2 })
            {
                cfg = FindConfig(dir, depth);
                if (cfg != null) break;
            }
            if (cfg == null)
            {
                g.Problem = "Nessun contenuto compatibile: in questa cartella manca MicrosoftGame.Config (titolo per Xbox Series).";
                return g;
            }
            g.Dir = Path.GetDirectoryName(cfg);
            try
            {
                var x = XDocument.Load(cfg).Root;
                g.TitleId = (string)x.Element("TitleId");
                var id = x.Element("Identity");
                g.Version = id == null ? null : (string)id.Attribute("Version");
                var sv = x.Element("ShellVisuals");
                if (sv != null) { g.Title = (string)sv.Attribute("DefaultDisplayName"); g.Publisher = (string)sv.Attribute("PublisherDisplayName"); }
                var exes = x.Descendants("Executable").ToList();
                var scarlett = exes.Where(e => ((string)e.Attribute("TargetDeviceFamily") ?? "").Equals("Scarlett", StringComparison.OrdinalIgnoreCase)).ToList();
                var pick = scarlett.Count > 0 ? scarlett : exes;
                if (pick.Count == 0) { g.Problem = "MicrosoftGame.Config non indica alcun eseguibile."; return g; }
                string name = (string)pick[0].Attribute("Name");
                if (!string.IsNullOrEmpty(preferredExe) && pick.Any(e => ((string)e.Attribute("Name")).Equals(preferredExe, StringComparison.OrdinalIgnoreCase)))
                    name = preferredExe;
                g.ExeName = name;
                g.Exe = Path.Combine(g.Dir, name);
                if (!File.Exists(g.Exe)) g.Problem = "Manca l'eseguibile indicato dalla configurazione: " + name;
                else if (scarlett.Count == 0) g.Problem = "L'eseguibile non è per Xbox Series (Scarlett): il motore GIMZZY non lo supporta.";
            }
            catch (Exception e) { g.Problem = "MicrosoftGame.Config non leggibile: " + e.Message; }
            if (string.IsNullOrEmpty(g.TitleId)) g.TitleId = "7952987A";
            return g;
        }
        static string FindConfig(string dir, int depth)
        {
            try
            {
                if (depth == 0) { var f = Path.Combine(dir, "MicrosoftGame.Config"); return File.Exists(f) ? f : null; }
                foreach (var s in Directory.EnumerateDirectories(dir))
                {
                    var r = FindConfig(s, depth - 1);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }
        // Checks the files the content's own layout file lists (no hashes of game files are kept by us).
        public (int listed, List<string> missing, string layout) CheckLayout()
        {
            var missing = new List<string>(); int listed = 0;
            var layout = Directory.EnumerateFiles(Dir, "layout*.xml").FirstOrDefault();
            if (layout == null) return (0, missing, null);
            try
            {
                foreach (var fg in XDocument.Load(layout).Descendants("FileGroup"))
                {
                    string inc = (string)fg.Attribute("Include"); string dst = ((string)fg.Attribute("DestinationPath") ?? "\\").Trim('\\');
                    if (string.IsNullOrEmpty(inc) || inc.Contains("*") || inc.Contains("?")) continue;
                    listed++;
                    string f = Path.Combine(Dir, dst, inc);
                    if (!File.Exists(f)) missing.Add(Path.Combine(dst, inc));
                }
            }
            catch (Exception e) { missing.Add("(layout non leggibile: " + e.Message + ")"); }
            return (listed, missing, Path.GetFileName(layout));
        }
        public string SettingsPath => Path.Combine(P.Data, TitleId ?? "7952987A", "settings.ini");
    }

    // settings.ini of the engine: its options read from the file's own comments, so the launcher shows only
    // what this build of the engine really has.
    public class EngineSetting
    {
        public string Key, Section, Label, About, Value, Env;
        public List<string> Values = new List<string>();
    }
    public static class EngineSettings
    {
        static readonly Regex ValuesRx = new Regex(@"Values:\s*(.*?)\.(?:\s+[A-Z]|\s*$)");
        // The engine's settings with their descriptions when there is no settings.ini yet (it is written at the game's first
        // start): bin\settings-template.ini of the package, or, when an engine package without one replaced bin\, the copy
        // built into the launcher (same engine settings, version 0.1.0).
        public const string BuiltInTemplate = "modello incluso nel launcher";
        public static string TemplateText() { string source; return TemplateText(out source); }
        public static string TemplateText(out string source)
        {
            try { if (File.Exists(P.SettingsTemplate)) { source = "bin\\settings-template.ini"; return File.ReadAllText(P.SettingsTemplate); } }
            catch (Exception e) { Log.W("settings template: " + e.Message); }
            using (var s = typeof(EngineSettings).Assembly.GetManifestResourceStream("settings-template.ini"))
            {
                if (s != null) { source = BuiltInTemplate; using (var r = new StreamReader(s)) return r.ReadToEnd(); }
            }
            source = null; return null;
        }
        public static IniFile Open(string path) { return new IniFile(path, TemplateText()); }
        static string BuiltInText()
        {
            using (var s = typeof(EngineSettings).Assembly.GetManifestResourceStream("settings-template.ini"))
                if (s != null) using (var r = new StreamReader(s)) return r.ReadToEnd();
            return null;
        }
        // The keys of the copy built into the launcher: the chosen port's program is searched for them, and only those it
        // contains are offered when the port has no template of its own.
        public static List<string> BuiltInKeys()
        {
            var t = BuiltInText(); if (t == null) return new List<string>();
            return Regex.Matches(t, @"(?m)^\s*([a-z0-9_]+)\s*=").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        }
        // Where the engine reads them when started by the launcher: <LARP_DATA_DIR>\<title id>\settings.ini.
        public static string FileFor(GameInfo game) { return game != null && game.Ok ? game.SettingsPath : Path.Combine(P.Data, "7952987A", "settings.ini"); }
        public static List<EngineSetting> Parse(IniFile ini)
        {
            var list = new List<EngineSetting>(); string section = ""; var comments = new List<string>();
            foreach (var raw in ini.Lines)
            {
                var l = raw.Trim();
                if (l.StartsWith("[")) { section = l.Trim('[', ']'); comments.Clear(); continue; }
                if (l.StartsWith(";")) { comments.Add(l.TrimStart(';').Trim()); continue; }
                if (l.Length == 0) { comments.Clear(); continue; }
                var m = Regex.Match(l, @"^([a-z0-9_]+)\s*=\s*(.*)$");
                if (!m.Success) continue;
                var s = new EngineSetting { Key = m.Groups[1].Value, Section = section, Value = m.Groups[2].Value.Trim() };
                if (comments.Count > 0)
                {
                    string first = comments[0]; int dot = first.IndexOf(". ");
                    s.Label = dot > 0 ? first.Substring(0, dot) : first.TrimEnd('.');
                    s.About = dot > 0 ? first.Substring(dot + 2) : "";
                    var all = string.Join(" ", comments);
                    var vm = ValuesRx.Match(all);
                    if (vm.Success) s.Values = vm.Groups[1].Value.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim()).ToList();
                    var em = Regex.Match(all, @"(LARP_[A-Z_]+) wins over it");
                    if (em.Success) s.Env = em.Groups[1].Value;
                }
                if (s.Values.Count > 0) list.Add(s);
                comments.Clear();
            }
            return list;
        }
        // What the graphics page shows: the options described in the template, with the values from the file.
        // A settings.ini without the engine's comments (written by hand or by another tool) keeps every option.
        public static List<EngineSetting> Options(IniFile ini) { string from; return Options(ini, out from); }
        // from: where the options came from, for the diagnostics.
        public static List<EngineSetting> Options(IniFile ini, out string from)
        {
            var list = Parse(ini);
            string source; var tpl = TemplateText(out source);
            var prof = P.Port?.Profile;
            Func<EngineSetting, bool> fits = st => source != BuiltInTemplate || (prof != null ? prof.HasKey(st.Key) : P.Port == null || P.Port.Id == "gimzzy");
            int own = list.Count, added = 0;
            if (tpl != null)
            {
                var have = new HashSet<string>(list.Select(s => s.Key));
                foreach (var s in Parse(new IniFile(null, tpl)).Where(fits))
                    if (!have.Contains(s.Key)) { s.Value = ini.Get(s.Key, s.Value); list.Add(s); added++; }
            }
            // a settings.ini not written yet is opened with the template's text (Open), so its options are the template's
            if (list.Count == 0) from = "nessuna descrizione delle opzioni trovata";
            else if (ini.Path_ == null || !File.Exists(ini.Path_)) from = "settings.ini non ancora scritto dal motore, opzioni da " + source + " (" + list.Count + ")";
            else from = "settings.ini (" + own + " opzioni)" + (added > 0 ? " + " + source + " (" + added + ")" : "");
            return list;
        }
    }

    public class Gpu { public string Name, Vendor, Driver, DriverDate; public long Vram; }
    public class Pad { public string Name, Kind, Connection; }
    public class Hw
    {
        public string Cpu = "?", Os = "?"; public int Cores, Threads; public long Ram; public List<Gpu> Gpus = new List<Gpu>();
        public int ScreenW, ScreenH;
        public Gpu Main => Gpus.OrderByDescending(g => GpuKinds.Rank(g.Vendor, g.Name, g.Vram)).ThenByDescending(g => g.Vram).FirstOrDefault();

        public static Hw Read()
        {
            var h = new Hw();
            try { foreach (ManagementObject o in new ManagementObjectSearcher("SELECT Name,NumberOfCores,NumberOfLogicalProcessors FROM Win32_Processor").Get()) { h.Cpu = ((string)o["Name"]).Trim(); h.Cores += Convert.ToInt32(o["NumberOfCores"]); h.Threads += Convert.ToInt32(o["NumberOfLogicalProcessors"]); } } catch (Exception e) { Log.W("wmi cpu: " + e.Message); }
            try { foreach (ManagementObject o in new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem").Get()) h.Ram = Convert.ToInt64(o["TotalPhysicalMemory"]); } catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    h.Os = string.Format("{0} {1} (build {2}.{3})", (k.GetValue("CurrentBuild") as string ?? "0").CompareTo("22000") >= 0 && int.Parse(k.GetValue("CurrentBuild") as string ?? "0") >= 22000 ? "Windows 11" : "Windows 10",
                        k.GetValue("DisplayVersion") ?? "", k.GetValue("CurrentBuild"), k.GetValue("UBR"));
            }
            catch { }
            try
            {
                foreach (ManagementObject o in new ManagementObjectSearcher("SELECT Name,DriverVersion,DriverDate,PNPDeviceID FROM Win32_VideoController").Get())
                {
                    var g = new Gpu { Name = (string)o["Name"], Driver = (string)o["DriverVersion"] };
                    string pnp = ((string)o["PNPDeviceID"] ?? "").ToUpperInvariant();
                    g.Vendor = pnp.Contains("VEN_10DE") ? "NVIDIA" : pnp.Contains("VEN_1002") ? "AMD" : pnp.Contains("VEN_8086") ? "Intel" : "Altro";
                    try { var dd = (string)o["DriverDate"]; if (dd != null && dd.Length >= 8) g.DriverDate = dd.Substring(6, 2) + "/" + dd.Substring(4, 2) + "/" + dd.Substring(0, 4); } catch { }
                    h.Gpus.Add(g);
                }
            }
            catch (Exception e) { Log.W("wmi gpu: " + e.Message); }
            // Dedicated memory beyond 4 GB is only in the display class keys.
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var sub in cls.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
                        using (var k = cls.OpenSubKey(sub))
                        {
                            var desc = k.GetValue("DriverDesc") as string; var q = k.GetValue("HardwareInformation.qwMemorySize");
                            if (desc == null || q == null) continue;
                            long mem = q is long ? (long)q : q is byte[] ? BitConverter.ToInt64((byte[])q, 0) : Convert.ToInt64(q);
                            foreach (var g in h.Gpus.Where(x => x.Name == desc && x.Vram == 0)) g.Vram = mem;
                        }
            }
            catch { }
            try { var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; h.ScreenW = b.Width; h.ScreenH = b.Height; } catch { }
            return h;
        }
        public static string NvidiaVersion(string wddm)
        {
            // 32.0.15.7247 -> 572.47
            var d = (wddm ?? "").Replace(".", "");
            if (d.Length < 5) return null;
            var t = d.Substring(d.Length - 5);
            return t.Substring(0, 3) + "." + t.Substring(3);
        }
        public static List<Pad> Pads()
        {
            var list = new List<Pad>(); var seen = new HashSet<string>();
            try
            {
                foreach (ManagementObject o in new ManagementObjectSearcher("SELECT Name,DeviceID FROM Win32_PnPEntity WHERE PNPClass='HIDClass' OR PNPClass='XnaComposite' OR PNPClass='XboxComposite'").Get())
                {
                    string id = ((string)o["DeviceID"] ?? "").ToUpperInvariant();
                    string conn = id.Contains("{00001124") || id.Contains("BTH") ? "Bluetooth" : "USB";
                    string kind = null, name = null;
                    if (id.Contains("054C") && (id.Contains("0CE6") || id.Contains("0DF2"))) { kind = "dualsense"; name = id.Contains("0DF2") ? "DualSense Edge" : "DualSense (PS5)"; }
                    else if (id.Contains("054C") && (id.Contains("05C4") || id.Contains("09CC") || id.Contains("0BA0"))) { kind = "ds4"; name = "DualShock 4 (PS4)"; }
                    else if (id.Contains("VID_045E") || id.Contains("045E&PID") || id.Contains("VID&02045E")) { kind = "xbox"; name = "Controller Xbox"; }
                    if (kind == null) continue;
                    string keyId = kind + conn;
                    if (seen.Add(keyId)) list.Add(new Pad { Name = name, Kind = kind, Connection = conn });
                }
            }
            catch (Exception e) { Log.W("wmi pads: " + e.Message); }
            return list;
        }
    }

    // Starts the engine directly: no PowerShell, no console window.
    public partial class Runner
    {
        public Process Proc; public DateTime Started; public string GameExe;
        public event Action<int, TimeSpan, string> Exited;

        public static List<string> MissingEngineFiles()
        {
            // a port that is not GIMZZY: its program, and the files its own manifest lists
            if (P.Port != null && P.Port.Profile?.Gimzzy != true)
            {
                var missing = new List<string>();
                if (!File.Exists(P.Larp)) missing.Add(P.Port.Engine ?? "programma del motore");
                if (File.Exists(P.BinManifest))
                    foreach (var l in File.ReadAllLines(P.BinManifest).Where(l => l.Length > 66))
                    {
                        var rel = l.Substring(64).Trim();
                        if (!Packaging.InstallLayout.BinPreferences.Contains(rel, StringComparer.OrdinalIgnoreCase) && !File.Exists(Path.Combine(P.Bin, rel))) missing.Add(rel);
                    }
                return missing;
            }
            var need = new[] { @"larp.exe", @"SDL3.dll", @"vcruntime140.dll", @"vcruntime140_1.dll", @"msvcp140.dll", @"D3D12\D3D12Core.dll",
                @"dlss\nvngx_dlss.dll", @"fsr\amd_fidelityfx_loader_dx12.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll", @"streamline\sl.interposer.dll" };
            var miss = need.Where(f => !File.Exists(Path.Combine(P.Bin, f))).ToList();
            if (!Directory.Exists(Path.Combine(P.Bin, "shader-replace"))) miss.Add(@"shader-replace\");
            return miss;
        }

        public static Dictionary<string, string> BuildEnv(Config cfg, IniFile opt, string resolution)
        {
            Func<string, string> o = k => (opt.Get(k, Options.Defaults[k]) ?? Options.Defaults[k]).ToLowerInvariant();
            var env = new Dictionary<string, string>();
            Action<string, string, string> put = (key, name, value) => { if (Options.Has(key)) env[name] = value; };
            env["LARP_CACHE_DIR"] = P.Ports.CacheDirFor(P.Port, cfg.CacheDir);
            env["LARP_DATA_DIR"] = P.Data;
            if (o("frame_rate") != "default") put("frame_rate", "LARP_FRAME_RATE", o("frame_rate"));
            if (o("audio_reverb") == "off") put("audio_reverb", "LARP_DSP_CONVOLVE", "0");
            if (o("audio_gain") != "default") put("audio_gain", "LARP_DSP_GAIN", o("audio_gain"));
            if (o("recording_threads") != "default") put("recording_threads", "LARP_SUBRENDER_WORKERS", o("recording_threads"));
            if (o("keyboard") == "on") put("keyboard", "LARP_KEYBOARD", "1");
            if (o("mouse_sensitivity") != "default") put("mouse_sensitivity", "LARP_MOUSE_SENS", o("mouse_sensitivity"));
            if (o("mouse_invert_y") == "on") put("mouse_invert_y", "LARP_MOUSE_INVERT_Y", "1");
            if (o("shader_wait") == "skip") put("shader_wait", "LARP_PIPELINE_WAIT", "0");
            if (o("perf_overlay") == "on") put("perf_overlay", "LARP_PERF_OVERLAY", "1");
            if (o("dlss_preset") != "default") put("dlss_preset", "LARP_DLSS_PRESET", o("dlss_preset").ToUpperInvariant());
            if (o("cores") != "fast") put("cores", "LARP_CORES", o("cores"));
            if (o("dstorage_cache_gb") != "default") put("dstorage_cache_gb", "LARP_DSTORAGE_CACHE_GB", o("dstorage_cache_gb"));
            if (!string.IsNullOrEmpty(resolution) && resolution != "default") put("resolution", "LARP_RESOLUTION", resolution);
            if (Directory.Exists(Path.Combine(P.Bin, "dlss"))) env["LARP_DLSS_PATH"] = Path.Combine(P.Bin, "dlss");
            if (Directory.Exists(Path.Combine(P.Bin, "fsr"))) env["LARP_FSR_PATH"] = Path.Combine(P.Bin, "fsr");
            var mfg = Path.Combine(P.Bin, "mfg", "MFGUnlocker.dll");
            if (File.Exists(mfg)) put("mfg_unlocker", "LARP_MFG_UNLOCKER", mfg);
            // variables of this port the launcher has no page for, set by the user in the advanced options
            foreach (var v in Options.OtherVariables()) { var val = opt.Get(v); if (!string.IsNullOrWhiteSpace(val)) env[v] = val.Trim(); }
            // Personalization (title, icons) and the fixes' on/off switches: read by the engine at start, no rebuild.
            var named = new Dictionary<string, string>();
            try { Custom.GameEnv(named); } catch (Exception e) { Log.W("custom env: " + e.Message); }
            FixSwitches.AddEnv(cfg, named);
            var prof = P.Port?.Profile;
            // A variable an engine does not read is ignored by it (unlike an unknown option, which stops it): GIMZZY engines get
            // them all, so fixes installed later find them; other engines only those they name.
            foreach (var kv in named) if (prof == null || prof.Gimzzy || prof.HasEnv(kv.Key)) env[kv.Key] = kv.Value;
            // what the port's profile or its package's manifest asks for, with this port's own folders
            if (P.Port?.Env != null) foreach (var kv in PortCatalog.ExtraEnv(P.Port.Env, P.EngineRoot, P.Bin)) env[kv.Key] = kv.Value;
            // and the runtime description's own variables, with its paths resolved under the same rules as the launch
            if (P.Port?.Runtime?.Env != null)
                foreach (var kv in RuntimePolicy.EnvOf(P.Port.Runtime, P.Ports.ContextFor(P.Port, cfg.GameExe, cfg.CacheDir))) env[kv.Key] = kv.Value;
            return env;
        }

        // A port with a runtime description: what the user has not allowed stops the start; the preparation steps run here,
        // every time, and are idempotent. Returns the program and folder to start, or null for the port's engine as usual.
        public static RuntimeLaunch PrepareRuntime(GameInfo game, Config cfg)
        {
            var port = P.Port;
            if (port?.Runtime == null) return null;
            if (P.Ports.NeedsConsent(port))
                throw new InvalidOperationException(port.Display + " chiede autorizzazioni che non hai ancora dato (" + string.Join("; ", RuntimePolicy.ConsentItems(port.Runtime)) + "). Aprile in Gestione port.");
            var ctx = P.Ports.ContextFor(port, game?.Exe, cfg.CacheDir);
            Directory.CreateDirectory(ctx.DataDir);
            foreach (var r in RuntimePolicy.RunPrepare(port.Runtime, ctx))
            {
                Log.W("runtime prepare: " + r);
                if (!r.Ok) throw new InvalidOperationException("Preparazione del port non riuscita: " + r.What + " (" + r.Detail + ").");
            }
            return port.Contract == Contract.Custom && port.Runtime.Launches ? RuntimePolicy.BuildLaunch(port.Runtime, ctx, P.Larp) : null;
        }

        public static List<string> BuildArgs(string exe, Config cfg, IniFile opt, bool execute = true)
        {
            Func<string, string> o = k => (opt.Get(k, Options.Defaults[k]) ?? Options.Defaults[k]).ToLowerInvariant();
            var port = P.Port;
            if (port != null && port.Contract == Contract.Custom && port.Runtime?.Launches == true)
                return RuntimePolicy.BuildLaunch(port.Runtime, P.Ports.ContextFor(port, exe, cfg.CacheDir), P.Larp).Args;
            if (port != null && port.Contract == Contract.Custom)
                return PortRegistry.ExpandArgs(string.IsNullOrWhiteSpace(port.Args) ? "\"{game_exe}\"" : port.Args, exe, Path.GetDirectoryName(exe));
            var a = new List<string> { "run", exe };
            if (execute) a.Add("--execute");
            if (cfg["console", "series-x"] == "series-s" && Options.Has("console")) { a.Add("--console"); a.Add("series-s"); }
            if (o("stream_budget") != "default" && Options.Has("stream_budget")) { a.Add("--stream-budget"); a.Add(o("stream_budget")); }
            if (o("card_budget") != "default" && Options.Has("card_budget")) { a.Add("--card-budget"); a.Add(o("card_budget")); }
            if (execute)
            {
                a.Add("--");
                if (!cfg.Flag("intro", true)) a.Add("-skipToIIS");
            }
            return a;
        }

        public static string Quote(string s) => GimzzyLauncher.SelfUpdate.CommandLine.Quote(s);

        // The program and folder a runtime description names, else the port's engine in its own folder.
        public static ProcessStartInfo Psi(IEnumerable<string> args, Dictionary<string, string> env, RuntimeLaunch launch = null)
        {
            var psi = new ProcessStartInfo(launch?.Exe ?? P.Larp, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = launch?.WorkDir ?? P.EngineRoot,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var k in psi.EnvironmentVariables.Keys.Cast<string>().Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToList())
                psi.EnvironmentVariables.Remove(k);
            foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;
            return psi;
        }

        // Runs larp for a short job (config, run without --execute) and returns its output.
        public static (int code, string output) RunTool(IEnumerable<string> args, Dictionary<string, string> env, int timeoutMs)
        {
            var sb = new StringBuilder(); var sync = new object();
            using (var p = new Process { StartInfo = Psi(args, env) })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sync) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sync) sb.AppendLine(e.Data); };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } lock (sync) sb.AppendLine("(interrotto dopo " + timeoutMs / 1000 + " s)"); return (-1, sb.ToString()); }
                p.WaitForExit();
                lock (sync) return (p.ExitCode, sb.ToString());
            }
        }

        public static bool EngineAlreadyRunning()
        {
            try
            {
                // any installed port's engine: installing or switching while one plays is refused
                foreach (var exe in P.Ports.State.Ports.Select(x => P.Ports.ExeOf(x)).Where(x => x != null).Distinct(StringComparer.OrdinalIgnoreCase))
                    foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                    {
                        try
                        {
                            if (!string.Equals(Path.GetFullPath(p.MainModule.FileName), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) continue;
                            // the launcher's own check of a port just installed (--version): let it end rather than call it a game
                            if (PortRegistry.IsProbe(p.Id) && p.WaitForExit(1500)) continue;
                            return true;
                        }
                        catch { }
                    }
            }
            catch { }
            return false;
        }

        public void Start(GameInfo game, Config cfg, string resolution)
        {
            var opt = Options.Load();
            var bad = Options.Validate(opt);
            if (bad != null) throw new InvalidOperationException("options.ini: " + bad);
            Directory.CreateDirectory(cfg.CacheDir); Directory.CreateDirectory(P.Data); Directory.CreateDirectory(P.Logs);
            PrepareMfg(game);
            var launch = PrepareRuntime(game, cfg);
            var env = BuildEnv(cfg, opt, resolution);
            var args = BuildArgs(game.Exe, cfg, opt);
            if (File.Exists(P.PlayLog)) { try { File.Copy(P.PlayLog, P.PlayLog + ".prev", true); } catch { } }
            var log = new StreamWriter(P.PlayLog, false, new UTF8Encoding(false)) { AutoFlush = true };
            var sync = new object();
            log.WriteLine("# GIMZZY Launcher " + AppInfo.LauncherVersion + " - " + DateTime.Now.ToString("s"));
            log.WriteLine("# larp " + string.Join(" ", args.Select(Quote)));
            foreach (var kv in env) log.WriteLine("# " + kv.Key + "=" + kv.Value);
            var p = new Process { StartInfo = Psi(args, env, launch), EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) { lock (sync) try { log.WriteLine(e.Data); } catch { } OnLine(e.Data); } };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (sync) try { log.WriteLine(e.Data); } catch { } OnLine(e.Data); } };
            p.Exited += (s, e) => OnMainExit(p);
            closeLog = code => { lock (sync) { try { log.WriteLine("# exit " + code + (forced ? " (arresto forzato)" : stopAsked ? " (chiusura dal launcher)" : "")); log.Dispose(); } catch { } } };
            BeginSession(cfg.CacheDir);
            Started = DateTime.Now; GameExe = game.Exe;
            try { p.Start(); }
            catch (Exception e) { SetState(RunState.Error, "Il motore non si è avviato: " + e.Message); closeLog(-1); throw; }
            Track(p);
            Proc = p;
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            Log.W("engine started pid " + p.Id + ": " + game.Exe);
        }

        // MFG Unlocker (third-party, never included): the GIMZZY package's own handling, kept.
        static void PrepareMfg(GameInfo game)
        {
            var mfg = Path.Combine(P.Bin, "mfg", "MFGUnlocker.dll");
            if (!File.Exists(mfg)) return;
            try
            {
                var set = game.SettingsPath;
                if (File.Exists(set))
                {
                    var t = File.ReadAllText(set);
                    if (!Regex.IsMatch(t, @"(?m)^\s*mfg_unlocker\s*=\s*off") && Regex.IsMatch(t, @"(?m)^frame_generator\s*=\s*default"))
                        File.WriteAllText(set, Regex.Replace(t, @"(?m)^frame_generator\s*=\s*default", "frame_generator = streamline"), new UTF8Encoding(false));
                }
                var ui = Path.Combine(P.Bin, "RTX40MFG-UI.ini");
                var lines = File.Exists(ui) ? File.ReadAllLines(ui).Where(l => !Regex.IsMatch(l, @"^\s*(ToggleKey|FirstLaunchMenuShown)\s*=")).ToList() : new List<string>();
                if (!lines.Contains("[Overlay]")) lines.Add("[Overlay]");
                var outp = new List<string>();
                foreach (var l in lines) { outp.Add(l); if (l == "[Overlay]") { outp.Add("ToggleKey=135"); outp.Add("FirstLaunchMenuShown=1"); } }
                File.WriteAllLines(ui, outp, Encoding.ASCII);
            }
            catch (Exception e) { Log.W("mfg: " + e.Message); }
        }


        // Start-up errors read from the engine's log, with what to try.
        public static string Analyze(int code, TimeSpan dur)
        {
            string text = "";
            try { using (var fs = new FileStream(P.PlayLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(fs)) text = r.ReadToEnd(); } catch { }
            var tips = Diagnose(text);
            if (code == 0 && tips.Count == 0) return null;
            var sb = new StringBuilder();
            if (code != 0) sb.AppendLine(dur.TotalSeconds < 20 ? "Il motore si è chiuso durante l'avvio (codice " + code + ")." : "Il motore si è chiuso con il codice " + code + ".");
            foreach (var t in tips) sb.AppendLine("• " + t);
            if (tips.Count == 0) sb.AppendLine("• Apri Diagnostica e riparazione > Log per leggere le ultime righe di play.log.");
            return sb.ToString().Trim();
        }
        public static List<string> Diagnose(string log)
        {
            var tips = new List<string>(); string l = log.ToLowerInvariant();
            if (l.Contains("device removed") || l.Contains("device_removed") || l.Contains("dxgi_error_device_hung"))
                tips.Add("La scheda video ha interrotto il lavoro (device removed): applica il profilo NVIDIA in Impostazioni del launcher, abbassa risoluzione o generazione dei fotogrammi, aggiorna il driver.");
            if (l.Contains("panicked"))
                tips.Add("Errore interno del motore (panic): esporta il report diagnostico e allega play.log a chi mantiene GIMZZY.");
            if (Regex.IsMatch(l, @"(out of memory|e_outofmemory|not enough memory)"))
                tips.Add("Memoria esaurita: imposta un budget di streaming più basso o riduci il dettaglio delle texture (Grafica).");
            var err = Regex.Match(log, @"(?m)^Error:\s*(.+)$");
            if (err.Success) tips.Add("Errore del motore: " + err.Groups[1].Value.Trim());
            if (l.Contains("hook: none for this build") && err.Success)
                tips.Add("Il contenuto non e' la versione del titolo supportata da questa build del motore: GIMZZY funziona solo con la versione per cui e' stato scritto. Controlla la versione in Gestione file.");
            var bound = Regex.Match(log, @"(?m)^bound\s+(.+?):.*?(\d+) missing");
            if (bound.Success && bound.Groups[2].Value != "0")
                tips.Add("L'eseguibile " + bound.Groups[1].Value + " usa " + bound.Groups[2].Value + " funzioni che il motore non fornisce: non e' un titolo per Xbox Series compatibile.");
            if (Regex.IsMatch(log, @"(?mi)^(?!\s*missing\s).*\.dll.{0,80}(not found|cannot find|could not load|failed to load)"))
                tips.Add("Una libreria non è stata trovata: esegui Diagnostica e riparazione > Controlla dipendenze; se manca un file in bin\\ estrai di nuovo il pacchetto.");
            if (l.Contains("d3d12") && (l.Contains("not supported") || l.Contains("feature level")))
                tips.Add("La scheda video o il driver non offre le funzioni DirectX 12 richieste: aggiorna il driver; il motore è pensato per schede NVIDIA RTX e AMD RDNA recenti.");
            if (l.Contains("access is denied") || l.Contains("accesso negato") || l.Contains("permission denied"))
                tips.Add("Accesso negato a una cartella: sposta il pacchetto fuori da Programmi o da cartelle protette, oppure scegli un'altra posizione per la cache.");
            if (l.Contains("no space") || l.Contains("disk full") || l.Contains("spazio insufficiente"))
                tips.Add("Spazio su disco esaurito: libera spazio o sposta la cache shader su un altro disco (Shader e cache).");
            if (Regex.IsMatch(l, @"not an? (xbox|pe)|bad (pe|image)|invalid (pe|image)|unsupported title"))
                tips.Add("L'eseguibile scelto non è un titolo compatibile con il motore: scegli il file indicato da MicrosoftGame.Config in Gestione file.");
            return tips;
        }
    }

    // Engine updates from a source the user names (no official one is given in the GIMZZY sources):
    // https manifest, SHA-256 check, our changes required, backup first, rollback.
    public class Release
    {
        public string version, date, package, sha256, launcher_min; public long size;
        public List<string> notes = new List<string>(); public List<string> features = new List<string>();
    }
    public class Manifest { public string name; public List<Release> releases = new List<Release>(); }

    public static class Updater
    {
        public static (string version, string build, List<string> features) Installed() { return InstalledAt(P.EngineRoot); }
        public static (string version, string build, List<string> features) InstalledAt(string root)
        {
            var i = new IniFile(Path.Combine(root, "bin", "version.ini"));
            return (PackageInstaller.InstalledVersion(new InstallLayout(root)), i.Get("build", "?"), (i.Get("features", "") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList());
        }

        static void CheckUrl(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) throw new InvalidOperationException("Indirizzo non valido.");
            if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeFile)
                throw new InvalidOperationException("Sono accettate solo fonti https:// (o file locali): una fonte http non è verificabile.");
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new WebClient(); w.Headers[HttpRequestHeader.UserAgent] = "GIMZZY-Launcher/" + AppInfo.LauncherVersion;
            return w;
        }

        public static Manifest Fetch(string url)
        {
            CheckUrl(url);
            string json; using (var w = Client()) { w.Encoding = Encoding.UTF8; json = w.DownloadString(url); }
            var m = new JavaScriptSerializer().Deserialize<Manifest>(json);
            if (m == null || m.releases == null) throw new InvalidOperationException("Il manifest non contiene versioni.");
            return m;
        }

        public static Release Latest(Manifest m) { return m.releases.Where(r => r.version != null).OrderByDescending(r => r.version, Comparer<string>.Create(Util.CompareVersions)).FirstOrDefault(); }

        // Why a release may not be installed; null when it may.
        public static string Incompatible(Release r)
        {
            if (r == null) return "Nessuna versione.";
            if (string.IsNullOrEmpty(r.sha256) || !Regex.IsMatch(r.sha256, "^[0-9a-fA-F]{64}$")) return "La versione non dichiara un hash SHA-256: non verificabile, non viene installata.";
            if (string.IsNullOrEmpty(r.package)) return "La versione non indica il pacchetto da scaricare.";
            var missing = AppInfo.RequiredFeatures.Where(f => !(r.features ?? new List<string>()).Contains(f)).ToList();
            if (missing.Count > 0) return "Non mantiene le nostre modifiche: " + string.Join(", ", missing) + ".";
            if (!string.IsNullOrEmpty(r.launcher_min) && Util.CompareVersions(r.launcher_min, AppInfo.LauncherVersion) > 0) return "Richiede il launcher " + r.launcher_min + " o successivo.";
            return null;
        }

        public static string Download(Release r, string manifestUrl, Action<int> progress, CancellationToken ct)
        {
            var url = new Uri(new Uri(manifestUrl), r.package).ToString();
            CheckUrl(url);
            Directory.CreateDirectory(P.Updates);
            var file = Path.Combine(P.Updates, "gimzzy-" + Regex.Replace(r.version, "[^0-9A-Za-z.-]", "") + ".zip");
            var part = file + ".part";
            if (r.size > 0 && Util.FreeBytes(P.Updates) < r.size * 3) throw new IOException("Spazio insufficiente per scaricare e installare l'aggiornamento (" + Util.Size(r.size * 3) + " necessari).");
            using (var w = Client())
            {
                var done = new ManualResetEvent(false); Exception err = null;
                w.DownloadProgressChanged += (s, e) => progress?.Invoke(e.ProgressPercentage);
                w.DownloadFileCompleted += (s, e) => { err = e.Error ?? (e.Cancelled ? new OperationCanceledException() : null); done.Set(); };
                w.DownloadFileAsync(new Uri(url), part);
                while (!done.WaitOne(200)) if (ct.IsCancellationRequested) w.CancelAsync();
                if (err != null) { try { File.Delete(part); } catch { } throw err; }
            }
            var hash = Util.Sha256(part);
            if (!hash.Equals(r.sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(part); throw new InvalidDataException("Hash SHA-256 non corrispondente: download scartato.\nAtteso " + r.sha256 + "\nOttenuto " + hash); }
            if (r.size > 0 && new FileInfo(part).Length != r.size) { File.Delete(part); throw new InvalidDataException("Dimensione del download non corrispondente: scartato."); }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            return file;
        }

        // The chosen port's install: its version, backups and restore. Official GIMZZY releases go to the GIMZZY port wherever it is.
        public static InstallLayout Layout => new InstallLayout(P.EngineRoot);
        public static PortEntry GimzzyPort => P.Ports.Find("gimzzy") ?? P.Ports.State.Ports.FirstOrDefault(p => p.Profile?.Gimzzy == true);

        // Why an archive may not be installed for a manifest release; null when it may. The archive itself is read by
        // PackageInspector, which accepts the shapes packages are really published in.
        public static string ValidatePackage(string zip, Release expect)
        {
            try { using (var z = PackageInstaller.OpenZip(zip)) return Veto(PackageInstaller.Prepare(zip, z), expect); }
            catch (PackageException e) { return e.Message; }
        }

        // A release announced by a manifest must be the version it claims and keep our changes.
        static string Veto(PackagePlan plan, Release expect)
        {
            if (expect == null) return null;
            if (plan.Version == null || Semver.Compare(plan.Version, expect.version) != 0)
                return "La versione nel pacchetto (" + (plan.Version ?? "non dichiarata") + ") non corrisponde a quella annunciata dal manifest (" + expect.version + ").";
            var miss = AppInfo.RequiredFeatures.Where(f => !plan.Features.Contains(f)).ToList();
            if (miss.Count > 0) return "Il pacchetto non mantiene le nostre modifiche: " + string.Join(", ", miss) + ".";
            return null;
        }

        // The original ZIP, its SHA-256 as published, then a transactional install (staging, backup, swap, rollback).
        public static InstallResult Install(string zip, string sha256, Release expect, Action<InstallProgress> progress = null)
        {
            var port = expect != null ? GimzzyPort ?? P.Port : P.Port;
            PackagePlan used = null;
            var r = PackageInstaller.Install(zip, sha256, port != null ? P.Ports.LayoutOf(port) : Layout, Runner.EngineAlreadyRunning, progress, plan => { used = plan; return Veto(plan, expect); }, Log.W);
            if (port != null) { P.Ports.Refresh(port); P.Ports.SaveDefaults(port, zip, used); P.Ports.Save(); }
            return r;
        }

        public static string Backup(string reason)
        {
            var inst = Installed();
            var dir = Path.Combine(P.Backups, inst.version + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            long need = Util.DirSize(P.Bin).bytes;
            if (Util.FreeBytes(P.Backups) < need + (200L << 20)) throw new IOException("Spazio insufficiente per il backup (" + Util.Size(need) + ").");
            Util.CopyDir(P.Bin, Path.Combine(dir, "bin"), false, null, CancellationToken.None);
            File.WriteAllLines(Path.Combine(dir, "backup.ini"), new[] { "version = " + inst.version, "build = " + inst.build, "date = " + DateTime.Now.ToString("s"), "reason = " + reason });
            Log.W("backup " + dir);
            return dir;
        }

        public static List<(string dir, string version, string date, string reason)> Backups()
        {
            var l = new List<(string, string, string, string)>();
            if (!Directory.Exists(P.Backups)) return l;
            foreach (var d in Directory.GetDirectories(P.Backups).OrderByDescending(x => x))
            {
                var i = new IniFile(Path.Combine(d, "backup.ini"));
                if (PackageInstaller.EngineIn(Path.Combine(d, "bin")) == null) continue;
                l.Add((d, i.Get("version", "?"), i.Get("date", ""), i.Get("reason", "")));
            }
            return l;
        }

        public static void Restore(string backupDir)
        {
            if (Runner.EngineAlreadyRunning()) throw new InvalidOperationException("Chiudi il gioco prima di ripristinare.");
            PackageInstaller.Restore(backupDir, Layout, Log.W);
        }
    }

    public static class Integrity
    {
        // bin\manifest.sha256: "<sha256>  <relative path>" for every engine file, written when the package is made.
        public static (int ok, List<string> bad, int total) CheckBin(Action<int, int> progress = null)
        {
            var bad = new List<string>(); int ok = 0;
            if (!File.Exists(P.BinManifest)) { bad.Add("manifest.sha256 assente"); return (0, bad, 0); }
            var lines = File.ReadAllLines(P.BinManifest).Where(l => l.Length > 66).ToList();
            int i = 0;
            foreach (var l in lines)
            {
                var hash = l.Substring(0, 64); var rel = l.Substring(64).Trim();
                // engine preferences the user edits (key bindings, ultrawide options) are kept across updates, not checked
                if (Packaging.InstallLayout.BinPreferences.Contains(rel, StringComparer.OrdinalIgnoreCase)) { ok++; progress?.Invoke(++i, lines.Count); continue; }
                var f = Path.Combine(P.Bin, rel);
                if (!File.Exists(f)) bad.Add(rel + " (mancante)");
                else if (!Util.Sha256(f).Equals(hash, StringComparison.OrdinalIgnoreCase)) bad.Add(rel + " (modificato o danneggiato)");
                else ok++;
                progress?.Invoke(++i, lines.Count);
            }
            return (ok, bad, lines.Count);
        }
    }

    public static class Diag
    {
        public static List<(string name, bool ok, string detail)> Dependencies(Hw hw)
        {
            var r = new List<(string, bool, string)>();
            r.Add(("Windows a 64 bit", Environment.Is64BitOperatingSystem, Environment.Is64BitOperatingSystem ? hw.Os : "Il motore richiede Windows 10/11 x64"));
            int build = Environment.OSVersion.Version.Build;
            r.Add(("Windows 10 1909 o successivo (DirectX 12 Agility SDK)", build >= 18363, "build " + build));
            foreach (var f in new[] { "larp.exe", "SDL3.dll", @"D3D12\D3D12Core.dll", "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" })
                r.Add(("bin\\" + f, File.Exists(Path.Combine(P.Bin, f)), File.Exists(Path.Combine(P.Bin, f)) ? "presente (incluso nel pacchetto)" : "MANCANTE: estrai di nuovo il pacchetto"));
            bool sr = Directory.Exists(Path.Combine(P.Bin, "shader-replace"));
            r.Add(("Shader sostitutivi GIMZZY (correzioni acqua, ombre...)", sr, sr ? Directory.GetFiles(Path.Combine(P.Bin, "shader-replace")).Length + " file" : "MANCANTE"));
            var main = hw.Main; string vendor = main == null ? "?" : main.Vendor;
            bool dlss = File.Exists(Path.Combine(P.Bin, @"dlss\nvngx_dlss.dll"));
            bool fsr = File.Exists(Path.Combine(P.Bin, @"fsr\amd_fidelityfx_upscaler_dx12.dll"));
            r.Add(("NVIDIA DLSS / Streamline", dlss, dlss ? (vendor == "NVIDIA" ? "presente, utilizzabile con questa scheda" : "presente, richiede una scheda NVIDIA RTX") : "MANCANTE"));
            r.Add(("AMD FidelityFX FSR", fsr, fsr ? "presente (funziona su NVIDIA e AMD)" : "MANCANTE"));
            bool nvapi = File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
            if (vendor == "NVIDIA") r.Add(("Driver NVIDIA (nvapi64.dll)", nvapi, nvapi ? "installato" : "driver NVIDIA non trovato"));
            if (vendor == "AMD") r.Add(("Driver AMD", File.Exists(Path.Combine(Environment.SystemDirectory, "amdxc64.dll")) || File.Exists(Path.Combine(Environment.SystemDirectory, "atidxx64.dll")), "driver Adrenalin"));
            r.Add(("Scheda video dedicata", main != null && GpuKinds.Discrete(main.Vendor, main.Name, main.Vram), main == null ? "nessuna rilevata" : main.Name + (vendor == "AMD" ? " - il motore è sviluppato su NVIDIA: su AMD funziona nei limiti del motore (FSR)" : "")));
            r.Add(("Memoria video ≥ 8 GB", main != null && main.Vram >= (7L << 30), main == null ? "?" : Util.Size(main.Vram) + (main.Vram < (7L << 30) ? " - usa un budget di streaming più basso" : "")));
            r.Add(("Memoria di sistema ≥ 16 GB", hw.Ram >= (15L << 30), Util.Size(hw.Ram)));
            return r;
        }

        public static List<string> Suggestions(Hw hw, GameInfo game)
        {
            var s = new List<string>();
            var g = hw.Main;
            if (g != null && g.Vendor == "NVIDIA")
            {
                var v = Hw.NvidiaVersion(g.Driver);
                DateTime d;
                if (g.DriverDate != null && DateTime.TryParseExact(g.DriverDate, "dd/MM/yyyy", null, System.Globalization.DateTimeStyles.None, out d) && (DateTime.Now - d).TotalDays > 180)
                    s.Add("Il driver NVIDIA " + v + " ha più di sei mesi: installane uno recente da nvidia.com.");
                if (!File.Exists(Path.Combine(P.Root, "UserData", "nvidia-profile.txt")))
                    s.Add("Applica il profilo NVIDIA consigliato dagli autori contro i crash (Impostazioni del launcher).");
            }
            if (g != null && g.Vendor == "AMD") s.Add("Su schede AMD usa FSR come upscaler; DLSS e Reflex non sono disponibili.");
            if (g != null && g.Vram > 0 && g.Vram < (8L << 30)) s.Add("Con " + Util.Size(g.Vram) + " di memoria video imposta budget di streaming 3977 MB (come Series S) o dettaglio texture ridotto.");
            if (hw.Ram > 0 && hw.Ram < (16L << 30)) s.Add("Con meno di 16 GB di RAM chiudi gli altri programmi prima di giocare.");
            if (game == null || !game.Ok) s.Add("Indica la cartella dei tuoi contenuti autorizzati in Gestione file.");
            var cache = new Config().CacheDir;
            if (Util.FreeBytes(cache) >= 0 && Util.FreeBytes(cache) < (20L << 30)) s.Add("Meno di 20 GB liberi sul disco della cache shader: liberane o sposta la cache.");
            if (Util.IsUnder(P.Root, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || Util.IsUnder(P.Root, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)))
                s.Add("Il pacchetto è dentro Programmi: Windows può impedire la scrittura di salvataggi e cache. Spostalo in un'altra cartella.");
            return s;
        }

        public static string Tail(string file, int lines)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = Math.Max(0, fs.Length - 400 * 1024); fs.Seek(start, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs)) { var all = r.ReadToEnd().Split('\n'); return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines))); }
                }
            }
            catch { return "(log non disponibile)"; }
        }

        public static string Report(Hw hw, GameInfo game, Config cfg)
        {
            var sb = new StringBuilder();
            var inst = Updater.Installed();
            sb.AppendLine("GIMZZY Launcher (non ufficiale) - report diagnostico");
            sb.AppendLine("Data: " + DateTime.Now.ToString("s"));
            sb.AppendLine("Launcher " + AppInfo.LauncherVersion + " | motore " + inst.version + " (" + inst.build + ")");
            sb.AppendLine("Funzioni GIMZZY: " + string.Join(", ", inst.features));
            sb.AppendLine();
            sb.AppendLine("== Sistema");
            sb.AppendLine("OS: " + hw.Os);
            sb.AppendLine("CPU: " + hw.Cpu + " (" + hw.Cores + " core, " + hw.Threads + " thread)");
            sb.AppendLine("RAM: " + Util.Size(hw.Ram));
            foreach (var g in hw.Gpus) sb.AppendLine("GPU: " + g.Name + " | " + g.Vendor + " | VRAM " + Util.Size(g.Vram) + " | driver " + g.Driver + (g.Vendor == "NVIDIA" ? " (" + Hw.NvidiaVersion(g.Driver) + ")" : "") + " del " + g.DriverDate);
            sb.AppendLine("Schermo principale: " + hw.ScreenW + "x" + hw.ScreenH);
            foreach (var p in Hw.Pads()) sb.AppendLine("Controller: " + p.Name + " (" + p.Connection + ")");
            sb.AppendLine();
            sb.AppendLine("== Pacchetto (percorsi relativi alla cartella del launcher)");
            sb.AppendLine("Contenuti: " + (game != null && game.Ok ? "trovati, " + game.ExeName + ", TitleId " + game.TitleId + ", versione " + game.Version : (game == null ? "-" : game.Problem)));
            sb.AppendLine("Cartella contenuti: " + cfg["game_dir", "Game"]);
            sb.AppendLine("Cache shader: " + cfg["cache_dir", "cache"] + " | libero " + Util.Size(Util.FreeBytes(cfg.CacheDir)));
            sb.AppendLine();
            sb.AppendLine("== Dipendenze");
            foreach (var d in Dependencies(hw)) sb.AppendLine((d.ok ? "[OK]  " : "[!!]  ") + d.name + " - " + d.detail);
            sb.AppendLine();
            sb.AppendLine("== options.ini");
            foreach (var l in Options.Load().Lines.Where(x => !x.TrimStart().StartsWith(";") && x.Trim().Length > 0)) sb.AppendLine(l);
            sb.AppendLine();
            sb.AppendLine("== Suggerimenti");
            foreach (var s in Suggestions(hw, game)) sb.AppendLine("- " + s);
            foreach (var t in Runner.Diagnose(Tail(P.PlayLog, 3000))) sb.AppendLine("- " + t);
            sb.AppendLine();
            sb.AppendLine("== play.log (ultime 200 righe)");
            sb.AppendLine(Tail(P.PlayLog, 200));
            sb.AppendLine();
            sb.AppendLine("== launcher.log (ultime 80 righe)");
            sb.AppendLine(Tail(P.LauncherLog, 80));
            // Paths of this PC left out of a report meant to be shared.
            var text = sb.ToString().Replace(P.Root, "<pacchetto>");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home)) text = text.Replace(home, "<utente>");
            return text;
        }
    }

    // What the hardware suggests; applied only when the user asks for it.
    public static class AutoConfig
    {
        public static List<string> Apply(Hw hw, Config cfg, IniFile settings)
        {
            var done = new List<string>();
            var g = hw.Main; string vendor = g == null ? "" : g.Vendor; long vram = g == null ? 0 : g.Vram;
            var sizes = new[] { (3840, 2160), (2560, 1440), (1920, 1080), (1664, 936), (1280, 720) };
            var fit = sizes.FirstOrDefault(s => s.Item1 <= Math.Max(hw.ScreenW, 1280) && s.Item2 <= Math.Max(hw.ScreenH, 720));
            if (fit.Item1 == 0) fit = (1920, 1080);
            if (vram > 0 && vram < (8L << 30) && fit.Item1 > 1920) fit = (1920, 1080);
            string res = fit.Item1 + "x" + fit.Item2;
            cfg["resolution"] = res; done.Add("Risoluzione " + res + " (schermo " + hw.ScreenW + "x" + hw.ScreenH + ")");
            // only values the installed engine declares for that setting (another engine version may lack one)
            var known = EngineSettings.Options(settings).GroupBy(s => s.Key).ToDictionary(x => x.Key, x => x.First());
            Action<string, string, string> set = (k, v, what) =>
            {
                EngineSetting def;
                if (!known.TryGetValue(k, out def) || !def.Values.Contains(v)) { done.Add(what + ": non supportato da questo motore, lasciato com'era"); return; }
                settings.Set(k, v, def.Section); done.Add(what);
            };
            string mode = fit.Item1 >= 3840 ? "performance" : fit.Item1 >= 2560 ? "balanced" : "quality";
            if (vendor == "NVIDIA")
            {
                set("upscaler", "dlss", "Upscaler NVIDIA DLSS");
                set("reflex", "on", "NVIDIA Reflex attivo");
                bool rtx4050 = g != null && Regex.IsMatch(g.Name, @"RTX\s*(40|50)\d\d");
                set("frame_generation", rtx4050 ? "2x" : "off", rtx4050 ? "Generazione fotogrammi 2x (RTX 40/50)" : "Generazione fotogrammi disattivata");
            }
            else if (vendor == "AMD")
            {
                set("upscaler", "fsr", "Upscaler AMD FSR");
                set("frame_generation", "off", "Generazione fotogrammi disattivata");
            }
            set("upscaler_mode", mode, "Modalità upscaler: " + mode);
            set("fullscreen", "on", "Schermo intero");
            var opt = Options.Load();
            if (vram > 0 && vram < (8L << 30)) { opt.Set("stream_budget", "3977"); set("texture_detail", "1 level down", "Texture: un livello in meno"); done.Add("Budget di streaming 3977 MB (memoria video " + Util.Size(vram) + ")"); }
            else { opt.Set("stream_budget", "default"); set("texture_detail", "default", "Texture: piena qualità"); done.Add("Budget di streaming del gioco"); }
            opt.Set("frame_rate", "60"); done.Add("Limite 60 FPS");
            opt.Save(); settings.Save();
            return done;
        }
    }
}
