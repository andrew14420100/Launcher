using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Several ports in one launcher: synthetic engines only ("MZ", then the strings a real engine contains), no game files.
    public class PortTests
    {
        static byte[] Engine(string tag, bool gimzzy, string version, params string[] strings)
        {
            var text = (gimzzy ? "GIMZZY build " + tag + " GIMZZY v" + version + " " : "other engine " + tag + " ") + string.Join(" ", strings) + " ";
            var b = new byte[16384]; b[0] = (byte)'M'; b[1] = (byte)'Z';
            var t = Encoding.ASCII.GetBytes(text); Buffer.BlockCopy(t, 0, b, 200, t.Length);
            return b;
        }

        static readonly string[] Larp400 = { "LARP_DATA_DIR", "LARP_CACHE_DIR", "LARP_FRAME_RATE", "LARP_DLSS_PRESET", "--execute", "--stream-budget", "upscaler", "frame_generation" };
        static readonly string[] Larp404 = Larp400.Concat(new[] { "LARP_HDR", "--card-budget", "ray_reconstruction" }).ToArray();
        static readonly string[] LarpPort = { "LARP_DATA_DIR", "LARP_CACHE_DIR", "LARP_FRAME_RATE", "--execute", "upscaler" };

        static string Template(params string[] keys) =>
            "; Impostazioni del motore\n[graphics]\n" + string.Join("", keys.Select(k => "; " + k + ". Descrizione. Values: on, off.\n" + k + " = off\n\n"));

        static (string, object)[] Gimzzy(string version, string[] strings, string[] settings, string options) => new (string, object)[]
        {
            ("GIMZZY-larp-V" + version + "/bin/larp.exe", Engine("g" + version, true, version, strings)),
            ("GIMZZY-larp-V" + version + "/bin/version.ini", "version = " + version + "\nbuild = gimzzy " + version + "\nfeatures = ps5-prompts\n"),
            ("GIMZZY-larp-V" + version + "/bin/settings-template.ini", Template(settings)),
            ("GIMZZY-larp-V" + version + "/bin/SDL3.dll", "sdl " + version),
            ("GIMZZY-larp-V" + version + "/options.ini", options),
        };

        static PortRegistry Registry(Fixture f) { PortRegistry.KnownKeys.Clear(); PortRegistry.KnownKeys.AddRange(new[] { "upscaler", "frame_generation", "ray_reconstruction" }); return new PortRegistry(f.Root).Load(); }

        static (PortEntry, InstallResult) Put(PortRegistry r, string zip, string asPort = null, string engine = null, string args = null)
        {
            var sha = Sha256Text.OfFile(zip);
            PackagePlan plan;
            using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha, engine);
            var prop = r.Propose(plan, asPort);
            return r.Install(zip, sha, prop, engine, args, () => false, null);
        }

        // What the launcher does on activation: the engine settings of the previous port or version go to a backup.
        static string Settings(Fixture f) => f.P("UserData/data/7952987A/settings.ini");
        static string Options(PortRegistry r) => Path.Combine(r.RootOf(r.Active), "options.ini");
        static string Defaults(PortRegistry r) => Path.Combine(r.StateDir(r.Active.Id), "options-predefinite.ini");
        static string Reset(PortRegistry r, Fixture f) => r.SettingsStale ? r.ResetSettings(new[] { (Settings(f), (string)null), (Options(r), Defaults(r)) }) : null;

        [Fact]
        public void The_users_scenario_two_ports_then_an_update_of_the_first()
        {
            {
                var f = new Fixture();
                f.Write("UserData/data/7952987A/saves/slot1.sav", "progressi");
                f.Write("cache/pipelines/blob.bin", "shader compilato");
                f.Write("Game/MicrosoftGame.Config", "<Game/>");
                var r = Registry(f);
                Assert.Empty(r.State.Ports);

                // 1. GIMZZY 4.0.0 from a ZIP: a new port, recognized by its attribution
                var g400 = f.Zip("GIMZZY-larp-V4.0.0.zip", Gimzzy("4.0.0", Larp400, new[] { "upscaler", "frame_generation" }, "frame_rate = 60\n"));
                var (gim, _) = Put(r, g400);
                Assert.Equal("gimzzy", gim.Id); Assert.Equal("GIMZZY", gim.Name); Assert.Equal("4.0.0", gim.Version); Assert.Equal(Contract.Larp, gim.Contract);
                Assert.True(gim.Profile.HasEnv("LARP_DLSS_PRESET")); Assert.False(gim.Profile.HasEnv("LARP_HDR"));
                Assert.True(gim.Profile.HasKey("frame_generation")); Assert.False(gim.Profile.HasKey("ray_reconstruction"));
                Assert.True(File.Exists(Path.Combine(r.BinOf(gim), "larp.exe")));
                r.Activate("gimzzy"); Reset(r, f);
                // 2. the first game: the engine writes its settings
                f.Write("UserData/data/7952987A/settings.ini", "upscaler = on\nframe_generation = on\n");
                r.MarkRun(true, "sessione di prova");

                // 3. a LARP port beside it: a different port, never an update of GIMZZY
                var larpZip = f.Zip("larp-0.5.0-win64.zip", new (string, object)[] { ("larp-0.5.0/bin/larp.exe", Engine("l05", false, "0.5.0", LarpPort)), ("larp-0.5.0/bin/version.ini", "version = 0.5.0\n") });
                var sha = Sha256Text.OfFile(larpZip); PackagePlan lp;
                using (var z = PackageInstaller.OpenZip(larpZip)) lp = PackageInstaller.Prepare(larpZip, z, sha);
                var lprop = r.Propose(lp);
                Assert.Equal(PortMatch.New, lprop.Match); Assert.Equal("LARP", lprop.Name);
                var (larp, _) = r.Install(larpZip, sha, lprop, null, null, () => false, null);
                Assert.Equal(2, r.State.Ports.Count);
                Assert.Equal("4.0.0", r.Find("gimzzy").Version);

                // 4. LARP chosen: GIMZZY's settings leave (backed up), LARP starts from its own defaults
                r.Activate("larp");
                Assert.True(r.SettingsStale);
                var backup = Reset(r, f);
                Assert.False(File.Exists(Settings(f)));
                Assert.Contains("frame_generation = on", File.ReadAllText(Path.Combine(backup, "settings.ini")));
                Assert.NotEqual(r.CacheDirFor(r.Find("gimzzy"), f.P("cache")), r.CacheDirFor(larp, f.P("cache")));
                Assert.False(larp.Profile.HasEnv("LARP_DLSS_PRESET"));
                f.Write("UserData/data/7952987A/settings.ini", "upscaler = on\n");
                r.MarkRun(true, "sessione LARP");

                // 5. GIMZZY 4.0.4: recognized as the update of 4.0.0, installed with a backup of 4.0.0
                var g404 = f.Zip("GIMZZY-larp-V4.0.4.zip", Gimzzy("4.0.4", Larp404, new[] { "upscaler", "frame_generation", "ray_reconstruction" }, "frame_rate = 60\nhdr = off\n"));
                sha = Sha256Text.OfFile(g404); PackagePlan gp;
                using (var z = PackageInstaller.OpenZip(g404)) gp = PackageInstaller.Prepare(g404, z, sha);
                var gprop = r.Propose(gp);
                Assert.Equal(PortMatch.Update, gprop.Match); Assert.Same(r.Find("gimzzy"), gprop.Existing);
                var (gim2, res) = r.Install(g404, sha, gprop, null, null, () => false, null);
                Assert.Equal("4.0.4", gim2.Version); Assert.Equal(2, r.State.Ports.Count);
                Assert.True(Directory.Exists(res.BackupDir));
                Assert.True(gim2.Profile.HasEnv("LARP_HDR")); Assert.True(gim2.Profile.HasKey("ray_reconstruction"));
                Assert.Contains("ray_reconstruction", File.ReadAllText(Path.Combine(r.BinOf(gim2), "settings-template.ini")));

                // 6. GIMZZY chosen again: LARP's settings leave, 4.0.4's defaults come in, nothing of 4.0.0 is left in place
                Assert.Equal("larp", r.Active.Id);
                r.Activate("gimzzy");
                Assert.True(r.SettingsStale);
                backup = Reset(r, f);
                Assert.False(File.Exists(Settings(f)));
                Assert.Equal("frame_rate = 60\nhdr = off\n", File.ReadAllText(Options(r)));
                Assert.Equal("upscaler = on\n", File.ReadAllText(Path.Combine(backup, "settings.ini")));
                Assert.False(r.SettingsStale);
                Assert.True(r.FirstRunOfThisEngine);

                // the user's data: untouched through all of it
                Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));
                Assert.Equal("shader compilato", f.Read("cache/pipelines/blob.bin"));
                Assert.Equal("<Game/>", f.Read("Game/MicrosoftGame.Config"));

                // the list survives a restart of the launcher
                var again = new PortRegistry(f.Root).Load();
                Assert.Equal("gimzzy", again.Active.Id); Assert.Equal(2, again.State.Ports.Count); Assert.Equal("4.0.4", again.Find("gimzzy").Version);
            }
        }

        [Fact]
        public void The_package_own_engine_is_a_port_and_keeps_its_place()
        {
            var f = new Fixture().Installed("4.0.0");
            f.Write("bin/larp.exe", Engine("own", true, "4.0.0", Larp400));
            var r = Registry(f);
            var own = Assert.Single(r.State.Ports);
            Assert.True(own.Builtin); Assert.Equal("gimzzy", own.Id); Assert.Equal(f.P("bin"), r.BinOf(own));
            Assert.Equal(f.P("cache"), r.CacheDirFor(own, f.P("cache")));
            // an update of it goes to the same bin\, with its backup and the user's add-ons
            var (upd, res) = Put(r, f.Zip("GIMZZY-larp-V4.0.4.zip", Gimzzy("4.0.4", Larp404, new[] { "upscaler" }, "frame_rate = 60\n")));
            Assert.True(upd.Builtin); Assert.Equal("4.0.4", upd.Version);
            Assert.Equal("user add-on", f.Read("bin/mfg/MFGUnlocker.dll"));
            Assert.Equal("progressi", f.Read("UserData/Salvataggi/Principale/slot1.sav"));
            Assert.Throws<InvalidOperationException>(() => r.Remove(own.Id));
        }

        // The register of a user coming from an older launcher: the package's own port, renamed by the user and
        // tied to its repository. Starting the new launcher (which finds the port in bin\ again) and rewriting
        // ports.json must keep every one of those choices; and a register written before UpdateRepo existed
        // must not gain a null field just because the new launcher saved it again.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_builtin_port_keeps_the_users_register_entries(bool declaresRepo)
        {
            var f = new Fixture().Installed("4.0.0");
            f.Write("bin/larp.exe", Engine("own", true, "4.0.0", Larp400));
            f.Write("UserData/ports.json",
                "{ \"Schema\": 1, \"Active\": \"gimzzy\", \"SettingsFor\": \"gimzzy|4.0.0\", \"LastRun\": \"gimzzy|4.0.0\", \"Ports\": [ { " +
                "\"Id\": \"gimzzy\", \"Name\": \"GIMZZY (collaudo)\", \"Version\": \"4.0.0\", \"Root\": \".\", \"Engine\": \"larp.exe\", \"Contract\": \"larp\", " +
                "\"ProfileId\": \"gimzzy\", \"Family\": \"GIMZZY\", \"Release\": \"andrew14420100/GIMZZY\", \"ReleaseTag\": \"v4.0.0\", " +
                "\"Channel\": \"prerelease\", \"GpuVariant\": \"amd\"" +
                (declaresRepo ? ", \"UpdateRepo\": \"andrew14420100/GIMZZY\"" : "") + " } ] }");
            var r = Registry(f);
            var p = Assert.Single(r.State.Ports);
            Assert.Equal("GIMZZY (collaudo)", p.Name);
            Assert.Equal(declaresRepo ? "andrew14420100/GIMZZY" : null, p.UpdateRepo);
            Assert.Equal("andrew14420100/GIMZZY", p.Release); Assert.Equal("v4.0.0", p.ReleaseTag);
            Assert.Equal("prerelease", p.Channel); Assert.Equal("amd", p.GpuVariant);
            r.Save();
            // the JSON writer escapes "/" as "\/" (see PortWizard.ProfileJson): unescape before looking at the text
            var raw = f.Read("UserData/ports.json").Replace("\\/", "/");
            Assert.Contains("\"Release\": \"andrew14420100/GIMZZY\"", raw);
            if (declaresRepo) Assert.Contains("\"UpdateRepo\": \"andrew14420100/GIMZZY\"", raw);
            else Assert.DoesNotContain("UpdateRepo", raw);   // nothing new appears in a register that never had it
            var again = Assert.Single(new PortRegistry(f.Root).Load().State.Ports);
            Assert.Equal("GIMZZY (collaudo)", again.Name);
            Assert.Equal(p.UpdateRepo, again.UpdateRepo);
            Assert.Equal("andrew14420100/GIMZZY", again.Release); Assert.Equal("v4.0.0", again.ReleaseTag);
            Assert.Equal("prerelease", again.Channel); Assert.Equal("amd", again.GpuVariant);
        }

        [Fact]
        public void An_existing_install_keeps_its_settings_on_the_first_start_with_ports()
        {
            var f = new Fixture().Installed("4.0.0");
            f.Write("bin/larp.exe", Engine("own", true, "4.0.0", Larp400));
            var r = Registry(f);
            Assert.False(r.SettingsStale);
            Assert.Equal("upscaler = dlss\n", f.Read("UserData/data/7952987A/settings.ini"));
            // the program rebuilt by a fix, same version: still the same engine for its settings
            f.Write("bin/larp.exe", Engine("own-con-fix", true, "4.0.0", Larp400));
            Assert.False(new PortRegistry(f.Root).Load().SettingsStale);
        }

        [Fact]
        public void A_failed_install_of_a_new_port_leaves_nothing_behind()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("LarpCity_v1.2.0-win64.zip", new (string, object)[] { ("LarpCity/bin/larp.exe", Engine("c", false, "1.2.0", LarpPort)) });
            var sha = Sha256Text.OfFile(zip); PackagePlan plan;
            using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha);
            var prop = r.Propose(plan);
            Assert.Equal("LarpCity", prop.Name); Assert.Equal("larpcity", prop.Id);
            // the archive changes after the preview: the computed SHA-256 no longer matches, nothing is installed
            File.AppendAllText(zip, "x");
            var e = Assert.Throws<PackageException>(() => r.Install(zip, sha, prop, null, null, () => false, null));
            Assert.Equal(ProblemKind.Integrity, e.Kind);
            Assert.False(Directory.Exists(Path.Combine(f.Root, "ports", "larpcity")));
            Assert.Empty(new PortRegistry(f.Root).Load().State.Ports);
        }

        [Fact]
        public void A_failed_update_puts_the_previous_version_back()
        {
            var f = new Fixture();
            var r = Registry(f);
            var (p, _) = Put(r, f.Zip("larp-0.5.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("l05", false, "0.5.0", LarpPort)), ("bin/version.ini", "version = 0.5.0\n") }));
            var zip = f.Zip("larp-0.6.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("l06", false, "0.6.0", LarpPort)), ("bin/version.ini", "version = 0.6.0\n") });
            var sha = Sha256Text.OfFile(zip); PackagePlan plan;
            using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha);
            var prop = r.Propose(plan);
            Assert.Equal(PortMatch.Update, prop.Match);
            // the game is running: refused before anything changes
            var e = Assert.Throws<PackageException>(() => r.Install(zip, sha, prop, null, null, () => true, null));
            Assert.Equal(ProblemKind.Busy, e.Kind);
            Assert.Equal("0.5.0", new PortRegistry(f.Root).Load().Find("larp").Version);
        }

        // A LARP port 0.5.0 in use, with everything a player has around it: changed options, saves, engine settings, shader cache.
        static (Fixture f, PortRegistry r, PortEntry p, string zip060, string sha060) LarpInUse()
        {
            var f = new Fixture();
            var r = Registry(f);
            var (p, _) = Put(r, f.Zip("larp-0.5.0.zip", new (string, object)[] {
                ("bin/larp.exe", Engine("l05", false, "0.5.0", LarpPort)), ("bin/version.ini", "version = 0.5.0\n"), ("bin/SDL3.dll", "sdl 0.5"),
                ("bin/shaders/base.pak", "shader di base 0.5"), ("options.ini", "frame_rate = 60\n"), ("LEGGIMI.txt", "0.5.0") }));
            r.Activate("larp"); Reset(r, f);
            File.WriteAllText(Options(r), "frame_rate = 30\n; scelta del giocatore\n");
            f.Write("UserData/data/7952987A/saves/slot1.sav", "progressi");
            f.Write("UserData/data/7952987A/settings.ini", "upscaler = on\n");
            f.Write("cache/ports/larp/pipelines/blob.bin", "shader compilato");
            r.MarkRun(true, "sessione di prova");
            var zip = f.Zip("larp-0.6.0.zip", new (string, object)[] {
                ("bin/larp.exe", Engine("l06", false, "0.6.0", LarpPort)), ("bin/version.ini", "version = 0.6.0\n"), ("bin/SDL3.dll", "sdl 0.6"),
                ("bin/shaders/base.pak", "shader di base 0.6"), ("options.ini", "frame_rate = 60\nhdr = off\n"), ("LEGGIMI.txt", "0.6.0"), ("NOVITA.txt", "novità") });
            return (f, r, p, zip, Sha256Text.OfFile(zip));
        }

        static void SamePortAsBefore(Fixture f, PortEntry was, Dictionary<string, string> files)
        {
            Assert.Equal(files, f.Snapshot());   // every file of the install, by SHA-256: engine, options, saves, settings, cache
            var again = new PortRegistry(f.Root).Load();
            var p = again.Find("larp");
            Assert.Equal("0.5.0", p.Version); Assert.Equal(was.Sha256, p.Sha256); Assert.Equal("larp.exe", p.Engine); Assert.True(p.Verified);
            Assert.Equal("larp", again.Active.Id); Assert.False(again.SettingsStale);   // the next start keeps the player's settings
            var exe = PackageInstaller.EngineIn(again.BinOf(p));
            Assert.Equal(Path.Combine(again.BinOf(p), "larp.exe"), exe);
            Assert.True(EngineScanner.Scan(exe, PortRegistry.KnownKeys).HasEnv("LARP_FRAME_RATE"));
            Assert.Equal(new[] { "run", "C:\\Giochi\\gioco.exe", "--execute" }, PortRegistry.ExpandArgs("run \"{game_exe}\" --execute", "C:\\Giochi\\gioco.exe", "C:\\Giochi"));
            var leftovers = Directory.EnumerateFileSystemEntries(Path.Combine(again.RootOf(p), "UserData"), "*", SearchOption.AllDirectories)
                .Where(x => x.Contains("staging-") || x.Contains("bin-non-installato"));
            Assert.Empty(leftovers);
        }

        [Fact]
        public void A_failure_during_the_swap_restores_every_file_and_the_port_updates_afterwards()
        {
            var (f, r, p, zip, sha) = LarpInUse();
            Directory.CreateDirectory(Path.Combine(r.RootOf(p), "NOVITA.txt"));   // a folder where the package puts a file: the swap fails half-way
            var files = f.Snapshot();
            using (var z = PackageInstaller.OpenZip(zip)) Assert.Equal(PortMatch.Update, r.Propose(PackageInstaller.Prepare(zip, z, sha)).Match);
            var e = Assert.Throws<PackageException>(() => Put(r, zip));
            Assert.Equal(ProblemKind.Install, e.Kind);
            Assert.Contains("ripristinata e verificata", e.Message);
            Assert.Contains("coincidono", e.Message);
            SamePortAsBefore(f, p, files);
            // once the obstacle is gone the same ZIP installs: nothing of the failed attempt is in the way
            Directory.Delete(Path.Combine(r.RootOf(p), "NOVITA.txt"));
            r = new PortRegistry(f.Root).Load();
            var (now, _) = Put(r, zip);
            Assert.Equal("0.6.0", now.Version);
            Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));
            Assert.Equal("shader compilato", f.Read("cache/ports/larp/pipelines/blob.bin"));
        }

        [Fact]
        public void A_file_held_by_another_program_stops_the_update_before_anything_changes()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return; // sharing locks only exist on Windows
            var (f, r, p, zip, sha) = LarpInUse();
            var files = f.Snapshot();
            var keep = FileLocks.Patience; FileLocks.Patience = TimeSpan.FromSeconds(2);
            try
            {
                // held exclusively (an editor, a backup tool) and held for reading (an antivirus scan): both are waited for, then explained
                foreach (var (rel, share) in new[] { ("version.ini", FileShare.None), ("SDL3.dll", FileShare.Read), (Path.Combine("shaders", "base.pak"), FileShare.ReadWrite) })
                {
                    using (new FileStream(Path.Combine(r.BinOf(p), rel), FileMode.Open, FileAccess.Read, share))
                    {
                        var e = Assert.Throws<PackageException>(() => Put(r, zip));
                        Assert.Equal(ProblemKind.Locked, e.Kind);
                        Assert.Equal("Un file del port è in uso", e.Title);
                        Assert.Contains(Path.Combine("bin", rel), e.Message);
                        Assert.Contains("è aperto da", e.Message);
                        Assert.Contains("Non è stato modificato nulla", e.Message);
                        Assert.DoesNotContain("process cannot access", e.Message);
                    }
                    SamePortAsBefore(f, p, files);
                    r = new PortRegistry(f.Root).Load();
                }
            }
            finally { FileLocks.Patience = keep; }
        }

        [Fact]
        public async System.Threading.Tasks.Task A_file_let_go_while_the_launcher_waits_does_not_stop_the_update()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            var (f, r, p, zip, sha) = LarpInUse();
            var held = new FileStream(Path.Combine(r.BinOf(p), "version.ini"), FileMode.Open, FileAccess.Read, FileShare.None);
            var release = System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ => held.Dispose());
            var (now, result) = Put(r, zip);
            await release;
            Assert.Equal("0.6.0", now.Version); Assert.Equal("0.5.0", result.PreviousVersion);
            Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));
            Assert.Equal("frame_rate = 30\n; scelta del giocatore\n", File.ReadAllText(Options(r)).Substring(0, "frame_rate = 30\n; scelta del giocatore\n".Length));
        }

        [Fact]
        public void A_restore_from_backup_is_checked_file_by_file()
        {
            var (f, r, p, zip, sha) = LarpInUse();
            var files = f.Snapshot();
            var (now, result) = Put(r, zip);
            Assert.Equal("0.6.0", now.Version);
            PackageInstaller.Restore(result.BackupDir, new InstallLayout(r.RootOf(now)));
            var restored = f.Snapshot().Where(kv => !kv.Key.Contains("ports.json") && !kv.Key.Contains("options-predefinite") && !kv.Key.Replace('\\', '/').Contains("/changelog/")).ToDictionary(kv => kv.Key, kv => kv.Value);
            Assert.Equal(files.Where(kv => !kv.Key.Contains("ports.json") && !kv.Key.Contains("options-predefinite") && !kv.Key.Replace('\\', '/').Contains("/changelog/")).ToDictionary(kv => kv.Key, kv => kv.Value), restored);
        }

        [Fact]
        public void Names_packed_end_to_end_in_the_program_are_recognised()
        {
            var f = new Fixture();
            var exe = f.P("motore.exe");
            // as a compiler lays out string constants: no separators; and options kept without their dashes by the argument parser
            f.Write("motore.exe", Engine("x", true, "4.1.0", "LARP_WINDOW_TITLELARP_ICON_SMALLLARP_HDR_NITSconsolestream-budgetexecute frame_generationupscaler_mode"));
            var p = EngineScanner.Scan(exe, new[] { "frame_generation", "upscaler", "ray_reconstruction" },
                new[] { "LARP_WINDOW_TITLE", "LARP_ICON_SMALL", "LARP_ICON_BIG", "--console", "--stream-budget", "--card-budget" });
            Assert.True(p.HasEnv("LARP_WINDOW_TITLE")); Assert.True(p.HasEnv("LARP_ICON_SMALL")); Assert.False(p.HasEnv("LARP_ICON_BIG"));
            Assert.True(p.HasEnv("LARP_HDR_NITS"));   // an unknown variable split from the run, offered as it is
            Assert.True(p.HasFlag("--console")); Assert.True(p.HasFlag("--stream-budget")); Assert.False(p.HasFlag("--card-budget"));
            Assert.True(p.HasKey("frame_generation")); Assert.True(p.HasKey("upscaler")); Assert.False(p.HasKey("ray_reconstruction"));
            Assert.Equal(EngineScanner.Version, p.Reader);
            Assert.True(EngineScanner.Current(p, exe));
            p.Reader = 1; Assert.False(EngineScanner.Current(p, exe));   // read by the old reader: read again
        }

        [Fact]
        public void An_unknown_structure_asks_which_program_starts_the_game()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("NuovoPort-2.0.zip", new (string, object)[] {
                ("NuovoPort/game-runner.exe", Engine("a", false, "2.0")), ("NuovoPort/config-tool.exe", Engine("b", false, "2.0")),
                ("NuovoPort/vc_redist.x64.exe", Engine("c", false, "1")), ("NuovoPort/data.pak", "dati") });
            var sha = Sha256Text.OfFile(zip);
            var e = Assert.Throws<PackageException>(() => { using (var z = PackageInstaller.OpenZip(zip)) PackageInstaller.Prepare(zip, z, sha); });
            Assert.Equal(new[] { "NuovoPort/config-tool.exe", "NuovoPort/game-runner.exe" }, e.EngineCandidates.OrderBy(x => x).ToArray());
            var (p, _) = Put(r, zip, null, "NuovoPort/game-runner.exe", "--game \"{game_exe}\"");
            Assert.Equal("game-runner.exe", p.Engine); Assert.Equal(Contract.Custom, p.Contract); Assert.False(p.Verified);
            Assert.Equal("NuovoPort", p.Name);
            Assert.Equal(new[] { "--game", "D:\\Giochi\\x.exe" }, PortRegistry.ExpandArgs(p.Args, "D:\\Giochi\\x.exe", "D:\\Giochi"));
            Assert.Equal(Path.Combine(r.BinOf(p), "game-runner.exe"), r.ExeOf(p));
            // found again after a restart, through the engine named in the version.ini the launcher wrote
            Assert.Equal("game-runner.exe", new PortRegistry(f.Root).Load().Find(p.Id).Engine);
        }

        [Fact]
        public void An_older_version_and_the_same_version_are_named_as_such()
        {
            var f = new Fixture();
            var r = Registry(f);
            Put(r, f.Zip("GIMZZY-larp-V4.0.4.zip", Gimzzy("4.0.4", Larp404, new[] { "upscaler" }, "")));
            foreach (var (v, m) in new[] { ("4.0.0", PortMatch.Older), ("4.0.4", PortMatch.Reinstall) })
            {
                var zip = f.Zip("g-" + v + ".zip", Gimzzy(v, Larp400, new[] { "upscaler" }, ""));
                using (var z = PackageInstaller.OpenZip(zip)) Assert.Equal(m, r.Propose(PackageInstaller.Prepare(zip, z, Sha256Text.OfFile(zip))).Match);
            }
        }

        [Fact]
        public void A_port_can_be_installed_under_a_name_the_user_chooses_as_update_of_an_existing_one()
        {
            var f = new Fixture();
            var r = Registry(f);
            Put(r, f.Zip("LarpCity-1.0.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("c1", false, "1.0.0", LarpPort)), ("bin/version.ini", "version = 1.0.0\n") }));
            var zip = f.Zip("lc-nightly-1.1.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("c2", false, "1.1.0", LarpPort)), ("bin/version.ini", "version = 1.1.0\n") });
            PackagePlan plan; using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, Sha256Text.OfFile(zip));
            Assert.Equal(PortMatch.New, r.Propose(plan).Match);
            var prop = r.Propose(plan, "larpcity");
            Assert.Equal(PortMatch.Update, prop.Match);
            Put(r, zip, "larpcity");
            Assert.Single(r.State.Ports); Assert.Equal("1.1.0", r.Find("larpcity").Version);
        }

        [Fact]
        public void Removing_a_port_keeps_saves_and_moves_the_choice()
        {
            var f = new Fixture();
            f.Write("UserData/data/7952987A/saves/slot1.sav", "progressi");
            var r = Registry(f);
            Put(r, f.Zip("GIMZZY-larp-V4.0.0.zip", Gimzzy("4.0.0", Larp400, new[] { "upscaler" }, "")));
            Put(r, f.Zip("larp-0.5.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("l", false, "0.5.0", LarpPort)) }));
            r.Activate("larp");
            r.Remove("larp");
            Assert.Equal("gimzzy", r.Active.Id);
            Assert.False(Directory.Exists(Path.Combine(f.Root, "ports", "larp")));
            Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));
        }

        [Fact]
        public void Names_from_files_and_folders()
        {
            Assert.Equal("LarpCity", PortIdentity.NameFrom("LarpCity_v1.2.0-win64.zip"));
            Assert.Equal("LARP", PortIdentity.NameFrom("larp-0.5.0-windows-x64.zip"));
            Assert.Equal("GIMZZY-larp", PortIdentity.NameFrom("GIMZZY-larp-V4.0.4"));
            Assert.Equal("gimzzy", PortIdentity.IdOf("GIMZZY-larp"));
            Assert.Equal("larpcity", PortIdentity.IdOf("Larp City"));
            Assert.Null(PortIdentity.NameFrom("1.2.0.zip"));
        }

        [Fact]
        public void A_damaged_list_is_rebuilt_from_the_disk()
        {
            var f = new Fixture();
            var r = Registry(f);
            Put(r, f.Zip("larp-0.5.0.zip", new (string, object)[] { ("bin/larp.exe", Engine("l", false, "0.5.0", LarpPort)) }));
            File.WriteAllText(r.File_, "{ non è json");
            var again = new PortRegistry(f.Root).Load();
            Assert.Equal("larp", Assert.Single(again.State.Ports).Id);
            Assert.Contains(Directory.GetFiles(Path.Combine(f.Root, "UserData")), x => Path.GetFileName(x).StartsWith("ports.json.danneggiato-"));
        }
    }
}
