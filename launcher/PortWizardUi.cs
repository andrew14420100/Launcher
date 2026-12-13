// The guided setup of a port no profile describes, in five short steps: program, start, files and saves, checks, summary.
// The user picks from what the package contains; nothing is typed into JSON and nothing runs before the summary is accepted.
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
        sealed class WizardState
        {
            public string File, Engine, Release; public PackagePlan Plan; public PortProposal Prop;
            public WizardChoices C = new WizardChoices();
            public string Name; public bool KeepProfile = true; public int Step;
            public List<string> Bin;
        }

        const int WizardSteps = 5;

        void StartPortWizard(string file, PackagePlan plan, PortProposal prop, string engine, string release)
        {
            var w = new WizardState { File = file, Plan = plan, Prop = prop, Engine = engine, Release = release, Name = prop.Name };
            w.Bin = plan.BinFiles.Select(f => f.rel.Replace('\\', '/')).ToList();
            w.C.Exe = plan.EngineName;
            w.C.TrialArgs = null;
            WizardStep(w);
        }

        CheckBox WizardCheck(string text, bool on, Action<bool> set)
        {
            var c = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 6, 0, 0), Foreground = (System.Windows.Media.Brush)W.FindResource("TextBrush") };
            c.Checked += (s, e) => set(true); c.Unchecked += (s, e) => set(false);
            return c;
        }

        static TextBox WizardBox(string text, Action<string> set, bool multi = false)
        {
            var b = new TextBox { Text = text ?? "", MinWidth = 360, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
                AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multi ? 64 : 0 };
            b.TextChanged += (s, e) => set(b.Text);
            return b;
        }

        void WizardStep(WizardState w)
        {
            var sp = new StackPanel();
            Action next = () => { w.Step++; WizardStep(w); }, back = () => { w.Step--; WizardStep(w); };
            Action cancel = () => P.Ports.CleanPacked();
            string title;
            switch (w.Step)
            {
                case 0:
                    title = "Quale programma avvia il gioco";
                    sp.Children.Add(T("Il pacchetto contiene questi programmi. Di solito è quello con il nome del port, nella cartella principale; strumenti come crash reporter o installer non vanno scelti.", "Muted"));
                    var progs = PortWizard.Programs(w.Bin);
                    sp.Children.Add(Row("Programma", null, Combo(progs.Select(p => (p, p)), progs.Contains(w.C.Exe) ? w.C.Exe : progs.FirstOrDefault(), v => w.C.Exe = v, 360)));
                    if (!progs.Contains(w.C.Exe)) w.C.Exe = progs.FirstOrDefault();
                    sp.Children.Add(Row("Nome del port", "Come compare nel launcher.", WizardBox(w.Name, v => w.Name = v)));
                    break;
                case 1:
                    title = "Come si avvia";
                    sp.Children.Add(T("Gli argomenti che chi distribuisce il port indica nelle istruzioni, uno per riga. I segnaposto vengono sostituiti all'avvio con i percorsi veri.", "Muted"));
                    var args = WizardBox(string.Join("\n", w.C.Args), v => w.C.Args = PortWizard.SplitArgs(v), true);
                    sp.Children.Add(args);
                    var ph = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                    foreach (var (tag, what) in new[] { ("{game_exe}", "eseguibile del gioco"), ("{game_dir}", "cartella del gioco"), ("{data_dir}", "dati del port"), ("{saves_dir}", "salvataggi"), ("{cache_dir}", "cache") })
                    {
                        var t = tag;
                        var b = Btn(t, () => { args.SelectedText = t; args.CaretIndex += t.Length; args.Focus(); });
                        b.ToolTip = what; b.Margin = new Thickness(0, 0, 8, 6); ph.Children.Add(b);
                    }
                    sp.Children.Add(ph);
                    sp.Children.Add(Row("Cartella di lavoro", "Alcuni motori cercano i loro file nella cartella da cui partono.",
                        Combo(new[] { ("port", "Cartella del port"), ("game", "Cartella del gioco") }, w.C.WorkInGameDir ? "game" : "port", v => w.C.WorkInGameDir = v == "game", 260)));
                    break;
                case 2:
                    title = "Impostazioni e salvataggi";
                    var cfg = PortWizard.ConfigFiles(w.Bin);
                    if (cfg.Count > 0)
                    {
                        sp.Children.Add(T("File di impostazioni del motore: il launcher li conserva quando aggiorni il port e li mostra in Gestione port.", "Muted"));
                        foreach (var c in cfg) { var cc = c; sp.Children.Add(WizardCheck(cc, w.C.Config.Contains(cc), on => { w.C.Config.Remove(cc); if (on) w.C.Config.Add(cc); })); }
                    }
                    else sp.Children.Add(T("Il pacchetto non contiene file di impostazioni riconoscibili.", "Muted"));
                    var folders = PortWizard.SaveFolders(w.Bin);
                    var kinds = new List<(string, string)> { ("data", "Cartella dei dati del port, gestita dal launcher (consigliata)") };
                    if (folders.Count > 0) kinds.Add(("package", "Una cartella del pacchetto"));
                    kinds.Add(("folder", "Una cartella di questo PC che il motore usa già"));
                    var detail = new StackPanel();
                    Action<string> showKind = null;
                    showKind = k =>
                    {
                        w.C.SavesKind = k; detail.Children.Clear();
                        if (k == "package")
                        {
                            if (!folders.Contains(w.C.SavesPath)) w.C.SavesPath = folders[0];
                            detail.Children.Add(Combo(folders.Select(f => (f, f)), w.C.SavesPath, v => w.C.SavesPath = v, 360));
                        }
                        else if (k == "folder")
                        {
                            var shown = T(Path.IsPathRooted(w.C.SavesPath ?? "") ? w.C.SavesPath : "Nessuna cartella scelta", "Muted");
                            detail.Children.Add(shown);
                            detail.Children.Add(Buttons(Btn("Scegli la cartella…", () =>
                            {
                                var d = PickFolder("La cartella in cui il motore scrive i salvataggi (ad esempio in Documenti)", null);
                                if (d == null) return;
                                w.C.SavesPath = d;
                                int n = 0; try { n = Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Take(10000).Count(); } catch { }
                                shown.Text = d + (n > 0 ? "\nContiene " + n + " file: restano come sono, il launcher li copia solo nei backup." : "\nCartella vuota.");
                            })));
                        }
                        else w.C.SavesPath = null;
                    };
                    sp.Children.Add(Row("Salvataggi", "Dove il motore li scrive. Una cartella fuori dal port richiederà la tua autorizzazione.", Combo(kinds, w.C.SavesKind, v => showKind(v), 420)));
                    sp.Children.Add(detail); showKind(w.C.SavesKind);
                    sp.Children.Add(Row("Formato dei salvataggi", "Facoltativo. Solo port con lo stesso formato possono condividerli; lascia vuoto se non lo sai.", WizardBox(w.C.SaveFormat, v => w.C.SaveFormat = v)));
                    break;
                case 3:
                    title = "Verifiche";
                    var a = w.Prop.Analysis;
                    if (a?.MissingDependencies.Count > 0)
                        sp.Children.Add(Check(false, "Dipendenze mancanti", string.Join(", ", a.MissingDependencies) + ": non sono nel pacchetto né in Windows. Il port non partirà finché non ci sono.", true));
                    else sp.Children.Add(Check(true, "Dipendenze", a?.Imports.Count > 0 ? a.Imports.Count + " librerie richieste, tutte presenti." : "Nessuna libreria mancante rilevata."));
                    if (a?.Arch != null) sp.Children.Add(Check(a.Arch != "x86", "Architettura " + a.Arch, a.Arch == "x86" ? "Programma a 32 bit: funziona, ma non usa tutta la memoria del PC." : "Adatta a Windows a 64 bit."));
                    var trialBox = WizardBox(w.C.TrialArgs ?? "--version", v => { if (w.C.TrialArgs != null) w.C.TrialArgs = v; });
                    var expectBox = WizardBox(w.C.TrialExpect, v => w.C.TrialExpect = v);
                    trialBox.IsEnabled = expectBox.IsEnabled = w.C.TrialArgs != null;
                    sp.Children.Add(WizardCheck("Prova di avvio dopo l'installazione", w.C.TrialArgs != null, on =>
                    {
                        w.C.TrialArgs = on ? trialBox.Text : null; trialBox.IsEnabled = expectBox.IsEnabled = on;
                    }));
                    sp.Children.Add(T("Il launcher avvia il programma del port con questi argomenti, per al massimo 20 secondi, senza il gioco, e controlla che risponda. Usa un argomento che non avvia una partita, come --version o --help.", "Muted"));
                    sp.Children.Add(trialBox);
                    sp.Children.Add(Row("Testo atteso", "Facoltativo: una parola che la risposta deve contenere.", expectBox));
                    break;
                default:
                    title = "Riepilogo";
                    RuntimeSpec spec;
                    try { spec = PortWizard.Build(w.C); }
                    catch (InvalidDataException e)
                    {
                        ShowDialog("Configurazione da correggere", "Passo " + WizardSteps + " di " + WizardSteps, T(e.Message, "Body"), 640, ("Indietro", "PrimaryButton", back), ("Annulla", "GhostButton", cancel));
                        return;
                    }
                    sp.Children.Add(Check(true, (string.IsNullOrWhiteSpace(w.Name) ? w.Prop.Name : w.Name.Trim()) + " · " + w.C.Exe, "Da verificare finché una partita non dura almeno un minuto" + (w.C.TrialArgs != null ? " o la prova di avvio non risponde come atteso." : ".")));
                    AddRuntimePreview(sp, spec, out var allow);
                    var marks = PortWizard.Marks(w.Bin, w.C.Exe);
                    if (marks.Count > 0)
                        sp.Children.Add(WizardCheck("Salva come profilo: i prossimi pacchetti con " + string.Join(" e ", marks) + " si configureranno da soli", w.KeepProfile, on => w.KeepProfile = on));
                    else { w.KeepProfile = false; sp.Children.Add(T("Il pacchetto non ha file, oltre al programma, che permettano di riconoscerlo: la configurazione vale solo per questa installazione.", "Muted")); }
                    var body = new ScrollViewer { Content = sp, MaxHeight = Math.Max(260, W.ActualHeight - 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    ShowDialog(title, "Passo " + WizardSteps + " di " + WizardSteps + " · " + Path.GetFileName(w.File), body, 780,
                        ("Installa", "PrimaryButton", () => FinishWizard(w, spec, allow?.IsChecked == true)), ("Indietro", "GhostButton", back), ("Annulla", "GhostButton", cancel));
                    return;
            }
            var buttons = new List<(string, string, Action)> { ("Avanti", "PrimaryButton", next) };
            if (w.Step > 0) buttons.Add(("Indietro", "GhostButton", back));
            buttons.Add(("Annulla", "GhostButton", cancel));
            ShowDialog(title, "Passo " + (w.Step + 1) + " di " + WizardSteps + " · configurazione guidata di " + w.Prop.Name,
                new ScrollViewer { Content = sp, MaxHeight = Math.Max(260, W.ActualHeight - 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 720, buttons.ToArray());
        }

        void FinishWizard(WizardState w, RuntimeSpec spec, bool authorize)
        {
            var prop = w.Prop;
            if (!string.IsNullOrWhiteSpace(w.Name)) prop.Name = w.Name.Trim();
            prop.Runtime = spec; prop.Contract = Contract.Custom; prop.Recognized = true;
            if (w.KeepProfile)
            {
                try
                {
                    var id = PortWizard.ProfileId(prop.Name);
                    var json = PortWizard.ProfileJson(id, prop.Name, prop.Analysis?.Family ?? prop.Name, w.C.Exe, PortWizard.Marks(w.Bin, w.C.Exe), spec,
                        "Creato dalla configurazione guidata il " + DateTime.Now.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("it-IT")));
                    var dir = PortCatalog.UserDir(P.Root); Directory.CreateDirectory(dir);
                    var path = Path.Combine(dir, id + ".json");
                    if (File.Exists(path)) File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak", false);
                    File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
                    P.Ports.Load();
                    Log.W("wizard profile kept: " + id);
                }
                catch (Exception e) { Log.W("wizard profile: " + e.Message); Toast("Profilo non salvato: " + e.Message, "warn"); }
            }
            var engine = w.C.Exe.Contains("/") ? w.Engine : w.C.Exe;
            InstallPort(w.File, w.Plan.Sha256, prop, engine, null, w.Release, authorize, w.C.TrialArgs != null && authorize ? (Action<PortEntry>)(port => VerifyPortRuntime(port)) : null);
        }

        // ---------- profiles kept in UserData\port-profiles: export and import ----------
        Border PortProfilesCard()
        {
            var dir = PortCatalog.UserDir(P.Root);
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            var rows = new List<UIElement>();
            var problems = P.Ports.Catalog?.Problems ?? new List<string>();
            foreach (var f in files)
            {
                var ff = f; var name = Path.GetFileName(f);
                var bad = problems.FirstOrDefault(p => p.StartsWith(name + ":"));
                rows.Add(Row(name, bad != null ? "Non usato: " + bad.Substring(name.Length + 1).Trim() : "In uso per riconoscere i pacchetti.", Btn("Esporta…", () => ExportProfile(ff))));
            }
            if (files.Count == 0) rows.Add(T("Nessun profilo personale. La configurazione guidata ne crea uno quando installi un port che il launcher non conosce.", "Muted"));
            rows.Add(Buttons(Btn("Importa profilo…", ImportProfileFile), Btn("Apri la cartella", () => { Directory.CreateDirectory(dir); Open(dir); })));
            return Card("Profili dei port", "Descrivono come riconoscere e avviare un port. Un profilo importato viene controllato come quelli integrati: niente script, solo le operazioni ammesse.", rows.ToArray());
        }

        void ExportProfile(string file)
        {
            using (var d = new WinForms.SaveFileDialog { Filter = "Profilo del port (*.json)|*.json", FileName = Path.GetFileName(file), Title = "Dove salvare il profilo", OverwritePrompt = true })
            {
                if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                try { File.Copy(file, d.FileName, true); Toast("Profilo esportato", "ok"); }
                catch (Exception e) { Error("Profilo non esportato", e.Message); }
            }
        }

        void ImportProfileFile()
        {
            string file;
            using (var d = new WinForms.OpenFileDialog { Filter = "Profilo del port (*.json)|*.json", Title = "Profilo da importare" })
            { if (d.ShowDialog() != WinForms.DialogResult.OK) return; file = d.FileName; }
            string json;
            try
            {
                if (new FileInfo(file).Length > 256 * 1024) throw new InvalidDataException("File troppo grande per un profilo.");
                json = File.ReadAllText(file);
            }
            catch (Exception e) { Error("Profilo non letto", e.Message); return; }
            Action<bool> save = null;
            save = replace =>
            {
                try
                {
                    var path = PortWizard.ImportProfile(json, PortCatalog.UserDir(P.Root), replace);
                    P.Ports.Load();
                    var p = new PortCatalog(); p.AddJson(json, "anteprima");
                    var spec = p.Profiles[0].Runtime;
                    Info("Profilo importato", Path.GetFileName(path) + " riconoscerà i pacchetti con " + string.Join(", ", p.Profiles[0].Engines) + "." +
                        (spec != null ? "\n\nCosa farà all'avvio:\n" + string.Join("\n", RuntimePolicy.Preview(spec).Select(l => "· " + l)) + (RuntimePolicy.ConsentItems(spec).Count > 0 ? "\n\nAlcune operazioni richiederanno la tua autorizzazione quando installi il port." : "") : ""));
                    Show("ports");
                }
                catch (IOException e) when (!replace)
                {
                    Ask("Sostituire il profilo?", e.Message + " Il nuovo prende il suo posto.", ("Sostituisci", true, () => save(true)), ("Annulla", false, null));
                }
                catch (Exception e) { Error("Profilo non importato", e.Message); }
            };
            save(false);
        }
    }
}
