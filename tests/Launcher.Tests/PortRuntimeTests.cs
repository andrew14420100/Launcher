using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Runtime descriptions: what a profile or a manifest may ask, what is refused, and what needs the user's consent.
    public class PortRuntimeTests
    {
        static RuntimeContext Ctx(string root) => new RuntimeContext
        {
            PortDir = Path.Combine(root, "ports", "vodka"), BinDir = Path.Combine(root, "ports", "vodka", "bin"),
            GameExe = Path.Combine(root, "Game", "game.exe"), GameDir = Path.Combine(root, "Game"),
            DataDir = Path.Combine(root, "UserData", "ports", "vodka", "data"), CacheDir = Path.Combine(root, "cache", "ports", "vodka"),
            SavesDir = Path.Combine(root, "UserData", "ports", "vodka", "data"),
        };

        [Theory]
        [InlineData(@"{ ""exe"": ""..\\evil.exe"" }", "exe")]
        [InlineData(@"{ ""exe"": ""C:\\Windows\\System32\\cmd.exe"" }", "exe")]
        [InlineData(@"{ ""exe"": ""bin/run.bat"" }", "exe")]
        [InlineData(@"{ ""env"": [""PATH=C:\\x""] }", "PATH")]
        [InlineData(@"{ ""env"": [""LARP_DATA_DIR=x""] }", "LARP_DATA_DIR")]
        [InlineData(@"{ ""env"": [""bad name=x""] }", "env")]
        [InlineData(@"{ ""args"": [""{home}""] }", "{home}")]
        [InlineData(@"{ ""prepare"": [ { ""op"": ""exec"", ""path"": ""x"" } ] }", "exec")]
        [InlineData(@"{ ""prepare"": [ { ""op"": ""ini_set"", ""path"": ""run.ps1"", ""key"": ""a"", ""value"": ""b"" } ] }", "ini_set")]
        [InlineData(@"{ ""verify"": [ { ""op"": ""shell"", ""args"": [""rm""] } ] }", "shell")]
        [InlineData(@"{ ""config"": [""../../launcher.ini""] }", "config")]
        [InlineData(@"{ ""allowed"": [""relativo""] }", "allowed")]
        public void Unsafe_descriptions_are_refused_by_the_manifest(string runtime, string word)
        {
            var ex = Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""name"": ""X"", ""runtime"": " + runtime + " }", "port.json"));
            Assert.Equal(ProblemKind.Security, ex.Kind);
            Assert.Contains(word, ex.Message);
        }

        [Fact]
        public void A_profile_with_an_unsafe_runtime_is_reported_and_left_out()
        {
            var f = new Fixture();
            Directory.CreateDirectory(PortCatalog.UserDir(f.Root));
            File.WriteAllText(Path.Combine(PortCatalog.UserDir(f.Root), "cattivo.json"), @"{ ""id"": ""cattivo"", ""engines"": [""x.exe""], ""files"": [""a.dll""], ""runtime"": { ""prepare"": [ { ""op"": ""download"", ""path"": ""x"" } ] } }");
            var c = PortCatalog.Load(f.Root);
            Assert.DoesNotContain(c.Profiles, p => p.Id == "cattivo");
            Assert.Contains(c.Problems, p => p.Contains("download"));
        }

        [Fact]
        public void Paths_stay_inside_the_allowed_places()
        {
            var root = Path.Combine(Path.GetTempPath(), "gz-rt");
            var c = Ctx(root);
            Assert.Equal(Path.Combine(c.PortDir, "bin", "vodka.exe"), RuntimePolicy.Resolve("bin/vodka.exe", c));
            Assert.Equal(Path.Combine(c.DataDir, "saves"), RuntimePolicy.Resolve("{data_dir}/saves", c));
            Assert.Throws<UnauthorizedAccessException>(() => RuntimePolicy.Resolve("../../launcher.ini", c));
            Assert.Throws<UnauthorizedAccessException>(() => RuntimePolicy.Resolve("{port_dir}/../other/x", c));
            Assert.Throws<UnauthorizedAccessException>(() => RuntimePolicy.Resolve(Path.Combine(Path.GetTempPath(), "fuori"), c));
            c.Authorized.Add(Path.Combine(Path.GetTempPath(), "fuori"));
            Assert.Equal(Path.Combine(Path.GetTempPath(), "fuori", "a"), RuntimePolicy.Resolve(Path.Combine(Path.GetTempPath(), "fuori", "a"), c));
        }

        [Fact]
        public void The_launch_is_built_from_the_description()
        {
            var root = Path.Combine(Path.GetTempPath(), "gz-rt");
            var c = Ctx(root);
            var s = new RuntimeSpec { Exe = "bin/vodka.exe", WorkDir = "{bin_dir}", Args = new List<string> { "--game", "{game_exe}", "--saves", "{saves_dir}" }, Env = new List<string> { "VODKA_HOME={port_dir}", "PATH=x" } };
            var l = RuntimePolicy.BuildLaunch(s, c, null);
            Assert.Equal(Path.Combine(c.BinDir, "vodka.exe"), l.Exe);
            Assert.Equal(c.BinDir, l.WorkDir);
            Assert.Equal(new[] { "--game", c.GameExe, "--saves", c.SavesDir }, l.Args);
            Assert.Equal(c.PortDir, l.Env["VODKA_HOME"]);
            Assert.False(l.Env.ContainsKey("PATH"));
            // without exe and args: the port's engine with the game's program
            var d = RuntimePolicy.BuildLaunch(new RuntimeSpec(), c, Path.Combine(c.BinDir, "larp.exe"));
            Assert.Equal(new[] { c.GameExe }, d.Args);
            Assert.Throws<UnauthorizedAccessException>(() => RuntimePolicy.BuildLaunch(new RuntimeSpec(), c, Path.Combine(root, "altro.exe")));
        }

        [Fact]
        public void Preparation_steps_do_only_what_they_say()
        {
            var f = new Fixture();
            var c = Ctx(f.Root);
            Directory.CreateDirectory(c.BinDir);
            File.WriteAllText(Path.Combine(c.BinDir, "default.ini"), "[video]\nfps = 60\n");
            var s = new RuntimeSpec
            {
                Prepare = new List<RuntimeStep>
                {
                    new RuntimeStep { Op = "mkdir", Path = "{data_dir}/saves" },
                    new RuntimeStep { Op = "copy_if_missing", From = "bin/default.ini", Path = "vodka.ini" },
                    new RuntimeStep { Op = "ini_set", Path = "vodka.ini", Section = "video", Key = "fps", Value = "120" },
                    new RuntimeStep { Op = "ini_set", Path = "vodka.ini", Section = "audio", Key = "volume", Value = "80" },
                    new RuntimeStep { Op = "mkdir", Path = "../../fuori" },
                },
            };
            var r = RuntimePolicy.RunPrepare(s, c);
            Assert.True(r.Take(4).All(x => x.Ok), string.Join("\n", r));
            Assert.False(r[4].Ok);
            Assert.False(Directory.Exists(Path.Combine(f.Root, "fuori")));
            Assert.True(Directory.Exists(Path.Combine(c.DataDir, "saves")));
            var ini = File.ReadAllText(Path.Combine(c.PortDir, "vodka.ini"));
            Assert.Contains("fps = 120", ini); Assert.Contains("[audio]", ini); Assert.Contains("volume = 80", ini);
            Assert.DoesNotContain("fps = 60", ini);
            // the user's own file is never replaced by copy_if_missing
            File.WriteAllText(Path.Combine(c.PortDir, "vodka.ini"), "mio");
            RuntimePolicy.RunPrepare(new RuntimeSpec { Prepare = s.Prepare.Take(2).ToList() }, c);
            Assert.Equal("mio", File.ReadAllText(Path.Combine(c.PortDir, "vodka.ini")));
        }

        [Fact]
        public void The_trial_start_runs_only_with_consent()
        {
            var f = new Fixture();
            var c = Ctx(f.Root);
            Directory.CreateDirectory(c.BinDir); File.WriteAllText(Path.Combine(c.BinDir, "a.dll"), "x");
            var s = new RuntimeSpec { Verify = new List<RuntimeStep>
            {
                new RuntimeStep { Op = "file_exists", Path = "bin/a.dll" },
                new RuntimeStep { Op = "sha256", Path = "bin/a.dll", Sha256 = Sha256Text.OfFile(Path.Combine(c.BinDir, "a.dll")) },
                new RuntimeStep { Op = "run", Args = new List<string> { "--version" }, Expect = "vodka", TimeoutS = 5 },
            } };
            int runs = 0;
            Func<string, List<string>, string, int, (int, string)> fake = (exe, args, wd, t) => { runs++; return (0, "Vodka runtime 2.1"); };
            var no = RuntimePolicy.RunVerify(s, c, Path.Combine(c.BinDir, "v.exe"), false, fake);
            Assert.True(no[0].Ok); Assert.True(no[1].Ok, no[1].ToString());
            Assert.False(no[2].Ok); Assert.Equal(0, runs);
            var yes = RuntimePolicy.RunVerify(s, c, Path.Combine(c.BinDir, "v.exe"), true, fake);
            Assert.True(yes.All(x => x.Ok)); Assert.Equal(1, runs);
            Assert.Single(RuntimePolicy.ConsentItems(s));
        }

        [Fact]
        public void A_manifest_runtime_is_installed_isolated_and_asks_consent_again_when_it_changes()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            string manifest(string arg) => @"{ ""name"": ""Vodka"", ""version"": ""2.1.0"", ""engine"": ""vodka.exe"", ""runtime"": {
                ""exe"": ""bin/vodka.exe"", ""args"": [""--game"", ""{game_exe}"", """ + arg + @"""], ""saves"": ""{data_dir}/saves"",
                ""requirements"": { ""ram_gb"": 16, ""gpu"": [""nvidia"", ""amd""] }, ""graphics"": { ""upscalers"": [""fsr""], ""hdr"": true },
                ""verify"": [ { ""op"": ""run"", ""args"": [""--version""], ""expect"": ""vodka"" } ] } }";
            var zip = f.Zip("vodka.zip", new (string, object)[] { ("V/port.json", manifest("--fast")), ("V/bin/vodka.exe", PortCatalogTests.Engine("vodka")) });
            var (p, _) = PortCatalogTests.Import(r, zip);
            Assert.Equal(Contract.Custom, p.Contract);
            Assert.Equal("isolated", p.SavesMode);
            Assert.Equal(r.IsolatedDataDir(p), r.DataDirFor(p));
            Assert.NotEqual(r.SharedDataDir(null), r.DataDirFor(p));
            Assert.True(r.NeedsConsent(p)); Assert.False(r.RunAllowed(p));
            r.GrantConsent(p);
            Assert.False(r.NeedsConsent(p));
            Assert.Equal(new[] { "fsr" }, p.Runtime.Graphics.Upscalers);
            var c = r.ContextFor(p, Path.Combine(f.Root, "Game", "g.exe"), Path.Combine(f.Root, "cache"));
            Assert.Equal(Path.Combine(r.IsolatedDataDir(p), "saves"), c.SavesDir);

            // the same description again keeps the consent; a different one asks again
            var (same, _) = PortCatalogTests.Import(r, f.Zip("vodka-same.zip", new (string, object)[] { ("V/port.json", manifest("--fast").Replace("2.1.0", "2.1.1")), ("V/bin/vodka.exe", PortCatalogTests.Engine("vodka 2")) }));
            Assert.False(r.NeedsConsent(same));
            var (changed, _) = PortCatalogTests.Import(r, f.Zip("vodka-2.zip", new (string, object)[] { ("V/port.json", manifest("--altro").Replace("2.1.0", "2.2.0")), ("V/bin/vodka.exe", PortCatalogTests.Engine("vodka 3")) }));
            Assert.True(r.NeedsConsent(changed));
        }

        [Fact]
        public void Saves_are_shared_only_with_a_declared_format()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("x.zip", new (string, object)[] { ("X/port.json", @"{ ""name"": ""X"", ""version"": ""1.0"", ""engine"": ""x.exe"", ""contract"": ""custom"" }"), ("X/bin/x.exe", PortCatalogTests.Engine("x")) }));
            Assert.Equal("isolated", p.SavesMode);
            Assert.NotNull(r.SetSavesMode(p, "shared"));
            Assert.Equal("isolated", p.SavesMode);
            var (q, _) = PortCatalogTests.Import(r, f.Zip("y.zip", new (string, object)[] { ("Y/port.json", @"{ ""name"": ""Y"", ""version"": ""1.0"", ""engine"": ""y.exe"", ""runtime"": { ""exe"": ""bin/y.exe"", ""save_format"": ""yfmt"" } }"), ("Y/bin/y.exe", PortCatalogTests.Engine("y")) }));
            Assert.Null(r.SetSavesMode(q, "shared"));
            Assert.Equal(r.SharedDataDir("yfmt"), r.DataDirFor(q));
            Assert.NotEqual(r.SharedDataDir(null), r.DataDirFor(q));
            Assert.Empty(r.SaveCompatible(p));
        }

        [Fact]
        public void Removing_a_port_keeps_its_own_saves()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("z.zip", new (string, object)[] { ("Z/port.json", @"{ ""name"": ""Z"", ""version"": ""1.0"", ""engine"": ""z.exe"", ""contract"": ""custom"" }"), ("Z/bin/z.exe", PortCatalogTests.Engine("z")) }));
            var save = Path.Combine(r.DataDirFor(p), "slot1.sav");
            Directory.CreateDirectory(Path.GetDirectoryName(save)); File.WriteAllText(save, "partita");
            var kept = r.Remove(p.Id);
            Assert.NotNull(kept);
            Assert.Equal("partita", File.ReadAllText(Path.Combine(kept, "data", "slot1.sav")));
            Assert.Null(r.Find(p.Id));

            // a port without saves of its own leaves nothing behind
            var (q, _) = PortCatalogTests.Import(r, f.Zip("w.zip", new (string, object)[] { ("W/port.json", @"{ ""name"": ""W"", ""version"": ""1.0"", ""engine"": ""w.exe"", ""contract"": ""custom"" }"), ("W/bin/w.exe", PortCatalogTests.Engine("w")) }));
            Assert.Null(r.Remove(q.Id));
        }

        [Fact]
        public void Hardware_requirements_compare_only_what_is_known()
        {
            var req = new RuntimeRequirements { WindowsBuild = 22000, RamGb = 16, VramGb = 8, Gpu = new List<string> { "nvidia" }, Cpu = new List<string> { "avx2" } };
            var pc = new HardwareFacts { WindowsBuild = 19045, RamGb = 15.9, VramGb = 6, GpuVendors = { "amd" }, CpuFeatures = new List<string> { "sse4.2", "avx2" } };
            var miss = pc.Missing(req);
            Assert.Equal(3, miss.Count);
            Assert.Contains(miss, m => m.Contains("22000")); Assert.Contains(miss, m => m.Contains("memoria video")); Assert.Contains(miss, m => m.Contains("NVIDIA"));
            Assert.Empty(new HardwareFacts().Missing(req));   // nothing read, nothing claimed missing
        }

        [Fact]
        public void Ini_set_keeps_the_rest_of_the_file()
        {
            var t = RuntimePolicy.IniSet("; commento\nname = a\n[video]\nfps = 60\nvsync = 1\n[audio]\nvol = 3\n", "video", "fps", "144");
            Assert.Equal("; commento\r\nname = a\r\n[video]\r\nfps = 144\r\nvsync = 1\r\n[audio]\r\nvol = 3\r\n", t);
            Assert.Equal("name = b\r\n[video]\r\nfps = 1\r\n", RuntimePolicy.IniSet("name = a\n[video]\nfps = 1\n", null, "name", "b"));
            Assert.Equal("top = 1\r\n[video]\r\nfps = 1\r\n", RuntimePolicy.IniSet("[video]\nfps = 1\n", null, "top", "1"));
        }
    }
}
