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
            { "cache", new[] { "graphics", "files" } }, { "saves", new[] { "files", "play" } }, { "diag", new[] { "files", "cache", "updates" } }, { "perf", new[] { "graphics", "diag" } }, { "download", new[] { "ports", "updates" } }, { "ports", new[] { "download", "saves", "updates" } },
            { "general", new[] { "custom", "updates" } }, { "custom", new[] { "general", "about" } }, { "about", new[] { "general", "updates" } },
        };

        // =====================================================================================================
        // glass: a soft, tinted copy of the background behind every panel, taken once per size or picture
        // =====================================================================================================
        readonly List<WeakReference<Border>> glassPanels = new List<WeakReference<Border>>();
        BitmapSource glassSnap; bool glassPending, glassPlacePending;
        bool GlassOn => Material != "opaco";
        void Glass(Border b)
        {
            if (!GlassOn) { if (Material == "opaco") b.Background = (Brush)W.FindResource("CardSolid"); return; }
            // held weakly: WPF does not always raise Unloaded for a page that is replaced, and a strong list kept them all
            glassPanels.Add(new WeakReference<Border>(b));
            b.Loaded += (s, e) => PlaceGlassSoon();
        }
        void SetupGlass()
        {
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
                foreach (var b in LiveGlass()) b.Background = null;
                PlaceGlass();
            }
            catch (Exception e) { Log.W("glass: " + e.Message); }
        }
        List<Border> LiveGlass()
        {
            var live = new List<Border>();
            glassPanels.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in glassPanels) if (w.TryGetTarget(out var b) && b.IsLoaded) live.Add(b);
            return live;
        }
        void PlaceGlassSoon()
        {
            if (glassPlacePending || glassSnap == null) return; glassPlacePending = true;
            W.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => { glassPlacePending = false; PlaceGlass(); }));
        }
        void PlaceGlass()
        {
            if (glassSnap == null) return;
            double w = rootGrid.ActualWidth, h = rootGrid.ActualHeight; if (w < 10 || h < 10) return;
            // in place, without building a list on every layout pass; hidden and unmoved panels are left alone
            for (int i = glassPanels.Count - 1; i >= 0; i--)
            {
                if (!glassPanels[i].TryGetTarget(out var b)) { glassPanels.RemoveAt(i); continue; }
                if (!b.IsLoaded || !b.IsVisible || b.ActualWidth < 1 || b.ActualHeight < 1) continue;
                Rect r;
                try { r = b.TransformToAncestor(rootGrid).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight)); } catch { continue; }
                var vb = new Rect(r.X / w, r.Y / h, Math.Max(0.001, r.Width / w), Math.Max(0.001, r.Height / h));
                var ib = b.Background as ImageBrush;
                if (ib != null && !ib.IsFrozen && ib.ImageSource == glassSnap
                    && Math.Abs(ib.Viewbox.X - vb.X) < .0005 && Math.Abs(ib.Viewbox.Y - vb.Y) < .0005
                    && Math.Abs(ib.Viewbox.Width - vb.Width) < .0005 && Math.Abs(ib.Viewbox.Height - vb.Height) < .0005) continue;
                if (ib == null || ib.IsFrozen || ib.ImageSource != glassSnap) { ib = new ImageBrush(glassSnap) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox }; b.Background = ib; }
                ib.Viewbox = vb;
            }
        }

        // =====================================================================================================
        // page frame: title, sections strip, cards, details panel (beside the cards, or below them when room is short)
        // =====================================================================================================
        // The wheel over a card: WPF gives it to the innermost ScrollViewer (the notes and logs inside cards,
        // the text host inside a TextBox) and that viewer keeps it even at its end or with nothing to scroll,
        // so the page behind it never moves; a closed ComboBox under the pointer can likewise take the wheel
        // for its selection instead of letting the page scroll. Route the wheel here, in the preview phase:
        // the inner viewer scrolls while it still can in that direction, whatever is left of the notch goes
        // to the page, and a ComboBox never changes value because the user meant to scroll past it.
        static void WheelToPage(ScrollViewer page) { page.PreviewMouseWheel += (s, e) => WheelRoute(page, page, e); }
        static void WheelRoute(ScrollViewer page, DependencyObject boundary, MouseWheelEventArgs e)
        {
            if (e.Delta == 0) return;
            ScrollViewer inner = null; bool combo = false;
            for (var d = e.OriginalSource as DependencyObject; d != null && d != boundary; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is ComboBox cb) { if (cb.IsDropDownOpen) return; combo = true; }
                else if (d is ScrollViewer sv && sv != page && inner == null)
                {
                    // the sections strip scrolls sideways: its own handler takes the wheel while it can move
                    if (sv.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) { if (sv.ScrollableWidth > 0.5) return; }
                    else inner = sv;
                }
            }
            if (inner == null && !combo && boundary == page) return;   // nothing in the way: the page scrolls as WPF already does
            double step = WheelStep(page, e.Delta);
            if (inner != null && step != 0)
            {
                double room = Math.Max(0, step > 0 ? inner.ScrollableHeight - inner.VerticalOffset : inner.VerticalOffset);
                double take = Math.Max(-room, Math.Min(room, step));
                if (take != 0) inner.ScrollToVerticalOffset(inner.VerticalOffset + take);
                step -= take;
            }
            if (step != 0) page.ScrollToVerticalOffset(Math.Max(0, Math.Min(page.ScrollableHeight, page.VerticalOffset + step)));
            e.Handled = true;
        }
        // one notch as Windows is set to scroll it: WheelScrollLines lines, or a page at a time when negative
        static double WheelStep(ScrollViewer sv, int delta)
        {
            int lines = SystemParameters.WheelScrollLines;
            if (lines < 0) return -delta / 120.0 * sv.ViewportHeight * 0.9;
            return -delta / 120.0 * lines * 16;
        }
        UIElement PageFrame(string key, string title, string sub, UIElement[] items)
        {
            var cards = items.Where(i => i != null).ToList();
            var content = new StackPanel { Margin = new Thickness(0, 2, 6, 24) };
            // .phead: padding 6 8 0 6; h1 clamp(30px, 2.4vw, 44px) / 1.1; p 14.5/22 in ink2, 8 below, at most 720 wide
            var head = T(title, "H1", Math.Max(30, Math.Min(44, WinW * .024))); head.Margin = new Thickness(6, 6, 8, 0); content.Children.Add(head);
            System.Windows.Automation.AutomationProperties.SetAutomationId(head, "page-title");
            if (!string.IsNullOrEmpty(sub)) { var s = T(sub, "Muted", 14.5); s.LineHeight = 22; s.Foreground = new SolidColorBrush(Hex("#D3CAE6")); s.Margin = new Thickness(6, 8, 8, 0); s.MaxWidth = 720; s.HorizontalAlignment = HorizontalAlignment.Left; content.Children.Add(s); }

            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
            System.Windows.Automation.AutomationProperties.SetAutomationId(sv, "page-scroll");
            WheelToPage(sv);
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
            // the strip from three sections up: with two the page is short enough to read through
            else if (sections.Count >= 3)
                foreach (var c in sections)
                {
                    var info = (CardInfo)c.Tag; var cc = c;
                    var tab = new RadioButton { Content = info.Title, Style = (Style)W.FindResource("TabItem"), GroupName = "tabs-" + key, IsChecked = tabs.Count == 0 };
                    tab.Click += (s, e) => ScrollToCard(sv, cc);
                    strip.Children.Add(tab); tabs.Add((tab, c));
                }
            if (strip.Children.Count > 0)
            {
                // .tabs: the column's full width, radius 16, padding 4, 16 below the title
                var bar = new Border { Style = (Style)W.FindResource("Glass"), CornerRadius = new CornerRadius(16), Padding = new Thickness(4), Margin = new Thickness(0, 16, 0, 18), HorizontalAlignment = HorizontalAlignment.Stretch,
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
                // beside the cards the details panel is outside the page scroller: at its own end the wheel
                // would stop there instead of moving the page (below the cards WheelToPage already covers it)
                insp.PreviewMouseWheel += (s, e) => WheelRoute(sv, insp, e);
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
        static readonly HashSet<string> InspectorPages = new HashSet<string> { "graphics", "input", "play", "general", "custom", "about" };
        Border Inspector(string key, string title, string sub, int sections, int rows, List<UIElement> cards)
        {
            // as in the design, only on the pages whose settings it explains; elsewhere the cards take the whole width
            if (!InspectorPages.Contains(key)) return null;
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
                    // .rel: icon, name and a chevron, left aligned; a quiet light under the pointer
                    var row = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(-10, 0, -10, 2), HorizontalAlignment = HorizontalAlignment.Stretch };
                    var face = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 10, 8), Background = Brushes.Transparent };
                    var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var icon = NavIcon.TryGetValue(p.key, out var ik) && Icons.Stroke.ContainsKey(ik) ? Icons.Draw(Icons.Stroke[ik], 15, Ink2, 1.8) : new TextBlock { Text = p.glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = Ink2 };
                    icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0, 0, 12, 0); g.Children.Add(icon);
                    var l = new TextBlock { Text = p.label, FontSize = 13.5, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(l, 1); g.Children.Add(l);
                    var ch = Icons.Draw(Icons.Stroke["expand"], 12, Ink3, 2); ch.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(ch, 2); g.Children.Add(ch);
                    face.Child = g; row.Content = face; var rr = r; row.Click += (s, e) => Show(rr);
                    row.MouseEnter += (s, e) => face.Background = Frozen("#0FFFFFFF"); row.MouseLeave += (s, e) => face.Background = Brushes.Transparent;
                    AutomationProps(row, p.label);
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
            double target = beside ? (open ? Math.Max(300, Math.Min(380, WinW * 0.21)) : 52) : double.NaN;
            if (beside && Cfg.Flag("animations", true) && !double.IsNaN(panel.ActualWidth) && panel.ActualWidth > 0 && Math.Abs(panel.ActualWidth - target) > 2)
            {
                var a = new DoubleAnimation(panel.ActualWidth, target, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                a.Completed += (s, e) => { panel.BeginAnimation(FrameworkElement.WidthProperty, null); panel.Width = target; };
                panel.BeginAnimation(FrameworkElement.WidthProperty, a);
            }
            else { panel.BeginAnimation(FrameworkElement.WidthProperty, null); panel.Width = target; }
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
            if (UiTest) Log.W("uitest note " + kind + " " + title);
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
