// Rehearsal <command> ...: what an installed launcher does, run from outside it so a script can watch every step.
//   handoff <root> <light zip> <version> <launcher pid> <pid file>
//                                     stage the update exactly as the launcher does after its download and signature check,
//                                     then start GIMZZY Updater.exe and write its pid to <pid file>. Run this with
//                                     Start-Process, not with its output captured: the updater inherits the console handles
//                                     and a captured pipe would stay open, holding the script, until the updater ends.
//   install-engine <root> <engine zip>                    import an engine package with the launcher's own installer
using System;
using System.Diagnostics;
using System.IO;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;

static class Rehearsal
{
    static int Main(string[] a)
    {
        try
        {
            switch (a.Length > 0 ? a[0] : "")
            {
                case "handoff": return HandOff(a[1], a[2], a[3], int.Parse(a[4]), a[5]);
                case "install-engine": return InstallEngine(a[1], a[2]);
                default: Console.Error.WriteLine("uso: handoff <root> <zip> <versione> <pid> | install-engine <root> <zip>"); return 2;
            }
        }
        catch (Exception e) { Console.Error.WriteLine("ERRORE: " + e); return 1; }
    }

    static int HandOff(string root, string zip, string version, int pid, string pidFile)
    {
        var installed = FileVersionInfo.GetVersionInfo(Path.Combine(root, LauncherFiles.Launcher)).ProductVersion;
        var m = new LauncherManifest
        {
            Schema = 1, Product = "gimzzy-launcher", Channel = "stable", Version = version,
            Asset = new LauncherAsset { Name = Path.GetFileName(zip), Sha256 = Sha256Text.OfFile(zip), Size = new FileInfo(zip).Length },
        };
        var lu = new SelfUpdater(root, installed);
        var staged = lu.Stage(zip, m);
        var psi = lu.HandOff(staged, m, pid, LauncherFiles.Launcher);
        using (var p = Process.Start(psi))
        {
            File.WriteAllText(pidFile, p.Id.ToString());
            Console.Error.WriteLine("updater avviato: " + installed + " -> " + version + ", " + psi.FileName + " " + psi.Arguments);
            // it waits for the launcher to close: ending now means it refused its arguments or could not start
            if (p.WaitForExit(3000)) Console.Error.WriteLine("ATTENZIONE: l'updater è già terminato, codice " + p.ExitCode);
        }
        return 0;
    }

    static int InstallEngine(string root, string zip)
    {
        var r = PackageInstaller.Install(zip, Sha256Text.OfFile(zip), new InstallLayout(root), () => false, log: Console.Error.WriteLine);
        Console.WriteLine("motore " + r.PreviousVersion + " -> " + r.Version + ", " + r.BinFiles + " file in bin");
        return 0;
    }
}
