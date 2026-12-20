// The scenarios, in the order a person would meet them: from the first start to an install cut by closing the window.
// Each one says what it checked; a failure leaves a screenshot and does not stop the ones after it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using static UiTest.Program;

namespace UiTest
{
    static class Scenarios
    {
        const string Alfa = "collaudo/port-alfa", Beta = "collaudo/port-beta", Lento = "collaudo/lento";
        static string pkgs, engine, alfa100, gamma;
        static FakeAsset lento;
        static readonly DateTime T0 = DateTime.UtcNow.AddDays(-10);

        public static void Prepare(string dir, string engineExe)
        {
            pkgs = dir; engine = engineExe;
            Directory.CreateDirectory(dir);
            alfa100 = TestPackages.Full(dir, engine, "collaudo-alfa", "Collaudo Alfa", "1.0.0");
            var a = Hub.Repo(Alfa);
            a.Releases.Add(Rel("v1.0.0", 0, alfa100));
            a.Releases.Add(Rel("v1.1.0", 1, TestPackages.Update(dir, "collaudo-alfa", "Collaudo Alfa", "1.0.0", "1.1.0")));
            // 1.2.0 has both: from 1.0.0 the update package does not fit, so the FULL one is the one to take
            a.Releases.Add(Rel("v1.2.0", 2, TestPackages.Update(dir, "collaudo-alfa", "Collaudo Alfa", "1.1.0", "1.2.0"), TestPackages.Full(dir, engine, "collaudo-alfa", "Collaudo Alfa", "1.2.0")));
            Hub.Repo(Beta).Releases.Add(Rel("v1.0.0", 0, TestPackages.Full(dir, engine, "collaudo-beta", "Collaudo Beta", "1.0.0")));
            lento = FakeAsset.Of(TestPackages.Large(dir, engine, "collaudo-lento", "Collaudo Lento", "1.0.0", 128), 3 << 20);
            lento.CutOnceAt = lento.Size / 7;
            Hub.Repo(Lento).Releases.Add(new FakeRelease { Tag = "v1.0.0", Title = "v1.0.0", Published = T0, Assets = { lento } });
            gamma = TestPackages.Large(dir, engine, "collaudo-gamma", "Collaudo Gamma", "1.0.0", 192);
        }

        static FakeRelease Rel(string tag, int day, params string[] files)
        {
            var r = new FakeRelease { Tag = tag, Title = tag, Published = T0.AddDays(day), Body = "Collaudo " + tag };
            foreach (var f in files) r.Assets.Add(FakeAsset.Of(f));
            return r;
        }

        public static void RunAll()
        {
            Scenario("Avvio e inattività", () =>
            {
                Start();
                var s = Measure("dopo l'avvio, inattivo 15 s", 15);
                Say("CPU a riposo " + s.CpuPct.ToString("0.00") + "% · " + s.PrivateMb.ToString("0") + " MB privati");
                Check(s.CpuPct < 3, "CPU a riposo sopra il 3%: " + s.CpuPct.ToString("0.00") + "%");
            });
            Scenario("Navigazione tra tutte le pagine (4 giri)", Navigation);
            Scenario("Ricerca nelle impostazioni", Search);
            Scenario("Importazione di un port da ZIP", ImportZip);
            Scenario("Repository GitHub associato al port", Associate);
            Scenario("Aggiornamento di un port con una versione saltata (pacchetto FULL)", UpdateSkipping);
            Scenario("Installazione da una fonte GitHub, senza ZIP manuale", InstallFromSource);
            Scenario("Aggiorna tutti: incrementale, prerelease esclusa", UpdateAll);
            Scenario("Download: un solo download, interruzione e ripresa, pausa, annullamento", DownloadControls);
            Scenario("Chiusura della finestra durante un'installazione (Attendi)", CloseDuringInstall);
            Scenario("Cambio del port attivo e ritorno", SwitchPort);
            Scenario("Testo digitato e posizione di scorrimento dopo un aggiornamento della pagina", KeepState);
            Scenario("Nessuna ricostruzione delle pagine a riposo, CPU per pagina", IdlePages);
            Scenario("Errori: server, limite di richieste, repository non valido", Errors);
            Scenario("Disinstallazione con conferma", Uninstall);
            Scenario("Profilo grafico e qualità degli effetti: cambio e ritorno", RenderProfiles);
            Scenario("Ogni pulsante di ogni pagina", EveryButton);
            Scenario("Chiusura forzata durante un'installazione e ripristino al riavvio", ForcedClose);
            Scenario("Causa del consumo di CPU: un effetto alla volta", EffectCosts);
            Scenario("Fine sessione: memoria e risorse", () =>
            {
                EnsureRunning();
                var s = Measure("fine sessione, inattivo 15 s", 15);
                Say(s.PrivateMb.ToString("0") + " MB privati · CPU " + s.CpuPct.ToString("0.00") + "% · " + s.Handles + " handle · " + s.Gdi + " GDI");
            });
        }

        // ---------- helpers ----------
        static void EnsureRunning()
        {
            U.Proc.Refresh();
            if (U.Proc.HasExited) { Notes.Add("Il launcher era chiuso: riavviato dal collaudo."); Start(); }
        }

        // A page through its rail item, by a real click; the time until the page is built and its title is there.
        static double Go(string key)
        {
            L.Read();
            var clock = Stopwatch.StartNew();
            U.Nav(key);
            L.WaitFor(l => l == "uitest build " + key, 15, "costruzione della pagina «" + key + "»");
            Ui.WaitTrue(() => U.ById("page-scroll") != null || key == "home", 10, "contenuto della pagina «" + key + "»");
            return clock.Elapsed.TotalMilliseconds;
        }

