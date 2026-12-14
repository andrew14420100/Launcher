using System.Collections.Generic;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Updates from GitHub releases: versions whatever the tag looks like, the right file for the port and the card,
    // and which updates can go in without asking.
    public class PortUpdatesTests
    {
        static GhAsset A(string name) => new GhAsset { Name = name, Size = 10, Url = "https://github.com/a/b/releases/download/x/" + name, Digest = "sha256:" + new string('a', 64) };
        static GhRelease R(string tag, params string[] assets) => new GhRelease { Tag = tag, Name = tag, Body = "Novità di " + tag, Assets = assets.Select(A).ToList() };

        [Theory]
        [InlineData("v1.2.3", "1.2.3")]
        [InlineData("1.2", "1.2")]
        [InlineData("Release-1.2.3", "1.2.3")]
        [InlineData("vodka_v2.0.1-beta.2", "2.0.1-beta.2")]
        [InlineData("LarpCity 3.1 RC1", "3.1-rc.1")]
        [InlineData("v3.1-rc_12", "3.1-rc.12")]
        [InlineData("2026.12.01", "2026.12.01")]
        [InlineData("build-45", "45")]
        [InlineData("x64-v4.0.0", "4.0.0")]
        [InlineData("nightly", null)]
        public void Release_versions_are_read_from_any_naming(string tag, string expected)
        {
            Assert.Equal(expected, ReleaseVersions.In(tag));
        }

        [Theory]
        [InlineData("2.1.0-beta.10", "2.1.0-beta.2")]
        [InlineData("3.1-rc.10", "3.1-rc.9")]
        [InlineData("2.1.0-rc.1", "2.1.0-beta.5")]
        [InlineData("2.1.0-beta.1", "2.1.0-beta")]
        [InlineData("2026.12.01", "2026.11.30")]
        [InlineData("20261201", "20261130")]
        public void Versions_compare_as_people_read_them(string newer, string older)
        {
            Assert.True(Semver.Compare(newer, older) > 0, newer + " > " + older);
            Assert.True(Semver.Compare(older, newer) < 0, older + " < " + newer);
        }

        [Fact]
        public void The_newest_of_many_betas_is_offered()
        {
            var rels = Enumerable.Range(1, 12).Select(i => R("v2.1.0-beta." + i, "V-full.zip")).ToList();
            var c = PortUpdates.Check(new PortEntry { Id = "v", Version = "2.1.0-beta.9" }, "a/b", rels, null);
            Assert.Equal("v2.1.0-beta.12", c.Release.Tag);
            Assert.Equal(3, c.Between.Count);
        }

        [Fact]
        public void Pre_releases_sort_before_the_final_version()
        {
            var c = PortUpdates.Check(new PortEntry { Id = "v", Version = "2.0.0" }, "a/b",
                new List<GhRelease> { R("v2.1.0-beta.1", "V-full.zip"), R("v2.1.0", "V-full.zip"), R("v1.9", "V-full.zip") }, null);
            Assert.Equal("v2.1.0", c.Release.Tag);
            Assert.Equal(new[] { "v2.1.0", "v2.1.0-beta.1" }, c.Between.Select(r => r.Tag));
            Assert.Contains("Novità di v2.1.0-beta.1", c.Notes);
        }

        [Fact]
        public void The_package_fits_the_installed_version_and_the_card()
        {
            var rel = R("v2.1", "Vodka-2.1-FULL.zip", "Vodka-2.1-UPDATE-from-2.0.zip", "Vodka-2.1-NVIDIA-FULL.zip", "Vodka-2.1-AMD-FULL.zip", "Vodka-2.1-debug-symbols.zip", "Vodka-2.1-sources.zip");
            Assert.Equal("Vodka-2.1-UPDATE-from-2.0.zip", ReleaseAssets.Pick(rel, "2.0", null, out _).Asset.Name);
            Assert.Equal("Vodka-2.1-FULL.zip", ReleaseAssets.Pick(rel, "1.9", null, out _).Asset.Name);     // the update is for 2.0
            Assert.Equal("Vodka-2.1-NVIDIA-FULL.zip", ReleaseAssets.Pick(rel, null, "nvidia", out _).Asset.Name);
            Assert.Equal("Vodka-2.1-AMD-FULL.zip", ReleaseAssets.Pick(rel, "1.0", "amd", out _).Asset.Name);
            Assert.Equal("Vodka-2.1-FULL.zip", ReleaseAssets.Pick(rel, null, "intel", out _).Asset.Name);   // no Intel build: the generic one
            Assert.Equal("Vodka-2.1-FULL.zip", ReleaseAssets.Pick(rel, null, "generic", out _).Asset.Name);

            var onlyCards = R("v3", "X-nvidia.zip", "X-amd.zip");
            Assert.Null(ReleaseAssets.Pick(onlyCards, null, "intel", out var why));
            Assert.Contains("NVIDIA", why);
            Assert.Null(ReleaseAssets.Pick(onlyCards, null, null, out _));
            Assert.Null(ReleaseAssets.Pick(R("v3", "X-update-from-2.5.zip"), "2.0", null, out why));
            Assert.Contains("2.5", why);

            // our own release layout: FULL with the engine, the light launcher package, update manifests
            var ours = R("v1.3.4", "GIMZZY-Launcher-1.3.4-FULL-win-x64.zip", "GIMZZY-Launcher-1.3.4-win-x64.zip");
            Assert.Equal("GIMZZY-Launcher-1.3.4-FULL-win-x64.zip", ReleaseAssets.Pick(ours, null, "nvidia", out _).Asset.Name);
        }

        [Fact]
        public void The_installed_release_is_compared_in_the_repository_numbering()
        {
            // the engine says 4.0.0, the repository numbers its releases 1.3.x
            var p = new PortEntry { Id = "g", Version = "4.0.0", Release = "a/b", ReleaseTag = "v1.3.3" };
            var c = PortUpdates.Check(p, "a/b", new List<GhRelease> { R("v1.3.4", "G-FULL.zip"), R("v1.3.3", "G-FULL.zip") }, null);
            Assert.Equal("v1.3.4", c.Release.Tag);
            p.ReleaseTag = "v1.3.4";
            Assert.False(PortUpdates.Check(p, "a/b", new List<GhRelease> { R("v1.3.4", "G-FULL.zip") }, null).Available);
        }

        [Fact]
        public void A_port_keeps_its_repository_settings()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v.zip", new (string, object)[] { ("V/port.json", @"{ ""name"": ""V"", ""version"": ""1.0"", ""engine"": ""v.exe"", ""contract"": ""custom"", ""homepage"": ""https://github.com/autore/vodka-port"" }"), ("V/bin/v.exe", PortCatalogTests.Engine("v")) }));
            // the homepage already linked it at install: no suggestion left to make
            Assert.Equal("autore/vodka-port", p.Release);
            Assert.Null(PortRegistry.SuggestedRepo(p));
            Assert.NotNull(r.Associate(p, "non è un repository"));
            Assert.Null(r.Associate(p, "https://github.com/autore/vodka-port/releases", "prerelease", "amd"));
            r.SetReleaseTag(p, "autore/vodka-port", "v1.0");
            var again = new PortRegistry(f.Root).Load().Find(p.Id);
            Assert.Equal("autore/vodka-port", again.Release);
            Assert.Equal("prerelease", again.Channel); Assert.Equal("amd", again.GpuVariant); Assert.Equal("v1.0", again.ReleaseTag);
            Assert.Null(r.Associate(p, null));
            Assert.Null(p.Release); Assert.Null(p.ReleaseTag);
        }

        [Fact]
        public void Only_updates_without_open_questions_install_without_the_preview()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var manifest = @"{ ""id"": ""v"", ""name"": ""V"", ""version"": ""VER"", ""engine"": ""v.exe"", ""contract"": ""custom"" }";
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v1.zip", new (string, object)[] { ("V/port.json", manifest.Replace("VER", "1.0")), ("V/bin/v.exe", PortCatalogTests.Engine("v1")) }));
            var zip = f.Zip("v2.zip", new (string, object)[] { ("V/port.json", manifest.Replace("VER", "2.0")), ("V/bin/v.exe", PortCatalogTests.Engine("v2")) });
            var sha = Sha256Text.OfFile(zip);
            var (plan, a) = r.Read(zip, sha, p.Id, null, sha, "GitHub");
            var prop = r.Propose(plan, p.Id, a);
            Assert.Null(PortUpdates.NeedsReview(p, prop, a, sha));
            Assert.NotNull(PortUpdates.NeedsReview(p, prop, a, null));
            var other = new PortEntry { Id = "altro", Name = "Altro" };
            Assert.NotNull(PortUpdates.NeedsReview(other, prop, a, sha));
            var older = f.Zip("v0.zip", new (string, object)[] { ("V/port.json", manifest.Replace("VER", "0.9")), ("V/bin/v.exe", PortCatalogTests.Engine("v0")) });
            var sha0 = Sha256Text.OfFile(older);
            var (plan0, a0) = r.Read(older, sha0, p.Id, null, sha0, "GitHub");
            Assert.NotNull(PortUpdates.NeedsReview(p, r.Propose(plan0, p.Id, a0), a0, sha0));
        }
    }
}
