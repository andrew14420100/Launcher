// What the launcher knows about families of ports, kept as data: profiles in JSON (the built-in ones below, overridden or
// extended by UserData\port-profiles\*.json) and the port.json a package may carry. A new port that follows a contract the
// launcher already speaks needs no new launcher: a profile, or the package's own manifest, is enough.
//
// Recognition never rests on the archive's name or size. A profile matches by what is inside: the engine's program, files
// that must be beside it, words the program contains, variables it reads. A family name found only in a declared name is a
// label, shown as such, and says nothing about compatibility: that comes from starting the engine.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    [DataContract]
    public sealed class OfficialBuild
    {
        [DataMember(Name = "sha256")] public string Sha256;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "what")] public string What;
    }

    [DataContract]
    public sealed class PortProfile
    {
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "family")] public string Family;
        [DataMember(Name = "engines")] public List<string> Engines = new List<string>();        // program names, in bin\
        [DataMember(Name = "files")] public List<string> Files = new List<string>();            // must all be in bin\
        [DataMember(Name = "markers")] public List<string> Markers = new List<string>();        // must all be in the program
        [DataMember(Name = "env_any")] public List<string> EnvAny = new List<string>();         // at least one read by the program
        [DataMember(Name = "contract")] public string Contract;
        [DataMember(Name = "args")] public string Args;
        [DataMember(Name = "env")] public List<string> Env = new List<string>();                // NAME=value, with {port_dir} {bin_dir}
        [DataMember(Name = "dependencies")] public List<string> Dependencies = new List<string>();
        [DataMember(Name = "official")] public List<OfficialBuild> Official = new List<OfficialBuild>();
        [DataMember(Name = "aliases")] public List<string> Aliases = new List<string>();        // names the family goes by: labels only
        [DataMember(Name = "priority")] public int Priority;
        [DataMember(Name = "note")] public string Note;
        [DataMember(Name = "runtime")] public RuntimeSpec Runtime;                                // how it starts, its paths and steps
        public string Origin;                                                                     // "integrato" or the file it came from
        // a profile with nothing to check inside the package is a family label, never a match
        public bool Structural => (Engines?.Count ?? 0) > 0 && ((Files?.Count ?? 0) + (Markers?.Count ?? 0) + (EnvAny?.Count ?? 0)) > 0;
    }

    // port.json, in the package's top folder or in bin\: what the package says about itself.
    [DataContract]
    public sealed class PortManifest
    {
        [DataMember(Name = "schema")] public int Schema = 1;
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "family")] public string Family;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "type")] public string Type;          // full | update
        [DataMember(Name = "base")] public string Base;          // update: the version it applies to
        [DataMember(Name = "engine")] public string Engine;
        [DataMember(Name = "arch")] public string Arch;
        [DataMember(Name = "contract")] public string Contract;
        [DataMember(Name = "args")] public string Args;
        [DataMember(Name = "env")] public List<string> Env = new List<string>();
        [DataMember(Name = "dependencies")] public List<string> Dependencies = new List<string>();
        [DataMember(Name = "delete")] public List<string> Delete = new List<string>();
        [DataMember(Name = "changelog")] public string Changelog;
        [DataMember(Name = "homepage")] public string Homepage;
        // where its updates are published, however the package spells it: "autore/mio-port" or a github.com address
        [DataMember(Name = "repository")] public string Repository;
        [DataMember(Name = "repo")] public string Repo;
        [DataMember(Name = "github")] public string Github;
        [DataMember(Name = "updates")] public string Updates;
        [DataMember(Name = "runtime")] public RuntimeSpec Runtime;
        public string Path;                                          // where it was in the archive
        public bool IsUpdate => string.Equals(Type, "update", StringComparison.OrdinalIgnoreCase);
        // The GitHub repository its updates come from: the first of the declared fields that names one, the homepage
        // last. A value that names no repository is ignored, never a reason to refuse the package.
        public string UpdateRepository =>
            PortSources.Normalize(Repository) ?? PortSources.Normalize(Repo) ?? PortSources.Normalize(Github)
            ?? PortSources.Normalize(Updates) ?? PortSources.Normalize(Homepage);
    }

    // Where a package came from, as far as the launcher can tell: the official build it knows, a checksum the
    // publisher declared, a file or folder the user picked on this PC (nothing to compare it against, and that
    // is normal), or a download whose origin could not be checked.
    public enum Provenance { Unknown, Official, Published, Local }

    // The words for a provenance, in one place so the preview, the chip in Gestione port and the tests agree.
    // Stored values: ufficiale | pubblicato | locale | sconosciuta. Ports installed before "locale" existed
    // carry "sconosciuta": with no GitHub repository associated they were imported from a file or folder on
    // this PC, so they read as such without reinstalling; with a repository they came from a download whose
    // hash nobody published, said plainly and without alarm.
    public static class ProvenanceText
    {
        public static string Of(string stored, string release, bool builtin)
        {
            switch (stored)
            {
                case "ufficiale": return "Build ufficiale riconosciuta";
                case "pubblicato": return "SHA-256 uguale a quello pubblicato";
                case "locale": return "Importato da te da questo PC";
                case "sconosciuta": return string.IsNullOrEmpty(release) && !builtin
                    ? "Importato da te da questo PC"
                    : "Scaricato da GitHub, origine non verificata automaticamente";
                default: return builtin ? "Incluso nel pacchetto del launcher" : "Origine non registrata";
            }
        }

        // A family named only by the package: a label, said without sounding like a warning.
        public static string FamilySource(string source) =>
            (source ?? "").Replace("nome dichiarato, non verificato", "nome dichiarato dal pacchetto");
    }

    // Everything the launcher could tell about a package before installing it.
    public sealed class PortAnalysis
    {
        public PortProfile Profile;          // matched by structure, or null
        public string Family, FamilySource;
        public PortManifest Manifest;
        public Provenance Provenance;
        public string ProvenanceNote;        // which official build, or which publisher's checksum
        public string Arch;                  // x64, x86, arm64, from the program's header
        public List<string> Imports = new List<string>();
        public List<string> MissingDependencies = new List<string>();
        public List<string> Conflicts = new List<string>();
        public bool IsUpdate;
        public string Changelog;
        public string PeVersion;             // the version in the engine program's own resources, when it declares one
    }

    public sealed class PortCatalog
    {
        public readonly List<PortProfile> Profiles = new List<PortProfile>();
        public readonly List<string> Problems = new List<string>();

        public static string UserDir(string root) => Path.Combine(root, "UserData", "port-profiles");

        // Built-in profiles: the two contracts the launcher speaks and the families it can name. Kept as JSON so a file in
        // UserData\port-profiles with the same id replaces one without a new launcher.
        internal const string BuiltIn = @"[
 { ""id"": ""gimzzy"", ""name"": ""GIMZZY"", ""family"": ""GIMZZY"", ""priority"": 20,
   ""engines"": [""larp.exe""], ""markers"": [""GIMZZY build""], ""contract"": ""larp"",
   ""dependencies"": [""SDL3.dll"", ""vcruntime140.dll"", ""vcruntime140_1.dll"", ""msvcp140.dll""],
   ""official"": [ { ""sha256"": ""557515531dfead1b4f31aa9c9c2bbf890ce010276a8481dc8a60815eca576978"", ""version"": ""4.0.0"", ""what"": ""GIMZZY larp V4.0.0"" } ] },
 { ""id"": ""larp"", ""name"": ""LARP"", ""family"": ""LARP"", ""priority"": 10,
   ""engines"": [""larp.exe""], ""env_any"": [""LARP_DATA_DIR"", ""LARP_CACHE_DIR""], ""contract"": ""larp"",
   ""note"": ""Motore con il contratto larp: run <gioco> --execute, LARP_DATA_DIR e LARP_CACHE_DIR."" },
 { ""id"": ""larp-enhanced"", ""family"": ""LARP Enhanced"", ""aliases"": [""larp enhanced"", ""larpenhanced"", ""larp-e""] },
 { ""id"": ""larpcity"", ""family"": ""LarpCity"", ""aliases"": [""larpcity"", ""larp city""] },
 { ""id"": ""larpamd"", ""family"": ""LarpAMD"", ""aliases"": [""larpamd"", ""larp amd""] },
 { ""id"": ""cnf"", ""family"": ""CNF"", ""aliases"": [""cnf""] },
 { ""id"": ""darner"", ""family"": ""Darner"", ""aliases"": [""darner""] },
 { ""id"": ""foxhound"", ""family"": ""FoxHound"", ""aliases"": [""foxhound"", ""fox hound""] },
 { ""id"": ""vodka"", ""family"": ""Vodka"", ""aliases"": [""vodka""] }
]";

        public static PortCatalog Load(string root)
        {
            var c = new PortCatalog();
            c.AddJson(BuiltIn, "integrato");
            var dir = root == null ? null : UserDir(root);
            if (dir != null && Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    try { c.AddJson(File.ReadAllText(f), Path.GetFileName(f)); }
                    catch (Exception e) { c.Problems.Add(Path.GetFileName(f) + ": " + e.Message); }
                }
            return c;
        }

        // One profile or a list of them; a profile with the id of one already known replaces it.
        public void AddJson(string json, string origin)
        {
            var text = json.TrimStart('﻿', ' ', '\r', '\n', '\t');
            var list = text.StartsWith("[") ? Read<List<PortProfile>>(text) : new List<PortProfile> { Read<PortProfile>(text) };
            foreach (var p in list.Where(p => p != null))
            {
                if (string.IsNullOrWhiteSpace(p.Id) || !Regex.IsMatch(p.Id, "^[a-z0-9][a-z0-9-]{0,39}$")) throw new InvalidDataException("id mancante o non valido (minuscole, cifre e trattini)");
                if (p.Contract != null && p.Contract != Porting.Contract.Larp && p.Contract != Porting.Contract.Custom) throw new InvalidDataException(p.Id + ": contract deve essere larp o custom");
                foreach (var e in p.Engines ?? new List<string>()) if (!SafeName(e)) throw new InvalidDataException(p.Id + ": nome di programma non valido " + e);
                var bad = RuntimePolicy.Validate(p.Runtime);
                if (bad.Count > 0) throw new InvalidDataException(p.Id + ": " + string.Join("; ", bad));
                p.Engines = p.Engines ?? new List<string>(); p.Files = p.Files ?? new List<string>(); p.Markers = p.Markers ?? new List<string>();
                p.EnvAny = p.EnvAny ?? new List<string>(); p.Env = p.Env ?? new List<string>(); p.Dependencies = p.Dependencies ?? new List<string>();
                p.Official = p.Official ?? new List<OfficialBuild>(); p.Aliases = p.Aliases ?? new List<string>();
                p.Name = p.Name ?? p.Family; p.Family = p.Family ?? p.Name;
                p.Origin = origin;
                Profiles.RemoveAll(x => x.Id == p.Id);
                Profiles.Add(p);
            }
        }

        static bool SafeName(string n) => !string.IsNullOrWhiteSpace(n) && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !n.Contains("..") && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

        static T Read<T>(string json)
        {
            using (var s = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (T)new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).ReadObject(s);
        }

        // The program names any profile looks for: the inspector prefers them to an unknown executable.
        public IEnumerable<string> EngineNames => Profiles.SelectMany(p => p.Engines).Distinct(StringComparer.OrdinalIgnoreCase);
        // Words the scanner records the presence of, so a profile's markers can be checked on the installed program.
        public IEnumerable<string> MarkerWords => Profiles.SelectMany(p => p.Markers).Distinct(StringComparer.Ordinal);
        public IEnumerable<string> EnvWords => Profiles.SelectMany(p => p.EnvAny).Distinct(StringComparer.Ordinal);

        // The most specific profile whose every check passes on this engine. binFiles: paths relative to bin\.
        public PortProfile Match(string engineName, IEnumerable<string> binFiles, EngineProfile scanned)
        {
            var files = new HashSet<string>((binFiles ?? Enumerable.Empty<string>()).Select(f => f.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
            return Profiles.Where(p => p.Structural)
                .Where(p => p.Engines.Contains(engineName ?? "", StringComparer.OrdinalIgnoreCase))
                .Where(p => p.Files.All(f => files.Contains(f.Replace('\\', '/'))))
                .Where(p => p.Markers.Count == 0 || (scanned != null && p.Markers.All(m => scanned.HasKey(m) || (m == "GIMZZY build" && scanned.Gimzzy))))
                .Where(p => p.EnvAny.Count == 0 || (scanned != null && p.EnvAny.Any(scanned.HasEnv)))
                .OrderByDescending(p => p.Priority).ThenByDescending(p => p.Files.Count + p.Markers.Count)
                .FirstOrDefault();
        }

        public PortProfile Find(string id) => Profiles.FirstOrDefault(p => p.Id == id);

        // A family named in a declared name or folder: a label, never proof of anything.
        public PortProfile FamilyByName(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
            var squeezed = t.Replace(" ", "");
            return Profiles.Where(p => p.Aliases.Count > 0)
                .Select(p => (p, hit: p.Aliases.Select(a => Regex.Replace(a.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim())
                    .Where(a => a.Length > 0 && (Regex.IsMatch(t, @"(^| )" + Regex.Escape(a) + @"( |$)") || (a.Contains(" ") && squeezed.Contains(a.Replace(" ", "")))))
                    .Select(a => a.Length).DefaultIfEmpty(0).Max()))
                .Where(x => x.hit > 0).OrderByDescending(x => x.hit).Select(x => x.p).FirstOrDefault();
        }

        public (PortProfile profile, OfficialBuild build) Official(string sha256)
        {
            if (string.IsNullOrEmpty(sha256)) return (null, null);
            foreach (var p in Profiles) foreach (var b in p.Official) if (Sha256Text.Same(b.Sha256, sha256)) return (p, b);
            return (null, null);
        }

        // ---------- the package's own manifest ----------
        public static PortManifest ReadManifest(ZipArchive z, PackagePlan plan)
        {
            var candidates = new List<string>();
            if (plan.RootPrefix != null) candidates.Add(plan.RootPrefix + "port.json");
            candidates.Add((plan.BinPrefix ?? "") + "port.json");
            foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var e = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(path, StringComparison.OrdinalIgnoreCase));
                if (e == null) continue;
                if (e.Length > 256 * 1024) throw new PackageException(ProblemKind.Structure, path + " è troppo grande per essere il manifest di un port.");
                string text; using (var r = new StreamReader(e.Open(), Encoding.UTF8)) text = r.ReadToEnd();
                return ParseManifest(text, path);
            }
            return null;
        }

        public static PortManifest ParseManifest(string text, string path)
        {
            PortManifest m;
            try { m = Read<PortManifest>(text.TrimStart('﻿')); }
            catch (Exception e) { throw new PackageException(ProblemKind.Structure, path + " non è un manifest valido: " + e.Message, e); }
            if (m == null) throw new PackageException(ProblemKind.Structure, path + " è vuoto.");
            if (m.Type != null && !m.IsUpdate && !string.Equals(m.Type, "full", StringComparison.OrdinalIgnoreCase))
                throw new PackageException(ProblemKind.Structure, path + ": type deve essere full o update, non " + m.Type + ".");
            m.Type = m.Type?.Trim().ToLowerInvariant();
            // "bin/vodka.exe" names the same program as "vodka.exe": only the file name is kept, then checked as
            // before. A path that climbs out ("../x.exe") is not reduced: it stays invalid and is refused below.
            if (string.IsNullOrWhiteSpace(m.Engine)) m.Engine = null;
            else
            {
                var parts = m.Engine.Trim().Replace('\\', '/').Split('/');
                if (parts.Length > 1 && parts.All(x => x.Length > 0 && x != "." && x != ".." && x.IndexOf(':') < 0)) m.Engine = parts.Last();
            }
            if (m.Engine != null && !SafeName(m.Engine)) throw new PackageException(ProblemKind.Security, path + ": nome del programma non valido.");
            // "Larp" and "CUSTOM" are the contracts the launcher speaks, written with other capitals
            m.Contract = string.IsNullOrWhiteSpace(m.Contract) ? null : m.Contract.Trim().ToLowerInvariant();
            if (m.Contract != null && m.Contract != Porting.Contract.Larp && m.Contract != Porting.Contract.Custom) throw new PackageException(ProblemKind.Structure, path + ": contract deve essere larp o custom.");
            // A version that is not one ("2.1abc") is treated as absent, not as a reason to refuse the whole
            // manifest: the rest of what the package declares about itself stays valid.
            m.Version = Semver.Normalize(m.Version);
            // repository fields are kept only when they name a repository: a wrong one is ignored, not fatal
            m.Repository = PortSources.Normalize(m.Repository); m.Repo = PortSources.Normalize(m.Repo);
            m.Github = PortSources.Normalize(m.Github); m.Updates = PortSources.Normalize(m.Updates);
            m.Base = Semver.Normalize(m.Base) ?? m.Base?.Trim();
            m.Env = m.Env ?? new List<string>(); m.Dependencies = m.Dependencies ?? new List<string>(); m.Delete = m.Delete ?? new List<string>();
            foreach (var d in m.Delete)
            {
                var n = SafeZip.Normalize(d);
                if (string.IsNullOrEmpty(n)) throw new PackageException(ProblemKind.Security, path + ": percorso da eliminare non valido (" + d + ").");
            }
            foreach (var v in m.Env)
                if (!Regex.IsMatch(v ?? "", @"^[A-Z][A-Z0-9_]{1,63}=")) throw new PackageException(ProblemKind.Structure, path + ": variabile non valida (" + v + "), serve NOME=valore.");
            var bad = RuntimePolicy.Validate(m.Runtime);
            if (bad.Count > 0) throw new PackageException(ProblemKind.Security, path + ": descrizione del runtime non accettata: " + string.Join("; ", bad) + ".");
            m.Path = path;
            return m;
        }

        // ---------- analysis ----------
        // engineFile: the engine's program, extracted to a temporary file (null when it is not at hand); systemDirs: where
        // Windows keeps the DLLs every program can load.
        public PortAnalysis Analyze(PackagePlan plan, PortManifest manifest, EngineProfile scanned, string engineFile, IEnumerable<string> systemDirs,
            string publishedSha256 = null, string publishedBy = null, IEnumerable<PortEntry> installed = null, bool localImport = false)
        {
            var a = new PortAnalysis { Manifest = manifest, IsUpdate = manifest?.IsUpdate == true };
            var binFiles = plan.BinFiles.Select(f => f.rel).ToList();
            a.Profile = Match(plan.EngineName, binFiles, scanned);
            if (a.Profile != null) { a.Family = a.Profile.Family; a.FamilySource = "struttura del motore (profilo " + a.Profile.Id + ")"; }
            var byName = FamilyByName(manifest?.Family) ?? FamilyByName(manifest?.Name) ?? FamilyByName(plan.DeclaredName) ?? FamilyByName(plan.Container) ?? FamilyByName(Path.GetFileNameWithoutExtension(plan.Zip ?? ""));
            if (byName != null && (a.Profile == null || a.Profile.Id == "larp"))
            {
                // the engine speaks the larp contract and calls itself LarpCity: both are said, each with its source
                a.Family = byName.Family;
                a.FamilySource = (a.Profile != null ? "contratto larp riconosciuto; " : "") + "nome dichiarato, non verificato";
            }
            if (a.Family == null && !string.IsNullOrWhiteSpace(manifest?.Family)) { a.Family = manifest.Family.Trim(); a.FamilySource = "manifest del pacchetto"; }

            var (op, ob) = Official(plan.Sha256);
            if (ob != null) { a.Provenance = Provenance.Official; a.ProvenanceNote = "corrisponde al pacchetto ufficiale " + ob.What + " (profilo " + op.Id + ")"; }
            else if (!string.IsNullOrEmpty(publishedSha256) && Sha256Text.Same(publishedSha256, plan.Sha256)) { a.Provenance = Provenance.Published; a.ProvenanceNote = "corrisponde all'hash pubblicato da " + (publishedBy ?? "chi distribuisce il pacchetto"); }
            else if (!string.IsNullOrEmpty(publishedSha256)) throw new PackageException(ProblemKind.Integrity, "Il file non corrisponde all'hash pubblicato da " + (publishedBy ?? "chi lo distribuisce") + ": scaricato male o modificato. Non è stato installato nulla.");
            else if (localImport) { a.Provenance = Provenance.Local; a.ProvenanceNote = "importato da te da questo PC: non c'è un hash ufficiale o pubblicato con cui confrontare questo file, ed è normale per un import locale"; }
            else { a.Provenance = Provenance.Unknown; a.ProvenanceNote = "origine non verificata automaticamente: non c'è un hash ufficiale o pubblicato con cui confrontare questo file"; }

            if (engineFile != null && File.Exists(engineFile))
            {
                var pe = PeInfo.Read(engineFile);
                if (pe != null) { a.Arch = pe.Arch; a.Imports = pe.Imports; }
            }
            if (manifest?.Arch != null && a.Arch != null && !manifest.Arch.Equals(a.Arch, StringComparison.OrdinalIgnoreCase))
                a.Conflicts.Add("il manifest dichiara " + manifest.Arch + " ma il programma è " + a.Arch);
            if (a.Arch != null && a.Arch != "x64") a.Conflicts.Add("il programma è " + a.Arch + ": il launcher avvia solo motori x64");

            var needed = new List<string>(a.Imports);
            needed.AddRange(a.Profile?.Dependencies ?? new List<string>());
            needed.AddRange(manifest?.Dependencies ?? new List<string>());
            var sys = (systemDirs ?? Enumerable.Empty<string>()).Where(Directory.Exists).ToList();
            var names = new HashSet<string>(binFiles.Select(f => f.Replace('\\', '/').Split('/').Last()), StringComparer.OrdinalIgnoreCase);
            foreach (var d in needed.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (d.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || d.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase)) continue;
                if (names.Contains(d) || sys.Any(s => File.Exists(Path.Combine(s, d)))) continue;
                a.MissingDependencies.Add(d);
            }

            // two ports whose engines would share a folder, or an update for a version that is not installed
            if (installed != null && manifest?.IsUpdate == true && manifest.Base != null)
            {
                var target = PortIdentity.Match(installed, manifest);
                if (target == null) a.Conflicts.Add("aggiornamento per " + (manifest.Name ?? manifest.Id) + ", che non è installato");
                else if (Semver.Compare(target.Version, manifest.Base) != 0) a.Conflicts.Add("aggiornamento per la versione " + manifest.Base + ", installata è la " + target.Version);
            }
            a.Changelog = manifest?.Changelog;
            return a;
        }

        // Variables a profile or manifest asks for, with the port's folders in place. Reserved names stay the launcher's.
        public static Dictionary<string, string> ExtraEnv(IEnumerable<string> entries, string portDir, string binDir)
        {
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries ?? Enumerable.Empty<string>())
            {
                int i = e.IndexOf('='); if (i <= 0) continue;
                var k = e.Substring(0, i).Trim(); var v = e.Substring(i + 1).Replace("{port_dir}", portDir ?? "").Replace("{bin_dir}", binDir ?? "");
                if (k == "LARP_DATA_DIR" || k == "LARP_CACHE_DIR" || k.Equals("PATH", StringComparison.OrdinalIgnoreCase)) continue;
                env[k] = v;
            }
            return env;
        }
    }

    // The two things a program's header says that matter here: the machine it was built for, and the DLLs it loads.
    public sealed class PeInfo
    {
        public string Arch;
        public List<string> Imports = new List<string>();

        public static PeInfo Read(string path)
        {
            try
            {
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new BinaryReader(s))
                {
                    if (s.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return null;
                    s.Position = 0x3C; int pe = r.ReadInt32();
                    if (pe <= 0 || pe > s.Length - 24) return null;
                    s.Position = pe; if (r.ReadUInt32() != 0x00004550) return null;
                    ushort machine = r.ReadUInt16(); ushort sections = r.ReadUInt16();
                    s.Position += 12; ushort optSize = r.ReadUInt16(); s.Position += 2;
                    var info = new PeInfo { Arch = machine == 0x8664 ? "x64" : machine == 0x14C ? "x86" : machine == 0xAA64 ? "arm64" : "0x" + machine.ToString("x4") };
                    long opt = s.Position; ushort magic = r.ReadUInt16();
                    long dirs = opt + (magic == 0x20B ? 112 : 96);
                    if (optSize < (dirs - opt) + 16) return info;
                    s.Position = dirs + 8; uint importRva = r.ReadUInt32();
                    var secs = new List<(uint va, uint size, uint raw)>();
                    s.Position = opt + optSize;
                    for (int i = 0; i < sections && i < 96; i++)
                    {
                        s.Position += 8; uint vsize = r.ReadUInt32(); uint va = r.ReadUInt32(); uint rawSize = r.ReadUInt32(); uint raw = r.ReadUInt32(); s.Position += 16;
                        secs.Add((va, Math.Max(vsize, rawSize), raw));
                    }
                    Func<uint, long> off = rva => { foreach (var x in secs) if (rva >= x.va && rva < x.va + x.size) return rva - x.va + x.raw; return -1; };
                    long at = importRva == 0 ? -1 : off(importRva);
                    for (int n = 0; at > 0 && at + 20 <= s.Length && n < 512; n++, at += 20)
                    {
                        s.Position = at + 12; uint nameRva = r.ReadUInt32();
                        if (nameRva == 0) break;
                        long no = off(nameRva); if (no < 0 || no >= s.Length) continue;
                        s.Position = no; var sb = new StringBuilder();
                        for (int c; sb.Length < 260 && (c = s.ReadByte()) > 0;) sb.Append((char)c);
                        if (sb.Length > 0) info.Imports.Add(sb.ToString());
                    }
                    return info;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
