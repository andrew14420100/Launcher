using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    // The approved design's chrome: title bar (brand, breadcrumb, shortcuts, notifications, window buttons), the search pill,
    // and the rail of liquid glass with its travelling selection lens.
    public partial class Shell
    {
        internal static readonly Brush Ink = Frozen("#F8F4FF"), Ink2 = Frozen("#D3CAE6"), Ink3 = Frozen("#ABA0C4");
        static Brush Frozen(string hex) { var b = new SolidColorBrush(Hex(hex)); b.Freeze(); return b; }

        // page keys of this launcher -> the design's icon names
        static readonly Dictionary<string, string> NavIcon = new Dictionary<string, string>
        {
            ["home"] = "home", ["graphics"] = "grafica", ["input"] = "controlli", ["play"] = "avvio", ["updates"] = "aggiornamenti", ["download"] = "download", ["ports"] = "porte",
            ["files"] = "motore", ["fixes"] = "fix", ["cache"] = "shader", ["saves"] = "salvataggi", ["perf"] = "hardware", ["diag"] = "diagnostica", ["general"] = "impostazioni",
        };

        Pane railPane, pillPane; Border navLens; TranslateTransform navLensY; Spaced brandText;
        bool compactRail, shortWindow;
        double railWidth = 236, gap = 16;

        class RailItem { public string Key; public RadioButton Button; public Border Hover, IconBox, IconGlow; public FrameworkElement Icon; public TextBlock Label; public Path Stroke, Fill; }
        readonly List<RailItem> railItems = new List<RailItem>();
        readonly List<Grid> railGroupLabels = new List<Grid>();

        static readonly ControlTemplate Bare = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ButtonBase'><ContentPresenter/></ControlTemplate>");

        void BuildChrome()
        {
            // the rail and the search pill become liquid glass
            var side = (Grid)W.FindName("Sidebar"); var railContent = (FrameworkElement)W.FindName("RailContent");
            side.Children.Remove(railContent);
            railPane = new Pane(this, Mat.Lg, 24, LensSpec.Rail) { Child = railContent };
            side.Children.Add(railPane);
            var wrap = (Grid)W.FindName("SearchWrap"); var inner = (FrameworkElement)W.FindName("SearchInner");
            wrap.Children.Remove(inner);
            pillPane = new Pane(this, Mat.Lg, 18, LensSpec.Pill) { Child = inner };
            wrap.Children.Add(pillPane);
            var box = (TextBox)W.FindName("SearchBox");
            box.GotKeyboardFocus += (s, e) => PillFocus(true);
            box.LostKeyboardFocus += (s, e) => PillFocus(false);
            ((FrameworkElement)W.FindName("SearchInner")).MouseLeftButtonDown += (s, e) => { box.Focus(); };

            brandText = new Spaced { Size = 12.5, Spacing = .04 };
            ((ContentControl)W.FindName("BrandText")).Content = brandText;
            ((Button)W.FindName("BtnKeys")).Click += (s, e) => ShowKeys();
        }

        // .pill:focus-within: an accent ring, a glow, a deeper shadow
        Border pillRing;
        void PillFocus(bool on)
        {
            if (pillRing == null)
            {
                pillRing = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = 0 };
                pillRing.BorderBrush = SceneBrush(4, .8);
                pillRing.Effect = new DropShadowEffect { Color = acc, BlurRadius = 30, ShadowDepth = 0, Opacity = .75 };
                SceneChanged += () => ((DropShadowEffect)pillRing.Effect).Color = acc;
                pillPane.Children.Add(pillRing);
            }
            pillRing.BeginAnimation(UIElement.OpacityProperty, Motion.To(on ? 1 : 0, Motion.Quick, Motion.Out));
            // .find:focus-within widens the search: clamp(420px, 38vw, 680px)
            FitSearch(on);
        }
        bool? searchFocused; double searchTarget = double.NaN, searchAnimatingTo = double.NaN; bool chromeResizing; DoubleAnimation searchAnimation;
        void FitSearch(bool focused)
        {
            double w = WinW;
            double to = focused ? Math.Max(420, Math.Min(680, w * .38)) : Math.Max(320, Math.Min(560, w * .30));
            var wrap = (Grid)W.FindName("SearchWrap");
            double current = wrap.ActualWidth > 0 ? wrap.ActualWidth : wrap.Width;
            bool same = searchFocused == focused && Math.Abs(searchTarget - to) < .5;
            // FitChrome runs on every page shown and on every resize step: restarting a Width animation there
            // relayouts the title bar frame after frame for a pill that is already where it belongs.
            if (same && !chromeResizing && (Math.Abs(current - to) < .5 || Math.Abs(searchAnimatingTo - to) < .5)) return;
            searchFocused = focused; searchTarget = to;
            // while the window itself is being resized the pill follows it at once, without an animation of its own
            if (chromeResizing || double.IsNaN(wrap.Width) || !IsLoadedWindow || Motion.Still)
            {
                searchAnimatingTo = double.NaN; searchAnimation = null;
                wrap.BeginAnimation(FrameworkElement.WidthProperty, null);
                if (double.IsNaN(wrap.Width) || Math.Abs(wrap.Width - to) >= .5) wrap.Width = to;
                return;
            }
            if (Math.Abs(current - to) < .5) { searchAnimatingTo = double.NaN; searchAnimation = null; return; }
            searchAnimatingTo = to;
            var a = Motion.To(to, Motion.Gentle, Motion.Spring);
            searchAnimation = a;
            a.Completed += (s, e) => { if (ReferenceEquals(searchAnimation, a)) { searchAnimation = null; searchAnimatingTo = double.NaN; } };
            wrap.BeginAnimation(FrameworkElement.WidthProperty, a);
        }
        bool IsLoadedWindow => W.IsLoaded;

        // ---------- rail ----------
        void BuildRail()
        {
            var layer = (Grid)W.FindName("NavLayer");
            navLensY = new TranslateTransform();
            navLens = new Border { Height = 40, CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Opacity = 0, RenderTransform = navLensY };
            var lensFill = new Grid();
            lensFill.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = new LinearGradientBrush(Color.FromArgb(41, 255, 255, 255), Color.FromArgb(15, 255, 255, 255), 0) });
            // the accent's bloom under the selection: a 36 px circle blurred 16 px at the icon
            var bloom = new Ellipse { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 0, 0, 0), Opacity = .42, Fill = SceneBrush(4), Effect = new BlurEffect { Radius = 16 * BlurK / 1.5, KernelType = KernelType.Gaussian } };
            lensFill.Children.Add(bloom);
            lensFill.Children.Add(new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(82, 255, 255, 255)) });
            lensFill.Children.Add(new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)) });
            navLens.Child = lensFill;
            navLens.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 8, Direction = 270, Opacity = .45 };
            layer.Children.Insert(0, navLens);

            bool first = true;
            foreach (var group in RailGroups)
            {
                var gl = GroupLabel(group, first); first = false;
                railGroupLabels.Add(gl); nav.Children.Add(gl);
                foreach (var p in Pages.Where(x => x.group == group))
                {
                    var it = NavItem(p.key, p.label);
                    railItems.Add(it); nav.Children.Add(it.Button);
                    navButtons[p.key] = it.Button;
                }
            }
            ((ContentControl)W.FindName("RailPlay")).Content = RailPlay();
            ((FrameworkElement)W.FindName("RailState")).MouseLeftButtonUp += (s, e) => Show(Run.State == RunState.Ready ? "home" : "play");
            W.SizeChanged += (s, e) => { chromeResizing = true; try { FitChrome(); } finally { chromeResizing = false; } };
            nav.SizeChanged += (s, e) => MoveLens(false);
            FitChrome();
        }

        Grid GroupLabel(string text, bool first)
        {
            var g = new Grid { Margin = new Thickness(12, first ? 4 : 16, 12, 6), Tag = first };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var t = new Spaced { Size = 10.5, Spacing = .14, LineHeight = 16, VerticalAlignment = VerticalAlignment.Center };
            t.Add(text, FontWeights.Bold, Frozen("#B7ACCF"));
            g.Children.Add(t);
            var line = new Rectangle { Height = 1, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Fill = new LinearGradientBrush(Color.FromArgb(36, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0) };
            Grid.SetColumn(line, 1); g.Children.Add(line);
            return g;
        }

        RailItem NavItem(string key, string label)
        {
            var it = new RailItem { Key = key };
            var rb = new RadioButton { Template = Bare, GroupName = "nav", Tag = key, Height = 40, Cursor = Cursors.Hand, FocusVisualStyle = null, Background = Brushes.Transparent };
            it.Button = rb;
            var root = new Grid { Background = Brushes.Transparent, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform() };
            it.Hover = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255)) };
            root.Children.Add(it.Hover);
            var row = new Grid { Margin = new Thickness(12, 0, 10, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // .ico: 28 px, 9 px corners, the scene's gradient when this is the current page
            var icoHost = new Grid { Width = 28, Height = 28, Margin = new Thickness(-4, 0, 0, 0) };
            it.IconGlow = new Border { CornerRadius = new CornerRadius(9), Margin = new Thickness(6, 12, 6, 0), Opacity = 0, Background = SceneBrush(1), Effect = new BlurEffect { Radius = 8 * BlurK / 1.5, KernelType = KernelType.Gaussian } };
            icoHost.Children.Add(it.IconGlow);
            var grad = Css(140, (0, default), (.6, default), (1, default));
            grad.GradientStops[0] = SceneStop(3, 1, 0); grad.GradientStops[1] = SceneStop(1, 1, .6); grad.GradientStops[2] = SceneStop(2, 1, 1);
            it.IconBox = new Border { CornerRadius = new CornerRadius(9), Background = grad, Opacity = 0 };
            FitAll(it.IconBox);
            icoHost.Children.Add(it.IconBox);
            icoHost.Children.Add(new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)), Opacity = 0, Tag = "hl" });
            var canvas = new Canvas { Width = 24, Height = 24 };
            NavIcon.TryGetValue(key, out var ic);
            if (ic != null && Icons.Fill.TryGetValue(ic, out var f)) { it.Fill = new Path { Data = Icons.Geo(f), Fill = Ink2, Opacity = .22 }; canvas.Children.Add(it.Fill); }
            it.Stroke = new Path { Data = Icons.Geo(ic != null && Icons.Stroke.TryGetValue(ic, out var d) ? d : ""), Stroke = Ink2, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            canvas.Children.Add(it.Stroke);
            it.Icon = new Viewbox { Width = 18, Height = 18, Child = canvas };
            icoHost.Children.Add(it.Icon);
            row.Children.Add(icoHost);
            it.Label = new TextBlock { Text = label, FontSize = 13.5, Foreground = Ink2, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(it.Label, 1); row.Children.Add(it.Label);
            root.Children.Add(row);
            rb.Content = root;
            AutomationProps(rb, label);
            System.Windows.Automation.AutomationProperties.SetAutomationId(rb, "nav-" + key);
            rb.Click += (s, e) => Show(key);
            rb.Checked += (s, e) => { NavLook(it, true); MoveLens(true); };
            rb.Unchecked += (s, e) => NavLook(it, false);
            rb.MouseEnter += (s, e) => { if (rb.IsChecked != true) Fade(it.Hover, .07); Recolor(it, rb.IsChecked == true ? Brushes.White : Ink); };
            rb.MouseLeave += (s, e) => { Fade(it.Hover, 0); Recolor(it, rb.IsChecked == true ? Brushes.White : Ink2); };
            rb.PreviewMouseLeftButtonDown += (s, e) => Press(root, .985);
            rb.PreviewMouseLeftButtonUp += (s, e) => Press(root, 1);
            rb.MouseLeave += (s, e) => Press(root, 1);
            return it;
        }
        static void Fade(Border b, double alpha)
        {
            var c = Color.FromArgb((byte)Math.Round(alpha * 255), 255, 255, 255);
            var br = (SolidColorBrush)b.Background;
            br.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, Motion.Still ? TimeSpan.Zero : Motion.Ms(200)) { EasingFunction = new Bezier(.25, .1, .25, 1) });
        }
        static void Recolor(RailItem it, Brush b) { it.Label.Foreground = b; it.Stroke.Stroke = b; if (it.Fill != null) it.Fill.Fill = b; }
        // :active — scale(.985) on the rail, .97 on buttons: quick in, spring back
        internal static void Press(FrameworkElement e, double to)
        {
            if (!(e.RenderTransform is ScaleTransform st) || st.IsFrozen) { st = new ScaleTransform(); e.RenderTransform = st; e.RenderTransformOrigin = new Point(.5, .5); }
            var a = to < 1 ? Motion.To(to, Motion.Instant, Motion.Out) : Motion.To(1, Motion.Base, Motion.Spring);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        void NavLook(RailItem it, bool on)
        {
            it.Label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            Recolor(it, on ? Brushes.White : it.Button.IsMouseOver ? Ink : Ink2);
            if (on) Fade(it.Hover, 0);
            var d = Motion.Still ? TimeSpan.Zero : Motion.Ms(250);
            it.IconBox.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, d));
            it.IconGlow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? .9 : 0, d));
            foreach (var hl in ((Grid)it.IconBox.Parent).Children.OfType<Border>().Where(b => (b.Tag as string) == "hl")) hl.Opacity = on ? 1 : 0;
        }
        // the selection lens travels to the current item with the design's spring (460 ms)
        void MoveLens(bool animate)
        {
            var it = railItems.FirstOrDefault(r => r.Button.IsChecked == true);
            if (it == null || navLens == null) { if (navLens != null) navLens.Opacity = 0; return; }
            if (!it.Button.IsLoaded || it.Button.ActualHeight < 1) { it.Button.Loaded += LensOnLoad; return; }
            double y; try { y = it.Button.TranslatePoint(new Point(0, 0), nav).Y; } catch { return; }
            navLens.Height = it.Button.ActualHeight;
            bool wasHidden = navLens.Opacity < .01;
            if (animate && !wasHidden && !Motion.Still)
                navLensY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, Motion.Ms(Motion.Mode == "reduced" ? 140 : 460)) { EasingFunction = Motion.Mode == "reduced" ? null : Motion.Spring });
            else { navLensY.BeginAnimation(TranslateTransform.YProperty, null); navLensY.Y = y; }
            navLens.BeginAnimation(UIElement.OpacityProperty, Motion.To(1, Motion.Quick, Motion.Out));
        }
        void LensOnLoad(object s, RoutedEventArgs e) { ((FrameworkElement)s).Loaded -= LensOnLoad; W.Dispatcher.BeginInvoke(new Action(() => MoveLens(false)), System.Windows.Threading.DispatcherPriority.Loaded); }
        static void AutomationProps(FrameworkElement e, string name) { System.Windows.Automation.AutomationProperties.SetName(e, name); }

        // The design's breakpoints: compact rail at 1279 px and below, wider rail and gaps from 1700 px, short windows below 820 px.
        void FitChrome()
        {
            double w = WinW, h = WinH;
            bool compact = w <= 1279, shortW = h <= 819;
            railWidth = compact ? 72 : w >= 1700 ? 256 : 236;
            gap = w >= 2300 ? 24 : w >= 1700 ? 20 : 16;
            var side = (Grid)W.FindName("Sidebar"); side.Width = railWidth;
            // compact: the brand keeps its mark (24 + 20 px), its name goes and the breadcrumb follows it
            ((ColumnDefinition)W.FindName("SideCol")).Width = new GridLength(compact ? 44 : railWidth + 14);
            FitBrand();
            // .home: left rail + 14 + 52 (40 when compact), right and bottom 28 (40 from 1700 px); .stage: left rail + 14 + gap, top 64, right and bottom 14
            double edge = w >= 1700 ? 40 : 28;
            pageHost.Margin = current == "home" ? (w >= 1440 && h >= 820 ? new Thickness(14 + railWidth + (compact ? 40 : 52), 64, edge, edge) : new Thickness(14 + railWidth + (compact ? 40 : 52), 64, 16, 0)) : new Thickness(14 + railWidth + gap, 64, 14, 14);
            ((FrameworkElement)W.FindName("RailContent")).Margin = compact ? new Thickness(8, 12, 8, 12) : new Thickness(10, 12, 10, 10);
            FitSearch(((TextBox)W.FindName("SearchBox")).IsKeyboardFocused);
            if (compact == compactRail && shortW == shortWindow && railItems.Count > 0 && railItems[0].Button.Tag as string != null && fitted) return;
            fitted = true; compactRail = compact; shortWindow = shortW;
            foreach (var r in railItems)
            {
                r.Label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                r.Button.ToolTip = compact ? (object)r.Label.Text : null;
                r.Button.Height = shortW ? 32 : 40;
                var row = (Grid)((Grid)r.Button.Content).Children[1];
                row.Margin = compact ? new Thickness(0) : new Thickness(12, 0, 10, 0);
                row.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
                ((FrameworkElement)row.Children[0]).Margin = compact ? new Thickness(0) : new Thickness(-4, 0, 0, 0);
            }
            foreach (var gl in railGroupLabels)
            {
                bool first = (bool)gl.Tag;
                gl.Children[0].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                ((FrameworkElement)gl.Children[1]).Margin = new Thickness(compact ? 0 : 8, 0, 0, 0);
                gl.Margin = compact ? new Thickness(6, 8, 6, 4) : new Thickness(12, shortW ? 6 : first ? 4 : 16, 12, shortW ? 2 : 6);
            }
            navLens.Margin = new Thickness(0);
            var bloom = ((Grid)navLens.Child).Children.OfType<Ellipse>().First();
            bloom.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            bloom.Margin = compact ? new Thickness(0) : new Thickness(4, 0, 0, 0);
            brandText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)W.FindName("RailState")).Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ((ContentControl)W.FindName("RailPlay")).Content = RailPlay();
            W.Dispatcher.BeginInvoke(new Action(() => MoveLens(false)), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        bool fitted;

        // the rail's foot appears on pages only: on Home the hero holds the state and GIOCA
        void RailFootFor(string key)
        {
            var foot = (FrameworkElement)W.FindName("RailFoot");
            foot.Visibility = key == "home" ? Visibility.Collapsed : Visibility.Visible;
        }

        // .mini: GIOCA in the rail on every page; while the game runs it becomes a quiet "Chiudi il gioco"
        FrameworkElement RailPlay()
        {
            var btn = new Button { Template = Bare, Height = 44, Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Stretch };
            var root = new Grid { ClipToBounds = false };
            var glow = new Border { CornerRadius = new CornerRadius(15), Margin = new Thickness(14, 26, 14, -12), Background = Frozen("#FF3D8B"), Effect = new BlurEffect { Radius = 14 * BlurK / 1.5, KernelType = KernelType.Gaussian } };
            var face = new Border { CornerRadius = new CornerRadius(15), ClipToBounds = true };
            var sunset = Css(100, (0, Hex("#7B2FF7")), (.56, Hex("#FF3D8B")), (1, Hex("#FF8A3D")));
            var quiet = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            var hl = new Border { CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), IsHitTestVisible = false };
            var ring = new Border { CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var icon = new Path { Fill = Brushes.White, Width = 14, Height = 14, Stretch = Stretch.Fill };
            var iconBox = new Viewbox { Width = 14, Height = 14, Child = new Canvas { Width = 24, Height = 24, Children = { new Path { Fill = Brushes.White } } } };
            var text = new Spaced { Size = 14, Spacing = .06, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(iconBox); if (!compactRail) sp.Children.Add(text);
            root.Children.Add(glow); root.Children.Add(face); root.Children.Add(Lum(15)); root.Children.Add(hl); root.Children.Add(ring); root.Children.Add(sp);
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
            btn.PreviewMouseLeftButtonDown += (s, e) => Press(root, .97); btn.PreviewMouseLeftButtonUp += (s, e) => Press(root, 1); btn.MouseLeave += (s, e) => Press(root, 1);
            RegisterRunView(btn, () =>
            {
                var st = Run.State; bool active = Run.Running && st != RunState.Stopping;
                bool idle = st == RunState.Ready || st == RunState.Stopped || st == RunState.Error;
                face.Background = idle ? (Brush)sunset : quiet;
                glow.Visibility = hl.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
                ring.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
                var label = st == RunState.Running ? "Chiudi il gioco" : st == RunState.Stopping ? "Chiusura…" : active ? "Avvio…" : "GIOCA";
                text.Spacing = idle ? .06 : .01;
                text.Set(label, idle ? FontWeights.Bold : FontWeights.SemiBold, Brushes.White);
                ((Path)((Canvas)iconBox.Child).Children[0]).Data = Icons.Geo(st == RunState.Running ? "M7 7h10v10H7z" : "M7 4.5v15l12-7.5z");
                btn.IsEnabled = st != RunState.Stopping;
                btn.ToolTip = compactRail ? label : null;
                AutomationProps(btn, label);
            });
            return btn;
        }

        // .lum: a light that follows the pointer (soft-light) and a sweep across the face on hover
        FrameworkElement Lum(double radius)
        {
            var host = new Grid { IsHitTestVisible = false, ClipToBounds = true };
            var sweep = new Rectangle { Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0, RenderTransformOrigin = new Point(.5, .5) };
            sweep.Fill = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5), GradientStops = { new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(140, 255, 255, 255), .5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } };
            var tx = new TranslateTransform();
            sweep.RenderTransform = new TransformGroup { Children = { new SkewTransform(-20, 0), tx } };
            host.Children.Add(sweep);
            host.Clip = null;
            host.SizeChanged += (s, e) => { sweep.Width = e.NewSize.Width * .4; sweep.Height = e.NewSize.Height * 1.4; sweep.Margin = new Thickness(0, -e.NewSize.Height * .2, 0, -e.NewSize.Height * .2); host.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius); };
            host.Loaded += (s, e) =>
            {
                var owner = FindParent<ButtonBase>(host); if (owner == null) return;
                owner.MouseEnter += (o, a) =>
                {
                    if (!Motion.Full) return;
                    double w = host.ActualWidth;
                    sweep.Opacity = 1;
                    tx.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-w * .6 - w * .4 * 1.2, -w * .6 + w * .4 * 5.2 + w * .6, Motion.Ms(900)) { EasingFunction = new Bezier(.3, .6, .3, 1) });
                };
            };
            return host;
        }

        // the breadcrumb: group in ink3, a chevron, the page in ink 600
        void SetTopTitle(string page, string group = null)
        {
            var crumb = (FrameworkElement)W.FindName("Crumb");
            if (page == null) { crumb.Visibility = Visibility.Collapsed; return; }
            crumb.Visibility = Visibility.Visible;
            ((TextBlock)W.FindName("CrumbGroup")).Text = group ?? "";
            ((FrameworkElement)W.FindName("CrumbChev")).Visibility = string.IsNullOrEmpty(group) ? Visibility.Collapsed : Visibility.Visible;
            topTitle.Text = page;
        }
        void ApplyBrandText()
        {
            brandText.Runs.Clear();
            brandText.Add(Custom.SidebarName, FontWeights.Bold, Ink, .08); // .brand b: .08em
            brandText.Add(" · Launcher", FontWeights.Normal, Ink2, .04);
            FitBrand();
        }
        // a long game name never runs into the breadcrumb: " · Launcher" goes first, then the name is cut with an ellipsis
        void FitBrand()
        {
            if (brandText == null) return;
            double room = ((ColumnDefinition)W.FindName("SideCol")).Width.Value - 24 - 20 - 10 - 12;
            if (room < 60) return;   // compact: only the mark shows
            var name = Custom.SidebarName ?? "";
            brandText.Runs.Clear();
            brandText.Add(name, FontWeights.Bold, Ink, .08); brandText.Add(" · Launcher", FontWeights.Normal, Ink2, .04);
            brandText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (brandText.DesiredSize.Width <= room) return;
            brandText.Runs.Clear(); brandText.Add(name, FontWeights.Bold, Ink, .08);
            brandText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            while (brandText.DesiredSize.Width > room && name.Length > 1)
            {
                name = name.Substring(0, name.Length - 1).TrimEnd();
                brandText.Runs.Clear(); brandText.Add(name + "…", FontWeights.Bold, Ink, .08);
                brandText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }
        }
    }
}
