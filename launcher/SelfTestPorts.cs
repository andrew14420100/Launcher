// GIMZZY Launcher (unofficial) - self-test of ports with the real engine of the package: install as a second port, a failed
// update rolled back and checked file by file, a file held by another program, and the engine started again after each step.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public static partial class SelfTest
    {
        static void PortTests(string testRoot)
        {
            var root = Path.Combine(testRoot, "launcher con port");
            Directory.CreateDirectory(root);
            Func<string, string, bool, string> zip = (version, file, news) =>
            {
                var dir = Path.Combine(testRoot, "port " + version); var bin = Path.Combine(dir, "bin");
                Directory.CreateDirectory(bin);
                foreach (var f in Directory.GetFiles(P.Bin).Where(f => !Path.GetFileName(f).Equals("version.ini", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Equals("manifest.sha256", StringComparison.OrdinalIgnoreCase)))
                    File.Copy(f, Path.Combine(bin, Path.GetFileName(f)));
                File.WriteAllText(Path.Combine(bin, "version.ini"), "name = Port di prova\nversion = " + version + "\n");
                File.WriteAllText(Path.Combine(dir, "options.ini"), "frame_rate = 60\n");
                if (news) File.WriteAllText(Path.Combine(dir, "NOVITA.txt"), "novità " + version);
                var z = Path.Combine(testRoot, file); ZipFile.CreateFromDirectory(dir, z); return z;
            };
            Func<PortRegistry, string, (PortEntry, InstallResult)> put = (r, z) =>
            {
                var sha = Sha256Text.OfFile(z); PackagePlan plan;
                using (var a = PackageInstaller.OpenZip(z)) plan = PackageInstaller.Prepare(z, a, sha);
                return r.Install(z, sha, r.Propose(plan), null, null, () => false, null);
            };
            var reg = new PortRegistry(root).Load();
            var (port, _) = put(reg, zip("0.5.0", "port-0.5.0.zip", false));
            var exe = Path.Combine(reg.BinOf(port), port.Engine);
            var probe = PortRegistry.Probe(exe);
            Ok(port.Version == "0.5.0" && probe.ok, "port installato da ZIP accanto al motore del pacchetto e avviato", port.Name + " · " + probe.note);
            reg.Activate(port.Id);
            var save = Path.Combine(root, "UserData", "data", "7952987A", "saves", "slot1.sav"); Directory.CreateDirectory(Path.GetDirectoryName(save)); File.WriteAllText(save, "progressi");
            File.WriteAllText(Path.Combine(reg.RootOf(port), "options.ini"), "frame_rate = 30\n");
            var cache = Path.Combine(root, "cache", "ports", port.Id, "blob.bin"); Directory.CreateDirectory(Path.GetDirectoryName(cache)); File.WriteAllText(cache, "shader compilato");
            var all = FolderPrint.Of(root);

            // 1. The update fails half-way (a folder where the package puts a file): everything comes back, checked, and starts.
            var z060 = zip("0.6.0", "port-0.6.0.zip", true);
            var obstacle = Path.Combine(reg.RootOf(port), "NOVITA.txt"); Directory.CreateDirectory(obstacle);
            string msg = null; ProblemKind kind = ProblemKind.Integrity;
            try { put(reg, z060); } catch (PackageException e) { msg = e.Message; kind = e.Kind; }
            var diff = Differences(all);
            probe = PortRegistry.Probe(exe);
            Ok(kind == ProblemKind.Install && msg != null && msg.Contains("ripristinata e verificata") && diff.Count == 0, "aggiornamento fallito a metà: port ripristinato e verificato file per file", diff.Count == 0 ? msg?.Split('\n')[0] : string.Join("; ", diff.Take(5)));
            Ok(probe.ok && new PortRegistry(root).Load().Find(port.Id).Version == "0.5.0", "port ripristinato avviato di nuovo", probe.note);
            Directory.Delete(obstacle);

            // 2. A file of the engine held by another program: waited for, explained, nothing changed.
            var keep = FileLocks.Patience; FileLocks.Patience = TimeSpan.FromSeconds(3);
            try
            {
                msg = null;
                using (new FileStream(Path.Combine(reg.BinOf(port), "version.ini"), FileMode.Open, FileAccess.Read, FileShare.None))
                    try { put(new PortRegistry(root).Load(), z060); } catch (PackageException e) { msg = e.Message; kind = e.Kind; }
                diff = Differences(all);
                Ok(kind == ProblemKind.Locked && msg != null && msg.Contains("version.ini") && msg.Contains("questo launcher") && msg.Contains("Non è stato modificato nulla") && diff.Count == 0,
                    "file del port in uso: messaggio chiaro con il programma che lo tiene, nulla modificato", msg?.Split('\n')[0]);
                Ok(PortRegistry.Probe(exe).ok, "port avviato di nuovo dopo il file in uso");
            }
            finally { FileLocks.Patience = keep; }

            // 3. Held, then let go while the launcher waits: the update completes and the new version starts.
            var dll = Directory.GetFiles(reg.BinOf(port), "*.dll").FirstOrDefault() ?? exe;
            var held = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ => held.Dispose());
            var (now, _) = put(new PortRegistry(root).Load(), z060);
            release.Wait();
            probe = PortRegistry.Probe(Path.Combine(reg.BinOf(now), now.Engine));
            Ok(now.Version == "0.6.0" && probe.ok && File.ReadAllText(save) == "progressi" && File.ReadAllText(cache) == "shader compilato" && File.ReadAllText(Path.Combine(reg.RootOf(now), "options.ini")).StartsWith("frame_rate = 30"),
                "file liberato durante l'attesa: aggiornamento completato, salvataggi, opzioni e cache intatti", probe.note);
        }

        static System.Collections.Generic.List<string> Differences(FolderPrint before)
        {
            return before.Differences().Where(d => !d.Contains("ports.json") && !d.Contains(Path.DirectorySeparatorChar + "logs" + Path.DirectorySeparatorChar)
                && !d.Contains(Path.DirectorySeparatorChar + "backups" + Path.DirectorySeparatorChar) && !d.Contains(Path.DirectorySeparatorChar + "updates" + Path.DirectorySeparatorChar)).ToList();
        }
    }
}
