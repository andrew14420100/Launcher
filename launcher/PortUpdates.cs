// Updates of ports published as GitHub releases: which version a release is, whatever its tag looks like; which of its
// files fits this port and this PC (update or full, generic or for one GPU maker); and whether it can be installed
// without asking. Reads nothing from the network itself: the releases are handed in.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.Porting
{
    public sealed class ReleaseAsset
    {
        public GhAsset Asset;
        public bool Update, Full, Ignored;
        public string Base;      // the version an update package says it applies to, when its name says it
        public string Gpu;       // nvidia | amd | intel; null for every card
        public string Kind => Update ? "aggiornamento" : "completo";
    }

    public sealed class PortUpdateCheck
    {
        public PortEntry Port; public string Repo;
        public GhRelease Release; public ReleaseAsset Asset;
        public List<GhRelease> Between = new List<GhRelease>();   // every release newer than the installed one, newest first
        public string Error, Why;                                 // Error: not read; Why: nothing suitable to install
        public bool Available => Release != null && Asset != null;
        public string Notes => string.Join("\n\n", Between.Select(r => "## " + r.Title + "\n" + (string.IsNullOrWhiteSpace(r.Body) ? "Nessuna nota." : r.Body.Trim())));
    }

    public static class ReleaseVersions
    {
        // 1.2, v1.2.3, Release-1.2.3, port_v2.0.1-beta.2, 2026.12.01, "build 2.1 RC1": the first version-like number, with a
        // pre-release word right after it
        static readonly Regex V = new Regex(@"(?<![0-9A-Za-z.])[vV]?(?<n>\d+(?:\.\d+){0,3})(?:[-_ .]?(?<p>(?:alpha|beta|rc|pre|preview|nightly|dev|test)(?:[.\-_]?\d+)?))?(?![0-9])", RegexOptions.IgnoreCase);

        public static string In(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = V.Match(text);
            if (!m.Success) return null;
            if (!m.Groups["p"].Success) return m.Groups["n"].Value;
            // rc1, RC-1, rc_1 all as rc.1, so rc.10 sorts after rc.9
            return m.Groups["n"].Value + "-" + Regex.Replace(m.Groups["p"].Value.ToLowerInvariant(), @"^([a-z]+)[._\- ]?(\d+)$", "$1.$2");
        }

        public static string Of(GhRelease r) => In(r?.Tag) ?? In(r?.Name);
    }

    public static class ReleaseAssets
    {
        static readonly Regex UpdateWord = new Regex(@"(^|[-_ .()])(update|upd|patch|incrementale|incremental|delta|diff)([-_ .()]|$)", RegexOptions.IgnoreCase);
        static readonly Regex FullWord = new Regex(@"(^|[-_ .()])(full|completo|complete|standalone|portable)([-_ .()]|$)", RegexOptions.IgnoreCase);
        static readonly Regex Skip = new Regex(@"(^|[-_ .()])(debug|symbols|pdb|sources?|src|docs?|launcher-update)([-_ .()]|$)", RegexOptions.IgnoreCase);
        static readonly Regex BaseFrom = new Regex(@"(?:from|base|da)[-_ ]?v?(\d+(?:\.\d+){0,3})", RegexOptions.IgnoreCase);
        static readonly Regex BaseTo = new Regex(@"v?(\d+(?:\.\d+){1,3})[-_ ]?(?:to|a|->)[-_ ]?v?\d+(?:\.\d+){0,3}", RegexOptions.IgnoreCase);
        static readonly (string vendor, Regex word)[] Gpus =
        {
            ("nvidia", new Regex(@"(^|[-_ .()])(nvidia|geforce|rtx|nv)([-_ .()]|$)", RegexOptions.IgnoreCase)),
            ("amd", new Regex(@"(^|[-_ .()])(amd|radeon)([-_ .()]|$)", RegexOptions.IgnoreCase)),
            ("intel", new Regex(@"(^|[-_ .()])(intel|arc)([-_ .()]|$)", RegexOptions.IgnoreCase)),
        };

        public static ReleaseAsset Classify(GhAsset a)
        {
            var n = a.Name;
            var r = new ReleaseAsset { Asset = a, Update = UpdateWord.IsMatch(n), Full = FullWord.IsMatch(n), Ignored = Skip.IsMatch(n) };
            if (r.Update)
            {
                var m = BaseFrom.Match(n); if (!m.Success) m = BaseTo.Match(n);
                if (m.Success) r.Base = m.Groups[1].Value;
            }
            var gpus = Gpus.Where(g => g.word.IsMatch(n)).Select(g => g.vendor).ToList();
            r.Gpu = gpus.Count == 1 ? gpus[0] : null;
            return r;
        }

        // gpu: "nvidia", "amd", "intel" for this PC's card, "generic" to never take a card-specific package, null when unknown.
        // installed: the version in place, null for a new install. Returns null with the reason when nothing fits.
        public static ReleaseAsset Pick(GhRelease r, string installed, string gpu, out string why)
        {
            why = null;
            var all = r.Packages.Select(Classify).Where(a => !a.Ignored).ToList();
            if (all.Count == 0) { why = "La release non contiene pacchetti ZIP del port."; return null; }
            List<ReleaseAsset> usable;
            if (gpu == "nvidia" || gpu == "amd" || gpu == "intel")
                usable = all.Where(a => a.Gpu == gpu).Concat(all.Where(a => a.Gpu == null)).ToList();
            else usable = all.Where(a => a.Gpu == null).ToList();
            if (usable.Count == 0)
            {
                why = "La release ha solo pacchetti per schede " + string.Join(", ", all.Select(a => a.Gpu).Distinct().Select(Maker)) + (gpu == null ? ": scegli la variante nelle impostazioni di aggiornamento del port." : ", non per questo PC.");
                return null;
            }
            if (installed != null)
            {
                var update = usable.FirstOrDefault(a => a.Update && (a.Base == null || Semver.Compare(a.Base, installed) == 0));
                if (update != null) return update;
            }
            var full = usable.FirstOrDefault(a => !a.Update && a.Full) ?? usable.FirstOrDefault(a => !a.Update);
            if (full != null) return full;
            var any = installed != null ? usable.FirstOrDefault(a => a.Update && a.Base == null) : null;
            if (any != null) return any;
            why = installed != null ? "La release ha solo aggiornamenti per altre versioni (" + string.Join(", ", usable.Select(a => a.Base).Where(b => b != null).Distinct()) + "): serve il pacchetto completo." : "La release ha solo pacchetti di aggiornamento: serve il pacchetto completo per installare il port.";
            return null;
        }

        public static string Maker(string gpu) => gpu == "nvidia" ? "NVIDIA" : gpu == "amd" ? "AMD" : gpu == "intel" ? "Intel" : "tutte";
    }

    public static class PortUpdates
    {
        // The version a port is at, in the numbering of its repository: the release it came from when known, its own
        // otherwise. No version declared ("sconosciuta", "?", nothing) is no version at all: the check then offers
        // the latest release instead of standing still comparing against a word.
        public static string InstalledRelease(PortEntry p) => ReleaseVersions.In(p.ReleaseTag) ?? Semver.Normalize(p.Version);

        public static PortUpdateCheck Check(PortEntry p, string repo, List<GhRelease> releases, string gpu)
        {
            var c = new PortUpdateCheck { Port = p, Repo = repo };
            var current = p != null ? InstalledRelease(p) : null;
            var ordered = releases.Where(r => ReleaseVersions.Of(r) != null).OrderByDescending(ReleaseVersions.Of, Comparer<string>.Create(Semver.Compare)).ToList();
            c.Between = current == null ? ordered.Take(1).ToList() : ordered.Where(r => Semver.Compare(ReleaseVersions.Of(r), current) > 0).ToList();
            foreach (var r in c.Between)
            {
                var a = ReleaseAssets.Pick(r, current, gpu, out var why);
                if (a != null) { c.Release = r; c.Asset = a; break; }
                c.Why = c.Why ?? r.Title + ": " + why;
            }
            if (c.Release != null) c.Why = null;
            return c;
        }

        // An update installs without the preview only when nothing in it needs a decision: same port, an engine the launcher
        // knows how to start, nothing missing or conflicting, and the file's SHA-256 published by GitHub and matched.
        public static string NeedsReview(PortEntry target, PortProposal prop, PortAnalysis a, string publishedSha)
        {
            if (string.IsNullOrEmpty(publishedSha)) return "GitHub non pubblica lo SHA-256 di questo file: controlla l'anteprima prima di installarlo.";
            if (a == null) return "Il pacchetto non è stato analizzato.";
            if (a.Conflicts.Count > 0) return string.Join("; ", a.Conflicts) + ".";
            if (prop.Existing == null || prop.Existing.Id != target.Id) return "Il pacchetto non risulta un aggiornamento di " + target.Display + ".";
            if (!prop.Recognized) return "Il pacchetto non dice come avviare il motore: serve la configurazione guidata.";
            if (a.MissingDependencies.Count > 0) return "Mancano librerie: " + string.Join(", ", a.MissingDependencies) + ".";
            if (prop.Match == PortMatch.Older || (a.Manifest?.Version != null && target.Version != null && Semver.Compare(a.Manifest.Version, target.Version) < 0)) return "Il pacchetto contiene una versione precedente a quella installata.";
            return null;
        }
    }
}

