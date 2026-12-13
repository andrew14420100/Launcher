// GIMZZY Launcher (unofficial) - self-test of a port updated from its GitHub releases, on the real releases of this
// project's own repository (our material): the older release is installed as a port tied to the repository, then the
// check finds the newer one, picks its package, downloads it, matches the SHA-256 GitHub publishes, and installs it.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using GimzzyLauncher.SelfUpdate;

namespace GimzzyLauncher
{
    public static partial class SelfTest
    {
        static void GitHubPortUpdateTests(string testRoot)
        {
            var repo = Environment.GetEnvironmentVariable("GIMZZY_GITHUB_COLLAUDO");
            if (string.IsNullOrEmpty(repo)) { Ok(true, "aggiornamento dei port da GitHub: non richiesto in questo collaudo"); return; }
            var rels = PortSources.Releases(repo, false, CancellationToken.None).GetAwaiter().GetResult();
            var usable = rels.Where(r => ReleaseVersions.Of(r) != null && ReleaseAssets.Pick(r, null, null, out _) != null)
                .OrderByDescending(ReleaseVersions.Of, System.Collections.Generic.Comparer<string>.Create(Semver.Compare)).ToList();
            Ok(usable.Count >= 2, "release lette da github.com/" + repo, string.Join(", ", usable.Take(4).Select(r => r.Tag)));
            if (usable.Count < 2) return;
            GhRelease newest = usable[0], older = usable[1];

            var root = Path.Combine(testRoot, "launcher con port da GitHub");
            Directory.CreateDirectory(root);
            Func<GhRelease, ReleaseAsset, string> fetch = (rel, a) =>
            {
                var file = Path.Combine(testRoot, "github", a.Asset.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var http = new Http(PortSources.Hosts()))
                    http.Download(a.Asset.Url, file, a.Asset.Size, null, CancellationToken.None).GetAwaiter().GetResult();
                File.Move(file + ".part", file);
                return file;
            };

            // 1. The older release, installed as a new port and tied to the repository.
            var reg = new PortRegistry(root).Load();
            var first = ReleaseAssets.Pick(older, null, null, out _);
            var z1 = fetch(older, first);
            var sha1 = Sha256Text.OfFile(z1);
            Ok(first.Asset.Sha256 != null && Sha256Text.Same(sha1, first.Asset.Sha256), "pacchetto " + first.Asset.Name + " scaricato: SHA-256 uguale a quello pubblicato da GitHub", sha1);
            var (plan1, a1) = reg.Read(z1, sha1, null, null, first.Asset.Sha256, "GitHub " + repo);
            var (port, _) = reg.Install(z1, sha1, reg.Propose(plan1, null, a1), null, null, () => false, null, default(CancellationToken), repo);
            reg.SetReleaseTag(port, repo, older.Tag);
            var save = Path.Combine(reg.RootOf(port), "data", "saves", "slot1.sav");
            Directory.CreateDirectory(Path.GetDirectoryName(save)); File.WriteAllText(save, "progressi");
            var opts = Path.Combine(reg.RootOf(port), "options.ini");
            File.WriteAllText(opts, "frame_rate = 30\n");
            reg = new PortRegistry(root).Load(); port = reg.Find(port.Id);
            Ok(port.Release == repo && port.ReleaseTag == older.Tag, "port associato al repository dopo il riavvio", port.Display + " · " + port.Release + " " + port.ReleaseTag);

            // 2. The check finds the newer release and the package that fits.
            var check = PortUpdates.Check(port, repo, rels, null);
            Ok(check.Available && check.Release.Tag == newest.Tag, "controllo aggiornamenti: trovata " + newest.Tag, check.Available ? check.Asset.Asset.Name + " · " + check.Asset.Kind : check.Why ?? check.Error);
            if (!check.Available) return;
            Ok(!string.IsNullOrWhiteSpace(check.Notes) && check.Notes.Contains(newest.Title), "novità della release mostrate", check.Notes.Split('\n')[0]);

            // 3. A file that is not the one GitHub published is refused before anything is installed.
            var z2 = fetch(newest, check.Asset);
            var sha2 = Sha256Text.OfFile(z2);
            Ok(check.Asset.Asset.Sha256 != null && Sha256Text.Same(sha2, check.Asset.Asset.Sha256), "aggiornamento scaricato: SHA-256 uguale a quello pubblicato da GitHub", sha2);
            var forged = new string('0', 64); string refused = null;
            try { var (pf, af) = reg.Read(z2, sha2, port.Id, null, forged, "GitHub " + repo); if (af.Conflicts.Count > 0 || PortUpdates.NeedsReview(port, reg.Propose(pf, port.Id, af), af, forged) != null) refused = af.Conflicts.FirstOrDefault() ?? "da controllare"; }
            catch (Exception e) { refused = e.Message; }
            Ok(refused != null && reg.Find(port.Id).ReleaseTag == older.Tag, "SHA-256 diverso da quello pubblicato: non installato", refused);

            // 4. The update installs without questions, keeps saves and the engine's settings, and remembers the release.
            var (plan2, a2) = reg.Read(z2, sha2, port.Id, null, check.Asset.Asset.Sha256, "GitHub " + repo);
            var prop = reg.Propose(plan2, plan2.IsUpdate ? reg.UpdateTarget(a2.Manifest, port.Id)?.Id : port.Id, a2);
            var why = PortUpdates.NeedsReview(port, prop, a2, check.Asset.Asset.Sha256);
            Ok(why == null, "aggiornamento installabile senza domande (stesso port, motore riconosciuto, SHA-256 pubblicato)", why);
            if (why != null) return;
            var (after, result) = reg.Install(z2, sha2, prop, null, null, () => false, null, default(CancellationToken), repo);
            reg.SetReleaseTag(after, repo, newest.Tag);
            var probe = PortRegistry.Probe(Path.Combine(reg.BinOf(after), after.Engine));
            Ok(after.Id == port.Id && probe.ok, "aggiornamento installato e motore avviato", after.Display + " · " + probe.note);
            Ok(File.Exists(save) && File.ReadAllText(save) == "progressi", "salvataggi del port conservati");
            Ok(File.Exists(opts) && File.ReadAllText(opts).Contains("frame_rate = 30"), "impostazioni del motore conservate");
            reg = new PortRegistry(root).Load();
            Ok(reg.Find(port.Id).ReleaseTag == newest.Tag && !PortUpdates.Check(reg.Find(port.Id), repo, rels, null).Available, "dopo l'aggiornamento il port risulta aggiornato", reg.Find(port.Id).ReleaseTag);
            Ok(reg.Versions(reg.Find(port.Id)).Count >= 1, "versione precedente conservata per il ripristino", string.Join(", ", reg.Versions(reg.Find(port.Id)).Select(v => v.Version)));
        }
    }
}
