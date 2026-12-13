using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // A port that is not GIMZZY, updated only from its GitHub releases, the way the launcher does it: the check picks the
    // release and the file, the registry installs it, and a package that does not fit leaves the port as it was.
    public class UniversalUpdatesTests
    {
        const string Manifest = @"{ ""id"": ""vodka"", ""name"": ""Vodka"", ""version"": ""VER"", ""engine"": ""vodka.exe"", ""contract"": ""custom"" }";

        sealed class Repo
        {
            public readonly Fixture F;
            public readonly List<GhRelease> Releases = new List<GhRelease>();
            readonly Dictionary<string, string> files = new Dictionary<string, string>();
            public Repo(Fixture f) { F = f; }

            public string Full(string v) => F.Zip("Vodka-" + v + "-full.zip", new (string, object)[]
                { ("Vodka/port.json", Manifest.Replace("VER", v)), ("Vodka/bin/vodka.exe", PortCatalogTests.Engine("vodka " + v)), ("Vodka/bin/data.txt", "dati " + v) });
            public string Update(string name, string from, string to) => F.Zip(name, new (string, object)[]
                { ("port.json", @"{ ""id"": ""vodka"", ""type"": ""update"", ""base"": """ + from + @""", ""version"": """ + to + @""" }"), ("bin/data.txt", "dati " + to) });

            public void Publish(string tag, params string[] zips)
            {
                var r = new GhRelease { Tag = tag, Name = tag, Body = "Novità " + tag };
                foreach (var z in zips)
                {
                    files[Path.GetFileName(z)] = z;
                    r.Assets.Add(new GhAsset { Name = Path.GetFileName(z), Size = new FileInfo(z).Length, Url = "https://github.com/autore/vodka/releases/download/" + tag + "/" + Path.GetFileName(z), Digest = "sha256:" + Sha256Text.OfFile(z) });
                }
                Releases.Add(r);
            }
            public string Downloaded(ReleaseAsset a) => files[a.Asset.Name];
        }

        // What InstallPortRelease does with a downloaded file: read it against the port, refuse what needs a decision, install.
        static PortEntry Install(PortRegistry r, PortEntry p, string zip, string published, string tag)
        {
            var sha = Sha256Text.OfFile(zip);
            Assert.Equal(published, sha);
            var (plan, a) = r.Read(zip, sha, p.Id, null, published, "GitHub autore/vodka " + tag);
            var prop = r.Propose(plan, plan.IsUpdate ? r.UpdateTarget(a.Manifest, p.Id)?.Id : p.Id, a);
            Assert.Null(PortUpdates.NeedsReview(p, prop, a, published));
            var (port, _) = r.Install(zip, sha, prop, null, null, () => false, null);
            r.SetReleaseTag(port, "autore/vodka", tag);
            return port;
        }

        [Fact]
        public void Skipped_versions_incremental_chains_and_a_package_that_does_not_fit()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var repo = new Repo(f);
            var (p, _) = PortCatalogTests.Import(r, repo.Full("1.0"));
            Assert.Null(r.Associate(p, "autore/vodka"));
            r.SetReleaseTag(p, "autore/vodka", "v1.0");

            // 1.1 skipped: from 1.0 the update of 1.2 does not fit, the FULL package of 1.2 does
            repo.Publish("v1.0", repo.Full("1.0"));
            repo.Publish("v1.1", repo.Update("Vodka-1.1-update-from-1.0.zip", "1.0", "1.1"));
            repo.Publish("v1.2", repo.Update("Vodka-1.2-update-from-1.1.zip", "1.1", "1.2"), repo.Full("1.2"));
            var c = PortUpdates.Check(p, "autore/vodka", repo.Releases, null);
            Assert.Equal("v1.2", c.Release.Tag);
            Assert.Equal("Vodka-1.2-full.zip", c.Asset.Asset.Name);
            Assert.Equal(new[] { "v1.2", "v1.1" }, c.Between.Select(x => x.Tag));
            p = Install(r, p, repo.Downloaded(c.Asset), c.Asset.Asset.Sha256, c.Release.Tag);
            Assert.Equal("1.2", p.Version);
            Assert.Equal("dati 1.2", File.ReadAllText(Path.Combine(r.BinOf(p), "data.txt")));

            // two incrementals published together: the newest has no file for 1.2, so the one before it goes first
            repo.Publish("v1.3", repo.Update("Vodka-1.3-update-from-1.2.zip", "1.2", "1.3"));
            repo.Publish("v1.4", repo.Update("Vodka-1.4-update-from-1.3.zip", "1.3", "1.4"));
            c = PortUpdates.Check(p, "autore/vodka", repo.Releases, null);
            Assert.Equal("v1.3", c.Release.Tag);
            p = Install(r, p, repo.Downloaded(c.Asset), c.Asset.Asset.Sha256, c.Release.Tag);
            Assert.Equal("1.3", p.Version);
            c = PortUpdates.Check(p, "autore/vodka", repo.Releases, null);
            Assert.Equal("v1.4", c.Release.Tag);
            Assert.True(c.Asset.Update);
            p = Install(r, p, repo.Downloaded(c.Asset), c.Asset.Asset.Sha256, c.Release.Tag);
            Assert.Equal("1.4", p.Version);
            Assert.False(PortUpdates.Check(p, "autore/vodka", repo.Releases, null).Available);

            // an update whose name says nothing of its base, made for another version: refused, nothing changes; the FULL
            // package of the same release (the launcher's second try) goes in
            repo.Publish("v1.5", repo.Update("Vodka-1.5-update.zip", "1.3", "1.5"), repo.Full("1.5"));
            c = PortUpdates.Check(p, "autore/vodka", repo.Releases, null);
            Assert.Equal("Vodka-1.5-update.zip", c.Asset.Asset.Name);
            var zip = repo.Downloaded(c.Asset);
            var sha = Sha256Text.OfFile(zip);
            Assert.ThrowsAny<PackageException>(() =>
            {
                var (plan, a) = r.Read(zip, sha, p.Id, null, sha, "GitHub");
                r.Install(zip, sha, r.Propose(plan, p.Id, a), null, null, () => false, null);
            });
            Assert.Equal("1.4", p.Version);
            Assert.Equal("dati 1.4", File.ReadAllText(Path.Combine(r.BinOf(p), "data.txt")));
            var full = ReleaseAssets.Pick(c.Release, null, null, out _);
            Assert.False(full.Update);
            p = Install(r, p, repo.Downloaded(full), full.Asset.Sha256, c.Release.Tag);
            Assert.Equal("1.5", p.Version);

            // every version reached is kept, newest first, and the registry read again agrees
            Assert.Equal("1.5", r.Versions(p).First(v => v.Current).Version);
            var again = new PortRegistry(f.Root).Load().Find(p.Id);
            Assert.Equal("1.5", again.Version);
            Assert.Equal("v1.5", again.ReleaseTag);
        }

        [Fact]
        public void A_release_with_only_updates_for_other_versions_says_why_and_offers_nothing()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var repo = new Repo(f);
            var (p, _) = PortCatalogTests.Import(r, repo.Full("2.0"));
            repo.Publish("v2.2", repo.Update("Vodka-2.2-update-from-2.1.zip", "2.1", "2.2"));
            var c = PortUpdates.Check(p, "autore/vodka", repo.Releases, null);
            Assert.False(c.Available);
            Assert.Contains("2.1", c.Why);
            Assert.Contains("completo", c.Why);
        }
    }
}
