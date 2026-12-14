using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GimzzyLauncher
{
    // The approved design's three materials:
    //   Lg   — liquid glass, the navigation layer: thin tint, refracting bezel, lit rim that follows the pointer, specular and caustic
    //   Slab — frosted slab, the content layer: heavier blur for legibility, same rim language, no refraction
    //   Acr  — menus and dialogs: nearly opaque
    public enum Mat { Lg, Slab, Acr }

    public class Pane : Grid
    {
        readonly Shell sh; readonly Mat mat; readonly double r; readonly LensSpec? lens;
        readonly Canvas backdrop; readonly Rectangle backdropFill; readonly Grid backdropClip;
        readonly RadialGradientBrush pointerFill, pointerRim; readonly double pointerR, rimR;
        readonly Border content, fillBase;
        LensEffect fx;
        double ta;

        public Pane(Shell sh, Mat mat, double radius, LensSpec? lens = null, double ta = .26)
        {
            this.sh = sh; this.mat = mat; r = radius; this.lens = lens; this.ta = ta;
            var cr = new CornerRadius(radius);
            var style = sh.Material; // liquido, leggero, opaco
            bool solid = style == "opaco" || sh.ReduceTransparency;
            bool lite = style == "leggero";

            // outer shadows (box-shadow), drawn first so everything else sits on them
            if (mat == Mat.Lg) { Shadow(0, 2, 6, -2, .35); Shadow(0, 30, 70, -30, .85); }
            else if (mat == Mat.Slab) Shadow(0, 24, 60, -34, .9);
            else Shadow(0, 30, 70, -20, .85);

            // the backdrop: a blurred copy of the world, placed where this surface stands, bent by the lens at the rim
            backdropClip = new Grid { IsHitTestVisible = false };
            backdrop = new Canvas { ClipToBounds = true };
            backdropFill = new Rectangle();
            backdrop.Children.Add(backdropFill);
            backdropClip.Children.Add(backdrop);
            if (!solid)
            {
                bool liquid = mat == Mat.Lg && lens.HasValue && style == "liquido" && Look.HasLens;
                int sigma = mat == Mat.Slab ? 34 : mat == Mat.Acr ? 30 : liquid ? Snap(lens.Value.Blur) : 14;
                backdropFill.Fill = sh.WorldBlur(sigma);
                // light glass is the cheap material: the blurred copy and the tint carry it, without a shader
                // per surface just to saturate and brighten what is behind it
                if (!lite && Look.HasLens && !Shell.Trial("nolens"))
                {
                    // blur(14) saturate(1.9) brightness(1.06) without refraction; the slab: blur(34) saturate(1.35) brightness(.9); menus saturate(1.6)
                    var spec = liquid ? lens.Value : new LensSpec(radius, 1, 0, 0, mat == Mat.Slab ? 1.35 : mat == Mat.Acr ? 1.6 : 1.9);
                    fx = new LensEffect(spec, liquid ? 0 : mat == Mat.Slab ? .9 : mat == Mat.Acr ? 1 : 1.06);
                    var lensFx = fx;
                    Loaded += (s, e) => { lensFx.Attach(); backdrop.Effect = lensFx; };
                    Unloaded += (s, e) => { backdrop.Effect = null; lensFx.Detach(); };
                }
                Children.Add(backdropClip);
                sh.TrackGlass(this);
            }

            // fill
            fillBase = new Border { CornerRadius = cr, IsHitTestVisible = false };
            if (solid) fillBase.Background = new SolidColorBrush(sh.ReduceTransparency && style != "opaco" ? Color.FromArgb(0xED, 16, 11, 28) : Shell.Hex("#171024"));
            else if (mat == Mat.Lg) fillBase.Background = new SolidColorBrush(Color.FromArgb(A(ta), 24, 15, 40));
            else if (mat == Mat.Slab) fillBase.Background = new SolidColorBrush(Color.FromArgb(A(.58), 14, 9, 26));
            else fillBase.Background = new SolidColorBrush(Color.FromArgb(A(.93), 28, 19, 46));
            Children.Add(fillBase);
            if (!solid)
            {
                var sheen = mat == Mat.Lg ? Shell.Css(168, (0, W(.17)), (.34, W(.05)), (.62, W(.025)), (1, W(.08)))
                          : mat == Mat.Slab ? Shell.Css(170, (0, W(.11)), (.30, W(.035)), (1, W(.02)))
                          : Shell.Css(170, (0, W(.10)), (.40, W(.02)), (1, W(.02)));
                Children.Add(Layer(sheen, cr));
            }
            // the light of the pointer on the glass (radial-gradient(420px circle at the pointer, white .12, transparent 62%));
            // Risparmio risorse and the light and opaque materials do without it: it repaints on every move
            bool pointerLight = !solid && !lite && !sh.Eco;
            if (mat == Mat.Lg && pointerLight)
            {
                pointerR = 420;
                pointerFill = PointerLight(.12, .62, pointerR);
                Children.Add(new Border { CornerRadius = cr, Background = pointerFill, IsHitTestVisible = false });
            }
            // specular and caustic (::after): white from the top left, the scene's second colour from the bottom right, the first from the left
            if (mat == Mat.Lg && !solid && !lite)
            {
                Children.Add(Glow(new Point(.24, -.08), .9, .46, Colors.White, .20, .60, 0));
                Children.Add(Glow(new Point(.82, 1.12), .7, .40, default, .38, .70, 2));
                Children.Add(Glow(new Point(0, .70), .6, .50, default, .18, .70, 1));
            }
            // inner light: top edge, bottom edge, sides, a soft inner glow, a shadow inside the bottom (motion.css adds thickness at the rim)
            if (mat == Mat.Lg && !solid)
            {
                Children.Add(Edge(new Thickness(0, 1, 0, 0), .36, cr));
                Children.Add(Edge(new Thickness(0, 0, 0, 1), .06, cr));
                Children.Add(Edge(new Thickness(1, 0, 0, 0), .10, cr));
                Children.Add(Edge(new Thickness(0, 0, 1, 0), .05, cr));
                Children.Add(Edge(new Thickness(1), .04, cr));
                Children.Add(InnerGlow(cr, 24, .05));
                Children.Add(InnerShade(cr));
            }
            else if (mat == Mat.Slab && !solid) { Children.Add(Edge(new Thickness(0, 1, 0, 0), .24, cr)); Children.Add(Edge(new Thickness(1), .07, cr)); }
            else if (mat == Mat.Acr) { Children.Add(Edge(new Thickness(0, 1, 0, 0), .22, cr)); Children.Add(Edge(new Thickness(1), .10, cr)); }

            content = new Border { CornerRadius = cr };
            Children.Add(content);

            // the rim (::before): a ring lit from the top left and, near the pointer, brighter
            if (solid) Children.Add(new Border { CornerRadius = cr, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(W(.12)), IsHitTestVisible = false });
            else if (mat == Mat.Lg)
            {
                var ring = Shell.Css(150, (0, W(.62)), (.30, W(.10)), (.58, W(.03)), (1, default));
                ring.GradientStops[3] = sh.SceneStop(2, 1, 1, .30);
                Children.Add(Rim(ring, 1.25, cr));
                if (pointerLight)
                {
                    rimR = 240; pointerRim = PointerLight(.95, .70, rimR);
                    Children.Add(new Border { CornerRadius = cr, BorderThickness = new Thickness(1.25), BorderBrush = pointerRim, IsHitTestVisible = false });
                }
            }
            else if (mat == Mat.Slab && !lite)
            {
                Children.Add(Rim(Shell.Css(160, (0, W(.30)), (.40, W(0))), 1, cr));
                if (pointerLight)
                {
                    rimR = 300; pointerRim = PointerLight(.55, .70, rimR);
                    Children.Add(new Border { CornerRadius = cr, BorderThickness = new Thickness(1), BorderBrush = pointerRim, IsHitTestVisible = false });
                }
            }

            SizeChanged += (s, e) => Fit();
            if (pointerFill != null || pointerRim != null)
            {
                sh.PointerViews.Add(this, FollowPointer);
                Loaded += (s, e) => FollowPointer();
                IsVisibleChanged += (s, e) => { if (IsVisible) FollowPointer(); };
            }
        }

        public UIElement Child { get => content.Child; set => content.Child = value; }
        public Thickness Padding { get => content.Padding; set => content.Padding = value; }
        public double Tint
        {
            get => ta;
            set { ta = value; if (mat == Mat.Lg && fillBase.Background is SolidColorBrush b && !b.IsFrozen && b.Color.A != 0xED && b.Color != Shell.Hex("#171024")) b.Color = Color.FromArgb(A(value), 24, 15, 40); }
        }

        static byte A(double a) => (byte)Math.Round(Math.Max(0, Math.Min(1, a)) * 255);
        static Color W(double a) => Color.FromArgb(A(a), 255, 255, 255);
        static int Snap(double sigma) => sigma >= 5 ? 7 : sigma >= 1.5 ? 3 : 0;

        Border Layer(Brush b, CornerRadius cr) { var e = new Border { CornerRadius = cr, Background = b, IsHitTestVisible = false }; Shell.FitAll(e); return e; }
        Border Rim(Brush b, double t, CornerRadius cr) { var e = new Border { CornerRadius = cr, BorderThickness = new Thickness(t), BorderBrush = b, IsHitTestVisible = false }; Shell.FitAll(e); return e; }
        static Border Edge(Thickness t, double a, CornerRadius cr) => new Border { CornerRadius = cr, BorderThickness = t, BorderBrush = new SolidColorBrush(W(a)), IsHitTestVisible = false };

        // radial-gradient(rx ry at x y, colour a, transparent end): a scene colour when which > 0
        Border Glow(Point at, double rx, double ry, Color c, double a, double end, int which)
        {
            var g = new RadialGradientBrush { Center = at, GradientOrigin = at, RadiusX = rx, RadiusY = ry };
            if (which == 0) { g.GradientStops.Add(new GradientStop(Color.FromArgb(A(a), c.R, c.G, c.B), 0)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), end)); }
            else { g.GradientStops.Add(sh.SceneStop(which, a, 0)); g.GradientStops.Add(sh.SceneStop(which, 0, end)); }
            return new Border { CornerRadius = new CornerRadius(r), Background = g, IsHitTestVisible = false };
        }
        // inset 0 0 24px rgba(255,255,255,a): rings fading inward
        static UIElement InnerGlow(CornerRadius cr, double size, double a)
        {
            var g = new Grid { IsHitTestVisible = false };
            int steps = 6;
            for (int i = 0; i < steps; i++)
            {
                double inset = size * i / steps, k = Math.Exp(-3.0 * i / steps);
                g.Children.Add(new Border { Margin = new Thickness(inset), CornerRadius = new CornerRadius(Math.Max(0, cr.TopLeft - inset)), BorderThickness = new Thickness(size / steps), BorderBrush = new SolidColorBrush(W(a * k * .55)) });
            }
            return g;
        }
        // inset 0 -18px 30px -24px rgba(0,0,0,.35): a dark band inside the bottom edge
        static UIElement InnerShade(CornerRadius cr)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), .78));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(A(.16), 0, 0, 0), 1));
            return new Border { CornerRadius = cr, IsHitTestVisible = false, Background = g };
        }

        // box-shadow: x y blur spread colour, as a blurred rounded rectangle (rendered small and scaled up when the blur is wide)
        void Shadow(double x, double y, double blur, double spread, double a)
        {
            double sigma = blur / 2, f = sigma >= 10 ? 4 : 1;
            var b = new Border { Background = new SolidColorBrush(Color.FromArgb(A(a), 0, 0, 0)), CornerRadius = new CornerRadius(Math.Max(0, (r + spread) / f)), IsHitTestVisible = false };
            if (!Shell.Trial("noblur")) b.Effect = new BlurEffect { Radius = sigma * Shell.BlurK / f, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            var host = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
            host.Children.Add(b);
            b.CacheMode = new BitmapCache(1);
            host.SizeChanged += (s, e) =>
            {
                double w = Math.Max(0, e.NewSize.Width + spread * 2), h = Math.Max(0, e.NewSize.Height + spread * 2);
                b.Width = w / f; b.Height = h / f;
                b.RenderTransform = new MatrixTransform(f, 0, 0, f, x - spread, y - spread);
            };
            Children.Add(host);
        }

        RadialGradientBrush PointerLight(double a, double end, double radius)
        {
            // the radius never changes: set it here, not on every move of the pointer
            var g = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(-9999, -9999), GradientOrigin = new Point(-9999, -9999), RadiusX = radius, RadiusY = radius };
            g.GradientStops.Add(new GradientStop(W(a), 0)); g.GradientStops.Add(new GradientStop(W(0), end));
            return g;
        }
        bool pointerLit; Point pointerAt = new Point(-9999, -9999);
        void FollowPointer()
        {
            if (!IsVisible) return;
            Point p;
            try { p = sh.W.TranslatePoint(sh.pointer, this); } catch { return; }
            if (sh.pointer.X < -900) p = new Point(-9999, -9999);
            // a surface the light cannot reach is left alone; when the pointer leaves its reach it is put out once
            double reach = Math.Max(pointerFill != null ? pointerR : 0, pointerRim != null ? rimR : 0);
            if (p.X < -reach || p.Y < -reach || p.X > ActualWidth + reach || p.Y > ActualHeight + reach)
            {
                if (!pointerLit) return;
                pointerLit = false; pointerAt = new Point(-9999, -9999);
                var off = new Point(-9999, -9999);
                if (pointerFill != null) pointerFill.Center = pointerFill.GradientOrigin = off;
                if (pointerRim != null) pointerRim.Center = pointerRim.GradientOrigin = off;
                return;
            }
            if (pointerLit && Math.Abs(p.X - pointerAt.X) < .5 && Math.Abs(p.Y - pointerAt.Y) < .5) return;
            pointerLit = true; pointerAt = p;
            if (pointerFill != null) pointerFill.Center = pointerFill.GradientOrigin = p;
            if (pointerRim != null) pointerRim.Center = pointerRim.GradientOrigin = p;
        }

        Size fitted = new Size(double.NaN, double.NaN);
        void Fit()
        {
            double w = ActualWidth, h = ActualHeight;
            if (double.IsNaN(fitted.Width) || Math.Abs(fitted.Width - w) >= .5 || Math.Abs(fitted.Height - h) >= .5)
            {
                fitted = new Size(w, h);
                backdropClip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), Math.Min(r, Math.Min(w, h) / 2), Math.Min(r, Math.Min(w, h) / 2));
                fx?.Resize(w, h);
            }
            Place();
        }
        // keep the copy of the world aligned with where the surface is on screen
        Point last = new Point(double.NaN, double.NaN); Size lastRoot = new Size(double.NaN, double.NaN);
        internal void Place()
        {
            if (!IsVisible || ActualWidth < 1 || ActualHeight < 1) return;
            var root = sh.RootGrid;
            if (root.ActualWidth < 1 || root.ActualHeight < 1) return;
            Point o;
            try { o = TransformToAncestor(root).Transform(new Point(0, 0)); } catch { return; }
            // invariance first: writing the backdrop's size again would invalidate layout on every layout pass
            bool sameRoot = Math.Abs(lastRoot.Width - root.ActualWidth) < .5 && Math.Abs(lastRoot.Height - root.ActualHeight) < .5;
            if (sameRoot && Math.Abs(o.X - last.X) < .5 && Math.Abs(o.Y - last.Y) < .5) return;
            if (!sameRoot) { lastRoot = new Size(root.ActualWidth, root.ActualHeight); backdropFill.Width = root.ActualWidth; backdropFill.Height = root.ActualHeight; }
            last = o;
            Canvas.SetLeft(backdropFill, -o.X); Canvas.SetTop(backdropFill, -o.Y);
        }
    }

    public partial class Shell
    {
        internal Grid RootGrid => rootGrid;
        // Qualità degli effetti: liquid glass, light glass (blur without refraction) or opaque panes. Automatica chooses from
        // the graphics card, the battery, a remote desktop and high contrast, once per start of the window.
        string autoMaterial;
        internal string Material
        {
            get
            {
                if (Trial("opaco")) return "opaco";
                if (Trial("liquido")) return "liquido";
                var m = Cfg["material", "auto"];
                if (m == "liquido" || m == "leggero" || m == "opaco") return m;
                return autoMaterial ?? (autoMaterial = ProfileMaterial(out _));
            }
        }
        static string MaterialName(string m) { return m == "liquido" ? "vetro liquido" : m == "leggero" ? "vetro leggero" : "opaco"; }
        string AutoWhy() { var m = Cfg["material", "auto"]; if (m == "liquido" || m == "leggero" || m == "opaco") return "scelta tua"; ProfileMaterial(out var why); return why; }
        // the material Automatica stands for: the hardware's choice, or the one the graphics profile asks for
        internal string ProfileMaterial(out string why)
        {
            var choice = RenderProfile.Choice(Cfg);
            if (choice == "auto" || SystemParameters.HighContrast) return AutoMaterial(out why);
            why = "profilo grafico " + RenderProfile.Name(choice);
            return choice == "max" ? "liquido" : "leggero";
        }
        // Risparmio risorse, chosen or picked by Automatica: fewer frames of the pointer's parallax and sparser readings
        bool? eco;
        internal bool Eco => eco ?? (eco = RenderProfile.Resolve(Cfg, out _) == "eco").Value;
        internal static string AutoMaterial(out string why)
        {
            if (SystemParameters.HighContrast) { why = "contrasto elevato attivo"; return "opaco"; }
            if ((RenderCapability.Tier >> 16) < 2) { why = "la scheda video non accelera il disegno della finestra"; return "leggero"; }
            // WPF reports tier 2 on Windows' own software renderer too: a display without a vendor driver draws on the CPU
            var adapter = PrimaryAdapter();
            // no adapter found is no proof of acceleration: Automatica starts light rather than liquid and slow
            if (string.IsNullOrWhiteSpace(adapter)) { why = "scheda video non rilevata"; return "leggero"; }
            if (SoftwareAdapters.Any(a => adapter.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0)) { why = "scheda video senza driver del produttore (" + adapter + ")"; return "leggero"; }
            if (SystemParameters.IsRemoteSession) { why = "desktop remoto"; return "leggero"; }
            try
            {
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                if (ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline && ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) { why = "a batteria"; return "leggero"; }
            }
            catch (Exception e) { Log.W("power status: " + e.Message); }
            why = "accelerazione della scheda video disponibile" + (adapter != null ? " (" + adapter + ")" : ""); return "liquido";
        }
        static readonly string[] SoftwareAdapters = { "Basic Display", "Basic Render", "Hyper-V Video", "Remote Display", "Standard VGA" };
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal struct DisplayDevice
        {
            public int cb;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)] public string String;
            public int Flags;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal static extern bool EnumDisplayDevices(string device, int index, ref DisplayDevice dd, int flags);
        // the adapter that drives the primary display, as Windows names it (no WMI: this runs during start)
        internal static string PrimaryAdapter()
        {
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    var dd = new DisplayDevice { cb = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DisplayDevice)) };
                    if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                    if ((dd.Flags & 4) != 0) return dd.String;   // DISPLAY_DEVICE_PRIMARY_DEVICE
                }
            }
            catch (Exception e) { Log.W("display adapter: " + e.Message); }
            return null;
        }
        internal bool ReduceTransparency => Cfg.Flag("transp", false);

        internal Brush WorldBlur(int sigma)
        {
            if (!worldBlur.TryGetValue(sigma, out var b)) { b = BlurCopy(sigma); worldBlur[sigma] = b; LayoutWorld(); }
            return b;
        }

        // surfaces whose backdrop must follow them: after layout, and every frame while something moves
        readonly List<WeakReference<Pane>> panes = new List<WeakReference<Pane>>();
        bool placeQueued, tracking; DateTime trackUntil = DateTime.MinValue; bool rendering;
        internal void TrackGlass(Pane p)
        {
            panes.Add(new WeakReference<Pane>(p));
            if (!tracking)
            {
                tracking = true;
                W.LayoutUpdated += (s, e) => PlaceSoon();
                W.SizeChanged += (s, e) => PlaceSoon();
            }
        }
        void PlaceSoon()
        {
            if (placeQueued) return; placeQueued = true;
            W.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => { placeQueued = false; PlaceAll(); }));
        }
        void PlaceAll()
        {
            for (int i = panes.Count - 1; i >= 0; i--)
            {
                if (!panes[i].TryGetTarget(out var p)) { panes.RemoveAt(i); continue; }
                if (p.IsLoaded && p.IsVisible) p.Place();
            }
        }
        // page transitions and other transforms move surfaces without a layout pass: follow them frame by frame for a while
        internal void FollowGlass(double ms)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            if (until > trackUntil) trackUntil = until;
            if (rendering) return;
            rendering = true;
            CompositionTarget.Rendering += OnFrame;
        }
        void OnFrame(object s, EventArgs e)
        {
            PlaceAll();
            if (DateTime.Now > trackUntil) { CompositionTarget.Rendering -= OnFrame; rendering = false; }
        }
    }
}
