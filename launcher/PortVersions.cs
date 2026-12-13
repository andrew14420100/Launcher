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
                var named = Find(m.Id ?? "") ?? Find(PortIdentity.IdOf(m.Name) ?? "");
                if (named != null) return named;
            }
            return Find(forPort ?? "") ?? Active;
        }

        // Everything that can be told about a package before installing it. The engine's program is copied out of the archive
        // to a temporary file to read its header and text; it is never run.
        public PortAnalysis Analyze(string zip, PackagePlan plan, string publishedSha256 = null, string publishedBy = null)
        {
            string tmp = null;
            try
            {
                PortManifest manifest; EngineProfile scanned = null;
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    manifest = PortCatalog.ReadManifest(z, plan) ?? Peek(z).manifest;
                    var engine = plan.IsUpdate ? null : plan.BinFiles.FirstOrDefault(f => f.rel.Equals(plan.EngineName, StringComparison.OrdinalIgnoreCase)).item;
                    if (engine != null)
                    {
                        tmp = Path.Combine(Path.GetTempPath(), "gimzzy-port-" + Guid.NewGuid().ToString("N") + ".bin");
                        var entry = z.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').Equals(engine.Path, StringComparison.OrdinalIgnoreCase));
                        if (entry != null) using (var src = entry.Open()) using (var dst = File.Create(tmp)) src.CopyTo(dst);
                        else tmp = null;
                        if (tmp != null) try { scanned = EngineScanner.Scan(tmp, KnownKeys, KnownNames); } catch (Exception e) { Log("scan of the package's engine: " + e.Message); }
                    }
                }
                var sys = new List<string> { Environment.SystemDirectory };
                var a = Catalog.Analyze(plan, manifest, scanned, tmp, sys, publishedSha256, publishedBy, State.Ports);
                if (plan.IsUpdate && manifest?.Engine == null && manifest != null && manifest.Base == null)
                    a.Conflicts.RemoveAll(c => c.StartsWith("aggiornamento per la versione", StringComparison.Ordinal));
                return a;
            }
            finally { if (tmp != null) try { File.Delete(tmp); } catch { } }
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
        public long DiskBytes(PortEntry p)
        {
            long n = Bytes(BinOf(p));
            foreach (var v in Versions(p).Where(v => !v.Current)) n += Bytes(v.Dir);
            return n;
        }
        static long Bytes(string dir)
        {
            try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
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