        // A dialog button by its label, searched in every window of the process (the attached window can
        // be stale after a rebuild), preferring the dialog's own buttons over a same-named page button.
        static AutomationElement FindDialogButton(string name)
        {
            var buttons = U.ProcessButtons().Where(b => Safe(() => b.Current.IsEnabled) && Safe(() => Ui.Name(b) == name)).ToList();
            return buttons.FirstOrDefault(b => Safe(() => (b.Current.AutomationId ?? "").StartsWith("dialog-"))) ?? buttons.FirstOrDefault();
        }
        static bool Safe(Func<bool> read) { try { return read(); } catch (Exception) { return false; } }
        static AutomationElement DialogButton(string name, double seconds = 15)
            => Ui.Wait(() => FindDialogButton(name), seconds, "pulsante «" + name + "» del dialogo");
        static void WaitDialog(string titlePart, double seconds)
            => L.WaitFor(l => l.StartsWith("uitest dialog ") && l.Contains(titlePart), seconds, "dialogo «" + titlePart + "»");
        static string WaitToast(string part, double seconds)
            => L.WaitFor(l => l.StartsWith("uitest toast ") && l.Contains(part), seconds, "messaggio «" + part + "»");
        // The row of an installed port, by the HelpText its buttons carry, searched in every window of
        // the process like the dialog buttons: the attached window can be stale while a page is swapped.
        static string PortRow(string name) => U.ProcessButtons()
            .Select(b => { try { return b.Current.HelpText ?? ""; } catch (Exception) { return ""; } })
            .FirstOrDefault(h => h == name || h.StartsWith(name + " "));
        static List<string> DialogButtonsSeen() => U.ProcessButtons()
            .Where(b => Safe(() => (b.Current.AutomationId ?? "").StartsWith("dialog-")))
            .Select(b => { try { return Ui.Name(b); } catch (Exception) { return "?"; } }).Distinct().ToList();
        static List<string> PortRowsSeen() => U.ProcessButtons()
            .Select(b => { try { return b.Current.HelpText ?? ""; } catch (Exception) { return ""; } })
            .Where(h => h.Length > 0).Distinct().ToList();
        // An installed port's row, waited for as a condition, not read once: the page build is logged
        // before the page is swapped in, so under load the row can reach the automation tree seconds
        // after «Port installato» (Release run 50571718583: the instant check failed at 8.7 s with the
        // install already done). The failure says what was actually on screen.
        static void WaitPortRow(string name, double seconds = 60)
        {
            try { Ui.WaitTrue(() => PortRow(name) != null, seconds, "riga di " + name + " in Gestione port"); }
            catch (UiFailure)
            {
                string title = null; try { title = U.DialogTitle(); } catch (Exception) { }
                var rows = PortRowsSeen(); var buttons = DialogButtonsSeen();
                throw new UiFailure(name + " non risulta installato entro " + seconds + " s: dialogo «" + (title ?? "nessuno") +
                    "», pulsanti del dialogo: " + (buttons.Count > 0 ? string.Join(", ", buttons) : "nessuno") +
                    ", righe viste: " + (rows.Count > 0 ? string.Join("; ", rows.Take(12)) : "nessuna"));
            }
        }

        // ---------- scenarios ----------
        static void Navigation()
        {
            var keys = U.All(ControlType.RadioButton).Select(r => r.Current.AutomationId ?? "").Where(id => id.StartsWith("nav-")).Select(id => id.Substring(4)).ToList();
            Check(keys.Count >= 10, "voci della barra laterale trovate: " + keys.Count);
            var times = new Dictionary<string, List<double>>();
            for (int round = 1; round <= 4; round++)
            {
                foreach (var k in keys)
                {
                    var ms = Go(k);
                    if (!times.ContainsKey(k)) times[k] = new List<double>();
                    times[k].Add(ms);
                }
                Go("home");
                Thread.Sleep(2000);
                Measure("navigazione, dopo il giro " + round);
            }
            var first = Samples[Samples.Count - 3]; var last = Samples[Samples.Count - 1];
            Say(keys.Count + " pagine");
            // every repeat printed, not only the median: the old max-only criterion failed a page whose
            // printed median was 934 ms, on one unprinted round over 3 s (Release run 50563064415)
            Say("tempi (primo giro / giri successivi, ms): " + string.Join(", ", times.Select(t => t.Key + " " + t.Value[0].ToString("0") + " / " + string.Join(" ", t.Value.Skip(1).Select(x => x.ToString("0"))))));
            Say("memoria privata dal giro 2 al giro 4: " + (last.PrivateMb - first.PrivateMb).ToString("+0.0;-0.0") + " MB");
            Check(last.PrivateMb - first.PrivateMb < 80, "la memoria cresce di " + (last.PrivateMb - first.PrivateMb).ToString("0") + " MB tra il secondo e il quarto giro delle stesse pagine");
            var slow = times.Where(t => Perf.IsSlow(t.Value))
                .Select(t => t.Key + " (mediana " + Perf.Median(t.Value.Skip(1)).ToString("0") + " ms, giri " + string.Join(" ", t.Value.Skip(1).Select(x => x.ToString("0"))) + ")").ToList();
            Check(slow.Count == 0, "pagine lente dopo la prima apertura (mediana o almeno due giri oltre 3 s): " + string.Join(", ", slow));
        }

