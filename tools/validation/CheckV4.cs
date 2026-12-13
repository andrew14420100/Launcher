using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using GimzzyLauncher;
using GimzzyLauncher.Packaging;
using GimzzyFix;
class CheckV4
{
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        Console.WriteLine("OK " + label);
    }

    static int Main(string[] args)
    {
        string zip = args[0], root = args[1];
        const string expected = "557515531dfead1b4f31aa9c9c2bbf890ce010276a8481dc8a60815eca576978";
        Check(Sha256Text.OfFile(zip) == expected, "complete ZIP SHA-256");
        using (var z = PackageInstaller.OpenZip(zip))
        {
            var plan = PackageInstaller.Prepare("renamed.zip", z, expected);
            Check(plan.Version == "4.0.0" && plan.VersionSource.Contains("larp.exe"), "V4 recognized from binary in renamed ZIP");
            Check(plan.Notes[0].StartsWith("GIMZZY larp V4.0.0") && plan.NotesSource.Contains("verificato"), "V4 release notes from the verified ZIP");
            plan = PackageInstaller.Prepare("renamed.zip", z);
            Check(plan.Notes[0].StartsWith("GIMZZY larp 3.0.0") && plan.Warnings.Exists(w => w.Contains("intestate")), "mismatching embedded notes flagged without hash binding");
        }
        var futureBytes = Encoding.ASCII.GetBytes("noiseGimzzyLarpSrcV12.7.11-beta.2\\crates\\larp-core\0rest");
        using (var future = new MemoryStream(futureBytes))
            Check(PackageInspector.EmbeddedVersion(future) == "12.7.11-beta.2", "future prerelease marker");
        using (var unknown = new MemoryStream(Encoding.ASCII.GetBytes("MZGIMZZY build0.1.0 DLC 4.0.0")))
            Check(PackageInspector.EmbeddedVersion(unknown) == null, "unrelated version strings rejected");
        var source = Path.Combine(root, "source-version-fixture");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Cargo.toml"), "version = \"0.1.0\"\n");
        Check(FixSystem.SourceVersion(source) == "0.1.0", "legacy source package version");
        File.WriteAllText(Path.Combine(source, "README.md"), "# GIMZZY larp V12.3\n");
        Check(FixSystem.SourceVersion(source) == "12.3.0", "source release heading takes precedence over Cargo version");
        if (args.Length > 2) Check(FixSystem.SourceVersion(args[2]) == "4.0.0", "verified V4 sources recognized as V4");
        var cfg = new Config();
        cfg.SetFlag("fix_ps5-prompts", true);
        var prompts = new System.Collections.Generic.Dictionary<string, string>();
        FixSwitches.AddEnv(cfg, prompts, "4.0.0");
        Check(prompts["LARP_KEY_ICONS"] == "playstation" && !prompts.ContainsKey("LARP_PROMPTS"), "V4 PlayStation prompts use native startup setting");
        cfg.SetFlag("fix_ps5-prompts", false);
        prompts.Clear();
        FixSwitches.AddEnv(cfg, prompts, "4.0.0");
        Check(prompts["LARP_KEY_ICONS"] == "off", "V4 Xbox prompts available when PlayStation is disabled");
        cfg.SetFlag("fix_ps5-prompts", true);
        prompts.Clear();
        FixSwitches.AddEnv(cfg, prompts, "3.0.0");
        Check(prompts["LARP_PROMPTS"] == "playstation" && !prompts.ContainsKey("LARP_KEY_ICONS"), "legacy PlayStation prompts preserved");
        var layout = new InstallLayout(root);
        var keep = new[] { "UserData/Salvataggi/save", "UserData/data/settings.ini", "cache/shaders/file", "bin/bindings.ini", "bin/extra-env.txt", "bin/mfg/user-add-on", "Game/file", "UserData/launcher.ini" };
        foreach (var name in keep)
        {
            string path = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, name);
        }
        File.WriteAllText(Path.Combine(layout.Bin, "larp.exe"), "old");
        File.WriteAllText(Path.Combine(layout.Bin, "version.ini"), "version = 3.0.0\n");
        File.WriteAllText(Path.Combine(root, "options.ini"), "frame_rate = 144\nkeyboard = off\n");
        File.WriteAllText(Path.Combine(root, "CHANGES.txt"), "Old changelog");
        try { PackageInstaller.Install(zip, new string('1', 64), layout, () => false); throw new Exception("accepted incorrect hash"); }
        catch (PackageException e) { Check(e.Kind == ProblemKind.Integrity && File.ReadAllText(Path.Combine(layout.Bin, "larp.exe")) == "old", "bad hash rejected before swapping bin"); }
        var result = PackageInstaller.Install(zip, expected, layout, () => false);
        Check(result.Version == "4.0.0" && File.ReadAllText(Path.Combine(result.BackupDir, "bin", "larp.exe")) == "old", "real ZIP installed and old bin backed up");
        var larp = Path.Combine(layout.Bin, "larp.exe");
        Check(EngineInfo.Read(larp).Version == "4.0.0", "engine and fix subsystem recognize V4 without running it");
        Check(File.ReadAllText(Path.Combine(root, "CHANGES.txt")).StartsWith("GIMZZY larp V4.0.0"), "Novità opens the imported release notes");
        foreach (var name in keep) Check(File.ReadAllText(Path.Combine(root, name)) == name, "preserved fixture " + name);
        var options = new IniFile(layout.OptionsIni);
        Check(Options.Validate(options, "4.0.0") == null && Options.Validate(options, "3.0.0") != null, "144 FPS accepted for compatible engine only");
        options.Set("frame_rate", "145");
        Check(Options.Validate(options, "4.0.0") != null, "out-of-range FPS rejected");
        options.Set("frame_rate", "default");
        Check(Options.Validate(options, "4.0.0") == null && !Runner.BuildEnv(new Config(), options, "default").ContainsKey("LARP_FRAME_RATE"), "F10 retains control when selected");
        var older = Path.Combine(root, "older.exe");
        File.WriteAllText(older, "MZGIMZZY build GIMZZY-FIXES/1;ver=0.1.0;END\0");
        try { FixSystem.Install(new FixHome(root), older, "0.1.0", "test"); throw new Exception("old fix accepted"); }
        catch (InvalidOperationException e) { Check(e.Message.Contains("4.0.0") && EngineInfo.Read(larp).Version == "4.0.0", "old fix build refused before touching V4"); }
        File.WriteAllText(Path.Combine(layout.Bin, "version.ini"), "version = sconosciuta");
        Check(PackageInstaller.InstalledVersion(layout) == "4.0.0", "older unknown version records resolve from binary");
        PackageInstaller.Restore(result.BackupDir, layout);
        Check(PackageInstaller.InstalledVersion(layout) == "3.0.0" && File.ReadAllText(Path.Combine(root, "CHANGES.txt")) == "Old changelog", "rollback restores engine and notes");
        return 0;
    }
}
