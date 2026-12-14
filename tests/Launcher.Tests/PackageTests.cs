using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using GimzzyLauncher.Packaging;
using Xunit;

namespace Launcher.Tests
{
    // Synthetic packages only: a fake larp.exe ("MZ" + the attribution), no engine or game files.
    public sealed class Fixture : IDisposable
    {
        public readonly string Dir;
        public Fixture(string name = "GIMZZY Pacchetto di prova")
        {
            Dir = Path.Combine(Path.GetTempPath(), "gimzzy-tests", Guid.NewGuid().ToString("N").Substring(0, 8), name);
            Directory.CreateDirectory(Dir);
        }
        public string Root => Path.Combine(Dir, "Installazione con spazi");
        public InstallLayout Layout => new InstallLayout(Root);
        public string P(string rel) => Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));
        public string Read(string rel) => File.ReadAllText(P(rel));

        // An installed 1.2.0 portable package with the user's things in it.
        public Fixture Installed(string version = "0.1.0")
        {
            Write("bin/larp.exe", Larp("old"));
            Write("bin/version.ini", "version = " + version + "\nbuild = old\nfeatures = ps5-prompts\n");
            Write("bin/SDL3.dll", "old sdl");
            Write("bin/mfg/MFGUnlocker.dll", "user add-on");
            Write("options.ini", "; frame rate\nframe_rate = 40\naudio_gain = 1\n");
            Write("UserData/launcher.ini", "game_dir = D:\\Giochi\\Titolo\n");
            Write("UserData/Salvataggi/Principale/slot1.sav", "progressi");
            Write("UserData/data/7952987A/settings.ini", "upscaler = dlss\n");
            Write("UserData/Personalizzazione/personalizzazione.ini", "launcher_name = Mio\n");
            Write("cache/pipelines/blob.bin", "shader compilato");
            Write("Game/LEGGIMI.txt", "contenuti dell'utente");
            Write("LEGGIMI.txt", "leggimi vecchio");
            return this;
        }
        public void Write(string rel, string text) { Write(rel, Encoding.UTF8.GetBytes(text)); }
        public void Write(string rel, byte[] data) { var f = P(rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, data); }

        public static byte[] Larp(string tag, bool attribution = true)
        {
            var b = new byte[8192]; b[0] = (byte)'M'; b[1] = (byte)'Z';
            var t = Encoding.ASCII.GetBytes((attribution ? "GIMZZY build " : "other build ") + tag); Buffer.BlockCopy(t, 0, b, 100, t.Length);
            return b;
        }

        // name ending in "/" = folder; null content = folder too.
        public string Zip(string file, IEnumerable<(string name, object content)> entries, CompressionLevel level = CompressionLevel.Optimal, Action<ZipArchiveEntry> tweak = null)
        {
            var path = Path.Combine(Dir, file);
            // .NET Framework refuses to write control characters in entry names: write a same-length
            // stand-in and patch the raw bytes afterwards, as a hostile tool would have produced them.
            var patches = new List<(byte[] from, byte[] to)>();
            using (var fs = new FileStream(path, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var (raw, content) in entries)
                {
                    var name = raw;
                    if (raw.Any(char.IsControl))
                    {
                        name = new string(raw.Select(c => char.IsControl(c) ? '~' : c).ToArray());
                        patches.Add((Encoding.UTF8.GetBytes(name), Encoding.UTF8.GetBytes(raw)));
                    }
                    var e = z.CreateEntry(name, level);
                    tweak?.Invoke(e);
                    if (content == null) continue;
                    var bytes = content as byte[] ?? Encoding.UTF8.GetBytes((string)content);
                    using (var s = e.Open()) s.Write(bytes, 0, bytes.Length);
                }
            if (patches.Count > 0)
            {
                var data = File.ReadAllBytes(path);
                foreach (var (from, to) in patches)
                    for (int i = 0; i + from.Length <= data.Length; i++)
                        if (data.Skip(i).Take(from.Length).SequenceEqual(from)) Buffer.BlockCopy(to, 0, data, i, to.Length);
                File.WriteAllBytes(path, data);
            }
            return path;
        }
        public static string Hash(string file) => Sha256Text.OfFile(file);

        public Dictionary<string, string> Snapshot()
        {
            if (!Directory.Exists(Root)) return new Dictionary<string, string>();
            return Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "backups" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "updates" + Path.DirectorySeparatorChar))
                .ToDictionary(f => f.Substring(Root.Length + 1), f => Sha256Text.OfFile(f));
        }

        public void Dispose() { try { Directory.Delete(Path.GetDirectoryName(Dir), true); } catch { } }
    }

    public class HashTextTests
    {
        const string H = "3f79bb7b435b05321651daefd374cdc681dc06faa65e374e38337b88ca046dea";

        [Theory]
        [InlineData(H)]
        [InlineData("  3F79BB7B435B05321651DAEFD374CDC681DC06FAA65E374E38337B88CA046DEA \r\n")]
        [InlineData("SHA256: " + H)]
        [InlineData("sha256=" + H)]
        [InlineData(H + "  GIMZZY LARP 3.0.0.zip")]
        [InlineData("3f79bb7b435b0532 1651daefd374cdc6\n81dc06faa65e374e 38337b88ca046dea")]
        [InlineData("Algorithm       Hash                                                                   Path\n---------       ----                                                                   ----\nSHA256          3F79BB7B435B05321651DAEFD374CDC681DC06FAA65E374E38337B88CA046DEA       C:\\Users\\x\\Downloads\\pkg.zip")]
        public void Accepts_hashes_as_people_paste_them(string text)
        {
            Assert.Equal(H, Sha256Text.Normalize(text));
        }

        [Theory]
        [InlineData("", "Inserisci")]
        [InlineData("d41d8cd98f00b204e9800998ecf8427e", "MD5")]
        [InlineData("da39a3ee5e6b4b0d3255bfef95601890afd80709", "SHA-1")]
        [InlineData("ciao", "64 caratteri")]
        [InlineData(H + " " + "0000000000000000000000000000000000000000000000000000000000000000", "2 hash")]
        public void Explains_what_is_wrong_with_a_hash(string text, string expected)
        {
            var e = Assert.Throws<PackageException>(() => Sha256Text.Normalize(text));
            Assert.Equal(ProblemKind.Integrity, e.Kind);
            Assert.Contains(expected, e.Message);
        }

        [Fact]
        public void Compares_without_regard_to_case() { Assert.True(Sha256Text.Same(H, H.ToUpperInvariant())); Assert.False(Sha256Text.Same(H, H.Replace('f', 'e'))); }
    }

    public class SemverTests
    {
        [Theory]
        [InlineData("3.0.0", "2.9.9", 1)] [InlineData("3.0", "3.0.0", 0)] [InlineData("3.0.10", "3.0.9", 1)]
        [InlineData("1.3.0-beta.1", "1.3.0", -1)] [InlineData("v1.3.0", "1.3.0", 0)] [InlineData("0.1.0", "3", -1)]
        public void Compares_versions_as_numbers(string a, string b, int sign) { Assert.Equal(sign, Math.Sign(Semver.Compare(a, b))); }
    }

    public class ImportTests
    {
        [Fact]
        public void ExtractAll_unpacks_fix_and_source_archives_and_refuses_traversal()
        {
            using (var fx = new Fixture())
            {
                var good = fx.Zip("fix.zip", new (string, object)[] { ("pkg/", null), ("pkg/mio.gfix", "[fix]"), ("pkg/files/a.rs", "fn a() {}"), ("pkg/vuota/", null) });
                var dest = Path.Combine(fx.Dir, "out");
                SafeZip.ExtractAll(good, dest);
                Assert.Equal("fn a() {}", File.ReadAllText(Path.Combine(dest, "pkg", "files", "a.rs")));
                Assert.True(Directory.Exists(Path.Combine(dest, "pkg", "vuota")));

                var evil = fx.Zip("evil.zip", new (string, object)[] { ("pkg/mio.gfix", "[fix]"), ("pkg/../../evil.cmd", "x") });
                var e = Assert.Throws<PackageException>(() => SafeZip.ExtractAll(evil, Path.Combine(fx.Dir, "out2")));
                Assert.Equal(ProblemKind.Security, e.Kind);
                Assert.False(File.Exists(Path.Combine(fx.Dir, "evil.cmd")));
                Assert.False(Directory.Exists(Path.Combine(fx.Dir, "out2")));
            }
        }

        internal static (string, object)[] Package300(string container = "gizmmy-3.0.0/")
        {
            // The shape of the GIMZZY LARP packages: a container folder, the program in bin\, the scripts and texts beside it,
            // and a stray empty folder at the top of the archive.
            return new (string, object)[]
            {
                ("d/", null),
                (container, null),
                (container + "bin/", null),
                (container + "bin/larp.exe", Fixture.Larp("3.0.0")),
                (container + "bin/SDL3.dll", "new sdl"),
                (container + "bin/launch.ps1", "# launch"),
                (container + "bin/shader-replace/", null),
                (container + "change-cache.cmd", "@echo off\r\npowershell -File \"%~dp0bin\\launch.ps1\" -ChooseCache\r\n"),
                (container + "play.cmd", "@echo off"),
                (container + "options.ini", "; frame rate\nframe_rate = 60\n; new in 3.0\nhud_scale = 1.0\n"),
                (container + "CHANGES.txt", "GIMZZY 3.0.0\n- Novità uno\n- Novità due\n"),
                (container + "LEGGIMI.txt", "leggimi nuovo"),
            };
        }

        [Fact]
        public void Installs_the_original_3_0_0_layout_as_downloaded()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", Package300());
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);

                Assert.Equal("3.0.0", r.Version);
                Assert.Equal("0.1.0", r.PreviousVersion);
                Assert.Contains("GIMZZY build 3.0.0", Encoding.ASCII.GetString(File.ReadAllBytes(fx.P("bin/larp.exe"))));
                Assert.True(File.Exists(fx.P("change-cache.cmd")), "root files of the package are installed beside bin");
                Assert.True(File.Exists(fx.P("bin/launch.ps1")));
                Assert.True(Directory.Exists(fx.P("bin/shader-replace")), "empty folders are kept");
                Assert.False(Directory.Exists(fx.P("d")), "an empty folder outside the package's own folder is not installed");
                Assert.False(File.Exists(fx.P("bin/old-only")));
                Assert.Equal("leggimi nuovo", fx.Read("LEGGIMI.txt"));
                // The user's things.
                Assert.Equal("user add-on", fx.Read("bin/mfg/MFGUnlocker.dll"));
                Assert.Equal("progressi", fx.Read("UserData/Salvataggi/Principale/slot1.sav"));
                Assert.Equal("upscaler = dlss\n", fx.Read("UserData/data/7952987A/settings.ini"));
                Assert.Equal("shader compilato", fx.Read("cache/pipelines/blob.bin"));
                Assert.Equal("game_dir = D:\\Giochi\\Titolo\n", fx.Read("UserData/launcher.ini"));
                Assert.Equal("launcher_name = Mio\n", fx.Read("UserData/Personalizzazione/personalizzazione.ini"));
                var opt = fx.Read("options.ini");
                Assert.Contains("frame_rate = 40", opt);
                Assert.DoesNotContain("frame_rate = 60", opt);
                Assert.Contains("hud_scale = 1.0", opt);
                Assert.Equal(new[] { "hud_scale" }, r.AddedOptions);
                Assert.StartsWith("; frame rate\nframe_rate = 40\naudio_gain = 1\n", opt);   // the user's file unchanged, byte for byte, then the new keys
                Assert.DoesNotContain("\r", opt);
                // What the launcher reads afterwards.
                Assert.Equal("3.0.0", PackageInstaller.InstalledVersion(fx.Layout));
                Assert.True(File.Exists(fx.P("bin/manifest.sha256")));
                // The backup holds the previous engine and what was overwritten.
                Assert.Contains("GIMZZY build old", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(r.BackupDir, "bin", "larp.exe"))));
                Assert.Equal("leggimi vecchio", File.ReadAllText(Path.Combine(r.BackupDir, "root", "LEGGIMI.txt")));
                Assert.False(Directory.EnumerateDirectories(fx.Layout.Updates).Any(), "no staging left behind");
            }
        }

        [Theory]
        [InlineData("Gimzzy-Larp1/")]
        [InlineData("Download/GIMZZY LARP finale/")]
        [InlineData("")]
        public void Finds_the_package_inside_any_container(string container)
        {
            using (var fx = new Fixture().Installed())
            {
                var entries = Package300(container).Where(e => e.Item1 != "").ToList();
                entries.Add((container + "bin/version.ini", "version = 3.0.1\nfeatures = a, b\n"));
                var zip = fx.Zip("pacchetto.zip", entries);
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);
                Assert.Equal("3.0.1", r.Version);
                Assert.True(File.Exists(fx.P("change-cache.cmd")));
                Assert.Equal(container == "" ? true : false, Directory.Exists(fx.P("d")));
            }
        }

        [Fact]
        public void Reads_the_version_from_the_package_before_its_names()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("GIMZZY 2.9.zip", new (string, object)[] { ("gizmmy-3.0.0/bin/larp.exe", Fixture.Larp("x")), ("gizmmy-3.0.0/bin/version.ini", "version = 3.0.2\n") });
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    var plan = PackageInstaller.Prepare(zip, z);
                    Assert.Equal("3.0.2", plan.Version);
                    Assert.Equal("bin\\version.ini", plan.VersionSource);
                    Assert.Contains(plan.Warnings, w => w.Contains("3.0.0") && w.Contains("2.9"));
                }
            }
        }

        [Fact]
        public void Keeps_a_four_part_version_declared_by_the_package()
        {
            // the launcher's own update self-test builds 0.1.0.1 from an engine that reports 0.1.0
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("update.zip", new (string, object)[] { ("bin/larp.exe", Fixture.Larp("x")), ("bin/version.ini", "version = 0.1.0.1\n") });
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    var plan = PackageInstaller.Prepare(zip, z);
                    Assert.Equal("0.1.0.1", plan.Version);
                    Assert.Equal("bin\\version.ini", plan.VersionSource);
                }
            }
        }

        [Fact]
        public void Shows_the_package_notes()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("p.zip", Package300());
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    var plan = PackageInstaller.Prepare(zip, z);
                    Assert.Equal("CHANGES.txt", plan.NotesSource);
                    Assert.Contains("- Novità due", plan.Notes);
                    Assert.Equal("gizmmy-3.0.0", plan.Container);
                    Assert.Contains(plan.Ignored, i => i.path == "d" || i.path.StartsWith("d/")) ;
                }
            }
        }

        [Fact]
        public void Accepts_the_launchers_own_bin_only_format_and_bin_contents_alone()
        {
            using (var fx = new Fixture().Installed())
            {
                var a = fx.Zip("a.zip", new (string, object)[] { ("bin/larp.exe", Fixture.Larp("a")), ("bin/version.ini", "version = 0.2.0\n") });
                Assert.Equal("0.2.0", PackageInstaller.Install(a, Fixture.Hash(a), fx.Layout, () => false).Version);
                var b = fx.Zip("motore 0.3.0.zip", new (string, object)[] { ("larp.exe", Fixture.Larp("b")), ("SDL3.dll", "x"), ("dlss/", null) });
                var r = PackageInstaller.Install(b, Fixture.Hash(b), fx.Layout, () => false);
                Assert.Equal("0.3.0", r.Version);
                Assert.True(File.Exists(fx.P("bin/SDL3.dll")) && Directory.Exists(fx.P("bin/dlss")));
            }
        }

        [Fact]
        public void Installs_into_a_fresh_folder()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", Package300());
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);
                Assert.Equal("0.0.0", r.PreviousVersion);
                Assert.True(File.Exists(fx.P("bin/larp.exe")) && File.Exists(fx.P("options.ini")));
                Assert.Contains("frame_rate = 60", fx.Read("options.ini"));
            }
        }

        [Fact]
        public void Wrong_hash_changes_nothing_and_says_it_is_an_integrity_problem()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", Package300());
                var before = fx.Snapshot();
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, new string('a', 64), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Integrity, e.Kind);
                Assert.Contains("diverso dall'originale", e.Message);
                Assert.Equal(before, fx.Snapshot());
            }
        }

        [Fact]
        public void A_repacked_archive_does_not_pass_as_the_original()
        {
            using (var fx = new Fixture().Installed())
            {
                var original = fx.Zip("orig.zip", Package300());
                var hash = Fixture.Hash(original);
                var repacked = fx.Zip("repacked.zip", Package300().Where(x => x.Item1 != "d/"));
                Assert.Equal(ProblemKind.Integrity, Assert.Throws<PackageException>(() => PackageInstaller.Install(repacked, hash, fx.Layout, () => false)).Kind);
            }
        }

        [Fact]
        public void Damaged_data_inside_the_archive_is_caught_by_the_crc()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("p.zip", new (string, object)[] { ("p/bin/larp.exe", Fixture.Larp("x")), ("p/bin/data.bin", new string('Q', 5000)) }, CompressionLevel.NoCompression);
                var bytes = File.ReadAllBytes(zip);
                int at = Encoding.ASCII.GetString(bytes).IndexOf(new string('Q', 100), StringComparison.Ordinal);
                bytes[at + 50] = (byte)'R';
                File.WriteAllBytes(zip, bytes);
                var before = fx.Snapshot();
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Integrity, e.Kind);
                Assert.Contains("CRC", e.Message);
                Assert.Equal(before, fx.Snapshot());
            }
        }

        [Fact]
        public void A_truncated_download_is_an_integrity_problem()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("p.zip", Package300());
                var bytes = File.ReadAllBytes(zip); File.WriteAllBytes(zip, bytes.Take(bytes.Length / 2).ToArray());
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Integrity, e.Kind);
            }
        }

        public static IEnumerable<object[]> Malicious()
        {
            var larp = Fixture.Larp("x");
            yield return new object[] { "traversal", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/../../evil.cmd", "x") } };
            yield return new object[] { "traversal in bin", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/bin/../../../evil.dll", "x") } };
            yield return new object[] { "backslash traversal", new (string, object)[] { ("p/bin/larp.exe", larp), ("p\\..\\..\\evil.dll", "x") } };
            yield return new object[] { "absolute", new (string, object)[] { ("p/bin/larp.exe", larp), ("/etc/evil", "x") } };
            yield return new object[] { "drive", new (string, object)[] { ("p/bin/larp.exe", larp), ("C:/Windows/evil.dll", "x") } };
            yield return new object[] { "unc", new (string, object)[] { ("p/bin/larp.exe", larp), ("\\\\server\\share\\x", "x") } };
            yield return new object[] { "alternate stream", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/bin/larp.exe:hidden", "x") } };
            yield return new object[] { "reserved name", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/CON.txt", "x") } };
            yield return new object[] { "trailing dot", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/bin/x.dll.", "x") } };
            yield return new object[] { "duplicate", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/bin/SDL3.dll", "a"), ("p/bin/sdl3.DLL", "b") } };
            yield return new object[] { "file and folder", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/x", "a"), ("p/x/y", "b") } };
            yield return new object[] { "control char", new (string, object)[] { ("p/bin/larp.exe", larp), ("p/a\u0001b", "x") } };
        }

        [Theory]
        [MemberData(nameof(Malicious))]
        public void Rejects_malicious_archives_before_writing_anything(string what, (string, object)[] entries)
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip(what + ".zip", entries);
                var before = fx.Snapshot();
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Security, e.Kind);
                Assert.Equal(before, fx.Snapshot());
                Assert.False(File.Exists(Path.Combine(fx.Dir, "..", "evil.cmd")));
            }
        }

        [Fact]
        public void Rejects_symbolic_links()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("link.zip", new (string, object)[] { ("p/bin/larp.exe", Fixture.Larp("x")), ("p/bin/link", "/etc/passwd") },
                    tweak: e => { if (e.FullName.EndsWith("link")) e.ExternalAttributes = unchecked((int)(0xA1FFu << 16)); });
                Assert.Equal(ProblemKind.Security, Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false)).Kind);
            }
        }

        [Fact]
        public void Rejects_game_files()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("g.zip", new (string, object)[] { ("p/bin/larp.exe", Fixture.Larp("x")), ("p/Game/x64a.rpf", "x") });
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Security, e.Kind);
                Assert.Contains("file di gioco", e.Message);
            }
        }

        [Theory]
        [InlineData("nothing")]
        [InlineData("two engines")]
        [InlineData("not an exe")]
        public void Structure_problems_are_reported_as_such(string what)
        {
            using (var fx = new Fixture().Installed())
            {
                var entries = what == "nothing" ? new (string, object)[] { ("p/readme.txt", "x") }
                    : what == "two engines" ? new (string, object)[] { ("a/bin/larp.exe", Fixture.Larp("a")), ("b/bin/larp.exe", Fixture.Larp("b")) }
                    : new (string, object)[] { ("p/bin/larp.exe", new string('x', 4000)) };
                var zip = fx.Zip("s.zip", entries);
                Assert.Equal(ProblemKind.Structure, Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false)).Kind);
            }
        }

        [Fact]
        public void Never_writes_user_data_launcher_files_or_settings_from_a_package()
        {
            using (var fx = new Fixture().Installed())
            {
                fx.Write("game-dir.txt", "D:\\mio");
                var zip = fx.Zip("p.zip", new (string, object)[]
                {
                    ("p/bin/larp.exe", Fixture.Larp("x")),
                    ("p/UserData/launcher.ini", "game_dir = C:\\altro"),
                    ("p/cache/pipelines/blob.bin", "altro"),
                    ("p/GIMZZY Launcher.exe", "MZ altro launcher"),
                    ("p/game-dir.txt", "C:\\altro"),
                    ("p/settings.json", "{}"),
                });
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);
                Assert.Equal("game_dir = D:\\Giochi\\Titolo\n", fx.Read("UserData/launcher.ini"));
                Assert.Equal("shader compilato", fx.Read("cache/pipelines/blob.bin"));
                Assert.False(File.Exists(fx.P("GIMZZY Launcher.exe")));
                Assert.Equal("D:\\mio", fx.Read("game-dir.txt"));
                Assert.Contains("game-dir.txt", r.KeptUserFiles);
                Assert.True(File.Exists(fx.P("settings.json")), "a settings file the user did not have is installed");
            }
        }

        [Fact]
        public void Does_not_install_while_the_game_runs()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("p.zip", Package300());
                var before = fx.Snapshot();
                Assert.Equal(ProblemKind.Busy, Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => true)).Kind);
                Assert.Equal(before, fx.Snapshot());
            }
        }

        [Fact]
        public void A_failure_during_the_swap_puts_the_previous_version_back()
        {
            using (var fx = new Fixture().Installed())
            {
                Directory.CreateDirectory(fx.P("play.cmd"));   // the package's play.cmd cannot be written over a folder
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", Package300());
                var before = fx.Snapshot();
                var e = Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false));
                Assert.Equal(ProblemKind.Install, e.Kind);
                Assert.Contains("versione precedente è stata ripristinata", e.Message);
                Assert.Equal(before, fx.Snapshot());
                Assert.False(File.Exists(fx.P("change-cache.cmd")));
                Assert.Equal("0.1.0", PackageInstaller.InstalledVersion(fx.Layout));
            }
        }

        [Fact]
        public void Restores_a_backup_and_removes_what_the_update_added()
        {
            using (var fx = new Fixture().Installed())
            {
                var before = fx.Snapshot();
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", Package300());
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);
                PackageInstaller.Restore(r.BackupDir, fx.Layout);
                Assert.Equal("0.1.0", PackageInstaller.InstalledVersion(fx.Layout));
                Assert.False(File.Exists(fx.P("change-cache.cmd")));
                Assert.Equal(before, fx.Snapshot());
            }
        }

        [Fact]
        public void One_install_at_a_time()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("p.zip", Package300());
                var held = new ManualResetEventSlim(); var release = new ManualResetEventSlim();
                var t = new Thread(() => { using (InstallLock.Take(fx.Root)) { held.Set(); release.Wait(); } });
                t.Start(); held.Wait();
                try { Assert.Equal(ProblemKind.Busy, Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false)).Kind); }
                finally { release.Set(); t.Join(); }
                PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false);
            }
        }
        static PackagePlan PlanOf(Fixture fx, string zip)
        {
            using (var z = PackageInstaller.OpenZip(zip)) return PackageInstaller.Prepare(zip, z, Fixture.Hash(zip));
        }

        // version.ini as packages write it: key in any case, quoted value, beside bin\ as well as in it,
        // and a one-number version.
        [Theory]
        [InlineData("Version = \"2.3.4\"\n", "2.3.4")]
        [InlineData("VERSION='5'\n", "5")]
        [InlineData("version=5\n", "5")]
        [InlineData("  Version = v1.2.3.4 ; commento\n", "1.2.3.4")]
        public void Reads_version_ini_variants(string ini, string expected)
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("pacchetto.zip", new (string, object)[] { ("bin/larp.exe", Fixture.Larp("x")), ("bin/version.ini", ini) });
                var plan = PlanOf(fx, zip);
                Assert.Equal(expected, plan.Version);
                Assert.Equal("bin\\version.ini", plan.VersionSource);
            }
        }

        [Fact]
        public void Reads_a_version_ini_beside_bin()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("pacchetto.zip", new (string, object)[]
                {
                    ("Port/bin/larp.exe", Fixture.Larp("x")), ("Port/version.ini", "Version = 1.9.0\nname = Port\n"),
                });
                var plan = PlanOf(fx, zip);
                Assert.Equal("1.9.0", plan.Version);
                Assert.Equal("version.ini", plan.VersionSource);
                Assert.Equal("Port", plan.DeclaredName);
            }
        }

        // The version in a file or folder name: one number with its "v", four parts never truncated,
        // platform and card suffixes dropped, a random tag after the version dropped.
        [Theory]
        [InlineData("GIMZZY V5.zip", "5")]
        [InlineData("Port-5.zip", "5")]
        [InlineData("Port-1.2.3.4.zip", "1.2.3.4")]
        [InlineData("Port-2.0.0-nvidia.zip", "2.0.0")]
        [InlineData("Port-2.0.0-hotfix.zip", "2.0.0")]
        [InlineData("Port-2.0.0-amd-gpu.zip", "2.0.0")]
        [InlineData("Port-2.0.0-intel-arc.zip", "2.0.0")]
        [InlineData("Port-4.0.4-UPDATE.zip", "4.0.4")]
        [InlineData("Port-1.2.0-win64-full.zip", "1.2.0")]
        [InlineData("Port-1.2.0-beta.1-nvidia.zip", "1.2.0-beta.1")]
        [InlineData("import-Port-1.2-abcd1234.zip", "1.2")]
        [InlineData("Port-1.2.0-DLSS-3.5.zip", "1.2.0")]
        public void Reads_the_version_from_the_file_name(string file, string expected)
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip(file, new (string, object)[] { ("bin/larp.exe", Fixture.Larp("x")) });
                var plan = PlanOf(fx, zip);
                Assert.Equal(expected, plan.Version);
                Assert.Equal("nome del file", plan.VersionSource);
            }
        }

        [Fact]
        public void Reads_a_one_number_version_from_the_folder_name()
        {
            using (var fx = new Fixture())
            {
                var zip = fx.Zip("pacchetto.zip", new (string, object)[] { ("v5/bin/larp.exe", Fixture.Larp("x")) });
                var plan = PlanOf(fx, zip);
                Assert.Equal("5", plan.Version);
                Assert.Contains("cartella", plan.VersionSource);
            }
        }

        // "sconosciuta" in version.ini declares nothing: the program's own version, then the version.ini
        // beside bin\, are read instead. The key is read in any case, quoted or not.
        [Fact]
        public void An_unknown_declared_version_does_not_win_over_a_found_one()
        {
            using (var fx = new Fixture())
            {
                fx.Write("bin/larp.exe", Fixture.Larp("GIMZZY v3.2.1"));
                fx.Write("bin/version.ini", "Version = \"sconosciuta\"\n");
                Assert.Equal("3.2.1", PackageInstaller.InstalledVersion(fx.Layout));
                fx.Write("version.ini", "VERSION=2.0\n");
                Assert.Equal("2.0", PackageInstaller.InstalledVersion(fx.Layout));
                fx.Write("bin/version.ini", "VERSION = '4.0'\n");
                Assert.Equal("4.0", PackageInstaller.InstalledVersion(fx.Layout));
            }
        }

        // An update stamps the version it brings into the version.ini that stays: the key is added when
        // missing and rewritten in any case.
        [Fact]
        public void An_update_stamps_its_version_into_version_ini()
        {
            using (var fx = new Fixture().Installed("1.0.0"))
            {
                fx.Write("bin/version.ini", "name = Port\n");
                var zip = fx.Zip("update-1.1.0.zip", new (string, object)[] { ("bin/dati.txt", "nuovo") });
                var r = PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false, updateOf: "larp.exe");
                Assert.Equal("1.1.0", r.Version);
                Assert.Contains("name = Port", fx.Read("bin/version.ini"));
                Assert.Contains("version = 1.1.0", fx.Read("bin/version.ini"));
                Assert.Equal("1.1.0", PackageInstaller.InstalledVersion(fx.Layout));
            }
            using (var fx = new Fixture().Installed("1.0.0"))
            {
                fx.Write("bin/version.ini", "VERSION = 1.0.0\n");
                var zip = fx.Zip("update-1.2.0.zip", new (string, object)[] { ("bin/dati.txt", "nuovo") });
                PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false, updateOf: "larp.exe");
                Assert.Contains("1.2.0", fx.Read("bin/version.ini"));
                Assert.Equal("1.2.0", PackageInstaller.InstalledVersion(fx.Layout));
            }
        }

        // The version in the engine program's Windows resources: real values are kept, empty and all-zero
        // ones declare nothing, and a file without resources (or no file at all) degrades to null on any OS.
        [Theory]
        [InlineData("3.4.5.6", "3.4.5.6")]
        [InlineData("v2.1", "2.1")]
        [InlineData("1.0.0.0", "1.0.0.0")]
        [InlineData("0.0.0.0", null)]
        [InlineData("0.0.0", null)]
        [InlineData("0", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        [InlineData("sconosciuta", null)]
        public void Pe_resource_versions_are_read_without_inventing_any(string raw, string expected)
        {
            Assert.Equal(expected, PackageInspector.NormalizePeVersion(raw));
        }

        [Fact]
        public void A_program_without_version_resources_declares_no_pe_version()
        {
            using (var fx = new Fixture())
            {
                fx.Write("bin/larp.exe", Fixture.Larp("x"));
                Assert.Null(PackageInspector.PeVersion(fx.P("bin/larp.exe")));
                Assert.Null(PackageInspector.PeVersion(fx.P("bin/non-esiste.exe")));
                Assert.Null(PackageInspector.PeVersion(null));
                // and with no other source the installed version stays the honest fallback, never a guess
                Assert.Equal("0.0.0", PackageInstaller.InstalledVersion(fx.Layout));
            }
        }

    }
}
