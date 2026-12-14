using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using GimzzyFix;
using Path = System.Windows.Shapes.Path;

namespace GimzzyLauncher
{
    // The Home of the approved 4D design: the hero (mark, headline, GIOCA and launch options, facts about the next start)
    // at the bottom left, Stato and two tiles at the bottom right. Below 1440 x 820 the hero fills the view and the
    // rest follows it when scrolling, with a Stato chip among the facts.
    public partial class Shell
    {
        static readonly Brush LineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x17, 255, 255, 255)));

        UIElement HomePage()
        {
            var root = new Grid();
            var status = new HomeStatus();
            bool heroShort = W.ActualHeight > 0 && W.ActualHeight <= 819;
            var hero = HomeHero(status, heroShort, out var fitHero);
            var stato = StatusCard(status);
            var tiles = HomeTiles();
            string shape = null;
            Action place = () =>
            {
                double ww = WinW, wh = WinH; if (root.ActualWidth <= 0) return;
                bool b = ww >= 1440 && wh >= 820;
                if ((wh <= 819) != heroShort)
                {
                    if (hero.Parent is Panel hp) hp.Children.Remove(hero);
                    heroShort = wh <= 819; hero = HomeHero(status, heroShort, out fitHero); shape = null;
                }
                fitHero(ww, wh);
                // rebuilt only when a breakpoint is crossed or, below 1440 x 820, when the view changes height
                var now = b ? "w" + (ww >= 2300 ? 2 : ww >= 1700 ? 1 : 0) : "n" + (ww > 1100 ? 1 : 0) + ":" + Math.Round(root.ActualHeight);
                if (now == shape) return;
                shape = now;
                foreach (var e in new FrameworkElement[] { hero, stato, tiles }) if (e.Parent is Panel p) p.Children.Remove(e);
                root.Children.Clear(); root.ColumnDefinitions.Clear();
                status.ChipVisible = !b;
                if (b)
                {
                    // .home: minmax(0,1fr) 360px (400 from 1700 px, 440 from 2300 px); .side2: Stato over the tiles, 14 apart
                    double side = ww >= 2300 ? 440 : ww >= 1700 ? 400 : 360;
                    root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(side) });
                    hero.MaxWidth = 620; hero.HorizontalAlignment = HorizontalAlignment.Left; hero.Margin = new Thickness(0, 0, 24, 8); hero.VerticalAlignment = VerticalAlignment.Bottom;
                    root.Children.Add(hero);
                    var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
                    stato.Margin = new Thickness(0, 0, 0, 14); tiles.Margin = new Thickness(0);
                    col.Children.Add(stato); col.Children.Add(tiles);
                    Grid.SetColumn(col, 1); root.Children.Add(col);
                }
                else
                {
                    // .hero: min-height 100% with 58 below its content, so Stato starts just past the fold; then Stato and the tiles side by side (one column up to 1100 px)
                    var stack = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
                    hero.MaxWidth = double.PositiveInfinity; hero.HorizontalAlignment = HorizontalAlignment.Stretch; hero.Margin = new Thickness(0, 0, 0, 58); hero.VerticalAlignment = VerticalAlignment.Bottom;
                    stack.Children.Add(new Grid { MinHeight = root.ActualHeight, Children = { hero } });
                    var below = new Grid { Margin = new Thickness(0, 6, 0, 64) };
                    stato.Margin = new Thickness(0); tiles.Margin = new Thickness(0);
                    if (ww > 1100)
                    {
                        below.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        below.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                        below.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        stato.VerticalAlignment = VerticalAlignment.Top; below.Children.Add(stato);
                        Grid.SetColumn(tiles, 2); below.Children.Add(tiles);
                    }
                    else
                    {
                        var sp = new StackPanel(); stato.Margin = new Thickness(0, 0, 0, 14); sp.Children.Add(stato); sp.Children.Add(tiles); below.Children.Add(sp);
                    }
                    stack.Children.Add(below);
                    var sv = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
                    WheelToPage(sv);   // same routing as the pages: inner viewers and combos do not trap the wheel
                    status.ScrollTo = () => ScrollToCard(sv, stato);
                    root.Children.Add(sv);
                }
            };
            root.SizeChanged += (s, e) => place();
            return root;
        }

        // what Stato found, shared by the card and the chip that leads to it when the window is narrow
        sealed class HomeStatus
        {
            public Action ScrollTo;
            public Action<string, bool> Changed;   // summary, all fine
            public string Summary = "Controllo…"; public bool Fine = true;
            bool chip; public Action<bool> ChipShown;
            public bool ChipVisible { get => chip; set { chip = value; ChipShown?.Invoke(value); } }
        }

        FrameworkElement HomeHero(HomeStatus status, bool shortWin, out Action<double, double> fit)
        {
            double vh = WinH > 0 ? WinH : 900, vw = WinW > 0 ? WinW : 1440;
            Image logoImg = null;
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };

            // .mark: the game's logo (clamp(170px, 14vw, 260px); short windows clamp(120px, 22vh, 200px)), then LAUNCHER and its line
            var mark = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var logoPath = Custom.ImagePath("logo");
            if (logoPath != null)
            {
                double lw = shortWin ? Math.Max(120, Math.Min(200, vh * .22)) : Math.Max(170, Math.Min(260, vw * .14));
                var img = logoImg = new Image { Source = Pic(logoPath, 640), Stretch = Stretch.Uniform, Width = lw, HorizontalAlignment = HorizontalAlignment.Left,
                    Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = .6, Color = Colors.Black } };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                mark.Children.Add(img);
            }
            else
            {
                var name = Custom.IsSet("game_name") ? Custom.Get("game_name") : Game.Ok ? (Game.Title ?? Custom.LauncherName) : Custom.LauncherName;
                mark.Children.Add(new TextBlock { Text = name, FontFamily = (FontFamily)W.FindResource("Display"), FontSize = shortWin ? 26 : 30, FontWeight = FontWeights.Bold, Foreground = Ink, TextWrapping = TextWrapping.Wrap });
            }
            // .wordmark: 14.4 px, 600, letter-spacing .62em, then a 64 x 2 line from c1 to c2 that glows
            var wm = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 10, 0, 0) };
            wm.Children.Add(new Spaced { Size = 14.4, Spacing = .62, VerticalAlignment = VerticalAlignment.Center }.Add("LAUNCHER", FontWeights.SemiBold, Brushes.White));
            var lineBrush = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
            lineBrush.GradientStops.Add(SceneStop(1, 1, 0)); lineBrush.GradientStops.Add(SceneStop(2, 1, 1));
            var glow = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 1, Color = SceneColor(1) };
            var wline = new Border { Width = 64, Height = 2, CornerRadius = new CornerRadius(1), Background = lineBrush, Effect = glow, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            wline.Loaded += (s, e) => glow.Color = SceneColor(1);
            wm.Children.Add(wline);
            mark.Children.Add(wm);
            sp.Children.Add(mark);

            // .headline: clamp(30px, 2.6vw, 46px) (short: clamp(26px, 5vh, 40px)), 700, -.01em, 1.08; .s 14.5/22 (16/24 from 2300 px), #E9E2F5
            var headline = new TextBlock { FontFamily = (FontFamily)W.FindResource("Display"), FontWeight = FontWeights.Bold, Foreground = Ink, TextWrapping = TextWrapping.Wrap,
                FontSize = shortWin ? Math.Max(26, Math.Min(40, vh * .05)) : Math.Max(30, Math.Min(46, vw * .026)) };
            headline.LineHeight = headline.FontSize * 1.08; headline.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            bool big = vw >= 2300;
            var line = new TextBlock { FontSize = big ? 16 : 14.5, LineHeight = big ? 24 : 22, Foreground = Frozen("#E9E2F5"), TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            var hl = new StackPanel { Margin = new Thickness(0, shortWin ? 16 : 22, 0, 0) };
            // the sizes that follow the window without building the hero again: clamp() of the design, in vw and vh
            fit = (w, h) =>
            {
                if (logoImg != null) logoImg.Width = shortWin ? Math.Max(120, Math.Min(200, h * .22)) : Math.Max(170, Math.Min(260, w * .14));
                headline.FontSize = shortWin ? Math.Max(26, Math.Min(40, h * .05)) : Math.Max(30, Math.Min(46, w * .026));
                headline.LineHeight = headline.FontSize * 1.08;
                bool large = w >= 2300; line.FontSize = large ? 16 : 14.5; line.LineHeight = large ? 24 : 22;
            };
            hl.Children.Add(headline); hl.Children.Add(line);
            sp.Children.Add(hl);
            RegisterRunView(headline, () =>
            {
                var st = Run.State;
                headline.Text = st == RunState.Running ? "Buon divertimento" : st == RunState.Starting || st == RunState.Compiling ? "Avvio in corso"
                    : st == RunState.Ready ? (Game.Ok ? "Pronto per giocare" : "Manca la cartella del gioco") : Run.LabelNow(st);
                line.Text = st == RunState.Ready ? (Game.Ok ? LastSessionLine() : Game.Problem) : RunLine();
            });

            // .cta: GIOCA and the launch options, 12 apart
            var cta = new WrapPanel { Margin = new Thickness(0, shortWin ? 16 : 22, 0, 0) };
            double ch = shortWin ? 58 : 68;
            cta.Children.Add(HeroPlay(ch, shortWin ? 220 : 260));
            var opts = new Button { Template = Bare, Height = ch, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(12, 0, 0, 0) };
            var pane = new Pane(this, Mat.Lg, ch / 2, LensSpec.Cta) { Padding = new Thickness(22, 0, 22, 0) };
            var oc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            oc.Children.Add(Icons.Draw(Icons.Section["dlopt"], 18, Ink, 1.8));
            oc.Children.Add(new TextBlock { Text = "Opzioni di avvio", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
            pane.Child = oc; opts.Content = pane;
            opts.Click += (s, e) => Show("play");
            opts.PreviewMouseLeftButtonDown += (s, e) => Press(pane, .97); opts.PreviewMouseLeftButtonUp += (s, e) => Press(pane, 1); opts.MouseLeave += (s, e) => Press(pane, 1);
            AutomationProps(opts, "Opzioni di avvio");
            cta.Children.Add(opts);
            sp.Children.Add(cta);

            // shaders being built, or the game closing: how far along, under GIOCA
            var bar = new ProgressBar { Height = 4, Maximum = 1, Width = shortWin ? 220 : 260, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            RegisterRunView(bar, () =>
            {
                var st = Run.State; var p = Run.CompileProgress;
                bar.Visibility = st == RunState.Compiling || st == RunState.Stopping ? Visibility.Visible : Visibility.Collapsed;
                bar.IsIndeterminate = st == RunState.Stopping || (st == RunState.Compiling && p < 0);
                if (p >= 0) bar.Value = p;
            });
            sp.Children.Add(bar);

            // the running game: force stop stays one step away
            var force = Btn("Arresto forzato…", AskForce, false, ""); force.Style = (Style)W.FindResource("DangerButton"); force.MinHeight = 32; force.Padding = new Thickness(12, 5, 12, 5);
            force.HorizontalAlignment = HorizontalAlignment.Left; force.Margin = new Thickness(0, 12, 0, 0);
            force.ToolTip = "Solo per emergenze: termina subito i processi del gioco, con il rischio di perdere i progressi non salvati.";
            RegisterRunView(force, () =>
            {
                force.Visibility = Run.Running ? Visibility.Visible : Visibility.Collapsed;
                force.Content = Run.NotResponding ? "Il gioco non risponde: arresto forzato…" : "Arresto forzato…";
            });
            sp.Children.Add(force);

            // .chips: facts about the next start, each opening its setting; below 1440 x 820 also the way to Stato
            var chips = new WrapPanel { Margin = new Thickness(0, shortWin ? 16 : 22, 0, 0) };
            Action<string, Action> chip = (text, go) => chips.Children.Add(FactChip(text, go));
            chip(Resolution == "default" ? "Risoluzione del gioco" : Resolution.Replace("x", " × "), () => GoTo("graphics", "Risoluzione"));
            var fps = Options.Has("frame_rate") ? Options.Get("frame_rate") : "default";
            chip((Cfg["console", "series-x"] == "series-s" ? "Xbox Series S" : "Xbox Series X") + (fps != "default" && !string.IsNullOrEmpty(fps) ? " · " + fps + " FPS" : ""), () => GoTo("play", "Console emulata"));
            var after = Cfg["after_launch", "minimize"];
            chip(after == "minimize" ? "Riduci a icona" : after == "close" ? "Chiudi il launcher" : "Resta aperto", () => GoTo("play", "Dopo l'avvio"));
            var toStat = FactChip("Stato · " + status.Summary, () => status.ScrollTo?.Invoke(), true);
            var toStatText = (TextBlock)((StackPanel)((Border)toStat.Content).Child).Children[1];
            status.Changed += (sum, fine) => toStatText.Text = "Stato · " + sum;
            status.ChipShown = v => toStat.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            toStat.Visibility = status.ChipVisible ? Visibility.Visible : Visibility.Collapsed;
            chips.Children.Add(toStat);
            sp.Children.Add(chips);
            return sp;
        }

        // .chip: 30 high, radius 15, padding 0 12, rgba(14,9,24,.38) with a white .14 ring; a 6 px light in the scene's accent
        Button FactChip(string text, Action go, bool chevron = false)
        {
            var b = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(0, 0, 8, 8), Height = 30 };
            var face = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 0, 12, 0), Background = Frozen("#610E0918"), BorderBrush = Frozen("#24FFFFFF"), BorderThickness = new Thickness(1) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var acc = SceneBrush(4);
            row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = acc, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 1, Color = SceneColor(4) } });
            row.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
            if (chevron) row.Children.Add(new Border { Margin = new Thickness(4, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw("M6 9l6 6 6-6", 11, Ink, 2.4) });
            face.Child = row; b.Content = face;
            b.MouseEnter += (s, e) => face.Background = Frozen("#1FFFFFFF");
            b.MouseLeave += (s, e) => { face.Background = Frozen("#610E0918"); Press(face, 1); };
            b.PreviewMouseLeftButtonDown += (s, e) => Press(face, .97); b.PreviewMouseLeftButtonUp += (s, e) => Press(face, 1);
            b.Click += (s, e) => go();
            AutomationProps(b, text);
            return b;
        }

        // .play: 68 high (58 in short windows), radius 34, padding 0 36, at least 260 wide; 19 px 700 with .14em; the sunset face
        // with its light from the top left; while the game runs, a quiet glass face with the session's time
        FrameworkElement HeroPlay(double height, double minWidth)
        {
            double r = height / 2;
            var btn = new Button { Template = Bare, Height = height, MinWidth = minWidth, Cursor = Cursors.Hand, FocusVisualStyle = null };
            var root = new Grid { ClipToBounds = false, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform() };
            // 0 22px 50px -18px #FF3D8B
            var glow = new Border { CornerRadius = new CornerRadius(r), Margin = new Thickness(18, 22, 18, -4), Background = Frozen("#FF3D8B"), Opacity = .9, Effect = new BlurEffect { Radius = 25 * BlurK / 1.5, KernelType = KernelType.Gaussian } };
            var face = new Border { CornerRadius = new CornerRadius(r) };
            var sunset = Css(100, (0, Hex("#7B2FF7")), (.52, Hex("#FF3D8B")), (1, Hex("#FF8A3D")));
            var light = new Border { CornerRadius = new CornerRadius(r), IsHitTestVisible = false,
                Background = new RadialGradientBrush { Center = new Point(.3, 0), GradientOrigin = new Point(.3, 0), RadiusX = 1.2, RadiusY = 1.4,
                    GradientStops = { new GradientStop(Color.FromArgb(89, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), .46) } } };
            var quiet = Frozen(new SolidColorBrush(Color.FromArgb(140, 24, 15, 40)));
            var ring = new Border { CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(1), BorderBrush = Frozen("#38FFFFFF"), IsHitTestVisible = false };
            var hl = new Border { CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Frozen("#99FFFFFF"), IsHitTestVisible = false };
            var shade = new Border { CornerRadius = new CornerRadius(r), IsHitTestVisible = false,
                Background = new LinearGradientBrush { StartPoint = new Point(.5, 0), EndPoint = new Point(.5, 1), GradientStops = { new GradientStop(Color.FromArgb(0, 70, 0, 50), .55), new GradientStop(Color.FromArgb(110, 70, 0, 50), 1) } } };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(36, 0, 36, 0) };
            var iconPath = new Path { Fill = Brushes.White };
            sp.Children.Add(new Viewbox { Width = 20, Height = 20, Child = new Canvas { Width = 24, Height = 24, Children = { iconPath } }, VerticalAlignment = VerticalAlignment.Center });
            var text = new Spaced { Size = 19, Spacing = .14, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(text);
            root.Children.Add(glow); root.Children.Add(face); root.Children.Add(light); root.Children.Add(shade); root.Children.Add(Lum(r)); root.Children.Add(ring); root.Children.Add(hl); root.Children.Add(sp);
            btn.Content = root;
            face.SizeChanged += (s, e) => FitCss(sunset, e.NewSize.Width, e.NewSize.Height);
            btn.Click += (s, e) =>
            {
                switch (Run.State)
                {
                    case RunState.Starting: case RunState.Compiling: case RunState.Running: AskStop(); break;
                    case RunState.Stopping: break;
                    default: Run.Acknowledge(); Launch(); break;
                }
            };
            btn.PreviewMouseLeftButtonDown += (s, e) => Press(root, .975); btn.PreviewMouseLeftButtonUp += (s, e) => Press(root, 1); btn.MouseLeave += (s, e) => Press(root, 1);
            RegisterRunView(btn, () =>
            {
                var st = Run.State;
                bool idle = st == RunState.Ready || st == RunState.Stopped || st == RunState.Error;
                face.Background = idle ? (Brush)sunset : quiet;
                glow.Visibility = light.Visibility = shade.Visibility = hl.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
                string label = st == RunState.Running ? "In gioco · " + Fmt(DateTime.Now - Run.Started)
                    : st == RunState.Stopping ? "Chiusura…" : st == RunState.Starting || st == RunState.Compiling ? "Avvio…" : "GIOCA";
                // .play.run: 16 px, .04em
                text.Size = idle ? 19 : 16; text.Spacing = idle ? .14 : .04;
                text.Set(label, FontWeights.Bold, Brushes.White);
                iconPath.Data = Icons.Geo(st == RunState.Running ? "M7 7h10v10H7z" : "M7 4.5v15l12-7.5z");
                btn.IsEnabled = st != RunState.Stopping;
                btn.ToolTip = st == RunState.Running ? "Chiusura sicura: il gioco salva e chiude il motore e i suoi processi" : null;
                AutomationProps(btn, st == RunState.Running ? "Chiudi il gioco" : label);
            });
            return btn;
        }

        // .ready: Stato. Things to look at come first, each with its action; what is fine folds into one line of lights.
        FrameworkElement StatusCard(HomeStatus status)
        {
            var pane = new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(18, 16, 18, 10) };
            var body = new StackPanel();
            var head = new Grid();
            head.Children.Add(new TextBlock { Text = "Stato", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
            var led = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var ledGlow = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = .9 }; led.Effect = ledGlow;
            var summary = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var sumRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Children = { led, summary } };
            head.Children.Add(sumRow);
            body.Children.Add(head);
            var warnList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(warnList);
            var fineList = new StackPanel { Visibility = Visibility.Collapsed };
            var fine = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(0, 6, 0, 0) };
            var fineFace = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = LineBrush, Padding = new Thickness(6, 10, 6, 6), Background = Brushes.Transparent };
            var fineRow = new Grid();
            fineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); fineRow.ColumnDefinitions.Add(new ColumnDefinition()); fineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lights = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
            var fineText = new TextBlock { FontSize = 12.5, Foreground = Ink2, VerticalAlignment = VerticalAlignment.Center };
            var fineChevRot = new RotateTransform(0);
            var fineChev = new Border { VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5), RenderTransform = fineChevRot, Child = Icons.Draw("M6 9l6 6 6-6", 13, Ink2, 2) };
            fineRow.Children.Add(lights); Grid.SetColumn(fineText, 1); fineRow.Children.Add(fineText); Grid.SetColumn(fineChev, 2); fineRow.Children.Add(fineChev);
            fineFace.Child = fineRow; fine.Content = fineFace;
            fine.MouseEnter += (s, e) => fineText.Foreground = Ink; fine.MouseLeave += (s, e) => fineText.Foreground = Ink2;
            fine.Click += (s, e) =>
            {
                bool open = fineList.Visibility != Visibility.Visible;
                fineList.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (Motion.Still) fineChevRot.Angle = open ? 180 : 0;
                else fineChevRot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 180 : 0, Motion.Ms(300)) { EasingFunction = new BackEase { Amplitude = .3, EasingMode = EasingMode.EaseOut } });
            };
            body.Children.Add(fine); body.Children.Add(fineList);
            pane.Child = body;

            var items = new List<(string label, string detail, string kind, string page, string icon, (string text, Action go)? act)>();
            Action draw = () =>
            {
                warnList.Children.Clear(); fineList.Children.Clear(); lights.Children.Clear();
                var bad = items.Where(i => i.kind == "warn" || i.kind == "err").ToList();
                var good = items.Where(i => i.kind == "ok").ToList();
                bool waiting = items.Any(i => i.kind == "wait");
                foreach (var i in bad) warnList.Children.Add(StatusRow(i.label, i.detail, false, i.icon, i.act, () => Show(i.page)));
                warnList.Visibility = bad.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                foreach (var i in good)
                {
                    lights.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, -4, 0), Background = Frozen("#E6142822"),
                        BorderBrush = Frozen("#E6120C1E"), BorderThickness = new Thickness(2), Child = Icons.Draw(i.icon, 13, Frozen("#7BEBB9"), 2) });
                    fineList.Children.Add(StatusRow(i.label, i.detail, true, i.icon, null, () => Show(i.page)));
                }
                fineText.Text = waiting ? "Controllo in corso…" : good.Count == 1 ? "1 controllo a posto" : good.Count + " controlli a posto";
                fine.Visibility = good.Count > 0 || waiting ? Visibility.Visible : Visibility.Collapsed;
                fine.Margin = new Thickness(0, bad.Count > 0 ? 6 : 4, 0, 0); fineFace.BorderThickness = new Thickness(0, bad.Count > 0 ? 1 : 0, 0, 0);
                string sum = waiting && bad.Count == 0 ? "Controllo…" : bad.Count == 0 ? "Tutto pronto" : bad.Count == 1 ? "1 cosa da vedere" : bad.Count + " cose da vedere";
                var color = bad.Count == 0 ? Hex("#7BEBB9") : Hex("#FFD27A");
                summary.Text = sum; summary.Foreground = new SolidColorBrush(color);
                led.Fill = new SolidColorBrush(bad.Count == 0 ? Hex("#3DDC97") : Hex("#FFC24D")); ledGlow.Color = bad.Count == 0 ? Hex("#3DDC97") : Hex("#FFC24D");
                status.Summary = sum; status.Fine = bad.Count == 0; status.Changed?.Invoke(sum, bad.Count == 0);
            };
            var inst = Updater.Installed();
            var miss = Runner.MissingEngineFiles();
            items.Add(("Gioco", Game.Ok ? "Trovato · " + (Game.ExeName ?? Game.Dir) : Game.Problem, Game.Ok ? "ok" : "warn", "files", Icons.Section["cartelle"], Game.Ok ? null : ((string, Action)?)("Indica", () => Show("files"))));
            items.Add(("Motore " + (P.Port?.Name ?? "GIMZZY"), miss.Count == 0 ? "Versione " + inst.version + (string.IsNullOrEmpty(inst.build) ? "" : " · " + inst.build) : "Mancano " + miss.Count + " file del motore", miss.Count == 0 ? "ok" : "err", "files", Icons.Section["motoreupd"], null));
            items.Add(("Fix e miglioramenti", "Controllo in corso…", "wait", "fixes", Icons.Stroke["fix"], null));
            long free = Util.FreeBytes(Cfg.CacheDir);
            items.Add(("Cache shader", free < 0 ? "Disco non raggiungibile" : Util.Size(free) + " liberi sul disco della cache", free >= 0 && free < (5L << 30) ? "warn" : free < 0 ? "warn" : "ok", "cache", Icons.Stroke["shader"], null));
            bool lnew = luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting);
            items.Add(("Aggiornamenti", lnew ? "Launcher " + luAvail.Version + " pronto da installare" : PendingUpdate != null ? "Motore GIMZZY " + PendingUpdate.version + " disponibile" : "Launcher " + AppInfo.LauncherVersion + " · nessun aggiornamento in sospeso",
                lnew || PendingUpdate != null ? "warn" : "ok", "updates", Icons.Stroke["aggiornamenti"], lnew || PendingUpdate != null ? ((string, Action)?)("Apri", () => Show("updates")) : null));
            draw();
            Bg(() => EngineReport(), rep =>
            {
                int i = items.FindIndex(x => x.page == "fixes");
                if (rep == null || rep.Count == 0) items[i] = ("Fix e miglioramenti", "Nessun catalogo di fix trovato", "warn", "fixes", Icons.Stroke["fix"], null);
                else
                {
                    int on = rep.Count(r => r.State == FixState.Applied || r.State == FixState.Integrated);
                    int broken = rep.Count(r => r.State == FixState.UpdateNeeded || r.State == FixState.Incompatible);
                    items[i] = ("Fix e miglioramenti", on + " di " + rep.Count + " attivi" + (broken > 0 ? " · " + broken + " da adattare" : ""), broken > 0 ? "warn" : "ok", "fixes", Icons.Stroke["fix"], null);
                }
                draw();
            }, ex => { int i = items.FindIndex(x => x.page == "fixes"); items[i] = ("Fix e miglioramenti", "Stato non leggibile: " + ex.Message, "warn", "fixes", Icons.Stroke["fix"], null); draw(); });
            return pane;
        }

        // .srow: 28 px tile (warm for things to see, green for what is fine), name 13/600, detail 12 in ink2, its action, a chevron
        FrameworkElement StatusRow(string label, string detail, bool ok, string icon, (string text, Action go)? act, Action open)
        {
            var b = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(-6, 0, -6, 0) };
            var face = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 9, 6, 9), Background = Brushes.Transparent };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tint = ok ? Hex("#7BEBB9") : Hex("#FFD27A");
            g.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(ok ? Color.FromArgb(36, 61, 220, 151) : Color.FromArgb(41, 255, 194, 77)), Child = Icons.Draw(icon, 13, new SolidColorBrush(tint), 2) });
            var tx = new StackPanel { Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis });
            tx.Children.Add(new TextBlock { Text = detail, FontSize = 12, LineHeight = 16, Foreground = Ink2, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(tx, 1); g.Children.Add(tx);
            if (act != null)
            {
                var a = act.Value;
                var ab = Btn(a.text, a.go, true); ab.MinHeight = 30; ab.Height = 30; ab.Padding = new Thickness(12, 0, 12, 0); ab.FontSize = 12.5; ab.Margin = new Thickness(0, 0, 10, 0); ab.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(ab, 2); g.Children.Add(ab);
            }
            var go = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center, Child = Icons.Draw(Icons.Stroke["expand"], 14, Ink3, 2) };
            Grid.SetColumn(go, 3); g.Children.Add(go);
            face.Child = g; b.Content = face;
            b.MouseEnter += (s, e) => face.Background = Frozen("#0FFFFFFF"); b.MouseLeave += (s, e) => face.Background = Brushes.Transparent;
            b.Click += (s, e) => open();
            AutomationProps(b, label + ": " + detail);
            return b;
        }

        // .tiles: two .tile.lg 14 apart: radius 22, padding 14 16, at least 104 high; key 11.5/600 .06em in ink2, value 20/700, detail 12/16 in ink3
        FrameworkElement HomeTiles()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            var inst = Updater.Installed();
            var save = HomeTile("Ultimo salvataggio", "…", Saves.ActiveProfile, () => Show("saves"), out var saveValue);
            var title = Saves.TitleOf(Game);
            Bg(() => Saves.LastSave(title), d => { saveValue.Text = d == null ? "Nessuno" : d.Value.Date == DateTime.Today ? "Oggi alle " + d.Value.ToString("HH:mm") : d.Value.ToString("dd/MM HH:mm"); });
            bool launcherNew = luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting);
            var upd = HomeTile("Aggiornamenti", launcherNew ? "Launcher " + luAvail.Version : PendingUpdate != null ? "Motore " + PendingUpdate.version : "Aggiornato",
                launcherNew ? "Nuova versione del launcher: apri per installarla" : PendingUpdate != null ? "Nuova build del motore GIMZZY disponibile" : "Launcher " + AppInfo.LauncherVersion + " · motore " + inst.version, () => Show("updates"), out _, launcherNew || PendingUpdate != null);
            grid.Children.Add(save); Grid.SetColumn(upd, 2); grid.Children.Add(upd);
            return grid;
        }
        FrameworkElement HomeTile(string key, string value, string detail, Action click, out TextBlock valueText, bool hot = false)
        {
            var b = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            var pane = new Pane(this, Mat.Lg, 22, LensSpec.Tile, .56) { Padding = new Thickness(16, 14, 16, 14), MinHeight = 104, RenderTransform = new TranslateTransform() };
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new Spaced { Size = 11.5, Spacing = .06 }.Add(key.ToUpperInvariant(), FontWeights.SemiBold, Ink2));
            valueText = new TextBlock { Text = value, FontSize = 20, LineHeight = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = hot ? (Brush)new LinearGradientBrush(Hex("#FF9CC4"), Hex("#FFB487"), 0) : Ink };
            Grid.SetRow(valueText, 1); g.Children.Add(valueText);
            var d = new TextBlock { Text = detail ?? "", FontSize = 12, LineHeight = 16, Foreground = Ink3, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 6, 0, 0) };
            Grid.SetRow(d, 2); g.Children.Add(d);
            pane.Child = g; b.Content = pane;
            // :hover lifts 3 px with a spring; :active presses to .97
            var lift = (TranslateTransform)pane.RenderTransform;
            b.MouseEnter += (s, e) => { if (Motion.Still) return; lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-3, Motion.Ms(250)) { EasingFunction = new BackEase { Amplitude = .4, EasingMode = EasingMode.EaseOut } }); };
            b.MouseLeave += (s, e) => { lift.BeginAnimation(TranslateTransform.YProperty, Motion.Still ? null : new DoubleAnimation(0, Motion.Ms(250))); if (Motion.Still) lift.Y = 0; };
            b.Click += (s, e) => click();
            AutomationProps(b, key + ": " + value);
            return b;
        }
    }
}
