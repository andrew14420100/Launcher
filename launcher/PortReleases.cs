// Ports published as GitHub releases, from repositories the user adds by hand, and the record of what was downloaded.
// Nothing is fetched on its own schedule: the list is read when the user opens it or asks for updates.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;

namespace GimzzyLauncher.Porting
{
    [DataContract]
    public sealed class GhAsset
    {
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "size")] public long Size;
        [DataMember(Name = "browser_download_url")] public string Url;
        [DataMember(Name = "digest")] public string Digest;

        // GitHub computes it on upload ("sha256:<hex>"); older assets have none
        public string Sha256
        {
            get
            {
                if (Digest == null || !Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
                var h = Digest.Substring(7).Trim().ToLowerInvariant();
                return Regex.IsMatch(h, "^[0-9a-f]{64}$") ? h : null;
            }
        }
    }

    [DataContract]
    public sealed class GhRelease
    {
        [DataMember(Name = "tag_name")] public string Tag;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "body")] public string Body;
        [DataMember(Name = "draft")] public bool Draft;
        [DataMember(Name = "prerelease")] public bool Prerelease;
        [DataMember(Name = "published_at")] public string Published;
        [DataMember(Name = "html_url")] public string Page;
        [DataMember(Name = "assets")] public List<GhAsset> Assets = new List<GhAsset>();

        public string Version => ReleaseVersions.Of(this) ?? (Tag ?? "").Trim().TrimStart('v', 'V');
        public string Title => string.IsNullOrWhiteSpace(Name) ? Tag : Name.Trim();
        public IEnumerable<GhAsset> Packages => Assets.Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    public static class PortSources
    {
        static readonly Regex Repo = new Regex(@"^(?<o>[A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(?<r>[A-Za-z0-9._-]{1,100})$");
        static readonly Regex Url = new Regex(@"^https?://(www\.)?github\.com/(?<o>[^/\s]+)/(?<r>[^/\s#?]+)", RegexOptions.IgnoreCase);
        static readonly Regex SafeAsset = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 ._()+-]{0,150}\.zip$", RegexOptions.IgnoreCase);

        // "owner/repo" or a github.com address of the repository or one of its pages; null when it is neither
        public static string Normalize(string input)
        {
            var s = (input ?? "").Trim();
            var u = Url.Match(s);
            if (u.Success) s = u.Groups["o"].Value + "/" + u.Groups["r"].Value;
            if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            var m = Repo.Match(s);
            if (!m.Success || m.Groups["r"].Value == "." || m.Groups["r"].Value == "..") return null;
            return s;
        }

        static string File(string root) => Path.Combine(root, "UserData", "port-sources.json");

        public static List<string> Load(string root)
        {
            try
            {
                var f = File(root);
                if (!System.IO.File.Exists(f)) return new List<string>();
                using (var s = System.IO.File.OpenRead(f))
                {
                    var list = (List<string>)new DataContractJsonSerializer(typeof(List<string>)).ReadObject(s);
                    return list.Select(Normalize).Where(x => x != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
            }
            catch { return new List<string>(); }
        }

        public static void Save(string root, IEnumerable<string> repos)
        {
            var f = File(root);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            var tmp = f + ".tmp";
            using (var s = System.IO.File.Create(tmp))
                new DataContractJsonSerializer(typeof(List<string>)).WriteObject(s, repos.Select(Normalize).Where(x => x != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            if (System.IO.File.Exists(f)) System.IO.File.Replace(tmp, f, null); else System.IO.File.Move(tmp, f);
        }

        // The API answers lists; the files come from github.com and its storage hosts, the same ones the launcher's own update uses.
        public static UpdateSource Hosts() => new UpdateSource
        {
            Hosts = new[] { "api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com" },
        };

        public static string ApiUrl(string repo) => "https://api.github.com/repos/" + repo + "/releases?per_page=20";

        // Published releases with at least one ZIP; drafts never, pre-releases only when asked. Asset names that could not be a
        // plain file name, and download addresses off GitHub, are left out rather than trusted.
        public static List<GhRelease> Parse(byte[] json, bool prereleases)
        {
            List<GhRelease> all;
            using (var ms = new MemoryStream(json))
                all = (List<GhRelease>)new DataContractJsonSerializer(typeof(List<GhRelease>)).ReadObject(ms);
            var outList = new List<GhRelease>();
            foreach (var r in all ?? new List<GhRelease>())
            {
                if (r == null || r.Draft || (r.Prerelease && !prereleases) || string.IsNullOrWhiteSpace(r.Tag)) continue;
                r.Assets = (r.Assets ?? new List<GhAsset>()).Where(a => a != null && a.Name != null && SafeAsset.IsMatch(a.Name) && a.Size > 0
                    && Uri.TryCreate(a.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)).ToList();
                if (r.Packages.Any()) outList.Add(r);
            }
            return outList.OrderByDescending(r => r.Version, Comparer<string>.Create(Semver.Compare)).ToList();
        }

        public static async Task<List<GhRelease>> Releases(string repo, bool prereleases, CancellationToken ct)
        {
            if (Normalize(repo) != repo) throw new ArgumentException("Repository non valido: " + repo);
            using (var http = new Http(Hosts()) { NotFoundMessage = "Il repository " + repo + " non esiste o non è pubblico.", Attempts = 2 })
                return Parse(await http.GetSmall(ApiUrl(repo), 4 << 20, ct).ConfigureAwait(false), prereleases);
        }

        // A newer release than the version installed, for a port imported from this repository
        public static GhRelease Newer(IEnumerable<GhRelease> releases, string installed)
            => releases.Where(r => Semver.Compare(r.Version, installed) > 0).OrderByDescending(r => r.Version, Comparer<string>.Create(Semver.Compare)).FirstOrDefault();

        // Which ZIP of a release to take: an update package when the port is installed and the release has one built on
        // that version, else the full one. Names decide only between files of the same release, never what a package is.
        public static GhAsset Pick(GhRelease r, bool installed)
        {
            var zips = r.Packages.ToList();
            if (zips.Count <= 1) return zips.FirstOrDefault();
            Func<GhAsset, bool> upd = a => Regex.IsMatch(a.Name, @"(^|[-_ .])(update|upd|patch|incrementale)([-_ .]|$)", RegexOptions.IgnoreCase);
            var pick = installed ? zips.FirstOrDefault(upd) : null;
            return pick ?? zips.FirstOrDefault(a => !upd(a)) ?? zips[0];
        }

        public static string SafeName(string asset) => SafeAsset.IsMatch(asset ?? "") ? asset : null;

        // where a download goes: one folder per repository, resumed from the .part already there
        public static string DownloadPath(string root, string repo, string asset)
        {
            if (Normalize(repo) != repo || SafeName(asset) == null) throw new ArgumentException("Nome del file non valido.");
            return Path.Combine(root, "UserData", "downloads", repo.Replace('/', '_'), asset);
        }
    }

    [DataContract]
    public sealed class DownloadRecord
    {
        [DataMember] public DateTime When;
        [DataMember] public string Name, File, Source, Sha256, Outcome, Note;
        [DataMember] public long Size;
    }

    // UserData\downloads.json: the last downloads and installs, newest first, so the Download page can show what happened
    public sealed class DownloadHistory
    {
        public const int Keep = 40;
        readonly string file;
        readonly object gate = new object();
        public DownloadHistory(string root) { file = Path.Combine(root, "UserData", "downloads.json"); }

        public List<DownloadRecord> List()
        {
            lock (gate)
            {
                try
                {
                    if (!System.IO.File.Exists(file)) return new List<DownloadRecord>();
                    using (var s = System.IO.File.OpenRead(file))
                        return ((List<DownloadRecord>)new DataContractJsonSerializer(typeof(List<DownloadRecord>)).ReadObject(s)) ?? new List<DownloadRecord>();
                }
                catch { return new List<DownloadRecord>(); }
            }
        }

        public void Add(DownloadRecord r)
        {
            lock (gate)
            {
                var list = List();
                list.Insert(0, r);
                if (list.Count > Keep) list.RemoveRange(Keep, list.Count - Keep);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var tmp = file + ".tmp";
                using (var s = System.IO.File.Create(tmp))
                    new DataContractJsonSerializer(typeof(List<DownloadRecord>)).WriteObject(s, list);
                if (System.IO.File.Exists(file)) System.IO.File.Replace(tmp, file, null); else System.IO.File.Move(tmp, file);
            }
        }

        public void Clear() { lock (gate) { try { System.IO.File.Delete(file); } catch { } } }
    }
}
