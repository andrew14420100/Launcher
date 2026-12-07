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
        void SetupSidebar()
        {
            sideCol = (ColumnDefinition)W.FindName("SideCol");
            var sp = (GridSplitter)W.FindName("SideSplitter");
            sp.DragCompleted += (s, e) => { Cfg["sidebar_width"] = ((int)sideCol.ActualWidth).ToString(CultureInfo.InvariantCulture); FitSidebar(); };
            sp.MouseDoubleClick += (s, e) => { Cfg["sidebar_width"] = ""; FitSidebar(); Toast("Larghezza automatica della barra laterale"); };
            W.SizeChanged += (s, e) => FitSidebar();
            FitSidebar();
        }
        double MeasureText(string text, double size, FontWeight weight, string family)
        {
            var ft = new FormattedText(text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(family), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1.0);
            return ft.WidthIncludingTrailingWhitespace;
        }
        // The width the sidebar asks for: its name on one line and every page name on one line, within limits.
        public double SidebarWanted()
        {
            double name = 20 + 48 + 12 + MeasureText(Custom.SidebarName, 19, FontWeights.Bold, "Segoe UI Variable Display, Segoe UI") + 18;
            double items = Pages.Max(p => MeasureText(p.label, 14, FontWeights.Normal, "Segoe UI Variable Text, Segoe UI")) + 12 * 2 + 14 + 34 + 12 + 6;
            return Math.Max(220, Math.Max(name, items));
        }
        void FitSidebar()
        {
            if (sideCol == null) return;
            double winW = W.ActualWidth > 0 ? W.ActualWidth : W.Width;
            double max = Math.Max(220, Math.Min(460, winW - 560 - 6));            // the main area keeps at least 560 px
            double want; var saved = Cfg["sidebar_width", ""];
            if (!double.TryParse(saved, NumberStyles.Float, CultureInfo.InvariantCulture, out want) || want < 150) want = Math.Min(SidebarWanted(), Math.Max(240, Math.Min(340, winW * 0.24))); // automatic: a long name wraps instead of taking the page; dragging can still widen it
            sideCol.MaxWidth = max;
            sideCol.Width = new GridLength(Math.Max(200, Math.Min(max, want)));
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
                    default: SetStatus(Game != null && Game.Ok ? "Pronto per giocare" : "Gioco non trovato: indica la cartella in File di gioco", Game != null && Game.Ok ? "ok" : "warn"); break;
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
        void UpdatePill()
        {
            var pill = (Border)W.FindName("RunPill"); var st = Run.State;
            if (st == RunState.Ready) { pill.Visibility = Visibility.Collapsed; return; }
            pill.Visibility = Visibility.Visible;
            var c = StateColor(st);
            ((Ellipse)W.FindName("RunPillDot")).Fill = c; var pulse = (Ellipse)W.FindName("RunPillPulse"); pulse.Fill = c;
            var text = Run.LabelNow(st);
            if (st == RunState.Compiling && Run.CompileProgress >= 0) text += " " + (Run.CompileProgress * 100).ToString("0") + "%";
            if (st == RunState.Running) text += " · " + Fmt(DateTime.Now - Run.Started);
            ((TextBlock)W.FindName("RunPillText")).Text = text;
            ((Button)W.FindName("RunPillStop")).Visibility = Run.Running && st != RunState.Stopping ? Visibility.Visible : Visibility.Collapsed;
            pill.ToolTip = Run.LabelNow(st) + (Run.StateDetail.Length > 0 ? ": " + Run.StateDetail : "") + "\nClic: sezione Gioca";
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
                stateText.Text = Run.LabelNow(st) + (st == RunState.Running && Run.NotResponding ? "" : "");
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
            var body = new StackPanel { Tag = "adv-body", Visibility = open ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var i in items) if (i != null) body.Children.Add(i);
            int count = 0; foreach (var i in items) if (i != null) count += Descendants(i).Count(d => d is FrameworkElement f && f.Tag is RowInfo);
            var head = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var chevRot = new RotateTransform(open ? 90 : 0);
            var chev = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Foreground = (Brush)W.FindResource("AccentBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = chevRot };
            head.Children.Add(chev);
            var ts = new StackPanel(); var h = T(title, "H2"); h.Margin = new Thickness(0); ts.Children.Add(h);
            if (!string.IsNullOrEmpty(sub)) { var m = T(sub, "Muted"); m.Margin = new Thickness(0, 3, 0, 0); ts.Children.Add(m); }
            Grid.SetColumn(ts, 1); head.Children.Add(ts);
            var badge = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 4), Background = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                Child = new TextBlock { Text = (count > 0 ? count + " impostazioni · " : "") + (open ? "Nascondi" : "Mostra"), FontSize = 12, Foreground = Muted } };
            Grid.SetColumn(badge, 2); head.Children.Add(badge);
            head.MouseLeftButtonUp += (s, e) =>
            {
                bool now = body.Visibility != Visibility.Visible;
                Cfg.SetFlag(key, now);
                ((TextBlock)badge.Child).Text = (count > 0 ? count + " impostazioni · " : "") + (now ? "Nascondi" : "Mostra");
                if (Cfg.Flag("animations", true)) chevRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(now ? 90 : 0, TimeSpan.FromMilliseconds(180)));
                else chevRot.Angle = now ? 90 : 0;
                body.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
                if (now && Cfg.Flag("animations", true)) body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
            };
            var card = Card(head, body);
            card.Tag = new CardInfo { Title = title, Sub = sub };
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
                if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { searchBox.Focus(); searchBox.SelectAll(); e.Handled = true; }
                if (e.Key == Key.Escape && dialog != null) { CloseDialog(); e.Handled = true; }
            };
            W.SizeChanged += (s, e) => { var wrap = (Border)W.FindName("SearchWrap"); double w = W.ActualWidth; wrap.Width = w < 1040 ? 170 : w < 1280 ? 230 : 300; hint.Text = w < 1040 ? "Cerca" : "Cerca nelle impostazioni"; };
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
        void SetTopTitle(string page)
        {
            topTitle.Text = Custom.LauncherTitle + (page != null ? "   ›   " + page : "");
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
        FrameworkElement Hero(HomeLayout L, double viewW, double viewH, bool home, bool preview = false)
        {
            double scale = Math.Max(0.8, Math.Min(1.7, viewW / 1500.0));
            double heroH = Math.Max(preview ? 300 : 360, viewH * Pick(L.HeroSize, "compatta", 0.46, "grande", 0.8, 0.62));
            if (!home) heroH = Math.Max(260, viewH * 0.36);
            var cover = Custom.ImagePath("cover");
            var hero = new Grid { MinHeight = heroH, Margin = new Thickness(0, 0, 0, 22) };
            hero.SizeChanged += (s, e) => hero.Clip = new RectangleGeometry(new Rect(0, 0, hero.ActualWidth, hero.ActualHeight), 26, 26);
            // picture
            if (cover != null)
            {
                var ax = L.CoverPos == "sinistra" ? AlignmentX.Left : L.CoverPos == "destra" ? AlignmentX.Right : AlignmentX.Center;
                var ay = L.CoverPos == "alto" ? AlignmentY.Top : L.CoverPos == "basso" ? AlignmentY.Bottom : AlignmentY.Center;
                if (L.CoverFit == "adatta")
                {
                    hero.Children.Add(new Border { Background = new ImageBrush(Pic(cover, 64)) { Stretch = Stretch.UniformToFill } });
                    hero.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x88, 8, 6, 15)) });
                    hero.Children.Add(new Border { Background = new ImageBrush(Pic(cover, 2560)) { Stretch = Stretch.Uniform, AlignmentX = ax, AlignmentY = ay } });
                }
                else hero.Children.Add(new Border { Background = new ImageBrush(Pic(cover, 2560)) { Stretch = Stretch.UniformToFill, AlignmentX = ax, AlignmentY = ay } });
                hero.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xF0, 8, 6, 15), 0), new GradientStop(Color.FromArgb(0xB8, 8, 6, 15), 0.38), new GradientStop(Color.FromArgb(0x10, 8, 6, 15), 0.78) }, 0) });
                hero.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 8, 6, 15), 0.45), new GradientStop(Color.FromArgb(0xCC, 8, 6, 15), 1) }, 90) });
            }
            else hero.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0x99, 0x11, 0x0C, 0x1C), Color.FromArgb(0x22, 0x11, 0x0C, 0x1C), 0) });
            hero.Children.Add(new Border { CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), BorderBrush = (Brush)W.FindResource("CardBorder"), IsHitTestVisible = false });

            // content: text and play on the left, the poster on the right
            var content = new Grid { Margin = new Thickness(44 * Math.Min(1.3, scale), 38, 40 * Math.Min(1.3, scale), 36) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            var poster = Custom.ImagePath("poster");
            double posterW = 0, posterH = 0;
            if (poster != null && L.PosterShow == "si" && viewW >= 760)
            {
                var ps = PixelSize(poster); double aspect = ps.IsEmpty || ps.Height == 0 ? 2.0 / 3 : ps.Width / ps.Height;
                posterW = Pick(L.PosterSize, "piccolo", 190, "grande", 330, 250) * scale; posterH = posterW / aspect;
                double maxH = heroH - 74; if (posterH > maxH) { posterH = maxH; posterW = posterH * aspect; }
                double wmax = viewW < 1100 ? 0.26 : 0.34; if (posterW > viewW * wmax) { posterW = viewW * wmax; posterH = posterW / aspect; }
            }
            double leftMax = Math.Max(320, viewW - posterW - 160);
            var name = Custom.Get("game_name"); if (string.IsNullOrWhiteSpace(name)) name = Game != null && Game.Ok ? (Game.Title ?? "Pronto a giocare") : "Benvenuto";
            var eyebrow = new TextBlock { Text = (Custom.LauncherName + "  ·  motore GIMZZY").ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = (Brush)W.FindResource("SunsetBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            left.Children.Add(eyebrow);
            var logo = Custom.ImagePath("logo");
            string mode = L.Heading == "auto" ? (logo != null ? "logo" : "nome") : L.Heading;
            if ((mode == "logo" || mode == "entrambi") && logo != null)
            {
                var ls = PixelSize(logo); double la = ls.IsEmpty || ls.Height == 0 ? 1 : ls.Width / ls.Height;
                double lh = Pick(L.LogoSize, "piccolo", 84, "grande", 200, 136) * scale, lw = lh * la;
                double lwMax = Math.Min(leftMax, viewW * 0.5); if (lw > lwMax) { lw = lwMax; lh = lw / la; }
                var img = new Image { Source = Pic(logo, (int)Math.Min(2048, lw * 2)), Width = lw, Height = lh, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                img.Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black, RenderingBias = RenderingBias.Performance };
                left.Children.Add(img);
            }
            if (mode == "nome" || mode == "entrambi" || logo == null)
            {
                double fs = Math.Max(34, Math.Min(86, viewW / 22.0)) * (mode == "entrambi" ? 0.62 : 1);
                left.Children.Add(new TextBlock { Text = name, FontFamily = (FontFamily)W.FindResource("Display"), FontSize = fs, FontWeight = FontWeights.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = leftMax, LineHeight = fs * 1.08, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(0, 0, 0, 10),
                    Effect = new DropShadowEffect { Color = Primary, BlurRadius = 34, ShadowDepth = 0, Opacity = 0.55, RenderingBias = RenderingBias.Performance } });
            }
            var subline = T(Game != null && Game.Ok ? (mode == "logo" ? name + "  ·  " : "") + "Contenuti trovati, motore GIMZZY " + Updater.Installed().version + " e modifiche attive." : "Indica la cartella del gioco: il launcher la riconosce da sola e ricorda il percorso.", "Body", 15);
            subline.Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xDA, 0xF2)); subline.MaxWidth = Math.Min(leftMax, 720); subline.HorizontalAlignment = HorizontalAlignment.Left; subline.Margin = new Thickness(0, 0, 0, 24);
            left.Children.Add(subline);
            if (preview)
            {
                var fake = new Border { Width = Math.Min(leftMax, 470 * Math.Min(1.25, scale)), Height = 100 * Math.Min(1.25, scale), CornerRadius = new CornerRadius(20), Background = (Brush)W.FindResource("SunsetBrush"), HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = "GIOCA", FontFamily = (FontFamily)W.FindResource("Display"), FontSize = 30 * Math.Min(1.25, scale), FontWeight = FontWeights.Black, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30, 0, 0, 0) } };
                left.Children.Add(fake);
            }
            else if (Game != null && Game.Ok) left.Children.Add(PlayControl(Math.Min(leftMax, 500 * Math.Min(1.25, scale)), 104 * Math.Min(1.2, scale)));
            else left.Children.Add(Buttons(Btn("Cartella del gioco…", () => { ChooseGameDir(); Show("home"); }, true, ""), Btn("File di gioco", () => Show("files"))));
            content.Children.Add(left);
            if (posterW > 0)
            {
                var pb = new Border { Width = posterW, Height = posterH, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
                    Background = new ImageBrush(Pic(poster, (int)Math.Min(2400, posterW * 2))) { Stretch = Stretch.UniformToFill }, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(28, 0, 0, 0),
                    Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 40, ShadowDepth = 10, Opacity = 0.6, RenderingBias = RenderingBias.Performance } };
                Grid.SetColumn(pb, 1); content.Children.Add(pb);
            }
            hero.Children.Add(content);
            if (home && !preview)
            {
                var edit = new Button { Style = (Style)W.FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0), Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), Foreground = Brushes.White, ToolTip = "Posizione, dimensione e adattamento delle immagini della Home" };
                var es = new StackPanel { Orientation = Orientation.Horizontal }; es.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), Margin = new Thickness(0, 1, 8, 0) }); es.Children.Add(new TextBlock { Text = "Disposizione" });
                edit.Content = es; edit.Click += (s, e) => HomeLayoutDialog();
                hero.Children.Add(edit);
            }
            return hero;
        }
        double ViewW => Math.Max(560, pageHost.ActualWidth > 0 ? pageHost.ActualWidth - 16 : W.Width - sideColWidth - 60);
        double ViewH => Math.Max(480, pageHost.ActualHeight > 0 ? pageHost.ActualHeight : W.Height - 110);
        double sideColWidth => sideCol != null ? sideCol.ActualWidth : 260;

        // Layout of the Home's pictures, with a live preview: nothing is saved until "Salva".
        void HomeLayoutDialog()
        {
            var work = HomeLayout.Load();
            var previewHost = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
            Action redraw = () =>
            {
                const double dw = 1500, dh = 860;
                var canvas = new Grid { Width = dw, Height = dh };
                var bg = Custom.ImagePath("home_bg");
                if (bg != null) { canvas.Children.Add(new Border { Background = new ImageBrush(Pic(bg, 1600)) { Stretch = Stretch.UniformToFill } }); canvas.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb((byte)(255 * Pick(work.BgDim, "leggera", 0.45, "forte", 0.85, 0.65)), 8, 6, 15)) }); }
                else canvas.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromRgb(0x24, 0x0D, 0x44), Color.FromRgb(0x08, 0x06, 0x0F), 90) });
                var h = Hero(work, dw - 60, dh, true, true); h.Margin = new Thickness(30, 30, 30, 0); h.VerticalAlignment = VerticalAlignment.Top;
                canvas.Children.Add(h);
                previewHost.Child = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
            };
            redraw();
            Func<string, string, IEnumerable<(string, string)>, string, Action<string>, FrameworkElement> opt = (label, help, items, cur, set) => Row(label, help, PlainCombo(items, cur, v => { set(v); redraw(); }, 210));
            var opts = new StackPanel();
            bool hasCover = Custom.ImagePath("cover") != null, hasPoster = Custom.ImagePath("poster") != null, hasLogo = Custom.ImagePath("logo") != null;
            opts.Children.Add(opt("Copertina: adattamento", hasCover ? "Riempi: occupa tutta l'intestazione con il ritaglio minimo. Adatta: l'immagine intera, senza tagli, su uno sfondo sfumato." : "Nessuna copertina impostata.", new[] { ("riempi", "Riempi"), ("adatta", "Adatta (immagine intera)") }, work.CoverFit, v => work.CoverFit = v));
            opts.Children.Add(opt("Copertina: punto focale", "La parte dell'immagine che resta sempre visibile.", new[] { ("centro", "Centro"), ("alto", "In alto"), ("basso", "In basso"), ("sinistra", "A sinistra"), ("destra", "A destra") }, work.CoverPos, v => work.CoverPos = v));
            opts.Children.Add(opt("Altezza dell'intestazione", null, new[] { ("compatta", "Compatta"), ("media", "Media"), ("grande", "Grande") }, work.HeroSize, v => work.HeroSize = v));
            opts.Children.Add(opt("Titolo", hasLogo ? "Il logo, il nome del gioco o entrambi." : "Nessun logo impostato: viene mostrato il nome.", new[] { ("auto", "Automatico"), ("logo", "Solo logo"), ("nome", "Solo nome"), ("entrambi", "Logo e nome") }, work.Heading, v => work.Heading = v));
            opts.Children.Add(opt("Dimensione del logo", null, new[] { ("piccolo", "Piccolo"), ("medio", "Medio"), ("grande", "Grande") }, work.LogoSize, v => work.LogoSize = v));
            opts.Children.Add(opt("Poster", hasPoster ? "Mostrato con le sue proporzioni, mai deformato." : "Nessun poster impostato.", new[] { ("si", "Mostra"), ("no", "Nascondi") }, work.PosterShow, v => work.PosterShow = v));
            opts.Children.Add(opt("Dimensione del poster", null, new[] { ("piccolo", "Piccolo"), ("medio", "Medio"), ("grande", "Grande") }, work.PosterSize, v => work.PosterSize = v));
            opts.Children.Add(opt("Oscuramento dello sfondo", "Quanto lo sfondo della Home viene scurito dietro al testo.", new[] { ("leggera", "Leggero"), ("media", "Medio"), ("forte", "Forte") }, work.BgDim, v => work.BgDim = v));
            var body = new Grid();
            bool wide = W.ActualWidth >= 1500;
            if (wide)
            {
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                previewHost.VerticalAlignment = VerticalAlignment.Top; previewHost.Margin = new Thickness(0, 0, 24, 0);
                body.Children.Add(previewHost);
                var sv = new ScrollViewer { Content = opts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = W.ActualHeight - 260 }; Grid.SetColumn(sv, 1); body.Children.Add(sv);
            }
            else
            {
                var sp = new StackPanel(); previewHost.Margin = new Thickness(0, 0, 0, 16); previewHost.MaxHeight = Math.Max(200, W.ActualHeight * 0.36); sp.Children.Add(previewHost); sp.Children.Add(opts);
                body.Children.Add(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = W.ActualHeight - 230 });
            }
            ShowDialog("Disposizione della Home", "Anteprima dal vivo con le tue immagini: nulla viene salvato finché non premi Salva.", body, Math.Min(1500, W.ActualWidth - 80),
                ("Salva", "PrimaryButton", () => { work.Save(); Toast("Disposizione della Home salvata"); if (current == "home" || current == "custom") Show(current); }),
                ("Valori predefiniti", "BaseButton", () => { HomeLayout.Reset(); Toast("Disposizione predefinita"); if (current == "home" || current == "custom") Show(current); }),
                ("Annulla", "GhostButton", null));
        }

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
