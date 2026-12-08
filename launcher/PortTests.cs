using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher
{
    internal static class PortTests
    {
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Attesa eccezione " + typeof(T).Name);
        }

        static void Archive(string file, string special = null, int attributes = 0, bool bomb = false)
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                var executable = zip.CreateEntry("port.exe");
                byte[] pe = new byte[128];
                pe[0] = 0x4d; pe[1] = 0x5a; pe[60] = 64; pe[64] = 0x50; pe[65] = 0x45;
                pe[68] = 0x64; pe[69] = 0x86;
                using (var stream = executable.Open()) stream.Write(pe, 0, pe.Length);
                if (special != null) zip.CreateEntry(special).ExternalAttributes = attributes;
                if (bomb) using (var stream = zip.CreateEntry("large").Open())
                {
                    var bytes = new byte[3 * 1024 * 1024];
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
        }

        public static int Run(string result, string gimzzyZip = null, string installedPorts = null)
        {
            var root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(result)), "pt-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(root);
            try
            {
                Check(root);
                var realZip = gimzzyZip == null ? "" : " " + CheckGimzzyInstall(root, gimzzyZip);
                if (installedPorts != null) realZip += " " + CheckLaunchProfile(root, installedPorts);
                File.WriteAllText(result, "PASS: shader GIMZZY isolati, compatibilità Windows e versione facoltativa, ZIP mod e istruzioni, ZIP locale senza fonti, SHA-256 indipendente, fonte sconosciuta, firme valide e non valide, ZIP ostili, installazione isolata, aggiornamento per provider e rollback." + realZip);
                return 0;
            }
            catch (Exception ex) { File.WriteAllText(result, ex.ToString()); return 1; }
            finally { Directory.Delete(root, true); }
        }

        static string CheckGimzzyInstall(string root, string zip)
        {
            var installation = new InstallLayout(Path.Combine(root, "gimzzy-install"));
            var plan = Updater.InspectLocalGimzzy(zip);
            Directory.CreateDirectory(installation.Bin);
            Directory.CreateDirectory(installation.UserData);
            File.WriteAllText(installation.OptionsIni, "frame_rate = 144");
            File.WriteAllText(Path.Combine(installation.Bin, "larp.exe"), "old engine test");
            File.WriteAllText(Path.Combine(installation.Bin, "old-patch.dat"), "old patch test");
            var userData = Path.Combine(installation.UserData, "saved-state.txt");
            File.WriteAllText(userData, "keep user data");
            Assert(Options.Validate(new IniFile(installation.OptionsIni), "4.0.4") == null, "144 FPS accettati da GIMZZY 4");
            var installed = PackageInstaller.Install(zip, plan.Sha256, installation, () => false, veto: Updater.LocalGimzzyProblem);
            Assert(File.ReadAllText(userData) == "keep user data", "UserData protetta");
            Assert(!File.Exists(Path.Combine(installation.Bin, "old-patch.dat")), "Patch precedente rimossa da bin");
            using (var z = PackageInstaller.OpenZip(zip))
            {
                var files = PackageInstaller.Prepare(zip, z);
                foreach (var file in files.BinFiles.Concat(files.RootFiles))
                {
                    bool isBin = files.BinFiles.Contains(file);
                    var destination = Path.Combine(isBin ? installation.Bin : installation.Root, file.rel);
                    using (var input = file.item.Entry.Open())
                    using (var sha = SHA256.Create())
                    {
                        var expected = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                        Assert(Sha256Text.Same(expected, Sha256Text.OfFile(destination)), "File dal pacchetto diverso: " + file.rel);
                    }
                }
            }
            PackageInstaller.Restore(installed.BackupDir, installation);
            Assert(File.ReadAllText(installation.OptionsIni) == "frame_rate = 144" &&
                File.Exists(Path.Combine(installation.Bin, "old-patch.dat")), "Rollback di impostazioni e bin");
            return "GIMZZY " + installed.Version + " installato in una copia di prova: file identici allo ZIP, backup e ripristino verificati.";
        }

        static string CheckLaunchProfile(string root, string installedPorts)
        {
            var validationManager = new PortManager(installedPorts);
            var arguments = validationManager.SuggestedArguments("local-larp");
            Assert(arguments.SequenceEqual(PortManager.LarpArguments), "Profilo CLI riconosciuto dall'archivio");
            Reject<InvalidOperationException>(() => PortManager.BuildPortArguments(arguments, null));
            var pathWithSpaces = Path.Combine(root, "file di prova.exe");
            File.WriteAllText(pathWithSpaces, "fixture");
            var argLine = PortManager.BuildPortArguments(arguments, new GameInfo { Exe = pathWithSpaces, Dir = root });
            Assert(argLine == "\"run\" \"" + pathWithSpaces + "\" \"--execute\"", "Percorso del gioco passato come argomento singolo");
            return "Profilo riconosciuto dal pacchetto LARP installato, argomenti verificati senza avviare eseguibili.";
        }

        static void Check(string root)
        {
            var gimzzyPlan = new PackagePlan { Version = "4.0.0" };
            var sharedRoot = Path.Combine(root, Saves.DefaultTitle, "saves", Saves.EngineUser, "00000000-0000-0000-0000-00007952987a");
            Assert(Saves.SharedSaveTarget(Saves.DefaultTitle, sharedRoot) == sharedRoot &&
                Saves.SharedSaveTarget("FFFFFFFF", sharedRoot) == null, "Cartella comune solo per lo stesso titolo e profilo");
            Assert(PortManager.BuildPortArguments(new[] { "{save_dir}" }, null, sharedRoot) == "\"" + sharedRoot + "\"", "Cartella salvataggi passata al port");
            Assert(Updater.LocalGimzzyProblem(gimzzyPlan) != null, "ZIP estraneo rifiutato dall’aggiornamento GIMZZY");
            gimzzyPlan.HasAttribution = true;
            Assert(Updater.LocalGimzzyProblem(gimzzyPlan) == null, "ZIP GIMZZY con attribuzione accettato");
            var source = "https://provider.invalid/release.json";
            var testSource = new PortSource { Id = "regression", ManifestUrl = source };
            var json = new JavaScriptSerializer();
            var responses = new Dictionary<string, byte[]>();
            var manager = new PortManager(root, uri => responses[uri.AbsoluteUri]);
            manager.CreateSourcesFile();
            var one = Path.Combine(root, "first.zip");
            var two = Path.Combine(root, "other-name.zip");
            Archive(one);
            Archive(two, "asset.txt");
            var localZip = Path.Combine(root, "Motore-demo-v3.4.5-rc.1-windows-FULL.zip");
            File.Copy(one, localZip);
            var local = manager.InspectLocal(localZip);
            Assert(local.Name == "Motore-demo" && local.Version == "3.4.5-rc.1" &&
                local.Executables["port.exe"] == "x64", "Metadati proposti dallo ZIP locale");
            Reject<InvalidDataException>(() => manager.InstallLocal(localZip, local, local.Name, local.Version, null));
            Reject<InvalidDataException>(() => manager.InstallLocal(two, local, local.Name, local.Version, "port.exe"));
            var localId = manager.InstallLocal(localZip, local, local.Name, local.Version, "port.exe");
            Assert(localId == "local-motore-demo" && manager.ActiveVersion(localId) == "3.4.5-rc.1", "Installazione locale senza fonti");
            Assert(manager.CheckInstalledCompatibility(localId).Contains("x64"), "Compatibilità Windows del port installato");
            var unspecifiedId = manager.InstallLocal(localZip, local, "Senza versione", "", "port.exe");
            Assert(manager.ActiveVersion(unspecifiedId) == "non-rilevata", "Importazione senza versione deducibile");
            var mod = Path.Combine(root, "data-mod.zip");
            using (var zip = ZipFile.Open(mod, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("demo/README.md").Open())) writer.Write("Istruzioni di prova.");
                using (var writer = new StreamWriter(zip.CreateEntry("demo/mods/demo/settings.ini").Open())) writer.Write("enabled=true");
            }
            var modPreview = manager.InspectMod(mod);
            Assert(modPreview.BlockReason == null && modPreview.Instructions["demo/README.md"] == "Istruzioni di prova.", "Lettura README e riconoscimento cartella mods");
            var importedMod = manager.ImportMod(mod, modPreview);
            Assert(manager.ImportedMods()[0] == importedMod, "Mod salvata nella libreria");
            var modSandbox = Path.Combine(root, "overlay");
            using (var zip = ZipFile.OpenRead(importedMod)) PortManager.ApplyMod(modSandbox, zip);
            Assert(File.ReadAllText(Path.Combine(modSandbox, "mods", "demo", "settings.ini")) == "enabled=true", "Installazione isolata dei dati mod");
            using (var zip = ZipFile.OpenRead(importedMod))
                Reject<IOException>(() => PortManager.ApplyMod(modSandbox, zip));
            var baseline = Path.Combine(root, "shaders");
            Directory.CreateDirectory(baseline);
            const string shaderFile = "0123456789abcdef.pixel.dxil";
            File.WriteAllText(Path.Combine(baseline, shaderFile), "DXBC baseline");
            File.WriteAllText(Path.Combine(baseline, "1111111111111111.compute.dxil"), "DXBC retained");
            var shaderZip = Path.Combine(root, "shaders-test.zip");
            using (var zip = ZipFile.Open(shaderZip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("pack/shader-replace/" + shaderFile).Open()))
                writer.Write("DXBC mod");
            var shaderPreview = manager.InspectMod(shaderZip);
            Assert(shaderPreview.GimzzyShaders && !modPreview.GimzzyShaders, "Ricognizione shader distinti da mods/");
            var storedShader = manager.ImportMod(shaderZip, shaderPreview);
            var shaderFolder = manager.PrepareGimzzyShaders(storedShader, baseline);
            Assert(File.ReadAllText(Path.Combine(shaderFolder, shaderFile)) == "DXBC mod" &&
                File.ReadAllText(Path.Combine(baseline, shaderFile)) == "DXBC baseline" &&
                File.Exists(Path.Combine(shaderFolder, "1111111111111111.compute.dxil")), "Shader applicati su copia separata");
            Reject<InvalidDataException>(() => manager.PrepareGimzzyShaders(importedMod, baseline));
            var executableMod = Path.Combine(root, "executable-mod.zip");
            using (var zip = ZipFile.Open(executableMod, ZipArchiveMode.Create)) zip.CreateEntry("mods/demo/loader.dll");
            var blocked = manager.InspectMod(executableMod);
            Assert(blocked.BlockReason != null && blocked.HasNativeProgram && !blocked.GimzzyShaders, "Componente nativo distinto dagli shader");
            using (var zip = ZipFile.OpenRead(executableMod))
                Reject<InvalidDataException>(() => PortManager.ApplyMod(modSandbox, zip));
            Reject<InvalidDataException>(() => manager.Identify(one));
            File.WriteAllText(manager.SourcesFile, json.Serialize(new[] { testSource }));
            var release = new PortRelease { Schema = 1, Id = "regression", Version = "1.0.0", EntryPoint = "port.exe",
                Architecture = "x64", DataContract = "portable-env-v1", Sha256 = Sha256Text.OfFile(one) };
            Action publish = () => responses[source] = Encoding.UTF8.GetBytes(json.Serialize(release));
            publish();
            Reject<InvalidDataException>(() => manager.Identify(two));
            var first = manager.Identify(one);
            Assert(!first.Signed && first.Release.Version == "1.0.0", "Verifica metadati HTTPS");
            release.Id = "impostor";
            publish();
            Reject<InvalidDataException>(() => manager.Identify(one));
            release.Id = "regression";
            publish();
            using (var rsa = new RSACryptoServiceProvider(2048))
            {
                rsa.PersistKeyInCsp = false;
                var key = rsa.ExportParameters(false);
                testSource.RsaModulus = Convert.ToBase64String(key.Modulus);
                testSource.RsaExponent = Convert.ToBase64String(key.Exponent);
                File.WriteAllText(manager.SourcesFile, json.Serialize(new[] { testSource }));
                responses[source + ".sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String(
                    rsa.SignData(responses[source], CryptoConfig.MapNameToOID("SHA256"))));
                Assert(manager.Identify(one).Signed, "Firma RSA");
                responses[source + ".sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[256]));
                Reject<CryptographicException>(() => manager.Identify(one));
            }
            testSource.RsaExponent = testSource.RsaModulus = null;
            File.WriteAllText(manager.SourcesFile, json.Serialize(new[] { testSource }));
            foreach (var item in new[] { "../evil", "folder/../../evil", "C:/evil", "folder/CoM1.dat", "pOrT.ExE", "port.exe/child", "symlink", "reparse", "bomb" })
            {
                var file = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
                Archive(file, item == "bomb" ? null : item,
                    item == "symlink" ? unchecked((int)0xa0000000) : item == "reparse" ? 0x400 : 0, item == "bomb");
                using (var zip = ZipFile.OpenRead(file))
                    Reject<InvalidDataException>(() => PortManager.ValidateArchive(zip, "port.exe"));
            }
            Assert(RuntimeInformation.OSArchitecture == Architecture.X64, "Il test di installazione richiede Windows x64.");
            Reject<InvalidDataException>(() => manager.Install(two, first));
            manager.Install(one, first);
            Assert(manager.ActiveVersion("regression") == "1.0.0", "Attivazione iniziale");
            release.Sha256 = Sha256Text.OfFile(two);
            release.Version = "2.0.0";
            publish();
            Assert(manager.CheckUpdate("regression") == "Disponibile 2.0.0", "Aggiornamento specifico del provider");
            manager.Install(two, manager.Identify(two));
            Assert(manager.ActiveVersion("regression") == "2.0.0", "Aggiornamento attivato");
            manager.Rollback("regression");
            Assert(manager.ActiveVersion("regression") == "1.0.0", "Rollback");
            manager.Rollback("regression");
            Assert(manager.ActiveVersion("regression") == "2.0.0", "Ripristino reversibile");
            var modified = Path.Combine(root, "regression", "releases", release.Sha256, "asset.txt");
            File.WriteAllText(modified, "modifica");
            Reject<InvalidDataException>(() => manager.Launch("regression"));
            manager.Rollback("regression");
            Reject<InvalidDataException>(() => manager.Rollback("regression"));
            Assert(manager.ActiveVersion("regression") == "1.0.0", "Rollback fallito senza cambio di versione");
        }
    }
}
