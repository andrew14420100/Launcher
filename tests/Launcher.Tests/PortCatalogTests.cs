using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Port profiles, package manifests, incremental updates and kept versions. Synthetic engines only: no real port is run here.
    public class PortCatalogTests
    {
        internal static byte[] Engine(string text, byte[] pe = null)
        {
            var b = pe != null ? pe.Concat(new byte[16384]).ToArray() : new byte[16384];
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            var t = Encoding.ASCII.GetBytes(" " + text + " "); Buffer.BlockCopy(t, 0, b, b.Length - 8000, t.Length);
            return b;
        }
        static byte[] Gimzzy(string v) => Engine("GIMZZY build g" + v + " GIMZZY v" + v + " LARP_DATA_DIR LARP_CACHE_DIR --execute");
        static byte[] LarpLike(string tag) => Engine("other engine " + tag + " LARP_DATA_DIR LARP_CACHE_DIR --execute");

        // A minimal x64 program header importing the given DLLs: what PeInfo reads, nothing more.
        internal static byte[] Pe(ushort machine, params string[] imports)
        {
            var b = new byte[0x800];
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(b, 0x3C);
            Encoding.ASCII.GetBytes("PE\0\0").CopyTo(b, 0x80);
            BitConverter.GetBytes(machine).CopyTo(b, 0x84);
            BitConverter.GetBytes((ushort)1).CopyTo(b, 0x86);        // sections
            BitConverter.GetBytes((ushort)0xF0).CopyTo(b, 0x94);     // size of the optional header
            int opt = 0x98;
            BitConverter.GetBytes((ushort)0x20B).CopyTo(b, opt);
            BitConverter.GetBytes(0x1000).CopyTo(b, opt + 112 + 8); // import directory RVA
            int sec = opt + 0xF0;
            Encoding.ASCII.GetBytes(".rdata").CopyTo(b, sec);
            BitConverter.GetBytes(0x1000).CopyTo(b, sec + 8);       // virtual size
            BitConverter.GetBytes(0x1000).CopyTo(b, sec + 12);      // virtual address
            BitConverter.GetBytes(0x600).CopyTo(b, sec + 16);       // raw size
            BitConverter.GetBytes(0x200).CopyTo(b, sec + 20);       // raw offset
            int names = 0x300;
            for (int i = 0; i < imports.Length; i++)
            {
                BitConverter.GetBytes(0x1100 + (names - 0x300)).CopyTo(b, 0x200 + i * 20 + 12);
                Encoding.ASCII.GetBytes(imports[i] + "\0").CopyTo(b, names);
                names += imports[i].Length + 1;
            }
            return b;
        }

        internal static PortRegistry Registry(Fixture f) => new PortRegistry(f.Root).Load();

        internal static (PortEntry port, InstallResult result) Import(PortRegistry r, string zip, string forPort = null, string published = null)
        {
            var sha = Sha256Text.OfFile(zip);
            var (plan, a) = r.Read(zip, sha, forPort, null, published, published != null ? "prova" : null);
            var prop = r.Propose(plan, plan.IsUpdate ? r.UpdateTarget(a.Manifest, forPort)?.Id : forPort, a);
            return r.Install(zip, sha, prop, null, null, () => false, null);
        }

        // A port registers under its name made into an id ("collaudoalfa"); a manifest may declare the id with dashes.
        // 2.0.0 compared the two as text and called the update "for a port that is not installed".
        [Fact]
        public void An_update_finds_its_port_when_the_manifest_id_has_dashes()
        {
            using (var f = new Fixture())
            {
                var r = Registry(f);
                var full = f.Zip("Alfa-1.0.0-full.zip", new (string, object)[]
                {
                    ("A/bin/larp.exe", LarpLike("alfa")), ("A/bin/version.ini", "version = 1.0.0\n"), ("A/bin/dati.txt", "1.0.0"),
                    ("A/port.json", @"{ ""schema"": 1, ""id"": ""collaudo-alfa"", ""name"": ""Collaudo Alfa"", ""version"": ""1.0.0"", ""type"": ""full"", ""contract"": ""larp"" }"),
                });
                var (p, _) = Import(r, full);
                Assert.Equal("collaudoalfa", p.Id);

                var upd = f.Zip("Alfa-1.1.0-update-from-1.0.0.zip", new (string, object)[]
                {
                    ("port.json", @"{ ""schema"": 1, ""id"": ""collaudo-alfa"", ""name"": ""Collaudo Alfa"", ""version"": ""1.1.0"", ""type"": ""update"", ""base"": ""1.0.0"" }"),
                    ("bin/version.ini", "version = 1.1.0\n"), ("bin/dati.txt", "1.1.0"),
                });
                var (_, a) = r.Read(upd, Sha256Text.OfFile(upd), null);
                Assert.DoesNotContain(a.Conflicts, c => c.Contains("non è installato"));
                Assert.Same(p, r.UpdateTarget(a.Manifest, null));
                var (p2, _) = Import(r, upd);
                Assert.Same(p, p2);
                Assert.Equal("1.1.0", p.Version);
                Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(r.BinOf(p), "dati.txt")));
            }
        }

        [Fact]
        public void The_built_in_catalog_names_the_families_and_matches_only_by_structure()
        {
            var c = PortCatalog.Load(null);
            foreach (var fam in new[] { "GIMZZY", "LARP", "LARP Enhanced", "LarpCity", "LarpAMD", "CNF", "Darner", "FoxHound", "Vodka" })
                Assert.Contains(c.Profiles, p => p.Family == fam);
            // only the two contracts have checks inside the package; the rest are names
            Assert.Equal(new[] { "gimzzy", "larp" }, c.Profiles.Where(p => p.Structural).Select(p => p.Id).OrderBy(x => x));
            Assert.Equal("larpcity", c.FamilyByName("LarpCity_v1.2-win64")?.Id);
            Assert.Equal("larp-enhanced", c.FamilyByName("LARP Enhanced 2.0")?.Id);
            Assert.Null(c.FamilyByName("Vodkaesque"));
            // a name alone never matches a structure
            Assert.Null(c.Match("game.exe", new[] { "game.exe" }, null));
        }

        [Fact]
        public void A_profile_file_adds_a_port_without_a_new_launcher_and_a_bad_one_is_reported()
        {
            var f = new Fixture();
            f.Write("UserData/port-profiles/nuovo.json", @"{ ""id"": ""nuovo"", ""name"": ""Nuovo Port"", ""family"": ""Nuovo"",
                ""engines"": [""nuovo.exe""], ""files"": [""nuovo.dat""], ""contract"": ""custom"", ""args"": ""--run \""{game_exe}\"""",
                ""env"": [""NUOVO_HOME={port_dir}""] }");
            f.Write("UserData/port-profiles/rotto.json", "{ \"id\": \"Non Valido\" }");
            var c = PortCatalog.Load(f.Root);
            Assert.Contains(c.Problems, p => p.StartsWith("rotto.json"));
            var p = c.Match("nuovo.exe", new[] { "nuovo.exe", "nuovo.dat" }, null);
            Assert.Equal("nuovo", p?.Id);
            Assert.Null(c.Match("nuovo.exe", new[] { "nuovo.exe" }, null));     // a required file is missing: no match
            Assert.Contains("nuovo.exe", c.EngineNames);
            Assert.Equal("C:\\Porte\\x", PortCatalog.ExtraEnv(p.Env, "C:\\Porte\\x", null)["NUOVO_HOME"]);
            Assert.Empty(PortCatalog.ExtraEnv(new[] { "LARP_DATA_DIR=x", "PATH=y" }, "", ""));
        }

        [Fact]
        public void A_package_with_its_manifest_installs_with_the_declared_contract_and_family()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("pacchetto.zip", new (string, object)[]
            {
                ("Port/port.json", @"{ ""name"": ""Vodka"", ""family"": ""Vodka"", ""version"": ""2.1.0"", ""type"": ""full"", ""engine"": ""vodka.exe"",
                    ""contract"": ""custom"", ""args"": ""--game \""{game_exe}\"""", ""changelog"": ""Prima versione pubblica."" }"),
                ("Port/bin/vodka.exe", Engine("vodka runtime")),
                ("Port/bin/runtime.dll", "rt"),
            });
            var (p, _) = Import(r, zip);
            Assert.Equal("Vodka", p.Name); Assert.Equal("2.1.0", p.Version);
            Assert.Equal(Contract.Custom, p.Contract); Assert.Equal("--game \"{game_exe}\"", p.Args);
            Assert.Equal("Vodka", p.Family); Assert.Equal("nome dichiarato, non verificato", p.FamilySource);
            Assert.Equal("locale", p.Provenance);   // chosen by hand on this PC: a local import, not an unknown origin
            Assert.False(p.Verified);                         // declared, not proven: only a session or a probe verifies it
            Assert.Contains("Prima versione pubblica.", r.Changelog(p, "2.1.0"));
        }

        [Fact]
        public void A_published_checksum_marks_the_package_and_a_different_file_is_refused()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("larp-0.6.0.zip", new (string, object)[] { ("larp/bin/larp.exe", LarpLike("0.6.0")), ("larp/bin/version.ini", "version = 0.6.0\nname = LARP\n") });
            var sha = Sha256Text.OfFile(zip);
            var (p, _) = Import(r, zip, null, sha);
            Assert.Equal("pubblicato", p.Provenance);
            Assert.Equal("larp", p.ProfileId);

            var f2 = new Fixture(); var r2 = Registry(f2);
            var other = f2.Zip("larp-0.6.0.zip", new (string, object)[] { ("larp/bin/larp.exe", LarpLike("altro")), ("larp/bin/version.ini", "version = 0.6.0\n") });
            var ex = Assert.Throws<PackageException>(() => Import(r2, other, null, sha));
            Assert.Equal(ProblemKind.Integrity, ex.Kind);
            Assert.Empty(r2.State.Ports);
        }

        [Fact]
        public void An_incremental_update_goes_over_a_copy_and_the_previous_version_is_kept()
        {
            var f = new Fixture();
            f.Write("UserData/data/7952987A/saves/slot1.sav", "progressi");
            var r = Registry(f);
            var full = f.Zip("GIMZZY-4.0.0-FULL.zip", new (string, object)[]
            {
                ("G/bin/larp.exe", Gimzzy("4.0.0")), ("G/bin/version.ini", "version = 4.0.0\nbuild = full\n"),
                ("G/bin/SDL3.dll", "sdl 400"), ("G/bin/old.dll", "da togliere"), ("G/options.ini", "frame_rate = 60\n"),
            });
            var (g, _) = Import(r, full);
            Assert.Equal("gimzzy", g.ProfileId); Assert.Equal("GIMZZY", g.Family);
            var engineBefore = File.ReadAllBytes(Path.Combine(r.BinOf(g), "larp.exe"));

            var upd = f.Zip("GIMZZY-4.0.4-UPDATE.zip", new (string, object)[]
            {
                ("port.json", @"{ ""id"": ""gimzzy"", ""type"": ""update"", ""base"": ""4.0.0"", ""version"": ""4.0.4"", ""delete"": [""old.dll""], ""changelog"": ""Correzioni."" }"),
                ("bin/SDL3.dll", "sdl 404"), ("bin/new.dll", "nuovo"),
            });
            var (g2, res) = Import(r, upd);
            Assert.Same(g, g2);
            Assert.Equal("4.0.4", g.Version); Assert.Equal("update", g.Kind);
            var bin = r.BinOf(g);
            Assert.Equal(engineBefore, File.ReadAllBytes(Path.Combine(bin, "larp.exe")));
            Assert.Equal("sdl 404", File.ReadAllText(Path.Combine(bin, "SDL3.dll")));
            Assert.True(File.Exists(Path.Combine(bin, "new.dll")));
            Assert.False(File.Exists(Path.Combine(bin, "old.dll")));
            Assert.Contains("version = 4.0.4", File.ReadAllText(Path.Combine(bin, "version.ini")));
            Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));

            var versions = r.Versions(g);
            Assert.Equal(new[] { "4.0.4", "4.0.0" }, versions.Select(v => v.Version));
            Assert.True(versions[0].Current);

            // back to 4.0.0, then forward again: neither is lost
            r.RestoreVersion(g, versions[1].Dir);
            Assert.Equal("4.0.0", g.Version);
            Assert.True(File.Exists(Path.Combine(bin, "old.dll")));
            var again = r.Versions(g);
            Assert.Contains(again, v => !v.Current && v.Version == "4.0.4");
            r.RestoreVersion(g, again.First(v => v.Version == "4.0.4").Dir);
            Assert.Equal("4.0.4", g.Version);
            Assert.Equal("sdl 404", File.ReadAllText(Path.Combine(bin, "SDL3.dll")));
        }

        // The sequence from the request: GIMZZY 4.0.0, then a LARP port next to it and in use, then GIMZZY updated to 4.0.4 and back in use.
        [Fact]
        public void Gimzzy_400_then_larp_then_gimzzy_404()
        {
            var f = new Fixture();
            f.Write("UserData/data/7952987A/saves/slot1.sav", "progressi");
            var r = Registry(f);
            var (g, _) = Import(r, f.Zip("GIMZZY-4.0.0-FULL.zip", new (string, object)[] { ("G/bin/larp.exe", Gimzzy("4.0.0")), ("G/bin/version.ini", "version = 4.0.0\n") }));
            r.Activate(g.Id);
            var (l, _) = Import(r, f.Zip("larp-1.0.zip", new (string, object)[] { ("larp/bin/larp.exe", LarpLike("1.0")), ("larp/bin/version.ini", "version = 1.0\nname = LARP\n") }));
            Assert.NotEqual(g.Id, l.Id); Assert.Equal("larp", l.ProfileId);
            r.Activate(l.Id);
            Assert.Equal(l.Id, r.Active.Id);
            var larpBefore = File.ReadAllBytes(Path.Combine(r.BinOf(l), "larp.exe"));

            // the update names its port: it goes to GIMZZY even with LARP in use
            var (g2, _) = Import(r, f.Zip("GIMZZY-4.0.4-UPDATE.zip", new (string, object)[]
                { ("port.json", @"{ ""id"": ""gimzzy"", ""type"": ""update"", ""base"": ""4.0.0"", ""version"": ""4.0.4"" }"), ("bin/larp.exe", Gimzzy("4.0.4")) }));
            Assert.Equal(g.Id, g2.Id); Assert.Equal("4.0.4", g2.Version);
            Assert.Equal(l.Id, r.Active.Id);                       // installing does not switch
            Assert.Equal(larpBefore, File.ReadAllBytes(Path.Combine(r.BinOf(l), "larp.exe")));
            r.Activate(g.Id);

            var reread = new PortRegistry(f.Root).Load();           // as after a restart
            Assert.Equal(g.Id, reread.Active.Id);
            Assert.Equal("4.0.4", reread.Active.Version);
            Assert.Equal("1.0", reread.Find(l.Id).Version);
            Assert.Equal("progressi", f.Read("UserData/data/7952987A/saves/slot1.sav"));
        }

        [Fact]
        public void An_update_for_another_version_or_without_a_version_changes_nothing()
        {
            var f = new Fixture();
            var r = Registry(f);
            Import(r, f.Zip("g.zip", new (string, object)[] { ("G/bin/larp.exe", Gimzzy("4.0.0")), ("G/bin/version.ini", "version = 4.0.0\n"), ("G/bin/SDL3.dll", "sdl") }));
            var g = r.Find("gimzzy");
            var wrongBase = f.Zip("u1.zip", new (string, object)[] { ("port.json", @"{ ""id"": ""gimzzy"", ""type"": ""update"", ""base"": ""3.9.0"", ""version"": ""4.0.1"" }"), ("bin/SDL3.dll", "x") });
            Assert.Throws<PackageException>(() => Import(r, wrongBase));
            var noVersion = f.Zip("u2.zip", new (string, object)[] { ("bin/SDL3.dll", "y") });
            var ex = Assert.Throws<PackageException>(() => Import(r, noVersion));
            Assert.Contains("versione", ex.Message);
            Assert.Equal("4.0.0", g.Version);
            Assert.Equal("sdl", File.ReadAllText(Path.Combine(r.BinOf(g), "SDL3.dll")));
            Assert.Single(r.Versions(g));
            // an update for a port that is not installed
            var f2 = new Fixture(); var r2 = Registry(f2);
            Assert.Throws<PackageException>(() => Import(r2, f2.Zip("u3.zip", new (string, object)[] { ("port.json", @"{ ""id"": ""gimzzy"", ""type"": ""update"", ""version"": ""4.0.1"" }"), ("bin/a.dll", "a") })));
        }

        [Fact]
        public void A_manifest_that_reaches_outside_the_engine_is_refused()
        {
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""type"": ""update"", ""delete"": [""../../UserData""] }", "port.json"));
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""type"": ""update"", ""delete"": [""C:/Windows""] }", "port.json"));
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""type"": ""patch"" }", "port.json"));
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""engine"": ""..\\x.exe"" }", "port.json"));
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest(@"{ ""env"": [""lower=1""] }", "port.json"));
            Assert.Throws<PackageException>(() => PortCatalog.ParseManifest("non è json", "port.json"));
        }

        [Fact]
        public void The_program_header_gives_its_architecture_and_the_dlls_it_needs()
        {
            var f = new Fixture();
            f.Write("x64.exe", Pe(0x8664, "vcruntime140.dll", "SDL3.dll", "api-ms-win-crt-runtime-l1-1-0.dll", "KERNEL32.dll"));
            var pe = PeInfo.Read(f.P("x64.exe"));
            Assert.Equal("x64", pe.Arch);
            Assert.Equal(new[] { "vcruntime140.dll", "SDL3.dll", "api-ms-win-crt-runtime-l1-1-0.dll", "KERNEL32.dll" }, pe.Imports);
            f.Write("x86.exe", Pe(0x14C));
            Assert.Equal("x86", PeInfo.Read(f.P("x86.exe")).Arch);
            f.Write("not.exe", "testo");
            Assert.Null(PeInfo.Read(f.P("not.exe")));

            // missing beside the engine and in the system folder: reported; an x86 engine is a conflict
            var sys = Path.Combine(f.Dir, "System32"); Directory.CreateDirectory(sys); File.WriteAllText(Path.Combine(sys, "KERNEL32.dll"), "k");
            var r = Registry(f);
            var zip = f.Zip("p.zip", new (string, object)[] { ("P/bin/larp.exe", Engine("LARP_DATA_DIR", Pe(0x8664, "vcruntime140.dll", "SDL3.dll", "KERNEL32.dll"))), ("P/bin/SDL3.dll", "s"), ("P/bin/version.ini", "version = 1.0.0\n") });
            PackagePlan plan; using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, Sha256Text.OfFile(zip));
            var tmp = Path.Combine(f.Dir, "engine.bin"); File.WriteAllBytes(tmp, Engine("LARP_DATA_DIR", Pe(0x8664, "vcruntime140.dll", "SDL3.dll", "KERNEL32.dll")));
            var a = r.Catalog.Analyze(plan, null, null, tmp, new[] { sys });
            Assert.Equal("x64", a.Arch);
            Assert.Equal(new[] { "vcruntime140.dll" }, a.MissingDependencies);
            File.WriteAllBytes(tmp, Pe(0x14C));
            Assert.Contains(r.Catalog.Analyze(plan, null, null, tmp, new[] { sys }).Conflicts, c => c.Contains("x86"));
        }

        [Fact]
        public void Old_versions_are_pruned_but_a_copy_made_by_hand_stays()
        {
            var f = new Fixture();
            var r = Registry(f);
            PortRegistry.KeepVersions = 2;
            try
            {
                foreach (var v in new[] { "1.0.0", "1.1.0", "1.2.0", "1.3.0", "1.4.0" })
                    Import(r, f.Zip("larp-" + v + ".zip", new (string, object)[] { ("L/bin/larp.exe", LarpLike(v)), ("L/bin/version.ini", "version = " + v + "\nname = LARP\n") }));
                var p = r.Find("larp");
                Assert.Equal("1.4.0", p.Version);
                Assert.Equal(new[] { "1.4.0", "1.3.0", "1.2.0" }, r.Versions(p).Select(x => x.Version));
                // a copy the user made stays whatever the limit
                var manual = Path.Combine(r.LayoutOf(p).Backups, "1.0.0_manuale");
                Directory.CreateDirectory(Path.Combine(manual, "bin"));
                File.WriteAllBytes(Path.Combine(manual, "bin", "larp.exe"), LarpLike("1.0.0"));
                File.WriteAllText(Path.Combine(manual, "backup.ini"), "version = 1.0.0\nreason = manuale\n");
                r.Prune(p, 1);
                Assert.Equal(new[] { "1.4.0", "1.3.0", "1.0.0" }, r.Versions(p).Select(x => x.Version));
                Assert.True(r.DiskBytes(p) > 0);
            }
            finally { PortRegistry.KeepVersions = 4; }
        }
    
        // The version is only in port.json and the file name says nothing: the preview already shows 2.1.0,
        // with no "installato come sconosciuta" warning, and the origin is described for what it is.
        [Fact]
        public void The_manifest_version_is_in_the_plan_before_the_preview()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("pacchetto.zip", new (string, object)[]
            {
                ("Port/port.json", @"{ ""name"": ""Vodka"", ""version"": ""2.1.0"", ""type"": ""full"", ""engine"": ""vodka.exe"", ""contract"": ""custom"", ""args"": ""--game \""{game_exe}\"""" }"),
                ("Port/bin/vodka.exe", Engine("vodka runtime")),
            });
            var (plan, a) = r.Read(zip, Sha256Text.OfFile(zip), null);
            Assert.Equal("2.1.0", plan.Version);
            Assert.Contains("port.json", plan.VersionSource);
            Assert.DoesNotContain(plan.Warnings, w => w.Contains("sconosciuta"));
            Assert.Equal(Provenance.Local, a.Provenance);
            Assert.Contains("importato da te da questo PC", a.ProvenanceNote);
            Assert.Equal(PortMatch.New, r.Propose(plan, null, a).Match);
        }

        // An incremental package whose only declared version is in port.json: not blocked, and the
        // version.ini kept from the installed version is stamped with the new version.
        [Fact]
        public void An_incremental_update_with_only_a_manifest_version_is_not_blocked()
        {
            var f = new Fixture();
            var r = Registry(f);
            var (p, _) = Import(r, f.Zip("Alfa-1.0.0-full.zip", new (string, object)[]
            {
                ("A/bin/larp.exe", LarpLike("alfa")), ("A/bin/version.ini", "VERSION = 1.0.0\n"), ("A/bin/dati.txt", "1.0.0"),
                ("A/port.json", @"{ ""id"": ""alfa"", ""name"": ""Alfa"", ""version"": ""1.0.0"", ""type"": ""full"", ""contract"": ""larp"" }"),
            }));
            var upd = f.Zip("aggiornamento.zip", new (string, object)[]
            {
                ("port.json", @"{ ""id"": ""alfa"", ""name"": ""Alfa"", ""version"": ""1.1.0"", ""type"": ""update"", ""base"": ""1.0.0"" }"),
                ("bin/dati.txt", "1.1.0"),
            });
            var (plan, a) = r.Read(upd, Sha256Text.OfFile(upd), null);
            Assert.True(plan.IsUpdate);
            Assert.Equal("1.1.0", plan.Version);
            Assert.DoesNotContain(plan.Warnings, w => w.Contains("sconosciuta"));
            var prop = r.Propose(plan, r.UpdateTarget(a.Manifest, null)?.Id, a);
            Assert.Same(p, prop.Existing);
            Assert.Equal(PortMatch.Update, prop.Match);
            Import(r, upd);
            Assert.Equal("1.1.0", p.Version);
            Assert.Contains("1.1.0", File.ReadAllText(Path.Combine(r.BinOf(p), "version.ini")));
            Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(r.BinOf(p), "dati.txt")));
        }

        // A new port registers under the manifest's id, a one-number version is a version, and the
        // contract and engine path are read as packages write them.
        [Fact]
        public void A_new_port_registers_under_its_manifest_id_with_a_one_number_version()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("pacchetto.zip", new (string, object)[]
            {
                ("Port/port.json", @"{ ""id"": ""collaudo-alfa"", ""name"": ""Alfa"", ""version"": ""v5"", ""type"": ""full"", ""engine"": ""bin/larp.exe"", ""contract"": ""Larp"" }"),
                ("Port/bin/larp.exe", LarpLike("alfa")),
            });
            var (plan, a) = r.Read(zip, Sha256Text.OfFile(zip), null);
            Assert.Equal("5", plan.Version);
            var prop = r.Propose(plan, null, a);
            Assert.Equal("collaudoalfa", prop.Id);
            Assert.Equal(Contract.Larp, prop.Contract);
            var (p, _) = Import(r, zip);
            Assert.Equal("collaudoalfa", p.Id);
            Assert.Equal("5", p.Version);
        }

        [Fact]
        public void A_manifest_is_read_as_packages_write_it()
        {
            var m = PortCatalog.ParseManifest(@"{ ""contract"": ""CUSTOM"", ""engine"": ""bin/vodka.exe"", ""version"": "" v5 "" }", "port.json");
            Assert.Equal(Contract.Custom, m.Contract);
            Assert.Equal("vodka.exe", m.Engine);
            Assert.Equal("5", m.Version);
            // a version that is not one is absent, the rest of the manifest stays valid
            var dirty = PortCatalog.ParseManifest(@"{ ""contract"": ""Larp"", ""version"": ""2.1abc"" }", "port.json");
            Assert.Equal(Contract.Larp, dirty.Contract);
            Assert.Null(dirty.Version);
        }

        // The repository its updates come from, however the package spells it; a wrong value is ignored.
        [Theory]
        [InlineData(@"{ ""repository"": ""autore/mio-port"" }", "autore/mio-port")]
        [InlineData(@"{ ""repo"": ""https://github.com/autore/mio-port"" }", "autore/mio-port")]
        [InlineData(@"{ ""github"": ""autore/mio-port.git"" }", "autore/mio-port")]
        [InlineData(@"{ ""updates"": ""https://github.com/autore/mio-port/releases"" }", "autore/mio-port")]
        [InlineData(@"{ ""homepage"": ""https://github.com/autore/mio-port"" }", "autore/mio-port")]
        [InlineData(@"{ ""repository"": ""non un repository"", ""homepage"": ""https://github.com/autore/mio-port"" }", "autore/mio-port")]
        [InlineData(@"{ ""repository"": ""https://example.com/autore/mio-port"" }", null)]
        [InlineData(@"{ ""homepage"": ""https://example.com/mio-port"" }", null)]
        [InlineData(@"{ }", null)]
        public void The_manifest_names_the_repository_its_updates_come_from(string json, string expected)
        {
            Assert.Equal(expected, PortCatalog.ParseManifest(json, "port.json").UpdateRepository);
        }

        // Installing a package that declares its repository links the port to it for good: the next versions
        // come from its GitHub releases, with no ZIP picked by hand. An association already made stays.
        [Fact]
        public void Installing_a_package_that_declares_its_repository_links_the_port_to_it()
        {
            using (var f = new Fixture())
            {
                var r = Registry(f);
                string Zip(string file, string version, string extra) => f.Zip(file, new (string, object)[]
                {
                    ("A/bin/larp.exe", LarpLike("alfa")), ("A/bin/version.ini", "version = " + version + "\n"),
                    ("A/port.json", @"{ ""id"": ""collaudo-alfa"", ""name"": ""Collaudo Alfa"", ""version"": """ + version + @""", ""type"": ""full"", ""contract"": ""larp""" + extra + " }"),
                });
                var (p, _) = Import(r, Zip("Alfa-1.0.0.zip", "1.0.0", @", ""repository"": ""autore/collaudo-alfa"""));
                Assert.Equal("autore/collaudo-alfa", p.Release);
                Assert.Equal("autore/collaudo-alfa", new PortRegistry(f.Root).Load().Find(p.Id).Release);

                // a later package declaring another repository does not replace the association in place
                var (again, _) = Import(r, Zip("Alfa-1.1.0.zip", "1.1.0", @", ""homepage"": ""https://github.com/altro/collaudo-alfa"""), p.Id);
                Assert.Equal("autore/collaudo-alfa", again.Release);

                // nor does one declaring a value that names no repository: it installs, unlinked fields ignored
                var (third, _) = Import(r, Zip("Alfa-1.2.0.zip", "1.2.0", @", ""repository"": ""non valido!!"""), p.Id);
                Assert.Equal("autore/collaudo-alfa", third.Release);
                Assert.Equal("1.2.0", third.Version);
            }
        }

        // A homepage on github.com alone is enough to link a port installed from a ZIP or a folder.
        [Fact]
        public void A_github_homepage_links_the_port_at_install()
        {
            using (var f = new Fixture())
            {
                var r = Registry(f);
                var zip = f.Zip("Beta-1.0.0.zip", new (string, object)[]
                {
                    ("B/bin/larp.exe", LarpLike("beta")), ("B/bin/version.ini", "version = 1.0.0\n"),
                    ("B/port.json", @"{ ""id"": ""collaudo-beta"", ""name"": ""Collaudo Beta"", ""version"": ""1.0.0"", ""type"": ""full"", ""contract"": ""larp"", ""homepage"": ""https://github.com/autore/collaudo-beta"" }"),
                });
                var (p, _) = Import(r, zip);
                Assert.Equal("autore/collaudo-beta", p.Release);
            }
        }

        // Andrea's port: VODKA publishes a Windows ZIP beside a Linux archive, a setup program and the sums.
        // Only the ZIP is a package for this launcher, and an installed version nobody declared still gets
        // the latest release offered instead of no check at all.
        [Theory]
        [InlineData("0.7.0", true)]
        [InlineData("0.7.1", false)]
        [InlineData("sconosciuta", true)]
        [InlineData(null, true)]
        public void A_vodka_release_offers_its_windows_zip(string installed, bool available)
        {
            GhAsset A(string name) => new GhAsset { Name = name, Size = 10, Url = "https://github.com/skuza-oss/vodka/releases/download/v0.7.1/" + name, Digest = "sha256:" + new string('a', 64) };
            var rel = new GhRelease
            {
                Tag = "v0.7.1", Name = "v0.7.1",
                Assets = new List<GhAsset> { A("SHA256SUMS.txt"), A("vodka-linux-x86_64.tar.gz"), A("VODKA-Setup.exe"), A("vodka-win64.zip") },
            };
            var c = PortUpdates.Check(new PortEntry { Id = "vodka", Name = "VODKA", Family = "Vodka", Version = installed },
                "skuza-oss/vodka", new List<GhRelease> { rel }, null);
            Assert.Equal(available, c.Available);
            if (available) Assert.Equal("vodka-win64.zip", c.Asset.Asset.Name);
        }

        // The vodka family suggests its repository for a one-click link; it is never associated in silence.
        [Fact]
        public void The_vodka_family_suggests_its_repository()
        {
            Assert.Equal("skuza-oss/vodka", PortRegistry.SuggestedRepo(new PortEntry { Family = "Vodka" }));
            Assert.Equal("skuza-oss/vodka", PortRegistry.SuggestedRepo(new PortEntry { ProfileId = "vodka" }));
            Assert.Null(PortRegistry.SuggestedRepo(new PortEntry { Family = "Vodka", Release = "skuza-oss/vodka" }));
            Assert.Null(PortRegistry.SuggestedRepo(new PortEntry { Family = "LarpCity" }));
        }

        // The folder above the port's own, a folder beside bin\ taken as from a ZIP, and a packed name
        // with no random tag after the version.
        [Fact]
        public void A_folder_import_finds_the_port_inside_and_keeps_the_folders_beside_bin()
        {
            var f = new Fixture();
            var r = Registry(f);
            var parent = Path.Combine(f.Dir, "Scaricati");
            var src = Path.Combine(parent, "MioPort 2.0");
            Directory.CreateDirectory(Path.Combine(src, "bin"));
            Directory.CreateDirectory(Path.Combine(src, "extras"));
            Directory.CreateDirectory(Path.Combine(src, "UserData"));
            File.WriteAllBytes(Path.Combine(src, "bin", "larp.exe"), LarpLike("mio"));
            File.WriteAllText(Path.Combine(src, "bin", "version.ini"), "version = 2.0\nname = MioPort\n");
            File.WriteAllText(Path.Combine(src, "extras", "leggi.txt"), "extra");
            File.WriteAllText(Path.Combine(src, "UserData", "segreto.ini"), "x");
            var zip = r.PackFolder(parent);
            Assert.Equal("import-MioPort_2.0.zip", Path.GetFileName(zip));
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                var names = z.Entries.Select(e => e.FullName).ToList();
                Assert.Contains("MioPort 2.0/extras/leggi.txt", names);
                Assert.DoesNotContain(names, n => n.Contains("segreto"));
            }
            var (p, _) = Import(r, zip);
            Assert.Equal("2.0", p.Version);
            Assert.Equal("extra", File.ReadAllText(Path.Combine(r.RootOf(p), "extras", "leggi.txt")));
            r.CleanPacked();
            Assert.False(File.Exists(zip));

            // an engine under bin\x64\ is a program, for the folder check at least
            var x64 = Path.Combine(f.Dir, "PortX64");
            Directory.CreateDirectory(Path.Combine(x64, "bin", "x64"));
            File.WriteAllBytes(Path.Combine(x64, "bin", "x64", "larp.exe"), LarpLike("x64"));
            var packed = r.PackFolder(x64);
            Assert.True(File.Exists(packed));
            r.CleanPacked();
            Assert.False(File.Exists(packed));
        }

        [Fact]
        public void A_runtime_already_on_disk_is_imported_through_the_same_checks()
        {
            var f = new Fixture();
            var r = Registry(f);
            var src = Path.Combine(f.Dir, "LarpCity 1.2.0");
            Directory.CreateDirectory(Path.Combine(src, "bin", "fsr"));
            File.WriteAllBytes(Path.Combine(src, "bin", "larp.exe"), LarpLike("city"));
            File.WriteAllText(Path.Combine(src, "bin", "version.ini"), "version = 1.2.0\nname = LarpCity\n");
            File.WriteAllText(Path.Combine(src, "bin", "fsr", "loader.dll"), "fsr");
            File.WriteAllText(Path.Combine(src, "options.ini"), "frame_rate = 60\n");
            // what is not the engine stays where it is
            Directory.CreateDirectory(Path.Combine(src, "UserData")); File.WriteAllText(Path.Combine(src, "UserData", "segreto.ini"), "x");
            Directory.CreateDirectory(Path.Combine(src, "Game")); File.WriteAllText(Path.Combine(src, "Game", "MicrosoftGame.Config"), "<Game/>");
            var zip = r.PackFolder(src);
            Assert.StartsWith(Path.Combine(f.Root, "UserData", "updates"), zip);
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                var names = z.Entries.Select(e => e.FullName).OrderBy(x => x).ToList();
                Assert.Equal(new[] { "LarpCity 1.2.0/bin/fsr/loader.dll", "LarpCity 1.2.0/bin/larp.exe", "LarpCity 1.2.0/bin/version.ini", "LarpCity 1.2.0/options.ini" }, names);
            }
            var (p, _) = Import(r, zip);
            Assert.Equal("LarpCity", p.Name); Assert.Equal("1.2.0", p.Version);
            Assert.Equal("LarpCity", p.Family); Assert.Equal("larp", p.ProfileId);
            Assert.Contains("non verificato", p.FamilySource);
            Assert.True(File.Exists(Path.Combine(r.BinOf(p), "fsr", "loader.dll")));
            Assert.True(File.Exists(Path.Combine(src, "bin", "larp.exe")));          // the source folder is untouched
            r.CleanPacked();
            Assert.False(File.Exists(zip));

            // the launcher's own folder, or one without an engine, is refused
            Assert.Throws<PackageException>(() => r.PackFolder(f.Root));
            var empty = Path.Combine(f.Dir, "vuota"); Directory.CreateDirectory(empty); File.WriteAllText(Path.Combine(empty, "note.txt"), "x");
            Assert.Throws<PackageException>(() => r.PackFolder(empty));
        }
        // The chip in Gestione port: a local import says so, also for ports installed before the label
        // existed (registry still "sconosciuta", no GitHub repository associated). A download without a
        // published hash is said plainly, never as an alarm and never as a local import.
        [Theory]
        [InlineData("locale", null, false, "Importato da te da questo PC")]
        [InlineData("sconosciuta", null, false, "Importato da te da questo PC")]
        [InlineData("sconosciuta", "owner/repo", false, "Scaricato da GitHub, origine non verificata automaticamente")]
        [InlineData("ufficiale", null, false, "Build ufficiale riconosciuta")]
        [InlineData("pubblicato", "owner/repo", false, "SHA-256 uguale a quello pubblicato")]
        [InlineData(null, null, true, "Incluso nel pacchetto del launcher")]
        [InlineData(null, null, false, "Origine non registrata")]
        public void The_provenance_chip_says_where_the_port_came_from(string stored, string release, bool builtin, string expected)
        {
            Assert.Equal(expected, ProvenanceText.Of(stored, release, builtin));
        }

        // What the launcher downloaded itself (UserData\downloads) is not a local import, even when GitHub
        // published no checksum for it; the same file chosen by hand elsewhere is.
        [Fact]
        public void A_downloaded_package_without_a_published_hash_is_not_a_local_import()
        {
            var f = new Fixture();
            var r = Registry(f);
            var zip = f.Zip("pacchetto.zip", new (string, object)[] { ("Port/bin/larp.exe", LarpLike("x")), ("Port/bin/version.ini", "version = 1.0.0\n") });
            var downloaded = Path.Combine(f.Root, "UserData", "downloads", "owner_repo", "pacchetto.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(downloaded));
            File.Copy(zip, downloaded);
            var (_, a) = r.Read(downloaded, Sha256Text.OfFile(downloaded), null);
            Assert.Equal(Provenance.Unknown, a.Provenance);
            var (_, local) = r.Read(zip, Sha256Text.OfFile(zip), null);
            Assert.Equal(Provenance.Local, local.Provenance);
        }

        // The engine program's resource version fills only a plan that declares none: manifest, version.ini
        // and the file name all win over it, and the "no version declared" warning goes away with it.
        [Fact]
        public void The_pe_version_is_only_the_last_resort()
        {
            var analysis = new PortAnalysis { PeVersion = "3.4.5.6" };
            var plan = new PackagePlan { EngineName = "larp.exe" };
            plan.Warnings.Add("Il pacchetto non dichiara la sua versione: viene installato senza versione dichiarata.");
            PortRegistry.ApplyPeVersion(plan, analysis);
            Assert.Equal("3.4.5.6", plan.Version);
            Assert.Contains("risorse del programma", plan.VersionSource);
            Assert.Empty(plan.Warnings);

            var declared = new PackagePlan { EngineName = "larp.exe", Version = "5", VersionSource = "nome del file" };
            PortRegistry.ApplyPeVersion(declared, analysis);
            Assert.Equal("5", declared.Version);
            Assert.Equal("nome del file", declared.VersionSource);
        }

    }
}