        static void Search()
        {
            Go("home");
            var box = Ui.Wait(() => U.ById("SearchBox"), 10, "campo di ricerca");
            U.Click(box);
            U.Type(box, "risoluzione");
            Ui.WaitTrue(() => (U.PageTitle() ?? "").StartsWith("Risultati per"), 10, "pagina dei risultati");
            var scroll = U.ById("page-scroll");
            var hit = Ui.Wait(() => scroll.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>()
                .FirstOrDefault(t => (t.Current.Name ?? "").StartsWith("Risoluzione", StringComparison.OrdinalIgnoreCase)), 10, "risultato «Risoluzione…»");
            Say("trovato «" + hit.Current.Name + "»");
            U.Click(hit);
            Ui.WaitTrue(() => { var t = U.PageTitle(); return t != null && !t.StartsWith("Risultati per"); }, 10, "apertura della pagina del risultato");
            Say("aperta la pagina «" + U.PageTitle() + "»");
            U.Keys("{ESC}");
        }

        static void ImportZip()
        {
            Go("ports");
            U.Press("Importa port…");
            U.ChooseFile(alfa100);
            WaitDialog("Collaudo Alfa", 90);
            Say("anteprima: " + U.DialogTitle());
            U.Press(DialogButton("Installa"));
            WaitDialog("Port installato", 120);
            U.Press(DialogButton("Più tardi"));
            Ui.WaitTrue(() => PortRow("Collaudo Alfa 1.0.0") != null, 20, "riga di Collaudo Alfa 1.0.0 in Gestione port");
        }

        static void Associate()
        {
            Go("ports");
            U.Press("Repository…", "Collaudo Alfa");
            WaitDialog("Aggiornamenti di Collaudo Alfa", 10);
            var box = Ui.Wait(() => U.ById("repo-association"), 10, "campo del repository");
            U.Click(box); U.Keys("^a"); U.Type(box, Alfa);
            U.Press(DialogButton("Salva"));
            WaitToast("da " + Alfa, 10);
        }

        static void UpdateSkipping()
        {
            Go("ports");
            U.Press("Controlla aggiornamenti");
            U.Press("Aggiorna", "Collaudo Alfa 1.0.0", 45);
            WaitDialog("Aggiornare Collaudo Alfa", 10);
            U.Press(DialogButton("Scarica e installa"));
            var dl = L.WaitFor(l => l.StartsWith("port download: " + Alfa), 30, "inizio del download");
            Say(dl.Substring("port download: ".Length));
            Check(dl.Contains("1.2.0-full.zip"), "da 1.0.0 a 1.2.0 doveva scaricare il pacchetto FULL, invece: " + dl);
            // the confirmation may still be closing: the outcome is the next dialog
            var done = Ui.Wait(() => U.DialogTitle() is string t && !t.StartsWith("Aggiornare") ? t : null, 120, "esito dell'aggiornamento");
            Check(done.StartsWith("Aggiornamento completato"), "invece dell'aggiornamento è comparso il dialogo «" + done + "»");
            U.Press(DialogButton("Più tardi"));
            Ui.WaitTrue(() => U.DialogTitle() == null, 10, "chiusura del dialogo");
            Ui.WaitTrue(() => PortRow("Collaudo Alfa 1.2.0") != null, 20, "riga di Collaudo Alfa 1.2.0");
        }

        static void InstallFromSource()
        {
            Go("ports");
            var box = Ui.Wait(() => U.ById("repo-box"), 10, "campo «Importa un port» › repository");
            U.Click(box); U.Type(box, Beta); U.Keys("{ENTER}");
            WaitToast(Beta + " aggiunto alle fonti", 10);
            U.Press("Controlla aggiornamenti");
            U.Press("Installa", Beta, 45);
            WaitDialog("Collaudo Beta", 90);
            U.Press(DialogButton("Installa"));
            WaitDialog("Port installato", 120);
            U.Press(DialogButton("Più tardi"));
            Go("ports");
            Ui.WaitTrue(() => PortRow("Collaudo Beta 1.0.0") != null, 20, "riga di Collaudo Beta 1.0.0");
            Check(U.Button("Repository…", "Collaudo Beta") != null, "Collaudo Beta non risulta nella scheda degli aggiornamenti");
        }

        static void UpdateAll()
        {
            Hub.Repo(Alfa).Releases.Add(Rel("v1.3.0", 3, TestPackages.Update(pkgs, "collaudo-alfa", "Collaudo Alfa", "1.2.0", "1.3.0"), TestPackages.Full(pkgs, engine, "collaudo-alfa", "Collaudo Alfa", "1.3.0")));
            Hub.Repo(Beta).Releases.Add(Rel("v1.1.0", 3, TestPackages.Full(pkgs, engine, "collaudo-beta", "Collaudo Beta", "1.1.0")));
            var pre = Rel("v2.0.0-beta.1", 4, TestPackages.Full(pkgs, engine, "collaudo-beta", "Collaudo Beta", "2.0.0-beta.1"));
            pre.Prerelease = true;
            Hub.Repo(Beta).Releases.Add(pre);
            Go("ports");
            U.Press("Controlla aggiornamenti");
            U.Press("Aggiorna tutti (2)", null, 45);
            Check(!U.HasText("Disponibile v2.0.0-beta.1"), "la prerelease è proposta a un port che segue solo le versioni stabili");
            WaitDialog("Aggiornare 2 port?", 10);
            U.Press(DialogButton("Aggiorna tutti"));
            Ui.WaitTrue(() => U.DialogTitle() == null, 15, "chiusura del dialogo di conferma");
            // each port that finishes says so; anything else stopping the queue is a failure
            var until = DateTime.Now.AddSeconds(180);
            while (!(PortRow("Collaudo Alfa 1.3.0") != null && PortRow("Collaudo Beta 1.1.0") != null))
            {
                var t = U.DialogTitle();
                if (t != null)
                {
                    Check(t.StartsWith("Aggiornamento completato"), "è comparso il dialogo «" + t + "»");
                    U.Press(DialogButton("Più tardi"));
                }
                if (DateTime.Now > until) throw new TimeoutException("Collaudo Alfa 1.3.0 e Collaudo Beta 1.1.0 non installati entro 180 s");
                Thread.Sleep(500);
            }
            if (U.DialogTitle() is string last && last.StartsWith("Aggiornamento completato")) U.Press(DialogButton("Più tardi"));
            L.WaitFor(l => l.StartsWith("port download: ") && l.Contains("1.3.0-update-from-1.2.0.zip"), 10, "da 1.2.0 a 1.3.0 il pacchetto incrementale");
            var downloads = L.Seen.Where(l => l.StartsWith("port download: ")).ToList();
            Check(!downloads.Any(l => l.Contains("2.0.0-beta.1")), "è stata scaricata la prerelease");
            Say("scaricati: " + string.Join("; ", downloads.Skip(downloads.Count - 2).Select(l => l.Substring(15))));
        }

