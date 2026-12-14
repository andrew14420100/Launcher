// Gestione port · Aggiornamenti: every installed port can be tied to its GitHub repository. "Controlla aggiornamenti"
// reads them all, picks the package that fits (update or full, for this PC's card), and one click downloads it, checks
// its SHA-256 against the one GitHub published, and installs it with the usual backup and rollback. At start the
// launcher can check by itself and, only if the user turned it on, install the updates that need no decision.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        Dictionary<string, PortUpdateCheck> portUpd = new Dictionary<string, PortUpdateCheck>();
        DateTime? portUpdAt; bool portUpdBusy;
        readonly Queue<PortUpdateCheck> portUpdQueue = new Queue<PortUpdateCheck>();
        bool portUpdRunning;
        static readonly TimeSpan PortCheckEvery = TimeSpan.FromHours(6);

        // the card the port uses: the one chosen for it, otherwise this PC's main card
        string GpuOf(PortEntry p)
        {
            if (p.GpuVariant != null) return p.GpuVariant;
            switch (Hw?.Main?.Vendor) { case "NVIDIA": return "nvidia"; case "AMD": return "amd"; case "Intel": return "intel"; default: return null; }
        }

        void PortUpdatesStartup()
        {
            if (!Cfg.Flag("ports_update_check", true)) return;
            long last; long.TryParse(Cfg["ports_update_last", "0"], out last);
            if (last > 0 && DateTime.UtcNow - new DateTime(last, DateTimeKind.Utc) < PortCheckEvery) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            t.Tick += (s, e) => { t.Stop(); CheckPortUpdates(true); };
            t.Start();
        }

        // until when GitHub refuses this connection's requests, with the message it gave: shared by every check
        static (DateTime? until, string why) ghLimit;
        static bool GhLimited(out string why)
        {
            var l = ghLimit; why = l.why;
            return l.until != null && DateTime.Now < l.until.Value;
        }

        void CheckPortUpdates(bool auto, Action done = null)
        {
            var ports = P.Ports.State.Ports.Where(p => p.Release != null).ToList();
            if (ports.Count == 0) { if (!auto) Info("Nessun port collegato a GitHub", "Collega un port al suo repository GitHub (pulsante Collega GitHub… accanto al port, in Gestione port): da lì in poi gli aggiornamenti arrivano dalle sue release, senza ZIP da inserire a mano."); done?.Invoke(); return; }
            if (portUpdBusy) { done?.Invoke(); return; }
            // GitHub's limit still in force: asking again would only push its end further away
            if (GhLimited(out var still))
            {
                portUpd = ports.ToDictionary(p => p.Id, p => new PortUpdateCheck { Port = p, Repo = p.Release, Error = still });
                Log.W("port updates: not asked, " + still);
                if (current == "ports" || current == "updates") Show(current);
                done?.Invoke(); return;
            }
            portUpdBusy = true;
            var gpus = ports.ToDictionary(p => p.Id, GpuOf);
            Bg(() =>
            {
                var res = new Dictionary<string, PortUpdateCheck>();
                var read = new Dictionary<string, List<GhRelease>>(StringComparer.OrdinalIgnoreCase);
                string limited = null;   // GitHub's limit reached: the other repositories are not asked, it would only extend it
                foreach (var p in ports)
                {
                    var key = p.Release + (p.Channel == "prerelease" ? "+pre" : "");
                    if (limited != null) { res[p.Id] = new PortUpdateCheck { Port = p, Repo = p.Release, Error = limited }; continue; }
                    try
                    {
                        if (!read.TryGetValue(key, out var rels)) read[key] = rels = PortSources.Releases(p.Release, p.Channel == "prerelease", CancellationToken.None).GetAwaiter().GetResult();
                        res[p.Id] = PortUpdates.Check(p, p.Release, rels, gpus[p.Id]);
                    }
                    catch (Exception e)
                    {
                        res[p.Id] = new PortUpdateCheck { Port = p, Repo = p.Release, Error = e.Message };
                        if (e is GimzzyLauncher.SelfUpdate.UpdateException ue && ue.Kind == GimzzyLauncher.SelfUpdate.UpdateProblem.Busy) { limited = e.Message; ghLimit = (ue.Until, e.Message); }
                    }
                }
                return res;
            }, res =>
            {
                portUpdBusy = false; portUpd = res; portUpdAt = DateTime.Now;
                // offline or refused everywhere: the next start tries again instead of waiting six hours
                if (res.Values.Any(c => c.Error == null)) Cfg["ports_update_last"] = DateTime.UtcNow.Ticks.ToString();
                var avail = res.Values.Where(c => c.Available).ToList();
                Log.W("port updates: " + string.Join(", ", res.Values.Select(c => c.Port.Id + (c.Available ? " -> " + c.Release.Tag + " " + c.Asset.Asset.Name : c.Error != null ? " error " + c.Error : " up to date"))));
                if (auto && avail.Count > 0)
                {
                    if (Cfg.Flag("ports_update_install", false)) foreach (var c in avail) QueuePortUpdate(c, true);
                    else Note("info", avail.Count == 1 ? "Aggiornamento disponibile per " + avail[0].Port.Name : avail.Count + " port da aggiornare",
                        string.Join("\n", avail.Select(c => c.Port.Display + " → " + c.Release.Title)), "ports");
                }
                if (current == "ports" || current == "updates") Show(current);
                done?.Invoke();
            }, e => { portUpdBusy = false; if (!auto) Error("Aggiornamenti non controllati", e.Message); done?.Invoke(); });
        }

        void ConfirmPortUpdate(PortUpdateCheck c)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di aggiornare un port."); return; }
            var a = c.Asset.Asset;
            var sp = new StackPanel();
            sp.Children.Add(Check(true, c.Port.Display + " → " + c.Release.Title + (c.Release.Prerelease ? " (prerelease)" : ""),
                a.Name + " · pacchetto " + c.Asset.Kind + (c.Asset.Gpu != null ? " per schede " + ReleaseAssets.Maker(c.Asset.Gpu) : "") + " · " + Util.Size(a.Size) + "\nDa github.com/" + c.Repo));
            sp.Children.Add(Check(a.Sha256 != null, a.Sha256 != null ? "Integrità verificabile" : "Integrità non verificabile da GitHub",
                a.Sha256 != null ? "GitHub pubblica lo SHA-256 del file: il launcher lo confronta dopo il download e scarta un file diverso." : "GitHub non pubblica lo SHA-256 di questo file: dopo il download vedrai l'anteprima prima di installare.", a.Sha256 == null));
            sp.Children.Add(Check(true, "Sicurezza", "Prima di installare il launcher copia i salvataggi; la versione attuale resta tra le versioni del port e, se qualcosa va storto, viene rimessa al suo posto. Impostazioni del launcher e contenuti del gioco non cambiano."));
            var h = T("Novità", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 10, 0, 4); sp.Children.Add(h);
            sp.Children.Add(new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(c.Notes, "Muted") });
            ShowDialog("Aggiornare " + c.Port.Name + "?", c.Repo, sp, 740, ("Scarica e installa", "PrimaryButton", () => QueuePortUpdate(c, false)), ("Annulla", "GhostButton", null));
        }

        void QueuePortUpdate(PortUpdateCheck c, bool auto)
        {
            portUpdQueue.Enqueue(c);
            if (!portUpdRunning) NextPortUpdate(auto);
        }

        void NextPortUpdate(bool auto)
        {
            if (portUpdQueue.Count == 0) { portUpdRunning = false; return; }
            if (Run.Running || Runner.EngineAlreadyRunning())
            {
                if (auto) Note("info", "Aggiornamenti dei port in attesa", "Si installano dopo la partita: apri Gestione port e premi Aggiorna.", "ports");
                else Error("Gioco in esecuzione", "Chiudi il gioco prima di aggiornare i port: non è stato scaricato nulla.");
                portUpdQueue.Clear(); portUpdRunning = false; return;
            }
            portUpdRunning = true;
            var c = portUpdQueue.Dequeue();
            Action<string> skip = why => { Log.W("port update " + c.Port.Id + " stopped: " + why); NextPortUpdate(auto); };
            Toast("Download di " + c.Asset.Asset.Name + "…", "info");
            DownloadRelease(c.Repo, c.Release, c.Asset.Asset, c.Port.Id, (path, sha) => InstallPortRelease(c, path, sha, auto, false), skip);
        }

        void InstallPortRelease(PortUpdateCheck c, string path, string sha, bool auto, bool fallback)
        {
            var from = "GitHub " + c.Repo + " " + c.Release.Tag;
            var published = c.Asset.Asset.Sha256;
            if (pkgBusy || luBusy) { Note("info", c.Port.Name + ": aggiornamento scaricato", "Un'altra installazione era in corso: premi di nuovo Aggiorna in Gestione port quando è terminata.", "ports"); NextPortUpdate(auto); return; }
            pkgBusy = true;
            Bg(() =>
            {
                var (plan, a) = P.Ports.Read(path, sha, c.Port.Id, null, published, from);
                var prop = P.Ports.Propose(plan, plan.IsUpdate ? P.Ports.UpdateTarget(a.Manifest, c.Port.Id)?.Id : c.Port.Id, a);
                return (plan, a, prop);
            }, r =>
            {
                pkgBusy = false; PkgDone();
                var why = PortUpdates.NeedsReview(c.Port, r.prop, r.a, published);
                if (why != null)
                {
                    Log.W("port update " + c.Port.Id + " needs review: " + why);
                    if (auto) { Note("warn", c.Port.Name + ": aggiornamento da controllare", why + " Il file è scaricato: apri Gestione port e premi Aggiorna per vedere l'anteprima.", "ports"); NextPortUpdate(true); }
                    else { portUpdRunning = false; portUpdQueue.Clear(); ShowPortPlan(path, r.plan, c.Port.Id, null, r.a, c.Repo); }
                    return;
                }
                InstallPort(path, sha, r.prop, null, null, c.Repo, false,
                    port => { P.Ports.SetReleaseTag(port, c.Repo, c.Release.Tag); portUpd.Remove(port.Id); NextPortUpdate(auto); },
                    auto, ex => NextPortUpdate(auto));
            }, ex =>
            {
                pkgBusy = false; PkgDone();
                // an update package that does not fit the version in place: the full package of the same release, once
                if (!fallback && c.Asset.Update && ex is PackageException)
                {
                    var full = ReleaseAssets.Pick(c.Release, null, GpuOf(c.Port), out _);
                    if (full != null && !full.Update)
                    {
                        Log.W("port update " + c.Port.Id + ": update package refused (" + ex.Message + "), taking " + full.Asset.Name);
                        DropDownloaded(path);
                        var cf = new PortUpdateCheck { Port = c.Port, Repo = c.Repo, Release = c.Release, Asset = full, Between = c.Between };
                        DownloadRelease(c.Repo, c.Release, full.Asset, c.Port.Id, (p2, s2) => InstallPortRelease(cf, p2, s2, auto, true), w => NextPortUpdate(auto));
                        return;
                    }
                }
                Note("err", "Aggiornamento di " + c.Port.Name + " non installato", ex.Message + " La versione installata non è cambiata.", "ports");
                if (!auto) PackageError(ex);
                NextPortUpdate(auto);
            });
        }

        // An install or restore cut short by a crash or a power cut leaves its journal: at start it is undone, before any
        // update can begin. Only a file check when there is nothing to do.
        void RecoverInterruptedInstalls()
        {
            var layouts = P.Ports.State.Ports.Select(p => P.Ports.LayoutOf(p)).Concat(new[] { Updater.Layout })
                .GroupBy(l => l.Root, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Where(l => System.IO.File.Exists(PackageInstaller.JournalOf(l))).ToList();
            try { var s = Saves.Recover(true); if (s != null) Note(s.Contains("non è leggibile") ? "warn" : "ok", "Salvataggi", s, "saves"); }
            catch (Exception e) { Log.W("saves recovery: " + e.Message); }
            FindInterruptedFirstInstalls();
            if (layouts.Count == 0) return;
            pkgBusy = true;
            Bg(() => layouts.Select(l =>
            {
                try { using (InstallLock.Take(l.Root, 10000)) return PackageInstaller.Recover(l, Log.W); }
                catch (Exception e) { return "Un'installazione interrotta in " + l.Root + " non è stata ancora annullata (" + e.Message + "): il launcher riprova al prossimo avvio."; }
            }).Where(m => m != null).ToList(), msgs =>
            {
                pkgBusy = false; PkgDone();
                foreach (var m in msgs) Note(m.StartsWith("Un'installazione era") ? "ok" : "warn", "Installazione interrotta", m, "ports");
                foreach (var p in P.Ports.State.Ports) VerifySoon(p);
                Show(current);
            }, e => { pkgBusy = false; PkgDone(); Log.W("recovery: " + e.Message); });
        }

        void AssociateRepository(PortEntry p)
        {
            var box = new TextBox { Text = p.Release ?? PortRegistry.SuggestedRepo(p) ?? "", MinWidth = 380, Margin = new Thickness(0, 6, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(box, "repo-association");
            string channel = p.Channel, gpu = p.GpuVariant;
            var detected = Hw?.Main != null ? Hw.Main.Vendor : null;
            var sp = new StackPanel();
            sp.Children.Add(T("Il repository da cui leggere le release di " + p.Display + ". Vale anche se il port è stato installato da uno ZIP o da una cartella: lo scrivi una volta sola, da qui in poi gli aggiornamenti arrivano dalle sue release e in Gestione port compare il pulsante Aggiorna. Lo ZIP manuale resta sempre possibile.", "Muted"));
            sp.Children.Add(Row("Repository GitHub", "proprietario/nome o indirizzo github.com", box));
            sp.Children.Add(Row("Release", null, Combo(new[] { ("", "Solo stabili"), ("prerelease", "Anche prerelease") }, channel ?? "", v => channel = v == "" ? null : v, 260)));
            sp.Children.Add(Row("Pacchetti per scheda video", "Quando una release ne pubblica uno per NVIDIA, AMD o Intel.",
                Combo(new[] { ("", "Automatico" + (detected != null ? " (" + detected + ")" : "")), ("nvidia", "NVIDIA"), ("amd", "AMD"), ("intel", "Intel"), ("generic", "Solo il pacchetto per tutte le schede") }, gpu ?? "", v => gpu = v == "" ? null : v, 300)));
            var buttons = new List<(string, string, Action)>
            {
                ("Salva", "PrimaryButton", () =>
                {
                    var why = P.Ports.Associate(p, box.Text, channel, gpu);
                    if (why != null) { Error("Repository non valido", why); return; }
                    portUpd.Remove(p.Id);
                    if (p.Release != null) Toast("Aggiornamenti di " + p.Name + " da " + p.Release, "ok");
                    Show("ports");
                    // linked just now: look at once, so an update already out shows its Aggiorna button here
                    // instead of waiting for the next start of the launcher
                    if (p.Release != null) CheckPortUpdates(true);
                }),
            };
            if (p.Release != null) buttons.Add(("Scollega", "GhostButton", () => { P.Ports.Associate(p, null); portUpd.Remove(p.Id); Show("ports"); }));
            buttons.Add(("Annulla", "GhostButton", null));
            ShowDialog("Aggiornamenti di " + p.Name, null, sp, 680, buttons.ToArray());
        }

        // One row per installed port, then the repositories added as sources that no port comes from yet.
        Border PortReleasesCard()
        {
            var reg = P.Ports;
            var body = new StackPanel();
            foreach (var p in reg.State.Ports)
            {
                var pp = p;
                portUpd.TryGetValue(p.Id, out var c);
                string help; var acts = new List<UIElement>();
                if (p.Release == null)
                {
                    var sug = PortRegistry.SuggestedRepo(p);
                    help = sug != null
                        ? "Non collegato a GitHub: il pacchetto indica github.com/" + sug + ". Collegandolo, gli aggiornamenti arrivano dalle sue release e qui compare il pulsante Aggiorna, senza ZIP da inserire a mano."
                        : "Non collegato a GitHub: si aggiorna solo da ZIP inserito a mano. Collegandolo una volta al repository del port, gli aggiornamenti arrivano dalle sue release e qui compare il pulsante Aggiorna.";
                    if (sug != null)
                        acts.Add(Btn("Collega github.com/" + sug, () =>
                        {
                            var why = P.Ports.Associate(pp, sug, pp.Channel, pp.GpuVariant);
                            if (why != null) { Error("Repository non valido", why); return; }
                            portUpd.Remove(pp.Id);
                            Toast("Aggiornamenti di " + pp.Name + " da " + pp.Release, "ok");
                            Show("ports");
                            CheckPortUpdates(true);
                        }, true));
                    else
                        acts.Add(Btn("Collega GitHub…", () => AssociateRepository(pp), true));
                }
                else if (c == null) help = "github.com/" + p.Release + (p.Channel == "prerelease" ? " · anche prerelease" : "") + " · installata " + (p.ReleaseTag ?? p.Version) + " · da controllare";
                else if (c.Error != null) help = "github.com/" + p.Release + " · non letto: " + c.Error;
                else if (c.Available)
                {
                    help = "Disponibile " + c.Release.Title + (c.Release.Prerelease ? " (prerelease)" : "") + " · installata " + (p.ReleaseTag ?? p.Version) + "\n" + c.Asset.Asset.Name + " · " + c.Asset.Kind +
                        (c.Asset.Gpu != null ? " · " + ReleaseAssets.Maker(c.Asset.Gpu) : "") + " · " + Util.Size(c.Asset.Asset.Size) + (c.Asset.Asset.Sha256 != null ? " · SHA-256 pubblicato" : "");
                    var cc = c;
                    acts.Add(Btn("Aggiorna", () => ConfirmPortUpdate(cc), true));
                    acts.Add(Btn("Novità", () => ShowDialog(cc.Port.Name + ": novità", cc.Repo, new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = T(cc.Notes, "Body") }, 700, ("Chiudi", "GhostButton", null))));
                }
                else help = "github.com/" + p.Release + " · " + (c.Why ?? "aggiornato") + " · installata " + (p.ReleaseTag ?? p.Version);
                acts.Add(Btn("Repository…", () => AssociateRepository(pp)));
                body.Children.Add(Row(p.Display, help, Buttons(acts.ToArray())));
            }
            var sources = PortSources.Load(P.Root).Where(s => !reg.State.Ports.Any(p => string.Equals(p.Release, s, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var repo in sources)
            {
                var rr = repo;
                List<GhRelease> rels = null; releasesSeen?.TryGetValue(repo, out rels);
                var acts = new List<UIElement>();
                string help = "Fonte aggiunta, nessun port installato da qui";
                if (rels != null && rels.Count > 0)
                {
                    var asset = ReleaseAssets.Pick(rels[0], null, GpuOf(new PortEntry()), out var why);
                    help = "Ultima release: " + rels[0].Title + (asset != null ? "\n" + asset.Asset.Name + " · " + Util.Size(asset.Asset.Size) : "\n" + why);
                    if (asset != null) { var r0 = rels[0]; acts.Add(Btn("Installa", () => DownloadRelease(rr, r0, asset.Asset, null), true)); }
                    if (rels.Count > 1) acts.Add(Btn("Altre versioni", () => ChooseRelease(rr, rels, null)));
                }
                acts.Add(Btn("Rimuovi la fonte", () => { PortSources.Save(P.Root, PortSources.Load(P.Root).Where(x => !string.Equals(x, rr, StringComparison.OrdinalIgnoreCase))); releasesSeen?.Remove(rr); Show("ports"); }));
                body.Children.Add(Row(repo, help, Buttons(acts.ToArray())));
            }
            var avail = portUpd.Values.Where(x => x.Available && reg.Find(x.Port.Id) != null).ToList();
            var check = Btn(portUpdBusy ? "Controllo in corso…" : "Controlla aggiornamenti", () =>
            {
                CheckPortUpdates(false);
                if (sources.Count > 0 && !GhLimited(out _))
                    Bg(() => sources.ToDictionary(s => s, s =>
                    {
                        try { return GhLimited(out _) ? new List<GhRelease>() : PortSources.Releases(s, false, CancellationToken.None).GetAwaiter().GetResult(); }
                        catch (GimzzyLauncher.SelfUpdate.UpdateException ue) when (ue.Kind == GimzzyLauncher.SelfUpdate.UpdateProblem.Busy) { ghLimit = (ue.Until, ue.Message); return new List<GhRelease>(); }
                        catch { return new List<GhRelease>(); }
                    }, StringComparer.OrdinalIgnoreCase),
                        r => { releasesSeen = r; if (current == "ports") Show("ports"); }, e => { });
                Show("ports");
            }, true);
            check.IsEnabled = !portUpdBusy;
            var buttons = new List<UIElement> { check };
            if (avail.Count > 1) buttons.Add(Btn("Aggiorna tutti (" + avail.Count + ")", () => Ask("Aggiornare " + avail.Count + " port?", string.Join("\n", avail.Select(x => x.Port.Display + " → " + x.Release.Title)) + "\n\nUno alla volta, con copia dei salvataggi e ripristino automatico se qualcosa va storto.",
                ("Aggiorna tutti", true, () => { foreach (var x in avail) QueuePortUpdate(x, false); }), ("Annulla", false, null))));
            var settings = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            settings.Children.Add(Row("Controlla all'apertura del launcher", "Al massimo ogni 6 ore, solo i repository associati ai port.", Toggle(Cfg.Flag("ports_update_check", true), v => Cfg.SetFlag("ports_update_check", v))));
            settings.Children.Add(Row("Scarica e installa da solo", "Solo aggiornamenti con SHA-256 pubblicato da GitHub, dello stesso port e senza nulla da decidere; mai durante una partita. Gli altri restano da confermare.",
                Toggle(Cfg.Flag("ports_update_install", false), v => Cfg.SetFlag("ports_update_install", v))));
            return Card("Aggiornamenti dei port", (portUpdAt != null ? "Ultimo controllo alle " + portUpdAt.Value.ToString("HH:mm") + ". " : "") + "Dalle release GitHub dei repository associati. Lo ZIP manuale resta sempre possibile.",
                body, Buttons(buttons.ToArray()), settings);
        }
    }
}
