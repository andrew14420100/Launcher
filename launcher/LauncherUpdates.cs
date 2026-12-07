// GIMZZY Launcher (unofficial) - the Updates page: the launcher's own updates (GitHub) and engine packages (ZIP).
// Two independent things: the launcher is this program; the engine is bin\ (GIMZZY's larp build).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Set by Program from the command line the updater used.
        public static string PostUpdateHealthFile, UpdateFailedReason;

        enum Lu { Idle, Checking, UpToDate, NotPublished, Available, Downloading, Verifying, Waiting, Ready, Installing, Restarting, Done, Failed, Error }
        SelfUpdater lu;
        Lu luState = Lu.Idle;
        string luMessage;
        LauncherManifest luAvail;
        DownloadProgress luProgress;
        bool luBusy, pkgBusy;
        DispatcherTimer luTimer;
        // Controls of the launcher card while the Updates page is open, updated in place.
        TextBlock luStatus, luDetail, luLatest, luLast; ProgressBar luBar; StackPanel luNotes; Button luInstall, luCheck;

        static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

        bool luConfirmed;

        // Started by GIMZZY Updater.exe: the window is loaded and the start-up checks passed, so the new version is
        // confirmed at once, before any other work can delay it (the updater waits two minutes, then puts the previous one back).
        void ConfirmLauncherUpdate()
        {
            if (PostUpdateHealthFile == null || luConfirmed) return;
            luConfirmed = true;
            var err = Swap.ReportHealthy(PostUpdateHealthFile, AppInfo.LauncherVersion);
            Log.W(err == null ? "launcher update: " + AppInfo.LauncherVersion + " confirmed to the updater" : "launcher update: confirmation not written (" + err + "): " + PostUpdateHealthFile);
        }

        void LauncherUpdatesStartup()
        {
            lu = new SelfUpdater(P.Root, AppInfo.LauncherVersion);
            if (PostUpdateHealthFile != null)
            {
                ConfirmLauncherUpdate();
                Cfg["launcher_update_trying"] = ""; Cfg["launcher_update_skip"] = "";
                Cfg["launcher_update_latest"] = AppInfo.LauncherVersion;
                luState = Lu.Done; luMessage = "Aggiornamento completato: " + Custom.LauncherName + " " + AppInfo.LauncherVersion + ".";
                Toast("Aggiornamento completato: launcher " + AppInfo.LauncherVersion, "ok");
                Log.W("launcher updated to " + AppInfo.LauncherVersion);
            }
            else
            {
                // never while an update is being confirmed: the files of the hand-over are still in use
                Task.Run(() => lu.Cleanup());
                if (UpdateFailedReason != null)
                {
                    luState = Lu.Failed; luMessage = UpdateFailedReason;
                    // The version put back would download the same update at once: remember it, so it is installed only by hand.
                    Cfg["launcher_update_skip"] = Cfg["launcher_update_trying", ""]; Cfg["launcher_update_trying"] = "";
                    Log.W("launcher update failed, previous version back: " + UpdateFailedReason);
                    Error("Aggiornamento non riuscito: versione precedente ripristinata", "Il nuovo launcher non ha superato il controllo di avvio, quindi è stata rimessa la versione " + AppInfo.LauncherVersion + ". Impostazioni, salvataggi e personalizzazioni non sono stati toccati.\n\nMotivo: " + UpdateFailedReason + "\n\nI dettagli sono in Aggiornamenti > Launcher > Registro aggiornamenti.");
                }
            }
            // At start (after the window is up, so the first frame is not delayed), then every half hour a light check
            // of when the last one ran: a request every six hours at most.
            if (Cfg.Flag("launcher_update_auto", true))
            {
                var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                first.Tick += (s, e) => { first.Stop(); LauncherCheck(false); };
                first.Start();
            }
            luTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            luTimer.Tick += (s, e) =>
            {
                if (!Cfg.Flag("launcher_update_auto", true)) return;
                if (luAvail != null && luState == Lu.Available && !FailedBefore(luAvail)) { LauncherInstall(true); return; }
                long last; long.TryParse(Cfg["launcher_update_last", "0"], out last);
                if (DateTime.UtcNow - new DateTime(Math.Max(0, last), DateTimeKind.Utc) >= CheckEvery) LauncherCheck(false);
            };
            luTimer.Start();
        }

        void LauncherCheck(bool manual)
        {
            if (lu == null || luBusy) { if (manual && luBusy) Toast("Aggiornamento del launcher già in corso", "info"); return; }
            luBusy = true; SetLu(Lu.Checking, "Verifica in corso…");
            var auto = !manual && Cfg.Flag("launcher_update_auto", true);
            Bg(() => lu.Check(CancellationToken.None).GetAwaiter().GetResult(), m =>
            {
                luBusy = false;
                Cfg["launcher_update_last"] = DateTime.UtcNow.Ticks.ToString();
                Cfg["launcher_update_latest"] = m != null ? m.Version : AppInfo.LauncherVersion;
                luAvail = m;
                if (m == null) { SetLu(Lu.UpToDate, "Il launcher è aggiornato."); if (manual) Toast("Il launcher è aggiornato"); return; }
                SetLu(Lu.Available, "Nuovo aggiornamento disponibile: versione " + m.Version + ".");
                Log.W("launcher update available " + m.Version);
                if (auto && FailedBefore(m)) SetLu(Lu.Available, "La versione " + m.Version + " non ha superato il controllo di avvio ed è stata tolta, quindi non si installa da sola. Puoi installarla con Aggiorna launcher.");
                else if (auto) LauncherInstall(true);
                else if (!manual) Toast("Nuovo aggiornamento del launcher: " + m.Version, "info");
            }, ex =>
            {
                luBusy = false;
                Cfg["launcher_update_last"] = DateTime.UtcNow.Ticks.ToString();
                Log.W("launcher update check: " + ex.Message);
                if (ex is UpdateException ue && ue.Kind == UpdateProblem.Network && ex.Message.StartsWith("Nessuna versione")) { SetLu(Lu.NotPublished, ex.Message); return; }
                SetLu(Lu.Error, "Verifica non riuscita: " + ex.Message);
                if (manual) Error("Verifica degli aggiornamenti non riuscita", ex.Message);
            });
        }

        bool FailedBefore(LauncherManifest m) { return m.Version == Cfg["launcher_update_skip", ""]; }

        // Download, verification, waiting for the game to close, then the hand-over to GIMZZY Updater.exe and a restart.
        void LauncherInstall(bool auto)
        {
            var m = luAvail;
            if (m == null || lu == null) { LauncherCheck(true); return; }
            if (luBusy) { if (!auto) Toast("Aggiornamento del launcher già in corso", "info"); return; }
            luBusy = true; SetLu(Lu.Downloading, "Download in corso");
            var ui = Dispatcher.CurrentDispatcher;
            var prog = new Progress<DownloadProgress>(p => { luProgress = p; ShowLuProgress(); });
            Bg(() =>
            {
                var zip = lu.Download(m, prog, CancellationToken.None).GetAwaiter().GetResult();
                ui.BeginInvoke(new Action(() => SetLu(Lu.Verifying, "Verifica integrità")));
                return lu.Stage(zip, m);
            }, staged =>
            {
                luBusy = false;
                Log.W("launcher " + m.Version + " downloaded and verified");
                WhenIdle(() => ConfirmRestart(m, staged, auto));
            }, ex =>
            {
                luBusy = false;
                Log.W("launcher update download: " + ex);
                SetLu(Lu.Error, "Aggiornamento non riuscito: " + ex.Message);
                if (!auto) Error("Aggiornamento del launcher non riuscito", ex.Message + "\n\nIl launcher installato non è stato modificato.");
            });
        }

        bool UpdateBlocked(out string why)
        {
            why = null;
            if (Run.Running || Runner.EngineAlreadyRunning()) why = "In attesa della chiusura del gioco";
            else if (fixBusy) why = "In attesa della fine dell'operazione sui fix";
            else if (pkgBusy) why = "In attesa della fine dell'installazione del motore";
            return why != null;
        }

        void WhenIdle(Action go)
        {
            string why;
            if (!UpdateBlocked(out why)) { go(); return; }
            SetLu(Lu.Waiting, why);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            t.Tick += (s, e) => { if (UpdateBlocked(out why)) { SetLu(Lu.Waiting, why); return; } t.Stop(); go(); };
            t.Start();
        }

        // Automatic updates restart by themselves after a short notice; a manual one restarts at once.
        void ConfirmRestart(LauncherManifest m, string staged, bool auto)
        {
            SetLu(Lu.Ready, "Versione " + m.Version + " scaricata e verificata: pronta da installare.");
            if (!auto) { ApplyLauncherUpdate(m, staged); return; }
            if (dialog != null) { Toast("Aggiornamento del launcher pronto: installalo da Aggiornamenti", "info"); return; }
            int left = 20;
            var text = T("", "Body"); text.LineHeight = 21;
            Action say = () => text.Text = "La versione " + m.Version + " del launcher è stata scaricata e verificata. Il launcher si riavvia tra " + left + " secondi per installarla; impostazioni, salvataggi, personalizzazioni e motore restano come sono.";
            say();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            Border mine = null;
            timer.Tick += (s, e) =>
            {
                if (dialog != mine) { timer.Stop(); return; }
                if (--left <= 0) { timer.Stop(); CloseDialog(); ApplyLauncherUpdate(m, staged); return; }
                say();
            };
            ShowDialog("Aggiornamento del launcher pronto", null, text, 620,
                ("Riavvia e aggiorna", "PrimaryButton", () => { timer.Stop(); ApplyLauncherUpdate(m, staged); }),
                ("Più tardi", "BaseButton", () => { timer.Stop(); SetLu(Lu.Ready, "Versione " + m.Version + " pronta: si installa con Aggiorna launcher o al prossimo controllo."); }));
            mine = dialog; timer.Start();
        }

        void ApplyLauncherUpdate(LauncherManifest m, string staged)
        {
            string why;
            if (UpdateBlocked(out why)) { WhenIdle(() => ApplyLauncherUpdate(m, staged)); return; }
            try
            {
                SetLu(Lu.Installing, "Installazione aggiornamento");
                var psi = lu.HandOff(staged, m, Process.GetCurrentProcess().Id, Path.GetFileName(Custom.LauncherExe));
                Cfg["launcher_update_trying"] = m.Version;
                Process.Start(psi);
                Log.W("launcher update " + m.Version + " handed to the updater (" + psi.FileName + "); restarting");
                SetLu(Lu.Restarting, "Riavvio del launcher");
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                t.Tick += (s, e) => { t.Stop(); Application.Current.Shutdown(0); };
                t.Start();
            }
            catch (Exception e)
            {
                Log.W("launcher hand-off: " + e);
                SetLu(Lu.Error, "Aggiornamento non riuscito: " + e.Message);
                Error("Aggiornamento del launcher non riuscito", e.Message + "\n\nIl launcher installato non è stato modificato.");
            }
        }

        void SetLu(Lu state, string message)
        {
            luState = state; luMessage = message;
            if (state != Lu.Downloading) luProgress = null;
            UpdateLauncherCard();
        }

        void ShowLuProgress() { UpdateLauncherCard(); }

        void UpdateLauncherCard()
        {
            if (luStatus == null) return;
            bool busy = luState == Lu.Checking || luState == Lu.Downloading || luState == Lu.Verifying || luState == Lu.Waiting || luState == Lu.Installing || luState == Lu.Restarting;
            luStatus.Text = StatusText();
            luStatus.Foreground = luState == Lu.Error || luState == Lu.Failed ? Err : luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting ? Warn : luState == Lu.UpToDate || luState == Lu.Done ? Ok : (Brush)W.FindResource("TextBrush");
            luDetail.Text = DetailText();
            luDetail.Visibility = string.IsNullOrEmpty(luDetail.Text) ? Visibility.Collapsed : Visibility.Visible;
            luBar.Visibility = luState == Lu.Downloading || luState == Lu.Verifying || luState == Lu.Installing ? Visibility.Visible : Visibility.Collapsed;
            luBar.IsIndeterminate = luState != Lu.Downloading || luProgress == null;
            if (luProgress != null) { luBar.Maximum = 100; luBar.Value = luProgress.Percent; }
            luLatest.Text = Cfg["launcher_update_latest", ""] is string v && v.Length > 0 ? v : "—";
            luLast.Text = LastCheckText();
            luCheck.IsEnabled = !busy;
            luInstall.IsEnabled = !busy && (luAvail != null);
            luInstall.Visibility = luAvail != null ? Visibility.Visible : Visibility.Collapsed;
            luNotes.Children.Clear();
            if (luAvail != null && !string.IsNullOrWhiteSpace(luAvail.Notes))
            {
                var h = T("Novità della versione " + luAvail.Version, "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 6, 0, 4); luNotes.Children.Add(h);
                foreach (var line in NotesLines(luAvail.Notes)) luNotes.Children.Add(T(line, "Muted"));
            }
        }

        string StatusText()
        {
            switch (luState)
            {
                case Lu.Idle: return "Non ancora verificato in questa sessione.";
                case Lu.Downloading: return luProgress == null ? "Download in corso" : "Download in corso · " + luProgress.Percent + "%";
                case Lu.Failed: return "Aggiornamento non riuscito: versione precedente ripristinata.";
                default: return luMessage ?? "";
            }
        }
        string DetailText()
        {
            if (luState == Lu.Downloading && luProgress != null)
                return Util.Size(luProgress.Done) + " di " + Util.Size(luProgress.Total) + " · " + Util.Size((long)luProgress.BytesPerSecond) + "/s";
            if (luState == Lu.Failed) return luMessage;
            if (luState == Lu.Waiting) return "L'aggiornamento è già scaricato e verificato: si installa appena possibile, senza interrompere il gioco.";
            return null;
        }
        string LastCheckText()
        {
            long t; long.TryParse(Cfg["launcher_update_last", "0"], out t);
            return t > 0 ? new DateTime(t, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "mai";
        }
        static IEnumerable<string> NotesLines(string notes)
        {
            foreach (var raw in notes.Replace("\r\n", "\n").Split('\n').Take(40))
            {
                var l = raw.TrimEnd();
                if (l.Length == 0) continue;
                if (l.StartsWith("#")) l = l.TrimStart('#').Trim();
                else if (l.StartsWith("- ") || l.StartsWith("* ")) l = "• " + l.Substring(2);
                yield return l.Replace("**", "").Replace("`", "");
            }
        }

        Border LauncherCard()
        {
            luStatus = T("", "Body"); luStatus.FontWeight = FontWeights.SemiBold; luStatus.TextWrapping = TextWrapping.Wrap;
            luDetail = T("", "Muted");
            luLatest = T("—", "H2"); luLast = T("mai", "Body");
            luBar = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 2), Height = 6 };
            luNotes = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            luCheck = Btn("Verifica aggiornamenti", () => LauncherCheck(true), false, "");
            luInstall = Btn("Aggiorna launcher", () => LauncherInstall(false), true, "");
            var status = new StackPanel { Margin = new Thickness(0, 4, 0, 6) }; status.Children.Add(luStatus); status.Children.Add(luDetail); status.Children.Add(luBar);
            var card = Card("Launcher", "Questo programma. Si aggiorna da solo dalle versioni stabili pubblicate su GitHub, con firma digitale e controllo SHA-256; è indipendente dal motore.",
                Row("Versione installata", Custom.LauncherName, T(AppInfo.LauncherVersion, "H2")),
                Row("Ultima versione disponibile", "Versione stabile più recente pubblicata nel repository del progetto.", luLatest),
                Row("Ultima verifica", null, luLast),
                status, luNotes,
                Row("Aggiornamenti automatici", "Controlla all'avvio e ogni 6 ore; scarica e verifica da solo le nuove versioni e le installa riavviando il launcher, mai mentre giochi.",
                    Toggle(Cfg.Flag("launcher_update_auto", true), v => { Cfg.SetFlag("launcher_update_auto", v); if (v && luState == Lu.Idle) LauncherCheck(false); })),
                Buttons(luCheck, luInstall, Btn("Registro aggiornamenti", ShowUpdateLog, false, "")));
            card.Loaded += (s, e) => UpdateLauncherCard();
            return card;
        }

        // What happened in the last launcher updates, step by step: the updater's own log, the outcome it recorded and what
        // the launcher noted. Enough to tell why an update was undone, and to send on as it is.
        void ShowUpdateLog()
        {
            var text = UpdateReport();
            var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"), FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = Math.Max(220, Math.Min(520, W.ActualHeight - 320)), Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(10) };
            box.Loaded += (s, e) => box.ScrollToEnd();
            ShowDialog("Registro aggiornamenti", "Esito dell'ultimo aggiornamento del launcher e passaggi registrati da GIMZZY Updater.", box, 980,
                ("Copia", "PrimaryButton", () => { try { Clipboard.SetText(text); Toast("Registro copiato"); } catch (Exception e) { Toast("Copia non riuscita: " + e.Message); } }),
                ("Apri cartella dei registri", "BaseButton", () => { try { Process.Start("explorer.exe", "\"" + P.Logs + "\""); } catch (Exception e) { Toast(e.Message); } }),
                ("Chiudi", "BaseButton", null));
        }

        static string UpdateReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Custom.LauncherName + " " + AppInfo.LauncherVersion + " in " + P.Root);
            var last = SelfUpdater.LastResult(P.Root);
            if (last == null) sb.AppendLine("Nessun aggiornamento del launcher registrato in questa cartella.");
            else
            {
                var ini = last.Replace("\r\n", "\n").Split('\n').Select(l => l.Split(new[] { '=' }, 2)).Where(kv => kv.Length == 2).ToDictionary(kv => kv[0].Trim(), kv => kv[1].Trim());
                Func<string, string> g = k => { string v; return ini.TryGetValue(k, out v) ? v : ""; };
                sb.AppendLine("Ultimo aggiornamento: " + g("from") + " → " + g("to") + ", " + g("date").Replace('T', ' ') + ": " + (g("result") == "ok" ? "riuscito" : "non riuscito, versione precedente ripristinata"));
                if (g("reason").Length > 0) sb.AppendLine("Motivo: " + g("reason"));
            }
            sb.AppendLine();
            sb.AppendLine("--- GIMZZY Updater (UserData\\logs\\updater.log) ---");
            foreach (var l in Tail(Path.Combine(P.Logs, "updater.log"), 200)) sb.AppendLine(l);
            sb.AppendLine();
            sb.AppendLine("--- Launcher (UserData\\logs\\launcher.log, righe sugli aggiornamenti) ---");
            foreach (var l in Tail(P.LauncherLog, 4000).Where(l => l.Contains("launcher update") || l.Contains("launcher updated") || l.Contains(" started from ")).Reverse().Take(60).Reverse()) sb.AppendLine(l);
            return sb.ToString();
        }

        static IEnumerable<string> Tail(string file, int lines)
        {
            try
            {
                if (!File.Exists(file)) return new[] { "(registro assente)" };
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var all = new StreamReader(s, Encoding.UTF8).ReadToEnd().Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
                    return all.Skip(Math.Max(0, all.Count - lines)).ToList();
                }
            }
            catch (Exception e) { return new[] { "(non leggibile: " + e.Message + ")" }; }
        }

        // ---------- engine packages from the original ZIP ----------
        TextBlock pkgStatus; ProgressBar pkgBar;

        void PkgProgress(string text, double pct)
        {
            if (pkgStatus == null) return;
            pkgStatus.Text = text; pkgStatus.Visibility = Visibility.Visible;
            pkgBar.Visibility = Visibility.Visible; pkgBar.IsIndeterminate = pct < 0; if (pct >= 0) { pkgBar.Maximum = 100; pkgBar.Value = pct; }
        }
        void PkgDone() { if (pkgStatus == null) return; pkgStatus.Visibility = Visibility.Collapsed; pkgBar.Visibility = Visibility.Collapsed; }
        Action<InstallProgress> PkgReporter()
        {
            var ui = Dispatcher.CurrentDispatcher; var last = DateTime.MinValue;
            return p =>
            {
                if ((DateTime.UtcNow - last).TotalMilliseconds < 120 && p.Done != p.Total) return;
                last = DateTime.UtcNow;
                ui.BeginInvoke(new Action(() => PkgProgress(p.Total > 0 ? p.Step + " · " + (p.Done * 100 / p.Total) + "%" : p.Step + "…", p.Total > 0 ? p.Done * 100.0 / p.Total : -1)));
            };
        }

        void InstallFromFile()
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare un pacchetto del motore."); return; }
            if (pkgBusy || luBusy) { Toast("Un'installazione è già in corso", "info"); return; }
            string file;
            using (var d = new WinForms.OpenFileDialog { Title = "Pacchetto del motore GIMZZY (lo ZIP originale, così come l'hai scaricato)", Filter = "Archivio ZIP (*.zip)|*.zip" })
            { if (d.ShowDialog() != WinForms.DialogResult.OK) return; file = d.FileName; }
            AskHash(file, Sidecar(file));
        }

        // A checksum file published beside the ZIP ("<file>.sha256", "SHA256SUMS"…) fills the field; the user still confirms it.
        static (string hash, string from) Sidecar(string zip)
        {
            var dir = Path.GetDirectoryName(zip); var name = Path.GetFileName(zip);
            foreach (var c in new[] { zip + ".sha256", zip + ".sha256.txt", Path.Combine(dir, "SHA256SUMS"), Path.Combine(dir, "SHA256SUMS.txt"), Path.Combine(dir, "sha256.txt") })
            {
                try
                {
                    if (!File.Exists(c) || new FileInfo(c).Length > 64 * 1024) continue;
                    var lines = File.ReadAllLines(c);
                    var line = lines.FirstOrDefault(l => l.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) ?? (lines.Length == 1 ? lines[0] : null);
                    if (line == null) continue;
                    return (Sha256Text.Normalize(line), Path.GetFileName(c));
                }
                catch { }
            }
            return (null, null);
        }

        void AskHash(string file, (string hash, string from) pre, string problem = null)
        {
            var box = new TextBox { MaxWidth = 600, Margin = new Thickness(0, 10, 0, 0), Text = pre.hash ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
            var sp = new StackPanel();
            sp.Children.Add(T("Incolla l'hash SHA-256 pubblicato da chi distribuisce il pacchetto, nella pagina da cui l'hai scaricato. Spazi, a capo e maiuscole non contano. Il controllo si fa sullo ZIP così com'è: non estrarlo né ricomprimerlo.", "Body"));
            if (pre.from != null) { var n = T("Compilato dal file " + pre.from + " accanto allo ZIP: controlla che coincida con quello pubblicato.", "Muted"); n.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(n); }
            if (problem != null) { var p = T(problem, "Body"); p.Foreground = Err; p.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(p); }
            sp.Children.Add(box);
            ShowDialog("Verifica del pacchetto", Path.GetFileName(file) + " · " + Util.Size(new FileInfo(file).Length), sp, 700,
                ("Verifica", "PrimaryButton", () =>
                {
                    string hash;
                    try { hash = Sha256Text.Normalize(box.Text); }
                    catch (PackageException e) { AskHash(file, (box.Text, pre.from), e.Message); return; }
                    Preview(file, hash);
                }),
                ("Annulla", "GhostButton", null));
        }

        // The hash, then what the archive is and what installing it would do, before anything changes.
        void Preview(string file, string hash)
        {
            pkgBusy = true;
            Show("updates");
            var report = PkgReporter();
            Bg(() =>
            {
                report(new InstallProgress("Verifica integrità"));
                var actual = Sha256Text.OfFile(file, (d, t) => report(new InstallProgress("Verifica integrità", d, t)));
                if (!Sha256Text.Same(actual, hash))
                    throw new PackageException(ProblemKind.Integrity, "L'hash SHA-256 del file non è quello pubblicato: il file è diverso dall'originale (scaricato male, modificato o ricompresso). Non è stato installato nulla.\n\nAtteso:    " + hash + "\nCalcolato: " + actual);
                report(new InstallProgress("Lettura del pacchetto"));
                using (var z = PackageInstaller.OpenZip(file)) { var plan = PackageInstaller.Prepare(file, z); plan.Sha256 = actual; return plan; }
            }, plan => { pkgBusy = false; PkgDone(); ShowPlan(file, hash, plan); },
            ex => { pkgBusy = false; PkgDone(); PackageError(ex); });
        }

        void PackageError(Exception ex)
        {
            var pe = ex as PackageException;
            Error(pe != null ? pe.Title : "Pacchetto non installato", ex.Message);
        }

        void ShowPlan(string file, string hash, PackagePlan plan)
        {
            var inst = Updater.Installed();
            int cmp = plan.Version == null ? 1 : Semver.Compare(plan.Version, inst.version);
            var sp = new StackPanel();
            sp.Children.Add(Check(true, "Integrità verificata", "SHA-256 identico a quello pubblicato (" + plan.Sha256.Substring(0, 16) + "…)."));
            sp.Children.Add(Check(cmp > 0, cmp > 0 ? "Aggiornamento: " + inst.version + " → " + plan.Version : cmp == 0 ? "Stessa versione già installata (" + inst.version + "): verrà reinstallata" : "Versione precedente: " + inst.version + " → " + plan.Version,
                plan.Version == null ? "Il pacchetto non dichiara la versione." : "Versione letta da " + plan.VersionSource + ".", cmp <= 0));
            sp.Children.Add(Check(true, "Struttura riconosciuta", (plan.Container != null ? "Cartella del pacchetto \"" + plan.Container + "\" · " : plan.BinOnly ? "Solo i file del motore · " : "") +
                plan.BinFiles.Count + " file in bin\\" + (plan.RootFiles.Count > 0 ? " · " + plan.RootFiles.Count + " file accanto (" + string.Join(", ", plan.RootFiles.Take(4).Select(f => f.rel)) + (plan.RootFiles.Count > 4 ? "…" : "") + ")" : "") +
                (plan.EmptyDirs.Count > 0 ? " · " + plan.EmptyDirs.Count + " cartelle vuote" : "") + "."));
            foreach (var w in plan.Warnings) sp.Children.Add(Check(false, "Da sapere", w, true));
            if (plan.Ignored.Count > 0) sp.Children.Add(Check(true, plan.Ignored.Count + " elementi non installati", string.Join("\n", plan.Ignored.Take(5).Select(i => i.path + ": " + i.why)) + (plan.Ignored.Count > 5 ? "\n…" : "")));
            if (plan.Notes.Count > 0)
            {
                var h = T("Novità (" + plan.NotesSource + ")", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 10, 0, 4); sp.Children.Add(h);
                sp.Children.Add(new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(string.Join("\n", plan.Notes), "Muted") });
            }
            var keep = T("Restano come sono: salvataggi, impostazioni grafiche e dei controller, personalizzazioni, cache degli shader, percorsi scelti e options.ini (si aggiungono solo le opzioni nuove). Prima di installare viene creato un backup; se qualcosa non va, la versione attuale torna al suo posto da sola.", "Muted");
            keep.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(keep);
            var body = new ScrollViewer { Content = sp, MaxHeight = Math.Max(260, W.ActualHeight - 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var label = cmp > 0 ? "Installa " + plan.Version : cmp == 0 ? "Reinstalla" : "Torna alla " + plan.Version;
            ShowDialog(plan.Version != null ? "GIMZZY " + plan.Version : "Pacchetto del motore", Path.GetFileName(file), body, 760,
                (label, cmp >= 0 ? "PrimaryButton" : "DangerButton", () => InstallPackage(file, hash)),
                ("Annulla", "GhostButton", null));
        }

        void InstallPackage(string file, string hash)
        {
            if (Run.Running) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare."); return; }
            pkgBusy = true;
            Show("updates");
            var report = PkgReporter();
            Bg(() => Updater.Install(file, hash, null, report), r =>
            {
                pkgBusy = false; PkgDone();
                var msg = "È installata la versione " + r.Version + " del motore (prima: " + r.PreviousVersion + ").\nBackup della versione precedente: " + Path.GetFileName(r.BackupDir) + " (Aggiornamenti > Backup e ripristino).";
                if (r.AddedOptions.Count > 0) msg += "\n\nNuove opzioni aggiunte a options.ini, con i valori del pacchetto: " + string.Join(", ", r.AddedOptions) + ". Le tue sono rimaste invariate.";
                if (r.KeptUserFiles.Count > 0) msg += "\n\nConservati i tuoi file di impostazioni: " + string.Join(", ", r.KeptUserFiles) + ".";
                msg += "\n\nSalvataggi, impostazioni, cache degli shader e personalizzazioni non sono stati toccati.";
                Info("Aggiornamento completato", msg);
                Show("updates"); FixAfterUpdate();
            }, ex => { pkgBusy = false; PkgDone(); PackageError(ex); Show("updates"); });
        }

        Border EngineCard(UIElement manifestRows, ProgressBar prog, UIElement result)
        {
            var inst = Updater.Installed();
            var feats = new WrapPanel();
            foreach (var f in AppInfo.RequiredFeatures) feats.Children.Add(Chip(f, inst.features.Contains(f) ? Ok : Muted));
            pkgStatus = T("", "Muted"); pkgStatus.Visibility = Visibility.Collapsed;
            pkgBar = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 4), Height = 6 };
            return Card("Motore GIMZZY", "Il programma in bin\\ che esegue il gioco. Si aggiorna con il pacchetto ZIP originale, verificato con il suo SHA-256: è indipendente dal launcher.",
                Row("Versione del motore", inst.build, T(inst.version, "H2")),
                Row("Installa da file ZIP", "Scegli lo ZIP così come l'hai scaricato, anche se contiene altre cartelle o file accanto a bin\\: il launcher riconosce la struttura, mostra versione e novità e chiede conferma.",
                    Btn("Installa da file ZIP…", () => InstallFromFile(), true, "")),
                pkgStatus, pkgBar,
                T("Modifiche GIMZZY dichiarate dal motore installato:", "Muted"), feats,
                manifestRows, prog, result);
        }
    }
}
