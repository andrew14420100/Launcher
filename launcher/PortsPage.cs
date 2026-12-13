// Gestione port: the port in use, the ones installed next to it with their kept versions, importing a new one (ZIP, folder,
// a GitHub release, drag and drop) and the updates its repository published. GIOCA always starts the port in use.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        string portsSel;                                    // the port whose versions are shown
        Dictionary<string, List<GhRelease>> releasesSeen;   // read on request, kept while the launcher is open
        string releasesError;

        UIElement PortsPage()
        {
            var reg = P.Ports;
            var sel = reg.Find(portsSel) ?? reg.Active ?? reg.State.Ports.FirstOrDefault();
            portsSel = sel?.Id;
            var page = PageOf("Gestione port", "I port installati uno accanto all'altro, con le loro versioni. GIOCA avvia sempre il port in uso.",
                PortsHero(reg.Active), PortListCard(), sel != null ? PortVersionsCard(sel) : null, sel != null ? PortRuntimeCard(sel) : null, sel != null ? PortDiagnosticsCard(sel) : null, PortImportCard(), PortProfilesCard(), PortReleasesCard(), PortSpaceCard(), PortIsolationCard());
            return page;
        }

        UIElement PortsHero(PortEntry p)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = "IN USO", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ink3, Margin = new Thickness(0, 0, 0, 4) });
            text.Children.Add(new TextBlock { Text = p?.Display ?? "Nessun port installato", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display"), TextWrapping = TextWrapping.Wrap });
            var facts = new TextBlock { FontSize = 13, Foreground = Ink2, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            text.Children.Add(facts);
            if (p != null)
            {
                var parts = new List<string> { FamilyText(p), p.Engine, p.Builtin ? "bin\\ del pacchetto" : p.Root };
                if (!string.IsNullOrEmpty(p.Arch)) parts.Insert(2, p.Arch);
                facts.Text = string.Join(" · ", parts.Where(x => !string.IsNullOrEmpty(x)));
                var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                chips.Children.Add(Chip(ProvenanceText(p), p.Provenance == "ufficiale" || p.Provenance == "pubblicato" || (p.Builtin && p.Provenance == null) ? Ok : Muted));
                chips.Children.Add(Chip(p.Verified ? "Verificato" : "Da verificare", p.Verified ? Ok : Muted));
                var size = Chip("Spazio…", Muted); chips.Children.Add(size);
                text.Children.Add(chips);
                Bg(() => P.Ports.DiskBytes(p), b => { if (size is Border bd && bd.Child is TextBlock tb) tb.Text = Util.Size(b) + " su disco"; }, e => { });
            }
            else facts.Text = "Importa lo ZIP di un port o la cartella in cui è già installato: il launcher ne riconosce struttura, versione e motore.";
            g.Children.Add(text);
            var acts = Buttons(Btn("Importa port…", () => InstallFromFile(null), true), Btn("Da cartella…", () => InstallFromFolder(null)));
            acts.VerticalAlignment = VerticalAlignment.Center; acts.Margin = new Thickness(20, 0, 0, 0);
            Grid.SetColumn(acts, 1); g.Children.Add(acts);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(24, 20, 24, 20), Child = g, Margin = new Thickness(0, 0, 0, 16) });
        }

        static string FamilyText(PortEntry p)
        {
            if (string.IsNullOrEmpty(p.Family)) return "Famiglia non riconosciuta";
            return p.Family + (p.FamilySource != null && p.FamilySource.Contains("non verificato") ? " (nome dichiarato, non verificato)" : "");
        }

        static string ProvenanceText(PortEntry p)
        {
            switch (p.Provenance)
            {
                case "ufficiale": return "Build ufficiale riconosciuta";
                case "pubblicato": return "SHA-256 uguale a quello pubblicato";
                case "sconosciuta": return "Origine non verificata";
                default: return p.Builtin ? "Incluso nel pacchetto del launcher" : "Origine non registrata";
            }
        }

        Border PortListCard()
        {
            var reg = P.Ports;
            var items = new List<UIElement>();
            if (reg.State.Ports.Count == 0)
                items.Add(T("Nessun port installato.", "Muted"));
            foreach (var p in reg.State.Ports)
            {
                var pp = p; bool active = reg.Active == p;
                var help = (active ? "In uso · " : "") + FamilyText(p) + " · " + PortState(p) + "\n" + ProvenanceText(p) + (p.Release != null ? " · GitHub " + p.Release : "") + " · " + (p.Builtin ? "bin\\ del pacchetto" : p.Root);
                var acts = new List<UIElement>();
                if (!active) acts.Add(Btn("Attiva", () => SwitchPort(pp.Id), true));
                acts.Add(Btn("Versioni", () => { portsSel = pp.Id; Show("ports"); }));
                acts.Add(Btn("Aggiorna da ZIP…", () => InstallFromFile(pp.Id)));
                if (!p.Verified && p.Contract == Contract.Larp) acts.Add(Btn("Verifica", () => VerifySoon(pp)));
                if (!p.Builtin) acts.Add(Btn("Disinstalla", () => RemovePort(pp)));
                items.Add(Row(p.Display, help, Buttons(acts.ToArray())));
            }
            return Card("Port installati", "Ognuno nella sua cartella, con motore, impostazioni del motore e cache propri. Cambiare port non tocca gli altri.", items.ToArray());
        }

        Border PortVersionsCard(PortEntry p)
        {
            var list = new StackPanel(); list.Children.Add(Loading("Lettura delle versioni…"));
            Bg(() => P.Ports.Versions(p), vs =>
            {
                list.Children.Clear();
                foreach (var v in vs)
                {
                    var vv = v;
                    var when = v.Date.HasValue ? v.Date.Value.ToString("d MMM yyyy, HH:mm") : null;
                    var help = v.Current ? "Installata e in uso da questo port" : string.Join(" · ", new[] { "Copia conservata", when, ReasonText(v.Reason) }.Where(x => !string.IsNullOrEmpty(x)));
                    var acts = new List<UIElement> { Btn("Changelog", () => ShowChangelog(p, vv.Version)) };
                    if (!v.Current)
                    {
                        acts.Insert(0, Btn("Ripristina", () => RestorePortVersion(p, vv), true));
                        acts.Add(Btn("Elimina", () => DeletePortVersion(p, vv)));
                    }
                    list.Children.Add(Row("Versione " + (v.Version ?? "?"), help, Buttons(acts.ToArray())));
                }
                if (vs.Count <= 1) list.Children.Add(T("Le versioni sostituite da un aggiornamento restano qui, fino a " + PortRegistry.KeepVersions + ", per tornare indietro. Le copie create a mano non vengono mai eliminate da sole.", "Muted"));
            }, e => { list.Children.Clear(); list.Children.Add(T("Versioni non lette: " + e.Message, "Muted")); });
            return Card("Versioni di " + p.Name, "Ripristinare una versione la rimette al posto di quella installata, che resta conservata. I salvataggi non cambiano.", list);
        }

        static string ReasonText(string r)
        {
            if (string.IsNullOrEmpty(r)) return null;
            if (r == "manuale") return "creata a mano, non viene eliminata da sola";
            return r;
        }

        void RestorePortVersion(PortEntry p, PortVersion v)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare versione."); return; }
            Ask("Ripristinare la versione " + v.Version + "?", p.Name + " torna alla versione " + v.Version + ". Quella installata ora (" + p.Version + ") resta tra le versioni conservate. Salvataggi, contenuti del gioco e altri port non cambiano.",
                ("Ripristina", true, () => Bg(() => { P.Ports.RestoreVersion(p, v.Dir); return true; }, _ =>
                {
                    Log.W("port " + p.Id + " restored to " + v.Version);
                    RecordDownload(p.Name + " " + v.Version, null, "ripristinato", "dalla copia conservata");
                    if (P.Ports.Active == p) EnsureEngineSettings();
                    Toast(p.Name + " " + v.Version + " ripristinato", "ok");
                    Show("ports");
                }, e => Error("Versione non ripristinata", e.Message + "\n\nLa versione installata non è cambiata."))),
                ("Annulla", false, null));
        }

        void DeletePortVersion(PortEntry p, PortVersion v)
        {
            AskStyled("Eliminare la copia della versione " + v.Version + "?", "Viene eliminata solo questa copia conservata di " + p.Name + ". La versione installata, i salvataggi e gli altri port restano.",
                ("Elimina", "DangerButton", () => Bg(() => { P.Ports.DeleteVersion(p, v.Dir); return true; }, _ => Show("ports"), e => Error("Copia non eliminata", e.Message))),
                ("Annulla", "GhostButton", null));
        }

        void ShowChangelog(PortEntry p, string version)
        {
            Bg(() => P.Ports.Changelog(p, version), text =>
            {
                var body = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(string.IsNullOrWhiteSpace(text) ? "Il pacchetto di questa versione non contiene note sulle novità." : text.Trim(), "Body") };
                ShowDialog("Novità di " + p.Name + " " + version, null, body, 680, ("Chiudi", "GhostButton", null));
            });
        }

        Border PortImportCard()
        {
            var repo = new TextBox { Width = 300 };
            Action add = () =>
            {
                var r = PortSources.Normalize(repo.Text);
                if (r == null) { Error("Repository non valido", "Scrivi il repository come proprietario/nome (ad esempio autore/mio-port) o incolla il suo indirizzo github.com."); return; }
                var all = PortSources.Load(P.Root); if (!all.Contains(r, StringComparer.OrdinalIgnoreCase)) all.Add(r);
                PortSources.Save(P.Root, all);
                releasesSeen = null;
                Toast(r + " aggiunto alle fonti", "ok");
                Show("ports");
            };
            repo.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) add(); };
            var repoRow = new StackPanel { Orientation = Orientation.Horizontal };
            repoRow.Children.Add(repo); repoRow.Children.Add(Btn("Aggiungi", add));
            return Card("Importa un port", "Il launcher legge struttura, motore, architettura e dipendenze del pacchetto, mai solo il nome. Prima di installare mostra cosa ha riconosciuto e chiede conferma.",
                Row("File ZIP", "Pacchetto completo o aggiornamento incrementale, così come l'hai scaricato. Puoi anche trascinarlo sulla finestra.", Btn("Scegli il file…", () => InstallFromFile(null), true)),
                Row("Cartella", "Un port già estratto o installato altrove: viene copiato nel launcher, la cartella originale resta com'è.", Btn("Scegli la cartella…", () => InstallFromFolder(null))),
                Row("Release GitHub", "Un repository in cui l'autore pubblica il port. Il launcher scarica solo i file ZIP delle sue release e ne confronta lo SHA-256 con quello pubblicato da GitHub.", repoRow),
                Row("Profili dei port", "Un port nuovo non richiede un nuovo launcher: un profilo JSON in questa cartella indica come riconoscerlo e avviarlo. Il formato è in docs/PORTS.md.",
                    Btn("Apri la cartella", () =>
                    {
                        var dir = Path.Combine(P.Root, "UserData", "port-profiles"); Directory.CreateDirectory(dir);
                        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch (Exception e) { Error("Cartella non aperta", e.Message); }
                    })));
        }

        Border PortReleasesCard()
        {
            var sources = PortSources.Load(P.Root);
            var body = new StackPanel();
            if (sources.Count == 0)
            {
                body.Children.Add(T("Nessuna fonte. Aggiungi il repository GitHub di un port in «Importa un port»: le sue release compaiono qui, con le novità e il pulsante per installarle.", "Muted"));
                return Card("Release dei port", null, body);
            }
            Action fill = null;
            fill = () =>
            {
                body.Children.Clear();
                if (releasesError != null) body.Children.Add(T(releasesError, "Muted"));
                foreach (var repo in sources)
                {
                    var rr = repo;
                    var installed = P.Ports.State.Ports.FirstOrDefault(x => string.Equals(x.Release, repo, StringComparison.OrdinalIgnoreCase));
                    List<GhRelease> rels = null; releasesSeen?.TryGetValue(repo, out rels);
                    string help;
                    var acts = new List<UIElement>();
                    if (rels == null) help = installed != null ? "Installato: " + installed.Display : "Non ancora letto";
                    else if (rels.Count == 0) help = "Nessuna release pubblicata con un file ZIP";
                    else
                    {
                        var newer = installed != null ? PortSources.Newer(rels, installed.Version) : null;
                        var target = installed == null ? rels[0] : newer;
                        help = installed == null ? "Ultima release: " + rels[0].Title + " · non installato"
                            : newer != null ? "Disponibile " + newer.Title + " · installato " + installed.Version
                            : "Aggiornato · " + installed.Display;
                        if (target != null)
                        {
                            var asset = PortSources.Pick(target, installed != null);
                            var tg = target;
                            help += "\n" + asset.Name + " · " + Util.Size(asset.Size) + (asset.Sha256 != null ? " · SHA-256 pubblicato da GitHub" : " · GitHub non pubblica lo SHA-256 di questo file");
                            acts.Add(Btn(installed == null ? "Installa" : "Aggiorna", () => DownloadRelease(rr, tg, asset, installed?.Id), true));
                            acts.Add(Btn("Novità", () => ShowDialog(tg.Title, rr, new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(string.IsNullOrWhiteSpace(tg.Body) ? "La release non ha note." : tg.Body.Trim(), "Body") }, 680, ("Chiudi", "GhostButton", null))));
                        }
                        if (rels.Count > 1) acts.Add(Btn("Altre versioni", () => ChooseRelease(rr, rels, installed)));
                    }
                    acts.Add(Btn("Rimuovi la fonte", () =>
                    {
                        PortSources.Save(P.Root, PortSources.Load(P.Root).Where(x => !string.Equals(x, rr, StringComparison.OrdinalIgnoreCase)));
                        releasesSeen?.Remove(rr); Show("ports");
                    }));
                    body.Children.Add(Row(repo, help, Buttons(acts.ToArray())));
                }
            };
            fill();
            var check = Btn("Cerca aggiornamenti", null, true);
            check.Click += (s, e) =>
            {
                check.IsEnabled = false; check.Content = "Lettura delle release…";
                Bg(() =>
                {
                    var found = new Dictionary<string, List<GhRelease>>(StringComparer.OrdinalIgnoreCase); var errors = new List<string>();
                    foreach (var r in sources)
                    {
                        try { found[r] = PortSources.Releases(r, false, CancellationToken.None).GetAwaiter().GetResult(); }
                        catch (Exception ex) { errors.Add(r + ": " + ex.Message); }
                    }
                    return (found, errors);
                }, res =>
                {
                    releasesSeen = res.found; releasesError = res.errors.Count > 0 ? string.Join("\n", res.errors) : null;
                    check.IsEnabled = true; check.Content = "Cerca aggiornamenti";
                    fill();
                }, ex => { check.IsEnabled = true; check.Content = "Cerca aggiornamenti"; Error("Release non lette", ex.Message); });
            };
            return Card("Release dei port", "Le release si leggono quando lo chiedi, non in sottofondo. Gli aggiornamenti dei port sono separati da quelli del launcher.", body, Buttons(check));
        }

        void ChooseRelease(string repo, List<GhRelease> rels, PortEntry installed)
        {
            var sp = new StackPanel();
            foreach (var r in rels.Take(10))
            {
                var rr = r; var asset = PortSources.Pick(r, installed != null);
                var tag = installed != null && Semver.Compare(r.Version, installed.Version) == 0 ? " · installata" : "";
                sp.Children.Add(Row(r.Title + tag, asset.Name + " · " + Util.Size(asset.Size) + (r.Published != null && DateTime.TryParse(r.Published, out var d) ? " · " + d.ToString("d MMM yyyy") : ""),
                    Btn("Scarica", () => DownloadRelease(repo, rr, asset, installed?.Id))));
            }
            ShowDialog("Versioni pubblicate", repo, new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp }, 720, ("Chiudi", "GhostButton", null));
        }

        Border PortIsolationCard()
        {
            return Card("Cosa resta separato", null,
                Row("Di ogni port", "Motore e sue librerie, impostazioni del motore (options.ini), cache dei driver, variabili d'ambiente dichiarate dal port, versioni conservate e novità.", new Border()),
                Row("In comune", "Preferenze del launcher, contenuti del gioco e shader compilati. Cambiando port le impostazioni del motore precedente vanno in un backup e quelle del nuovo partono dai suoi valori predefiniti.", new Border()),
                Row("Salvataggi", "Ogni port nuovo ha i suoi; li condivide solo con i port che dichiarano lo stesso formato, e solo se lo scegli. Prima di cambiare port, installare o aggiornare il launcher ne fa una copia. Nessuna operazione li elimina, li converte o li sposta.", Btn("Apri Salvataggi", () => Show("saves"))));
        }

        // ---------- folder and drag and drop ----------
        void InstallFromFolder(string forPort)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare un port."); return; }
            string dir;
            using (var d = new WinForms.FolderBrowserDialog { Description = "La cartella del port: quella con il motore (ad esempio larp.exe) o con la sua cartella bin", ShowNewFolderButton = false })
            { if (d.ShowDialog() != WinForms.DialogResult.OK) return; dir = d.SelectedPath; }
            ImportFolder(dir, forPort);
        }

        void ImportFolder(string dir, string forPort)
        {
            if (pkgBusy || luBusy) { Toast("Un'installazione è già in corso", "info"); return; }
            pkgBusy = true;
            Show(current == "ports" ? "ports" : "updates");
            var report = PkgReporter();
            Bg(() => P.Ports.PackFolder(dir, (d, t) => report(new InstallProgress("Lettura della cartella", d, t))), zip =>
            {
                pkgBusy = false; PkgDone();
                Log.W("port folder packed: " + dir);
                Preview(zip, forPort, null);
            }, ex => { pkgBusy = false; PkgDone(); P.Ports.CleanPacked(); PackageError(ex); });
        }

        void EnableDrop()
        {
            W.AllowDrop = true;
            W.DragOver += (s, e) =>
            {
                var files = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
                bool ok = files != null && files.Length == 1 && (Directory.Exists(files[0]) || files[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
            };
            W.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length != 1) return;
                e.Handled = true;
                var f = files[0];
                if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare un port."); return; }
                if (pkgBusy || luBusy) { Toast("Un'installazione è già in corso", "info"); return; }
                if (current != "ports" && current != "updates") Show("ports");
                if (Directory.Exists(f)) ImportFolder(f, null);
                else if (File.Exists(f) && f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Preview(f, null, null);
            };
        }
    }
}
