// The guided setup of a port no profile describes: the answers become a runtime description and, if the user wants,
// a profile that recognises the next packages of the same port. Nothing here touches the UI or runs anything.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace GimzzyLauncher.Porting
{
    public sealed class WizardChoices
    {
        public string Exe;                                      // relative to bin\, as the package lists it
        public List<string> Args = new List<string> { "{game_exe}" };
        public bool WorkInGameDir;                              // otherwise the port's folder
        public List<string> Config = new List<string>();        // relative to bin\
        public string SavesKind = "data";                       // data | package | folder
        public string SavesPath;                                // package: relative to bin\; folder: absolute
        public string SaveFormat;
        public string TrialArgs;                                // null: no trial start
        public string TrialExpect;
    }

    public static class PortWizard
    {
        static readonly string[] ConfigExt = { ".ini", ".cfg", ".conf", ".toml", ".json", ".xml", ".yaml", ".yml" };

        public static List<string> Programs(IEnumerable<string> binFiles)
            => binFiles.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Count(c => c == '/')).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        public static List<string> ConfigFiles(IEnumerable<string> binFiles)
            => binFiles.Where(f => ConfigExt.Any(x => f.EndsWith(x, StringComparison.OrdinalIgnoreCase)) && !Path.GetFileName(f).Equals("port.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        // Folders of the package whose name says they hold saves or user data, most likely first.
        public static List<string> SaveFolders(IEnumerable<string> binFiles)
        {
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in binFiles)
            {
                var parts = f.Split('/');
                for (int i = 1; i < parts.Length; i++) dirs.Add(string.Join("/", parts.Take(i)));
            }
            return dirs.Where(d => Regex.IsMatch(Path.GetFileName(d), "save|salv|profile|user|data", RegexOptions.IgnoreCase))
                .OrderBy(d => Regex.IsMatch(Path.GetFileName(d), "save|salv", RegexOptions.IgnoreCase) ? 0 : 1).ThenBy(d => d.Length).ToList();
        }

        // Arguments typed one per line, or on one line with quotes as a command line has them.
        public static List<string> SplitArgs(string text)
        {
            var list = new List<string>();
            foreach (var line in (text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0))
                foreach (Match m in Regex.Matches(line, "\"([^\"]*)\"|(\\S+)"))
                    list.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            return list;
        }

        // The description the answers give; throws with every reason it is not acceptable.
        public static RuntimeSpec Build(WizardChoices c)
        {
            if (string.IsNullOrWhiteSpace(c.Exe)) throw new InvalidDataException("Scegli il programma che avvia il gioco.");
            var s = new RuntimeSpec
            {
                Exe = "bin/" + c.Exe.Replace('\\', '/'),
                WorkDir = c.WorkInGameDir ? "{game_dir}" : null,
                Args = c.Args?.Count > 0 ? c.Args.ToList() : null,
                Config = c.Config?.Count > 0 ? c.Config.Select(x => "bin/" + x.Replace('\\', '/')).ToList() : null,
                SaveFormat = string.IsNullOrWhiteSpace(c.SaveFormat) ? null : Regex.Replace(c.SaveFormat.Trim().ToLowerInvariant(), "[^a-z0-9.-]", "-"),
            };
            switch (c.SavesKind)
            {
                case "package":
                    if (string.IsNullOrWhiteSpace(c.SavesPath)) throw new InvalidDataException("Scegli la cartella del pacchetto con i salvataggi.");
                    s.Saves = "{bin_dir}/" + c.SavesPath.Replace('\\', '/').Trim('/');
                    break;
                case "folder":
                    if (string.IsNullOrWhiteSpace(c.SavesPath) || !Path.IsPathRooted(c.SavesPath)) throw new InvalidDataException("Scegli la cartella dei salvataggi.");
                    s.Saves = c.SavesPath;
                    s.Allowed = new List<string> { c.SavesPath };
                    s.Prepare = new List<RuntimeStep> { new RuntimeStep { Op = "mkdir", Path = c.SavesPath } };
                    break;
                default:
                    s.Saves = "{data_dir}";
                    s.Prepare = new List<RuntimeStep> { new RuntimeStep { Op = "mkdir", Path = "{data_dir}" } };
                    break;
            }
            if (c.TrialArgs != null)
                s.Verify = new List<RuntimeStep> { new RuntimeStep { Op = "run", Args = SplitArgs(c.TrialArgs), Expect = string.IsNullOrWhiteSpace(c.TrialExpect) ? null : c.TrialExpect.Trim(), TimeoutS = 20 } };
            var bad = RuntimePolicy.Validate(s);
            if (bad.Count > 0) throw new InvalidDataException(string.Join("\n", bad));
            return s;
        }

        public static string ProfileId(string name)
        {
            var id = Regex.Replace((name ?? "").ToLowerInvariant(), "[^a-z0-9-]+", "-").Trim('-');
            if (id.Length == 0) id = "port";
            id = "utente-" + id;
            return id.Length > 40 ? id.Substring(0, 40).TrimEnd('-') : id;
        }

        // Two files beside the engine that identify the package; without any, a profile would recognise anything with that name.
        public static List<string> Marks(IEnumerable<string> binFiles, string engine)
            => binFiles.Where(r => !r.Equals(engine, StringComparison.OrdinalIgnoreCase) && !r.Contains("/") && !ConfigExt.Concat(new[] { ".txt", ".md", ".log" }).Any(x => r.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(r => r, StringComparer.OrdinalIgnoreCase).Take(2).ToList();

        // The profile as a JSON file the catalog reads back; checked by the catalog itself before it is returned.
        public static string ProfileJson(string id, string name, string family, string engine, List<string> marks, RuntimeSpec spec, string note)
        {
            if (marks == null || marks.Count == 0) throw new InvalidDataException("Nel pacchetto non ci sono file, oltre al programma, che permettano di riconoscerlo: il profilo non viene salvato.");
            var p = new PortProfile
            {
                Id = id, Name = name, Family = family ?? name, Engines = new List<string> { Path.GetFileName(engine) }, Files = marks,
                Contract = Contract.Custom, Runtime = spec, Priority = 30, Note = note,
                Markers = null, EnvAny = null, Env = null, Dependencies = null, Official = null, Aliases = null,
            };
            string json;
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  "))
                    new DataContractJsonSerializer(typeof(PortProfile)).WriteObject(w, p);
                json = Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/");
            }
            json = Regex.Replace(json, "\\s*\"[a-z_]+\"\\s*:\\s*null,?", "");
            json = Regex.Replace(json, ",(\\s*[}\\]])", "$1");
            new PortCatalog().AddJson(json, "verifica");
            return json + "\n";
        }

        // A profile from elsewhere: read and checked like every profile, then written under its own id. Returns its file.
        public static string ImportProfile(string json, string profilesDir, bool replace)
        {
            var probe = new PortCatalog();
            probe.AddJson(json, "importato");
            if (probe.Profiles.Count != 1) throw new InvalidDataException("Il file deve contenere un solo profilo.");
            var p = probe.Profiles[0];
            if (!p.Structural) throw new InvalidDataException(p.Id + ": il profilo non dice come riconoscere il pacchetto (engines e files o markers).");
            Directory.CreateDirectory(profilesDir);
            var file = Path.Combine(profilesDir, p.Id + ".json");
            if (File.Exists(file) && !replace) throw new IOException("Esiste già un profilo " + p.Id + ".");
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
            return file;
        }
    }
}
