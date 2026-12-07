using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GimzzyLauncher.Packaging;
using Xunit;

namespace Launcher.Tests
{
    // distribution/ becomes the full package: it must be complete, consistent and free of anything personal.
    public class DistributionTests
    {
        static string Dist
        {
            get
            {
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
                Assert.NotNull(dir);
                return Path.Combine(dir.FullName, "distribution");
            }
        }

        [Fact]
        public void Engine_manifest_lists_every_file_with_its_hash()
        {
            var bin = Path.Combine(Dist, "bin");
            var lines = File.ReadAllLines(Path.Combine(bin, "manifest.sha256")).Where(l => l.Length > 66).ToList();
            var files = Directory.GetFiles(bin, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("manifest.sha256")).ToList();
            Assert.Equal(files.Count, lines.Count);
            foreach (var l in lines)
            {
                var f = Path.Combine(bin, l.Substring(66).Replace('\\', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(f), l.Substring(66));
                Assert.Equal(l.Substring(0, 64), Sha256Text.OfFile(f));
            }
        }

        [Fact]
        public void Engine_is_the_distributable_build()
        {
            var larp = File.ReadAllBytes(Path.Combine(Dist, "bin", "larp.exe"));
            Assert.Equal((byte)'M', larp[0]); Assert.Equal((byte)'Z', larp[1]);
            Assert.Contains("GIMZZY build", Encoding.ASCII.GetString(larp));
            var ini = File.ReadAllText(Path.Combine(Dist, "bin", "version.ini"));
            Assert.Matches(@"(?m)^version\s*=\s*\d+\.\d+\.\d+", ini);
            foreach (var f in new[] { "ps5-prompts", "dualsense-touchpad", "mouse-capture", "f2-mouse-release", "intro-option", "gimzzy-attribution" })
                Assert.Contains(f, ini);
            Assert.True(File.Exists(Path.Combine(Dist, "source", "gimzzy-larp-src.zip")), "il sorgente GPL del motore va distribuito con il programma");
            Assert.True(Directory.GetFiles(Path.Combine(Dist, "bin", "streamline"), "*license*.txt").Length >= 2, "licenze NVIDIA accanto alle DLL");
        }

        [Fact]
        public void Nothing_personal_or_from_the_game()
        {
            var all = Directory.GetFiles(Dist, "*", SearchOption.AllDirectories).Select(f => f.Substring(Dist.Length + 1).Replace('\\', '/')).ToList();
            Assert.DoesNotContain(all, f => Regex.IsMatch(f, @"(^|/)(UserData|cache|Salvataggi|saves)(/|$)", RegexOptions.IgnoreCase));
            Assert.DoesNotContain(all, f => Regex.IsMatch(f, @"\.(sav|pem|key|pfx|p12|rpf|xvd|xvc|msixvc|ttpf)$", RegexOptions.IgnoreCase));
            Assert.Equal(new[] { "Game/LEGGIMI.txt" }, all.Where(f => f.StartsWith("Game/")).ToArray());
            foreach (var f in all.Where(f => Regex.IsMatch(f, @"\.(txt|ini|md|ps1|cmd)$", RegexOptions.IgnoreCase)))
                Assert.DoesNotContain("PRIVATE KEY", File.ReadAllText(Path.Combine(Dist, f)));
            var opts = File.ReadAllText(Path.Combine(Dist, "options.ini"));
            Assert.DoesNotMatch(@"(?m)^\s*(game_dir|cache_dir)\s*=", opts);
        }
    }
}
