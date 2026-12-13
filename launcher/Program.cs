// GIMZZY Launcher (unofficial) - entry point, single instance, test modes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GimzzyLauncher
{
    public static class Program
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.W("unhandled: " + e.ExceptionObject);
            // Without the engine beside it the launcher can do little. Opened from inside the ZIP, Windows copies only
            // this exe to a temporary folder, and saves made there would go with it: there it stops. Elsewhere it
            // warns and opens. Command-line modes and the updater's restart (which must confirm the new version,
            // or the previous one is put back) are never stopped.
            bool cli = args.Length >= 1 && (args[0] == "--selftest" || args[0] == "--engine-icon" || args[0] == "--custom-dump" || args[0] == "--graphics-dump");
            bool fromUpdater = args.Contains(GimzzyLauncher.SelfUpdate.Swap.PostUpdateArg) || args.Contains(GimzzyLauncher.SelfUpdate.Swap.FailedArg);
            if (!cli && !fromUpdater && !File.Exists(P.Larp))
            {
                bool inTemp = P.Root.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                const string how = "Estrai tutto il pacchetto completo (GIMZZY-Launcher-…-FULL-win-x64.zip) in una cartella tua, poi avvia \"GIMZZY Launcher.exe\" dalla cartella estratta: accanto devono esserci le cartelle bin, Game e source.\n\n"
                    + "Il pacchetto senza FULL contiene solo l'aggiornamento: va estratto sopra un'installazione esistente.";
                if (inTemp)
                {
                    MessageBox.Show("Il launcher è stato aperto dall'interno dello ZIP.\n\n" + how, "GIMZZY Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
                    return 1;
                }
                MessageBox.Show("In questa cartella manca il motore (bin\\larp.exe):\n" + P.Root + "\n\nIl launcher si apre, ma il gioco non può partire.\n\n" + how, "GIMZZY Launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            try { P.EnsureDirs(); }
            catch (Exception e)
            {
                MessageBox.Show("La cartella del launcher non è scrivibile:\n" + P.Root + "\n\n" + e.Message + "\n\nEstrai il pacchetto in una cartella tua (non in Programmi).", "GIMZZY Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            // the methods the last start compiled are compiled again on spare cores while this one runs (multicore JIT)
            if (!cli) try { System.Runtime.ProfileOptimization.SetProfileRoot(P.Logs); System.Runtime.ProfileOptimization.StartProfile("avvio.jitprofile"); } catch (Exception e) { Log.W("jit profile: " + e.Message); }
            if (args.Length >= 2 && args[0] == "--selftest") return SelfTest.Run(args[1], args.Skip(2).ToArray());
            if (args.Length >= 1 && args[0] == "--engine-icon") { try { var r = EngineIcon.SyncNow(); Console.WriteLine((r ?? "unchanged") + " | " + EngineIcon.State()); return 0; } catch (Exception e) { Console.WriteLine("error: " + e.Message); return 2; } }
            if (args.Length >= 2 && args[0] == "--graphics-dump") { var text = SelfTest.GraphicsDump(args.Skip(2).ToArray()); File.WriteAllText(args[1], text, new UTF8Encoding(false)); return text.Contains("\nERRORE") ? 3 : 0; }
            if (args.Length >= 2 && args[0] == "--custom-dump") { Custom.StartupCheck(); File.WriteAllText(args[1], SelfTest.CustomDump(), new UTF8Encoding(false)); return 0; }

            // Started by GIMZZY Updater.exe: confirm that this new version works, or say why the previous one is back.
            int pu = Array.IndexOf(args, GimzzyLauncher.SelfUpdate.Swap.PostUpdateArg);
            if (pu >= 0 && pu + 1 < args.Length) Shell.PostUpdateHealthFile = args[pu + 1];
            // --uitest <http://127.0.0.1:port/>: the interface tests' local copy of GitHub (see tools/uitest)
            int ut = Array.IndexOf(args, "--uitest");
            if (ut >= 0)
            {
                if (ut + 1 >= args.Length || !GimzzyLauncher.SelfUpdate.Http.SetMirror(args[ut + 1])) { Console.Error.WriteLine("--uitest: indirizzo locale non valido"); return 2; }
                Shell.UiTest = true;
            }
            int uf = Array.IndexOf(args, GimzzyLauncher.SelfUpdate.Swap.FailedArg);
            if (uf >= 0 && uf + 1 < args.Length) Shell.UpdateFailedReason = args[uf + 1];

            // One launcher per package folder.
            string name = "GimzzyLauncher-" + P.Root.ToLowerInvariant().GetHashCode().ToString("x");
            bool first;
            using (var mutex = new Mutex(true, name, out first))
            {
                if (!first && !args.Contains("--render"))
                {
                    foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                        if (p.Id != Process.GetCurrentProcess().Id && p.MainWindowHandle != IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
                    return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Log.W("ui error: " + e.Exception);
                    MessageBox.Show(e.Exception.Message + "\n\nDettagli in UserData\\logs\\launcher.log", "GIMZZY Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                Custom.LastDrop = Custom.ImportDropFolder();
                Custom.StartupCheck();
                Shell shell;
                try { RenderProfile.Apply(new Config()); } catch (Exception e) { Log.W("graphics profile: " + e.Message); }
                try { shell = new Shell(null, !args.Contains("--render")); }
                catch (Exception e)
                {
                    Log.W("start: " + e);
                    MessageBox.Show("Il launcher non si è avviato:\n" + e.Message, "GIMZZY Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
                Log.W("launcher " + AppInfo.LauncherVersion + " started from " + P.Root);

                int ri = Array.IndexOf(args, "--render");
                if (ri >= 0)
                {
                    // --render <dir> <WxH>... : every page drawn to PNG, for checking the layout at 1080p, 1440p and 4K sizes.
                    Shell.OpenAllAdvanced = args.Contains("--open");
                    string dir = args[ri + 1]; var sizes = args.Skip(ri + 2).Where(a => a.Contains("x")).ToList();
                    if (sizes.Count == 0) sizes.Add("1280x780");
                    shell.W.WindowStartupLocation = WindowStartupLocation.Manual; shell.W.Left = -20000; shell.W.Top = 0; shell.W.ShowActivated = false;
                    // Windows caps a window at the screen size; CI screens are 1024x768, so lift the cap to render the real sizes.
                    shell.W.SourceInitialized += (s, e) =>
                        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(shell.W).Handle).AddHook(SelfTest.LiftSizeCap);
                    shell.W.ContentRendered += (s, e) =>
                    {
                        shell.W.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                        {
                            Thread.Sleep(2500);
                            // WxH or WxH@percent (Windows display scaling)
                            foreach (var sz in sizes)
                            {
                                var at = sz.Split('@'); var p = at[0].Split('x');
                                shell.RenderAll(dir, int.Parse(p[0]), int.Parse(p[1]), at.Length > 1 ? int.Parse(at[1]) / 100.0 : 1);
                            }
                            app.Shutdown(0);
                        }));
                    };
                    return app.Run(shell.W);
                }
                int si = Array.IndexOf(args, "--soak");
                if (si >= 0)
                {
                    // --soak <file> [rounds]: memory after each round of opening every page (looking for leaks)
                    string outFile = args[si + 1]; int rounds = si + 2 < args.Length && int.TryParse(args[si + 2], out var n) ? n : 8;
                    shell.W.ContentRendered += (s, e) => shell.W.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        Thread.Sleep(1500);
                        try { shell.Soak(outFile, rounds); } catch (Exception ex) { File.WriteAllText(outFile, "errore: " + ex); }
                        // --hold: stay open, untouched, until <file>.done appears, so the heap can be read from outside
                        if (!args.Contains("--hold")) { app.Shutdown(0); return; }
                        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        var until = DateTime.Now.AddMinutes(10);
                        wait.Tick += (s2, e2) => { if (File.Exists(outFile + ".done") || DateTime.Now > until) { wait.Stop(); app.Shutdown(0); } };
                        wait.Start();
                    }));
                    return app.Run(shell.W);
                }
                int mi = Array.IndexOf(args, "--measure");
                if (mi >= 0)
                {
                    // --measure <file>: time to first frame and memory after settling, then closes.
                    string outFile = args[mi + 1];
                    shell.W.ContentRendered += (s, e) =>
                    {
                        var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                        t.Tick += (s2, e2) =>
                        {
                            t.Stop();
                            var pr = Process.GetCurrentProcess(); pr.Refresh();
                            File.WriteAllText(outFile, "first_frame_ms=" + ms.ToString("0") + "\nworking_set_mb=" + (pr.WorkingSet64 >> 20) + "\nprivate_mb=" + (pr.PrivateMemorySize64 >> 20) + "\ncpu_ms=" + pr.TotalProcessorTime.TotalMilliseconds.ToString("0") + "\n" + shell.StartPartsForMeasure());
                            app.Shutdown(0);
                        };
                        t.Start();
                    };
                }
                return app.Run(shell.W);
            }
        }
    }

    // Checks of the launcher's real functions, run against the package it sits in.
    public static partial class SelfTest
    {
        static StringBuilder sb; static int pass, fail;
        static void Ok(bool cond, string what, string detail = null)
        {
            if (cond) pass++; else fail++;
            sb.AppendLine((cond ? "PASS  " : "FAIL  ") + what + (detail != null ? "  [" + detail + "]" : ""));
        }
        static void Try(string what, Action a)
        {
            try { a(); } catch (Exception e) { fail++; sb.AppendLine("FAIL  " + what + "  [eccezione: " + e.GetType().Name + ": " + e.Message + "]"); }
        }

        public static int Run(string reportFile, string[] opts)
        {
            sb = new StringBuilder(); pass = fail = 0;
            sb.AppendLine("GIMZZY Launcher self-test " + DateTime.Now.ToString("s") + " in " + P.Root);
            // The test writes and then removes saves, customizations and fix data: on a copy of the package only.
            Func<string, bool> filled = d => Directory.Exists(d) && Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)
                .Any(f => !f.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) || File.ReadAllLines(f).Any(l => !l.TrimStart().StartsWith(";") && l.Contains("=") && l.Substring(l.IndexOf('=') + 1).Trim().Length > 0));
            var userState = new[] { Saves.Home, Custom.Dir, Path.Combine(P.UserData, "fix"), Path.Combine(P.Data, Saves.DefaultTitle, "saves") }.Where(filled).ToList();
            if (userState.Count > 0 && !opts.Contains("--forza"))
            {
                File.WriteAllText(reportFile, "Self-test non eseguito: questa cartella contiene dati dell'utente (" + string.Join(", ", userState.Select(d => d.Replace(P.Root, "."))) + ").\r\nEseguilo su una copia del pacchetto, oppure aggiungi --forza.\r\n", new UTF8Encoding(true));
                return 3;
            }
            var fixExisted = Directory.Exists(Path.Combine(P.UserData, "fix"));
            var testRoot = Path.Combine(P.UserData, "selftest"); if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); Directory.CreateDirectory(testRoot);

            Try("percorsi relativi", () =>
            {
                Ok(P.Store(Path.Combine(P.Root, "Game")) == "Game", "Store: cartella interna salvata come relativa");
                Ok(P.Resolve("Game", "Game") == Path.Combine(P.Root, "Game"), "Resolve: relativa risolta dalla cartella del launcher");
                Ok(Path.IsPathRooted(P.Store(@"Z:\Altro\Giochi")), "Store: cartella su altro disco salvata come assoluta");
            });
            Try("componenti del motore", () =>
            {
                var miss = Runner.MissingEngineFiles(); Ok(miss.Count == 0, "file del motore presenti", string.Join(",", miss));
                var r = Integrity.CheckBin(); Ok(r.bad.Count == 0 && r.total > 50, "integrità SHA-256 di bin\\", r.ok + "/" + r.total + (r.bad.Count > 0 ? " " + string.Join(";", r.bad.Take(5)) : ""));
                var v = Runner.RunTool(new[] { "--version" }, new Dictionary<string, string>(), 30000);
                Ok(v.code == 0 && v.output.Contains("larp"), "larp.exe si avvia con le DLL del pacchetto", v.output.Trim().Split('\n').Last());
                var inst = Updater.Installed();
                Ok(AppInfo.RequiredFeatures.All(f => inst.features.Contains(f)), "version.ini dichiara tutte le modifiche GIMZZY", string.Join(",", inst.features));
                var exe = File.ReadAllBytes(P.Larp); var txt = Encoding.ASCII.GetString(exe);
                Ok(txt.Contains("GIMZZY build"), "larp.exe contiene l'attribuzione GIMZZY");
                Ok(Encoding.Unicode.GetString(exe).Contains("Larp, GIMZZY build (modified)") || txt.Contains("Larp, GIMZZY build (modified)"), "titolo finestra con attribuzione GIMZZY");
                Ok(!txt.Contains("Grand Theft Auto VI"), "nessun marchio del gioco nel motore ridistribuibile");
            });
            Try("options.ini", () =>
            {
                var bak = File.Exists(P.OptionsIni) ? File.ReadAllText(P.OptionsIni) : null;
                Ok(Options.Validate(Options.Load()) == null, "options.ini del pacchetto valido", Options.Validate(Options.Load()));
                Options.Set("frame_rate", "40"); Ok(Options.Get("frame_rate") == "40", "scrittura e rilettura di un'opzione");
                Ok(File.ReadAllText(P.OptionsIni).Contains(";"), "commenti di options.ini conservati");
                Options.Set("frame_rate", "45"); Ok(Options.Validate(Options.Load(), "3.0.0") != null, "valore non valido rilevato");
                if (bak != null) File.WriteAllText(P.OptionsIni, bak);
            });
            Try("settings.ini del motore", () =>
            {
                var f = Path.Combine(testRoot, "data", "settings.ini");
                var ini = EngineSettings.Open(f); var list = EngineSettings.Parse(ini);
                Ok(list.Count >= 90, "impostazioni lette dai commenti del motore", list.Count + " voci");
                var up = list.FirstOrDefault(s => s.Key == "upscaler");
                Ok(up != null && up.Values.SequenceEqual(new[] { "default", "off", "dlss", "fsr" }), "valori di upscaler", up == null ? null : string.Join(",", up.Values));
                Ok(list.Any(s => s.Key.StartsWith("rt_")), "impostazioni di ray tracing presenti", string.Join(",", list.Where(s => s.Key.StartsWith("rt_")).Select(s => s.Key + "=" + string.Join("/", s.Values))));
                var sh = list.First(s => s.Key == "upscaler_sharpening"); Ok(sh.Values.Contains("0.5") && sh.Values.Contains("1"), "valori decimali letti correttamente", string.Join(",", sh.Values));
                ini.Set("upscaler", "fsr", "picture"); ini.Save();
                var again = EngineSettings.Parse(EngineSettings.Open(f));
                Ok(again.First(s => s.Key == "upscaler").Value == "fsr" && again.Count == list.Count, "scrittura senza perdere commenti né voci");
                var bare = Path.Combine(testRoot, "bare", "settings.ini"); Directory.CreateDirectory(Path.GetDirectoryName(bare));
                File.WriteAllText(bare, "[picture]\r\nupscaler = dlss\r\n", new UTF8Encoding(false));
                var opts = EngineSettings.Options(EngineSettings.Open(bare));
                Ok(opts.Count == list.Count && opts.First(s => s.Key == "upscaler").Value == "dlss", "settings.ini senza commenti: opzioni dal modello, valori dal file", opts.Count + " voci");
            });
            GameInfo game = null;
            Try("rilevamento dei contenuti", () =>
            {
                var empty = GameInfo.Detect(Path.Combine(testRoot, "vuota"), null);
                Ok(!empty.Ok && empty.Problem != null, "cartella inesistente segnalata", empty.Problem);
                Directory.CreateDirectory(Path.Combine(testRoot, "vuota"));
                var e2 = GameInfo.Detect(Path.Combine(testRoot, "vuota"), null);
                Ok(!e2.Ok && e2.Problem.Contains("MicrosoftGame.Config"), "cartella senza contenuti compatibili segnalata", e2.Problem);
                // Test content of our own (no game data): a config naming a Scarlett executable, one level down.
                var content = Path.Combine(testRoot, "Contenuti di prova", "Titolo");
                Directory.CreateDirectory(content);
                File.WriteAllText(Path.Combine(content, "MicrosoftGame.Config"),
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><Game configVersion=\"1\"><TitleId>00ABCDEF</TitleId><Identity Name=\"Test.Content\" Publisher=\"CN=Test\" Version=\"1.0.0.0\"/>" +
                    "<ShellVisuals DefaultDisplayName=\"Contenuto di prova\" PublisherDisplayName=\"GIMZZY Launcher self-test\"/><ExecutableList><Executable Name=\"prova_scarlett.exe\" Id=\"Game\" TargetDeviceFamily=\"Scarlett\"/></ExecutableList></Game>");
                File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.Combine(content, "prova_scarlett.exe"), true);
                File.WriteAllText(Path.Combine(content, "dati.bin"), "dati di prova");
                File.WriteAllText(Path.Combine(content, "layout_test.xml"), "<Package><Chunk Id=\"1\"><FileGroup SourcePath=\".\\\" DestinationPath=\"\\\" Include=\"MicrosoftGame.Config\"/><FileGroup SourcePath=\".\\\" DestinationPath=\"\\\" Include=\"prova_scarlett.exe\"/><FileGroup SourcePath=\".\\\" DestinationPath=\"\\\" Include=\"dati.bin\"/><FileGroup SourcePath=\".\\\" DestinationPath=\"\\\" Include=\"manca.bin\"/><FileGroup SourcePath=\".\\\" DestinationPath=\"\\\" Include=\"*.pak\"/></Chunk></Package>");
                game = GameInfo.Detect(Path.Combine(testRoot, "Contenuti di prova"), null);
                Ok(game.Ok && game.ExeName == "prova_scarlett.exe" && game.TitleId == "00ABCDEF", "contenuto compatibile rilevato due livelli sotto", game.Problem ?? game.Exe);
                var lay = game.CheckLayout();
                Ok(lay.listed == 4 && lay.missing.Count == 1 && lay.missing[0].EndsWith("manca.bin"), "file mancanti rilevati dal layout", lay.listed + " elencati, mancanti: " + string.Join(",", lay.missing));
                Ok(game.SettingsPath.EndsWith(@"UserData\data\00ABCDEF\settings.ini"), "salvataggi separati per titolo in UserData", game.SettingsPath.Replace(P.Root, "."));
            });
            Try("avvio del motore", () =>
            {
                var cfg = new Config();
                var oldIntro = cfg["intro", "on"]; var oldConsole = cfg["console", "series-x"];
                cfg["intro"] = "off"; cfg["console"] = "series-s";
                var a = Runner.BuildArgs(game.Exe, cfg, Options.Load());
                Ok(a.Contains("--execute") && a.Contains("series-s") && a.Contains("-skipToIIS"), "argomenti: console e intro", string.Join(" ", a));
                cfg["intro"] = "on"; a = Runner.BuildArgs(game.Exe, cfg, Options.Load());
                Ok(!a.Contains("-skipToIIS"), "intro attiva: nessun salto del filmato");
                cfg["intro"] = oldIntro; cfg["console"] = oldConsole;
                var env = Runner.BuildEnv(cfg, Options.Load(), "2560x1440");
                Ok(env["LARP_CACHE_DIR"].StartsWith(P.Root) && env["LARP_DATA_DIR"].StartsWith(P.Root) && env["LARP_RESOLUTION"] == "2560x1440" && env["LARP_FSR_PATH"].StartsWith(P.Root), "variabili del motore derivate dalla cartella del pacchetto");
                var cfgOut = Runner.RunTool(new[] { "config" }, env, 30000);
                Ok(cfgOut.code == 0, "larp config accetta cache e dati del pacchetto", cfgOut.output.Trim().Replace(P.Root, ".").Replace("\r", "").Replace("\n", " | "));
                // A full start with our test content: the engine must refuse a non-Xbox file, and the launcher must report it.
                var run = new Runner(); var done = new ManualResetEvent(false); int code = 0; string problem = null;
                run.Exited += (c, d, pr) => { code = c; problem = pr; done.Set(); };
                var t0 = DateTime.Now;
                run.Start(game, cfg, "1920x1080");
                Ok(run.Proc != null && run.Proc.StartInfo.CreateNoWindow, "motore avviato senza finestra di console", "pid " + run.Proc.Id);
                bool ended = done.WaitOne(120000);
                Ok(ended, "il motore termina con un eseguibile non Xbox", ended ? "codice " + code + " in " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s" : "timeout");
                if (!ended) run.ForceStop();
                Ok(code != 0 && problem != null, "errore di avvio rilevato e spiegato", (problem ?? "").Replace("\n", " | "));
                Ok(File.Exists(P.PlayLog) && File.ReadAllText(P.PlayLog).Contains("# larp run"), "play.log scritto in UserData\\logs");
                Ok(problem != null && problem.Contains("Errore del motore") && !problem.Contains("libreria non"), "causa riportata dal motore, senza falsi suggerimenti");
                var chk = Runner.RunTool(Runner.BuildArgs(game.Exe, cfg, Options.Load(), false), Runner.BuildEnv(cfg, Options.Load(), null), 60000);
                var tips = Runner.Diagnose(chk.output);
                Ok(chk.code != 0 || tips.Count > 0, "verifica di compatibilità: contenuto non Xbox rifiutato", string.Join(" | ", tips));
            });
            Try("hardware e diagnostica", () =>
            {
                var hw = Hw.Read();
                Ok(hw.Cpu != "?" && hw.Threads > 0 && hw.Ram > 0, "CPU e RAM", hw.Cpu + ", " + hw.Threads + " thread, " + Util.Size(hw.Ram));
                Ok(hw.Gpus.Count > 0, "GPU", string.Join("; ", hw.Gpus.Select(g => g.Name + " " + g.Vendor + " VRAM " + Util.Size(g.Vram) + " driver " + g.Driver + (g.Vendor == "NVIDIA" ? " (" + Hw.NvidiaVersion(g.Driver) + ")" : ""))));
                // Only a physical card has dedicated memory to read; a virtual adapter (Hyper-V, a CI machine) reports none.
                if (hw.Main != null && hw.Main.Vendor == "Altro") sb.AppendLine("INFO  VRAM non verificabile: nessuna scheda video fisica (" + hw.Main.Name + ")");
                else Ok(hw.Main == null || hw.Main.Vram > (1L << 30), "VRAM oltre 4 GB letta dal registro", hw.Main == null ? null : Util.Size(hw.Main.Vram));
                var pads = Hw.Pads(); sb.AppendLine("INFO  controller collegati: " + (pads.Count == 0 ? "nessuno" : string.Join(", ", pads.Select(p => p.Name + " " + p.Connection))));
                var deps = Diag.Dependencies(hw); Ok(deps.Where(d => d.name.StartsWith("bin")).All(d => d.ok), "dipendenze incluse nel pacchetto");
                var rep = Diag.Report(hw, game, new Config());
                Ok(rep.Contains("== Dipendenze") && !rep.Contains(P.Root) && !rep.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "report diagnostico senza percorsi personali");
                Ok(Runner.Diagnose("x DXGI device removed y").Count == 1 && Runner.Diagnose("thread 'main' panicked at").Count == 1, "riconoscimento degli errori nel log");
                var ini = EngineSettings.Open(Path.Combine(testRoot, "auto", "settings.ini"));
                var cfg = new Config(); var oldRes = cfg["resolution", "1920x1080"];
                var optBak = File.ReadAllText(P.OptionsIni);
                var applied = AutoConfig.Apply(hw, cfg, ini);
                Ok(applied.Count >= 4, "configurazione automatica in base all'hardware", string.Join("; ", applied));
                cfg["resolution"] = oldRes; File.WriteAllText(P.OptionsIni, optBak);
            });
            Try("cache", () =>
            {
                var a = Path.Combine(testRoot, "cacheA", "pipelines"); var b = Path.Combine(testRoot, "cacheB");
                Directory.CreateDirectory(a); for (int i = 0; i < 20; i++) File.WriteAllText(Path.Combine(a, i + ".bin"), new string('x', 100 + i));
                var r1 = Util.CopyDir(Path.Combine(testRoot, "cacheA"), b, true, null, CancellationToken.None);
                var r2 = Util.CopyDir(Path.Combine(testRoot, "cacheA"), b, true, null, CancellationToken.None);
                Ok(r1.files == 20 && r2.files == 0, "importazione riutilizza gli shader già presenti", r1.files + " copiati, poi " + r2.files);
                Ok(Util.DirSize(b).bytes > 0 && Util.FreeBytes(b) > 0, "dimensione cache e spazio libero");
            });
            Try("personalizzazione", () => CustomTests(testRoot));
            Try("persistenza dopo il riavvio", () => RestartTests(testRoot));
            Try("salvataggi", () => SavesTests(testRoot));
            Try("gestione fix", () => FixTests(testRoot));
            Try("port multipli", () => PortTests(testRoot));
            Try("aggiornamento dei port da GitHub", () => GitHubPortUpdateTests(testRoot));
            string customBefore = null; int savesBefore = 0;
            try { customBefore = CustomDump(); savesBefore = Saves.Current(Saves.DefaultTitle).Slots.Count; } catch { }
            if (!opts.Contains("--no-update")) Try("aggiornamenti", () => UpdateTests(testRoot));
            Try("dati dell'utente dopo l'aggiornamento", () =>
            {
                Ok(CustomDump() == customBefore, "personalizzazioni intatte dopo aggiornamento e ripristino del motore");
                Ok(savesBefore > 0 && Saves.Current(Saves.DefaultTitle).Slots.Count == savesBefore, "salvataggi intatti dopo aggiornamento e ripristino del motore", savesBefore + " slot");
            });
            if (!opts.Contains("--keep")) Try("pulizia", () =>
            {
                Custom.ResetAll();
                Ok(Custom.ImagePath("logo") == null && Custom.Get("launcher_name") == "GIMZZY Launcher" && Custom.IconGroups(Custom.LauncherExe)[0].icons.Count > 0, "personalizzazioni ripristinate ai valori predefiniti");
                foreach (var d in new[] { Saves.Home, Path.Combine(P.Data, Saves.DefaultTitle, "saves") }) if (Directory.Exists(d)) Directory.Delete(d, true);
                var fx = Path.Combine(P.UserData, "fix"); if (!fixExisted && Directory.Exists(fx)) Directory.Delete(fx, true);
            });

            sb.AppendLine();
            sb.AppendLine("RISULTATO: " + pass + " superati, " + fail + " falliti");
            File.WriteAllText(reportFile, sb.ToString(), new UTF8Encoding(true));
            return fail == 0 ? 0 : 2;
        }

        static void UpdateTests(string testRoot)
        {
            var inst = Updater.Installed();
            var srv = Path.Combine(testRoot, "server"); Directory.CreateDirectory(srv);
            string newVer = inst.version + ".1";
            // Package: the current engine with a new version number (built from this package's own redistributable files).
            Func<string, string, bool, string> make = (file, ver, withGame) =>
            {
                var stage = Path.Combine(testRoot, "pkg-" + Path.GetFileNameWithoutExtension(file));
                Util.CopyDir(P.Bin, Path.Combine(stage, "bin"), false, null, CancellationToken.None);
                File.WriteAllText(Path.Combine(stage, "bin", "version.ini"), File.ReadAllText(P.VersionIni).Replace("version = " + inst.version, "version = " + ver));
                if (withGame) File.WriteAllText(Path.Combine(stage, "bin", "levels.rpf"), "x");
                var z = Path.Combine(srv, file); if (File.Exists(z)) File.Delete(z);
                ZipFile.CreateFromDirectory(stage, z, CompressionLevel.Fastest, false);
                Directory.Delete(stage, true);
                return z;
            };
            var good = make("good.zip", newVer, false);
            var sha = Util.Sha256(good);
            string feats = "\"" + string.Join("\",\"", AppInfo.RequiredFeatures) + "\"";
            File.WriteAllText(Path.Combine(srv, "updates.json"),
                "{\"name\":\"GIMZZY\",\"releases\":[" +
                "{\"version\":\"" + newVer + "\",\"date\":\"2026-12-06\",\"notes\":[\"Prova di aggiornamento\"],\"package\":\"good.zip\",\"sha256\":\"" + sha + "\",\"size\":" + new FileInfo(good).Length + ",\"features\":[" + feats + "]}," +
                "{\"version\":\"0.0.1\",\"package\":\"old.zip\",\"sha256\":\"" + sha + "\",\"features\":[" + feats + "]}]}");
            var url = new Uri(Path.Combine(srv, "updates.json")).AbsoluteUri;
            var m = Updater.Fetch(url);
            var r = Updater.Latest(m);
            Ok(r != null && r.version == newVer && r.notes.Count == 1, "manifest letto, versione più recente scelta", r?.version);
            Ok(Updater.Incompatible(r) == null, "versione compatibile con le nostre modifiche");
            var noFeat = new Release { version = "9", package = "x.zip", sha256 = sha, features = new List<string> { "ps5-prompts" } };
            Ok(Updater.Incompatible(noFeat) != null, "versione senza le nostre modifiche rifiutata", Updater.Incompatible(noFeat));
            Ok(Updater.Incompatible(new Release { version = "9", package = "x.zip", features = AppInfo.RequiredFeatures.ToList() }) != null, "versione senza SHA-256 rifiutata");
            bool httpRefused = false; try { Updater.Fetch("http://example.invalid/updates.json"); } catch (InvalidOperationException) { httpRefused = true; } catch { }
            Ok(httpRefused, "fonte http non verificabile rifiutata");
            var bad = new Release { version = newVer, package = "good.zip", sha256 = new string('0', 64), features = AppInfo.RequiredFeatures.ToList() };
            bool hashRefused = false; try { Updater.Download(bad, url, null, CancellationToken.None); } catch (InvalidDataException) { hashRefused = true; }
            Ok(hashRefused, "download con hash errato scartato");
            var gameZip = make("game.zip", newVer, true);
            Ok(Updater.ValidatePackage(gameZip, null) != null, "pacchetto con file di gioco rifiutato", Updater.ValidatePackage(gameZip, null));
            var t0 = DateTime.Now;
            var dl = Updater.Download(r, url, null, CancellationToken.None);
            Ok(File.Exists(dl), "download verificato con SHA-256", Util.Size(new FileInfo(dl).Length));
            var backup = Updater.Install(dl, r.sha256, r).BackupDir;
            Ok(Updater.Installed().version == newVer && File.Exists(Path.Combine(backup, "bin", "larp.exe")), "installazione con backup automatico", newVer + ", backup " + Path.GetFileName(backup) + ", " + (DateTime.Now - t0).TotalSeconds.ToString("0") + " s");
            Ok(Runner.MissingEngineFiles().Count == 0 && Runner.RunTool(new[] { "--version" }, new Dictionary<string, string>(), 30000).code == 0, "motore funzionante dopo l'aggiornamento");
            Updater.Restore(backup);
            Ok(Updater.Installed().version == inst.version && Integrity.CheckBin().bad.Count == 0, "ripristino della versione precedente, integrità confermata", Updater.Installed().version);
            // Leave no test traces in the package.
            foreach (var d in Directory.GetDirectories(P.Backups)) Directory.Delete(d, true);
            foreach (var f in Directory.GetFiles(P.Updates)) File.Delete(f);
        }

        internal static IntPtr LiftSizeCap(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0024) // WM_GETMINMAXINFO: ptMaxTrackSize is the fifth POINT, at offset 32
            {
                System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 32, 8000); System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 36, 8000);
                handled = true;
            }
            return IntPtr.Zero;
        }
    }
}
