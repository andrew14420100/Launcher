using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        static string PortLabel(string id) => id.StartsWith("local-", StringComparison.Ordinal) ? id.Substring(6) : id;

        Border QuickPlayCard(bool inUpdates = false)
        {
            var port = new ComboBox { MinWidth = 210 };
            var mod = new ComboBox { MinWidth = 210 };
            port.Items.Add(new ComboBoxItem { Content = "GIMZZY incluso", Tag = "" });
            mod.Items.Add(new ComboBoxItem { Content = "Nessuna mod", Tag = "" });
            string error = null;
            try
            {
                foreach (var id in ports.Installed())
                {
                    var version = ports.ActiveVersion(id);
                    port.Items.Add(new ComboBoxItem { Content = PortLabel(id) + " · " + version.Replace("non-rilevata", "versione non rilevata"), Tag = id });
                }
                foreach (var path in ports.ImportedMods())
                {
                    var file = Path.GetFileName(path);
                    var name = Path.GetFileNameWithoutExtension(path);
                    int suffix = name.LastIndexOf('-');
                    mod.Items.Add(new ComboBoxItem { Content = suffix < 0 ? name : name.Substring(0, suffix) + " · " + name.Substring(suffix + 1), Tag = file });
                }
            }
            catch (Exception ex) { error = ex.Message; }
            SelectSaved(port, Cfg["quick_port"]);
            SelectSaved(mod, QuickMod);
            port.SelectionChanged += (_, __) =>
            {
                if (!(port.SelectedItem is ComboBoxItem item)) return;
                Cfg["quick_port"] = (string)item.Tag;
                Show(inUpdates ? "updates" : "home");
            };
            mod.SelectionChanged += (_, __) => { if (mod.SelectedItem is ComboBoxItem item) QuickMod = (string)item.Tag; };
            var status = T(error ?? "", "Muted");
            var launch = Btn("Avvia", Launch, true, "");
            var clear = Btn("Disattiva mod", () => mod.SelectedIndex = 0, false, "");
            Action update = () =>
            {
                clear.IsEnabled = QuickMod.Length > 0;
                launch.Content = clear.IsEnabled ? "Avvia con la mod" : "Avvia";
            };
            port.SelectionChanged += (_, __) => update();
            mod.SelectionChanged += (_, __) => update();
            update();
            return Card(inUpdates ? "Motori installati" : "Avvio rapido", null,
                Row("Port", null, port), Row("Mod", "GIMZZY incluso: shader sostitutivi. Port importati: dati in mods/.", mod),
                Buttons(launch, clear, Btn("Controlla compatibilità", CheckQuickCompatibility, false, "")),
                Buttons(Btn("Importa port ZIP…", ImportLocalPort, false, ""),
                    Btn("Importa mod ZIP…", ImportModZip, false, ""),
                    Btn("Leggi istruzioni", () =>
                    {
                        try
                        {
                            var path = SelectedModPath();
                            if (path == null) { Toast("Seleziona una mod importata.", "info"); return; }
                            PortAction(() => ports.InspectMod(path), preview => ShowModPreview(path, preview, false));
                        }
                        catch (Exception ex) { Error("Istruzioni non disponibili", ex.Message); }
                    }, false, ""),
                    Btn("Aggiorna GIMZZY da ZIP…", ImportGimzzyUpdate, false, ""),
                    Btn("Profilo di avvio…", EditPortProfile, false, ""),
                    Btn("Ripristina port", RollbackQuickPort, false, "")), status);
        }

        string QuickMod
        {
            get => Cfg["quick_mod_" + Cfg["quick_port"]];
            set => Cfg["quick_mod_" + Cfg["quick_port"]] = value;
        }

        static void SelectSaved(ComboBox combo, string saved)
        {
            var item = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(candidate => (string)candidate.Tag == saved);
            if (item != null) combo.SelectedItem = item;
            else
            {
                var missing = new ComboBoxItem { Content = "Selezione non disponibile", Tag = saved };
                combo.Items.Add(missing);
                combo.SelectedItem = missing;
            }
        }

        string SelectedModPath()
        {
            string file = QuickMod;
            if (file.Length == 0) return null;
            return ports.ImportedMods().SingleOrDefault(p => string.Equals(Path.GetFileName(p), file, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("La mod selezionata non è più disponibile.");
        }

        void OfferLaunchWithoutMod(string mod, ModPreview preview, string detail, Action launch)
        {
            if (preview.HasNativeProgram)
                detail = "Lo ZIP contiene un programma o un componente nativo. " + detail;
            Ask("Mod incompatibile con il port selezionato", detail,
                ("Disattiva mod e avvia", true, () =>
                {
                    QuickMod = "";
                    if (current == "home" || current == "updates") Show(current);
                    launch();
                }),
                ("Leggi istruzioni", false, () => ShowModPreview(mod, preview, false)),
                ("Annulla", false, null));
        }

        void LaunchQuickPort()
        {
            try
            {
                var id = Cfg["quick_port"];
                var mod = SelectedModPath();
                var game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
                var arguments = CustomPortArguments(id);
                bool fromRoot = Cfg.Flag("port_root_" + id, false);
                Action<string> launch = selected => PortAction(() =>
                {
                    ports.Launch(id, selected, game, arguments, fromRoot);
                    return true;
                }, _ => Toast(selected == null ? "Port avviato." : "Port avviato con la mod."));

                if (mod == null) launch(null);
                else PortAction(() => ports.InspectMod(mod), preview =>
                {
                    if (preview.BlockReason == null) launch(mod);
                    else OfferLaunchWithoutMod(mod, preview, preview.BlockReason, () => launch(null));
                });
            }
            catch (Exception ex) { Error("Avvio non riuscito", ex.Message); }
        }

        string[] CustomPortArguments(string id)
        {
            string saved = Cfg["port_args_" + id];
            if (saved.Length == 0) return null;
            var text = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(saved));
            return text.Split(new[] { '\n' }).Skip(1).ToArray();
        }

        void EditPortProfile()
        {
            string id = Cfg["quick_port"];
            if (id.Length == 0) { Toast("Seleziona un port importato.", "info"); return; }
            try
            {
                var configured = CustomPortArguments(id);
                var automatic = new CheckBox { Content = "Usa il profilo rilevato dal launcher", IsChecked = configured == null };
                var args = new TextBox { AcceptsReturn = true, MinHeight = 100, MaxLength = 4096,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = string.Join("\n", configured ?? ports.SuggestedArguments(id)),
                    IsEnabled = configured != null };
                automatic.Checked += (_, __) => args.IsEnabled = false;
                automatic.Unchecked += (_, __) => args.IsEnabled = true;
                var fromRoot = new CheckBox { Content = "Avvia dalla radice dello ZIP", IsChecked = Cfg.Flag("port_root_" + id, false) };
                var body = new StackPanel();
                body.Children.Add(automatic);
                body.Children.Add(T("Un argomento per riga. {game_exe} indica il file configurato in File di gioco. {game_dir} indica la sua cartella. {save_dir} indica la cartella dei salvataggi.", "Muted"));
                body.Children.Add(args);
                body.Children.Add(fromRoot);
                ShowDialog("Profilo di avvio", PortLabel(id), body, 730,
                    ("Salva", "PrimaryButton", () =>
                    {
                        var lines = args.Text.Replace("\r\n", "\n").Split('\n').Where(line => line.Length != 0);
                        Cfg["port_args_" + id] = automatic.IsChecked == true ? "" :
                            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("args" + string.Concat(lines.Select(line => "\n" + line))));
                        Cfg.SetFlag("port_root_" + id, fromRoot.IsChecked == true);
                        Toast("Profilo salvato.");
                    }), ("Annulla", "GhostButton", null));
            }
            catch (Exception ex) { Error("Profilo non disponibile", ex.Message); }
        }

        void CheckQuickCompatibility()
        {
            var id = Cfg["quick_port"];
            var game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
            if (id.Length == 0)
            {
                var missing = Runner.MissingEngineFiles();
                var status = (game.Ok ? "File del gioco rilevati." : game.Problem) + "\n" +
                    (missing.Count == 0 ? "Componenti GIMZZY presenti." : "Componenti mancanti: " + string.Join(", ", missing));
                try
                {
                    var path = SelectedModPath();
                    if (path == null) Info("Compatibilità GIMZZY", status);
                    else PortAction(() => ports.InspectMod(path), preview => Info("Compatibilità GIMZZY", status + "\n" +
                        (preview.GimzzyShaders
                            ? "Formato ZIP shader riconosciuto. La compatibilità dei binding viene controllata dal motore."
                            : "Questa mod non usa il formato shader supportato da GIMZZY incluso.")));
                }
                catch (Exception ex) { Error("Controllo non riuscito", ex.Message); }
                return;
            }
            var modName = QuickMod;
            try
            {
                var mod = SelectedModPath();
                PortAction(() =>
                {
                    var portStatus = ports.CheckInstalledCompatibility(id);
                    var args = CustomPortArguments(id) ?? ports.SuggestedArguments(id);
                    var modStatus = modName.Length == 0 ? "" : "\n" +
                        (ports.InspectMod(mod).BlockReason ?? "Struttura ZIP della mod supportata. Il port deve caricare mods/.");
                    var gameStatus = game.Ok
                        ? "File del gioco rilevati. Il port deve supportare PORT_GAME_DIR o avere una configurazione propria."
                        : game.Problem;
                    var profileStatus = args.Length == 0 ? "Avvio diretto." : "Profilo con " + args.Length + " argomenti.";
                    return portStatus + "\n" + profileStatus + "\n" + gameStatus + modStatus + "\nLa compatibilità effettiva con il titolo richiede una prova di avvio.";
                }, status => Info("Compatibilità · " + PortLabel(id), status));
            }
            catch (Exception ex) { Error("Controllo non riuscito", ex.Message); }
        }

        void RollbackQuickPort()
        {
            var id = Cfg["quick_port"];
            if (id.Length == 0) { Toast("Scegli un port importato.", "info"); return; }
            Ask("Ripristinare la versione precedente?", PortLabel(id),
                ("Ripristina", true, () => PortAction(() => { ports.Rollback(id); return true; }, _ => Show(current == "updates" ? "updates" : "home"))),
                ("Annulla", false, null));
        }
    }
}