        static string LentoPart() => Directory.GetFiles(Path.Combine(Root, "UserData"), lento.Name + ".part", SearchOption.AllDirectories).FirstOrDefault();
        static long Size(string f) { try { return f != null && File.Exists(f) ? new FileInfo(f).Length : -1; } catch (IOException) { return -1; } }

        static void DownloadControls()
        {
            Go("ports");
            var box = Ui.Wait(() => U.ById("repo-box"), 10, "campo del repository");
            U.Click(box); U.Type(box, Lento); U.Keys("{ENTER}");
            WaitToast(Lento + " aggiunto alle fonti", 10);
            U.Press("Controlla aggiornamenti");
            U.Press("Installa", Lento, 45);
            L.WaitFor(l => l == "uitest build download", 10, "pagina Download");
            var part = Ui.Wait(LentoPart, 20, "file .part del download");
            // the connection is cut once: the download goes on from where it was (a request with Range)
            Ui.WaitTrue(() => Hub.Requests.Any(r => r.Contains(lento.Name) && r.Contains(" Range ")), 90, "ripresa con Range dopo l'interruzione della connessione");
            Say("ripreso con Range dopo l'interruzione a " + (lento.Size / 7 >> 20) + " MB");
            // a second download while one is running is refused, with a message
            Go("ports");
            U.Press("Installa", Lento, 15);
            WaitToast("Un download è già in corso", 10);
            Say("secondo download rifiutato con un messaggio");
            if (!(U.PageTitle() ?? "").StartsWith("Download")) Go("download");
            // pause: the file stops growing; resume: it grows again
            U.Press("Pausa");
            Thread.Sleep(1500);
            long a = Size(part); Thread.Sleep(3000); long b = Size(part);
            Check(b - a <= 256 * 1024, "in pausa il file è cresciuto di " + (b - a) + " byte");
            U.Press("Riprendi");
            Thread.Sleep(3000);
            long c = Size(part);
            Check(c > b, "dopo Riprendi il file non cresce");
            Say("pausa: +" + (b - a) + " byte in 3 s · ripresa: +" + ((c - b) >> 10) + " KB in 3 s");
            Measure("durante un download a 3 MB/s", 5);
            U.Press("Annulla");
            WaitDialog("Annullare il download?", 10);
            U.Press(DialogButton("Annulla il download"));
            WaitToast("Download annullato", 15);
            Ui.WaitTrue(() => !File.Exists(part), 10, "eliminazione della parte scaricata");
        }

        // Close the window while the install runs and choose «Attendi»: the launcher stays open, the
        // install finishes for real and the port is listed. Every step waits on its condition, however
        // the race lands: the close dialog can be replaced by «Port installato» if the install ends
        // first, and the installed row reaches the automation tree after the page swap, not with the
        // dialog (Release run 50571718583 failed on the instant row check, install already done).
        static void CloseDuringInstall()
        {
            EnsureRunning();
            lento.BytesPerSecond = 0;
            Go("ports");
            U.Press("Installa", Lento, 15);
            WaitDialog("Collaudo Lento", 180);
            U.Press(DialogButton("Installa", 60));
            U.RequestClose();
            WaitDialog("Installazione in corso", 30);
            Say("alla chiusura: dialogo «Installazione in corso», pulsanti: " + string.Join(", ", DialogButtonsSeen()));
            Measure("durante l'installazione di 128 MB");
            // «Attendi», unless the install finished first and its outcome dialog already replaced it
            var until = DateTime.Now.AddSeconds(90);
            bool waited = false;
            while (DateTime.Now < until && !waited)
            {
                var attendi = FindDialogButton("Attendi");
                if (attendi != null) { U.Press(attendi); waited = true; break; }
                string title = null; try { title = U.DialogTitle(); } catch (Exception) { }
                if (title != null && (title.StartsWith("Port installato") || title.StartsWith("Aggiornamento completato")))
                { Say("l'installazione è finita prima di «Attendi» («" + title + "»)"); break; }
                Thread.Sleep(250);
            }
            Check(waited || (U.DialogTitle() ?? "").StartsWith("Port installato"),
                "né «Attendi» né «Port installato» entro 90 s: dialogo «" + (U.DialogTitle() ?? "nessuno") +
                "», pulsanti del dialogo: " + string.Join(", ", DialogButtonsSeen()));
            // the outcome dialog, then its «Più tardi» (or OK): waited as a condition, with the install
            // itself given the same generous time the preview got
            var done = Ui.Wait(() => FindDialogButton("Più tardi") ??
                    ((U.DialogTitle() ?? "").StartsWith("Port installato") ? FindDialogButton("OK") : null), 180,
                "pulsante «Più tardi» del dialogo «Port installato» (dialogo visto: «" + (U.DialogTitle() ?? "nessuno") + "»)");
            U.Press(done);
            U.Proc.Refresh();
            Check(!U.Proc.HasExited, "il launcher si è chiuso");
            Go("ports");
            try { WaitPortRow("Collaudo Lento 1.0.0", 45); }
            catch (UiFailure) { Go("ports"); WaitPortRow("Collaudo Lento 1.0.0", 45); }
            Say("dopo «Attendi» l'installazione è finita e Collaudo Lento 1.0.0 è in Gestione port");
        }

