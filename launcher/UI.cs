// GIMZZY Launcher (unofficial) - the window and its pages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        public Window W;
        public Config Cfg = new Config();
        public Hw Hw;
        public GameInfo Game;
        public Runner Run = new Runner();
        readonly Grid pageHost; readonly StackPanel nav; readonly TextBlock statusText, statusRight, topTitle, toastText;
        readonly Ellipse statusDot; readonly Border toast; readonly Grid rootGrid;
        readonly Dictionary<string, RadioButton> navButtons = new Dictionary<string, RadioButton>();
        string current;
        DispatcherTimer liveTimer;
        long pipelinesAtStart = -1;
        public Release PendingUpdate; public string PendingUpdateUrl;

        static readonly (string key, string glyph, string label)[] Pages =
        {
            ("home", "", "Home"), ("play", "", "Gioca"), ("graphics", "", "Impostazioni grafiche"),
            ("input", "", "Controller e tastiera"), ("files", "", "File di gioco"), ("saves", "", "Salvataggi"),
            ("fixes", "", "Gestione Fix"), ("custom", "", "Personalizzazione"), ("cache", "", "Shader e cache"),
            ("updates", "", "Aggiornamenti"), ("diag", "", "Diagnostica"), ("general", "", "Impostazioni generali"),
            ("about", "", "Informazioni"),
        };

        public Shell(Runner run = null, bool splash = true)
        {
            if (run != null) Run = run;
            string xaml;
            using (var s = typeof(Shell).Assembly.GetManifestResourceStream("MainWindow.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            try { xaml = Custom.ApplyColors(xaml); } catch (Exception e) { Log.W("colors: " + e.Message); }
            W = (Window)XamlReader.Parse(xaml);
            // first of the window's handlers: nothing else at start may hold back the confirmation of an update
            W.Loaded += (s, e) => { if (splash) ConfirmLauncherUpdate(); };
            pageHost = (Grid)W.FindName("PageHost"); nav = (StackPanel)W.FindName("Nav");
            statusText = (TextBlock)W.FindName("StatusText"); statusRight = (TextBlock)W.FindName("StatusRight");
            statusDot = (Ellipse)W.FindName("StatusDot"); topTitle = (TextBlock)W.FindName("TopTitle");
            toast = (Border)W.FindName("Toast"); toastText = (TextBlock)W.FindName("ToastText"); rootGrid = (Grid)W.FindName("RootGrid");
            try { W.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(typeof(Shell).Assembly.GetManifestResourceStream("app.ico")); } catch { }

            ((Button)W.FindName("BtnMin")).Click += (s, e) => W.WindowState = WindowState.Minimized;
            ((Button)W.FindName("BtnMax")).Click += (s, e) => W.WindowState = W.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            ((Button)W.FindName("BtnClose")).Click += (s, e) => W.Close();
            W.StateChanged += (s, e) =>
            {
                ((TextBlock)W.FindName("MaxGlyph")).Text = W.WindowState == WindowState.Maximized ? "" : "";
                rootGrid.Margin = W.WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            };
            var foot = (TextBlock)W.FindName("SideFooter");
            foot.Text = "Progetto indipendente, non ufficiale · Informazioni";
            foot.Cursor = System.Windows.Input.Cursors.Hand; foot.MouseLeftButtonUp += (s, e) => Show("about");
            var inst = Updater.Installed();
            statusRight.Text = "Motore " + inst.version + " · " + Custom.LauncherName + " " + AppInfo.LauncherVersion;
            ApplyBranding();
            W.SourceInitialized += (s, e) => { try { Custom.ApplyWindowIcons(W); } catch (Exception ex) { Log.W("window icons: " + ex.Message); } };

            foreach (var p in Pages)
            {
                var sp = new Grid();
                sp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) }); sp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                sp.Children.Add(new TextBlock { Text = p.glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
                var lbl = new TextBlock { Text = p.label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(lbl, 1); sp.Children.Add(lbl);
                var rb = new RadioButton { Content = sp, Style = (Style)W.FindResource("NavButton"), GroupName = "nav", Tag = p.key, ToolTip = null };
                string key = p.key;
                rb.Checked += (s, e) => Show(key);
                navButtons[p.key] = rb; nav.Children.Add(rb);
            }
            W.SizeChanged += (s, e) => LayoutArt();
            W.Loaded += (s, e) => { LayoutArt(); Ambient(); if (splash) Splash(); };
            SetupSidebar(); SetupSearch();
            // pages drawn for the space there is: the Home follows the window's size
            var resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; Size laid = Size.Empty;
            resize.Tick += (s, e) => { resize.Stop(); if ((current == "home" || current == "play") && dialog == null) { var sz = new Size(pageHost.ActualWidth, pageHost.ActualHeight); if (laid.IsEmpty || Math.Abs(sz.Width - laid.Width) > 40 || Math.Abs(sz.Height - laid.Height) > 60) { laid = sz; Rebuild(); } } };
            pageHost.SizeChanged += (s, e) => { resize.Stop(); resize.Start(); };
            W.StateChanged += (s, e) => { if (W.WindowState == WindowState.Minimized) StopAmbient(); else if (!Run.Running) Ambient(); };
            W.Closing += (s, e) =>
            {
                if (Run.Running && !reloading)
                {
                    e.Cancel = true;
                    Ask("Il gioco è in esecuzione", "Chiudendo il launcher il gioco continua a funzionare; il log di questa sessione si ferma. Riaprendo il launcher potrai di nuovo seguirne lo stato e arrestarlo in modo sicuro.",
                        ("Chiudi il launcher", true, () => { TeardownRunUi(); Run = new Runner(); W.Close(); }), ("Annulla", false, null));
                }
                else if (!reloading) TeardownRunUi();
            };
            Run.Exited += OnEngineExit;
            if (run == null) try { Run.AttachExisting(); } catch (Exception ex) { Log.W("attach: " + ex.Message); }
            SetupRunUi();
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
            navButtons["home"].IsChecked = true;
            if (!Run.Running) SetStatus(Game.Ok ? "Pronto per giocare" : "Gioco non trovato: indica la cartella in File di gioco", Game.Ok ? "ok" : "warn");
            Task.Run(() => Hw.Read()).ContinueWith(t => { Hw = t.Result; if (current == "home" || current == "diag" || current == "graphics" || current == "input") Show(current); }, TaskScheduler.FromCurrentSynchronizationContext());
            W.ContentRendered += (s, e) => { if (!splash) return; Log.W("ui ready in " + (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds.ToString("0") + " ms"); LauncherUpdatesStartup(); AutoUpdateCheck(); FixStartup(); };
        }

        // ---------- background art (drawn here; no third-party images) ----------
        void LayoutArt()
        {
            double w = W.ActualWidth, h = W.ActualHeight; if (w <= 0) return;
            var sky = (Rectangle)W.FindName("Sky"); sky.Width = w; sky.Height = h;
            var haze = (Rectangle)W.FindName("Haze"); haze.Width = w; haze.Height = h;
            var sun = (Ellipse)W.FindName("Sun"); double sd = Math.Min(h * 0.62, w * 0.36); sun.Width = sun.Height = sd;
            double horizon = h * 0.80;
            Canvas.SetLeft(sun, w * 0.70 - sd / 2); Canvas.SetTop(sun, horizon - sd * 0.80);
            Skyline(w, h, horizon);
            var palms = (System.Windows.Shapes.Path)W.FindName("Palms");
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            g.Children.Add(Palm(w * 0.93, horizon + 2, h * 0.70, -0.10));
            g.Children.Add(Palm(w * 0.985, horizon + 2, h * 0.55, 0.12));
            g.Children.Add(Palm(w * 0.47, horizon + 2, h * 0.42, -0.18));
            g.Children.Add(new RectangleGeometry(new Rect(0, horizon + 1, w, h - horizon)));
            palms.Data = g;
            var art = (Canvas)W.FindName("Art");
            foreach (var old in art.Children.OfType<Rectangle>().Where(r => (r.Tag as string) == "wave").ToList()) art.Children.Remove(old);
            for (int i = 0; i < 7; i++)
            {
                double y = horizon + 10 + i * i * 4.2; double len = sd * (0.9 - i * 0.1);
                var r = new Rectangle { Tag = "wave", Width = len, Height = 2 + i * 0.4, RadiusX = 2, RadiusY = 2, Opacity = 0.55 - i * 0.06, IsHitTestVisible = false,
                    Fill = new LinearGradientBrush(Color.FromArgb(0, Primary.R, Primary.G, Primary.B), Color.FromArgb(0, Primary.R, Primary.G, Primary.B), 0) { GradientStops = { new GradientStop(Color.FromArgb(0, 255, 120, 80), 0), new GradientStop(Color.FromArgb(255, 255, 110, 90), 0.5), new GradientStop(Color.FromArgb(0, Primary.R, Primary.G, Primary.B), 1) } } };
                Canvas.SetLeft(r, w * 0.70 - len / 2); Canvas.SetTop(r, y);
                art.Children.Insert(art.Children.IndexOf(haze), r);
            }
        }
        static Geometry Palm(double x, double y, double height, double lean)
        {
            var sg = new StreamGeometry();
            using (var c = sg.Open())
            {
                double topX = x + lean * height, topY = y - height, tw = height * 0.028;
                // trunk: a curved, tapering band
                c.BeginFigure(new Point(x - tw * 1.4, y), true, true);
                c.QuadraticBezierTo(new Point(x + lean * height * 0.2 - tw, y - height * 0.55), new Point(topX - tw * 0.6, topY), true, true);
                c.LineTo(new Point(topX + tw * 0.6, topY), true, true);
                c.QuadraticBezierTo(new Point(x + lean * height * 0.2 + tw, y - height * 0.55), new Point(x + tw * 1.4, y), true, true);
                // fronds: curved leaves drooping from the crown
                double[] angles = { -170, -140, -110, -75, -45, -15, 10, 200, 160 };
                foreach (var a in angles)
                {
                    double rad = a * Math.PI / 180, len = height * (0.34 + 0.05 * Math.Sin(a));
                    var tip = new Point(topX + Math.Cos(rad) * len, topY + Math.Sin(rad) * len * 0.55 + len * 0.42);
                    var mid = new Point(topX + Math.Cos(rad) * len * 0.55, topY + Math.Sin(rad) * len * 0.55 - len * 0.12);
                    double wdt = len * 0.09;
                    c.BeginFigure(new Point(topX, topY), true, true);
                    c.QuadraticBezierTo(new Point(mid.X, mid.Y - wdt), tip, true, true);
                    c.QuadraticBezierTo(new Point(mid.X, mid.Y + wdt), new Point(topX, topY + tw), true, true);
                }
            }
            sg.Freeze();
            return sg;
        }
        Storyboard ambient;
        void Ambient()
        {
            ambient?.Stop();
            if (!Cfg.Flag("animations", true)) return;
            var stop = (GradientStop)W.FindName("SkyMid");
            var a = new ColorAnimation(Color.FromRgb(0x8A, 0x1E, 0x6E), Color.FromRgb(0xB0, 0x2A, 0x5E), TimeSpan.FromSeconds(9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            // Slow colour drift of the sky only, at a low frame rate: the sun's blurred glow stays still (re-blurring it each frame costs).
            Timeline.SetDesiredFrameRate(a, 8);
            stop.BeginAnimation(GradientStop.ColorProperty, a);
        }
        void StopAmbient()
        {
            ((GradientStop)W.FindName("SkyMid")).BeginAnimation(GradientStop.ColorProperty, null);
            ((Ellipse)W.FindName("Sun")).BeginAnimation(UIElement.OpacityProperty, null);
        }

        // ---------- navigation ----------
        public void Show(string key)
        {
            if (key == "search") { RunSearch(); return; }
            current = key;
            if (navButtons[key].IsChecked != true) { navButtons[key].IsChecked = true; return; }
            SetTopTitle(key == "home" ? null : Pages.First(p => p.key == key).label);
            liveTimer?.Stop();
            UIElement page;
            try { page = Build(key); }
            catch (Exception e) { Log.W("page " + key + ": " + e); page = PageOf("Errore", "La sezione non è stata caricata.", Card(T(e.Message, "Body"))); }
            pageHost.Children.Clear(); pageHost.Children.Add(page);
            UpdateBackdrop(key);
            if (Cfg.Flag("animations", true))
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
                var tt = new TranslateTransform(); page.RenderTransform = tt;
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            }
        }
        // The same page drawn again in place (after a resize or a change), without the entrance animation.
        void Rebuild()
        {
            if (current == null || current == "search" || !navButtons.ContainsKey(current)) return;
            UIElement page;
            try { page = Build(current); } catch (Exception e) { Log.W("page " + current + ": " + e); return; }
            pageHost.Children.Clear(); pageHost.Children.Add(page);
        }
        UIElement Build(string key)
        {
            switch (key)
            {
                case "home": return HomePage();
                case "play": return PlayPage();
                case "graphics": return GraphicsPage();
                case "input": return InputPage();
                case "files": return FilesPage();
                case "cache": return CachePage();
                case "updates": return UpdatesPage();
                case "diag": return DiagPage();
                case "saves": return SavesPage();
                case "fixes": return FixPage();
                case "custom": return CustomPage();
                case "about": return AboutPage();
                default: return GeneralPage();
            }
        }

        // ---------- building blocks ----------
        public TextBlock T(string text, string style, double size = 0)
        {
            var t = new TextBlock { Text = text, Style = (Style)W.FindResource(style) };
            if (size > 0) t.FontSize = size;
            return t;
        }
        Border Card(params UIElement[] items)
        {
            var sp = new StackPanel(); foreach (var i in items) if (i != null) sp.Children.Add(i);
            return new Border { Style = (Style)W.FindResource("Card"), Child = sp };
        }
        Border Card(string title, string sub, params UIElement[] items)
        {
            var list = new List<UIElement> { T(title, "H2") };
            if (!string.IsNullOrEmpty(sub)) { var m = T(sub, "Muted"); m.Margin = new Thickness(0, -5, 0, 14); list.Add(m); }
            list.AddRange(items);
            var c = Card(list.ToArray()); c.Tag = new CardInfo { Title = title, Sub = sub };
            return c;
        }
        // A page: its title, then its cards in one or more columns by the space there is ("wide" cards span them).
        UIElement PageOf(string title, string sub, params UIElement[] items)
        {
            var sp = new StackPanel { MaxWidth = 1880, Margin = new Thickness(0, 6, 18, 28) };
            sp.Children.Add(T(title, "H1"));
            if (!string.IsNullOrEmpty(sub)) { var s = T(sub, "Muted", 14); s.Margin = new Thickness(0, 6, 0, 24); s.MaxWidth = 900; s.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(s); }
            var m = new Masonry { ColumnWidth = 640, MaxColumns = 2 };
            foreach (var i in items) if (i != null) m.Children.Add(i);
            sp.Children.Add(m);
            return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        }
        static T2 Wide<T2>(T2 e) where T2 : UIElement { Masonry.SetWide(e, true); return e; }
        // A setting: name and description on the left, its control on the right; in a narrow card the control goes below.
        FrameworkElement Row(string label, string help, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 7, 0, 11), Tag = new RowInfo { Label = label, Help = help } };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var left = new StackPanel { Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(label)) { var l = T(label, "Body"); l.FontWeight = FontWeights.SemiBold; left.Children.Add(l); }
            if (!string.IsNullOrEmpty(help)) { var h = T(help, "Muted"); h.Margin = new Thickness(0, 2, 0, 0); left.Children.Add(h); }
            g.Children.Add(left);
            if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1); g.Children.Add(control);
            bool stacked = false;
            g.SizeChanged += (s, e) =>
            {
                double need = control is FrameworkElement cf ? (double.IsNaN(cf.Width) ? cf.DesiredSize.Width : cf.Width) : 0;
                bool stack = e.NewSize.Width > 0 && e.NewSize.Width - need < 260;
                if (stack == stacked) return; stacked = stack;
                Grid.SetColumn(control, stack ? 0 : 1); Grid.SetRow(control, stack ? 1 : 0);
                if (control is FrameworkElement f2) { f2.HorizontalAlignment = HorizontalAlignment.Left; f2.Margin = stack ? new Thickness(0, 10, 0, 0) : new Thickness(0); }
                left.Margin = stack ? new Thickness(0) : new Thickness(0, 0, 24, 0);
            };
            return g;
        }
        Button Btn(string text, Action click, bool primary = false, string glyph = null)
        {
            object content = text;
            if (glyph != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                content = sp;
            }
            var b = new Button { Content = content, Style = (Style)W.FindResource(primary ? "PrimaryButton" : "BaseButton") };
            b.Click += (s, e) => { try { click?.Invoke(); } catch (Exception ex) { Error("Operazione non riuscita", ex.Message); Log.W("button " + text + ": " + ex); } };
            return b;
        }
        WrapPanel Buttons(params UIElement[] items)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var i in items) { if (i == null) continue; if (i is FrameworkElement f) f.Margin = new Thickness(0, 0, 10, 8); w.Children.Add(i); }
            return w;
        }
        ComboBox Combo(IEnumerable<(string val, string text)> items, string cur, Action<string> set, double width = 230)
        {
            var c = new ComboBox { Width = width };
            foreach (var i in items)
            {
                var ci = new ComboBoxItem { Content = i.text, Tag = i.val };
                c.Items.Add(ci);
                if (string.Equals(i.val, cur, StringComparison.OrdinalIgnoreCase)) c.SelectedItem = ci;
            }
            if (c.SelectedItem == null && c.Items.Count > 0)
            {
                if (!string.IsNullOrEmpty(cur)) { var ci = new ComboBoxItem { Content = cur + " (personalizzato)", Tag = cur }; c.Items.Add(ci); c.SelectedItem = ci; }
                else c.SelectedIndex = 0;
            }
            c.SelectionChanged += (s, e) =>
            {
                var v = (c.SelectedItem as ComboBoxItem)?.Tag as string; if (v == null) return;
                try { set(v); Toast("Salvato"); } catch (Exception ex) { Error("Impostazione non salvata", ex.Message); }
            };
            return c;
        }
        CheckBox Toggle(bool on, Action<bool> set)
        {
            var c = new CheckBox { IsChecked = on };
            c.Checked += (s, e) => { set(true); Toast("Salvato"); };
            c.Unchecked += (s, e) => { set(false); Toast("Salvato"); };
            return c;
        }
        UIElement Chip(string text, Brush color)
        {
            return new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1),
                BorderBrush = color, Background = new SolidColorBrush(Color.FromArgb(0x22, ((SolidColorBrush)color).Color.R, ((SolidColorBrush)color).Color.G, ((SolidColorBrush)color).Color.B)),
                Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = color } };
        }
        Brush Ok => (Brush)W.FindResource("OkBrush");
        Brush Warn => (Brush)W.FindResource("WarnBrush");
        Brush Err => (Brush)W.FindResource("ErrBrush");
        Brush Muted => (Brush)W.FindResource("MutedBrush");
        UIElement Check(bool ok, string label, string detail, bool warnOnly = false)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = ok ? "" : (warnOnly ? "" : ""), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, Foreground = ok ? Ok : (warnOnly ? Warn : Err), Margin = new Thickness(0, 2, 0, 0) });
            var sp = new StackPanel(); var l = T(label, "Body"); l.FontWeight = FontWeights.SemiBold; sp.Children.Add(l);
            if (!string.IsNullOrEmpty(detail)) sp.Children.Add(T(detail, "Muted"));
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            return g;
        }
        void Bg<TR>(Func<TR> work, Action<TR> done, Action<Exception> fail = null)
        {
            if (indexing) return; // pages drawn only to index the settings search load nothing
            Task.Run(work).ContinueWith(t =>
            {
                if (t.IsFaulted) { var ex = t.Exception.GetBaseException(); Log.W("bg: " + ex); if (fail != null) fail(ex); else Error("Operazione non riuscita", ex.Message); }
                else done(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public void Toast(string text) { Toast(text, "ok"); }
        public void Toast(string text, string kind)
        {
            if (indexing) return;
            toastText.Text = text;
            ((TextBlock)W.FindName("ToastIcon")).Text = kind == "err" ? "\ue783" : kind == "warn" ? "\ue7ba" : kind == "info" ? "\ue946" : "\ue73e";
            var sb = new Storyboard();
            var fade = new DoubleAnimationUsingKeyFrames();
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2300))));
            toast.BeginAnimation(UIElement.OpacityProperty, fade);
            ((TranslateTransform)W.FindName("ToastShift")).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() });
        }
        public void SetStatus(string text, string kind)
        {
            statusText.Text = text;
            statusDot.Fill = kind == "ok" ? Ok : kind == "run" ? (Brush)W.FindResource("AccentBrush") : kind == "err" ? Err : Warn;
        }

        // In-window dialog: dark, animated, never a system box.
        Border dialog;
        public void Ask(string title, string text, params (string label, bool primary, Action act)[] buttons)
        {
            if (indexing) return;
            // the primary choice first (it takes the focus: Invio confirms, Esc closes)
            var list = buttons.OrderBy(b => b.primary ? 0 : 1).Select(b => (b.label, b.primary ? "PrimaryButton" : "BaseButton", b.act)).ToArray();
            AskStyled(title, text, list);
        }
        void CloseDialog()
        {
            if (dialog == null) return;
            var d = dialog; dialog = null;
            ((UIElement)W.FindName("Layout")).Effect = null;
            if (Cfg.Flag("animations", true)) { var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)); a.Completed += (s, e) => rootGrid.Children.Remove(d); d.IsHitTestVisible = false; d.BeginAnimation(UIElement.OpacityProperty, a); }
            else rootGrid.Children.Remove(d);
        }
        public void Error(string title, string text) { Ask(title, text, ("OK", true, null)); }
        public void Info(string title, string text) { Ask(title, text, ("OK", true, null)); }

        static void Open(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { } }
        static string PickFolder(string description, string start)
        {
            using (var d = new WinForms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
            {
                if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) d.SelectedPath = start;
                return d.ShowDialog() == WinForms.DialogResult.OK ? d.SelectedPath : null;
            }
        }

        // ---------- launching ----------
        string Resolution => Cfg["resolution", "1920x1080"];
        string LaunchSummary()
        {
            return (Cfg["console", "series-x"] == "series-s" ? "Xbox Series S" : "Xbox Series X") + "  ·  " + (Resolution == "default" ? "risoluzione del gioco" : Resolution.Replace("x", "×")) + "  ·  " + (Cfg.Flag("intro", true) ? "intro attiva" : "senza intro");
        }
        public void Launch()
        {
            if (pkgBusy) { Toast("Operazione in corso.", "info"); return; }
            if (Run.Running || ports.IsRunning) { Toast("Il gioco è già in esecuzione"); return; }
            if (Cfg["quick_port"].Length != 0) { LaunchQuickPort(); return; }
            var miss = Runner.MissingEngineFiles();
            if (miss.Count > 0) { Ask("Componenti del motore mancanti", "Nella cartella bin\\ mancano:\n• " + string.Join("\n• ", miss) + "\n\nEstrai di nuovo l'intero archivio ZIP mantenendo la struttura delle cartelle.", ("Diagnostica", false, () => Show("diag")), ("OK", true, null)); return; }
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
            if (!Game.Ok)
            {
                Ask("Contenuti non trovati", Game.Problem + "\n\nCopia i file della tua copia autorizzata nella cartella Game del pacchetto, oppure indica dove si trovano (anche su un altro disco).",
                    ("File di gioco", true, () => Show("files")), ("Annulla", false, null));
                return;
            }
            var bad = Options.Validate(Options.Load());
            if (bad != null) { Error("options.ini non valido", bad + "\n\nCorreggilo da Impostazioni grafiche o ripristina le impostazioni."); return; }
            if (Runner.EngineAlreadyRunning()) { Error("Motore già avviato", "Un'altra istanza di GIMZZY da questo pacchetto è già in esecuzione."); return; }
            long free = Util.FreeBytes(Cfg.CacheDir);
            if (free >= 0 && free < (5L << 30))
            {
                Ask("Poco spazio per la cache shader", "Sul disco della cache restano " + Util.Size(free) + ". La compilazione degli shader può richiedere diversi GB. Avviare comunque?",
                    ("Shader e cache", false, () => Show("cache")), ("Avvia comunque", true, LaunchGimzzySelection));
                return;
            }
            LaunchGimzzySelection();
        }

        void LaunchGimzzySelection()
        {
            try
            {
                var mod = SelectedModPath();
                if (mod == null) { DoLaunch(); return; }
                PortAction(() => ports.InspectMod(mod), preview =>
                {
                    if (preview.GimzzyShaders)
                    {
                        PortAction(() => ports.PrepareGimzzyShaders(mod, System.IO.Path.Combine(P.Bin, "shader-replace")), DoLaunch);
                        return;
                    }
                    var detail = preview.HasNativeProgram
                        ? "Lo ZIP contiene un programma o un componente nativo. GIMZZY incluso carica qui solo shader sostitutivi."
                        : "GIMZZY incluso carica qui solo shader sostitutivi. Lo ZIP selezionato usa un altro formato.";
                    Ask("Mod incompatibile con GIMZZY", detail,
                        ("Disattiva mod e avvia", true, () =>
                        {
                            QuickMod = "";
                            if (current == "home") Show("home");
                            DoLaunch();
                        }),
                        ("Leggi istruzioni", false, () => ShowModPreview(mod, preview, false)),
                        ("Annulla", false, null));
                });
            }
            catch (Exception ex) { Error("Avvio con mod non riuscito", ex.Message); }
        }

        void DoLaunch(string shaderFolder = null)
        {
            try
            {
                pipelinesAtStart = -1;
                try { var b = Saves.AutoBackup(Saves.TitleOf(Game)); if (b != null) Log.W("saves auto backup before launch: " + System.IO.Path.GetFileName(b.File)); }
                catch (Exception e) { Log.W("saves auto backup: " + e.Message); }

                Run.Start(Game, Cfg, Resolution, shaderFolder);
                Toast("Avvio del gioco…", "info");
                StopAmbient();
                var after = Cfg["after_launch", "minimize"];
                if (after == "minimize") W.WindowState = WindowState.Minimized;
                else if (after == "close") { TeardownRunUi(); Run = new Runner(); W.Close(); return; }
            }
            catch (Exception e) { Log.W("launch: " + e); Error("Avvio non riuscito", e.Message); SetStatus("Avvio non riuscito", "err"); }
        }
        void OnEngineExit(int code, TimeSpan dur, string problem)
        {
            W.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (W.WindowState == WindowState.Minimized) W.WindowState = WindowState.Normal;
                W.Activate();
                Ambient();
                RefreshRun();
                AfterEngineExit();
                if (problem != null) Ask("Il gioco si è chiuso con un errore", problem, ("Apri Diagnostica", true, () => Show("diag")), ("Chiudi", false, null));
                else if (Run.Residual != null)
                    AskStyled("Processi del gioco ancora attivi", "Il gioco è stato chiuso, ma restano attivi questi processi avviati per il gioco: " + Run.Residual + ".\n\nDi solito si chiudono da soli entro pochi secondi. Puoi terminarli ora: riguarda solo processi del gioco, nessun altro programma.",
                        ("Termina i processi residui", "DangerButton", () => { var n = Run.KillResidual(); Toast(n > 0 ? "Processi residui terminati: " + n : "Nessun processo residuo", "info"); }), ("Lascia così", "BaseButton", null));
            }));
        }
        static string Fmt(TimeSpan t) { return t.TotalHours >= 1 ? ((int)t.TotalHours) + " h " + t.Minutes + " min" : t.TotalMinutes >= 1 ? ((int)t.TotalMinutes) + " min " + t.Seconds + " s" : t.Seconds + " s"; }


        // ---------- HOME ----------
        UIElement HomePage()
        {
            var root = new StackPanel { Margin = new Thickness(0, 4, 18, 28) };
            root.Children.Add(QuickPlayCard());
            root.Children.Add(Hero(HomeLayout.Load(), ViewW, ViewH, true));
            int cols = Math.Max(1, Math.Min(4, (int)(ViewW / 300)));
            var tiles = new UniformGrid { Columns = cols, Margin = new Thickness(-8, 0, -8, 6) };
            var inst = Updater.Installed();
            tiles.Children.Add(Tile("\ue8b7", "Gioco", Game.Ok ? "Trovato" : "Da indicare", Game.Ok ? (Game.ExeName ?? "") : "File di gioco", Game.Ok ? Ok : Warn, () => Show("files")));
            var saveTile = Tile("\ue74e", "Ultimo salvataggio", "…", Saves.ActiveProfile, Muted, () => Show("saves"));
            tiles.Children.Add(saveTile);
            tiles.Children.Add(Tile("\ue90f", "Motore", "GIMZZY " + inst.version, inst.build, Ok, () => Show("fixes")));
            var g = Hw?.Main;
            tiles.Children.Add(Tile("\ue7f4", "Scheda video", g == null ? "Rilevamento…" : g.Vendor, g == null ? "" : g.Name + (g.Vram > 0 ? " · " + Util.Size(g.Vram) : ""), g == null ? Muted : (g.Vendor == "NVIDIA" || g.Vendor == "AMD" ? Ok : Warn), () => Show("diag")));
            var title = Saves.TitleOf(Game);
            Bg(() => Saves.LastSave(title), d => { var v = (TextBlock)saveTile.Tag; v.Text = d == null ? "Nessuno" : d.Value.ToString("dd/MM HH:mm"); });
            root.Children.Add(tiles);
            root.Children.Add(HomeMods());
            return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        }
        Border Tile(string glyph, string title, string value, string sub, Brush accent, Action click)
        {
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var ib = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255)), Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            head.Children.Add(ib);
            var ht = T(title.ToUpperInvariant(), "Eyebrow"); ht.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(ht);
            sp.Children.Add(head);
            var v = new TextBlock { Text = value, FontFamily = (FontFamily)W.FindResource("Display"), FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 12, 0, 2), TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(v);
            var s = T(sub ?? "", "Muted", 12); sp.Children.Add(s);
            var b = new Border { Style = (Style)W.FindResource("Card"), Margin = new Thickness(8, 0, 8, 16), Padding = new Thickness(18, 16, 18, 16), Child = sp, Cursor = System.Windows.Input.Cursors.Hand, Tag = v };
            var normal = (Brush)W.FindResource("CardBorder");
            b.MouseEnter += (s2, e) => { b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, Primary.R, Primary.G, Primary.B)); };
            b.MouseLeave += (s2, e) => b.BorderBrush = normal;
            b.MouseLeftButtonUp += (s2, e) => click();
            return b;
        }

        // ---------- GIOCA ----------
        static readonly string[] Sizes = { "3840x2160", "2560x1440", "1920x1080", "1664x936", "1280x720" };
        UIElement PlayPage()
        {
            var start = Card("Opzioni di avvio", "Lette a ogni avvio del gioco.",
                Row("Console emulata", "Il gioco vede una Xbox Series X (più memoria) o una Series S (meno memoria video).",
                    Combo(new[] { ("series-x", "Xbox Series X"), ("series-s", "Xbox Series S") }, Cfg["console", "series-x"], v => { Cfg["console"] = v; })),
                Row("Filmato introduttivo", "Mostra l'introduzione all'avvio. Spento: si va subito al gioco.", Toggle(Cfg.Flag("intro", true), v => Cfg.SetFlag("intro", v))),
                Row("Attendi la compilazione degli shader", "Acceso: il gioco aspetta che gli shader siano pronti. Spento: si gioca subito, con scatti finché la compilazione non termina.", Toggle(Options.Get("shader_wait") != "skip", v => Options.Set("shader_wait", v ? "full" : "skip"))),
                Row("Dopo l'avvio", "Cosa fa il launcher quando il gioco parte.", Combo(new[] { ("minimize", "Riduci il launcher a icona"), ("stay", "Lascia il launcher aperto"), ("close", "Chiudi il launcher") }, Cfg["after_launch", "minimize"], v => Cfg["after_launch"] = v)),
                Row("Risoluzione", "Si cambia in Impostazioni grafiche.", Btn(Resolution == "default" ? "Dal gioco" : Resolution.Replace("x", " × "), () => GoTo("graphics", "Risoluzione"), false, "\ue7f4")));
            return PageOf("Gioca", Game.Ok ? (Custom.IsSet("game_name") ? Custom.Get("game_name") : Game.Title ?? Game.ExeName) + "  ·  " + Game.Dir : "Prima indica la cartella del gioco.",
                Wide(Hero(HomeLayout.Load(), ViewW, ViewH, false)), SessionCard(), start);
        }
        // The session as it happens: state, processes, memory, shaders; safe and forced stop.
        Border SessionCard()
        {
            var state = T("", "H2"); state.Margin = new Thickness(0, 0, 0, 2);
            var detail = T("", "Body");
            var bar = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 12, 0, 4), Visibility = Visibility.Collapsed };
            var procs = T("", "Muted"); procs.Margin = new Thickness(0, 10, 0, 0);
            var stopBtn = Btn("Arresta in modo sicuro", AskStop, true, "\ue71a");
            var forceBtn = Btn("Arresto forzato…", AskForce, false, "\ue7ba"); forceBtn.Style = (Style)W.FindResource("DangerButton");
            var logBtn = Btn("Apri play.log", () => Open(P.PlayLog), false, "\ue8a5");
            var card = Card("Sessione", "Stato del gioco in tempo reale: avvio, compilazione degli shader, esecuzione e chiusura sicura.", state, detail, bar, procs, Buttons(stopBtn, forceBtn, logBtn));
            DateTime memAt = DateTime.MinValue; long mem = 0;
            RegisterRunView(card, () =>
            {
                var st = Run.State; bool active = Run.Running && st != RunState.Stopping;
                bool notReady = st == RunState.Ready && !Game.Ok;
                state.Text = notReady ? "Gioco non ancora pronto" : Run.LabelNow(st); state.Foreground = notReady ? Warn : st == RunState.Ready ? (Brush)W.FindResource("TextBrush") : StateColor(st);
                detail.Text = st == RunState.Ready ? (Game.Ok ? "Premi GIOCA per avviare · " + LaunchSummary() : Game.Problem) : RunLine();
                var p = Run.CompileProgress;
                bar.Visibility = st == RunState.Compiling || st == RunState.Stopping ? Visibility.Visible : Visibility.Collapsed;
                bar.IsIndeterminate = st == RunState.Stopping || (st == RunState.Compiling && p < 0); if (p >= 0) bar.Value = p;
                if (Run.Running)
                {
                    if (DateTime.Now - memAt > TimeSpan.FromSeconds(2)) { memAt = DateTime.Now; mem = Run.TreeMemory(); }
                    procs.Text = "Processi del gioco: " + Run.TreeText() + (mem > 0 ? "  ·  memoria " + Util.Size(mem) : "");
                }
                else if (st == RunState.Stopped || st == RunState.Error) procs.Text = "Processi residui: " + (Run.Residual ?? "nessuno") + (Run.WritesNote != null ? "  ·  " + Run.WritesNote : "");
                else procs.Text = "La chiusura è sempre sicura: il gioco salva e scrive la cache shader prima di uscire.";
                stopBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                forceBtn.Visibility = Run.Running ? Visibility.Visible : Visibility.Collapsed;
            });
            return card;
        }
        void StartLive(TextBlock state, TextBlock pipe)
        {
            if (indexing) return;
            liveTimer?.Stop();
            liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            bool busy = false; var pdir = System.IO.Path.Combine(Cfg.CacheDir, "pipelines"); long last = -1; DateTime lastT = DateTime.Now;
            liveTimer.Tick += (s, e) =>
            {
                if (!Run.Running) { liveTimer.Stop(); return; }
                state.Text = Run.LabelNow(Run.State) + " da " + Fmt(DateTime.Now - Run.Started) + (Run.State == RunState.Compiling ? " · " + Run.CompileText() : "") + " · memoria " + Util.Size(SafeMem());
                if (busy) return; busy = true;
                Bg(() => Directory.Exists(pdir) ? Directory.EnumerateFiles(pdir, "*", SearchOption.AllDirectories).LongCount() : 0L, n =>
                {
                    busy = false;
                    if (pipelinesAtStart < 0) pipelinesAtStart = n;
                    double rate = last >= 0 ? (n - last) / Math.Max(1, (DateTime.Now - lastT).TotalMinutes) : 0;
                    last = n; lastT = DateTime.Now;
                    pipe.Text = "Pipeline nella cache: " + n.ToString("N0") + " (+" + (n - pipelinesAtStart).ToString("N0") + " in questa sessione" + (rate > 0 ? ", " + rate.ToString("0") + "/min: compilazione in corso" : ", nessuna compilazione ora") + ")";
                }, ex => busy = false);
            };
            liveTimer.Start();
        }
        long SafeMem() { try { return Run.TreeMemory(); } catch { return 0; } }

        // ---------- IMPOSTAZIONI GRAFICHE ----------
        static readonly Dictionary<string, (string label, string help)> It = new Dictionary<string, (string, string)>
        {
            { "fullscreen", ("Schermo intero", "Finestra senza bordi sull'intero monitor. Alt+Invio la alterna durante il gioco.") },
            { "upscaler", ("Upscaler", "NVIDIA DLSS (schede RTX) o AMD FSR (tutte le schede) al posto dell'upscaler del gioco.") },
            { "upscaler_mode", ("Modalità upscaler", "Risoluzione interna: Qualità 0,667 · Bilanciata 0,58 · Prestazioni 0,5 · Ultra prestazioni 0,333.") },
            { "upscaler_sharpening", ("Nitidezza", "Nitidezza dell'immagine ricostruita (FSR o NVIDIA Image Scaling con DLSS).") },
            { "frame_generation", ("Generazione dei fotogrammi", "Fotogrammi generati tra quelli del gioco. Richiede DLSS o FSR. Oltre 2x serve una RTX 50 (o MFG Unlocker).") },
            { "frame_generator", ("Generatore di fotogrammi", "DLSS, FSR o DLSS tramite NVIDIA Streamline (il passaggio a/da Streamline richiede il riavvio).") },
            { "mfg_unlocker", ("MFG Unlocker", "Mod di terze parti non inclusa (bin\\mfg\\MFGUnlocker.dll). Non supportata da NVIDIA.") },
            { "reflex", ("NVIDIA Reflex", "Riduce la latenza dei comandi. Boost mantiene la scheda alla frequenza massima. Solo NVIDIA.") },
            { "texture_detail", ("Dettaglio texture", "Texture di uno o due livelli più leggere: per schede con poca memoria video.") },
            { "scaling_mode", ("Scala di rendering del gioco", "Usata solo senza DLSS/FSR.") },
            { "taa", ("Anti-aliasing temporale", "0 disattiva, 1 è il valore del gioco.") },
            { "motion_blur", ("Sfocatura di movimento", null) }, { "motion_blur_limit", ("Limite sfocatura di movimento", null) },
            { "motion_blur_scale", ("Intensità sfocatura di movimento", null) },
            { "gamma", ("Gamma", "15 è il valore del gioco.") },
            { "sync_interval", ("Intervallo di sincronizzazione", "Aggiornamenti del monitor per fotogramma; conta solo senza limite FPS.") },
            { "rt_directional_shadows", ("Ray tracing: ombre del sole", null) }, { "rt_local_shadows", ("Ray tracing: ombre delle luci locali", null) },
            { "rt_lod_light_shadows", ("Ray tracing: ombre delle luci lontane", null) }, { "rt_dynamic_shadows", ("Ray tracing: ombre dinamiche", null) },
            { "bvh_quality", ("Ray tracing: qualità strutture BVH", null) },
            { "graphics_quality_preset", ("Preset di qualità grafica", "Numero del preset del gioco.") },
            { "directional_shadow_quality", ("Qualità ombre del sole", null) }, { "local_shadow_quality", ("Qualità ombre locali", null) },
            { "global_illumination_quality", ("Qualità illuminazione globale", null) }, { "lighting_quality", ("Qualità illuminazione", null) },
            { "reflection_quality", ("Qualità riflessi", null) }, { "mirror_quality", ("Qualità specchi", null) },
            { "water_quality", ("Qualità acqua", null) }, { "volumetrics_quality", ("Qualità effetti volumetrici", null) },
            { "particle_quality", ("Qualità particelle", null) }, { "texture_quality", ("Qualità texture", null) },
            { "tree_quality", ("Qualità alberi", null) }, { "grass_lod", ("Dettaglio erba", null) }, { "lod_scale", ("Distanza di dettaglio", null) },
            { "subsurface_scatter_quality", ("Qualità subsurface scattering", null) }, { "tessellation", ("Tassellatura", null) },
            { "decal_quality", ("Qualità decalcomanie", null) }, { "pom_quality", ("Qualità parallax occlusion", null) },
            { "shadow_soft_shadows", ("Ombre morbide", null) }, { "shadow_long_shadows", ("Ombre lunghe", null) }, { "shadow_grass_shadows", ("Ombre dell'erba", null) },
            { "async_compute_enabled", ("Calcolo asincrono", null) }, { "vrs_enabled", ("Variable Rate Shading", null) },
        };
        static string ItValue(string v)
        {
            switch (v)
            {
                case "default": return "Predefinito";
                case "off": return "Disattivato"; case "on": return "Attivo";
                case "low": return "Bassa"; case "medium": return "Media"; case "high": return "Alta"; case "ultra": return "Ultra";
                case "quality": return "Qualità"; case "balanced": return "Bilanciata"; case "performance": return "Prestazioni"; case "ultra performance": return "Ultra prestazioni";
                case "dlss": return "NVIDIA DLSS"; case "fsr": return "AMD FSR"; case "streamline": return "NVIDIA Streamline (DLSS)";
                case "boost": return "Attivo + Boost"; case "full": return "Piena";
                case "1 level down": return "Un livello in meno"; case "2 levels down": return "Due livelli in meno";
                case "true": return "Attivo"; case "false": return "Disattivato";
                default: return v;
            }
        }
        string SettingsFile => EngineSettings.FileFor(Game);

        UIElement GraphicsPage()
        {
            var ini = EngineSettings.Open(SettingsFile);
            string from; var all = EngineSettings.Options(ini, out from).GroupBy(s => s.Key).ToDictionary(x => x.Key, x => x.First());
            Log.W("graphics: " + all.Count + " options from " + from + ", file " + SettingsFile);
            if (all.Count == 0) return PageOf("Impostazioni grafiche", "Descrizione delle impostazioni del motore non trovata.", Card(Check(false, "Né settings.ini né il modello delle impostazioni descrivono opzioni", "File letto: " + SettingsFile + ". Estrai di nuovo il pacchetto completo (FULL) in una cartella tua e avvia il launcher da lì.")));
            Func<string, UIElement> S = key =>
            {
                EngineSetting s; if (!all.TryGetValue(key, out s)) return null;
                if (key == "mfg_unlocker" && !File.Exists(System.IO.Path.Combine(P.Bin, "mfg", "MFGUnlocker.dll"))) return null;
                (string label, string help) it; It.TryGetValue(key, out it);
                return Row(it.label ?? s.Label, it.help ?? s.About, Combo(s.Values.Select(v => (v, ItValue(v))), s.Value, v => { var f = EngineSettings.Open(SettingsFile); f.Set(key, v, s.Section); f.Save(); }));
            };
            Func<string, IEnumerable<(string, string)>, string, string, UIElement> O = (key, items, label, help) =>
                Row(label, help, Combo(items, Options.Get(key), v => Options.Set(key, v)));

            var g = Hw?.Main;
            var auto = Card("Configurazione automatica", g == null ? "Rilevamento dell'hardware in corso…" : "Rilevati: " + g.Name + (g.Vram > 0 ? " con " + Util.Size(g.Vram) : "") + ", " + Util.Size(Hw.Ram) + " di RAM, schermo " + Hw.ScreenW + "×" + Hw.ScreenH + ".",
                T("Imposta risoluzione, upscaler, generazione dei fotogrammi, Reflex e memoria in base alla scheda video. Puoi poi cambiare ogni voce.", "Muted"),
                Buttons(Btn("Configura in base all'hardware", () =>
                {
                    if (Hw == null) { Toast("Attendi il rilevamento dell'hardware"); return; }
                    var f = EngineSettings.Open(SettingsFile); var done = AutoConfig.Apply(Hw, Cfg, f);
                    Info("Configurazione applicata", "• " + string.Join("\n• ", done)); Show("graphics");
                }, true, "")));

            var extendedFps = Options.SupportsExtendedFrameRates(Updater.Installed().version);
            var frameRates = extendedFps
                ? new[] { ("default", "Dal menu F10") }.Concat(Enumerable.Range(30, 115).Select(fps => (fps.ToString(), fps + " FPS")))
                : new[] { ("30", "30 FPS"), ("40", "40 FPS"), ("60", "60 FPS") };
            var screen = Card("Schermo", "Risoluzione, modalità finestra e limite dei fotogrammi.",
                Row("Risoluzione", "Usata all'avvio (prevale su quella del menu F10).", Combo(new[] { ("default", "Dal gioco / menu F10") }.Concat(Sizes.Select(x => (x, x.Replace("x", " × ")))), Resolution, v => Cfg["resolution"] = v)),
                S("fullscreen"),
                O("frame_rate", frameRates.ToArray(), "Limite FPS", "Fotogrammi al secondo che il gioco cerca di mantenere (prevale sul menu F10)."),
                S("sync_interval"));
            var up = Card("Upscaling e generazione dei fotogrammi", "Le stesse opzioni del menu F10 nel gioco: le modifiche fatte lì compaiono anche qui.",
                S("upscaler"), S("upscaler_mode"), S("upscaler_sharpening"),
                O("dlss_preset", new[] { ("default", "Predefinito (M)"), ("k", "K"), ("l", "L"), ("m", "M") }, "Preset DLSS", "Modello di ricostruzione DLSS. Solo NVIDIA."),
                S("frame_generation"), S("frame_generator"), S("mfg_unlocker"), S("reflex"));
            var mem = Advanced("Memoria e prestazioni", "Budget di memoria, thread e core: da cambiare solo se il gioco scatta o si blocca.",
                O("stream_budget", new[] { ("default", "Del gioco (Series X: 6236 MB)"), ("5000", "5000 MB"), ("3977", "3977 MB (come Series S)"), ("3000", "3000 MB"), ("2000", "2000 MB") }, "Budget di streaming", "Memoria per texture e geometria in streaming: abbassalo se la memoria video si riempie (F9)."),
                O("card_budget", new[] { ("default", "Memoria reale della scheda"), ("12000", "12 GB"), ("10000", "10 GB"), ("8000", "8 GB"), ("6000", "6 GB"), ("4000", "4 GB") }, "Budget della scheda video", "Memoria della scheda da considerare, se altri programmi la usano."),
                S("texture_detail"),
                O("recording_threads", new[] { ("default", "Predefinito (8)"), ("5", "5 (configurazione del gioco)"), ("6", "6"), ("7", "7"), ("8", "8") }, "Thread di rendering", "Se il gioco si blocca per secondi in zone affollate prova 5."),
                O("cores", new[] { ("fast", "Core più veloci (predefinito)"), ("title", "Come la console"), ("free", "Liberi (gestiti da Windows)") }, "Assegnazione dei core", "Come i thread del gioco vengono assegnati ai core del processore."),
                Row("Pannello prestazioni all'avvio", "FPS, tempi e memoria (F9 lo mostra o nasconde durante il gioco).", Toggle(Options.Get("perf_overlay") == "on", v => Options.Set("perf_overlay", v ? "on" : "off"))));
            var pic = Advanced("Immagine", "Antialiasing, sfocatura di movimento, gamma: valori letti dal codice del gioco.", S("scaling_mode"), S("taa"), S("motion_blur"), S("motion_blur_limit"), S("motion_blur_scale"), S("gamma"));
            var audio = Card("Audio", null,
                O("audio_gain", new[] { ("default", "Predefinito (2)"), ("0.5", "0,5"), ("1", "1 (consigliato)"), ("1.5", "1,5"), ("2", "2"), ("3", "3") }, "Volume di TV e telefoni", "Valori alti possono causare distorsione e crepitii."),
                Row("Riverbero (TV e telefoni)", "Spento contro i crepitii: TV e telefoni restano muti.", Toggle(Options.Get("audio_reverb") != "off", v => Options.Set("audio_reverb", v ? "on" : "off"))));

            var shown = new HashSet<string> { "resolution", "frame_rate", "fullscreen", "sync_interval", "upscaler", "upscaler_mode", "upscaler_sharpening", "frame_generation", "frame_generator", "mfg_unlocker", "reflex", "texture_detail", "scaling_mode", "taa", "motion_blur", "motion_blur_limit", "motion_blur_scale", "gamma" };
            var untested = all.Values.Where(s => !shown.Contains(s.Key)).OrderBy(s => s.Key.StartsWith("rt_") || s.Key == "bvh_quality" ? 0 : It.ContainsKey(s.Key) ? 1 : 2).ThenBy(s => s.Key).ToList();
            var advCard = Advanced("Qualità avanzata e ray tracing", "Valori che il gioco legge ma il cui effetto su PC non è ancora verificato dagli autori del motore: da usare con cautela.", untested.Select(s => S(s.Key)).ToArray());

            return PageOf("Impostazioni grafiche", "Impostazioni supportate dal motore GIMZZY, salvate subito. Le principali sono qui sotto; quelle avanzate restano chiuse finché non le apri.", auto, screen, up, audio, Wide(mem), Wide(pic), Wide(advCard));
        }

        // ---------- CONTROLLER E TASTIERA ----------
        UIElement InputPage()
        {
            var pads = new StackPanel(); pads.Children.Add(T("Rilevamento…", "Muted"));
            Action refresh = () => Bg(() => Hw.Pads(), list =>
            {
                pads.Children.Clear();
                if (list.Count == 0) pads.Children.Add(Check(false, "Nessun controller collegato", "Collega un DualSense, un DualShock 4 o un controller Xbox via USB o Bluetooth.", true));
                foreach (var p in list) pads.Children.Add(Check(true, p.Name, p.Connection + (p.Kind == "dualsense" ? " · icone PlayStation e touchpad attivi" : p.Kind == "xbox" ? " · supporto nativo" : "")));
            });
            refresh();
            var detected = Card("Controller rilevati", null, pads, Buttons(Btn("Aggiorna", refresh, false, "")));

            var mods = Card("Modifiche ai controlli", "Stato reale nel motore installato; si attivano e disattivano in Gestione Fix.",
                FixStates("Controller", "Mouse"),
                Check(true, "Supporto DualSense, DualShock 4 e Xbox", "Tramite SDL3, via USB e Bluetooth."),
                Buttons(Btn("Gestione Fix", () => Show("fixes"), false, "\ue90f")));

            double sens; if (!double.TryParse(Options.Get("mouse_sensitivity"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sens)) sens = 0.0015;
            var slider = new Slider { Minimum = 0.0005, Maximum = 0.005, Value = sens, Width = 230, SmallChange = 0.0001, LargeChange = 0.0005 };
            var sval = T(Options.Get("mouse_sensitivity") == "default" ? "Predefinita (0,0015)" : sens.ToString("0.0000"), "Muted");
            slider.ValueChanged += (s, e) => { sval.Text = slider.Value.ToString("0.0000"); };
            slider.PreviewMouseUp += (s, e) => { Options.Set("mouse_sensitivity", slider.Value.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)); Toast("Salvato"); };
            var sensPanel = new StackPanel(); sensPanel.Children.Add(slider); sensPanel.Children.Add(sval);
            var kb = Card("Mouse e tastiera", null,
                Row("Gioca con mouse e tastiera", "WASD, mouse per la visuale, clic per sparare e mirare. Spento se usi solo il controller.", Toggle(Options.Get("keyboard") == "on", v => Options.Set("keyboard", v ? "on" : "off"))),
                Row("Sensibilità del mouse", "Velocità di rotazione della visuale.", sensPanel),
                Row("", null, Btn("Ripristina sensibilità predefinita", () => { Options.Set("mouse_sensitivity", "default"); Show("input"); })),
                Row("Inverti asse verticale", null, Toggle(Options.Get("mouse_invert_y") == "on", v => Options.Set("mouse_invert_y", v ? "on" : "off"))));

            var keys = new Grid();
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var map = KeyboardMap();
            for (int i = 0; i < map.Count; i++)
            {
                if (i % 2 == 0) keys.RowDefinitions.Add(new RowDefinition());
                var row = new DockPanel { Margin = new Thickness(0, 3, 24, 3) };
                var k = new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Padding = new Thickness(8, 2, 8, 3), Child = new TextBlock { Text = map[i].keys, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
                DockPanel.SetDock(k, Dock.Right); row.Children.Add(k);
                row.Children.Add(T(map[i].action, "Body", 13.5));
                Grid.SetRow(row, i / 2); Grid.SetColumn(row, i % 2); keys.Children.Add(row);
            }
            var keyCard = Card("Comandi da tastiera", "Assegnazione fissa del motore GIMZZY: questa versione non supporta la riassegnazione dei tasti. Guida: Bloc Maiusc.", keys);
            return PageOf("Controller e tastiera", "Tutte le modifiche ai controlli restano attive.", detected, mods, kb, keyCard);
        }
        static readonly Dictionary<string, string> KeyIt = new Dictionary<string, string>
        {
            { "Move", "Movimento" }, { "Camera", "Visuale" }, { "Shoot / aim", "Spara / mira" }, { "Sprint", "Corsa" }, { "Jump", "Salto" },
            { "Enter / exit car", "Sali / scendi dal veicolo" }, { "Reload / melee", "Ricarica / corpo a corpo" }, { "Cover", "Copertura" },
            { "Weapon wheel", "Ruota delle armi" }, { "Crouch", "Accovacciati" }, { "Look behind", "Guarda indietro" }, { "Interact", "Interagisci" },
            { "Camera view", "Cambia visuale" }, { "Walk", "Cammina" }, { "Phone / d-pad", "Telefono / croce" }, { "Pause", "Pausa" }, { "Menus", "Menu" },
            { "Throttle / brake", "Accelera / frena" }, { "Steer", "Sterza" }, { "Handbrake", "Freno a mano" }, { "Horn", "Clacson" },
        };
        static List<(string action, string keys)> KeyboardMap()
        {
            var r = new List<(string, string)>();
            var f = System.IO.Path.Combine(P.Root, "KEYBOARD.txt");
            if (File.Exists(f))
                foreach (var l in File.ReadAllLines(f))
                {
                    var m = Regex.Match(l, @"^(\S.*?)\s{2,}(\S.*)$");
                    if (!m.Success || l.StartsWith("MOUSE") || l.StartsWith("DRIVING")) continue;
                    var a = m.Groups[1].Value.Trim(); string it; if (KeyIt.TryGetValue(a, out it)) a = it;
                    r.Add((a, m.Groups[2].Value.Trim().Replace("left click", "clic sinistro").Replace("right click", "clic destro").Replace("middle click", "clic centrale").Replace("hold ", "tieni ").Replace("left ", "").Replace("arrows", "frecce").Replace(" or ", " o ").Replace("point with the mouse", "punta con il mouse").Replace("mouse", "mouse")));
                }
            r.Add(("Libera / riprendi il mouse", "F2")); r.Add(("Menu impostazioni", "F10")); r.Add(("Pannello prestazioni", "F9")); r.Add(("Finestra / schermo intero", "Alt+Invio"));
            return r.GroupBy(x => x.Item1).Select(gp => gp.First()).ToList();
        }

        // ---------- GESTIONE FILE ----------
        void ChooseGameDir()
        {
            var d = PickFolder("Seleziona la cartella con i tuoi contenuti autorizzati (quella con MicrosoftGame.Config). Può trovarsi su qualsiasi disco.", Cfg.GameDir);
            if (d == null) return;
            var g = GameInfo.Detect(d, null);
            if (!g.Ok && g.Exe == null) { Error("Cartella non compatibile", g.Problem); return; }
            Cfg.GameDir = g.Dir; Cfg.GameExe = ""; Game = g;
            SetStatus(g.Ok ? "Pronto" : g.Problem, g.Ok ? "ok" : "warn");
            Toast(g.Ok ? "Contenuti trovati e percorso memorizzato" : g.Problem);
        }
        UIElement FilesPage()
        {
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
            var info = new StackPanel();
            info.Children.Add(Row("Cartella del gioco", Cfg["game_dir", "Game"] == "Game" ? "Cartella Game del pacchetto (percorso relativo)" : (System.IO.Path.IsPathRooted(Cfg["game_dir", "Game"]) ? "Percorso assoluto (altro disco o cartella esterna)" : "Percorso relativo al pacchetto"),
                new TextBlock { Text = Game.Dir, Foreground = Brushes.White, FontSize = 13, MaxWidth = 520, TextWrapping = TextWrapping.Wrap }));
            if (Game.Ok)
            {
                info.Children.Add(Check(true, (Game.Title ?? "Titolo") + (Game.Publisher != null ? " · " + Game.Publisher : ""), "Eseguibile " + Game.ExeName + " · TitleId " + Game.TitleId + " · versione " + Game.Version));
            }
            else info.Children.Add(Check(false, "Gioco non pronto", Game.Problem));
            info.Children.Add(Buttons(
                Btn("Cartella del gioco…", () => { ChooseGameDir(); Show("files"); }, true, "\ue8b7"),
                Btn("Seleziona eseguibile", () =>
                {
                    using (var d = new WinForms.OpenFileDialog { Title = "Seleziona l'eseguibile compatibile della tua copia autorizzata", Filter = "Eseguibili (*.exe)|*.exe", InitialDirectory = Directory.Exists(Game.Dir) ? Game.Dir : P.Root })
                    {
                        if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                        var dir = System.IO.Path.GetDirectoryName(d.FileName); var g = GameInfo.Detect(dir, System.IO.Path.GetFileName(d.FileName));
                        if (g.Exe == null || !g.ExeName.Equals(System.IO.Path.GetFileName(d.FileName), StringComparison.OrdinalIgnoreCase))
                        { Error("Eseguibile non compatibile", "Il file scelto non è indicato in MicrosoftGame.Config accanto a esso come eseguibile per Xbox Series." + (g.Problem != null ? "\n\n" + g.Problem : "")); return; }
                        Cfg.GameDir = dir; Cfg.GameExe = g.ExeName; Game = g; Toast("Eseguibile memorizzato"); Show("files");
                    }
                }, false, ""),
                Btn("Usa la cartella Game del pacchetto", () => { Cfg["game_dir"] = "Game"; Cfg.GameExe = ""; Directory.CreateDirectory(System.IO.Path.Combine(P.Root, "Game")); Show("files"); }),
                Btn("Apri", () => Open(Game.Dir), false, "")));
            var contentCard = Card("Gestione contenuti", "La cartella del gioco e il suo eseguibile, memorizzati automaticamente.", info);

            var verifyOut = new StackPanel();
            var verify = Card("Verifica file", "Controlli eseguiti sui file presenti, senza modificarli.", verifyOut,
                Buttons(Btn("Verifica file", () =>
                {
                    if (!Game.Ok) { Error("Gioco non pronto", Game.Problem); return; }
                    verifyOut.Children.Clear(); verifyOut.Children.Add(T("Verifica in corso…", "Muted"));
                    var g = Game;
                    Bg(() => g.CheckLayout(), r =>
                    {
                        verifyOut.Children.Clear();
                        if (r.layout == null) verifyOut.Children.Add(Check(false, "File di layout assente", "Il contenuto non include un file layout*.xml: verificati solo configurazione ed eseguibile.", true));
                        else if (r.missing.Count == 0) verifyOut.Children.Add(Check(true, "Tutti i " + r.listed + " file elencati sono presenti", r.layout));
                        else verifyOut.Children.Add(Check(false, r.missing.Count + " file mancanti su " + r.listed, string.Join("\n", r.missing.Take(30)) + (r.missing.Count > 30 ? "\n…" : "")));
                    });
                }, true, ""),
                Btn("Verifica compatibilità con il motore", () =>
                {
                    if (!Game.Ok) { Error("Gioco non pronto", Game.Problem); return; }
                    if (Run.Running) { Toast("Chiudi prima il gioco"); return; }
                    verifyOut.Children.Clear(); verifyOut.Children.Add(T("Il motore prepara e collega l'eseguibile senza avviarlo (può richiedere un minuto)…", "Muted"));
                    var g = Game; var env = Runner.BuildEnv(Cfg, Options.Load(), null); var args = Runner.BuildArgs(g.Exe, Cfg, Options.Load(), false);
                    Bg(() => Runner.RunTool(args, env, 180000), r =>
                    {
                        verifyOut.Children.Clear();
                        var lines = r.output.Split('\n').Where(l => l.Trim().Length > 0).ToList();
                        var tips = Runner.Diagnose(r.output);
                        bool ok = r.code == 0 && tips.Count == 0;
                        verifyOut.Children.Add(Check(ok, ok ? "Compatibile: il motore ha preparato e collegato l'eseguibile" : "Non compatibile con questa build del motore (codice " + r.code + ")",
                            ok ? string.Join("\n", lines.Where(x => x.StartsWith("bound") || x.StartsWith("title") || x.StartsWith("console"))) : string.Join("\n", tips.Select(x => "• " + x))));
                    });
                }, false, "")));

            var integ = new StackPanel();
            var engineCard = Card("Componenti del pacchetto", "Motore, librerie NVIDIA/AMD/Microsoft/SDL e shader GIMZZY confrontati con le impronte SHA-256 del pacchetto.", integ,
                Buttons(Btn("Verifica integrità", () =>
                {
                    integ.Children.Clear(); var pb = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 6, 0, 6) }; integ.Children.Add(pb);
                    Bg(() => Integrity.CheckBin((i, n) => pb.Dispatcher.BeginInvoke(new Action(() => { pb.Maximum = n; pb.Value = i; }))), r =>
                    {
                        integ.Children.Clear();
                        integ.Children.Add(r.bad.Count == 0 ? Check(true, "Integri: " + r.ok + " file su " + r.total, null) : Check(false, r.bad.Count + " problemi su " + r.total + " file", string.Join("\n", r.bad.Take(20)) + "\nEstrai di nuovo il pacchetto o ripristina un backup (Aggiornamenti)."));
                    });
                }, true, "")));

            var saves = Card("Salvataggi", "In UserData, separati dal programma: gli aggiornamenti non li toccano.",
                Row("Salvataggi, profili e backup", null, Btn("Salvataggi", () => Show("saves"), false, "\ue74e")));
            return PageOf("File di gioco", "Percorsi memorizzati automaticamente: relativi dentro il pacchetto, assoluti per cartelle su altri dischi.", contentCard, verify, engineCard, saves);
        }

        // ---------- SHADER E CACHE ----------
        static readonly (string dir, string label, string help)[] CacheParts =
        {
            ("pipelines", "Pipeline compilate", "Pipeline grafiche pronte per la scheda: le più costose da rigenerare."),
            ("shaders", "Shader tradotti", "Traduzione degli shader della console per DirectX 12."),
            ("dstorage", "Dati DirectStorage decodificati", "Risultati di decompressione riutilizzati tra le sessioni."),
            ("images", "Immagini", "Dati derivati per le immagini."),
        };
        UIElement CachePage()
        {
            var dir = Cfg.CacheDir;
            var sizes = new StackPanel(); sizes.Children.Add(Loading("Calcolo dello spazio occupato…"));
            var total = T("", "Body");
            var checks = new Dictionary<string, CheckBox>();
            Bg(() => CacheParts.Select(p => (p, Util.DirSize(System.IO.Path.Combine(dir, p.dir)))).ToList(), list =>
            {
                sizes.Children.Clear();
                long sum = list.Sum(x => x.Item2.bytes); long max = Math.Max(1, list.Max(x => x.Item2.bytes));
                total.Text = "Totale " + Util.Size(sum) + " · liberi sul disco " + Util.Size(Util.FreeBytes(dir));
                foreach (var x in list)
                {
                    var g = new Grid { Margin = new Thickness(0, 6, 0, 8) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                    var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), LayoutTransform = new ScaleTransform(0.7, 0.7) };
                    checks[x.p.dir] = cb; g.Children.Add(cb);
                    var mid = new StackPanel(); var l = T(x.p.label, "Body"); l.FontWeight = FontWeights.SemiBold; mid.Children.Add(l); mid.Children.Add(T(x.p.help, "Muted"));
                    mid.Children.Add(new ProgressBar { Maximum = max, Value = x.Item2.bytes, Margin = new Thickness(0, 6, 0, 0) });
                    Grid.SetColumn(mid, 1); g.Children.Add(mid);
                    var r = T(Util.Size(x.Item2.bytes) + "\n" + x.Item2.files.ToString("N0") + " file", "Muted"); r.TextAlignment = TextAlignment.Right; r.FontSize = 13;
                    Grid.SetColumn(r, 2); g.Children.Add(r);
                    sizes.Children.Add(g);
                }
            });
            var prog = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 4), IsIndeterminate = true };
            var progText = T("", "Muted");
            var where = Card("Posizione e spazio", null,
                Row("Cartella della cache", System.IO.Path.IsPathRooted(Cfg["cache_dir", "cache"]) ? "Percorso assoluto (altro disco)" : "Dentro il pacchetto (percorso relativo)", new TextBlock { Text = dir, Foreground = Brushes.White, MaxWidth = 520, TextWrapping = TextWrapping.Wrap }),
                total, prog, progText,
                Buttons(Btn("Cambia posizione…", () => MoveCache(prog, progText), true, ""), Btn("Importa shader già compilati…", () => ImportCache(prog, progText), false, ""),
                        Btn("Apri", () => { Directory.CreateDirectory(dir); Open(dir); }, false, ""), Btn("Ricalcola", () => Show("cache"), false, "")));
            var clean = Card("Contenuto e pulizia controllata", "Seleziona le parti da svuotare. La cache si ricostruisce da sola ai prossimi avvii (i primi caricamenti saranno più lenti).", sizes,
                Buttons(Btn("Svuota selezionati", () =>
                {
                    var sel = checks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList();
                    if (sel.Count == 0) { Toast("Seleziona almeno una parte"); return; }
                    if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di pulire la cache."); return; }
                    Ask("Svuotare la cache?", "Verranno eliminati: " + string.Join(", ", sel.Select(s => CacheParts.First(p => p.dir == s).label)) + ".\nI file si rigenerano automaticamente.",
                        ("Svuota", true, () => Bg(() => { long freed = 0; foreach (var s in sel) { var d = System.IO.Path.Combine(dir, s); freed += Util.DirSize(d).bytes; if (Directory.Exists(d)) Directory.Delete(d, true); } Log.W("cache cleaned " + string.Join(",", sel)); return freed; },
                            f => { Toast("Liberati " + Util.Size(f)); Show("cache"); })), ("Annulla", false, null));
                }, false, "")));
            var opts = Advanced("Opzioni avanzate della cache", "Il comportamento all'avvio (attendere o no gli shader) si sceglie nella pagina Gioca.",
                Row("Spazio massimo per DirectStorage", "Limite della parte dstorage della cache.", Combo(new[] { ("default", "256 GB (predefinito)"), ("128", "128 GB"), ("64", "64 GB"), ("32", "32 GB"), ("16", "16 GB") }, Options.Get("dstorage_cache_gb"), v => Options.Set("dstorage_cache_gb", v))));
            var pipe = T(Run.Running ? "" : "Il monitoraggio è attivo mentre il gioco è in esecuzione.", "Muted"); var st = T("", "Body");
            if (Run.Running) StartLive(st, pipe);
            var mon = Card("Monitoraggio della compilazione", "Conteggio delle pipeline compilate durante la sessione.", st, pipe);
            return PageOf("Shader e cache", "La cache rende i caricamenti successivi più rapidi; i dati sono riutilizzati a ogni avvio.", where, mon, Wide(clean), Wide(opts));
        }
        void MoveCache(ProgressBar prog, TextBlock text)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di spostare la cache."); return; }
            var target = PickFolder("Seleziona dove tenere la cache shader (consigliato un SSD con almeno 20 GB liberi).", null);
            if (target == null) return;
            var from = Cfg.CacheDir;
            if (Util.IsUnder(target, from)) { Error("Posizione non valida", "La nuova cartella è dentro la cache attuale."); return; }
            var size = Util.DirSize(from);
            long free = Util.FreeBytes(target);
            if (size.files > 0 && free >= 0 && free < size.bytes + (2L << 30)) { Error("Spazio insufficiente", "Servono " + Util.Size(size.bytes) + " più un margine; liberi " + Util.Size(free) + "."); return; }
            Action keep = () => { Cfg.CacheDir = target; Toast("Nuova posizione memorizzata"); Show("cache"); };
            if (size.files == 0) { keep(); return; }
            Ask("Spostare anche gli shader già compilati?", "La cache attuale occupa " + Util.Size(size.bytes) + ". Spostandola i caricamenti restano veloci; altrimenti si ricompila da zero.",
                ("Sposta i dati", true, () =>
                {
                    prog.Visibility = Visibility.Visible; prog.IsIndeterminate = false; prog.Maximum = size.files;
                    Bg(() => { Util.CopyDir(from, target, true, (n, b) => prog.Dispatcher.BeginInvoke(new Action(() => { prog.Value = n; text.Text = "Copiati " + n.ToString("N0") + " file (" + Util.Size(b) + ")"; })), CancellationToken.None);
                        var check = Util.DirSize(target); if (check.files < size.files) throw new IOException("Copia incompleta: la cache originale è stata mantenuta."); Directory.Delete(from, true); return check; },
                       r => { prog.Visibility = Visibility.Collapsed; keep(); }, ex => { prog.Visibility = Visibility.Collapsed; Error("Spostamento non riuscito", ex.Message); });
                }), ("Solo nuova posizione", false, keep), ("Annulla", false, null));
        }
        void ImportCache(ProgressBar prog, TextBlock text)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di importare."); return; }
            var src = PickFolder("Seleziona una cache GIMZZY/larp esistente (la cartella che contiene pipelines e shaders).", null);
            if (src == null) return;
            if (!Directory.Exists(System.IO.Path.Combine(src, "pipelines")) && !Directory.Exists(System.IO.Path.Combine(src, "shaders"))) { Error("Cartella non valida", "Non contiene le cartelle pipelines o shaders di una cache del motore."); return; }
            var to = Cfg.CacheDir;
            if (Util.IsUnder(src, to) || Util.IsUnder(to, src)) { Error("Cartella non valida", "È la cache in uso."); return; }
            var size = Util.DirSize(src);
            if (Util.FreeBytes(to) < size.bytes + (2L << 30)) { Error("Spazio insufficiente", "Servono fino a " + Util.Size(size.bytes) + "; liberi " + Util.Size(Util.FreeBytes(to)) + "."); return; }
            prog.Visibility = Visibility.Visible; prog.IsIndeterminate = false; prog.Maximum = Math.Max(1, size.files);
            Bg(() => Util.CopyDir(src, to, true, (n, b) => prog.Dispatcher.BeginInvoke(new Action(() => { prog.Value = n; text.Text = "Importati " + n.ToString("N0") + " file"; })), CancellationToken.None),
                r => { prog.Visibility = Visibility.Collapsed; Info("Importazione completata", r.files.ToString("N0") + " file nuovi (" + Util.Size(r.bytes) + "); i file già presenti sono stati riutilizzati. Gli shader compilati per un'altra versione del motore o un'altra scheda vengono ignorati e ricompilati dal motore."); Show("cache"); },
                ex => { prog.Visibility = Visibility.Collapsed; Error("Importazione non riuscita", ex.Message); });
        }

        // ---------- AGGIORNAMENTI ----------
        void AutoUpdateCheck()
        {
            var url = Cfg["update_url", ""];
            if (string.IsNullOrWhiteSpace(url) || !Cfg.Flag("update_auto", true)) return;
            long last; long.TryParse(Cfg["update_last", "0"], out last);
            if (DateTime.UtcNow.Ticks - last < TimeSpan.FromHours(24).Ticks) return;
            Bg(() => Updater.Fetch(url), m =>
            {
                Cfg["update_last"] = DateTime.UtcNow.Ticks.ToString();
                var r = Updater.Latest(m);
                if (r != null && Util.CompareVersions(r.version, Updater.Installed().version) > 0)
                {
                    PendingUpdate = r; PendingUpdateUrl = url;
                    Toast("Disponibile GIMZZY " + r.version + (Updater.Incompatible(r) == null ? "" : " (non compatibile con le nostre modifiche)"));
                }
            }, ex => Log.W("auto update check: " + ex.Message));
        }
        UIElement UpdatesPage()
        {
            var inst = Updater.Installed();
            var url = new TextBox { Text = Cfg["update_url", ""], Width = 520 };
            var result = new StackPanel();
            var prog = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 4) };
            Action<Release, string> showRelease = (r, src) =>
            {
                result.Children.Clear();
                if (r == null) { result.Children.Add(Check(false, "Nessuna versione nel manifest", null, true)); return; }
                bool newer = Util.CompareVersions(r.version, inst.version) > 0;
                var why = Updater.Incompatible(r);
                result.Children.Add(Check(newer && why == null, "Disponibile: " + r.version + (r.date != null ? " del " + r.date : "") + (newer ? "" : " (già aggiornato)"), why ?? (newer ? "Compatibile e verificabile (SHA-256 " + r.sha256.Substring(0, 12) + "…)" : null), !newer));
                if (r.notes != null && r.notes.Count > 0)
                {
                    result.Children.Add(T("Novità", "Body")); foreach (var n in r.notes) result.Children.Add(T("• " + n, "Muted"));
                }
                if (newer && why == null)
                    result.Children.Add(Buttons(Btn("Scarica e installa " + r.version, () =>
                    {
                        if (Run.Running) { Error("Gioco in esecuzione", "Chiudi il gioco prima di aggiornare."); return; }
                        if (pkgBusy || luBusy || fixBusy || GimzzyFix.FixSystem.HasPending(FixHomeOf()) || ports.IsRunning) { Toast("Attendi che il gioco o le altre operazioni finiscano.", "info"); return; }
                        prog.Visibility = Visibility.Visible; prog.Value = 0; prog.Maximum = 100; pkgBusy = true;
                        var report = PkgReporter();
                        Bg(() => { var f = Updater.Download(r, src, p => prog.Dispatcher.BeginInvoke(new Action(() => prog.Value = p)), CancellationToken.None); return Updater.Install(f, r.sha256, r, report); },
                            b => { pkgBusy = false; PkgDone(); prog.Visibility = Visibility.Collapsed; Info("Aggiornamento completato", "GIMZZY " + r.version + " è installato. Backup della versione precedente: " + System.IO.Path.GetFileName(b.BackupDir) + ".\nSono in uso i file e i valori dello ZIP. Salvataggi e cache sono protetti."); Show("updates"); FixAfterUpdate(); },
                            ex => { pkgBusy = false; PkgDone(); prog.Visibility = Visibility.Collapsed; PackageError(ex); });
                    }, true, "")));
            };
            if (PendingUpdate != null) showRelease(PendingUpdate, PendingUpdateUrl);
            long lastTicks; long.TryParse(Cfg["update_last", "0"], out lastTicks);
            var source = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            var st = T("Fonte degli aggiornamenti del motore (facoltativa)", "Body"); st.FontWeight = FontWeights.SemiBold; source.Children.Add(st);
            source.Children.Add(T("Nel sorgente di GIMZZY non è indicata una fonte ufficiale: se chi mantiene la build pubblica un manifest https (formato in UPDATES-FORMAT.txt), inseriscilo qui. Si installano solo versioni con hash SHA-256 corretto e con tutte le modifiche GIMZZY.", "Muted"));
            source.Children.Add(Row("Indirizzo del manifest", null, url));
            source.Children.Add(Row("Controlla automaticamente", "Una volta al giorno, all'apertura del launcher." + (lastTicks > 0 ? " Ultimo controllo: " + new DateTime(lastTicks, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm") + "." : ""), Toggle(Cfg.Flag("update_auto", true), v => Cfg.SetFlag("update_auto", v))));
            source.Children.Add(Buttons(Btn("Salva e controlla ora", () =>
            {
                var u = url.Text.Trim(); Cfg["update_url"] = u;
                if (u.Length == 0) { Toast("Indirizzo rimosso"); return; }
                result.Children.Clear(); result.Children.Add(T("Controllo in corso…", "Muted"));
                Bg(() => Updater.Fetch(u), m => { Cfg["update_last"] = DateTime.UtcNow.Ticks.ToString(); var r = Updater.Latest(m); PendingUpdate = r; PendingUpdateUrl = u; showRelease(r, u); },
                    ex => { result.Children.Clear(); result.Children.Add(Check(false, "Controllo non riuscito", ex.Message)); });
            }, false, "")));

            var bl = new StackPanel();
            var backups = Updater.Backups();
            if (backups.Count == 0) bl.Children.Add(T("Nessun backup. Ne viene creato uno automaticamente prima di ogni aggiornamento.", "Muted"));
            foreach (var b in backups.Take(10))
            {
                var bb = b;
                bl.Children.Add(Row("Versione " + b.version, (DateTime.TryParse(b.date, out var d) ? d.ToString("dd/MM/yyyy HH:mm") : b.date) + " · " + b.reason,
                    Btn("Ripristina", () => Ask("Ripristinare la versione " + bb.version + "?", "La versione attuale viene salvata in un nuovo backup prima del ripristino. Salvataggi, cache e impostazioni non vengono toccati.",
                        ("Ripristina", true, () => Bg(() => { Updater.Restore(bb.dir); return true; }, _ => { Info("Ripristino completato", "È di nuovo installata la versione " + bb.version + "."); Show("updates"); FixAfterUpdate(); }, ex => PackageError(ex))), ("Annulla", false, null)), false, "")));
            }
            var back = Card("Backup e ripristino del motore", "Copie del motore e delle impostazioni sostituite dal pacchetto.", bl,
                Buttons(Btn("Crea backup ora", () => Bg(() => Updater.Backup("manuale"), d => { Toast("Backup creato"); Show("updates"); }), false, ""), Btn("Apri cartella backup", () => Open(P.Backups), false, "")));
            return PageOf("Aggiornamenti", "Gestisci gli aggiornamenti del launcher e le versioni dei motori.", LauncherCard(), EngineCard(source, prog, result), back);
        }

        // ---------- DIAGNOSTICA ----------
        UIElement DiagPage()
        {
            var sys = new StackPanel();
            if (Hw == null) sys.Children.Add(T("Rilevamento dell'hardware…", "Muted"));
            else
            {
                sys.Children.Add(Row("Sistema operativo", null, T(Hw.Os, "Body")));
                sys.Children.Add(Row("Processore", Hw.Cores + " core · " + Hw.Threads + " thread", T(Hw.Cpu, "Body")));
                sys.Children.Add(Row("Memoria di sistema", null, T(Util.Size(Hw.Ram), "Body")));
                foreach (var g in Hw.Gpus)
                    sys.Children.Add(Row(g.Name, "Driver " + g.Driver + (g.Vendor == "NVIDIA" ? " (NVIDIA " + Hw.NvidiaVersion(g.Driver) + ")" : "") + (g.DriverDate != null ? " del " + g.DriverDate : ""), T(g.Vram > 0 ? Util.Size(g.Vram) + " VRAM" : g.Vendor, "Body")));
                sys.Children.Add(Row("Schermo principale", null, T(Hw.ScreenW + " × " + Hw.ScreenH, "Body")));
            }
            var deps = new StackPanel();
            if (Hw != null) foreach (var d in Diag.Dependencies(Hw)) deps.Children.Add(Check(d.ok, d.name, d.detail, !d.name.StartsWith("bin") && !d.name.StartsWith("Windows a")));
            var sugg = new StackPanel();
            var all = Hw == null ? new List<string>() : Diag.Suggestions(Hw, Game);
            var logTips = Runner.Diagnose(Diag.Tail(P.PlayLog, 3000));
            foreach (var t in logTips) sugg.Children.Add(Check(false, "Dal log dell'ultima sessione", t));
            foreach (var s in all) sugg.Children.Add(Check(false, s, null, true));
            if (sugg.Children.Count == 0) sugg.Children.Add(Check(true, "Nessun problema rilevato", null));

            var which = P.PlayLog;
            var logBox = new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Height = 300, TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x08, 0x19)) };
            Action load = () => { logBox.Text = Diag.Tail(which, 400); logBox.ScrollToEnd(); };
            load();
            var logCard = Card("Log", null,
                Row("File", null, Combo(new[] { (P.PlayLog, "play.log (ultima sessione)"), (P.PlayLog + ".prev", "play.log precedente"), (P.LauncherLog, "launcher.log") }, which, v => { which = v; load(); })),
                logBox, Buttons(Btn("Aggiorna", load, false, ""), Btn("Apri cartella log", () => { Directory.CreateDirectory(P.Logs); Open(P.Logs); }, false, "")));

            var engineOut = new StackPanel();
            var engine = Card("Motore", "Controlli eseguiti dal motore stesso.", engineOut,
                Buttons(Btn("Controlla percorsi e configurazione", () =>
                {
                    engineOut.Children.Clear(); engineOut.Children.Add(T("Esecuzione di larp config…", "Muted"));
                    var env = Runner.BuildEnv(Cfg, Options.Load(), null);
                    if (Game.Ok) env["LARP_GAME_DIR"] = Game.Dir;
                    Bg(() => Runner.RunTool(new[] { "config" }, env, 30000), r =>
                    {
                        engineOut.Children.Clear();
                        engineOut.Children.Add(Check(r.code == 0, r.code == 0 ? "Configurazione del motore valida" : "Il motore segnala un problema (codice " + r.code + ")", Regex.Replace(r.output, @"\x1b\[[0-9;]*m", "").Trim()));
                    });
                }, true, "")));

            var export = Card("Report diagnostico", "Un file di testo con sistema, dipendenze, impostazioni e log; i percorsi personali sono sostituiti.",
                Buttons(Btn("Esporta report", () =>
                {
                    Bg(() =>
                    {
                        Directory.CreateDirectory(P.Reports);
                        var hw = Hw ?? Hw.Read();
                        var f = System.IO.Path.Combine(P.Reports, "report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                        File.WriteAllText(f, Diag.Report(hw, Game, Cfg), new UTF8Encoding(true));
                        return f;
                    }, f => { Toast("Report esportato"); Process.Start("explorer.exe", "/select,\"" + f + "\""); });
                }, true, "")));
            return PageOf("Diagnostica", "Hardware, driver, dipendenze, log ed errori di avvio.", Card("Sistema", null, sys), Card("Dipendenze", null, deps), Card("Suggerimenti", null, sugg), logCard, engine, export);
        }

        // ---------- IMPOSTAZIONI GENERALI ----------
        UIElement GeneralPage()
        {
            var nvState = T("", "Muted");
            bool hasNv = File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
            Action<string> nv = mode =>
            {
                var ps1 = System.IO.Path.Combine(P.Bin, "nvidia-profile.ps1");
                if (!File.Exists(ps1)) { Error("Script mancante", "bin\\nvidia-profile.ps1 non trovato."); return; }
                var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"" + (mode == "remove" ? " -Remove" : ""))
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = P.Root };
                try
                {
                    var p = Process.Start(psi);
                    Bg(() => { p.WaitForExit(); return p.ExitCode; }, code =>
                    {
                        if (code == 0) { if (mode == "remove") File.Delete(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt")); else File.WriteAllText(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt"), "applied " + DateTime.Now.ToString("s")); }
                        Info("Profilo NVIDIA", code == 0 ? (mode == "remove" ? "Impostazione rimossa." : "Impostazione 0x001abc0f applicata a larp.exe.") : "Il driver ha restituito il codice " + code + ".");
                        Show("general");
                    });
                }
                catch (System.ComponentModel.Win32Exception) { Toast("Operazione annullata: servono i permessi di amministratore"); }
            };
            nvState.Text = !hasNv ? "Driver NVIDIA non presente: non necessario." : File.Exists(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt")) ? "Applicato da questo launcher." : "Non applicato.";
            var behaviour = Card("Comportamento", null,
                Row("Animazioni", "Transizioni e sfondo animato. Spente: meno uso di CPU e GPU.", Toggle(Cfg.Flag("animations", true), v => { Cfg.SetFlag("animations", v); if (v) Ambient(); else StopAmbient(); })),
                Row("Controlla aggiornamenti all'apertura", "Cerca una nuova versione del pacchetto ogni volta che apri il launcher.", Toggle(Cfg.Flag("update_auto", true), v => Cfg.SetFlag("update_auto", v))),
                Row("Lingua", "Lingua dell'interfaccia del launcher.", T("Italiano", "Body")),
                Row("Larghezza del menu laterale", "Trascina il bordo destro del menu; doppio clic sul bordo per adattarla ai titoli.", Btn("Adatta ai titoli", () => { Cfg["sidebar_width"] = ""; FitSidebar(); }, false, "")));
            var nvCard = Advanced("Profilo driver NVIDIA", "Impostazione del driver 0x001abc0f per larp.exe, indicata dagli autori di GIMZZY contro i crash. Richiede i permessi di amministratore; nessuna finestra di console viene mostrata.",
                nvState, Buttons(Btn("Applica", () => nv("apply"), true, ""), Btn("Rimuovi", () => nv("remove"), false)));
            if (!hasNv) nvCard.IsEnabled = false;
            var folders = Advanced("Cartelle e ripristino", "Tutte relative alla cartella del launcher: il pacchetto funziona anche spostato su un altro disco.",
                Row("Pacchetto", P.Root, Btn("Apri", () => Open(P.Root), false, "")),
                Row("Dati utente", "Salvataggi, impostazioni, log, backup", Btn("Apri", () => Open(P.UserData), false, "")),
                Row("Ripristina le impostazioni del launcher", "Percorsi e scelte del launcher tornano ai valori iniziali. Salvataggi e cache restano.", Btn("Ripristina", () => Ask("Ripristinare le impostazioni del launcher?", "Verrà eliminato UserData\\launcher.ini.", ("Ripristina", true, () => { File.Delete(P.LauncherIni); Cfg = new Config(); Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe); Show("general"); Toast("Impostazioni ripristinate"); }), ("Annulla", false, null)))));
            return PageOf("Impostazioni generali", "Comportamento del launcher. Driver, cartelle e ripristino sono tra le opzioni avanzate.", behaviour, Wide(nvCard), Wide(folders));
        }

        // ---------- testing aid: render each page to an image ----------
        public void RenderAll(string outDir, int w, int h)
        {
            Directory.CreateDirectory(outDir);
            W.Width = w; W.Height = h; W.UpdateLayout(); HideSplash();
            foreach (var p in Pages)
            {
                Show(p.key);
                Pump(); Thread.Sleep(150); Pump();
                if (p.key == "graphics" || p.key == "home" || p.key == "diag" || p.key == "fixes" || p.key == "saves" || p.key == "input") { Thread.Sleep(1500); Pump(); }
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)W.ActualWidth, (int)W.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render((Visual)W.Content);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = File.Create(System.IO.Path.Combine(outDir, w + "x" + h + "-" + p.key + ".png"))) enc.Save(f);
                // the whole scrolling page as well, to check what is below the fold
                var sv = pageHost.Children.OfType<UIElement>().SelectMany(c => new[] { c }.Concat(Descendants(c))).OfType<ScrollViewer>().FirstOrDefault();
                if (sv != null && sv.Content is FrameworkElement ce && sv.ExtentHeight > sv.ViewportHeight + 4)
                {
                    int fw = (int)Math.Ceiling(ce.ActualWidth), fh = (int)Math.Ceiling(ce.ActualHeight);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x0E, 0x22)), null, new Rect(0, 0, fw, fh));
                        dc.DrawRectangle(new VisualBrush(ce) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, fw, fh));
                    }
                    var full = new System.Windows.Media.Imaging.RenderTargetBitmap(fw, fh, 96, 96, PixelFormats.Pbgra32); full.Render(dv);
                    var enc2 = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc2.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(full));
                    using (var f = File.Create(System.IO.Path.Combine(outDir, w + "x" + h + "-" + p.key + "-full.png"))) enc2.Save(f);
                }
            }
            Action<string> snap = name =>
            {
                Pump(); Thread.Sleep(400); Pump();
                var rb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)W.ActualWidth, (int)W.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rb.Render((Visual)W.Content);
                var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rb));
                using (var f = File.Create(System.IO.Path.Combine(outDir, w + "x" + h + "-" + name + ".png"))) en.Save(f);
            };
            searchBox.Text = "dlss"; RunSearch(); snap("search-dlss");
            searchBox.Text = "salvataggi backup"; RunSearch(); snap("search-salvataggi");
            searchBox.Text = ""; Show("home"); Pump();
            HomeLayoutDialog(); snap("dialog-layout"); CloseDialog();
            AskStyled("Arresto forzato", "Prova di rendering della finestra di conferma con testo lungo che deve andare a capo senza essere troncato. Vengono chiusi solo i processi avviati da questo launcher per il gioco.", ("Termina subito", "DangerButton", null), ("Annulla", "BaseButton", null));
            snap("dialog-confirm"); CloseDialog(); Pump();

        }
        static void Pump()
        {
            for (int i = 0; i < 6; i++)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(40);
            }
        }
    }
}
