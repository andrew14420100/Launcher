using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    // The world behind the glass, layer for layer as in the approved design:
    // field of light, picture, soft-light tint, ribbons, grain, shade; scene colours per group of pages.
    public partial class Shell
    {
        Grid scene, world, lower, fieldHost, ribbonsHost, shadeHost, blurHosts;
        Canvas artHost; Image artImage; GradeEffect artGrade; BlendEffect tintFx, grainFx;
        TranslateTransform fieldShift, ribbonShift, artShift; ScaleTransform artScale;
        BitmapSource artSource;
        Color c1 = Hex("#FF3D8B"), c2 = Hex("#FF8A3D"), c3 = Hex("#7B2FF7"), acc = Hex("#FF3D8B");
        Color[] artPalette;
        string sceneName = "gioco", worldState = "";
        bool atHome = true, bare = true, oled;
        // brushes and stops that follow the scene: (stop, which colour, alpha, share of white)
        // stops and brushes that follow the scene, held weakly: the surfaces of a page go with the page
        readonly List<(WeakReference<GradientStop> stop, int which, double alpha, double white)> sceneStops = new List<(WeakReference<GradientStop>, int, double, double)>();
        readonly List<(WeakReference<SolidColorBrush> brush, int which, double alpha, double white)> sceneBrushes = new List<(WeakReference<SolidColorBrush>, int, double, double)>();

        // Blurred copies of the world for the glass (one per blur strength, shared by every surface)
        internal readonly Dictionary<int, Brush> worldBlur = new Dictionary<int, Brush>();
        internal const double BlurK = 3; // WPF's Gaussian radius per CSS standard deviation

        internal static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s);

        internal Color SceneColor(int which) => which == 1 ? c1 : which == 2 ? c2 : which == 3 ? c3 : acc;
        static Color Mix(Color c, double alpha, double white)
        {
            byte M(byte v) => (byte)Math.Round(v * (1 - white) + 255 * white);
            return Color.FromArgb((byte)Math.Round(255 * alpha), M(c.R), M(c.G), M(c.B));
        }
        // color-mix(in srgb, var(--cN) a%, transparent) or (…, white): a stop or brush that follows the scene
        internal GradientStop SceneStop(int which, double alpha, double offset, double white = 0)
        {
            var s = new GradientStop(Mix(SceneColor(which), alpha, white), offset);
            if (sceneStops.Count >= 256) sceneStops.RemoveAll(x => !x.stop.TryGetTarget(out _));
            sceneStops.Add((new WeakReference<GradientStop>(s), which, alpha, white));
            return s;
        }
        internal SolidColorBrush SceneBrush(int which, double alpha = 1, double white = 0)
        {
            var b = new SolidColorBrush(Mix(SceneColor(which), alpha, white));
            if (sceneBrushes.Count >= 256) sceneBrushes.RemoveAll(x => !x.brush.TryGetTarget(out _));
            sceneBrushes.Add((new WeakReference<SolidColorBrush>(b), which, alpha, white));
            return b;
        }

        static string SceneOf(string key)
        {
            switch (key)
            {
                case "updates": case "ports": case "download": case "files": case "fixes": case "cache": case "saves": return "gestione";
                case "perf": case "diag": case "general": return "sistema";
                default: return "gioco";
            }
        }

        // ---------- build ----------
        void BuildWorld()
        {
            var backdrop = (Grid)W.FindName("Backdrop");
            backdrop.Children.Clear();
            blurHosts = new Grid { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            scene = new Grid { IsHitTestVisible = false }; // unclipped: the field and the picture reach past the window, so blurred edges keep their light
            world = new Grid();
            lower = new Grid();

            // .field: four radial lights from the scene colours on #0A0614, 10% larger than the window
            fieldHost = new Grid { RenderTransform = fieldShift = new TranslateTransform() };
            fieldHost.Children.Add(new Rectangle { Fill = new SolidColorBrush(Hex("#0A0614")) });
            // painted bottom-up: the last gradient in CSS is the lowest
            fieldHost.Children.Add(FieldLight(1, .30, .34, .22, .30, .34, .70));
            fieldHost.Children.Add(FieldLight(1, .62, .62, .70, .38, .46, .70));
            fieldHost.Children.Add(FieldLight(3, .75, .86, .08, .46, .60, .72));
            fieldHost.Children.Add(FieldLight(2, .70, .18, .88, .42, .52, .70));
            lower.Children.Add(fieldHost);

            // .art: the picture, cover-fitted at 62% 30%, 24 px larger on every side
            artHost = new Canvas { ClipToBounds = false };
            artImage = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(artImage, BitmapScalingMode.HighQuality);
            artImage.RenderTransformOrigin = new Point(.5, .5);
            artScale = new ScaleTransform(1.04, 1.04); artShift = new TranslateTransform();
            artImage.RenderTransform = new TransformGroup { Children = { artScale, artShift } };
            if (Look.Shader("Grade") != null && !Trial("noworldfx")) artImage.Effect = artGrade = new GradeEffect();
            artHost.Children.Add(artImage);
            lower.Children.Add(artHost);

            // .tint, soft-light over field and picture
            if (Look.Shader("Blend") != null && !Trial("noworldfx")) lower.Effect = tintFx = new BlendEffect { C3 = c3, C1 = c1, C2 = c2 };
            world.Children.Add(lower);

            ribbonsHost = BuildRibbons();
            world.Children.Add(ribbonsHost);
            // .grain, overlay over everything below the shade
            if (Look.Shader("Blend") != null && !Trial("noworldfx")) world.Effect = grainFx = new BlendEffect { Size = new Point4D(1, 1, 0, .07) };
            scene.Children.Add(world);

            // .shade: left, bottom and top darkening for legibility
            shadeHost = new Grid();
            shadeHost.Children.Add(new Rectangle { Fill = Css(90, (0, A(.80)), (.34, A(.38)), (.60, A(0))) });
            shadeHost.Children.Add(new Rectangle { Fill = Css(0, (0, A(.78)), (.42, A(0))) });
            shadeHost.Children.Add(new Rectangle { Fill = Css(180, (0, A(.5)), (.12, A(0))) });
            scene.Children.Add(shadeHost);

            backdrop.Children.Add(blurHosts);
            backdrop.Children.Add(scene);
            // the blurred copies are made when a surface first asks for one: each is a live layer redrawn with the world

            backdrop.SizeChanged += (s, e) => LayoutWorld();
            W.MouseMove += (s, e) => Parallax(e.GetPosition(W));
            W.MouseLeave += (s, e) => { pointer = new Point(-999, -999); QueuePointerLight(true); };
            W.DpiChanged += (s, e) => LayoutWorld();
            artPalette = null;
            ApplyWorld(current ?? "home", false);
        }

        static Color A(double a) => Color.FromArgb((byte)Math.Round(a * 255), 6, 4, 11);

        Rectangle FieldLight(int which, double alpha, double cx, double cy, double rx, double ry, double end)
        {
            var b = new RadialGradientBrush { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = rx, RadiusY = ry };
            b.GradientStops.Add(SceneStop(which, alpha, 0));
            b.GradientStops.Add(SceneStop(which, 0, end));
            return new Rectangle { Fill = b };
        }

        // CSS linear-gradient(angle, stops) laid over a box: the gradient line runs through the centre at the CSS angle and
        // reaches the corners, so it is recomputed for the box's size (WPF's relative mapping would skew it).
        internal static LinearGradientBrush Css(double angle, params (double at, Color c)[] stops)
        {
            var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
            foreach (var s in stops) b.GradientStops.Add(new GradientStop(s.c, s.at));
            b.SetValue(CssAngle, angle);
            return b;
        }
        internal static readonly DependencyProperty CssAngle = DependencyProperty.RegisterAttached("CssAngle", typeof(double), typeof(Shell), new PropertyMetadata(double.NaN));
        internal static void FitCss(LinearGradientBrush b, double w, double h)
        {
            double a = (double)b.GetValue(CssAngle); if (double.IsNaN(a) || b.IsFrozen) return;
            double r = a * Math.PI / 180, sx = Math.Sin(r), sy = -Math.Cos(r);
            double len = Math.Abs(w * sx) + Math.Abs(h * sy);
            var c = new Point(w / 2, h / 2);
            b.StartPoint = new Point(c.X - sx * len / 2, c.Y - sy * len / 2);
            b.EndPoint = new Point(c.X + sx * len / 2, c.Y + sy * len / 2);
        }
        // every CSS-angled brush painted on a shape or border follows that element's size
        internal static void FitAll(FrameworkElement e)
        {
            void Fit(object _, SizeChangedEventArgs __)
            {
                foreach (var b in BrushesOf(e).OfType<LinearGradientBrush>()) FitCss(b, e.ActualWidth, e.ActualHeight);
            }
            e.SizeChanged += Fit;
        }
        static IEnumerable<Brush> BrushesOf(FrameworkElement e)
        {
            if (e is Shape s) { yield return s.Fill; yield return s.Stroke; }
            if (e is Border b) { yield return b.Background; yield return b.BorderBrush; }
            if (e is Panel p) yield return p.Background;
        }

        Grid BuildRibbons()
        {
            var cv = new Canvas { Width = 1600, Height = 1000 };
            var defs = new[]
            {
                new[] { (0.0, Hex("#007B2FF7")), (.35, Hex("#9B5BFF")), (.7, Hex("#FF3D8B")), (1.0, Hex("#00FF8A3D")) },
                new[] { (0.0, Hex("#00FF8A3D")), (.5, Hex("#FFB36B")), (1.0, Hex("#00FF3D8B")) },
                new[] { (0.0, Hex("#002FD6C1")), (.5, Hex("#8AA8FF")), (1.0, Hex("#00C06BFF")) },
            };
            Brush G(int i)
            {
                var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                foreach (var (at, c) in defs[i]) b.GradientStops.Add(new GradientStop(c, at));
                b.Freeze(); return b;
            }
            const string p1 = "M-80,760 C260,560 520,900 860,640 S1380,300 1700,420", p2 = "M-60,880 C340,760 700,980 1040,780 S1500,620 1700,700", p3 = "M-40,300 C300,420 640,180 980,330 S1460,520 1680,260";
            var glow = new Canvas { Width = 1600, Height = 1000, Opacity = .9, Effect = Trial("noblur") ? null : new BlurEffect { Radius = 14 * BlurK, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance } };
            glow.Children.Add(Ribbon(p1, G(0), 26)); glow.Children.Add(Ribbon(p2, G(1), 18));
            cv.Children.Add(glow);
            cv.Children.Add(Ribbon(p1, G(0), 3)); cv.Children.Add(Ribbon(p2, G(1), 2));
            var r3 = Ribbon(p3, G(2), 1.5); r3.Opacity = .8; cv.Children.Add(r3);
            var vb = new Viewbox { Stretch = Stretch.UniformToFill, Child = cv };
            var host = new Grid { ClipToBounds = true, RenderTransform = ribbonShift = new TranslateTransform() };
            host.Children.Add(vb);
            return host;
        }
        readonly List<Path> ribbonPaths = new List<Path>();
        Path Ribbon(string d, Brush b, double width)
        {
            var p = new Path { Data = Geometry.Parse(d), Stroke = b, StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            p.StrokeDashArray = new DoubleCollection { 2400 / width, 2400 / width };
            ribbonPaths.Add(p);
            return p;
        }
        // stroke-dasharray 2400, drawn in 2.2 s with cubic-bezier(.3,.6,.2,1)
        void DrawRibbons()
        {
            foreach (var p in ribbonPaths)
            {
                double full = 2400 / p.StrokeThickness;
                if (Motion.Still) { p.StrokeDashOffset = 0; continue; }
                p.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(full, 0, Motion.Ms(Motion.Mode == "reduced" ? 140 : 2200)) { EasingFunction = Motion.Sway });
            }
        }

        // a blurred copy of the world at a fraction of the window's resolution (the stronger the blur, the smaller)
        Brush BlurCopy(int sigma)
        {
            double f = sigma >= 20 ? 4 : sigma >= 6 ? 2 : 1;
            var src = new VisualBrush(scene) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
            var rect = new Rectangle { Fill = src, Effect = sigma == 0 || Trial("noblur") ? null : new BlurEffect { Radius = sigma * BlurK / f, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance } };
            var host = new Grid { ClipToBounds = true, Tag = f, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            host.Children.Add(rect);
            blurHosts.Children.Add(host);
            return new BitmapCacheBrush(host) { BitmapCache = new BitmapCache(1) };
        }

        void LayoutWorld()
        {
            if (scene == null) return;
            double w = scene.ActualWidth, h = scene.ActualHeight; if (w < 2 || h < 2) return;
            fieldHost.Margin = new Thickness(-w * .1, -h * .1, -w * .1, -h * .1);
            foreach (var r in shadeHost.Children.OfType<Rectangle>()) FitCss((LinearGradientBrush)r.Fill, w, h);
            if (tintFx != null) tintFx.Size = new Point4D(w, h, tintFx.Size.Z, 0);
            if (grainFx != null) grainFx.Size = new Point4D(w, h, 0, oled ? 0 : .07);
            LayoutArtImage(w, h);
            // the world composed once and reused until it changes: a reading that changes on a page then redraws that page,
            // not the picture's, the tint's and the grain's shaders over the whole window. Up to the size a texture can have
            // (the field reaches 10% past the window on each side).
            // WPF sizes a cache by the primary display's DPI, read once: on a monitor with a higher scale the cache is
            // rendered at the window's own pixels, or the scene would be magnified and soft.
            var dpi = VisualTreeHelper.GetDpi(scene);
            double at = Math.Max(dpi.DpiScaleX, dpi.DpiScaleY) / PrimaryDpiScale;
            bool cache = w * 1.2 * dpi.DpiScaleX <= 8192 && h * 1.2 * dpi.DpiScaleY <= 8192 && !Trial("nocache");
            var had = scene.CacheMode as BitmapCache;
            if (!cache) scene.CacheMode = null;
            else if (had == null || Math.Abs(had.RenderAtScale - at) > .001)
            {
                scene.CacheMode = new BitmapCache(at);
                Log.W(string.Format(System.Globalization.CultureInfo.InvariantCulture, "world cache: {0:0}x{1:0} px, scale {2:0.##} (window dpi {3:0.##}, primary {4:0.##})",
                    w * 1.2 * dpi.DpiScaleX, h * 1.2 * dpi.DpiScaleY, at, dpi.DpiScaleX, PrimaryDpiScale));
            }
            // the blurred copies: a margin of 3 sigma around the window keeps the edges from fading to black
            foreach (var host in blurHosts.Children.OfType<Grid>())
            {
                double f = (double)host.Tag;
                host.Width = Math.Ceiling(w / f); host.Height = Math.Ceiling(h / f);
                var rect = (Rectangle)host.Children[0];
                double pad = (rect.Effect as BlurEffect)?.Radius ?? 0;
                rect.Margin = new Thickness(-pad); rect.Width = host.Width + pad * 2; rect.Height = host.Height + pad * 2;
                ((VisualBrush)rect.Fill).Viewbox = new Rect(-pad * f, -pad * f, w + 2 * pad * f, h + 2 * pad * f);
            }
        }
        static double? primaryDpi;
        static double PrimaryDpiScale
        {
            get
            {
                if (primaryDpi == null)
                {
                    uint d = 0;
                    try { d = GetDpiForSystem(); } catch (EntryPointNotFoundException) { }
                    primaryDpi = d > 0 ? d / 96.0 : 1;
                }
                return primaryDpi.Value;
            }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForSystem();

        void LayoutArtImage(double w, double h)
        {
            if (artSource == null) return;
            double bw = w + 48, bh = h + 48, iw = artSource.PixelWidth, ih = artSource.PixelHeight;
            double s = Math.Max(bw / iw, bh / ih);
            artImage.Width = iw * s; artImage.Height = ih * s;
            Canvas.SetLeft(artImage, -24 + (bw - iw * s) * .62);
            Canvas.SetTop(artImage, -24 + (bh - ih * s) * .30);
        }

        // ---------- state: Home or a page, picture or light only, scene colours ----------
        string artKey;
        void ApplyWorld(string key, bool animate)
        {
            if (scene == null) return;
            // Risparmio (and software drawing): the scene takes its new colours at once instead of
            // cross-fading every gradient stop, brush and shader for over a second on each section change;
            // the colours themselves, and Qualità massima, are unchanged
            animate &= !Eco && (RenderCapability.Tier >> 16) >= 2;
            bool home = key == "home";
            var p = Custom.ImagePath("home_bg") ?? Custom.ImagePath("cover");
            if (p != artKey)
            {
                artKey = p;
                artSource = p == null ? null : Custom.Load(p, 3840);
                artImage.Source = artSource;
                artPalette = artSource == null ? null : Palette(artSource);
                LayoutArtImage(scene.ActualWidth, scene.ActualHeight);
            }
            bare = artSource == null;
            oled = Cfg.Flag("oled", false);
            var state = (home ? "home" : "away") + (bare ? " bare" : "") + (oled ? " oled" : "");
            bool first = worldState == "";
            atHome = home;
            Scene(SceneOf(key), animate && !first);
            if (state == worldState) return;
            worldState = state;
            animate &= !first && !Motion.Still;

            var ease = new Bezier(.25, .1, .25, 1);
            Animate(artImage, UIElement.OpacityProperty, bare ? 0 : home ? 1 : .42, 700, ease, animate);
            if (artGrade != null)
            {
                var to = home ? new Point4D(1, 1, 1, 0) : new Point4D(.62, .5, 1.05, 0);
                if (animate) artGrade.BeginAnimation(GradeEffect.GradeProperty, new Point4DAnimation(to, Motion.Ms(700)) { EasingFunction = ease });
                else { artGrade.BeginAnimation(GradeEffect.GradeProperty, null); artGrade.Grade = to; }
            }
            if (!home) { Animate(artShift, TranslateTransform.XProperty, 0, 900, Motion.Drift, animate); Animate(artShift, TranslateTransform.YProperty, 0, 900, Motion.Drift, animate); }
            if (tintFx != null)
            {
                var to = new Point4D(scene.ActualWidth, scene.ActualHeight, home ? 0 : .14, 0);
                if (animate) tintFx.BeginAnimation(BlendEffect.SizeProperty, new Point4DAnimation(to, Motion.Ms(700)) { EasingFunction = ease });
                else { tintFx.BeginAnimation(BlendEffect.SizeProperty, null); tintFx.Size = to; }
            }
            if (grainFx != null) grainFx.Size = new Point4D(scene.ActualWidth, scene.ActualHeight, 0, oled ? 0 : .07);
            Animate(ribbonsHost, UIElement.OpacityProperty, bare ? 1 : .42, 800, ease, animate);
            Animate(shadeHost, UIElement.OpacityProperty, bare ? .35 : home ? 1 : .7, 600, ease, animate);
            fieldHost.Opacity = oled ? .3 : 1;
            ((Rectangle)fieldHost.Children[0]).Fill = new SolidColorBrush(oled ? Colors.Black : Hex("#0A0614"));
            ((Canvas)((Viewbox)ribbonsHost.Children[0]).Child).Children[0].Visibility = oled ? Visibility.Collapsed : Visibility.Visible;
            if (!home) { Animate(fieldShift, TranslateTransform.XProperty, 0, 1200, Motion.Out, animate); Animate(fieldShift, TranslateTransform.YProperty, 0, 1200, Motion.Out, animate); Animate(ribbonShift, TranslateTransform.XProperty, 0, 1000, Motion.Out, animate); Animate(ribbonShift, TranslateTransform.YProperty, 0, 1000, Motion.Out, animate); }
        }
        static void Animate(Animatable o, DependencyProperty dp, double to, double ms, IEasingFunction e, bool animate, int fps = 0)
        {
            if (animate) { var a = new DoubleAnimation(to, Motion.Ms(ms)) { EasingFunction = e }; if (fps > 0) Timeline.SetDesiredFrameRate(a, fps); o.BeginAnimation(dp, a); }
            else { o.BeginAnimation(dp, null); o.SetValue(dp, to); }
        }
        static void Animate(UIElement o, DependencyProperty dp, double to, double ms, IEasingFunction e, bool animate, int fps = 0)
        {
            if (animate) { var a = new DoubleAnimation(to, Motion.Ms(ms)) { EasingFunction = e }; if (fps > 0) Timeline.SetDesiredFrameRate(a, fps); o.BeginAnimation(dp, a); }
            else { o.BeginAnimation(dp, null); o.SetValue(dp, to); }
        }

        // the game scene takes its colours from the picture, mixed with the brand so the identity holds; inner scenes lose the pink
        void Scene(string name, bool animate)
        {
            sceneName = name;
            Color n1, n2, n3, na;
            if (name == "gestione") { n1 = Hex("#6E5BFF"); n2 = Hex("#3D8BFF"); n3 = Hex("#A04DFF"); na = Hex("#9A8CFF"); }
            else if (name == "sistema") { n1 = Hex("#1FBFB0"); n2 = Hex("#3D7BFF"); n3 = Hex("#35D08F"); na = Hex("#43D9C8"); }
            else
            {
                var g = artPalette ?? new[] { Hex("#FF3D8B"), Hex("#FF8A3D"), Hex("#7B2FF7") };
                n1 = Oklab(g[0], Hex("#FF3D8B"), .45); n2 = Oklab(g[1], Hex("#FF8A3D"), .45); n3 = Oklab(g[2], Hex("#7B2FF7"), .40); na = Hex("#FF3D8B");
            }
            if (n1 == c1 && n2 == c2 && n3 == c3 && na == acc) return;
            c1 = n1; c2 = n2; c3 = n3; acc = na;
            animate &= !Motion.Still;
            var d = Motion.Mode == "reduced" ? Motion.Ms(140) : Motion.Ambient;
            sceneStops.RemoveAll(x => !x.stop.TryGetTarget(out _));
            sceneBrushes.RemoveAll(x => !x.brush.TryGetTarget(out _));
            foreach (var (stopRef, which, alpha, white) in sceneStops)
            {
                if (!stopRef.TryGetTarget(out var stop)) continue;
                var to = Mix(SceneColor(which), alpha, white);
                if (animate && !stop.IsFrozen) stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, d) { EasingFunction = Motion.InOut });
                else if (!stop.IsFrozen) { stop.BeginAnimation(GradientStop.ColorProperty, null); stop.Color = to; }
            }
            foreach (var (brushRef, which, alpha, white) in sceneBrushes)
            {
                if (!brushRef.TryGetTarget(out var brush)) continue;
                var to = Mix(SceneColor(which), alpha, white);
                if (animate && !brush.IsFrozen) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, d) { EasingFunction = Motion.InOut });
                else if (!brush.IsFrozen) { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
            }
            if (tintFx != null)
                foreach (var (dp, c) in new[] { (BlendEffect.C1Property, c1), (BlendEffect.C2Property, c2), (BlendEffect.C3Property, c3) })
                {
                    if (animate) tintFx.BeginAnimation(dp, new ColorAnimation(c, d) { EasingFunction = Motion.InOut });
                    else { tintFx.BeginAnimation(dp, null); tintFx.SetValue(dp, c); }
                }
            SceneChanged?.Invoke();
        }
        internal event Action SceneChanged;

        // color-mix(in oklab, a p, b)
        static Color Oklab(Color a, Color b, double p)
        {
            double[] A = ToOklab(a), B = ToOklab(b);
            var m = new double[3]; for (int i = 0; i < 3; i++) m[i] = A[i] * p + B[i] * (1 - p);
            return FromOklab(m);
        }
        static double Lin(byte v) { double c = v / 255.0; return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        static byte Gam(double c) { c = Math.Max(0, Math.Min(1, c)); c = c <= .0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - .055; return (byte)Math.Round(c * 255); }
        static double[] ToOklab(Color c)
        {
            double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
            double l = Math.Pow(.4122214708 * r + .5363325363 * g + .0514459929 * b, 1 / 3.0);
            double m = Math.Pow(.2119034982 * r + .6806995451 * g + .1073969566 * b, 1 / 3.0);
            double s = Math.Pow(.0883024619 * r + .2817188376 * g + .6299787005 * b, 1 / 3.0);
            return new[] { .2104542553 * l + .7936177850 * m - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s, .0259040371 * l + .7827717662 * m - .8086757660 * s };
        }
        static Color FromOklab(double[] o)
        {
            double l = Math.Pow(o[0] + .3963377774 * o[1] + .2158037573 * o[2], 3);
            double m = Math.Pow(o[0] - .1055613458 * o[1] - .0638541728 * o[2], 3);
            double s = Math.Pow(o[0] - .0894841775 * o[1] - 1.2914855480 * o[2], 3);
            return Color.FromRgb(Gam(4.0767416621 * l - 3.3077115913 * m + .2309699292 * s), Gam(-1.2684380046 * l + 2.6097574011 * m - .3413193965 * s), Gam(-.0041960863 * l - .7034186147 * m + 1.7076147010 * s));
        }

        // artPalette(): three weighted colours of a 48x27 copy (bottom right, bottom left, top band), saturated as in the design
        static Color[] Palette(BitmapSource src)
        {
            try
            {
                var small = new TransformedBitmap(new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0), new ScaleTransform(48.0 / src.PixelWidth, 27.0 / src.PixelHeight));
                int w = small.PixelWidth, h = small.PixelHeight; var px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
                Color Band(int y0, int y1, int x0, int x1)
                {
                    double r = 0, g = 0, b = 0, n = 0;
                    for (int y = y0 * h / 27; y < Math.Min(h, y1 * h / 27); y++)
                        for (int x = x0 * w / 48; x < Math.Min(w, x1 * w / 48); x++)
                        {
                            int o = (y * w + x) * 4; double B = px[o], G = px[o + 1], R = px[o + 2];
                            double wt = (Math.Max(R, Math.Max(G, B)) - Math.Min(R, Math.Min(G, B))) / 255 + .05;
                            r += R * wt; g += G * wt; b += B * wt; n += wt;
                        }
                    var c = new[] { r / n, g / n, b / n }; double mx = c.Max(), mn = c.Min();
                    for (int i = 0; i < 3; i++) c[i] = Math.Min(255, mn + (c[i] - mn) * 1.7 * (255 / Math.Max(80, mx)));
                    return Color.FromRgb((byte)Math.Round(c[0]), (byte)Math.Round(c[1]), (byte)Math.Round(c[2]));
                }
                return new[] { Band(18, 27, 24, 48), Band(14, 27, 0, 20), Band(0, 9, 0, 48) };
            }
            catch (Exception e) { Log.W("palette: " + e.Message); return null; }
        }

        // while the game runs the world steps back: darker picture, faint ribbons
        bool gaming;
        void Gaming(bool on)
        {
            if (scene == null || gaming == on) return;
            gaming = on;
            bool animate = !Motion.Still;
            if (artGrade != null)
            {
                var to = on ? new Point4D(.5, .38, 1, 0) : atHome ? new Point4D(1, 1, 1, 0) : new Point4D(.62, .5, 1.05, 0);
                if (animate) artGrade.BeginAnimation(GradeEffect.GradeProperty, new Point4DAnimation(to, Motion.Scene) { EasingFunction = Motion.Out });
                else { artGrade.BeginAnimation(GradeEffect.GradeProperty, null); artGrade.Grade = to; }
            }
            Animate(ribbonsHost, UIElement.OpacityProperty, on ? .1 : bare ? 1 : .42, 600, Motion.Out, animate);
        }

        // ---------- pointer: parallax on Home, the light on glass rims everywhere ----------
        internal Point pointer = new Point(-999, -999);
        Point pointerApplied = new Point(-999, -999); bool pointerQueued;
        double px, py; bool parallaxQueued; DateTime parallaxAt = DateTime.MinValue;
        System.Windows.Threading.DispatcherTimer parallaxTimer;
        internal readonly WeakViews PointerViews = new WeakViews();
        // MouseMove can arrive far more often than the screen redraws (a gaming mouse sends a thousand a second):
        // keep only the latest point and light the glass once, at render priority, so clicks are never queued behind it.
        void QueuePointerLight(bool force = false)
        {
            if (pointerQueued) return;
            if (!force && pointer.X >= 0 && Math.Abs(pointer.X - pointerApplied.X) < 2 && Math.Abs(pointer.Y - pointerApplied.Y) < 2) return;
            pointerQueued = true;
            W.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() =>
            {
                pointerQueued = false;
                if (pointer.X >= 0 && Math.Abs(pointer.X - pointerApplied.X) < 2 && Math.Abs(pointer.Y - pointerApplied.Y) < 2) return;
                pointerApplied = pointer;
                PointerViews.Run(null, true);
            }));
        }
        void Parallax(Point p)
        {
            pointer = p;
            QueuePointerLight();
            if (!atHome || !Motion.Full || Run.Running || Eco || parallaxQueued) return;
            parallaxQueued = true;
            // the six long drifts are restarted at most about sixty times a second, even on a 240 Hz screen:
            // more restarts only reset their easing and keep the whole scene repainting
            double wait = 16 - (DateTime.Now - parallaxAt).TotalMilliseconds;
            if (wait <= 0)
                W.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(ApplyParallax));
            else
            {
                if (parallaxTimer == null)
                {
                    parallaxTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render, W.Dispatcher);
                    parallaxTimer.Tick += (s, e) => { parallaxTimer.Stop(); ApplyParallax(); };
                }
                parallaxTimer.Interval = TimeSpan.FromMilliseconds(wait);
                parallaxTimer.Start();
            }
        }
        void ApplyParallax()
        {
            parallaxQueued = false;
            if (!atHome || !Motion.Full || Run.Running || Eco || pointer.X < 0) return;
            double w = W.ActualWidth, h = W.ActualHeight; if (w < 2 || h < 2) return;
            double nx = pointer.X / w - .5, ny = pointer.Y / h - .5;
            if (Math.Abs(nx - px) < .004 && Math.Abs(ny - py) < .004) return;
            px = nx; py = ny; parallaxAt = DateTime.Now;
            Animate(fieldShift, TranslateTransform.XProperty, px * 18, 1200, Motion.Out, true, 60); Animate(fieldShift, TranslateTransform.YProperty, py * 12, 1200, Motion.Out, true, 60);
            Animate(ribbonShift, TranslateTransform.XProperty, px * -8, 1000, Motion.Out, true, 60); Animate(ribbonShift, TranslateTransform.YProperty, py * -5, 1000, Motion.Out, true, 60);
            Animate(artShift, TranslateTransform.XProperty, px * -16, 900, Motion.Drift, true, 60); Animate(artShift, TranslateTransform.YProperty, py * -10, 900, Motion.Drift, true, 60);
        }
    }

    // Point4D has no stock animation; the grade and tint effects need one.
    public class Point4DAnimation : AnimationTimeline
    {
        public Point4D To { get; set; }
        public IEasingFunction EasingFunction { get; set; }
        public Point4DAnimation() { }
        public Point4DAnimation(Point4D to, TimeSpan d) { To = to; Duration = d; }
        public override Type TargetPropertyType => typeof(Point4D);
        protected override Freezable CreateInstanceCore() => new Point4DAnimation { To = To, EasingFunction = EasingFunction };
        protected override void CloneCore(Freezable source) { base.CloneCore(source); var s = (Point4DAnimation)source; To = s.To; EasingFunction = s.EasingFunction; }
        public override object GetCurrentValue(object from, object to, AnimationClock clock)
        {
            var a = (Point4D)from; double t = clock.CurrentProgress ?? 1; if (EasingFunction != null) t = EasingFunction.Ease(t);
            return new Point4D(a.X + (To.X - a.X) * t, a.Y + (To.Y - a.Y) * t, a.Z + (To.Z - a.Z) * t, a.W + (To.W - a.W) * t);
        }
    }
}