        static void SwitchPort()
        {
            EnsureRunning();
            Go("ports");
            U.Press("Attiva", "Collaudo Alfa");
            Say(WaitToast("pronto per giocare", 60).Substring(13));
            Ui.WaitTrue(() => U.Button("Attiva", "Collaudo Alfa") == null, 10, "Collaudo Alfa in uso");
            var builtin = Ui.Wait(() => U.All(ControlType.Button).FirstOrDefault(b => Ui.Name(b) == "Attiva" && !(b.Current.HelpText ?? "").StartsWith("Collaudo")), 10, "port incluso nel pacchetto");
            var name = builtin.Current.HelpText;
            U.Press(builtin);
            WaitToast(name + " pronto per giocare", 60);
            Say("Collaudo Alfa 1.3.0, poi di nuovo " + name);
        }

        static void KeepState()
        {
            EnsureRunning();
            Go("ports");
            var box = Ui.Wait(() => U.ById("repo-box"), 10, "campo del repository");
            const string typed = "collaudo/scritto-a-meta";
            U.Click(box); U.Type(box, typed);
            double before = -1;
            var sv = U.ById("page-scroll");
            if (sv != null && sv.TryGetCurrentPattern(ScrollPattern.Pattern, out var sp) && ((ScrollPattern)sp).Current.VerticallyScrollable) { U.ScrollTo(60); before = U.ScrollPercent(); }
            // the page drawn again: its rail item clicked (the focus leaves the field), then a check that ends with a refresh
            L.Read();
            U.Nav("ports");
            L.WaitFor(l => l == "uitest build ports", 10, "aggiornamento della pagina");
            Thread.Sleep(600);
            Check(Ui.Value(U.ById("repo-box")) == typed, "il testo digitato non c'è più dopo l'aggiornamento della pagina: «" + Ui.Value(U.ById("repo-box")) + "»");
            if (before >= 0)
            {
                var after = U.ScrollPercent();
                Check(Math.Abs(after - before) < 3, "posizione di scorrimento " + before.ToString("0") + "% prima, " + after.ToString("0") + "% dopo");
                Say("scorrimento " + before.ToString("0") + "% conservato");
            }
            else Say("pagina non scorrevole a questa risoluzione: scorrimento non verificato");
            // a refresh the user did not ask for: the update check ending while the text is still there
            L.Read();
            var check = U.WaitButton("Controlla aggiornamenti");
            U.Press(check);
            L.WaitFor(l => l == "uitest build ports", 30, "aggiornamento della pagina a fine controllo");
            Thread.Sleep(800);
            Check(Ui.Value(U.ById("repo-box")) == typed, "il testo digitato non c'è più dopo il controllo degli aggiornamenti");
            Say("testo conservato dopo due aggiornamenti della pagina");
            Ui.SetValue(U.ById("repo-box"), "");
        }

        // The launcher started again with one effect left out (or a cache added) at a time, the same pages measured at rest:
        // what each one costs on this machine. A diagnosis, not a pass or fail: it fails only if the launcher does.
        static void EffectCosts()
        {
            // vetro liquido in every variant but the opaque one: the material of Qualità massima, whatever this machine would pick
            var variants = new[] { ("liquido", "tutto attivo"), ("liquido,still", "senza animazioni"), ("liquido,noworldfx", "senza shader dello sfondo"), ("liquido,nolens", "senza shader del vetro"),
                ("liquido,noblur", "senza sfocature"), ("opaco", "superfici opache"), ("liquido,nocache", "sfondo senza cache bitmap"),
                ("liquido,perfpause", "letture di Prestazioni ferme") };
            var pages = new[] { "home", "perf", "updates" };
            var table = new List<string>();
            var shots = new Dictionary<string, string>();
            foreach (var (fx, label) in variants)
            {
                Stop();
                Start(fx);
                Thread.Sleep(20000);   // past the checks the launcher starts on its own after opening (updates of ports and launcher)
                // Home as Windows composes it on screen, with and without the scene's cache: the cache must not soften it
                if (fx == "liquido" || fx == "liquido,nocache")
                {
                    U.Front(); Thread.Sleep(1500);
                    var file = Path.Combine(Out, fx == "liquido" ? "sfondo-con-cache.png" : "sfondo-senza-cache.png");
                    U.Screenshot(file);
                    shots[fx] = file;
                }
                var line = label.PadRight(28);
                foreach (var k in pages)
                {
                    if (k != "home") Go(k);   // a fresh start opens on Home
                    Thread.Sleep(2500);
                    var s = Measure("«" + k + "» " + label + ", inattivo 10 s", 10);
                    line += (k + " " + s.CpuPct.ToString("0.0") + "%").PadRight(18);
                }
                table.Add(line);
                Console.WriteLine("  " + line);
            }
            Notes.Add("CPU a riposo per variante (percentuale di tutti i processori, 10 s per pagina):");
            foreach (var l in table) Notes.Add("  " + l);
            Stop();
            Start();
            Say(table.Count + " varianti misurate, vedi note");
            L.Read();
            var cacheLine = L.Seen.LastOrDefault(l => l.Contains("world cache:"));
            if (cacheLine != null) Say(cacheLine.Substring(cacheLine.IndexOf("world cache:")));
            if (shots.Count == 2)
            {
                var (diff, sharpWith, sharpWithout) = Pixels.Compare(shots["liquido"], shots["liquido,nocache"]);
                double ratio = sharpWithout > 0 ? sharpWith / sharpWithout : 1;
                Say("Home sullo schermo, con e senza cache: differenza media di luminosità " + diff.ToString("0.00") + " su 255, nitidezza con cache " + (ratio * 100).ToString("0.0") + "% di quella senza");
                Check(ratio >= .95, "lo sfondo in cache è meno nitido: " + (ratio * 100).ToString("0.0") + "% della nitidezza senza cache");
                Check(diff < 4, "lo sfondo in cache è diverso da quello senza cache: differenza media " + diff.ToString("0.00") + " livelli");
            }
        }

