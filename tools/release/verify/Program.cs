using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;

// Uso: ReleaseVerify <launcher-update.json> <launcher-update.json.sig> <zip leggero> <zip FULL> [--public-key <pem>]
// Collauda la release con lo stesso codice che il launcher usa sul PC dell'utente; esce con 0 solo se
// tutto è corretto. --public-key serve solo alla CI, che firma con una chiave di prova usa e getta:
// in release la firma è verificata con la chiave compilata nel launcher.
static class Program
{
    static int failures;
    static UpdateSource source = UpdateSource.GitHub();

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok      " : "  ERRORE  ") + what);
        if (!ok) failures++;
    }

    static int Main(string[] args)
    {
        int k = Array.IndexOf(args, "--public-key");
        if (k >= 0)
        {
            using (var rsa = System.Security.Cryptography.RSA.Create()) { rsa.ImportFromPem(File.ReadAllText(args[k + 1])); source.Keys = new[] { rsa.ExportParameters(false) }; }
            Console.WriteLine("Chiave di prova: " + args[k + 1]);
            args = args.Where((a, i) => i != k && i != k + 1).ToArray();
        }
        if (args.Length != 4) { Console.Error.WriteLine("uso: ReleaseVerify <manifest.json> <manifest.json.sig> <zip leggero> <zip FULL> [--public-key <pem>]"); return 2; }
        var tmp = Path.Combine(Path.GetTempPath(), "gimzzy-release-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var m = Light(args[0], args[1], args[2], tmp);
            Full(args[3], args[2], m, tmp);
        }
        catch (Exception e) { Console.Error.WriteLine("  ERRORE  " + e.GetType().Name + ": " + e.Message); failures++; }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Console.WriteLine(failures == 0 ? "Release valida." : "Release NON valida: " + failures + " controlli falliti.");
        return failures == 0 ? 0 : 1;
    }

    // The package the automatic update downloads.
    static LauncherManifest Light(string manifest, string sig, string zipPath, string tmp)
    {
        Console.WriteLine("Pacchetto leggero (aggiornamento automatico)");
        var m = ManifestCheck.Verify(File.ReadAllBytes(manifest), File.ReadAllBytes(sig), source);
        Check(true, "firma del manifesto valida, versione " + m.Version + ", canale " + m.Channel);
        var zip = new FileInfo(zipPath);
        Check(zip.Name == m.Asset.Name && m.Asset.Url.EndsWith("/" + zip.Name, StringComparison.Ordinal), "il manifesto punta al pacchetto leggero (" + m.Asset.Name + ")");
        Check(!m.Asset.Name.Contains("FULL"), "l'aggiornamento automatico non scarica il pacchetto completo");
        Check(zip.Length == m.Asset.Size && zip.Length < 5L << 20, "dimensione " + zip.Length.ToString("N0") + " byte, uguale al manifesto");
        Check(Sha256Text.Same(Sha256Text.OfFile(zip.FullName), m.Asset.Sha256), "SHA-256 uguale al manifesto");
        var staged = new SelfUpdater(Path.Combine(tmp, "stage-root"), "0.0.0", source).Stage(zip.FullName, m);
        Check(true, "contenuto accettato dal launcher: " + string.Join(", ", Directory.GetFiles(staged).Select(Path.GetFileName).OrderBy(x => x)));
        return m;
    }

    static void Full(string fullPath, string lightPath, LauncherManifest m, string tmp)
    {
        Console.WriteLine("Pacchetto completo (nuove installazioni)");
        var full = new FileInfo(fullPath);
        Check(full.Name == "GIMZZY-Launcher-" + m.Version + "-FULL-win-x64.zip", "nome " + full.Name);

        // Same programs, byte for byte, as the light package.
        Dictionary<string, string> lightExe;
        using (var z = ZipFile.OpenRead(lightPath)) lightExe = z.Entries.Where(e => e.Name.EndsWith(".exe")).ToDictionary(e => e.Name, e => Hash(e));
        PackagePlan plan; Dictionary<string, string> fullExe;
        using (var z = PackageInstaller.OpenZip(full.FullName))
        {
            plan = PackageInstaller.Prepare(full.FullName, z);   // every safety check of the engine importer
            fullExe = z.Entries.Where(e => e.FullName.Count(c => c == '/') == 1 && e.Name.EndsWith(".exe")).ToDictionary(e => e.Name, e => Hash(e));
            var names = z.Entries.Select(e => e.FullName).ToList();
            var bad = names.Where(n => Regex.IsMatch(n, @"(^|/)(UserData|cache)(/|$)|\.(sav|pem|key|pfx|rpf|xvd|xvc|msixvc)$", RegexOptions.IgnoreCase)).ToList();
            Check(bad.Count == 0, "nessun salvataggio, cache, chiave o file di gioco" + (bad.Count > 0 ? ": " + string.Join(", ", bad.Take(5)) : ""));
            Check(names.Where(n => n.Contains("/Game/") && !n.EndsWith("/")).All(n => n.EndsWith("/Game/LEGGIMI.txt")), "cartella Game vuota (solo LEGGIMI.txt)");
        }
        Check(lightExe.Count == 3 && lightExe.All(kv => fullExe.TryGetValue(kv.Key, out var h) && h == kv.Value), "i tre programmi sono identici a quelli del pacchetto leggero");
        Check(plan.RootPrefix == "GIMZZY Launcher/" && plan.BinFiles.Count > 100, "struttura riconosciuta dall'importatore: cartella '" + plan.RootPrefix + "', " + plan.BinFiles.Count + " file del motore, versione " + plan.Version);

        // Fresh install: extract exactly as a user would, then check what the launcher checks.
        var install = Path.Combine(tmp, "Disco D", "Giochi", "Nuova installazione");
        SafeZip.ExtractAll(full.FullName, install);
        var root = Path.Combine(install, "GIMZZY Launcher");
        foreach (var f in new[] { "GIMZZY Launcher.exe", "GIMZZY Updater.exe", "APPLICA-FIX.exe", "options.ini", "bin/larp.exe", "bin/version.ini", "bin/manifest.sha256", "source/gimzzy-larp-src.zip", "Game/LEGGIMI.txt", "LICENSE.txt" })
            Check(File.Exists(Path.Combine(root, f)), "installazione da zero: " + f);
        Check(!Directory.Exists(Path.Combine(root, "UserData")) && !Directory.Exists(Path.Combine(root, "cache")), "nessun dato utente preinstallato");
        int listed = 0, wrong = 0;
        foreach (var line in File.ReadAllLines(Path.Combine(root, "bin", "manifest.sha256")).Where(l => l.Length > 66))
        {
            listed++;
            var file = Path.Combine(root, "bin", line.Substring(66).Replace('\\', Path.DirectorySeparatorChar));
            if (!File.Exists(file) || !Sha256Text.Same(Sha256Text.OfFile(file), line.Substring(0, 64))) { wrong++; Console.WriteLine("            " + line.Substring(66)); }
        }
        var onDisk = Directory.GetFiles(Path.Combine(root, "bin"), "*", SearchOption.AllDirectories).Length - 1;
        Check(wrong == 0 && listed == onDisk, "bin\\manifest.sha256: " + listed + " file, tutti presenti e integri");
        var engine = PackageInstaller.InstalledVersion(new InstallLayout(root));
        Check(!string.IsNullOrEmpty(engine), "versione del motore installato: " + engine);

        // A player uses it: saves, settings, shader cache, own options.
        var L = new InstallLayout(root);
        Write(root, "UserData/launcher.ini", "game_dir = E:\\Giochi\\Contenuto\n");
        Write(root, "UserData/Salvataggi/Principale/slot1.sav", "progressi");
        Write(root, "UserData/data/7952987A/settings.ini", "upscaler = dlss\n");
        Write(root, "UserData/Personalizzazione/personalizzazione.ini", "launcher_name = Mio\n");
        Write(root, "cache/pipelines/blob.bin", "shader compilato");
        Write(root, "Game/contenuto.bin", "contenuto dell'utente");
        File.WriteAllText(L.OptionsIni, File.ReadAllText(L.OptionsIni).Replace("frame_rate = 60", "frame_rate = 40"));
        var userBefore = UserState(root);

        // Automatic launcher update over this installation (the updater's real code, a stand-in for processes).
        var u = new SelfUpdater(root, "0.0.0", source);
        var staging = u.Stage(lightPath, m);
        var swapArgs = new SwapArgs { Root = root, Staging = staging, Pid = 0, From = "0.0.0", To = m.Version, LauncherName = LauncherFiles.Launcher };
        var code = Swap.Run(swapArgs, new HealthyHost(), s => { });
        Check(code == 0, "aggiornamento del launcher completato (codice " + code + ")");
        Check(lightExe.All(kv => Sha256Text.Same(Sha256Text.OfFile(Path.Combine(root, kv.Key)), kv.Value)), "programmi sostituiti con quelli del pacchetto leggero");
        Check(SameState(userBefore, UserState(root)), "salvataggi, impostazioni, cache shader, Game e options.ini intatti dopo l'aggiornamento del launcher");

        // Reinstalling the engine from the full package itself: the importer must keep everything of the user's.
        var r = PackageInstaller.Install(full.FullName, Sha256Text.OfFile(full.FullName), L, () => false);
        Check(r.Version == engine, "pacchetto completo importato come pacchetto del motore senza modifiche (" + r.PreviousVersion + " -> " + r.Version + ")");
        Check(SameState(userBefore, UserState(root)), "salvataggi, impostazioni, cache shader, Game e options.ini intatti dopo l'importazione");
        Check(File.ReadAllText(L.OptionsIni).Contains("frame_rate = 40"), "valore scelto dall'utente in options.ini conservato");
    }

    sealed class HealthyHost : ISwapHost
    {
        public bool WaitForExit(int pid, TimeSpan timeout) => true;
        public bool StartAndConfirm(string exe, string healthFile, string expectVersion, TimeSpan timeout, out string why) { Swap.ReportHealthy(healthFile, expectVersion); why = null; return true; }
        public void Start(string exe, string args) { }
    }

    static string Hash(ZipArchiveEntry e)
    {
        using (var s = e.Open()) using (var sha = System.Security.Cryptography.SHA256.Create()) return Sha256Text.ToHex(sha.ComputeHash(s));
    }

    static void Write(string root, string rel, string text)
    {
        var p = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        File.WriteAllText(p, text);
    }

    // The user's things: everything under UserData (minus the launcher's own update and backup folders), cache, Game, options.ini.
    static Dictionary<string, string> UserState(string root)
    {
        var d = new Dictionary<string, string>();
        foreach (var top in new[] { "UserData", "cache", "Game" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (Regex.IsMatch(rel, "^UserData/(backups|updates|launcher-update|launcher-backups|logs)/")) continue;
                d[rel] = Sha256Text.OfFile(f);
            }
        }
        d["options.ini"] = Sha256Text.OfFile(Path.Combine(root, "options.ini"));
        return d;
    }

    static bool SameState(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}
