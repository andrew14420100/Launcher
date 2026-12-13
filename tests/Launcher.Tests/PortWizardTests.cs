using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // The guided setup of an unknown port: its answers give a description the launcher accepts, and a profile that
    // recognises the same package next time.
    public class PortWizardTests
    {
        static readonly string[] Bin = { "vodka.exe", "tools/crashpad.exe", "vodka-runtime.dll", "SDL3.dll", "vodka.ini", "readme.txt", "saves/.keep", "port.json" };

        [Fact]
        public void The_package_offers_programs_settings_and_save_folders()
        {
            Assert.Equal(new[] { "vodka.exe", "tools/crashpad.exe" }, PortWizard.Programs(Bin));
            Assert.Equal(new[] { "vodka.ini" }, PortWizard.ConfigFiles(Bin));
            Assert.Equal("saves", PortWizard.SaveFolders(Bin).First());
            Assert.Equal(new[] { "SDL3.dll", "vodka-runtime.dll" }, PortWizard.Marks(Bin, "vodka.exe"));
            Assert.Equal(new[] { "--game", "C:\\Giochi\\gioco.exe", "--fast" }, PortWizard.SplitArgs("--game \"C:\\Giochi\\gioco.exe\"\n--fast"));
        }

        [Fact]
        public void The_answers_become_a_description_the_launcher_accepts()
        {
            var spec = PortWizard.Build(new WizardChoices
            {
                Exe = "vodka.exe", Args = new List<string> { "--game", "{game_exe}" }, Config = new List<string> { "vodka.ini" },
                SavesKind = "package", SavesPath = "saves", SaveFormat = "Vodka 1", TrialArgs = "--version", TrialExpect = "Vodka",
            });
            Assert.Equal("bin/vodka.exe", spec.Exe);
            Assert.Equal("{bin_dir}/saves", spec.Saves);
            Assert.Equal("vodka-1", spec.SaveFormat);
            Assert.Equal(new[] { "bin/vodka.ini" }, spec.Config);
            Assert.Equal("run", spec.Verify.Single().Op);
            Assert.Empty(RuntimePolicy.Validate(spec));
            Assert.Contains(RuntimePolicy.ConsentItems(spec), i => i.Contains("--version"));

            var outside = PortWizard.Build(new WizardChoices { Exe = "vodka.exe", SavesKind = "folder", SavesPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "VodkaSaves")) });
            Assert.Single(outside.Allowed);
            Assert.NotEmpty(RuntimePolicy.ConsentItems(outside));

            Assert.Throws<InvalidDataException>(() => PortWizard.Build(new WizardChoices { Exe = "../evil.exe" }));
            Assert.Throws<InvalidDataException>(() => PortWizard.Build(new WizardChoices { Exe = "vodka.exe", Args = new List<string> { "{home}" } }));
            Assert.Throws<InvalidDataException>(() => PortWizard.Build(new WizardChoices { Exe = "vodka.exe", SavesKind = "folder", SavesPath = "relativa" }));
        }

        [Fact]
        public void The_saved_profile_recognises_the_same_package_and_round_trips()
        {
            var spec = PortWizard.Build(new WizardChoices { Exe = "vodka.exe", Args = new List<string> { "--game", "{game_exe}" } });
            var json = PortWizard.ProfileJson(PortWizard.ProfileId("Vodka Port!"), "Vodka Port", null, "vodka.exe", PortWizard.Marks(Bin, "vodka.exe"), spec, "prova");
            Assert.DoesNotContain("null", json);
            var cat = new PortCatalog(); cat.AddJson(json, "file");
            var p = cat.Profiles.Single();
            Assert.Equal("utente-vodka-port", p.Id);
            Assert.True(p.Structural);
            Assert.Equal(Contract.Custom, p.Contract);
            Assert.Equal(new[] { "--game", "{game_exe}" }, p.Runtime.Args);
            Assert.Same(p, cat.Match("vodka.exe", Bin, null));
            Assert.Throws<InvalidDataException>(() => PortWizard.ProfileJson("utente-x", "X", null, "x.exe", new List<string>(), spec, null));
        }

        [Fact]
        public void Importing_a_profile_checks_it_and_never_replaces_one_silently()
        {
            var f = new Fixture();
            var dir = Path.Combine(f.Root, "profiles");
            var spec = PortWizard.Build(new WizardChoices { Exe = "vodka.exe" });
            var json = PortWizard.ProfileJson("utente-vodka", "Vodka", null, "vodka.exe", new List<string> { "vodka-runtime.dll" }, spec, null);
            var file = PortWizard.ImportProfile(json, dir, false);
            Assert.Equal(Path.Combine(dir, "utente-vodka.json"), file);
            Assert.Throws<IOException>(() => PortWizard.ImportProfile(json, dir, false));
            PortWizard.ImportProfile(json, dir, true);
            Assert.Throws<InvalidDataException>(() => PortWizard.ImportProfile(@"{ ""id"": ""utente-y"", ""engines"": [""y.exe""], ""files"": [""y.dll""], ""runtime"": { ""exe"": ""..\\y.exe"" } }", dir, false));
            Assert.Throws<InvalidDataException>(() => PortWizard.ImportProfile(@"{ ""id"": ""solo-nome"", ""family"": ""Nome"" }", dir, false));
            Assert.Single(Directory.GetFiles(dir));
        }
    }
}