namespace GimzzyLauncher.Porting
{
    public sealed partial class PortRegistry
    {
        // A port's repository, kept with it: its updates are read from there whatever way it was first installed.
        public string Associate(PortEntry p, string repo, string channel = null, string gpu = null)
        {
            string norm = null;
            if (!string.IsNullOrWhiteSpace(repo))
            {
                norm = PortSources.Normalize(repo);
                if (norm == null) return "Scrivi il repository come proprietario/nome (ad esempio autore/mio-port) o incolla il suo indirizzo github.com.";
            }
            if (channel != null && channel != "prerelease") channel = null;
            if (gpu != null && gpu != "nvidia" && gpu != "amd" && gpu != "intel" && gpu != "generic") gpu = null;
            lock (sync)
            {
                if (!string.Equals(p.Release, norm, StringComparison.OrdinalIgnoreCase)) p.ReleaseTag = null;
                p.Release = norm; p.Channel = channel; p.GpuVariant = gpu;
                SaveLocked();
            }
            Log("port " + p.Id + ": repository " + (norm ?? "none") + (channel != null ? " (pre-releases)" : "") + (gpu != null ? " gpu " + gpu : ""));
            return null;
        }

        public void SetReleaseTag(PortEntry p, string repo, string tag)
        {
            lock (sync) { p.Release = PortSources.Normalize(repo) ?? p.Release; p.ReleaseTag = tag; SaveLocked(); }
        }

        // The repository a port's package declared for its updates (or named as its home), offered for a one-click
        // link when none is associated yet: ports installed before the association became automatic.
        public static string SuggestedRepo(PortEntry p) =>
            p.Release == null ? PortSources.Normalize(p.UpdateRepo) ?? PortSources.Normalize(p.Homepage)
                ?? FamilyRepo(p.Family, p.ProfileId) : null;

        // A family the launcher knows and whose releases live in one known repository, offered as a suggestion
        // only: a family name is a label, so the link is made by the user's click, never in silence.
        public static string FamilyRepo(string family, string profileId) =>
            string.Equals(family, "vodka", StringComparison.OrdinalIgnoreCase)
            || string.Equals(profileId, "vodka", StringComparison.OrdinalIgnoreCase) ? "skuza-oss/vodka" : null;
    }
}
