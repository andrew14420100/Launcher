// Ports in the launcher's pages: the list in Aggiornamenti, the choice in Gioca, installing from a ZIP with the guided
// setup for engines the launcher does not know yet, and the engine settings put back to the chosen engine's defaults.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // a repository typed in the import preview, waiting for the install (the guided setup included) to finish:
        // associated to the port then, so its updates come from GitHub without another ZIP picked by hand
        string pendingUpdateRepo;

        static string PortState(PortEntry p)
        {
            if (p.Contract == Contract.Custom && !p.Verified) return "Da verificare: nessuna partita completata con questo motore";
            if (!p.Verified) return "Da verificare";
            // the probe keeps the engine's own answer in the log; here only what it means
            if (string.IsNullOrEmpty(p.VerifiedNote)) return "Verificato";
            return "Verificato · " + (p.VerifiedNote.StartsWith("risponde") ? "il motore risponde all'avvio di prova" : p.VerifiedNote);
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
            catch (Exception e) { Log.W("engine settings reset: " + e); Error("Impostazioni del motore non preparate", e.Message + "\n\nIl port è stato scelto, ma le impostazioni del motore precedente sono rimaste: riprova da Gestione port."); }
        }

        void SwitchPort(string id)
        {
            var reg = P.Ports;
            if (reg.Active?.Id == id) return;
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare port."); Show(current); return; }
            var p = reg.Find(id); if (p == null) return;
            if (pkgBusy || switching) { Toast("Attendi la fine dell'operazione in corso", "info"); return; }
            // the copy of the saves can take a while with many slots: off the window's thread, and one switch at a time
            switching = true;
            Bg(() => { BackupSavesBefore("prima del passaggio a " + p.Display); return true; }, _ =>
            {
                switching = false;
                if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare port."); return; }
                try { reg.Activate(id); }
                catch (Exception e) { Error("Port non selezionato", e.Message); return; }
                Log.W("port chosen: " + p.Signature);
                EnsureEngineSettings();
                VerifySoon(p);
                Toast(p.Display + " pronto per giocare", "ok");
                Show(current);
            }, e => { switching = false; Error("Port non selezionato", e.Message); });
        }
        bool switching;

        // larp family: "<engine> --version" must answer. Other engines are verified by the first session that lasts.
        void VerifySoon(PortEntry p)
        {
            if (p.Verified || p.Contract != Contract.Larp) return;
            var exe = P.Ports.ExeOf(p); if (exe == null) return;
            Bg(() => PortRegistry.Probe(exe), r =>
            {
                P.Ports.MarkVerified(p, r.ok, r.note);
                Log.W("port " + p.Id + " probe: " + r.ok + " " + r.note);
                if (!r.ok) Note("warn", p.Display + " non risponde", "Il motore non si avvia: " + r.note + ". Reinstalla lo ZIP del port o scegline un altro.", "ports");
                if (current == "updates" || current == "play" || current == "ports") Show(current);
            }, e => Log.W("probe: " + e.Message));
        }

        // Aggiornamenti: the ports are managed in their own page; here only which one is in use, next to the launcher's update
        Border PortsSummaryCard()
        {
            var reg = P.Ports; var a = reg.Active;
            var help = a == null ? "Nessun port installato." : "In uso: " + a.Display + " · " + PortState(a) + (reg.State.Ports.Count > 1 ? " · " + reg.State.Ports.Count + " port installati" : "");
            var avail = portUpd.Values.Count(c => c.Available);
            if (avail > 0) help += "\n" + (avail == 1 ? "1 aggiornamento disponibile" : avail + " aggiornamenti disponibili") + " dalle release GitHub";
            var linked = reg.State.Ports.Any(p => p.Release != null);
            return Card("Port", "Gli aggiornamenti dei port sono separati da quelli del launcher: arrivano dalle release GitHub dei repository associati, oppure da uno ZIP.",
                Row(a?.Display ?? "Port", help, Buttons(Btn("Gestione port", () => Show("ports"), true),
                    linked ? Btn(portUpdBusy ? "Controllo in corso…" : "Controlla aggiornamenti dei port", () => { if (!portUpdBusy) { CheckPortUpdates(false); Show("updates"); } }) : null,
                    Btn("Aggiorna da ZIP…", () => InstallFromFile(a?.Id)))));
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
            AskStyled("Rimuovere " + p.Display + "?", "Viene eliminata la cartella " + p.Root + " con il motore e i suoi backup. I salvataggi restano: quelli solo di questo port vengono spostati in UserData\\port-rimossi. Impostazioni del launcher, contenuti del gioco e gli altri port non cambiano.",
                ("Rimuovi", "DangerButton", () =>
                {
                    bool wasActive = P.Ports.Active == p;
                    Bg(() => P.Ports.Remove(p.Id) ?? "", kept =>
                    {
                        if (kept.Length > 0) Info(p.Display + " rimosso", "I suoi salvataggi sono conservati in " + kept + ".");
                        else Toast(p.Display + " rimosso", "info");
                        if (wasActive) EnsureEngineSettings();
                        Show(current);
                    }, e => Error("Port non rimosso", e.Message));
                }), ("Annulla", "GhostButton", null));
        }

        // ---------- installing ----------
        // Several programs in the archive: the user says which one starts the game.
        // published/publishedBy/release/knownSha ride along: choosing the engine must not turn a download
        // already verified against its published hash into an unverified one
        void ChooseEngine(string file, List<string> candidates, string forPort, string published = null, string publishedBy = null, string release = null, string knownSha = null)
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
                    if (pick != null) Preview(file, forPort, pick, published, publishedBy, release, knownSha);
                }),
                ("Annulla", "GhostButton", null));
        }

        // What the archive is: new port or update, the version against the installed one, where it comes from, what it needs,
        // and for an unknown engine how to start it (with the choice to keep that as a profile for the next packages).
        void ShowPortPlan(string file, PackagePlan plan, string forPort, string engine, PortAnalysis a = null, string release = null)
        {
            var reg = P.Ports;
            var prop = reg.Propose(plan, plan.IsUpdate ? reg.UpdateTarget(a?.Manifest, forPort)?.Id : forPort, a);
            var sp = new StackPanel();
            if (a != null)
                sp.Children.Add(Check(a.Provenance != Provenance.Unknown,
                    a.Provenance == Provenance.Official ? "Pacchetto ufficiale verificato"
                    : a.Provenance == Provenance.Published ? "Corrisponde all'hash pubblicato"
                    : a.Provenance == Provenance.Local ? "Importato da te da questo PC"
                    : "Origine non verificata automaticamente",
                    a.Provenance == Provenance.Local
                        ? "Hai scelto tu questo file o questa cartella su questo PC. Non c'è un hash ufficiale o pubblicato con cui confrontarlo, ed è normale per un import locale: significa solo che il launcher non può verificarne l'origine da solo, non che il pacchetto sia pericoloso.\nSHA-256 " + plan.Sha256 + "\nInstalla solo pacchetti di cui conosci la fonte."
                        : a.Provenance == Provenance.Unknown
                        ? "Non c'è un hash ufficiale o pubblicato con cui confrontare questo pacchetto: significa solo che il launcher non può verificarne l'origine da solo, non che il pacchetto sia pericoloso.\nSHA-256 " + plan.Sha256 + "\nInstalla solo pacchetti di cui conosci la fonte."
                        : char.ToUpper(a.ProvenanceNote[0]) + a.ProvenanceNote.Substring(1) + ".\nSHA-256 " + plan.Sha256, a.Provenance == Provenance.Unknown));
            else sp.Children.Add(Check(true, "SHA-256 calcolato dal launcher", plan.Sha256));
            var family = a?.Family != null ? " · famiglia " + a.Family + " (" + GimzzyLauncher.Porting.ProvenanceText.FamilySource(a.FamilySource) + ")" : "";
            sp.Children.Add(Check(true, "Port: " + prop.Name, "Nome da " + prop.NameSource + family + " · programma " + plan.EngineName + (a?.Arch != null ? " (" + a.Arch + ")" : "") +
                (plan.Version != null ? " · versione " + plan.Version + " (da " + plan.VersionSource + ")" : " · versione non dichiarata")));

            // where the updates will come from: declared by the package, already linked, or typed here once
            var declaredRepo = a?.Manifest?.UpdateRepository;
            TextBox repoBox = null;
            if (release != null)
                sp.Children.Add(Check(true, "Aggiornamenti da github.com/" + release,
                    "Questo pacchetto viene dalle release di quel repository: i prossimi aggiornamenti compariranno in Gestione port, senza dover inserire uno ZIP a mano."));
            else if (declaredRepo != null)
                sp.Children.Add(Check(true, "Aggiornamenti automatici da github.com/" + declaredRepo,
                    "Il pacchetto dichiara il suo repository: dopo l'installazione il launcher controlla lì le nuove versioni e, quando ce n'è una, in Gestione port compare il pulsante Aggiorna. Niente ZIP da inserire a mano."));
            else if (prop.Existing?.Release != null)
                sp.Children.Add(Check(true, "Aggiornamenti da github.com/" + prop.Existing.Release,
                    "Il port è già collegato a quel repository: i prossimi aggiornamenti compariranno in Gestione port, senza dover inserire uno ZIP a mano."));
            else
            {
                var familyRepo = PortRegistry.FamilyRepo(a?.Family, a?.Profile?.Id);
                repoBox = new TextBox { Text = familyRepo ?? "", MinWidth = 380, Margin = new Thickness(0, 6, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetAutomationId(repoBox, "repo-preview");
                sp.Children.Add(Row("Repository GitHub per gli aggiornamenti (facoltativo)",
                    (familyRepo != null
                        ? "Il pacchetto non lo dichiara, ma questa famiglia pubblica le sue release su github.com/" + familyRepo + ": è già scritto qui sotto. "
                        : "Il pacchetto non lo dichiara. Se lo scrivi una volta (proprietario/nome o indirizzo github.com), ")
                    + "da qui in poi gli aggiornamenti arrivano dalle sue release e in Gestione port compare il pulsante Aggiorna: niente ZIP da inserire a mano. Svuota il campo per aggiornare da ZIP come ora.", repoBox));
            }
            // a typed repository that names none stops here, with the preview still open to fix or clear it:
            // installing first and losing the link silently would be the old behaviour all over again
            Func<bool> repoOk = () =>
            {
                if (repoBox == null || string.IsNullOrWhiteSpace(repoBox.Text)) { pendingUpdateRepo = null; return true; }
                pendingUpdateRepo = PortSources.Normalize(repoBox.Text);
                if (pendingUpdateRepo != null) return true;
                Error("Repository non valido", "Scrivi il repository come proprietario/nome (ad esempio autore/mio-port) o incolla il suo indirizzo github.com. Oppure lascia il campo vuoto: il port si installa comunque e si aggiorna da ZIP.");
                return false;
            };

            var matchBox = new StackPanel();
            bool blocked = a != null && a.Conflicts.Count > 0;
            if (plan.IsUpdate)
            {
                // an incremental package has one target: the port it was read against
                var t = prop.Existing;
                matchBox.Children.Add(t == null
                    ? Check(false, "Aggiornamento incrementale senza port da aggiornare", "Questo pacchetto contiene solo i file che cambiano. Installa prima il pacchetto completo (FULL) del port.")
                    : Check(true, "Aggiornamento incrementale di " + t.Name + ": " + t.Version + " → " + (plan.Version ?? "versione non dichiarata"),
                        plan.BinFiles.Count + " file sostituiti o aggiunti" + (a?.Manifest?.Delete.Count > 0 ? ", " + a.Manifest.Delete.Count + " rimossi" : "") +
                        ". Viene applicato a una copia della versione installata; la versione attuale resta tra le versioni del port."));
                blocked |= t == null || plan.Version == null;
                if (plan.Version == null) matchBox.Children.Add(Check(false, "Versione di arrivo non dichiarata", "Senza version.ini o port.json il launcher non può sapere quale versione otterrai: l'aggiornamento non viene applicato."));
                sp.Children.Add(matchBox);
            }
            else
            {
                // install as: a new port, or the update of one already there
                var targets = new List<(string, string)> { ("", "Nuovo port: " + prop.Name) };
                targets.AddRange(reg.State.Ports.Select(p => (p.Id, "Aggiornamento di " + p.Display)));
                Action<string> describe = target =>
                {
                    prop = reg.Propose(plan, string.IsNullOrEmpty(target) ? null : target, a);
                    matchBox.Children.Clear();
                    if (prop.Existing == null) matchBox.Children.Add(Check(true, "Nuovo port", "Installato in ports\\" + prop.Id + ", accanto ai port già presenti, che restano come sono."));
                    else matchBox.Children.Add(Check(prop.Match != PortMatch.Older,
                        prop.Match == PortMatch.Update ? "Aggiornamento di " + prop.Existing.Name + ": " + prop.Existing.Version + " → " + plan.Version
                        : prop.Match == PortMatch.Reinstall ? "Stessa versione di " + prop.Existing.Name + " (" + prop.Existing.Version + "): verrà reinstallata"
                        : "Versione precedente di " + prop.Existing.Name + ": " + prop.Existing.Version + " → " + plan.Version,
                        "La versione installata resta tra le versioni del port: puoi tornarci da Gestione port.", prop.Match == PortMatch.Older));
                };
                var initial = prop.Existing?.Id ?? "";
                var asCombo = Combo(targets, initial, v => describe(v), 360);
                sp.Children.Add(Row("Installa come", "Il launcher propone la scelta dal manifest o dal nome del port: cambiala se il pacchetto è un aggiornamento con un nome diverso.", asCombo));
                describe(initial);
                sp.Children.Add(matchBox);
            }

            sp.Children.Add(Check(true, "Struttura verificata", (plan.Container != null ? "Cartella \"" + plan.Container + "\" · " : plan.BinOnly ? "Solo i file del motore · " : "") +
                plan.BinFiles.Count + " file del motore" + (plan.RootFiles.Count > 0 ? " · " + plan.RootFiles.Count + " file accanto" : "") + ". Nessun file di gioco: il launcher installa solo motori."));
            if (a != null)
            {
                foreach (var c in a.Conflicts) sp.Children.Add(Check(false, "Non installabile", char.ToUpper(c[0]) + c.Substring(1) + "."));
                if (a.MissingDependencies.Count > 0)
                    sp.Children.Add(Check(false, "Dipendenze da installare", "Il motore usa " + string.Join(", ", a.MissingDependencies) + ", che non sono nel pacchetto né in Windows. " +
                        (a.MissingDependencies.Any(d => d.StartsWith("vcruntime", StringComparison.OrdinalIgnoreCase) || d.StartsWith("msvcp", StringComparison.OrdinalIgnoreCase)) ? "Servono i Visual C++ Redistributable x64 di Microsoft. " : "") +
                        "Puoi installare il port, ma non partirà finché non ci sono.", true));
                else if (a.Imports.Count > 0) sp.Children.Add(Check(true, "Dipendenze presenti", a.Imports.Count + " librerie richieste dal motore, tutte nel pacchetto o in Windows."));
            }
            foreach (var w in plan.Warnings) sp.Children.Add(Check(false, "Da sapere", w, true));
            if (plan.Ignored.Count > 0) sp.Children.Add(Check(true, plan.Ignored.Count + " elementi non installati", string.Join("\n", plan.Ignored.Take(5).Select(i => i.path + ": " + i.why)) + (plan.Ignored.Count > 5 ? "\n…" : "")));

            AddRuntimePreview(sp, prop.Runtime, out var allowRuntime);

            // a program the launcher does not know: how it is started, never declared compatible before a session proves it
            TextBox args = null; CheckBox keepProfile = null;
            if (!prop.Recognized)
            {
                var h = T("Motore nuovo per il launcher: configurazione guidata", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 12, 0, 4); sp.Children.Add(h);
                sp.Children.Add(T("Nessun profilo descrive " + plan.EngineName + ". La configurazione passo per passo ti fa scegliere programma, argomenti, impostazioni, salvataggi e una prova di avvio. Se conosci già gli argomenti, scrivili qui come li indica chi distribuisce il port: {game_exe} è l'eseguibile del gioco, {game_dir} la sua cartella. Le impostazioni compariranno quando il motore le descrive (settings-template.ini) o le legge. Il port resta «da verificare» finché una partita non dura almeno un minuto.", "Muted"));
                args = new TextBox { Text = prop.Existing?.Args ?? "\"{game_exe}\"", Margin = new Thickness(0, 8, 0, 0), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 360 };
                sp.Children.Add(args);
                keepProfile = new CheckBox { Content = "Ricorda questo motore: i prossimi pacchetti con la stessa struttura si avvieranno così", IsChecked = true, Margin = new Thickness(0, 10, 0, 0), Foreground = (System.Windows.Media.Brush)W.FindResource("TextBrush") };
                sp.Children.Add(keepProfile);
            }
            var notes = plan.Notes.Count > 0 ? plan.Notes : (a?.Changelog != null ? a.Changelog.Replace("\r", "").Split('\n').ToList() : new List<string>());
            if (notes.Count > 0)
            {
                var h = T("Novità (" + (plan.Notes.Count > 0 ? plan.NotesSource : "port.json") + ")", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 10, 0, 4); sp.Children.Add(h);
                sp.Children.Add(new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(string.Join("\n", notes), "Muted") });
            }
            var keep = T("Restano come sono: salvataggi, preferenze del launcher, personalizzazioni, contenuti del gioco, shader compilati e gli altri port. Se installi una versione diversa del port in uso, le sue impostazioni del motore ripartono dai valori predefiniti della nuova versione, con una copia delle precedenti.", "Muted");
            keep.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(keep);
            var body = new ScrollViewer { Content = sp, MaxHeight = Math.Max(260, W.ActualHeight - 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Action cancel = () => { pendingUpdateRepo = null; P.Ports.CleanPacked(); };
            if (blocked)
                ShowDialog(prop.Name + (plan.Version != null ? " " + plan.Version : ""), Path.GetFileName(file), body, 780, ("Chiudi", "PrimaryButton", cancel));
            else if (!prop.Recognized && !plan.IsUpdate)
                ShowDialog(prop.Name + (plan.Version != null ? " " + plan.Version : ""), Path.GetFileName(file), body, 780,
                    ("Configura passo per passo", "PrimaryButton", () => { if (repoOk()) StartPortWizard(file, plan, prop, engine, release); }),
                    ("Installa con questi argomenti", "GhostButton", () =>
                    {
                        if (!repoOk()) return;
                        if (keepProfile?.IsChecked == true) SaveManualProfile(prop, plan, args?.Text);
                        InstallPort(file, plan.Sha256, prop, engine, args?.Text, release);
                    }),
                    ("Annulla", "GhostButton", cancel));
            else
                ShowDialog(prop.Name + (plan.Version != null ? " " + plan.Version : ""), Path.GetFileName(file), body, 780,
                    (plan.IsUpdate ? "Aggiorna" : "Installa", "PrimaryButton", () =>
                    {
                        if (!repoOk()) return;
                        if (keepProfile?.IsChecked == true) SaveManualProfile(prop, plan, args?.Text);
                        InstallPort(file, plan.Sha256, prop, engine, args?.Text, release, allowRuntime?.IsChecked == true);
                    }),
                    ("Annulla", "GhostButton", cancel));
        }

        // The guided setup's answer kept as a profile: the engine's name and two files beside it identify the next packages
        // of this port, which then start the same way without asking.
        void SaveManualProfile(PortProposal prop, PackagePlan plan, string args)
        {
            try
            {
                var id = Regex.Replace((prop.Id ?? "port").ToLowerInvariant(), "[^a-z0-9-]", "-").Trim('-');
                if (id.Length == 0) id = "port";
                var marks = plan.BinFiles.Select(f => f.rel).Where(r => !r.Equals(plan.EngineName, StringComparison.OrdinalIgnoreCase) && !r.Contains("/") && !r.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && !r.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => r, StringComparer.OrdinalIgnoreCase).Take(2).ToList();
                Func<string, string> q = x => "\"" + (x ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                var json = "{\n  \"id\": " + q("utente-" + id) + ",\n  \"name\": " + q(prop.Name) + ",\n  \"family\": " + q(prop.Analysis?.Family ?? prop.Name) +
                    ",\n  \"engines\": [" + q(plan.EngineName) + "],\n  \"files\": [" + string.Join(", ", marks.Select(q)) + "],\n  \"contract\": \"custom\",\n  \"args\": " + q(args) +
                    ",\n  \"priority\": 30,\n  \"note\": \"Creato dalla configurazione guidata il " + DateTime.Now.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + "\"\n}\n";
                var dir = PortCatalog.UserDir(P.Root); Directory.CreateDirectory(dir);
                if (marks.Count == 0) { Log.W("manual profile not kept: no file identifies " + prop.Name); return; }
                File.WriteAllText(Path.Combine(dir, "utente-" + id + ".json"), json, new System.Text.UTF8Encoding(false));
                P.Ports.Load();
                Log.W("manual profile kept: utente-" + id);
            }
            catch (Exception e) { Log.W("manual profile: " + e.Message); }
        }

        // quiet: an update started by the launcher on its own; the outcome goes to the notifications, not to a dialog
        void InstallPort(string file, string sha, PortProposal prop, string engine, string args, string release = null, bool authorize = false, Action<PortEntry> after = null, bool quiet = false, Action<Exception> failed = null)
        {
            if (Run.Running || Runner.EngineAlreadyRunning())
            {
                if (quiet || failed != null) { Note("info", prop.Name + ": installazione rimandata", "Il gioco è in esecuzione: chiudilo, poi premi Aggiorna in Gestione port.", "ports"); failed?.Invoke(new InvalidOperationException("gioco in esecuzione")); }
                else Error("Gioco in esecuzione", "Chiudi il gioco prima di installare.");
                return;
            }
            pkgBusy = true;
            // this install links the port to a repository (typed in the preview, or declared by the package and
            // associated by the registry): right after, its updates are checked at once instead of at the next start
            var typedRepo = pendingUpdateRepo; pendingUpdateRepo = null;
            bool willLink = release == null && prop.Existing?.Release == null
                && (typedRepo != null || prop.Analysis?.Manifest?.UpdateRepository != null);
            var back = current == "ports" ? "ports" : "updates";
            Show(back);
            var report = PkgReporter();
            var releaseTag = release != null && releaseOf.TryGetValue(file, out var rt) ? rt : null;   // read here, on the window's thread
            Bg(() =>
            {
                BackupSavesBefore((prop.Existing == null ? "prima dell'installazione di " : "prima dell'aggiornamento di ") + prop.Name);
                try { return P.Ports.Install(file, sha, prop, engine, args, Runner.EngineAlreadyRunning, report, default(System.Threading.CancellationToken), release, releaseTag); }
                catch (PackageException ex) when (ex.Kind == ProblemKind.Integrity)
                {
                    throw new PackageException(ProblemKind.Integrity, "Lo ZIP è cambiato dopo l'anteprima o non è più leggibile. Selezionalo di nuovo: non è stato installato nulla.", ex);
                }
                finally { P.Ports.CleanPacked(); }
            }, done =>
            {
                pkgBusy = false; PkgDone();
                var (port, r) = done;
                if (authorize && port.Runtime != null) P.Ports.GrantConsent(port);
                if (release != null && releaseOf.TryGetValue(file, out var tag)) { P.Ports.SetReleaseTag(port, release, tag); releaseOf.Remove(file); portUpd.Remove(port.Id); }
                if (typedRepo != null && port.Release == null) P.Ports.Associate(port, typedRepo, port.Channel, port.GpuVariant);
                bool isActive = P.Ports.Active == port;
                var msg = prop.Existing == null
                    ? port.Display + " è installato in " + port.Root + ", accanto agli altri port."
                    : r.Version == "sconosciuta"
                        ? port.Name + " è installato senza versione dichiarata (il pacchetto non la dichiara). La versione precedente resta tra le versioni del port, in Gestione port."
                        : "È installata la versione " + r.Version + " di " + port.Name + " (prima: " + r.PreviousVersion + "). La versione precedente resta tra le versioni del port, in Gestione port.";
                if (r.KeptUserFiles.Count > 0) msg += "\n\nConservati i tuoi file del motore: " + string.Join(", ", r.KeptUserFiles) + ".";
                msg += "\n\nSalvataggi, preferenze del launcher, contenuti del gioco e shader compilati non sono stati toccati.";
                Log.W("port installed: " + port.Signature + " from " + Path.GetFileName(file) + " (" + (port.Kind ?? "full") + ", " + (port.Provenance ?? "?") + ")");
                RecordDownload(port.Display, Path.GetFileName(file), "installato", (port.Kind == "update" ? "aggiornamento " : "versione ") + port.Version, release != null ? "GitHub " + release : "file locale", new FileInfo(file).Length, sha);
                DropDownloaded(file);
                VerifySoon(port);
                if (quiet)
                {
                    if (isActive) { EnsureEngineSettings(); if (Updater.GimzzyPort == port) FixAfterUpdate(); }
                    Note("ok", port.Display + " aggiornato", msg, "ports");
                    Toast(port.Display + " aggiornato", "ok");
                }
                else if (isActive)
                {
                    EnsureEngineSettings();
                    Info(prop.Existing == null ? "Port installato" : "Aggiornamento completato", msg);
                    if (Updater.GimzzyPort == port) FixAfterUpdate();
                }
                else
                    Ask(prop.Existing == null ? "Port installato" : "Aggiornamento completato", msg + "\n\nVuoi giocare con " + port.Display + "?",
                        ("Usa " + port.Name, true, () => SwitchPort(port.Id)), ("Più tardi", false, null));
                Show(back);
                after?.Invoke(port);
                if (willLink && port.Release != null)
                {
                    Toast("Aggiornamenti di " + port.Name + " da " + port.Release, "ok");
                    CheckPortUpdates(true);   // an update already out shows its Aggiorna button (and note) at once
                }
            }, ex =>
            {
                pkgBusy = false; PkgDone(); Show(back);
                var pe = ex as PackageException;
                if (quiet || failed != null)
                {
                    Note("err", "Aggiornamento di " + prop.Name + " non installato", ex.Message + " La versione installata è rimasta com'era.", "ports");
                    failed?.Invoke(ex);
                }
                else if (pe != null && pe.Kind == ProblemKind.Locked)
                    Ask(pe.Title, pe.Message, ("Riprova", true, () => { pendingUpdateRepo = typedRepo; InstallPort(file, sha, prop, engine, args, release, authorize, after); }), ("Annulla", false, null));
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