        static void IdlePages()
        {
            EnsureRunning();
            var report = new List<string>(); var bad = new List<string>();
            foreach (var k in new[] { "home", "ports", "download", "perf", "updates" })
            {
                if (U.ById("nav-" + k) == null) continue;
                Go(k);
                // past the page's entrance and the scene's change of colour, and past the frames still being drawn for them
                Thread.Sleep(8000);
                L.Read(); int seen = L.Seen.Count;
                var s = Measure("pagina «" + k + "», inattivo 12 s", 12);
                L.Read();
                var builds = L.Seen.Skip(seen).Count(l => l.StartsWith("uitest build "));
                report.Add(k + " " + s.CpuPct.ToString("0.00") + "% CPU del processo, interfaccia " + s.UiPct.ToString("0.0") + "%, " + s.Frames.ToString("0.0") + " fotogrammi/s, " + builds + " ricostruzioni");
                if (builds > 0) bad.Add("la pagina «" + k + "» è stata ricostruita " + builds + " volte senza che nulla cambiasse (" + s.Work + ")");
                // what holds on any hardware: the interface thread does (almost) nothing and a still page draws no frames.
                // The process's CPU is reported, not judged: on this machine it includes the graphics card's work done by
                // Direct3D in software (WARP), which a real card does itself.
                if (s.UiPct >= 2) bad.Add("pagina «" + k + "»: il thread dell'interfaccia lavora a riposo, " + s.UiPct.ToString("0.0") + "% di un processore (" + s.Work + ")");
                if (k != "perf" && s.Frames >= 1) bad.Add("pagina «" + k + "»: " + s.Frames.ToString("0.0") + " fotogrammi al secondo senza nulla che cambi (" + s.Work + ")");
            }
            Say(string.Join(" · ", report));
            Check(bad.Count == 0, string.Join("; ", bad));
        }

        static void Errors()
        {
            EnsureRunning();
            Go("ports");
            var repo = Hub.Repo(Alfa);
            repo.Status = 500;
            U.Press("Controlla aggiornamenti");
            Ui.WaitTrue(() => U.HasText("non letto:"), 90, "messaggio «non letto» per l'errore del server");
            Say("errore 500: «" + U.Text(t => t.Contains("non letto:")).Current.Name.Split('\n')[0] + "»");
            repo.Status = 403;
            U.Press(U.WaitButton("Controlla aggiornamenti", null, 60));
            Ui.WaitTrue(() => U.HasText("limite di richieste"), 60, "messaggio sul limite di richieste");
            int reads = repo.Reads;
            Thread.Sleep(1500);
            U.Press(U.WaitButton("Controlla aggiornamenti", null, 60));
            Thread.Sleep(4000);
            Say("limite di richieste: dopo un nuovo controllo " + (repo.Reads - reads) + " letture del repository");
            Check(repo.Reads == reads, "con il limite di richieste raggiunto il launcher legge di nuovo il repository");
            repo.Status = 200;
            var box = Ui.Wait(() => U.ById("repo-box"), 10, "campo del repository");
            U.Click(box); U.Type(box, "non è un repository"); U.Keys("{ENTER}");
            WaitDialog("Repository non valido", 10);
            U.Press(DialogButton("OK"));
            Ui.SetValue(U.ById("repo-box"), "");
        }

        static void Uninstall()
        {
            EnsureRunning();
            Go("ports");
            U.Press("Disinstalla", "Collaudo Beta");
            WaitDialog("Rimuovere Collaudo Beta", 10);
            U.Press(DialogButton("Annulla"));
            Ui.WaitTrue(() => PortRow("Collaudo Beta") != null, 15, "riga di Collaudo Beta ancora presente dopo Annulla");
            U.Press("Disinstalla", "Collaudo Beta");
            WaitDialog("Rimuovere Collaudo Beta", 10);
            U.Press(DialogButton("Rimuovi"));
            Ui.WaitTrue(() => { L.Read(); return L.Seen.Any(l => l.StartsWith("uitest toast Collaudo Beta") && l.EndsWith("rimosso")) || (U.DialogTitle() ?? "").EndsWith("rimosso"); }, 60, "conferma della rimozione");
            // the outcome is either a toast (no dialog) or the «rimosso» dialog with its OK; the confirmation
            // dialog itself fades out first, so wait for it to be gone instead of mistaking it for the outcome
            Ui.WaitTrue(() => { var t = U.DialogTitle(); return t == null || t.EndsWith("rimosso"); }, 15, "chiusura del dialogo di conferma o dialogo di esito");
            if ((U.DialogTitle() ?? "").EndsWith("rimosso")) { Say("dialogo «" + U.DialogTitle() + "»"); U.Press(DialogButton("OK")); }
            Ui.WaitTrue(() => PortRow("Collaudo Beta") == null, 15, "riga di Collaudo Beta rimossa");
        }

