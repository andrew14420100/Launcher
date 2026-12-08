// GIMZZY Launcher (unofficial) - the 2.0 shell: rail, glass panels, page frame with sections and details, Home, notifications, session summary.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using GimzzyFix;
using Path = System.IO.Path;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // pages in the rail, in three groups; custom and about open from the tabs of the launcher's settings
        static readonly string[] RailGroups = { "GIOCO", "GESTIONE", "SISTEMA" };
        static readonly HashSet<string> LauncherPages = new HashSet<string> { "general", "custom", "about" };
        static string RailKey(string key) { return LauncherPages.Contains(key) ? "general" : key; }

        // what each page points to in "Vedi anche"
        static readonly Dictionary<string, string[]> Related = new Dictionary<string, string[]>
        {
            { "graphics", new[] { "play", "cache", "diag" } }, { "input", new[] { "fixes", "play" } }, { "play", new[] { "graphics", "saves", "cache" } },
            { "updates", new[] { "fixes", "files", "about" } }, { "files", new[] { "saves", "updates", "diag" } }, { "fixes", new[] { "updates", "files", "input" } },
            { "cache", new[] { "graphics", "files" } }, { "saves", new[] { "files", "play" } }, { "diag", new[] { "files", "cache", "updates" } },
            { "general", new[] { "custom", "updates" } }, { "custom", new[] { "general", "about" } }, { "about", new[] { "general", "updates" } },
        };

        // =====================================================================================================
        // rail
        // =====================================================================================================
        readonly List<(TextBlock label, Border icon, RadioButton item)> railItems = new List<(TextBlock, Border, RadioButton)>();
        readonly List<FrameworkElement> railGroupLabels = new List<FrameworkElement>();
        bool compactRail;
        void BuildRail()
        {
            foreach (var group in RailGroups)
            {
                var gl = new TextBlock { Text = group, Style = (Style)W.FindResource("GroupLabel") };
                railGroupLabels.Add(gl); nav.Children.Add(gl);
                foreach (var p in Pages.Where(x => x.group == group))
                {
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(9), Background = Brushes.Transparent,
                        Child = new TextBlock { Text = p.glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                    g.Children.Add(icon);
                    var lbl = new TextBlock { Text = p.label, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                    Grid.SetColumn(lbl, 1); g.Children.Add(lbl);
                    var rb = new RadioButton { Content = g, Style = (Style)W.FindResource("RailItem"), GroupName = "nav", Tag = p.key };
                    AutomationProps(rb, p.label);
                    string key = p.key;
                    rb.Click += (s, e) => Show(key);
                    rb.Checked += (s, e) => icon.Background = (Brush)W.FindResource("SunsetBrush");
                    rb.Unchecked += (s, e) => icon.Background = Brushes.Transparent;
                    navButtons[p.key] = rb; nav.Children.Add(rb);
                    railItems.Add((lbl, icon, rb));
                }
            }
            ((ContentControl)W.FindName("RailPlay")).Content = RailPlay();
            ((FrameworkElement)W.FindName("RailState")).MouseLeftButtonUp += (s, e) => Show(Run.State == RunState.Ready ? "home" : "play");
            W.SizeChanged += (s, e) => FitChrome();
            FitChrome();
        }
        static void AutomationProps(FrameworkElement e, string name) { System.Windows.Automation.AutomationProperties.SetName(e, name); }

        // The window decides how much room the rail and the search take: narrow windows keep the icons only.
        void FitChrome()
        {
            double w = W.ActualWidth > 0 ? W.ActualWidth : W.Width;
            bool compact = w < 1180;
            var search = (Border)W.FindName("SearchWrap");
            search.Width = w < 1180 ? 300 : w < 1500 ? 400 : 460;
            ((TextBlock)W.FindName("SearchHint")).Text = w < 1500 ? "Cerca un'impostazione o una pagina" : "Cerca un'impostazione, una pagina o un'azione";
            ((TextBlock)W.FindName("TopTitle")).Visibility = w < 1100 ? Visibility.Collapsed : Visibility.Visible;
            if (compact == compactRail && sideCol.Width.Value > 0) return;
            compactRail = compact;
            sideCol.Width = new GridLength(compact ? 84 : 250);
            foreach (var r in railItems)
            {
                r.label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                r.item.ToolTip = compact ? (object)r.label.Text : null;
                r.item.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            }
            foreach (var gl in railGroupLabels) { gl.Visibility = Visibility.Visible; ((TextBlock)gl).Text = compact ? "" : RailGroups[railGroupLabels.IndexOf(gl)]; gl.Margin = compact ? new Thickness(0, 6, 0, 4) : new Thickness(24, 14, 12, 6); }
            ((TextBlock)W.FindName("SideName")).Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)W.FindName("SideSub")).Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)W.FindName("Brand")).Margin = new Thickness(compact ? 29 : 22, 0, 0, 0);
            ((FrameworkElement)W.FindName("StatusText")).Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)W.FindName("StatusRight")).Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)W.FindName("RailState")).HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            ((FrameworkElement)W.FindName("RailState")).Margin = compact ? new Thickness(0, 0, 0, 10) : new Thickness(8, 0, 4, 10);
            ((FrameworkElement)W.FindName("RailFoot")).Margin = compact ? new Thickness(9, 6, 9, 12) : new Thickness(12, 6, 12, 12);
            ((ContentControl)W.FindName("RailPlay")).Content = RailPlay();
        }

        // GIOCA in the rail: the same action as on the Home, on every page.
        FrameworkElement RailPlay()
        {
            var btn = new Button { Style = (Style)W.FindResource("PlayButton"), MinHeight = compactRail ? 52 : 50, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (compactRail) btn.Width = 52;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var icon = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { FontFamily = (FontFamily)W.FindResource("Display"), FontSize = 15, FontWeight = FontWeights.Black, Foreground = Brushes.White, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(icon); if (!compactRail) sp.Children.Add(text);
            btn.Content = sp;
            btn.Click += (s, e) =>
            {
                switch (Run.State)
                {
                    case RunState.Starting: case RunState.Compiling: case RunState.Running: AskStop(); break;
                    case RunState.Stopping: break;
                    default: Run.Acknowledge(); Launch(); break;
                }
            };
            RegisterRunView(btn, () =>
            {
                var st = Run.State; bool active = Run.Running && st != RunState.Stopping;
                btn.Background = st == RunState.Ready || st == RunState.Stopped ? (Brush)W.FindResource("SunsetBrush") : st == RunState.Stopping ? BusyBrush : active ? StopBrush : FailBrush;
                text.Text = active ? "ARRESTA" : st == RunState.Stopping ? "CHIUSURA…" : "GIOCA";
                icon.Text = active ? "" : st == RunState.Stopping ? "" : "";
                btn.IsEnabled = st != RunState.Stopping;
                btn.ToolTip = active ? "Chiusura sicura del gioco" : compactRail ? "Gioca" : null;
            });
            return btn;
        }

        // =====================================================================================================
        // glass: a soft, tinted copy of the background behind every panel, taken once per size or picture
        // =====================================================================================================
        readonly List<Border> glassPanels = new List<Border>();
        BitmapSource glassSnap; bool glassPending, glassPlacePending;
        bool GlassOn => Cfg["material", "vetro"] != "opaco";
        void Glass(Border b)
        {
            if (!GlassOn) { if (Cfg["material", "vetro"] == "opaco") b.Background = (Brush)W.FindResource("CardSolid"); return; }
            b.Loaded += (s, e) => { if (!glassPanels.Contains(b)) glassPanels.Add(b); PlaceGlassSoon(); };
            b.Unloaded += (s, e) => glassPanels.Remove(b);
        }
        void SetupGlass()
        {
            var side = (Border)W.FindName("Sidebar"); Glass(side);
            if (!GlassOn && Cfg["material", "vetro"] == "opaco") side.Background = (Brush)W.FindResource("CardSolid");
            W.SizeChanged += (s, e) => RefreshGlassSoon(120);
            W.LayoutUpdated += (s, e) => PlaceGlassSoon();
        }
        void RefreshGlassSoon(int ms)
        {
            if (!GlassOn || glassPending) return; glassPending = true;
            var t = new DispatcherTimer(DispatcherPriority.Background, W.Dispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); glassPending = false; RefreshGlass(); };
            t.Start();
        }
        void RefreshGlass()
        {
            try
            {
                var bd = (FrameworkElement)W.FindName("Backdrop");
                double w = rootGrid.ActualWidth, h = rootGrid.ActualHeight; if (w < 10 || h < 10) return;
                int sw = Math.Max(48, (int)(w / 6)), sh = Math.Max(32, (int)(h / 6));
                var host = new Grid { Width = sw, Height = sh, ClipToBounds = true };
                host.Children.Add(new Rectangle { Fill = new VisualBrush(bd) { Stretch = Stretch.Fill }, Margin = new Thickness(-6), Effect = new BlurEffect { Radius = 7, KernelType = KernelType.Gaussian } });
                host.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0xA8, 0x14, 0x0D, 0x22)) });
                host.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0x14, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90) });
                host.Measure(new Size(sw, sh)); host.Arrange(new Rect(0, 0, sw, sh));
                var rtb = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32); rtb.Render(host); rtb.Freeze();
                glassSnap = rtb;
                foreach (var b in glassPanels) b.Background = null;
                PlaceGlass();
            }
            catch (Exception e) { Log.W("glass: " + e.Message); }
        }
        void PlaceGlassSoon()
        {
            if (glassPlacePending || glassSnap == null) return; glassPlacePending = true;
            W.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => { glassPlacePending = false; PlaceGlass(); }));
        }
        void PlaceGlass()
        {
            if (glassSnap == null) return;
            double w = rootGrid.ActualWidth, h = rootGrid.ActualHeight; if (w < 10) return;
            foreach (var b in glassPanels.ToList())
            {
                if (!b.IsVisible || b.ActualWidth < 1) continue;
                Rect r;
                try { r = b.TransformToAncestor(rootGrid).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight)); } catch { continue; }
                var vb = new Rect(r.X / w, r.Y / h, Math.Max(0.001, r.Width / w), Math.Max(0.001, r.Height / h));
                var ib = b.Background as ImageBrush;
                if (ib == null || ib.IsFrozen || ib.ImageSource != glassSnap) { ib = new ImageBrush(glassSnap) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox }; b.Background = ib; }
                if (ib.Viewbox != vb) ib.Viewbox = vb;
            }
        }

        // =====================================================================================================
        // page frame: title, sections strip, cards, details panel (beside the cards, or below them when room is short)
        // =====================================================================================================
        UIElement PageFrame(string key, string title, string sub, UIElement[] items)
        {
            var cards = items.Where(i => i != null).ToList();
            var content = new StackPanel { Margin = new Thickness(0, 2, 6, 24) };
            var head = T(title, "H1", 34); head.Margin = new Thickness(2, 4, 0, 0); content.Children.Add(head);
            if (!string.IsNullOrEmpty(sub)) { var s = T(sub, "Muted", 14); s.Margin = new Thickness(2, 6, 0, 0); s.MaxWidth = 820; s.HorizontalAlignment = HorizontalAlignment.Left; content.Children.Add(s); }

            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
            // sections: the page's cards (or, in the launcher's settings, its three pages)
            var sections = cards.OfType<FrameworkElement>().Where(c => c.Tag is CardInfo).ToList();
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            var tabs = new List<(RadioButton tab, FrameworkElement card)>();
            if (LauncherPages.Contains(key))
                foreach (var k in new[] { ("general", "Generali"), ("custom", "Personalizzazione"), ("about", "Informazioni") })
                {
                    var tab = new RadioButton { Content = k.Item2, Style = (Style)W.FindResource("TabItem"), GroupName = "tabs-" + key, IsChecked = k.Item1 == key };
                    var kk = k.Item1; tab.Click += (s, e) => Show(kk); strip.Children.Add(tab);
                }
            else if (sections.Count > 1)
                foreach (var c in sections)
                {
                    var info = (CardInfo)c.Tag; var cc = c;
                    var tab = new RadioButton { Content = info.Title, Style = (Style)W.FindResource("TabItem"), GroupName = "tabs-" + key, IsChecked = tabs.Count == 0 };
                    tab.Click += (s, e) => ScrollToCard(sv, cc);
                    strip.Children.Add(tab); tabs.Add((tab, c));
                }
            if (strip.Children.Count > 0)
            {
                var bar = new Border { Style = (Style)W.FindResource("Glass"), CornerRadius = new CornerRadius(18), Padding = new Thickness(4), Margin = new Thickness(0, 18, 0, 18), HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } };
                // a hidden bar: the wheel moves the strip sideways when it does not fit, and the lit tab is kept in view
                var tsv = (ScrollViewer)bar.Child;
                tsv.PreviewMouseWheel += (s, e) => { if (tsv.ScrollableWidth <= 0) return; tsv.ScrollToHorizontalOffset(tsv.HorizontalOffset - e.Delta * 0.6); e.Handled = true; };
                foreach (var t in tabs) { var tb = t.tab; tb.Checked += (s, e) => tb.BringIntoView(); }
                Glass(bar); content.Children.Add(bar);
            }
            else content.Children.Add(new Border { Height = 20 });

            var m = new Masonry { ColumnWidth = 540, MaxColumns = 2 };
            foreach (var c in cards) m.Children.Add(c);
            content.Children.Add(m);
            var below = new ContentControl { Focusable = false };
            content.Children.Add(below);
            sv.Content = content;

            // the section being read is lit in the strip
            if (tabs.Count > 1)
                sv.ScrollChanged += (s, e) =>
                {
                    if (e.VerticalChange == 0 && e.ExtentHeightChange == 0) return;
                    RadioButton on = tabs[0].tab;
                    if (sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 4) on = tabs.Last().tab;
                    else foreach (var t in tabs) { if (!t.card.IsVisible) continue; try { var y = t.card.TransformToAncestor(sv).Transform(new Point(0, 0)).Y; if (y < 140) on = t.tab; } catch { } }
                    if (on.IsChecked != true) on.IsChecked = true;
                };

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var side = new ColumnDefinition { Width = GridLength.Auto }; root.ColumnDefinitions.Add(side);
            root.Children.Add(sv);
            int rows = cards.Sum(c => Descendants(c).Count(d => d is FrameworkElement f && f.Tag is RowInfo));
            var insp = Inspector(key, title, sub, sections.Count, rows, cards);
            if (insp != null)
            {
                bool beside = false; bool first = true;
                Action place = () =>
                {
                    double w = root.ActualWidth, h = W.ActualHeight;
                    bool b = w >= 1080 && h >= 820;
                    if (b == beside && !first) return; first = false; beside = b;
                    if (insp.Parent is Panel pp) pp.Children.Remove(insp); else if (insp.Parent is ContentControl cc) cc.Content = null;
                    if (b) { Grid.SetColumn(insp, 1); insp.Margin = new Thickness(18, 0, 0, 0); insp.VerticalAlignment = VerticalAlignment.Stretch; root.Children.Add(insp); }
                    else { insp.Margin = new Thickness(0, 4, 0, 0); insp.VerticalAlignment = VerticalAlignment.Top; below.Content = insp; }
                    SetInspectorMode(insp, b);
                };
                root.SizeChanged += (s, e) => place();
                root.Loaded += (s, e) => place();
            }
            return root;
        }
        void ScrollToCard(ScrollViewer sv, FrameworkElement card)
        {
            try
            {
                var y = card.TransformToAncestor((Visual)sv.Content).Transform(new Point(0, 0)).Y;
                double target = Math.Max(0, y - 12);
                if (!Cfg.Flag("animations", true)) { sv.ScrollToVerticalOffset(target); return; }
                double from = sv.VerticalOffset; var start = DateTime.Now; var t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
                t.Tick += (s, e) => { double k = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 320); double ease = 1 - Math.Pow(1 - k, 3); sv.ScrollToVerticalOffset(from + (target - from) * ease); if (k >= 1) t.Stop(); };
                t.Start();
            }
            catch { card.BringIntoView(); }
        }

        // The details panel: what the page holds, the setting under the pointer, where to go next.
        Border Inspector(string key, string title, string sub, int sections, int rows, List<UIElement> cards)
        {
            if (key == "home" || key == "search") return null;
            var body = new StackPanel { Margin = new Thickness(22, 18, 22, 22) };
            var eyebrow = T("IN QUESTA PAGINA", "Eyebrow"); body.Children.Add(eyebrow);
            var t = T(title, "H2", 19); t.Margin = new Thickness(0, 6, 0, 2); body.Children.Add(t);
            var facts = new List<string>(); if (sections > 1) facts.Add(sections + " sezioni"); if (rows > 0) facts.Add(rows + (rows == 1 ? " opzione" : " opzioni"));
            if (facts.Count > 0) { var f = T(string.Join(" · ", facts), "Muted", 12.5); f.Margin = new Thickness(0, 0, 0, 10); body.Children.Add(f); }

            // the setting the pointer is on: its full explanation, without opening anything
            var hoverBox = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), BorderThickness = new Thickness(1), Padding = new Thickness(14, 12, 14, 13), Margin = new Thickness(0, 4, 0, 14) };
            var hs = new StackPanel(); var hk = T("IMPOSTAZIONE", "Eyebrow"); var hl = T("", "Body"); hl.FontWeight = FontWeights.SemiBold; hl.Margin = new Thickness(0, 4, 0, 3); var hh = T("", "Muted");
            hs.Children.Add(hk); hs.Children.Add(hl); hs.Children.Add(hh); hoverBox.Child = hs;
            var hint = T(rows > 0 ? "Passa con il puntatore su un'impostazione: qui ne trovi la spiegazione completa." : (sub ?? ""), "Muted"); hint.Margin = new Thickness(0, 2, 0, 14);
            body.Children.Add(hint); body.Children.Add(hoverBox); hoverBox.Visibility = Visibility.Collapsed;
            foreach (var c in cards)
                foreach (var r in Descendants(c).OfType<FrameworkElement>().Where(f => f.Tag is RowInfo).ToList())
                {
                    var info = (RowInfo)r.Tag; if (string.IsNullOrWhiteSpace(info.Label)) continue;
                    r.MouseEnter += (s, e) =>
                    {
                        hl.Text = info.Label; hh.Text = string.IsNullOrWhiteSpace(info.Help) ? "Nessuna descrizione aggiuntiva." : info.Help;
                        hoverBox.Visibility = Visibility.Visible; hint.Visibility = Visibility.Collapsed;
                    };
                }

            string[] rel;
            if (Related.TryGetValue(key, out rel))
            {
                var rk = T("VEDI ANCHE", "Eyebrow"); rk.Margin = new Thickness(0, 6, 0, 6); body.Children.Add(rk);
                foreach (var r in rel)
                {
                    var p = Pages.FirstOrDefault(x => x.key == r); if (p.key == null) continue;
                    var row = new Button { Style = (Style)W.FindResource("GhostButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(-8, 0, -8, 2), Padding = new Thickness(10, 8, 10, 8) };
                    var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.Children.Add(new TextBlock { Text = p.glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
                    var l = new TextBlock { Text = p.label, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(l, 1); g.Children.Add(l);
                    var ch = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(ch, 2); g.Children.Add(ch);
                    row.Content = g; var rr = r; row.Click += (s, e) => Show(rr);
                    body.Children.Add(row);
                }
            }

            var panel = new Border { Style = (Style)W.FindResource("Glass"), CornerRadius = new CornerRadius(24) };
            var toggle = new Button { Style = (Style)W.FindResource("GhostButton"), MinHeight = 30, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 12, 12, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, FontSize = 12 };
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            var grid = new Grid(); grid.Children.Add(scroll); grid.Children.Add(toggle);
            panel.Child = grid;
            panel.Tag = new InspectorParts { Toggle = toggle, Body = scroll };
            toggle.Click += (s, e) => { Cfg.SetFlag("inspector", !Cfg.Flag("inspector", true)); SetInspectorMode(panel, true); };
            Glass(panel);
            return panel;
        }
        class InspectorParts { public Button Toggle; public ScrollViewer Body; }
        void SetInspectorMode(Border panel, bool beside)
        {
            var parts = (InspectorParts)panel.Tag;
            bool open = !beside || Cfg.Flag("inspector", true);
            parts.Toggle.Visibility = beside ? Visibility.Visible : Visibility.Collapsed;
            parts.Toggle.Content = open ? "Nascondi" : "";
            parts.Toggle.FontFamily = open ? (FontFamily)W.FindResource("Display") : new FontFamily("Segoe MDL2 Assets");
            parts.Toggle.ToolTip = open ? "Nascondi i dettagli" : "Mostra i dettagli";
            parts.Toggle.HorizontalAlignment = open ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            parts.Toggle.Margin = open ? new Thickness(0, 12, 12, 0) : new Thickness(0, 12, 0, 0);
            parts.Body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            double target = beside ? (open ? Math.Max(300, Math.Min(380, W.ActualWidth * 0.21)) : 52) : double.NaN;
            if (beside && Cfg.Flag("animations", true) && !double.IsNaN(panel.ActualWidth) && panel.ActualWidth > 0 && Math.Abs(panel.ActualWidth - target) > 2)
            {
                var a = new DoubleAnimation(panel.ActualWidth, target, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                a.Completed += (s, e) => { panel.BeginAnimation(FrameworkElement.WidthProperty, null); panel.Width = target; };
                panel.BeginAnimation(FrameworkElement.WidthProperty, a);
            }
            else { panel.BeginAnimation(FrameworkElement.WidthProperty, null); panel.Width = target; }
        }

        // =====================================================================================================
        // Home: the game, its state and GIOCA; status and recent things beside it, or below in a small window
        // =====================================================================================================
        UIElement HomePage()
        {
            var root = new Grid();
            var hero = HomeHero();
            var side = HomeSide();
            bool? wide = null;
            Action place = () =>
            {
                double w = root.ActualWidth, h = root.ActualHeight; if (w <= 0) return;
                bool b = w >= 1040 && h >= 640;
                if (wide == b) return; wide = b;
                root.Children.Clear(); root.ColumnDefinitions.Clear();
                if (hero.Parent is Panel hp) hp.Children.Remove(hero);
                if (side.Parent is Panel sp) sp.Children.Remove(side);
                if (b)
                {
                    root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Min(440, Math.Max(360, w * 0.3))) });
                    hero.Margin = new Thickness(12, 0, 24, 8); root.Children.Add(hero);
                    var sideScroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Bottom, Focusable = false };
                    side.Columns = 1; Grid.SetColumn(sideScroll, 1); root.Children.Add(sideScroll);
                }
                else
                {
                    var stack = new StackPanel();
                    var heroHost = new Grid { MinHeight = Math.Max(420, h - 8) }; hero.Margin = new Thickness(8, 0, 8, 24); heroHost.Children.Add(hero);
                    stack.Children.Add(heroHost);
                    side.Columns = w >= 720 ? 2 : 1; stack.Children.Add(side);
                    root.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly });
                }
            };
            root.SizeChanged += (s, e) => place();
            return root;
        }
        FrameworkElement HomeHero()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 760 };
            double vh = Math.Max(560, ViewH);
            var logoPath = Custom.ImagePath("logo");
            var name = Custom.IsSet("game_name") ? Custom.Get("game_name") : Game.Ok ? (Game.Title ?? Custom.LauncherName) : Custom.LauncherName;
            if (logoPath != null)
            {
                var img = new Image { Source = Pic(logoPath, 640), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = Math.Round(Math.Max(110, Math.Min(220, vh * 0.24))), MaxWidth = 460, Margin = new Thickness(0, 0, 0, 18) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                sp.Children.Add(img);
            }
            else
            {
                var n = new TextBlock { Text = name, FontFamily = (FontFamily)W.FindResource("Display"), FontSize = Math.Round(Math.Max(38, Math.Min(64, vh * 0.07))), FontWeight = FontWeights.Black, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
                sp.Children.Add(n);
            }
            var headline = new TextBlock { FontFamily = (FontFamily)W.FindResource("Display"), FontSize = Math.Round(Math.Max(26, Math.Min(40, vh * 0.045))), FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
            var line = T("", "Muted", 14); line.Margin = new Thickness(0, 6, 0, 22); line.Foreground = new SolidColorBrush(Color.FromRgb(0xCF, 0xC5, 0xE2));
            sp.Children.Add(headline); sp.Children.Add(line);
            RegisterRunView(headline, () =>
            {
                var st = Run.State;
                headline.Text = st == RunState.Ready ? (Game.Ok ? "Pronto per giocare" : "Manca la cartella del gioco") : Run.LabelNow(st);
                line.Text = st == RunState.Ready ? (Game.Ok ? LastSessionLine() : Game.Problem) : RunLine();
            });
            var playRow = new WrapPanel();
            var play = PlayControl(vh < 760 ? 280 : 320, vh < 760 ? 64 : 74);
            playRow.Children.Add(play);
            sp.Children.Add(playRow);

            // facts about the next start: each opens the setting it names
            var chips = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            Action<string, Action> chip = (text, go) => { var b = new Button { Style = (Style)W.FindResource("FactChip"), Content = text }; b.Click += (s, e) => go(); chips.Children.Add(b); };
            chip(Cfg["console", "series-x"] == "series-s" ? "Xbox Series S" : "Xbox Series X", () => GoTo("play", "Console emulata"));
            chip(Resolution == "default" ? "Risoluzione del gioco" : Resolution.Replace("x", " × "), () => GoTo("graphics", "Risoluzione"));
            chip(Cfg.Flag("intro", true) ? "Con filmato iniziale" : "Senza filmato iniziale", () => GoTo("play", "Filmato introduttivo"));
            var after = Cfg["after_launch", "minimize"];
            chip(after == "minimize" ? "Poi riduci a icona" : after == "close" ? "Poi chiudi il launcher" : "Poi resta aperto", () => GoTo("play", "Dopo l'avvio"));
            sp.Children.Add(chips);
            return sp;
        }
        string LastSessionLine()
        {
            DateTime end; double secs;
            if (DateTime.TryParse(Cfg["last_session_end", ""], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out end)
                && double.TryParse(Cfg["last_session_secs", ""], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs))
            {
                var day = end.Date == DateTime.Today ? "oggi" : end.Date == DateTime.Today.AddDays(-1) ? "ieri" : end.ToString("d MMMM", new System.Globalization.CultureInfo("it-IT"));
                return "Ultima sessione " + day + " alle " + end.ToString("HH:mm") + ", " + Fmt(TimeSpan.FromSeconds(secs));
            }
            return LaunchSummary();
        }

        UniformGrid HomeSide()
        {
            var grid = new UniformGrid { Columns = 1, VerticalAlignment = VerticalAlignment.Bottom };
            grid.Children.Add(StatusCard());
            var inst = Updater.Installed();
            var save = HomeTile("Ultimo salvataggio", "…", Saves.ActiveProfile, () => Show("saves"));
            var title = Saves.TitleOf(Game);
            Bg(() => Saves.LastSave(title), d => { ((TextBlock)save.Tag).Text = d == null ? "Nessuno" : d.Value.Date == DateTime.Today ? "Oggi alle " + d.Value.ToString("HH:mm") : d.Value.ToString("dd/MM HH:mm"); });
            bool launcherNew = luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting);
            var upd = HomeTile("Aggiornamenti", launcherNew ? "Launcher " + luAvail.Version : PendingUpdate != null ? "Motore " + PendingUpdate.version : "Aggiornato",
                launcherNew ? "Nuova versione del launcher: apri per installarla" : PendingUpdate != null ? "Nuova build del motore GIMZZY disponibile" : "Launcher " + AppInfo.LauncherVersion + " · motore " + inst.version, () => Show("updates"));
            var pair = new UniformGrid { Columns = 2, Margin = new Thickness(0) };
            pair.Children.Add(save); pair.Children.Add(upd);
            grid.Children.Add(pair);
            return grid;
        }
        Border HomeTile(string title, string value, string sub, Action click)
        {
            var sp = new StackPanel();
            sp.Children.Add(T(title.ToUpperInvariant(), "Eyebrow"));
            var v = new TextBlock { Text = value, FontFamily = (FontFamily)W.FindResource("Display"), FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 3), TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(v);
            sp.Children.Add(T(sub ?? "", "Muted", 12));
            var b = new Border { Style = (Style)W.FindResource("Card"), Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(18, 15, 18, 15), Child = sp, Cursor = Cursors.Hand, Tag = v };
            Glass(b);
            b.MouseLeftButtonUp += (s, e) => click();
            Lift(b);
            pairGap(b);
            return b;
        }
        static void pairGap(Border b) { b.Margin = new Thickness(0, 0, 7, 14); b.Loaded += (s, e) => { if (b.Parent is UniformGrid ug && ug.Children.IndexOf(b) == ug.Columns - 1) b.Margin = new Thickness(7, 0, 0, 14); }; }
        // a quiet response to the pointer on anything clickable that is not a button
        void Lift(Border b)
        {
            var normal = b.BorderBrush;
            b.MouseEnter += (s, e) => b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, Primary.R, Primary.G, Primary.B));
            b.MouseLeave += (s, e) => b.BorderBrush = normal;
        }

        // Stato: the few things that decide whether the game starts well, each opening its page.
        Border StatusCard()
        {
            var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var head = new Grid();
            var ht = T("Stato", "H2", 16); ht.Margin = new Thickness(0); head.Children.Add(ht);
            var summary = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(summary);
            var card = new Border { Style = (Style)W.FindResource("Card"), Padding = new Thickness(20, 16, 20, 12), Margin = new Thickness(0, 0, 0, 14) };
            card.Child = new StackPanel { Children = { head, list } };
            Glass(card);
            var items = new List<(string label, string detail, string kind, string page)>();
            Action draw = () =>
            {
                list.Children.Clear();
                foreach (var i in items)
                {
                    var ii = i;
                    var row = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(-8, 0, -8, 0) };
                    var hover = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent }; row.Children.Add(hover);
                    var g = new Grid { Margin = new Thickness(8, 7, 8, 7) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var dot = new Ellipse { Width = 8, Height = 8, Fill = ii.kind == "ok" ? Ok : ii.kind == "warn" ? Warn : ii.kind == "err" ? Err : Muted, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 12, 0) };
                    g.Children.Add(dot);
                    var tx = new StackPanel(); var l = T(ii.label, "Body", 13.5); l.FontWeight = FontWeights.SemiBold; tx.Children.Add(l); tx.Children.Add(T(ii.detail, "Muted", 12));
                    Grid.SetColumn(tx, 1); g.Children.Add(tx);
                    var ch = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) }; Grid.SetColumn(ch, 2); g.Children.Add(ch);
                    row.Children.Add(g);
                    row.MouseEnter += (s, e) => hover.Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255));
                    row.MouseLeave += (s, e) => hover.Background = Brushes.Transparent;
                    row.MouseLeftButtonUp += (s, e) => Show(ii.page);
                    list.Children.Add(row);
                }
                int bad = items.Count(i => i.kind == "warn" || i.kind == "err");
                summary.Text = items.Any(i => i.kind == "wait") ? "Controllo…" : bad == 0 ? "Tutto pronto" : bad == 1 ? "1 da controllare" : bad + " da controllare";
                summary.Foreground = bad == 0 ? Ok : Warn;
            };
            var inst = Updater.Installed();
            var miss = Runner.MissingEngineFiles();
            items.Add(("Gioco", Game.Ok ? "Trovato · " + (Game.ExeName ?? Game.Dir) : Game.Problem, Game.Ok ? "ok" : "warn", "files"));
            items.Add(("Motore GIMZZY", miss.Count == 0 ? "Versione " + inst.version + (string.IsNullOrEmpty(inst.build) ? "" : " · " + inst.build) : "Mancano " + miss.Count + " file in bin\\", miss.Count == 0 ? "ok" : "err", "files"));
            items.Add(("Fix e miglioramenti", "Controllo in corso…", "wait", "fixes"));
            long free = Util.FreeBytes(Cfg.CacheDir);
            items.Add(("Cache shader", free < 0 ? "Disco non raggiungibile" : Util.Size(free) + " liberi sul disco della cache", free >= 0 && free < (5L << 30) ? "warn" : free < 0 ? "warn" : "ok", "cache"));
            bool lnew = luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting);
            items.Add(("Aggiornamenti", lnew ? "Launcher " + luAvail.Version + " pronto da installare" : PendingUpdate != null ? "Motore GIMZZY " + PendingUpdate.version + " disponibile" : "Launcher " + AppInfo.LauncherVersion + " · nessun aggiornamento in sospeso", lnew || PendingUpdate != null ? "warn" : "ok", "updates"));
            draw();
            Bg(() => EngineReport(), rep =>
            {
                int i = items.FindIndex(x => x.page == "fixes");
                if (rep == null || rep.Count == 0) items[i] = ("Fix e miglioramenti", "Nessun catalogo di fix trovato", "warn", "fixes");
                else
                {
                    int on = rep.Count(r => r.State == FixState.Applied || r.State == FixState.Integrated);
                    int broken = rep.Count(r => r.State == FixState.UpdateNeeded || r.State == FixState.Incompatible);
                    items[i] = ("Fix e miglioramenti", on + " di " + rep.Count + " attivi" + (broken > 0 ? " · " + broken + " da adattare" : ""), broken > 0 ? "warn" : "ok", "fixes");
                }
                draw();
            }, ex => { int i = items.FindIndex(x => x.page == "fixes"); items[i] = ("Fix e miglioramenti", "Stato non leggibile: " + ex.Message, "warn", "fixes"); draw(); });
            return card;
        }

        // =====================================================================================================
        // notifications: kept for this run of the launcher, newest first
        // =====================================================================================================
        readonly List<(DateTime at, string kind, string title, string text, string page)> notes = new List<(DateTime, string, string, string, string)>();
        void SetupNotes()
        {
            var panel = (Border)W.FindName("NotesPanel");
            ((Button)W.FindName("BtnNotes")).Click += (s, e) =>
            {
                bool open = panel.Visibility != Visibility.Visible;
                panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                if (open) { DrawNotes(); ((Ellipse)W.FindName("NotesDot")).Visibility = Visibility.Collapsed; if (Cfg.Flag("animations", true)) panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))); }
            };
            ((Button)W.FindName("NotesClear")).Click += (s, e) => { notes.Clear(); DrawNotes(); };
            W.PreviewMouseDown += (s, e) =>
            {
                if (panel.Visibility != Visibility.Visible) return;
                var d = e.OriginalSource as DependencyObject;
                if (d != null && (FindParent<Border>(d) == panel || IsInside(d, panel) || IsInside(d, (Button)W.FindName("BtnNotes")))) return;
                panel.Visibility = Visibility.Collapsed;
            };
        }
        static bool IsInside(DependencyObject d, DependencyObject container)
        {
            while (d != null) { if (d == container) return true; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); }
            return false;
        }
        public void Note(string kind, string title, string text, string page = null)
        {
            if (indexing) return;
            notes.Insert(0, (DateTime.Now, kind, title, text, page));
            if (notes.Count > 40) notes.RemoveAt(notes.Count - 1);
            var panel = (Border)W.FindName("NotesPanel");
            if (panel.Visibility == Visibility.Visible) DrawNotes(); else ((Ellipse)W.FindName("NotesDot")).Visibility = Visibility.Visible;
        }
        void DrawNotes()
        {
            var list = (StackPanel)W.FindName("NotesList"); list.Children.Clear();
            if (notes.Count == 0) { var e = T("Nessuna notifica. Qui trovi gli esiti di aggiornamenti, fix e sessioni di gioco mentre il launcher è aperto.", "Muted"); e.Margin = new Thickness(10, 6, 10, 12); list.Children.Add(e); return; }
            foreach (var n in notes)
            {
                var nn = n;
                var g = new Grid { Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent };
                var bg = new Border { CornerRadius = new CornerRadius(12) }; g.Children.Add(bg);
                var row = new Grid { Margin = new Thickness(10, 9, 10, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = nn.kind == "err" ? Err : nn.kind == "warn" ? Warn : nn.kind == "info" ? (Brush)W.FindResource("InfoBrush") : Ok, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 12, 0) });
                var sp = new StackPanel(); var t = T(nn.title, "Body", 13.5); t.FontWeight = FontWeights.SemiBold; sp.Children.Add(t);
                if (!string.IsNullOrEmpty(nn.text)) sp.Children.Add(T(nn.text, "Muted", 12));
                sp.Children.Add(T(nn.at.ToString("HH:mm"), "Eyebrow"));
                Grid.SetColumn(sp, 1); row.Children.Add(sp); g.Children.Add(row);
                if (nn.page != null)
                {
                    g.Cursor = Cursors.Hand;
                    g.MouseEnter += (s, e) => bg.Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255));
                    g.MouseLeave += (s, e) => bg.Background = Brushes.Transparent;
                    g.MouseLeftButtonUp += (s, e) => { ((Border)W.FindName("NotesPanel")).Visibility = Visibility.Collapsed; Show(nn.page); };
                }
                list.Children.Add(g);
            }
        }

        // =====================================================================================================
        // session summary: what the session left behind, from the files it wrote
        // =====================================================================================================
        SaveBackup lastLaunchBackup;
        void SessionSummary(TimeSpan dur, int code)
        {
            Cfg["last_session_end"] = DateTime.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            Cfg["last_session_secs"] = ((int)dur.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Note("ok", "Sessione terminata · " + Fmt(dur), lastLaunchBackup != null ? "Backup del salvataggio creato prima dell'avvio." : null, "saves");
            if (dur < TimeSpan.FromSeconds(5) || indexing) return;
            var rows = new StackPanel();
            Func<string, string, string, TextBlock> row = (k, v, src) =>
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var kt = T(k, "Muted", 13); kt.VerticalAlignment = VerticalAlignment.Top; kt.Margin = new Thickness(0, 11, 0, 0); g.Children.Add(kt);
                var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 10) }; var vt = T(v, "Body", 14); vt.FontWeight = FontWeights.SemiBold; sp.Children.Add(vt);
                if (src != null) sp.Children.Add(T(src, "Muted", 12));
                Grid.SetColumn(sp, 1); g.Children.Add(sp);
                rows.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)), BorderThickness = new Thickness(0, 0, 0, 1), Child = g });
                return vt;
            };
            row("Durata", Fmt(dur), "dall'avvio del processo alla chiusura");
            var save = row("Ultimo salvataggio", "…", "rilevato nella cartella dei salvataggi");
            var title = Saves.TitleOf(Game);
            Bg(() => Saves.LastSave(title), d => save.Text = d == null ? "Nessuno trovato" : (d.Value.Date == DateTime.Today ? "Oggi alle " : d.Value.ToString("dd/MM") + " alle ") + d.Value.ToString("HH:mm"), ex => save.Text = "Non leggibile");
            row("Backup", lastLaunchBackup != null ? "Copia creata prima dell'avvio · " + Util.Size(lastLaunchBackup.Bytes) : "Nessuna copia in questa sessione", lastLaunchBackup != null ? Path.GetFileName(lastLaunchBackup.File) : "il backup automatico parte solo se il salvataggio è cambiato");
            row("Errori", code == 0 ? "Nessuno · uscita normale (codice 0)" : "Uscita con codice " + code, "dal log della sessione");
            var pipes = row("Cache shader", "…", "pipeline compilate, restano per i prossimi avvii");
            var pdir = Path.Combine(Cfg.CacheDir, "pipelines"); long atStart = pipelinesAtStart;
            Bg(() => Directory.Exists(pdir) ? Directory.EnumerateFiles(pdir, "*", SearchOption.AllDirectories).LongCount() : 0L,
                n => pipes.Text = atStart >= 0 ? (n - atStart > 0 ? "+" + (n - atStart).ToString("N0") + " pipeline compilate" : "Nessuna nuova pipeline") : n.ToString("N0") + " pipeline nella cache", ex => pipes.Text = "Non leggibile");
            var actions = new List<(string, string, Action)> { ("Torna alla Home", "PrimaryButton", () => Show("home")) };
            if (PendingUpdate != null || (luAvail != null && luState == Lu.Available)) actions.Add(("Aggiornamenti", "BaseButton", () => Show("updates")));
            ShowDialog("Bentornato", "SESSIONE TERMINATA", rows, 620, actions.ToArray());
        }
    }
}
