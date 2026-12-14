// The registry's catalog, analysis of a package before it is installed, and the versions each port keeps.
//
// Every install and every restore keeps a full copy of the version it replaces in the port's own UserData\backups
// (the package's port: the launcher's UserData\backups). Those copies are the port's versions: any of them can be put
// back, and putting one back keeps the version in place as another copy, so going back and forth never loses one.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    public sealed class PortVersion
    {
        public string Dir;          // null for the version in place
        public string Version;
        public DateTime? Date;
        public string Reason;
        public bool Current;
    }

    public sealed partial class PortRegistry
    {
        public PortCatalog Catalog { get; private set; } = new PortCatalog();
        public static int KeepVersions = 4;

        void LoadCatalog()
        {
            Catalog = PortCatalog.Load(Root);
            foreach (var pr in Catalog.Problems) Log("port profile skipped: " + pr);
            lock (PackageInspector.KnownEngines)
                foreach (var e in Catalog.EngineNames) if (!PackageInspector.KnownEngines.Contains(e, StringComparer.OrdinalIgnoreCase)) PackageInspector.KnownEngines.Add(e);
            lock (KnownKeys)
                foreach (var k in Catalog.MarkerWords) if (!KnownKeys.Contains(k)) KnownKeys.Add(k);
            lock (KnownNames)
                foreach (var k in Catalog.EnvWords) if (!KnownNames.Contains(k)) KnownNames.Add(k);
        }

        // The profile an installed engine's structure matches, and the family it goes by.
        bool MatchProfile(PortEntry p, string exe)
        {
            var bin = Path.GetDirectoryName(exe);
            List<string> files;
            try { files = Directory.EnumerateFiles(bin, "*", SearchOption.AllDirectories).Select(f => f.Substring(bin.Length + 1)).ToList(); }
            catch (Exception e) { Log("port files of " + p.Id + ": " + e.Message); return false; }
            var prof = Catalog.Match(Path.GetFileName(exe), files, p.Profile);
            string family = prof?.Family, source = prof != null ? "struttura del motore (profilo " + prof.Id + ")" : null;
            var byName = Catalog.FamilyByName(p.Name);
            if (byName != null && (prof == null || prof.Id == "larp")) { family = byName.Family; source = (prof != null ? "contratto larp riconosciuto; " : "") + "nome dichiarato, non verificato"; }
            if (p.Arch == null) p.Arch = PeInfo.Read(exe)?.Arch;
            if (p.ProfileId == prof?.Id && p.Family == family) return false;
            p.ProfileId = prof?.Id; p.Family = family ?? p.Family; p.FamilySource = family != null ? source : p.FamilySource;
            return true;
        }

        // What the archive's manifest says, and whether it has a program the launcher could start: read before inspecting it,
        // because an incremental package is inspected against the port it updates.
        public static (PortManifest manifest, bool hasEngine) Peek(ZipArchive z)
        {
            PortManifest m = null;
            var hit = z.Entries.Where(e => e.Name.Equals("port.json", StringComparison.OrdinalIgnoreCase) && e.FullName.Replace('\\', '/').Count(c => c == '/') <= 2)
                .OrderBy(e => e.FullName.Count(c => c == '/' || c == '\\')).FirstOrDefault();
            if (hit != null)
            {
                if (hit.Length > 256 * 1024) throw new PackageException(ProblemKind.Structure, hit.FullName + " è troppo grande per essere il manifest di un port.");
                using (var r = new StreamReader(hit.Open(), Encoding.UTF8)) m = PortCatalog.ParseManifest(r.ReadToEnd(), hit.FullName.Replace('\\', '/'));
            }
            bool engine = z.Entries.Any(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !PackageInspector.IsTool(e.Name));
            if (m?.Engine != null) engine = z.Entries.Any(e => e.Name.Equals(m.Engine, StringComparison.OrdinalIgnoreCase));
            return (m, engine);
        }

        // The installed port an incremental package is for: the one its manifest names, else the one the user chose, else the port in use.
        public PortEntry UpdateTarget(PortManifest m, string forPort)
        {
            if (m != null)
            {
                var named = PortIdentity.Match(State.Ports, m);
                if (named != null) return named;
            }
            return Find(forPort ?? "") ?? Active;
        }

        // Everything that can be told about a package before installing it. The engine's program is copied out of the archive
        // to a temporary file to read its header and text; it is never run.
        // What a package is, read against the installed ports: an incremental one is read against the port it updates (the one
        // its manifest names, else forPort). The same reading for the preview, the tests and the self-test.
        public (PackagePlan plan, PortAnalysis analysis) Read(string zip, string sha256, string forPort, string engine = null, string published = null, string publishedBy = null)
        {
            string updateOf = null;
            using (var z = PackageInstaller.OpenZip(zip))
            {
                var (m, hasEngine) = Peek(z);
                if (engine == null && (m?.IsUpdate == true || !hasEngine)) updateOf = UpdateTarget(m, forPort)?.Engine;
            }
            PackagePlan plan;
            using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha256, engine, updateOf);
            return (plan, Analyze(zip, plan, published, publishedBy));
        }

        // The version port.json declares, resolved before the preview is shown: a package whose only version is
        // in its manifest no longer previews as "sconosciuta", and an incremental update is not blocked for a
        // version it does declare. A version the package itself declares (version.ini, VERSION, the program)
        // still wins; the manifest only replaces a guess from the file or folder name, or nothing at all.
        public static void ApplyManifestVersion(PackagePlan plan, PortManifest manifest)
        {
            var v = Semver.Normalize(manifest?.Version);
            if (plan == null || v == null) return;
            if (plan.Version != null && plan.VersionSource != "nome del file" &&
                !(plan.VersionSource ?? "").StartsWith("cartella", StringComparison.Ordinal)) return;
            plan.Version = v;
            plan.VersionSource = manifest.Path ?? "port.json";
            plan.Warnings.RemoveAll(w => w.Contains("senza versione dichiarata") || (w.Contains("viene installato come") && w.Contains("sconosciuta")));
        }

        // The version from the engine program's resources fills only a plan that still declares none: a
        // manifest, a version.ini or even the file name the user sees always wins over a build resource.
        public static void ApplyPeVersion(PackagePlan plan, PortAnalysis analysis)
        {
            if (plan == null || plan.Version != null || analysis?.PeVersion == null) return;
            plan.Version = analysis.PeVersion;
            plan.VersionSource = "risorse del programma " + plan.EngineName;
            plan.Warnings.RemoveAll(w => w.Contains("senza versione dichiarata"));
        }

        public PortAnalysis Analyze(string zip, PackagePlan plan, string publishedSha256 = null, string publishedBy = null)
        {
            string tmp = null;
            try
            {
                PortManifest manifest; EngineProfile scanned = null;
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    manifest = PortCatalog.ReadManifest(z, plan) ?? Peek(z).manifest;
                    // also for an incremental package that carries the engine: its resources may declare the version
                    var engine = plan.BinFiles.FirstOrDefault(f => f.rel.Equals(plan.EngineName, StringComparison.OrdinalIgnoreCase)).item;
                    if (engine != null)
                    {
                        tmp = Path.Combine(Path.GetTempPath(), "gimzzy-port-" + Guid.NewGuid().ToString("N") + ".bin");
                        var entry = z.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(engine.Path, StringComparison.OrdinalIgnoreCase));
                        if (entry != null) using (var src = entry.Open()) using (var dst = File.Create(tmp)) src.CopyTo(dst);
                        else tmp = null;
                        if (tmp != null && !plan.IsUpdate) try { scanned = EngineScanner.Scan(tmp, KnownKeys, KnownNames); } catch (Exception e) { Log("scan of the package's engine: " + e.Message); }
                    }
                }
                ApplyManifestVersion(plan, manifest);
                var sys = new List<string> { Environment.SystemDirectory };
                // A file or folder the user picked on this PC is a local import: no published hash exists for
                // it, and that is normal. What the launcher downloaded itself sits in UserData\downloads and
                // keeps the plainer "origin not verified" when GitHub published no checksum for it.
                var downloads = Path.GetFullPath(Path.Combine(UserData, "downloads")) + Path.DirectorySeparatorChar;
                bool local = string.IsNullOrEmpty(publishedSha256) &&
                    !Path.GetFullPath(zip).StartsWith(downloads, StringComparison.OrdinalIgnoreCase);
                var a = Catalog.Analyze(plan, manifest, scanned, tmp, sys, publishedSha256, publishedBy, State.Ports, local);
                // The engine program's own resources, last: only when nothing declared a version anywhere else.
                a.PeVersion = tmp != null ? PackageInspector.PeVersion(tmp) : null;
                ApplyPeVersion(plan, a);
                if (plan.IsUpdate && manifest?.Engine == null && manifest != null && manifest.Base == null)
                    a.Conflicts.RemoveAll(c => c.StartsWith("aggiornamento per la versione", StringComparison.Ordinal));
                return a;
            }
            finally { if (tmp != null) try { File.Delete(tmp); } catch { } }
        }

        // ---------- a runtime already on disk ----------
        // A folder with the engine (bin\<program>, or the program at its top) is packed as it is, without compression, into a
        // ZIP under UserData\updates: from there it follows the same path as any archive (analysis, staging, transaction).
        // The launcher's own folders, the user's data and the game's content are never taken.
        static readonly string[] NotTaken = { "UserData", "cache", "Game", "ports", "logs", "launcher-update", "data", "saves", "Salvataggi" };

        // A program the launcher could start: in bin\, in bin\x64\ or bin\win64\, or at the folder's top.
        static bool HasProgram(string folder)
        {
            foreach (var dir in new[] { Path.Combine(folder, "bin"), Path.Combine(folder, "bin", "x64"), Path.Combine(folder, "bin", "win64"), folder })
            {
                try
                {
                    if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                            .Any(f => !PackageInspector.IsTool(Path.GetFileName(f)))) return true;
                }
                catch { }
            }
            return false;
        }

        static bool IsReparse(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; } catch { return true; }
        }

        public string PackFolder(string folder, Action<long, long> progress = null, System.Threading.CancellationToken ct = default(System.Threading.CancellationToken))
        {
            folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            if (!Directory.Exists(folder)) throw new PackageException(ProblemKind.Structure, "La cartella non esiste più.");
            if (SafeZip.IsUnder(folder, Root) || SafeZip.IsUnder(Root, folder)) throw new PackageException(ProblemKind.Structure, "Questa cartella è quella del launcher o la contiene: scegli la cartella del port da importare.");
            if (!HasProgram(folder))
            {
                // the folder above the port's own, holding one port folder inside it: that inner folder is the port
                var inner = Directory.EnumerateDirectories(folder)
                    .Where(d => !IsReparse(d) && !NotTaken.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase) && HasProgram(d)).ToList();
                if (inner.Count == 1)
                {
                    folder = inner[0];
                    if (SafeZip.IsUnder(folder, Root) || SafeZip.IsUnder(Root, folder)) throw new PackageException(ProblemKind.Structure, "Questa cartella è quella del launcher o la contiene: scegli la cartella del port da importare.");
                }
                else if (inner.Count > 1)
                    throw new PackageException(ProblemKind.Structure, "Questa cartella contiene più cartelle con un motore (" + string.Join(", ", inner.Select(Path.GetFileName)) + "): scegli quella del port da importare.");
                else
                    throw new PackageException(ProblemKind.Structure, "Nella cartella " + (Directory.Exists(Path.Combine(folder, "bin")) ? "bin\\ " : "") + "non c'è il programma di un motore. Scegli la cartella che contiene bin\\ oppure il programma del motore.");
            }
            var files = new List<(string full, string rel)>();
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(folder.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                var first = rel.Split('/')[0];
                if (rel.Contains("/") && NotTaken.Contains(first, StringComparer.OrdinalIgnoreCase)) continue;
                // links can point anywhere: neither the file nor a folder above it is followed. Every other
                // folder beside bin\ is taken as it is, as it would be installed from a ZIP of the same port.
                if (IsReparse(f)) continue;
                var parts = rel.Split('/'); var above = folder; bool linked = false;
                for (int i = 0; i + 1 < parts.Length && !linked; i++) { above = Path.Combine(above, parts[i]); linked = IsReparse(above); }
                if (linked) continue;
                files.Add((f, rel));
            }
            long total = files.Sum(x => new FileInfo(x.full).Length), done = 0;
            if (total > SafeZip.MaxTotalBytes) throw new PackageException(ProblemKind.Structure, "La cartella contiene " + PackageInstaller.Size(total) + ": troppo per essere il motore di un port. Contiene forse i file del gioco?");
            var dir = Path.Combine(UserData, "updates"); Directory.CreateDirectory(dir);
            long free = PackageInstaller.FreeBytes(dir);
            if (free >= 0 && free < total + (64L << 20)) throw new PackageException(ProblemKind.Space, "Servono " + PackageInstaller.Size(total) + " liberi per preparare l'importazione, ce ne sono " + PackageInstaller.Size(free) + ".");
            // The unique tag goes in the folder, never in the file name: the name is read for the version, and a
            // random tag after it ("import-Port-1.2-abcd1234.zip") must not pollute what the preview shows.
            var packDir = Path.Combine(dir, "import-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(packDir);
            var zip = Path.Combine(packDir, "import-" + Regex.Replace(Path.GetFileName(folder), "[^0-9A-Za-z._-]", "_") + ".zip");
            var top = Regex.Replace(Path.GetFileName(folder), @"[\\/:*?""<>|]", "_");
            try
            {
                using (var fs = new FileStream(zip, FileMode.CreateNew))
                using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    var buf = new byte[1 << 20];
                    foreach (var (full, rel) in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        var e = z.CreateEntry(top + "/" + rel, CompressionLevel.NoCompression);
                        e.LastWriteTime = File.GetLastWriteTime(full);
                        using (var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var dst = e.Open())
                            for (int n; (n = src.Read(buf, 0, buf.Length)) > 0;) { dst.Write(buf, 0, n); done += n; progress?.Invoke(done, total); }
                    }
                }
                return zip;
            }
            catch { try { Directory.Delete(packDir, true); } catch { } throw; }
        }

        // Archives packed from folders that an install or a closed preview left behind.
        public void CleanPacked()
        {
            var dir = Path.Combine(UserData, "updates");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "import-*.zip")) try { File.Delete(f); } catch { }
            foreach (var d in Directory.GetDirectories(dir, "import-*")) try { Directory.Delete(d, true); } catch { }
        }

        // ---------- versions ----------
        public List<PortVersion> Versions(PortEntry p)
        {
            var list = new List<PortVersion> { new PortVersion { Version = p.Version, Current = true, Date = ParseDate(p.Installed), Reason = "in uso" } };
            var dir = LayoutOf(p).Backups;
            if (!Directory.Exists(dir)) return list;
            foreach (var d in Directory.GetDirectories(dir).OrderByDescending(x => Path.GetFileName(x), StringComparer.Ordinal))
            {
                if (PackageInstaller.EngineIn(Path.Combine(d, "bin")) == null) continue;
                var ini = Path.Combine(d, "backup.ini");
                string text = File.Exists(ini) ? File.ReadAllText(ini) : "";
                string Get(string k) { var m = Regex.Match(text, @"(?m)^\s*" + k + @"\s*=\s*(.*?)\s*$"); return m.Success ? m.Groups[1].Value : null; }
                var v = Get("version");
                if (string.IsNullOrEmpty(v) || v == "?") v = PackageInstaller.InstalledVersion(new InstallLayout(d));
                list.Add(new PortVersion { Dir = d, Version = v, Date = ParseDate(Get("date")) ?? Directory.GetCreationTime(d), Reason = Get("reason") });
            }
            return list;
        }

        static DateTime? ParseDate(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : (DateTime?)null;

        // Puts a kept version back. The version in place becomes a kept copy first (the installer's transaction does it).
        public void RestoreVersion(PortEntry p, string dir)
        {
            var L = LayoutOf(p);
            if (!SafeZip.IsUnder(dir, L.Backups)) throw new PackageException(ProblemKind.Security, "Questa copia non appartiene a " + p.Display + ".");
            PackageInstaller.Restore(dir, L, Log);
            lock (sync)
            {
                p.Profile = null; p.Kind = "ripristino";
                RefreshLocked(p);
                p.Installed = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
                SaveLocked();
            }
            Prune(p, KeepVersions);
        }

        public void DeleteVersion(PortEntry p, string dir)
        {
            var L = LayoutOf(p);
            if (!SafeZip.IsUnder(dir, L.Backups) || PackageInstaller.EngineIn(Path.Combine(dir, "bin")) == null) throw new InvalidOperationException("Copia non valida.");
            Directory.Delete(dir, true);
        }

        // Keeps the newest copy of each version and at most `keep` versions besides the one in place.
        public int Prune(PortEntry p, int keep)
        {
            int removed = 0;
            try
            {
                // a copy made by hand ("Crea backup ora") is the user's: never removed here
                var kept = Versions(p).Where(v => !v.Current && v.Reason != "manuale").ToList();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var survivors = new List<PortVersion>();
                foreach (var v in kept)
                {
                    if (!seen.Add(v.Version ?? "?") || survivors.Count >= keep) { try { Directory.Delete(v.Dir, true); removed++; } catch (Exception e) { Log("old version not removed: " + e.Message); } continue; }
                    survivors.Add(v);
                }
            }
            catch (Exception e) { Log("versions of " + p.Id + ": " + e.Message); }
            return removed;
        }

        // The port's engine and its kept versions on disk.
        // Data shared by hard links between the engine and its kept versions is counted once.
        public long DiskBytes(PortEntry p)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long n = Bytes(BinOf(p), seen);
            foreach (var v in Versions(p).Where(v => !v.Current)) n += Bytes(v.Dir, seen);
            return n;
        }
        static long Bytes(string dir, HashSet<string> seen = null)
        {
            try
            {
                if (!Directory.Exists(dir)) return 0;
                long n = 0;
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    var id = seen != null ? HardLinks.Identity(f.FullName) : null;
                    if (id != null && !seen.Add(id)) continue;
                    n += f.Length;
                }
                return n;
            }
            catch { return 0; }
        }

        // ---------- changelogs ----------
        string ChangelogFile(PortEntry p, string version) => Path.Combine(StateDir(p.Id), "changelog", Regex.Replace(version ?? "sconosciuta", "[^0-9A-Za-z.+-]", "_") + ".txt");

        void SaveChangelogLocked(PortEntry p, string version, IEnumerable<string> notes, string manifestText)
        {
            try
            {
                var lines = (notes ?? Enumerable.Empty<string>()).ToList();
                if (lines.Count == 0 && !string.IsNullOrWhiteSpace(manifestText) && !manifestText.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && !manifestText.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    lines = manifestText.Replace("\r", "").Split('\n').ToList();
                if (lines.Count == 0) return;
                var f = ChangelogFile(p, version);
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllLines(f, lines, new UTF8Encoding(false));
            }
            catch (Exception e) { Log("changelog of " + p.Id + " not kept: " + e.Message); }
        }

        // The notes of a version: kept at install, else the ones the engine carries beside it.
        public string Changelog(PortEntry p, string version)
        {
            var f = ChangelogFile(p, version);
            if (File.Exists(f)) return File.ReadAllText(f);
            if (version == p.Version)
                foreach (var name in new[] { "CHANGES.txt", "CHANGELOG.md", "CHANGELOG.txt", "changelog.txt" })
                {
                    var c = Path.Combine(RootOf(p), name);
                    if (File.Exists(c) && new FileInfo(c).Length < 512 * 1024) return File.ReadAllText(c);
                }
            return null;
        }
    }
}
