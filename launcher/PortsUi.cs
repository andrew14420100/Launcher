// Ports in the launcher's pages: the list in Aggiornamenti, the choice in Gioca, installing from a ZIP with the guided
// setup for engines the launcher does not know yet, and the engine settings put back to the chosen engine's defaults.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        static string PortState(PortEntry p)
        {
            if (p.Contract == Contract.Custom && !p.Verified) return "Da verificare: nessuna partita completata con questo motore";
            if (!p.Verified) return "Da verificare";
            return "Verificato" + (string.IsNullOrEmpty(p.VerifiedNote) ? "" : " · " + p.VerifiedNote);
        }

        // The engine settings in place belong to another port or version: they go to a backup and the chosen engine's defaults come in.
        // Saves, the launcher's preferences, the game's content and the compiled shaders are not touched.
        void EnsureEngineSettings(bool announce = true)
        {
            var reg = P.Ports;
            if (reg.Active == null || !reg.SettingsStale) return;
            if (Run.Running || Runner.EngineAlreadyRunning()) return;
            var files = new List<(string, string)>();
            try
            {
                if (Directory.Exists(P.Data))
                    foreach (var d in Directory.GetDirectories(P.Data)) { var f = Path.Combine(d, "settings.ini"); if (File.Exists(f)) files.Add((f, null)); }
                files.Add((P.OptionsIni, Path.Combine(reg.StateDir(reg.Active.Id), "options-predefinite.ini")));
                var backup = reg.ResetSettings(files);
                if (announce)
                    Note("info", "Impostazioni di " + reg.Active.Display, "Grafica, audio, controlli e opzioni di avvio partono dai valori predefiniti di questo motore" +
                        (backup != null ? ". Le precedenti sono in UserData\\backups\\impostazioni-motore\\" + Path.GetFileName(backup) + "." : "."), "graphics");
            }
            catch (Exception e) { Log.W("engine settings reset: " + e); Error("Impostazioni del motore non preparate", e.Message + "\n\nIl port è stato scelto, ma le impostazioni del motore precedente sono rimaste: riprova dalla pagina Aggiornamenti."); }
        }

        void SwitchPort(string id)
        {
            var reg = P.Ports;
            if (reg.Active?.Id == id) return;
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare port."); Show(current); return; }
            var p = reg.Find(id); if (p == null) return;
            try { reg.Activate(id); }
            catch (Exception e) { Error("Port non selezionato", e.Message); return; }
            Log.W("port chosen: " + p.Signature);
            EnsureEngineSettings();
            VerifySoon(p);
            Toast(p.Display + " pronto per giocare", "ok");
            Show(current);
        }

        // larp family: "<engine> --version" must answer. Other engines are verified by the first session that lasts.
        void VerifySoon(PortEntry p)
        {
            if (p.Verified || p.Contract != Contract.Larp) return;
            var exe = P.Ports.ExeOf(p); if (exe == null) return;
            Bg(() => PortRegistry.Probe(exe), r =>
            {
                P.Ports.MarkVerified(p, r.ok, r.note);
                Log.W("port " + p.Id + " probe: " + r.ok + " " + r.note);
                if (!r.ok) Note("warn", p.Display + " non risponde", "Il motore non si avvia: " + r.note + ". Reinstalla lo ZIP del port o scegline un altro.", "updates");
                if (current == "updates" || current == "play") Show(current);
            }, e => Log.W("probe: " + e.Message));
        }

        // ---------- the list ----------
        Border PortsCard()
        {
            var reg = P.Ports;
            var items = new List<UIElement>();
            if (reg.State.Ports.Count == 0)
                items.Add(T("Nessun port installato. Importa lo ZIP di un port (GIMZZY, LARP, LarpCity o un altro): il launcher ne riconosce nome, versione ed eseguibile.", "Muted"));
            foreach (var p in reg.State.Ports)
            {
                var pp = p; bool active = reg.Active == p;
                var where = p.Builtin ? "bin\\ del pacchetto" : p.Root + "\\bin";
                var help = (active ? "In uso · " : "") + PortState(p) + "\n" + p.Engine + " in " + where + (p.Source != null ? " · da " + p.Source : "");
                var acts = new List<UIElement>();
                if (!active) acts.Add(Btn("Usa", () => SwitchPort(pp.Id), true));
                acts.Add(Btn("Aggiorna da ZIP…", () => InstallFromFile(pp.Id)));
                if (!p.Verified && p.Contract == Contract.Larp) acts.Add(Btn("Verifica", () => VerifySoon(pp)));
                if (!p.Builtin) acts.Add(Btn("Rimuovi", () => RemovePort(pp)));
                items.Add(Row(p.Display, help, Buttons(acts.ToArray())));
            }
            items.Add(Row("Importa un port", "Scegli lo ZIP così come l'hai scaricato. Lo SHA-256 lo calcola il launcher; se il pacchetto è un aggiornamento di un port già installato lo riconosce, altrimenti lo installa accanto agli altri.",
                Btn("Importa da ZIP…", () => InstallFromFile(null), true)));
            return Card("Port installati", "Il gioco parte con il port in uso. Cambiandolo, le impostazioni del motore ripartono dai valori predefiniti del port scelto: salvataggi, preferenze del launcher e shader compilati restano.", items.ToArray());
        }

        // Gioca: which port starts the game.
        UIElement PortChoiceRow()
        {
            var reg = P.Ports;
            if (reg.State.Ports.Count < 2) return null;
            var items = reg.State.Ports.Select(p => (p.Id, p.Display + (p.Verified ? "" : " (da verificare)")));
            var c = Combo(items, reg.Active?.Id, v => SwitchPort(v));
            return Row("Port", "Il motore con cui parte il gioco. Cambiandolo, grafica, audio, controlli e opzioni di avvio ripartono dai valori predefiniti del port scelto.", c);
        }

        void RemovePort(PortEntry p)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di rimuovere un port."); return; }
            AskStyled("Rimuovere " + p.Display + "?", "Viene eliminata la cartella " + p.Root + " con il motore e i suoi backup. Salvataggi, impostazioni del launcher, contenuti del gioco e gli altri port restano.",
                ("Rimuovi", "DangerButton", () =>
                {
                    bool wasActive = P.Ports.Active == p;
                    Bg(() => { P.Ports.Remove(p.Id); return true; }, _ =>
                    {
                        Toast(p.Display + " rimosso", "info");
                        if (wasActive) EnsureEngineSettings();
                        Show(current);
                    }, e => Error("Port non rimosso", e.Message));
                }), ("Annulla", "GhostButton", null));
        }

        // ---------- installing ----------
        // Several programs in the archive: the user says which one starts the game.
        void ChooseEngine(string file, List<string> candidates, string forPort)
        {
            var sp = new StackPanel();
            sp.Children.Add(T("Nell'archivio ci sono più programmi. Indica quello che avvia il gioco: gli altri vengono installati accanto, senza avviarli. Il port resta «da verificare» finché una partita non dura almeno un minuto.", "Body"));
            var group = "eng" + Guid.NewGuid().ToString("N");
            RadioButton first = null;
            foreach (var c in candidates)
            {
                var rb = new RadioButton { Content = c, GroupName = group, Margin = new Thickness(0, 10, 0, 0), Foreground = (System.Windows.Media.Brush)W.FindResource("TextBrush"), Tag = c };
                if (first == null) { first = rb; rb.IsChecked = true; }
                sp.Children.Add(rb);
            }
            ShowDialog("Quale programma avvia il gioco?", Path.GetFileName(file), sp, 680,
                ("Continua", "PrimaryButton", () =>
                {
                    var pick = sp.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string;
                    if (pick != null) Preview(file, forPort, pick);
                }),
                ("Annulla", "GhostButton", null));
        }

        // What the archive is: new port or update, the version against the installed one, and for an unknown engine how to start it.
        void ShowPortPlan(string file, PackagePlan plan, string forPort, string engine)
        {
            var reg = P.Ports;
            var prop = reg.Propose(plan, forPort);
            var sp = new StackPanel();
            sp.Children.Add(Check(true, "SHA-256 calcolato dal launcher", plan.Sha256 + "\nL'installazione userà esattamente questo file: se cambia dopo l'anteprima, si ferma. Installa solo ZIP di cui conosci la provenienza."));
            sp.Children.Add(Check(true, "Port: " + prop.Name, "Nome da " + prop.NameSource + " · programma " + plan.EngineName + (plan.Version != null ? " · versione " + plan.Version + " (da " + plan.VersionSource + ")" : " · versione non dichiarata")));

            // install as: a new port, or the update of one already there
            var targets = new List<(string, string)> { ("", "Nuovo port: " + prop.Name) };
            targets.AddRange(reg.State.Ports.Select(p => (p.Id, "Aggiornamento di " + p.Display)));
            var matchBox = new StackPanel();
            Action<string> describe = target =>
            {
                prop = reg.Propose(plan, string.IsNullOrEmpty(target) ? null : target);
                matchBox.Children.Clear();
                if (prop.Existing == null) matchBox.Children.Add(Check(true, "Nuovo port", "Installato in ports\\" + prop.Id + ", accanto ai port già presenti, che restano come sono."));
                else matchBox.Children.Add(Check(prop.Match != PortMatch.Older,
                    prop.Match == PortMatch.Update ? "Aggiornamento di " + prop.Existing.Name + ": " + prop.Existing.Version + " → " + plan.Version
                    : prop.Match == PortMatch.Reinstall ? "Stessa versione di " + prop.Existing.Name + " (" + prop.Existing.Version + "): verrà reinstallata"
                    : "Versione precedente di " + prop.Existing.Name + ": " + prop.Existing.Version + " → " + plan.Version,
                    "Prima viene salvata una copia della versione installata; se qualcosa non va, torna al suo posto da sola.", prop.Match == PortMatch.Older));
            };
            var initial = prop.Existing?.Id ?? "";
            var asCombo = Combo(targets, initial, v => describe(v), 360);
            sp.Children.Add(Row("Installa come", "Il launcher propone la scelta in base al nome del port: cambiala se il pacchetto è un aggiornamento con un nome diverso.", asCombo));
            describe(initial);
            sp.Children.Add(matchBox);

            sp.Children.Add(Check(true, "Struttura verificata", (plan.Container != null ? "Cartella \"" + plan.Container + "\" · " : plan.BinOnly ? "Solo i file del motore · " : "") +
                plan.BinFiles.Count + " file del motore" + (plan.RootFiles.Count > 0 ? " · " + plan.RootFiles.Count + " file accanto" : "") + ". Nessun file di gioco: il launcher installa solo motori."));
            foreach (var w in plan.Warnings) sp.Children.Add(Check(false, "Da sapere", w, true));
            if (plan.Ignored.Count > 0) sp.Children.Add(Check(true, plan.Ignored.Count + " elementi non installati", string.Join("\n", plan.Ignored.Take(5).Select(i => i.path + ": " + i.why)) + (plan.Ignored.Count > 5 ? "\n…" : "")));

            // a program the launcher does not know: how it is started, never declared compatible before a session proves it
            TextBox args = null;
            if (!prop.Recognized)
            {
                var h = T("Motore non riconosciuto", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 12, 0, 4); sp.Children.Add(h);
                sp.Children.Add(T("Il launcher non conosce il modo di avviare " + plan.EngineName + ". Scrivi gli argomenti come li indica chi distribuisce il port: {game_exe} è l'eseguibile del gioco, {game_dir} la sua cartella. Le impostazioni compariranno quando il motore le descrive (settings-template.ini) o le legge. Il port resta «da verificare» finché una partita non dura almeno un minuto.", "Muted"));
                args = new TextBox { Text = prop.Existing?.Args ?? "\"{game_exe}\"", Margin = new Thickness(0, 8, 0, 0), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 360 };
                sp.Children.Add(args);
            }
            if (plan.Notes.Count > 0)
            {
                var h = T("Novità (" + plan.NotesSource + ")", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 10, 0, 4); sp.Children.Add(h);
                sp.Children.Add(new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(string.Join("\n", plan.Notes), "Muted") });
            }
            var keep = T("Restano come sono: salvataggi, preferenze del launcher, personalizzazioni, contenuti del gioco, shader compilati e gli altri port. Se installi una versione diversa del port in uso, le sue impostazioni del motore ripartono dai valori predefiniti della nuova versione, con una copia delle precedenti.", "Muted");
            keep.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(keep);
            var body = new ScrollViewer { Content = sp, MaxHeight = Math.Max(260, W.ActualHeight - 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            ShowDialog(prop.Name + (plan.Version != null ? " " + plan.Version : ""), Path.GetFileName(file), body, 780,
                ("Installa", "PrimaryButton", () => InstallPort(file, plan.Sha256, prop, engine, args?.Text)),
                ("Annulla", "GhostButton", null));
        }

        void InstallPort(string file, string sha, PortProposal prop, string engine, string args)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare."); return; }
            pkgBusy = true;
            Show("updates");
            var report = PkgReporter();
            Bg(() =>
            {
                try { return P.Ports.Install(file, sha, prop, engine, args, Runner.EngineAlreadyRunning, report); }
                catch (PackageException ex) when (ex.Kind == ProblemKind.Integrity)
                {
                    throw new PackageException(ProblemKind.Integrity, "Lo ZIP è cambiato dopo l'anteprima o non è più leggibile. Selezionalo di nuovo: non è stato installato nulla.", ex);
                }
            }, done =>
            {
                pkgBusy = false; PkgDone();
                var (port, r) = done;
                bool isActive = P.Ports.Active == port;
                var msg = prop.Existing == null
                    ? port.Display + " è installato in " + port.Root + ", accanto agli altri port."
                    : "È installata la versione " + r.Version + " di " + port.Name + " (prima: " + r.PreviousVersion + "). Copia della versione precedente: " + Path.GetFileName(r.BackupDir) + ".";
                if (r.KeptUserFiles.Count > 0) msg += "\n\nConservati i tuoi file del motore: " + string.Join(", ", r.KeptUserFiles) + ".";
                msg += "\n\nSalvataggi, preferenze del launcher, contenuti del gioco e shader compilati non sono stati toccati.";
                Log.W("port installed: " + port.Signature + " from " + Path.GetFileName(file));
                VerifySoon(port);
                if (isActive)
                {
                    EnsureEngineSettings();
                    Info(prop.Existing == null ? "Port installato" : "Aggiornamento completato", msg);
                    if (Updater.GimzzyPort == port) FixAfterUpdate();
                }
                else
                    Ask(prop.Existing == null ? "Port installato" : "Aggiornamento completato", msg + "\n\nVuoi giocare con " + port.Display + "?",
                        ("Usa " + port.Name, true, () => SwitchPort(port.Id)), ("Più tardi", false, null));
                Show("updates");
            }, ex =>
            {
                pkgBusy = false; PkgDone(); Show("updates");
                var pe = ex as PackageException;
                if (pe != null && pe.Kind == ProblemKind.Locked)
                    Ask(pe.Title, pe.Message, ("Riprova", true, () => InstallPort(file, sha, prop, engine, args)), ("Annulla", false, null));
                else PackageError(ex);
            });
        }

        // A free value saved when the field loses focus or Invio is pressed.
        static TextBox Field(string text, Action<string> save)
        {
            var box = new TextBox { Text = text, Width = 360 };
            string last = text;
            Action commit = () => { if (box.Text != last) { last = box.Text; save(box.Text); } };
            box.LostFocus += (s, e) => commit();
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) commit(); };
            return box;
        }

        // After a session: the engine that ran is the one whose settings and saves are in place; a session that lasted verifies it.
        void PortAfterSession(int code, TimeSpan dur, string problem)
        {
            try
            {
                bool lasted = problem == null && dur.TotalSeconds >= 60;
                P.Ports.MarkRun(lasted, lasted ? "partita di " + Fmt(dur) : null);
            }
            catch (Exception e) { Log.W("port after session: " + e.Message); }
        }
    }
}
