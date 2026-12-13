// How a runtime starts and what it needs, described as data in a profile or in the package's port.json: the program, its
// folder, arguments and variables, its settings files, saves and cache, the hardware it asks for, the graphics features it
// offers, and a short list of preparation and verification steps. Only the operations below exist; nothing in a package
// can make the launcher run a script, and the only program ever started is the port's own, after the user allowed it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    [DataContract]
    public sealed class RuntimeStep
    {
        [DataMember(Name = "op", EmitDefaultValue = false)] public string Op;
        [DataMember(Name = "path", EmitDefaultValue = false)] public string Path;
        [DataMember(Name = "from", EmitDefaultValue = false)] public string From;
        [DataMember(Name = "section", EmitDefaultValue = false)] public string Section;
        [DataMember(Name = "key", EmitDefaultValue = false)] public string Key;
        [DataMember(Name = "value", EmitDefaultValue = false)] public string Value;
        [DataMember(Name = "sha256", EmitDefaultValue = false)] public string Sha256;
        [DataMember(Name = "args", EmitDefaultValue = false)] public List<string> Args;
        [DataMember(Name = "exit", EmitDefaultValue = false)] public int? Exit;
        [DataMember(Name = "expect", EmitDefaultValue = false)] public string Expect;
        [DataMember(Name = "timeout_s", EmitDefaultValue = false)] public int TimeoutS;
    }

    [DataContract]
    public sealed class RuntimeRequirements
    {
        [DataMember(Name = "windows_build", EmitDefaultValue = false)] public int WindowsBuild;
        [DataMember(Name = "ram_gb", EmitDefaultValue = false)] public int RamGb;
        [DataMember(Name = "vram_gb", EmitDefaultValue = false)] public int VramGb;
        [DataMember(Name = "gpu", EmitDefaultValue = false)] public List<string> Gpu;          // nvidia | amd | intel: any of them
        [DataMember(Name = "cpu", EmitDefaultValue = false)] public List<string> Cpu;          // avx2, avx512…: all of them
    }

    [DataContract]
    public sealed class RuntimeGraphics
    {
        [DataMember(Name = "upscalers", EmitDefaultValue = false)] public List<string> Upscalers;   // dlss | fsr | xess
        [DataMember(Name = "frame_generation", EmitDefaultValue = false)] public bool FrameGeneration;
        [DataMember(Name = "ray_reconstruction", EmitDefaultValue = false)] public bool RayReconstruction;
        [DataMember(Name = "hdr", EmitDefaultValue = false)] public bool Hdr;
        [DataMember(Name = "fps_cap", EmitDefaultValue = false)] public bool FpsCap;
        [DataMember(Name = "display_modes", EmitDefaultValue = false)] public List<string> DisplayModes;
        [DataMember(Name = "controllers", EmitDefaultValue = false)] public List<string> Controllers; // xinput | dualsense | ds4
    }

    [DataContract]
    public sealed class RuntimeSpec
    {
        [DataMember(Name = "exe", EmitDefaultValue = false)] public string Exe;              // relative to the port's folder
        [DataMember(Name = "workdir", EmitDefaultValue = false)] public string WorkDir;
        [DataMember(Name = "args", EmitDefaultValue = false)] public List<string> Args;      // one item per argument
        [DataMember(Name = "env", EmitDefaultValue = false)] public List<string> Env;
        [DataMember(Name = "config", EmitDefaultValue = false)] public List<string> Config;  // settings files of this runtime
        [DataMember(Name = "saves", EmitDefaultValue = false)] public string Saves;
        [DataMember(Name = "save_format", EmitDefaultValue = false)] public string SaveFormat;
        [DataMember(Name = "cache", EmitDefaultValue = false)] public string Cache;
        [DataMember(Name = "allowed", EmitDefaultValue = false)] public List<string> Allowed; // absolute folders, only with consent
        [DataMember(Name = "requirements", EmitDefaultValue = false)] public RuntimeRequirements Requirements;
        [DataMember(Name = "graphics", EmitDefaultValue = false)] public RuntimeGraphics Graphics;
        [DataMember(Name = "prepare", EmitDefaultValue = false)] public List<RuntimeStep> Prepare;
        [DataMember(Name = "verify", EmitDefaultValue = false)] public List<RuntimeStep> Verify;

        public bool Launches => !string.IsNullOrWhiteSpace(Exe) || (Args?.Count ?? 0) > 0;
    }

    // Where a runtime's paths may point: its own folder, the game's, the launcher's data and cache, and folders the user allowed.
    public sealed class RuntimeContext
    {
        public string PortDir, BinDir, GameExe, GameDir, DataDir, CacheDir, SavesDir;
        public List<string> Authorized = new List<string>();
        public IEnumerable<string> Roots => new[] { PortDir, GameDir, DataDir, CacheDir, SavesDir }.Concat(Authorized).Where(r => !string.IsNullOrEmpty(r));
    }

    public sealed class RuntimeLaunch
    {
        public string Exe, WorkDir;
        public List<string> Args = new List<string>();
        public Dictionary<string, string> Env = new Dictionary<string, string>();
    }

    public sealed class StepResult
    {
        public bool Ok; public string What, Detail;
        public override string ToString() => (Ok ? "OK  " : "NO  ") + What + (Detail != null ? " · " + Detail : "");
    }

    public static class RuntimePolicy
    {
        public static readonly string[] PrepareOps = { "mkdir", "copy_if_missing", "ini_set" };
        public static readonly string[] VerifyOps = { "file_exists", "sha256", "run" };
        // set by the launcher itself, never by a package
        static readonly string[] Reserved = { "PATH", "PATHEXT", "COMSPEC", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "PROGRAMDATA", "LARP_DATA_DIR", "LARP_CACHE_DIR" };
        static readonly Regex EnvName = new Regex("^[A-Z][A-Z0-9_]{1,63}$");
        static readonly Regex Placeholder = new Regex(@"\{([a-z_]+)\}");
        static readonly string[] Places = { "port_dir", "bin_dir", "game_exe", "game_dir", "data_dir", "cache_dir", "saves_dir" };
        static readonly string[] Editable = { ".ini", ".cfg", ".conf", ".toml" };

        // What is wrong with a description, before anything is resolved: an empty list means it can be used.
        public static List<string> Validate(RuntimeSpec s)
        {
            var e = new List<string>();
            if (s == null) return e;
            if (s.Exe != null)
            {
                var x = s.Exe.Replace('\\', '/');
                if (Rooted(x) || x.Split('/').Any(p => p == ".." || p == ".") || !x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || x.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    e.Add("exe: deve essere un programma .exe dentro la cartella del port (" + s.Exe + ")");
            }
            foreach (var a in s.Args ?? new List<string>()) if (a == null || a.Length > 1024) e.Add("args: argomento vuoto o troppo lungo");
            foreach (var t in Templates(s)) foreach (Match m in Placeholder.Matches(t)) if (!Places.Contains(m.Groups[1].Value)) e.Add("segnaposto sconosciuto {" + m.Groups[1].Value + "}");
            foreach (var v in s.Env ?? new List<string>())
            {
                int i = v?.IndexOf('=') ?? -1;
                var name = i > 0 ? v.Substring(0, i).Trim() : null;
                if (name == null || !EnvName.IsMatch(name)) e.Add("env: nome non valido in «" + v + "» (maiuscole, cifre, _)");
                else if (Reserved.Contains(name)) e.Add("env: " + name + " è impostata dal launcher");
            }
            foreach (var c in s.Config ?? new List<string>()) if (!Relative(c)) e.Add("config: percorso relativo alla cartella del port senza «..» (" + c + ")");
            foreach (var a in s.Allowed ?? new List<string>()) if (string.IsNullOrWhiteSpace(a) || !Rooted(a.Replace('\\', '/')) || a.Contains("..")) e.Add("allowed: cartella assoluta senza «..» (" + a + ")");
            foreach (var st in s.Prepare ?? new List<RuntimeStep>())
            {
                if (st == null || !PrepareOps.Contains(st.Op)) { e.Add("prepare: operazione non ammessa «" + st?.Op + "» (ammesse: " + string.Join(", ", PrepareOps) + ")"); continue; }
                if (st.Path == null) e.Add("prepare " + st.Op + ": path mancante");
                if (st.Op == "copy_if_missing" && st.From == null) e.Add("prepare copy_if_missing: from mancante");
                if (st.Op == "ini_set" && (st.Key == null || st.Value == null || !Editable.Contains(System.IO.Path.GetExtension(st.Path ?? "").ToLowerInvariant())))
                    e.Add("prepare ini_set: servono key e value su un file .ini, .cfg, .conf o .toml");
            }
            foreach (var st in s.Verify ?? new List<RuntimeStep>())
            {
                if (st == null || !VerifyOps.Contains(st.Op)) { e.Add("verify: operazione non ammessa «" + st?.Op + "» (ammesse: " + string.Join(", ", VerifyOps) + ")"); continue; }
                if ((st.Op == "file_exists" || st.Op == "sha256") && st.Path == null) e.Add("verify " + st.Op + ": path mancante");
                if (st.Op == "sha256" && (st.Sha256 == null || !Regex.IsMatch(st.Sha256, "^[0-9a-fA-F]{64}$"))) e.Add("verify sha256: valore non valido");
                if (st.Op == "run" && (st.TimeoutS < 0 || st.TimeoutS > 120)) e.Add("verify run: timeout_s fra 1 e 120");
            }
            return e;
        }

        static IEnumerable<string> Templates(RuntimeSpec s)
        {
            var all = new List<string> { s.Exe, s.WorkDir, s.Saves, s.Cache };
            all.AddRange(s.Args ?? new List<string>()); all.AddRange(s.Env ?? new List<string>()); all.AddRange(s.Config ?? new List<string>());
            foreach (var st in (s.Prepare ?? new List<RuntimeStep>()).Concat(s.Verify ?? new List<RuntimeStep>()).Where(x => x != null))
            { all.Add(st.Path); all.Add(st.From); all.Add(st.Value); if (st.Args != null) all.AddRange(st.Args); }
            return all.Where(x => x != null);
        }

        static bool Rooted(string p) => p.StartsWith("/") || Regex.IsMatch(p, @"^[A-Za-z]:[\\/]") || p.StartsWith("\\\\");
        static bool Relative(string p) => p != null && !Rooted(p.Replace('\\', '/')) && !p.Replace('\\', '/').Split('/').Contains("..") && !p.Contains("{");

        public static string Expand(string template, RuntimeContext c)
        {
            return Placeholder.Replace(template ?? "", m =>
            {
                switch (m.Groups[1].Value)
                {
                    case "port_dir": return c.PortDir ?? "";
                    case "bin_dir": return c.BinDir ?? "";
                    case "game_exe": return c.GameExe ?? "";
                    case "game_dir": return c.GameDir ?? "";
                    case "data_dir": return c.DataDir ?? "";
                    case "cache_dir": return c.CacheDir ?? "";
                    case "saves_dir": return c.SavesDir ?? "";
                    default: return m.Value;
                }
            });
        }

        // A path of the description as a full path: relative ones from the port's folder; the result must be inside an allowed root.
        public static string Resolve(string template, RuntimeContext c)
        {
            var s = Expand(template, c);
            if (string.IsNullOrWhiteSpace(s)) throw new InvalidDataException("percorso vuoto");
            var full = System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(s) ? s : System.IO.Path.Combine(c.PortDir, s));
            if (!c.Roots.Any(r => Inside(full, r)))
                throw new UnauthorizedAccessException("Percorso non autorizzato: " + full + ". Il port può usare solo la sua cartella, quella del gioco, i dati e la cache del launcher e le cartelle che hai autorizzato.");
            return full;
        }

        public static bool Inside(string full, string root)
        {
            var r = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/');
            return full.Equals(r, StringComparison.OrdinalIgnoreCase) || full.StartsWith(r + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(r + "/", StringComparison.OrdinalIgnoreCase);
        }

        // What the user must allow before the description is used: folders outside the usual places and programs to start.
        public static List<string> ConsentItems(RuntimeSpec s)
        {
            var list = new List<string>();
            if (s == null) return list;
            foreach (var a in s.Allowed ?? new List<string>()) list.Add("usare la cartella " + a);
            foreach (var st in s.Verify ?? new List<RuntimeStep>()) if (st?.Op == "run") list.Add("avviare il programma del port con " + (st.Args == null || st.Args.Count == 0 ? "nessun argomento" : string.Join(" ", st.Args)) + " per verificarlo");
            return list;
        }

        // The consent is for this exact description: a package that changes it asks again.
        public static string Fingerprint(RuntimeSpec s)
        {
            if (s == null) return null;
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(RuntimeSpec)).WriteObject(ms, s);
                using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(ms.ToArray())).Replace("-", "").ToLowerInvariant();
            }
        }

        public static RuntimeLaunch BuildLaunch(RuntimeSpec s, RuntimeContext c, string defaultExe)
        {
            var l = new RuntimeLaunch();
            l.Exe = s.Exe != null ? Resolve(s.Exe, c) : defaultExe;
            if (l.Exe == null || !Inside(l.Exe, c.PortDir) || !l.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Il programma da avviare deve essere un .exe nella cartella del port.");
            l.WorkDir = s.WorkDir != null ? Resolve(s.WorkDir, c) : c.PortDir;
            l.Args = (s.Args ?? new List<string> { "{game_exe}" }).Select(a => Expand(a, c)).ToList();
            foreach (var v in s.Env ?? new List<string>())
            {
                int i = v.IndexOf('=');
                var name = v.Substring(0, i).Trim();
                if (!EnvName.IsMatch(name) || Reserved.Contains(name)) continue;
                l.Env[name] = Expand(v.Substring(i + 1), c);
            }
            return l;
        }

        public static Dictionary<string, string> EnvOf(RuntimeSpec s, RuntimeContext c)
        {
            var env = new Dictionary<string, string>();
            foreach (var v in s?.Env ?? new List<string>())
            {
                int i = v.IndexOf('=');
                if (i <= 0) continue;
                var name = v.Substring(0, i).Trim();
                if (EnvName.IsMatch(name) && !Reserved.Contains(name)) env[name] = Expand(v.Substring(i + 1), c);
            }
            return env;
        }

        // Idempotent steps: run at install and before each start. Paths resolved through the same rule as everything else.
        public static List<StepResult> RunPrepare(RuntimeSpec s, RuntimeContext c)
        {
            var res = new List<StepResult>();
            foreach (var st in s?.Prepare ?? new List<RuntimeStep>())
            {
                var r = new StepResult { What = Describe(st) };
                try
                {
                    var path = Resolve(st.Path, c);
                    switch (st.Op)
                    {
                        case "mkdir": Directory.CreateDirectory(path); break;
                        case "copy_if_missing":
                            if (!File.Exists(path))
                            {
                                var from = Resolve(st.From, c);
                                if (!File.Exists(from)) throw new FileNotFoundException("manca " + from);
                                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                                File.Copy(from, path);
                            }
                            else r.Detail = "già presente, lasciato com'è";
                            break;
                        case "ini_set":
                            if (!Editable.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant())) throw new UnauthorizedAccessException("solo file di impostazioni");
                            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                            File.WriteAllText(path, IniSet(File.Exists(path) ? File.ReadAllText(path) : "", st.Section, st.Key, Expand(st.Value, c)));
                            break;
                        default: throw new InvalidOperationException("operazione non ammessa");
                    }
                    r.Ok = true;
                }
                catch (Exception e) { r.Ok = false; r.Detail = e.Message; }
                res.Add(r);
            }
            return res;
        }

        // Checks after install or on request. "run" starts the port's own program and only when allowed; run(exe, args, timeout)
        // is supplied by the caller so the tests and the launcher start it the same way.
        public static List<StepResult> RunVerify(RuntimeSpec s, RuntimeContext c, string exe, bool runAllowed, Func<string, List<string>, string, int, (int exit, string output)> run)
        {
            var res = new List<StepResult>();
            foreach (var st in s?.Verify ?? new List<RuntimeStep>())
            {
                var r = new StepResult { What = Describe(st) };
                try
                {
                    switch (st.Op)
                    {
                        case "file_exists": r.Ok = File.Exists(Resolve(st.Path, c)) || Directory.Exists(Resolve(st.Path, c)); if (!r.Ok) r.Detail = "non trovato"; break;
                        case "sha256":
                            var f = Resolve(st.Path, c);
                            var h = File.Exists(f) ? Sha256Text.OfFile(f) : null;
                            r.Ok = h != null && h.Equals(st.Sha256, StringComparison.OrdinalIgnoreCase);
                            r.Detail = h == null ? "non trovato" : r.Ok ? null : "SHA-256 diverso: " + h;
                            break;
                        case "run":
                            if (!runAllowed) { r.Ok = false; r.Detail = "non autorizzata: la prova di avvio parte solo dopo il tuo consenso"; break; }
                            var (exit, output) = run(exe, (st.Args ?? new List<string>()).Select(a => Expand(a, c)).ToList(), c.PortDir, Math.Max(1, st.TimeoutS == 0 ? 30 : st.TimeoutS) * 1000);
                            r.Ok = exit == (st.Exit ?? 0) && (st.Expect == null || (output ?? "").IndexOf(st.Expect, StringComparison.OrdinalIgnoreCase) >= 0);
                            var last = (output ?? "").Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0);
                            r.Detail = "uscita " + exit + (last != null ? " · " + (last.Length > 100 ? last.Substring(0, 100) + "…" : last) : "");
                            break;
                        default: throw new InvalidOperationException("operazione non ammessa");
                    }
                }
                catch (Exception e) { r.Ok = false; r.Detail = e.Message; }
                res.Add(r);
            }
            return res;
        }

        public static string Describe(RuntimeStep st)
        {
            switch (st?.Op)
            {
                case "mkdir": return "crea la cartella " + st.Path;
                case "copy_if_missing": return "copia " + st.From + " in " + st.Path + " se non esiste";
                case "ini_set": return "imposta " + (st.Section != null ? "[" + st.Section + "] " : "") + st.Key + " = " + st.Value + " in " + st.Path;
                case "file_exists": return "controlla che esista " + st.Path;
                case "sha256": return "controlla lo SHA-256 di " + st.Path;
                case "run": return "avvia il programma del port" + (st.Args?.Count > 0 ? " con " + string.Join(" ", st.Args) : "") + (st.Expect != null ? " e cerca «" + st.Expect + "»" : "");
                default: return "operazione non ammessa: " + st?.Op;
            }
        }

        // Everything the description would do, in words, for the preview before installing.
        public static List<string> Preview(RuntimeSpec s)
        {
            var l = new List<string>();
            if (s == null) return l;
            if (s.Launches) l.Add("Avvio: " + (s.Exe ?? "programma del port") + " " + string.Join(" ", s.Args ?? new List<string> { "{game_exe}" }) + (s.WorkDir != null ? " · cartella " + s.WorkDir : ""));
            foreach (var v in s.Env ?? new List<string>()) l.Add("Variabile: " + v);
            if (s.Config?.Count > 0) l.Add("Impostazioni: " + string.Join(", ", s.Config));
            if (s.Saves != null) l.Add("Salvataggi: " + s.Saves + (s.SaveFormat != null ? " (formato " + s.SaveFormat + ")" : ""));
            if (s.Cache != null) l.Add("Cache: " + s.Cache);
            foreach (var st in s.Prepare ?? new List<RuntimeStep>()) l.Add("Preparazione: " + Describe(st));
            foreach (var st in s.Verify ?? new List<RuntimeStep>()) l.Add("Verifica: " + Describe(st));
            return l;
        }

        public static string IniSet(string text, string section, string key, string value)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            string cur = null; int insertAt = section == null ? 0 : -1;
            for (int i = 0; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    if (cur != null && string.Equals(cur, section, StringComparison.OrdinalIgnoreCase) && insertAt < 0) insertAt = i;
                    cur = t.Substring(1, t.Length - 2).Trim(); continue;
                }
                bool inSection = section == null ? cur == null : string.Equals(cur, section, StringComparison.OrdinalIgnoreCase);
                if (inSection && section == null) insertAt = i + 1;
                int eq = t.IndexOf('=');
                if (inSection && eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { lines[i] = key + " = " + value; return string.Join("\r\n", lines) + "\r\n"; }
            }
            if (section != null && cur != null && string.Equals(cur, section, StringComparison.OrdinalIgnoreCase) && insertAt < 0) insertAt = lines.Count;
            if (section != null && insertAt < 0) { lines.Add("[" + section + "]"); insertAt = lines.Count; }
            lines.Insert(Math.Min(insertAt, lines.Count), key + " = " + value);
            return string.Join("\r\n", lines) + "\r\n";
        }
    }

    // What the PC has, against what a runtime asks for. Facts the launcher could not read are not counted as missing.
    public sealed class HardwareFacts
    {
        public int WindowsBuild; public double RamGb, VramGb; public List<string> GpuVendors = new List<string>(); public List<string> CpuFeatures;

        public List<string> Missing(RuntimeRequirements r)
        {
            var m = new List<string>();
            if (r == null) return m;
            if (r.WindowsBuild > 0 && WindowsBuild > 0 && WindowsBuild < r.WindowsBuild) m.Add("Windows build " + r.WindowsBuild + " o successiva (installata " + WindowsBuild + ")");
            if (r.RamGb > 0 && RamGb > 0 && RamGb + 0.5 < r.RamGb) m.Add(r.RamGb + " GB di RAM (presenti " + Math.Round(RamGb) + ")");
            if (r.VramGb > 0 && VramGb > 0 && VramGb + 0.25 < r.VramGb) m.Add(r.VramGb + " GB di memoria video (presenti " + Math.Round(VramGb, 1) + ")");
            if (r.Gpu?.Count > 0 && GpuVendors.Count > 0 && !r.Gpu.Any(g => GpuVendors.Contains(g, StringComparer.OrdinalIgnoreCase))) m.Add("scheda video " + string.Join(" o ", r.Gpu.Select(g => g.ToUpperInvariant())));
            if (r.Cpu?.Count > 0 && CpuFeatures != null) foreach (var f in r.Cpu.Where(f => !CpuFeatures.Contains(f, StringComparer.OrdinalIgnoreCase))) m.Add("istruzioni " + f.ToUpperInvariant() + " del processore");
            return m;
        }
    }
}
