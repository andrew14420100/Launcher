using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GimzzyLauncher
{
    // Download: what is being downloaded or installed right now, and what is waiting to be. It gathers the launcher's own
    // update and the ports installed from a ZIP, which run in the background whichever page is open.
    public partial class Shell
    {
        UIElement DownloadPage()
        {
            // .activity: the work in progress, or a quiet empty line
            var list = new StackPanel();
            var empty = new Grid { Margin = new Thickness(6, 10, 0, 6) };
            empty.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); empty.ColumnDefinitions.Add(new ColumnDefinition());
            empty.Children.Add(new Border { Width = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0), Child = Icons.Draw(Icons.Stroke["download"], 22, Ink2, 1.8) });
            var et = new StackPanel();
            et.Children.Add(new TextBlock { Text = "Nessun download in corso", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            et.Children.Add(new TextBlock { Text = "Gli aggiornamenti del launcher e i port installati da un file ZIP compaiono qui mentre si scaricano e si installano.", FontSize = 12.5, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            Grid.SetColumn(et, 1); empty.Children.Add(et);

            var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition());
            head.Children.Add(new TextBlock { Text = "Attività", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ink });
            var hn = new TextBlock { Text = "Puoi continuare a usare il launcher mentre scarica e installa", FontSize = 12.5, Foreground = Ink2, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(hn, 1); head.Children.Add(hn);
            var act = new StackPanel(); act.Children.Add(head); act.Children.Add(list); act.Children.Add(empty);
            var actPane = new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 16), Child = act, Margin = new Thickness(0, 0, 0, 16) };

            var luRow = ActivityRow(out var luTitle, out var luText, out var luBar);
            var pkRow = ActivityRow(out var pkTitle, out var pkText, out var pkBar);
            list.Children.Add(luRow); list.Children.Add(pkRow);

            // .avail: what can be installed now, each with its button
            var avail = new StackPanel();
            Action fillAvail = () =>
            {
                avail.Children.Clear();
                bool lnew = luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting);
                if (lnew)
                    avail.Children.Add(Row(Custom.LauncherName + " " + luAvail.Version, "Aggiornamento del launcher · firmato e verificato con SHA-256" + (luAvail.Asset != null && luAvail.Asset.Size > 0 ? " · " + Util.Size(luAvail.Asset.Size) : ""),
                        Btn("Installa", () => LauncherInstall(false), true)));
                if (PendingUpdate != null)
                    avail.Children.Add(Row("Motore GIMZZY " + PendingUpdate.version, "Nuova build del motore: si installa dallo ZIP originale, con anteprima e verifica dei file",
                        Btn("Apri", () => Show("updates"), false)));
                if (avail.Children.Count == 0)
                    avail.Children.Add(Row("Nessun pacchetto in attesa", "Il launcher " + AppInfo.LauncherVersion + " è aggiornato. I nuovi port e le build del motore si installano dal loro file ZIP.", new Border()));
                avail.Children.Add(Row("Installa da un file ZIP", "Port GIMZZY, LARP, LarpCity o altro: lo ZIP originale, così come l'hai scaricato. Prima di installare mostra cosa contiene e il suo SHA-256.",
                    Btn("Scegli il file…", () => InstallFromFile(), false)));
            };
            fillAvail();
            var availCard = Card("Pacchetti disponibili", "Il launcher arriva firmato; di ogni ZIP vedi contenuto e SHA-256 prima di installarlo", avail);

            bool hadLauncherUpdate = luAvail != null; var lastPending = PendingUpdate;
            Action refresh = () =>
            {
                bool luOn = luState == Lu.Downloading || luState == Lu.Verifying || luState == Lu.Installing || luState == Lu.Waiting || luState == Lu.Restarting;
                luRow.Visibility = luOn ? Visibility.Visible : Visibility.Collapsed;
                if (luOn)
                {
                    luTitle.Text = Custom.LauncherName + (luAvail != null ? " " + luAvail.Version : "");
                    luText.Text = (luState == Lu.Downloading && dlPauseInGame && Run.Running ? "In pausa mentre giochi" : StatusText() + (DetailText() is string d && d.Length > 0 ? " · " + d : ""));
                    luBar.IsIndeterminate = luState != Lu.Downloading || luProgress == null;
                    if (luProgress != null) { luBar.Maximum = 100; luBar.Value = luProgress.Percent; }
                    luBar.Visibility = luState == Lu.Waiting ? Visibility.Collapsed : Visibility.Visible;
                }
                bool pkOn = pkgBusy && !string.IsNullOrEmpty(pkgNow);
                pkRow.Visibility = pkOn ? Visibility.Visible : Visibility.Collapsed;
                if (pkOn)
                {
                    pkTitle.Text = "Installazione del port";
                    pkText.Text = pkgNow;
                    pkBar.IsIndeterminate = pkgPct < 0; if (pkgPct >= 0) { pkBar.Maximum = 100; pkBar.Value = pkgPct; }
                }
                empty.Visibility = luOn || pkOn ? Visibility.Collapsed : Visibility.Visible;
                if ((luAvail != null) != hadLauncherUpdate || !ReferenceEquals(PendingUpdate, lastPending)) { hadLauncherUpdate = luAvail != null; lastPending = PendingUpdate; fillAvail(); }
            };
            refresh();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (s, e) => refresh();
            var opts = Card("Opzioni di download", null,
                Row("Velocità massima", "Utile se scarichi mentre qualcun altro usa la rete. Vale anche per un download già in corso.",
                    Combo(new[] { ("0", "Senza limite"), ("50", "50 MB/s"), ("20", "20 MB/s"), ("5", "5 MB/s") }, Cfg["download_limit_mb", "0"], v => { Cfg["download_limit_mb"] = v; ReadDownloadOptions(); })),
                Row("Metti in pausa mentre giochi", "Riprende da dove era rimasto quando chiudi il gioco.",
                    Toggle(Cfg.Flag("download_pause_in_game", true), v => { Cfg.SetFlag("download_pause_in_game", v); ReadDownloadOptions(); })));
            Wide(actPane);
            var page = PageOf("Download", "Pacchetti da scaricare e installare. Mentre scarica e installa puoi continuare a usare il launcher.", actPane, availCard, opts);
            if (page is FrameworkElement fe) { fe.Loaded += (s, e) => timer.Start(); fe.Unloaded += (s, e) => timer.Stop(); }
            return page;
        }

        // one line of work: icon, name, step and a thin bar
        Grid ActivityRow(out TextBlock title, out TextBlock text, out ProgressBar bar)
        {
            var g = new Grid { Margin = new Thickness(6, 8, 0, 8), Visibility = Visibility.Collapsed };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new Border { Width = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0), Child = Icons.Draw(Icons.Stroke["download"], 22, Ink, 1.8) });
            var sp = new StackPanel();
            title = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink };
            text = new TextBlock { FontSize = 12.5, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            bar = new ProgressBar { Height = 6, Margin = new Thickness(0, 9, 0, 0) };
            sp.Children.Add(title); sp.Children.Add(text); sp.Children.Add(bar);
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            return g;
        }
    }
}
