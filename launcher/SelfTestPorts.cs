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

            // The rest goes through the same reading as the preview: manifest, structure, engine's imports.
            Func<PortRegistry, string, string, (PortEntry, InstallResult)> import = (r, z, forPort) =>
            {
                var sha = Sha256Text.OfFile(z);
                var (plan, an) = r.Read(z, sha, forPort);
                return r.Install(z, sha, r.Propose(plan, plan.IsUpdate ? r.UpdateTarget(an.Manifest, forPort)?.Id : forPort, an), null, null, () => false, null);
            };

            // 4. An incremental package with port.json: only the changed file, the base version checked, the engine starts.
            var upd = Path.Combine(testRoot, "aggiornamento 0.6.1"); Directory.CreateDirectory(Path.Combine(upd, "bin"));
            File.WriteAllText(Path.Combine(upd, "bin", "version.ini"), "name = Port di prova\nversion = 0.6.1\n");
            File.WriteAllText(Path.Combine(upd, "port.json"), "{\"schema\":1,\"id\":\"" + now.Id + "\",\"type\":\"update\",\"base\":\"0.6.0\",\"version\":\"0.6.1\",\"changelog\":\"correzioni\"}");
            var z061 = Path.Combine(testRoot, "port-0.6.1-update.zip"); ZipFile.CreateFromDirectory(upd, z061);
            reg = new PortRegistry(root).Load();
            var (p061, _) = import(reg, z061, null);
            probe = PortRegistry.Probe(Path.Combine(reg.BinOf(p061), p061.Engine));
            Ok(p061.Id == now.Id && p061.Version == "0.6.1" && p061.Kind == "update" && probe.ok && File.ReadAllText(save) == "progressi",
                "pacchetto UPDATE incrementale: 0.6.0 → 0.6.1, motore avviato, salvataggi intatti", probe.note);

            // 5. The same update again: its base is no longer installed, so it is refused and nothing changes.
            string why = null;
            try { import(new PortRegistry(root).Load(), z061, null); } catch (PackageException e) { why = e.Message; }
            Ok(why != null && new PortRegistry(root).Load().Find(now.Id).Version == "0.6.1", "UPDATE per una versione diversa da quella installata: rifiutato, nulla modificato", why?.Split('\n')[0]);

            // 6. Back to a kept version and forward again, each time started.
            reg = new PortRegistry(root).Load(); var cur = reg.Find(now.Id);
            var v060 = reg.Versions(cur).FirstOrDefault(v => !v.Current && v.Version == "0.6.0");
            if (v060 != null) reg.RestoreVersion(cur, v060.Dir);
            reg = new PortRegistry(root).Load(); cur = reg.Find(now.Id);
            bool back = cur.Version == "0.6.0" && PortRegistry.Probe(Path.Combine(reg.BinOf(cur), cur.Engine)).ok;
            var v061 = reg.Versions(cur).FirstOrDefault(v => !v.Current && v.Version == "0.6.1");
            if (v061 != null) reg.RestoreVersion(cur, v061.Dir);
            reg = new PortRegistry(root).Load(); cur = reg.Find(now.Id);
            probe = PortRegistry.Probe(Path.Combine(reg.BinOf(cur), cur.Engine));
            Ok(back && cur.Version == "0.6.1" && probe.ok && File.ReadAllText(save) == "progressi", "ripristino 0.6.1 → 0.6.0 → 0.6.1 dalle versioni conservate, motore avviato ogni volta", probe.note);

            // 7. A port from a folder, then switching between the two ports again and again.
            var folder = Path.Combine(testRoot, "port in cartella"); Directory.CreateDirectory(Path.Combine(folder, "bin"));
            foreach (var f in Directory.GetFiles(P.Bin).Where(f => !Path.GetFileName(f).Equals("version.ini", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Equals("manifest.sha256", StringComparison.OrdinalIgnoreCase)))
                File.Copy(f, Path.Combine(folder, "bin", Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(folder, "bin", "version.ini"), "name = Port da cartella\nversion = 2.0.0\n");
            reg = new PortRegistry(root).Load();
            var packed = reg.PackFolder(folder);
            var (fromDir, _) = import(reg, packed, null);
            reg.CleanPacked();
            bool switched = true;
            for (int i = 0; i < 6; i++)
            {
                var id = i % 2 == 0 ? fromDir.Id : now.Id;
                reg = new PortRegistry(root).Load(); reg.Activate(id);
                var act = new PortRegistry(root).Load().Active;
                switched &= act?.Id == id && PortRegistry.Probe(Path.Combine(reg.BinOf(act), act.Engine)).ok;
            }
            Ok(fromDir.Version == "2.0.0" && Directory.Exists(folder) && switched && File.ReadAllText(save) == "progressi",
                "port importato da cartella (originale intatto) e 6 cambi di port, motore avviato ogni volta", fromDir.Display);

            // 8. A damaged archive: refused before anything is written.
            var broken = Path.Combine(testRoot, "port-rotto.zip");
            var bytes = File.ReadAllBytes(z060); File.WriteAllBytes(broken, bytes.Take(bytes.Length / 2).ToArray());
            var before = FolderPrint.Of(root); why = null;
            try { import(new PortRegistry(root).Load(), broken, null); } catch (Exception e) when (e is PackageException || e is InvalidDataException || e is IOException) { why = e.Message; }
            Ok(why != null && before.Differences().Count == 0, "archivio danneggiato: rifiutato, nulla modificato", why?.Split('\n')[0]);

            // 9. The engine's own imports read from its header: none missing with the package's bin, the removed one named.
            var lean = Path.Combine(testRoot, "senza dipendenza"); Directory.CreateDirectory(Path.Combine(lean, "bin"));
            string dropped = null;
            foreach (var f in Directory.GetFiles(P.Bin))
            {
                var n = Path.GetFileName(f);
                if (dropped == null && n.Equals("SDL3.dll", StringComparison.OrdinalIgnoreCase)) { dropped = n; continue; }
                File.Copy(f, Path.Combine(lean, "bin", n));
            }
            var zl = Path.Combine(testRoot, "port-senza-dipendenza.zip"); ZipFile.CreateFromDirectory(lean, zl);
            reg = new PortRegistry(root).Load();
            var (_, full) = reg.Read(z060, Sha256Text.OfFile(z060), null);
            var (_, missing) = reg.Read(zl, Sha256Text.OfFile(zl), null);
            Ok(full.MissingDependencies.Count == 0 && (dropped == null || missing.MissingDependencies.Contains(dropped, StringComparer.OrdinalIgnoreCase)) && full.Arch == "x64",
                "dipendenze lette dal motore reale: nessuna mancante; " + (dropped ?? "SDL3.dll (assente nel pacchetto)") + " tolta e segnalata", "architettura " + full.Arch + ", importa " + string.Join(", ", full.Imports.Take(8)));
        }

        static System.Collections.Generic.List<string> Differences(FolderPrint before)
        {
            return before.Differences().Where(d => !d.Contains("ports.json") && !d.Contains(Path.DirectorySeparatorChar + "logs" + Path.DirectorySeparatorChar)
                && !d.Contains(Path.DirectorySeparatorChar + "backups" + Path.DirectorySeparatorChar) && !d.Contains(Path.DirectorySeparatorChar + "updates" + Path.DirectorySeparatorChar)).ToList();
        }
    }
}