        // Every enabled button inside each page, pressed once. Those that leave the launcher or change what the tests
        // cannot put back (play, remove, reset, open folders and sites, install) are listed as skipped, not pressed.
        static readonly string[] Skip = { "GIOCA", "Gioca", "Avvia", "Termina", "Arresta", "Disinstalla", "Rimuovi", "Elimina", "Svuota", "Pulisci", "Ripristina", "Reimposta",
            "Predefinit", "Apri", "Scegli", "Sfoglia", "Importa", "Esporta", "Installa", "Aggiorna", "Applica", "Riavvia", "Scarica", "Segnala", "Copia", "Cambia cartella",
            "Da cartella", "Attiva", "Usa ", "Annulla l'installazione", "Ricrea", "Compila", "Crea", "Nuovo profilo", "Sostituisci", "Scollega", "Seleziona", "Cambia", "Indica",
            "Qualità degli effetti" };   // rebuilds the window: its own scenario, RenderProfiles

        // Graphics profile and glass material rebuild the window in the same process: Risparmio risorse then back to
        // Automatica, Opaco then back to Automatica; each time the new window answers and Prestazioni follows the profile.
        static void RenderProfiles()
        {
            EnsureRunning();
            Go("general");
            U.Choose(Ui.Wait(() => U.ById("render-profile"), 10, "elenco «Profilo grafico»"), "Risparmio risorse");
            L.WaitFor(l => l == "graphics profile chosen eco", 10, "scelta del profilo Risparmio risorse");
            U.Reattach(30);
            Go("perf");
            Check(U.HasText("ogni 2 secondi"), "con Risparmio risorse Prestazioni dovrebbe aggiornarsi ogni 2 secondi");
            Thread.Sleep(2500);
            var eco = Measure("«perf» con Risparmio risorse, inattivo 10 s", 10);
            Say("Risparmio risorse: Prestazioni ogni 2 s, CPU a riposo " + eco.CpuPct.ToString("0.0") + "%");
            Go("general");
            U.Choose(Ui.Wait(() => U.ById("render-profile"), 10, "elenco «Profilo grafico»"), "Automatica");
            L.WaitFor(l => l == "graphics profile chosen auto", 10, "ritorno ad Automatica");
            U.Reattach(30);   // the new window opens on the same page
            U.Press(U.WaitButton("Qualità degli effetti: Opaco", null, 20));
            L.WaitFor(l => l == "material opaco", 10, "scelta del materiale opaco");
            U.Reattach(30);
            U.Press(U.WaitButton("Qualità degli effetti: Automatica", null, 20));
            L.WaitFor(l => l == "material auto", 10, "ritorno al materiale automatico");
            U.Reattach(30);
            Go("home");
            Say("Opaco e ritorno ad Automatica: finestra ricostruita e funzionante");
        }

