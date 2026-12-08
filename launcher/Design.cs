// GIMZZY Launcher (unofficial) - the 2.0 look: responsive layout, dynamic sidebar, the game's live state everywhere,
// settings search, the Home's cinematic header with its layout options.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GimzzyLauncher
{
    // Cards in one, two or three columns by the space there is (each card goes to the shortest column); "wide" ones span them all.
    public class Masonry : Panel
    {
        public double ColumnWidth { get; set; } = 560;
        public int MaxColumns { get; set; } = 2;
        public double Gap { get; set; } = 18;
        public static readonly DependencyProperty WideProperty = DependencyProperty.RegisterAttached("Wide", typeof(bool), typeof(Masonry), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
        public static void SetWide(UIElement e, bool v) { e.SetValue(WideProperty, v); }
        public static bool GetWide(UIElement e) { return (bool)e.GetValue(WideProperty); }
        int Cols(double w) { return Math.Max(1, Math.Min(MaxColumns, (int)((w + Gap) / (ColumnWidth + Gap)))); }
        List<Rect> Plan(double w, bool measure)
        {
            int n = Cols(w); double cw = (w - Gap * (n - 1)) / n;
            var h = new double[n]; var rects = new List<Rect>();
            foreach (UIElement c in InternalChildren)
            {
                if (c.Visibility == Visibility.Collapsed) { rects.Add(new Rect()); continue; }
                if (n > 1 && GetWide(c))
                {
                    if (measure) c.Measure(new Size(w, double.PositiveInfinity));
                    double top = h.Max(); rects.Add(new Rect(0, top, w, c.DesiredSize.Height));
                    for (int i = 0; i < n; i++) h[i] = top + c.DesiredSize.Height;
                }
                else
                {
                    if (measure) c.Measure(new Size(cw, double.PositiveInfinity));
                    int k = 0; for (int i = 1; i < n; i++) if (h[i] < h[k] - 0.5) k = i;
                    rects.Add(new Rect(k * (cw + Gap), h[k], cw, c.DesiredSize.Height));
                    h[k] += c.DesiredSize.Height;
                }
            }
            lastHeight = h.Length == 0 ? 0 : h.Max();
            return rects;
        }
        double lastHeight;
        protected override Size MeasureOverride(Size avail)
        {
            double w = double.IsInfinity(avail.Width) ? ColumnWidth : avail.Width;
            Plan(w, true);
            return new Size(w, lastHeight);
        }
        protected override Size ArrangeOverride(Size final)
        {
            var r = Plan(final.Width, false); int i = 0;
            foreach (UIElement c in InternalChildren) c.Arrange(r[i++]);
            return new Size(final.Width, lastHeight);
        }
    }

    public class RowInfo { public string Label, Help; }
    public class CardInfo { public string Title, Sub; }

    public partial class Shell
    {
        // .sh: padding 14 0 6, gap 12; .si 30x30, radius 10, linear-gradient(140deg, c3 80%, c1 80%), inset 0 1px 0 white .4,
        // 0 6px 14px -8px in the scene's first colour; icon 15 px, stroke 1.8; h2 15.5/22 bold, .sd 12.5/18 in ink3
        LinearGradientBrush sectionTile;
        FrameworkElement SectionHead(string title, string sub)
        {
            if (sectionTile == null)
            {
                sectionTile = new LinearGradientBrush { StartPoint = new Point(.18, .12), EndPoint = new Point(.82, .88) };
                sectionTile.GradientStops.Add(SceneStop(3, .8, 0)); sectionTile.GradientStops.Add(SceneStop(1, .8, 1));
            }
            var head = new Grid { Margin = new Thickness(0, 14, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var shadow = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 6, Direction = 270, Opacity = .45, Color = SceneColor(1) };
            var tile = new Grid { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
            tile.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = sectionTile, Effect = shadow });
            tile.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)) });
            var icon = Icons.Draw(SectionIcon(title), 15, Brushes.White, 1.8); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
            tile.Children.Add(icon);
            // the page is built before the scene changes to its colours: the shadow takes them once it is shown
            tile.Loaded += (s, e) => shadow.Color = SceneColor(1);
            head.Children.Add(tile);
            var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, FontSize = 15.5, LineHeight = 22, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Hex("#F8F4FF")), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(sub))
                text.Children.Add(new TextBlock { Text = sub, FontSize = 12.5, LineHeight = 18, Margin = new Thickness(0, 1, 0, 0), Foreground = new SolidColorBrush(Hex("#ABA0C4")), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(text, 1); head.Children.Add(text);
            return head;
        }

        // the section's icon, from the words of its title (the design draws one for every section)
        static readonly (string word, string icon)[] sectionIcons =
        {
            ("configurazione automatica", "qualita"), ("qualit", "qualita"), ("schermo", "schermo"), ("anteprima", "schermo"), ("upscal", "upscaling"),
            ("immagini e icone", "aspetto"), ("icone", "aspetto"), ("colori", "aspetto"), ("immagine", "immagine"), ("memoria", "memoria"),
            ("driver", "driver"), ("controller", "controller"), ("tastiera", "mouse"), ("mouse", "mouse"), ("controlli", "controller"), ("audio", "audio"),
            ("opzioni di avvio", "avv"), ("sessione", "avv"), ("port", "inst"), ("motore", "motoreupd"), ("launcher", "launcherupd"),
            ("dipendenze", "pacchetti"), ("componenti", "pacchetti"), ("sorgente", "pacchetti"), ("verifica", "stato"),
            ("monitoraggio", "comp"), ("compilazione", "comp"), ("shader", "comp"), ("pulizia", "pulizia"), ("posizione e spazio", "spazio"),
            ("salvataggi in uso", "inuso"), ("importa", "inuso"), ("salvataggi", "inuso"), ("backup", "ripristina"), ("ripristina", "repair"),
            ("contenut", "files"), ("cartell", "cartelle"), ("file", "files"), ("report", "check"), ("log", "check"), ("sistema", "now"),
            ("suggeriment", "info"), ("comportamento", "gen"), ("nomi", "info"), ("licenze", "info"), ("novit", "novita"),
            ("modifiche", "repair"), ("fix", "repair"), ("azioni", "booster"), ("home", "aspetto"), ("sicurezza", "sicurezza"),
        };
        static string SectionIcon(string title)
        {
            var t = (title ?? "").ToLowerInvariant();
            foreach (var (word, icon) in sectionIcons) if (t.Contains(word)) return Icons.Section[icon];
            return Icons.Section["gen"];
        }
    }

    // The Home's layout choices (Personalizzazione > Disposizione della Home), saved with the other personal choices.
    public class HomeLayout
    {
        public string CoverFit = "riempi", CoverPos = "centro", HeroSize = "media", Heading = "auto", LogoSize = "medio", PosterShow = "si", PosterSize = "medio", BgDim = "media";
        static readonly string[] Keys = { "cover_fit", "cover_pos", "hero_size", "heading", "logo_size", "poster_show", "poster_size", "bg_dim" };
        string[] Vals { get { return new[] { CoverFit, CoverPos, HeroSize, Heading, LogoSize, PosterShow, PosterSize, BgDim }; } }
        public static HomeLayout Load()
        {
            var d = new HomeLayout(); var v = d.Vals;
            for (int i = 0; i < Keys.Length; i++) { var x = Custom.Lay(Keys[i]); if (!string.IsNullOrEmpty(x)) v[i] = x; }
            return From(v);
        }
        static HomeLayout From(string[] v) { return new HomeLayout { CoverFit = v[0], CoverPos = v[1], HeroSize = v[2], Heading = v[3], LogoSize = v[4], PosterShow = v[5], PosterSize = v[6], BgDim = v[7] }; }
        public void Save() { var v = Vals; for (int i = 0; i < Keys.Length; i++) Custom.SetLay(Keys[i], v[i]); }
        public HomeLayout Clone() { return From(Vals); }
        public static void Reset() { foreach (var k in Keys) Custom.SetLay(k, ""); }
    }

    public partial class Shell
    {
        // =====================================================================================================
        // sidebar: wide enough for its longest label, resizable, the width remembered; text wraps, never cut
        // =====================================================================================================
        ColumnDefinition sideCol;
        double MeasureText(string text, double size, FontWeight weight, string family)
        {
            var ft = new FormattedText(text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(family), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1.0);
            return ft.WidthIncludingTrailingWhitespace;
        }

        // =====================================================================================================
        // the game's live state: play control, title bar pill, status bar
        // =====================================================================================================
        readonly List<Action> runViews = new List<Action>();
        Action runHandler; DispatcherTimer runTick; RunState lastShown = RunState.Ready;
        void SetupRunUi()
        {
            runHandler = () => W.Dispatcher.BeginInvoke(new Action(RefreshRun));
            Run.StateChanged += runHandler;
            runTick = new DispatcherTimer(DispatcherPriority.Background, W.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            runTick.Tick += (s, e) =>
            {
                var st = Run.State;
                if ((st == RunState.Stopped && DateTime.Now - Run.StateSince > TimeSpan.FromSeconds(10)) || (st == RunState.Error && DateTime.Now - Run.StateSince > TimeSpan.FromSeconds(30))) { Run.Acknowledge(); return; }
                if (st == RunState.Ready) { runTick.Stop(); return; }
                if (W.WindowState != WindowState.Minimized) RefreshRun();
            };
            var pill = (Border)W.FindName("RunPill");
            pill.MouseLeftButtonUp += (s, e) => { if (!(e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null)) Show("play"); };
            ((Button)W.FindName("RunPillStop")).Click += (s, e) => AskStop();
            RefreshRun();
        }
        void TeardownRunUi() { if (runHandler != null) Run.StateChanged -= runHandler; runTick?.Stop(); }
        static T FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && !(d is T)) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }
        void RegisterRunView(FrameworkElement owner, Action update)
        {
            runViews.Add(update); update();
            owner.Unloaded += (s, e) => runViews.Remove(update);
            owner.Loaded += (s, e) => { if (!runViews.Contains(update)) { runViews.Add(update); update(); } };
        }
        void RefreshRun()
        {
            var st = Run.State;
            if (st != RunState.Ready && !runTick.IsEnabled) runTick.Start();
            foreach (var u in runViews.ToList()) try { u(); } catch (Exception e) { Log.W("run view: " + e.Message); }
            UpdatePill();
            if (st != lastShown)
            {
                lastShown = st;
                var detail = Run.StateDetail;
                switch (st)
                {
                    case RunState.Starting: SetStatus("Avvio in corso: " + (Game?.Title ?? Game?.ExeName ?? "gioco") + " (" + LaunchSummary() + ")", "run"); break;
                    case RunState.Compiling: SetStatus("Compilazione shader in corso", "warn"); break;
                    case RunState.Running: SetStatus("In esecuzione: " + (Custom.IsSet("game_name") ? Custom.Get("game_name") : Game?.Title ?? Game?.ExeName ?? "gioco"), "run"); break;
                    case RunState.Stopping: SetStatus(Run.LabelNow(st) + (detail.Length > 0 ? ": " + detail : ""), "warn"); break;
                    case RunState.Stopped: SetStatus(detail.Length > 0 ? detail : "Gioco arrestato", "ok"); break;
                    case RunState.Error: SetStatus("Errore di esecuzione" + (detail.Length > 0 ? ": " + detail : ""), "err"); break;
                    default: SetStatus(Game != null && Game.Ok ? "Pronto per giocare" : "Gioco non trovato: indica la cartella in Motore e file", Game != null && Game.Ok ? "ok" : "warn"); break;
                }
            }
        }
        Brush StateColor(RunState s)
        {
            switch (s)
            {
                case RunState.Starting: return (Brush)W.FindResource("InfoBrush");
                case RunState.Compiling: case RunState.Stopping: return Warn;
                case RunState.Running: return Ok;
                case RunState.Error: return Err;
                case RunState.Stopped: return Muted;
                default: return Ok;
            }
        }
        string RunLine()
        {
            var st = Run.State;
            switch (st)
            {
                case RunState.Starting: return "Avvio in corso · la finestra del gioco si apre tra poco";
                case RunState.Compiling: return Run.CompileText() + (Run.CompileProgress >= 0 ? " (" + (Run.CompileProgress * 100).ToString("0") + "%)" : "") + " · da " + Fmt(DateTime.Now - Run.Started);
                case RunState.Running: return "In esecuzione da " + Fmt(DateTime.Now - Run.Started) + (Run.Fps > 0 ? " · " + Run.Fps.ToString("0") + " FPS" : "");
                case RunState.Stopping: return Run.StateDetail;
                case RunState.Stopped: return Run.StateDetail + " · premi per giocare di nuovo";
                case RunState.Error: return Run.StateDetail + " · premi per riprovare";
                default: return LaunchSummary();
            }
        }
        // .fxoff: while the game runs, the title bar says the launcher has put its effects to rest (hidden in a compact window)
        void UpdatePill()
        {
            var pill = (Border)W.FindName("RunPill"); var st = Run.State;
            bool show = st == RunState.Running && !compactRail;
            pill.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            var pulse = (Ellipse)W.FindName("RunPillPulse");
            ((TextBlock)W.FindName("RunPillText")).Text = "Effetti sospesi mentre giochi";
            ((Button)W.FindName("RunPillStop")).Visibility = Visibility.Collapsed;
            pill.ToolTip = null;
            var sc = (ScaleTransform)W.FindName("RunPillPulseScale");
            bool live = Run.Running && Cfg.Flag("animations", true);
            if (live && pulse.Tag as string != "on")
            {
                pulse.Tag = "on";
                var a = new DoubleAnimation(1, 2.2, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever };
                var o = new DoubleAnimation(0.6, 0, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, 24); Timeline.SetDesiredFrameRate(o, 24);
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a); pulse.BeginAnimation(UIElement.OpacityProperty, o);
            }
            else if (!live && pulse.Tag as string == "on")
            {
                pulse.Tag = null; sc.BeginAnimation(ScaleTransform.ScaleXProperty, null); sc.BeginAnimation(ScaleTransform.ScaleYProperty, null); pulse.BeginAnimation(UIElement.OpacityProperty, null); pulse.Opacity = 0;
            }
        }

        public void AskStop()
        {
            if (!Run.Running || Run.Stopping) return;
            Ask("Arrestare il gioco?", "Il gioco viene chiuso in modo sicuro, come dal pulsante di chiusura della sua finestra: salva i progressi, completa la scrittura della cache shader, poi il motore si chiude con tutti i suoi processi e libera la memoria.\n\nRichiede alcuni secondi; lo stato è mostrato qui e nella barra in alto.",
                ("Arresta il gioco", true, () => Run.RequestStop()), ("Annulla", false, null));
        }
        public void AskForce()
        {
            if (!Run.Running) return;
            AskStyled("Arresto forzato", "Usalo solo se il gioco è bloccato e non risponde alla chiusura sicura.\n\nI processi del gioco vengono terminati subito: i progressi non salvati, il salvataggio in corso e le pipeline shader non ancora scritte possono andare perse.\n\nVengono chiusi solo i processi avviati da questo launcher per il gioco: " + Run.TreeText() + ". Nessun altro programma o processo di Windows viene toccato.",
                ("Termina subito", "DangerButton", () => Run.ForceStop()), ("Annulla", "BaseButton", null));
        }

        // The big button: GIOCA, then ARRESTA GIOCO while the game runs, with its state underneath.
        static readonly Brush StopBrush = Frozen(new LinearGradientBrush(Color.FromRgb(0xA8, 0x1F, 0x3A), Color.FromRgb(0xE0, 0x3E, 0x5B), 0));
        static readonly Brush BusyBrush = Frozen(new LinearGradientBrush(Color.FromRgb(0x3B, 0x2E, 0x55), Color.FromRgb(0x55, 0x45, 0x78), 0));
        static readonly Brush DoneBrush = Frozen(new LinearGradientBrush(Color.FromRgb(0x17, 0x7E, 0x58), Color.FromRgb(0x2B, 0xB0, 0x7A), 0));
        static readonly Brush FailBrush = Frozen(new LinearGradientBrush(Color.FromRgb(0x8E, 0x1B, 0x32), Color.FromRgb(0xC2, 0x32, 0x4D), 0));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        FrameworkElement PlayControl(double width, double height)
        {
            var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Width = width };
            var btn = new Button { Style = (Style)W.FindResource("PlayButton"), MinHeight = height, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            double ic = Math.Round(height * 0.5);
            var iconBox = new Border { Width = ic, Height = ic, CornerRadius = new CornerRadius(ic / 2), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            var rot = new RotateTransform();
            var icon = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = Math.Round(ic * 0.42), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = rot };
            iconBox.Child = icon; g.Children.Add(iconBox);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var big = new TextBlock { FontFamily = (FontFamily)W.FindResource("Display"), FontSize = Math.Round(height * 0.29), FontWeight = FontWeights.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
            var sub = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            var bar = new ProgressBar { Height = 4, Maximum = 1, Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
            texts.Children.Add(big); texts.Children.Add(sub); texts.Children.Add(bar);
            Grid.SetColumn(texts, 1); g.Children.Add(texts);
            btn.Content = g;
            btn.Click += (s, e) =>
            {
                switch (Run.State)
                {
                    case RunState.Starting: case RunState.Compiling: case RunState.Running: AskStop(); break;
                    case RunState.Stopping: break;
                    default: Run.Acknowledge(); Launch(); break;
                }
            };
            root.Children.Add(btn);

            var line = new WrapPanel { Margin = new Thickness(2, 12, 0, 0) };
            var dot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var stateText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var chipSp = new StackPanel { Orientation = Orientation.Horizontal }; chipSp.Children.Add(dot); chipSp.Children.Add(stateText);
            var chip = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 14, 6), Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Child = chipSp, Margin = new Thickness(0, 0, 10, 6), VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(chip);
            var force = Btn("Arresto forzato…", AskForce, false, ""); force.Style = (Style)W.FindResource("DangerButton"); force.MinHeight = 32; force.Padding = new Thickness(12, 5, 12, 5); force.Margin = new Thickness(0, 0, 0, 6);
            force.ToolTip = "Solo per emergenze: termina subito i processi del gioco, con il rischio di perdere i progressi non salvati.";
            line.Children.Add(force);
            root.Children.Add(line);

            RunState shown = (RunState)(-1);
            Action update = () =>
            {
                var st = Run.State; bool active = Run.Running && st != RunState.Stopping;
                if (st != shown)
                {
                    shown = st;
                    btn.Background = st == RunState.Ready ? (Brush)W.FindResource("SunsetBrush") : st == RunState.Stopping ? BusyBrush : active ? StopBrush : st == RunState.Stopped ? DoneBrush : FailBrush;
                    big.Text = st == RunState.Ready ? "GIOCA" : active ? "ARRESTA GIOCO" : st == RunState.Stopping ? (Run.Forced ? "ARRESTO FORZATO" : "CHIUSURA IN CORSO") : st == RunState.Stopped ? "GIOCO ARRESTATO" : "ERRORE DI ESECUZIONE";
                    icon.Text = st == RunState.Ready ? "" : active ? "" : st == RunState.Stopping ? "" : st == RunState.Stopped ? "" : "";
                    btn.IsEnabled = st != RunState.Stopping;
                    btn.ToolTip = active ? "Chiusura sicura: il gioco salva e chiude il motore e i suoi processi" : st == RunState.Ready ? "Avvia il gioco" : null;
                    bool spin = (st == RunState.Stopping || st == RunState.Starting) && Cfg.Flag("animations", true);
                    if (st == RunState.Starting) icon.Text = "";
                    if (spin) { var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever }; Timeline.SetDesiredFrameRate(a, 30); rot.BeginAnimation(RotateTransform.AngleProperty, a); }
                    else rot.BeginAnimation(RotateTransform.AngleProperty, null);
                    if (Cfg.Flag("animations", true)) texts.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)));
                    dot.Fill = StateColor(st);
                }
                sub.Text = RunLine();
                bool noGame = st == RunState.Ready && (Game == null || !Game.Ok);
                stateText.Text = noGame ? "Cartella del gioco da indicare" : Run.LabelNow(st);
                dot.Fill = noGame ? new SolidColorBrush(Color.FromRgb(0xF5, 0xB7, 0x4F)) : StateColor(st);
                var p = Run.CompileProgress;
                bar.Visibility = st == RunState.Compiling || st == RunState.Stopping ? Visibility.Visible : Visibility.Collapsed;
                bar.IsIndeterminate = st == RunState.Stopping || (st == RunState.Compiling && p < 0);
                if (p >= 0) bar.Value = p;
                force.Visibility = Run.Running ? Visibility.Visible : Visibility.Collapsed;
                if (Run.NotResponding) { force.Content = "Il gioco non risponde: arresto forzato…"; }
            };
            RegisterRunView(root, update);
            return root;
        }

        // =====================================================================================================
        // building blocks of the new look
        // =====================================================================================================
        // A section that starts closed: advanced settings stay out of the way until asked for.
        public static bool OpenAllAdvanced; // --render ... --open: every advanced section drawn open
        Border Advanced(string title, string sub, params UIElement[] items)
        {
            var key = "adv_" + Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]", "");
            bool open = OpenAllAdvanced || Cfg.Flag(key, false);
            var body = new StackPanel { Tag = "adv-body", Visibility = open ? Visibility.Visible : Visibility.Collapsed };
            foreach (var i in items) if (i != null) body.Children.Add(i);
            int count = 0; foreach (var i in items) if (i != null) count += Descendants(i).Count(d => d is FrameworkElement f && f.Tag is RowInfo);
            // .advh: padding 14 0 12, gap 12: a quiet tile (white .08), the title with its AVANZATE tag, the description, a turning chevron
            var head = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 14, 0, 12) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center,
                Child = Icons.Draw(Icons.Section["dlopt"], 15, Brushes.White, 1.8) };
            head.Children.Add(tile);
            var ts = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var line = new WrapPanel();
            line.Children.Add(new TextBlock { Text = title, FontSize = 15.5, LineHeight = 22, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Hex("#F8F4FF")), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 255, 255, 255)), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new Spaced { Size = 10.5, Spacing = .1 }.Add("AVANZATE", FontWeights.Bold, new SolidColorBrush(Hex("#ABA0C4"))) });
            ts.Children.Add(line);
            if (!string.IsNullOrEmpty(sub)) ts.Children.Add(new TextBlock { Text = sub, FontSize = 12.5, LineHeight = 18, Foreground = new SolidColorBrush(Hex("#ABA0C4")), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(ts, 1); head.Children.Add(ts);
            var chevRot = new RotateTransform(open ? 90 : 0);
            var chev = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x12, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(.5, .5), RenderTransform = chevRot, Child = Icons.Draw(Icons.Stroke["expand"], 14, Brushes.White, 2) };
            Grid.SetColumn(chev, 2); head.Children.Add(chev);
            head.MouseLeftButtonUp += (s, e) =>
            {
                bool now = body.Visibility != Visibility.Visible;
                Cfg.SetFlag(key, now);
                // --t-g with --spring: the chevron turns with a small overshoot
                if (!Motion.Still) chevRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(now ? 90 : 0, Motion.Ms(300)) { EasingFunction = new BackEase { Amplitude = .3, EasingMode = EasingMode.EaseOut } });
                else { chevRot.BeginAnimation(RotateTransform.AngleProperty, null); chevRot.Angle = now ? 90 : 0; }
                body.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
                if (now && !Motion.Still) body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Motion.Ms(240)));
            };
            var card = Card(head, body);
            card.Tag = new CardInfo { Title = title, Sub = sub };
            card.Padding = new Thickness(22, 0, 22, 12);
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
            return card;
        }
        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            var stack = new Stack<DependencyObject>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop(); yield return d;
                foreach (var c in LogicalTreeHelper.GetChildren(d)) if (c is DependencyObject cd) stack.Push(cd);
            }
        }
        // A little spinner with its text, for anything that loads.
        FrameworkElement Loading(string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            var arc = new System.Windows.Shapes.Path { Width = 18, Height = 18, Stroke = (Brush)W.FindResource("AccentBrush"), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.None,
                Data = Geometry.Parse("M 9,1.5 A 7.5,7.5 0 1 1 1.5,9"), RenderTransformOrigin = new Point(0.5, 0.5), VerticalAlignment = VerticalAlignment.Center };
            var rt = new RotateTransform(); arc.RenderTransform = rt;
            var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever }; Timeline.SetDesiredFrameRate(a, 30);
            rt.BeginAnimation(RotateTransform.AngleProperty, a);
            sp.Children.Add(arc);
            var t = T(text, "Muted"); t.Margin = new Thickness(10, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(t);
            return sp;
        }
        // A combo for dialogs: no "salvato" message, the change is only shown.
        ComboBox PlainCombo(IEnumerable<(string val, string text)> items, string cur, Action<string> changed, double width = 240)
        {
            var c = new ComboBox { Width = width };
            foreach (var i in items) { var ci = new ComboBoxItem { Content = i.text, Tag = i.val }; c.Items.Add(ci); if (i.val == cur) c.SelectedItem = ci; }
            if (c.SelectedItem == null && c.Items.Count > 0) c.SelectedIndex = 0;
            c.SelectionChanged += (s, e) => { var v = (c.SelectedItem as ComboBoxItem)?.Tag as string; if (v != null) changed(v); };
            return c;
        }

        // =====================================================================================================
        // settings search
        // =====================================================================================================
        TextBox searchBox; DispatcherTimer searchTimer; string searchBack; bool indexing;
        List<(string page, string label, string help, bool card)> searchIndex; DateTime searchIndexAt;
        static readonly string[] SearchPages = { "play", "graphics", "input", "files", "saves", "fixes", "custom", "cache", "updates", "diag", "general", "about" };
        void SetupSearch()
        {
            searchBox = (TextBox)W.FindName("SearchBox"); var hint = (TextBlock)W.FindName("SearchHint");
            searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); RunSearch(); };
            searchBox.TextChanged += (s, e) => { hint.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; searchTimer.Stop(); searchTimer.Start(); };
            searchBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { searchBox.Text = ""; if (current == "search") Show(searchBack ?? "home"); Keyboard.ClearFocus(); e.Handled = true; }
                if (e.Key == Key.Enter) { searchTimer.Stop(); RunSearch(); e.Handled = true; }
            };
            W.PreviewKeyDown += (s, e) =>
            {
                if ((e.Key == Key.F || e.Key == Key.K) && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { searchBox.Focus(); searchBox.SelectAll(); e.Handled = true; }
                if (e.Key == Key.Escape && dialog != null) { CloseDialog(); e.Handled = true; }
            };
        }
        static string Fold(string s)
        {
            var n = (s ?? "").Normalize(NormalizationForm.FormD); var sb = new StringBuilder();
            foreach (var c in n) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
        void BuildSearchIndex()
        {
            var list = new List<(string, string, string, bool)>();
            indexing = true;
            try
            {
                foreach (var key in SearchPages)
                {
                    UIElement page; try { page = Build(key); } catch (Exception e) { Log.W("search index " + key + ": " + e.Message); continue; }
                    foreach (var d in Descendants(page))
                    {
                        if (d is FrameworkElement f && f.Tag is RowInfo r && !string.IsNullOrWhiteSpace(r.Label)) list.Add((key, r.Label, r.Help ?? "", false));
                        else if (d is FrameworkElement f2 && f2.Tag is CardInfo c) list.Add((key, c.Title, c.Sub ?? "", true));
                    }
                }
            }
            finally { indexing = false; }
            searchIndex = list.GroupBy(x => x.Item1 + "|" + x.Item2).Select(x => x.First()).ToList(); searchIndexAt = DateTime.Now; Log.W("search index: " + searchIndex.Count + " entries; " + string.Join(", ", searchIndex.GroupBy(x => x.Item1).Select(g => g.Key + "=" + g.Count())));
        }
        void RunSearch()
        {
            var q = searchBox.Text.Trim();
            if (q.Length < 2) { if (current == "search" && q.Length == 0) Show(searchBack ?? "home"); return; }
            if (searchIndex == null || DateTime.Now - searchIndexAt > TimeSpan.FromMinutes(2)) BuildSearchIndex();
            var words = Fold(q).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var pageName = Pages.ToDictionary(p => p.key, p => p.label);
            var hits = searchIndex.Select(x =>
            {
                var l = Fold(x.label); var h = Fold(x.help); var pg = Fold(pageName[x.page]);
                int score = 0;
                foreach (var w in words) { if (l.Contains(w)) score += l.StartsWith(w) ? 6 : 4; else if (h.Contains(w)) score += 2; else if (pg.Contains(w)) score += 1; else return (x, -1); }
                if (x.card) score -= 1;
                return (x, score);
            }).Where(t => t.Item2 > 0).OrderByDescending(t => t.Item2).Take(40).Select(t => t.x).ToList();
            if (current != "search") searchBack = current;
            current = "search";
            foreach (var nb in navButtons.Values) nb.IsChecked = false;
            var list = new StackPanel();
            if (hits.Count == 0) list.Children.Add(Card(T("Nessuna impostazione corrisponde a «" + q + "».", "Body"), T("Prova con un'altra parola: ad esempio risoluzione, DLSS, mouse, cache, icona, salvataggi.", "Muted")));
            foreach (var grp in hits.GroupBy(h => h.page))
            {
                var items = new StackPanel();
                foreach (var h in grp)
                {
                    var hh = h;
                    var g = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(-10, 0, -10, 2) };
                    var bg = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
                    g.Children.Add(bg);
                    var sp = new StackPanel { Margin = new Thickness(10, 8, 10, 9) };
                    var l = T(h.label, "Body"); l.FontWeight = FontWeights.SemiBold; sp.Children.Add(l);
                    if (h.help.Length > 0) sp.Children.Add(T(h.help, "Muted"));
                    g.Children.Add(sp);
                    g.MouseEnter += (s, e) => bg.Background = new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255));
                    g.MouseLeave += (s, e) => bg.Background = Brushes.Transparent;
                    g.MouseLeftButtonUp += (s, e) => GoTo(hh.page, hh.label);
                    items.Children.Add(g);
                }
                list.Children.Add(Card(pageName[grp.Key], null, items));
            }
            var page = PageOf("Risultati per «" + q + "»", hits.Count + (hits.Count == 1 ? " impostazione trovata" : " impostazioni trovate") + ". Clic su una voce per aprirla; Esc per tornare.", list);
            pageHost.Children.Clear(); pageHost.Children.Add(page);
            SetTopTitle("Ricerca");
        }
        // Opens a page at a setting: closed sections open, the setting is brought into view and lit for a moment.
        void GoTo(string page, string label)
        {
            searchBox.Text = ""; Keyboard.ClearFocus();
            Show(page);
            W.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var root = pageHost.Children.Count > 0 ? pageHost.Children[0] : null; if (root == null) return;
                var target = Descendants(root).OfType<FrameworkElement>().FirstOrDefault(f => (f.Tag is RowInfo r && r.Label == label) || (f.Tag is CardInfo c && c.Title == label));
                if (target == null) return;
                DependencyObject p = target;
                while (p != null) { if (p is FrameworkElement fe && (fe.Tag as string) == "adv-body" && fe.Visibility != Visibility.Visible) fe.Visibility = Visibility.Visible; p = LogicalTreeHelper.GetParent(p); }
                W.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    target.BringIntoView(new Rect(0, -60, target.ActualWidth, target.ActualHeight + 120));
                    var flash = new SolidColorBrush(Color.FromArgb(0x55, Primary.R, Primary.G, Primary.B));
                    if (target is Panel pn) { var old = pn.Background; pn.Background = flash; flash.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(0, Primary.R, Primary.G, Primary.B), TimeSpan.FromSeconds(1.8)) { BeginTime = TimeSpan.FromSeconds(0.4) }); }
                    else if (target is Border bd) { var old = bd.BorderBrush; bd.BorderBrush = (Brush)W.FindResource("AccentBrush"); var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) }; t.Tick += (s, e) => { t.Stop(); bd.BorderBrush = old; }; t.Start(); }
                }));
            }));
        }

        // =====================================================================================================
        // Home: a cinematic header from the user's pictures, each kept in its proportions
        // =====================================================================================================
        static double Pick(string v, string a, double x, string b, double y, double z) { return v == a ? x : v == b ? y : z; }
        // Pixel size of a picture without decoding it (for its proportions).
        static readonly Dictionary<string, Size> sizeCache = new Dictionary<string, Size>();
        static Size PixelSize(string path)
        {
            if (path == null) return Size.Empty;
            Size s; if (sizeCache.TryGetValue(path, out s)) return s;
            try { using (var f = File.OpenRead(path)) { var d = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None); s = new Size(d.Frames[0].PixelWidth, d.Frames[0].PixelHeight); } }
            catch { s = Size.Empty; }
            sizeCache[path] = s; return s;
        }
        static readonly Dictionary<string, BitmapImage> picCache = new Dictionary<string, BitmapImage>();
        static BitmapImage Pic(string path, int width)
        {
            if (path == null) return null;
            var k = path + "|" + width; BitmapImage b;
            if (picCache.TryGetValue(k, out b)) return b;
            b = Custom.Load(path, width); if (picCache.Count > 24) picCache.Clear(); picCache[k] = b; return b;
        }
        double ViewW => Math.Max(560, pageHost.ActualWidth > 0 ? pageHost.ActualWidth - 16 : W.Width - sideColWidth - 60);
        double ViewH => Math.Max(480, pageHost.ActualHeight > 0 ? pageHost.ActualHeight : W.Height - 110);
        double sideColWidth => railWidth + 14 + gap;

        // =====================================================================================================
        // dialogs
        // =====================================================================================================
        // A tooltip opened before a dialog stays on top of it while the pointer does not move: closed here.
        static void CloseToolTips()
        {
            foreach (var src in PresentationSource.CurrentSources.OfType<PresentationSource>().ToList())
            {
                var root = src.RootVisual; if (root == null) continue;
                var stack = new Stack<DependencyObject>(); stack.Push(root);
                while (stack.Count > 0)
                {
                    var o = stack.Pop();
                    if (o is ToolTip tt) { tt.IsOpen = false; continue; }
                    int n = o is Visual ? VisualTreeHelper.GetChildrenCount(o) : 0;
                    for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(o, i));
                }
            }
        }
        public void AskStyled(string title, string text, params (string label, string style, Action act)[] buttons)
        {
            var body = T(text, "Body"); body.LineHeight = 21;
            ShowDialog(title, null, new ScrollViewer { Content = body, MaxHeight = Math.Max(160, W.ActualHeight - 300), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 640, buttons);
        }
        void ShowDialog(string title, string sub, UIElement body, double maxWidth, params (string label, string style, Action act)[] buttons)
        {
            CloseDialog();
            CloseToolTips();
            var overlay = new Border { Background = new SolidColorBrush(Color.FromArgb(0x9A, 4, 2, 10)) };
            var card = new Border { Style = (Style)W.FindResource("Card"), MaxWidth = maxWidth, MinWidth = Math.Min(440, maxWidth), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(30, 26, 30, 24), Margin = new Thickness(28),
                Background = new LinearGradientBrush(Color.FromRgb(0x1C, 0x13, 0x2E), Color.FromRgb(0x12, 0x0D, 0x1E), 90), Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 12, Opacity = 0.6, Color = Colors.Black, RenderingBias = RenderingBias.Performance } };
            var sp = new StackPanel();
            var accent = new Border { Height = 3, Width = 46, CornerRadius = new CornerRadius(2), Background = (Brush)W.FindResource("SunsetBrush"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(accent);
            sp.Children.Add(T(title, "H2", 22));
            if (!string.IsNullOrEmpty(sub)) { var s = T(sub, "Muted"); s.Margin = new Thickness(0, -4, 0, 14); sp.Children.Add(s); }
            if (body is FrameworkElement bf) bf.Margin = new Thickness(0, 0, 0, 20);
            sp.Children.Add(body);
            var bp = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            Button first = null;
            foreach (var b in buttons)
            {
                var bb = b; var btn = Btn(bb.label, () => { CloseDialog(); bb.act?.Invoke(); });
                btn.Style = (Style)W.FindResource(bb.style); btn.Margin = new Thickness(10, 0, 0, 6); bp.Children.Add(btn);
                if (first == null) first = btn;
            }
            sp.Children.Add(bp); card.Child = sp; overlay.Child = card;
            rootGrid.Children.Add(overlay); dialog = overlay;
            var layout = (UIElement)W.FindName("Layout");
            if (Cfg.Flag("animations", true)) layout.Effect = new BlurEffect { Radius = 6, RenderingBias = RenderingBias.Performance };
            overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
            var st = new ScaleTransform(0.95, 0.95); var tt = new TranslateTransform(0, 10); var tg = new TransformGroup(); tg.Children.Add(st); tg.Children.Add(tt);
            card.RenderTransformOrigin = new Point(0.5, 0.5); card.RenderTransform = tg;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            first?.Focus();
        }
    }
}
