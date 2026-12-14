using System;
using System.IO;
using System.Linq;
using System.Text;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Ports from GitHub releases: which repositories, releases and files are accepted, and the download history.
    public class PortReleaseTests
    {
        static string Asset(string name, long size = 1000, string url = null, string digest = null)
            => "{\"name\":\"" + name + "\",\"size\":" + size + ",\"browser_download_url\":\"" + (url ?? "https://github.com/o/r/releases/download/x/" + name) + "\""
               + (digest != null ? ",\"digest\":\"" + digest + "\"" : "") + ",\"uploader\":{\"login\":\"o\"}}";
        static string Release(string tag, bool draft = false, bool pre = false, params string[] assets)
            => "{\"tag_name\":\"" + tag + "\",\"name\":null,\"body\":\"note\",\"draft\":" + (draft ? "true" : "false") + ",\"prerelease\":" + (pre ? "true" : "false")
               + ",\"published_at\":\"2026-05-01T10:00:00Z\",\"html_url\":\"https://github.com/o/r/releases/tag/" + tag + "\",\"assets\":[" + string.Join(",", assets) + "]}";
        static byte[] Json(params string[] releases) => Encoding.UTF8.GetBytes("[" + string.Join(",", releases) + "]");

        [Theory]
        [InlineData("owner/repo", "owner/repo")]
        [InlineData(" https://github.com/Some-One/my.port/releases/tag/v1 ", "Some-One/my.port")]
        [InlineData("https://github.com/o/r.git", "o/r")]
        [InlineData("o/..", null)]
        [InlineData("https://example.com/o/r", null)]
        [InlineData("o/r/extra", null)]
        [InlineData("-o/r", null)]
        [InlineData("", null)]
        public void Repository_names(string input, string expected) => Assert.Equal(expected, PortSources.Normalize(input));

        [Fact]
        public void Only_published_releases_with_safe_zips_from_github()
        {
            var sha = new string('a', 64);
            var list = PortSources.Parse(Json(
                Release("v4.0.4", false, false, Asset("gimzzy-4.0.4-full.zip", digest: "sha256:" + sha.ToUpperInvariant()), Asset("notes.txt")),
                Release("v4.1.0", true, false, Asset("draft.zip")),
                Release("v4.2.0-beta", false, true, Asset("beta.zip")),
                Release("v4.0.3", false, false, Asset("..\\\\evil.zip"), Asset("off-site.zip", url: "https://example.com/off-site.zip")),
                Release("v4.0.10", false, false, Asset("gimzzy-4.0.10.zip", digest: "md5:abc"))), false);

            Assert.Equal(new[] { "4.0.10", "4.0.4" }, list.Select(r => r.Version));   // numbers compared as numbers; drafts, betas and empty ones out
            var a = list[1].Packages.Single();
            Assert.Equal("gimzzy-4.0.4-full.zip", a.Name);
            Assert.Equal(sha, a.Sha256);
            Assert.Null(list[0].Packages.Single().Sha256);   // only a sha256 digest counts

            var withBeta = PortSources.Parse(Json(Release("v4.2.0-beta", false, true, Asset("beta.zip"))), true);
            Assert.Single(withBeta);
        }

        [Fact]
        public void Newer_release_and_package_choice()
        {
            var list = PortSources.Parse(Json(
                Release("v4.0.4", false, false, Asset("port-4.0.4-full.zip", 900), Asset("port-4.0.4-update.zip", 90)),
                Release("v4.0.0", false, false, Asset("port-4.0.0.zip"))), false);
            Assert.Equal("4.0.4", PortSources.Newer(list, "4.0.0").Version);
            Assert.Null(PortSources.Newer(list, "4.0.4"));
            Assert.Equal("port-4.0.4-update.zip", ReleaseAssets.Pick(list[0], "4.0.0", null, out _).Asset.Name);
            Assert.Equal("port-4.0.4-full.zip", ReleaseAssets.Pick(list[0], null, null, out _).Asset.Name);
            Assert.Equal("port-4.0.0.zip", ReleaseAssets.Pick(list[1], "3.9.0", null, out _).Asset.Name);
        }

        [Fact]
        public void Sources_saved_and_download_paths_stay_inside()
        {
            var root = Path.Combine(Path.GetTempPath(), "gz-src-" + Guid.NewGuid().ToString("N"));
            try
            {
                PortSources.Save(root, new[] { "o/r", "https://github.com/o/r", "bad", "x/y" });
                Assert.Equal(new[] { "o/r", "x/y" }, PortSources.Load(root));
                var p = PortSources.DownloadPath(root, "o/r", "port 1.0.zip");
                Assert.StartsWith(Path.Combine(root, "UserData", "downloads"), p);
                Assert.Throws<ArgumentException>(() => PortSources.DownloadPath(root, "o/r", "../x.zip"));
                Assert.Throws<ArgumentException>(() => PortSources.DownloadPath(root, "../r", "x.zip"));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void History_newest_first_and_bounded()
        {
            var root = Path.Combine(Path.GetTempPath(), "gz-hist-" + Guid.NewGuid().ToString("N"));
            try
            {
                var h = new DownloadHistory(root);
                Assert.Empty(h.List());
                for (int i = 0; i < DownloadHistory.Keep + 5; i++) h.Add(new DownloadRecord { When = DateTime.Now, Name = "p" + i, Outcome = "scaricato", Size = i });
                var list = new DownloadHistory(root).List();
                Assert.Equal(DownloadHistory.Keep, list.Count);
                Assert.Equal("p" + (DownloadHistory.Keep + 4), list[0].Name);
                h.Clear();
                Assert.Empty(h.List());
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