        static void EveryButton()
        {
            EnsureRunning();
            var keys = U.All(ControlType.RadioButton).Select(r => r.Current.AutomationId ?? "").Where(id => id.StartsWith("nav-")).Select(id => id.Substring(4)).ToList();
            int pressed = 0, skipped = 0; var dialogs = new SortedSet<string>(); var problems = new List<string>();
            foreach (var k in keys)
            {
                Go(k);
                var scroll = U.ById("page-scroll") ?? U.Window;
                var list = scroll.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()
                    .Where(b => b.Current.IsEnabled).Select(b => (name: Ui.Name(b), help: b.Current.HelpText ?? "")).ToList();
                var seen = new Dictionary<string, int>();
                foreach (var (name, help) in list)
                {
                    var id = name + "\u0001" + help;
                    seen.TryGetValue(id, out var nth); seen[id] = nth + 1;
                    if (string.IsNullOrWhiteSpace(name) || Skip.Any(s => name.StartsWith(s, StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                    var root = U.ById("page-scroll") ?? U.Window;
                    var b = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>()
                        .Where(x => Ui.Name(x) == name && (x.Current.HelpText ?? "") == help && x.Current.IsEnabled).Skip(nth).FirstOrDefault();
                    if (b == null) continue;   // the page changed after an earlier button (a list that grew or shrank)
                    L.Read(); int mark = L.Seen.Count;
                    try { U.Press(b); } catch (Exception e) { problems.Add(k + " › " + name + ": " + e.Message); continue; }
                    pressed++;
                    Thread.Sleep(700);
                    CloseSystemBoxes();
                    for (int i = 0; i < 3; i++)
                    {
                        var t = U.DialogTitle(); if (t == null) break;
                        dialogs.Add(t);
                        var close = new[] { "Annulla", "Chiudi", "Indietro", "OK", "Più tardi", "Continua", "No" }.Select(n => U.All(ControlType.Button)
                            .FirstOrDefault(x => (x.Current.AutomationId ?? "").StartsWith("dialog-") && Ui.Name(x) == n)).FirstOrDefault(x => x != null);
                        if (close != null) U.Press(close); else U.Keys("{ESC}");
                        Thread.Sleep(500);
                    }
                    L.Read();
                    var bad = L.Seen.Skip(mark).Where(l => l.StartsWith("ui error") || l.StartsWith("button ") && l.Contains("Exception") || l.StartsWith("page ") && l.Contains("Exception")).ToList();
                    if (bad.Count > 0) problems.Add(k + " › " + name + ": " + bad[0]);
                    // a button that opens another page: back to this one for the next
                    if (L.Seen.Skip(mark).Any(l => l.StartsWith("uitest build ") && l != "uitest build " + k)) Go(k);
                }
            }
            Say(pressed + " pulsanti premuti, " + skipped + " esclusi (avvio del gioco, rimozioni, cartelle e siti esterni, installazioni), " + Choosers + " finestre di scelta file chiuse");
            Say(dialogs.Count + " dialoghi aperti e chiusi: " + string.Join("; ", dialogs.Take(30)));
            Check(problems.Count == 0, string.Join(" | ", problems.Take(5)));
        }

        // Close the window while the install runs and confirm «Chiudi comunque», however the race lands:
        // the dialog can take a while to become reachable through UI Automation under install load, the
        // close request can be swallowed while the preview dialog is still closing, and a fast local
        // install can finish first and replace the dialog with «Port installato» (the old fixed 15 s
        // search then failed on a button that had legitimately gone: Release run 50563064415, twice).
        // What is checked stays the same: closing mid-install asks, and confirming really closes.
        static void CloseAnyway()
        {
            var until = DateTime.Now.AddSeconds(90);
            string lastTitle = null; var lastButtons = new List<string>();
            while (DateTime.Now < until)
            {
                U.Proc.Refresh();
                if (U.Proc.HasExited) { Say("il launcher si è chiuso durante l'installazione"); return; }
                U.RefreshWindow();
                string title = null;
                try { title = U.DialogTitle(); } catch (Exception) { }
                lastTitle = title;
                var anyway = FindDialogButton("Chiudi comunque");
                if (anyway != null)
                {
                    Say("dialogo «Installazione in corso»: premo «Chiudi comunque»");
                    U.Press(anyway);
                    return;
                }
                if (title != null && (title.StartsWith("Port installato") || title.StartsWith("Aggiornamento completato")))
                {
                    Say("l'installazione è finita prima della chiusura forzata («" + title + "»): chiudo normalmente");
                    var later = FindDialogButton("Più tardi") ?? FindDialogButton("OK");
                    if (later != null) U.Press(later);
                    Thread.Sleep(500);
                    try { U.RequestClose(); } catch (Exception) { }
                    return;
                }
                lastButtons = U.ProcessButtons()
                    .Where(b => Safe(() => (b.Current.AutomationId ?? "").StartsWith("dialog-")))
                    .Select(b => { try { return Ui.Name(b); } catch (Exception) { return "?"; } }).Distinct().ToList();
                if (title == null || !title.StartsWith("Installazione in corso"))
                {
                    try { U.RequestClose(); } catch (Exception) { }
                }
                Thread.Sleep(500);
            }
            throw new UiFailure("«Chiudi comunque» non trovato entro 90 s: dialogo «" + (lastTitle ?? "nessuno") +
                "», pulsanti del dialogo visti: " + (lastButtons.Count > 0 ? string.Join(", ", lastButtons) : "nessuno"));
        }

        static void ForcedClose()
        {
            EnsureRunning();
            Go("ports");
            U.Press("Importa port…");
            U.ChooseFile(gamma);
            WaitDialog("Collaudo Gamma", 180);
            U.Press(DialogButton("Installa"));
            CloseAnyway();
            if (!U.Proc.WaitForExit(30000)) { U.Proc.Kill(); Say("il processo non è uscito entro 30 s: terminato"); }
            var folders = Directory.GetDirectories(Path.Combine(Root, "ports")).Select(Path.GetFileName).ToList();
            Say("cartelle in ports dopo la chiusura: " + string.Join(", ", folders));
            Start();
            Go("ports");
            // either outcome, waited as a condition: the page swap can lag the build log under load
            Ui.WaitTrue(() => U.HasText("Installazione interrotta") || PortRow("Collaudo Gamma 1.0.0") != null, 30,
                "«Installazione interrotta» o riga di Collaudo Gamma 1.0.0 dopo il riavvio");
            if (U.HasText("Installazione interrotta"))
            {
                Say("al riavvio: «Installazione interrotta» proposta per Collaudo Gamma");
                Check(U.Button("Installa di nuovo", "Collaudo Gamma") != null, "manca «Installa di nuovo» con lo ZIP ancora disponibile");
                U.Press("Annulla l'installazione", "Collaudo Gamma");
                WaitDialog("Annullare l'installazione di Collaudo Gamma", 10);
                U.Press(DialogButton("Annulla l'installazione"));
                WaitToast("Cartella rimossa", 60);
                Ui.WaitTrue(() => !U.HasText("Installazione interrotta"), 10, "scheda dell'installazione interrotta chiusa");
                var left = Directory.GetDirectories(Path.Combine(Root, "ports")).Select(Path.GetFileName).Where(f => f.IndexOf("Gamma", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                Check(left.Count == 0, "cartelle rimaste: " + string.Join(", ", left));
                Check(PortRow("Collaudo Gamma") == null, "Collaudo Gamma risulta installato dopo l'annullamento");
            }
            else if (PortRow("Collaudo Gamma 1.0.0") != null) Say("l'installazione si era già conclusa prima della chiusura: il port è installato e integro");
            else throw new UiFailure("Collaudo Gamma non è installato e nessuna installazione interrotta è segnalata");
        }
    }
}
