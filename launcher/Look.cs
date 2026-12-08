using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace GimzzyLauncher
{
    // The type and the glass of the approved design, carried inside the executable.
    public static class Look
    {
        static string fontDir;

        // Archivo at the widths the design uses (font-stretch 108/112/118/125 %): static instances of the OFL variable font,
        // written once next to the user's temp files because WPF loads embedded fonts only from a folder or a pack URI.
        public static FontFamily Archivo(int width)
        {
            try
            {
                if (fontDir == null)
                {
                    var asm = Assembly.GetExecutingAssembly();
                    var dir = Path.Combine(Path.GetTempPath(), "GIMZZY-fonts-" + AppInfo.LauncherVersion);
                    Directory.CreateDirectory(dir);
                    foreach (var name in asm.GetManifestResourceNames())
                    {
                        if (!name.StartsWith("fonts/") || !name.EndsWith(".ttf")) continue;
                        var file = Path.Combine(dir, name.Substring(6));
                        using (var s = asm.GetManifestResourceStream(name))
                        {
                            if (File.Exists(file) && new FileInfo(file).Length == s.Length) continue;
                            using (var f = File.Create(file)) s.CopyTo(f);
                        }
                    }
                    fontDir = dir;
                }
                return new FontFamily(new Uri(fontDir.TrimEnd('\\') + "\\"), "./#Archivo W" + width + ", Segoe UI Variable Display, Segoe UI");
            }
            catch (Exception e)
            {
                Log.W("fonts: " + e.Message);
                return new FontFamily("Segoe UI Variable Display, Segoe UI");
            }
        }

        static readonly System.Collections.Generic.Dictionary<string, PixelShader> shaders = new System.Collections.Generic.Dictionary<string, PixelShader>();
        // A compiled shader from the build (shaders/<name>.ps); null when the build has none, and the surface then keeps its plain blur.
        internal static PixelShader Shader(string name)
        {
            if (shaders.TryGetValue(name, out var ps)) return ps;
            ps = null;
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("shaders/" + name + ".ps");
            if (s == null) Log.W("glass: shader " + name + " not in this build");
            else
            {
                try { ps = new PixelShader(); ps.SetStreamSource(s); ps.Freeze(); }
                catch (Exception e) { Log.W("glass: shader " + name + " not loaded: " + e.Message); ps = null; }
            }
            shaders[name] = ps;
            return ps;
        }
        internal static PixelShader LensShader => Shader("Lens");
        public static bool HasLens => LensShader != null;
    }

    // The prototype's LENSES table, one preset per surface.
    public struct LensSpec
    {
        public double Radius, Bezel, Scale, Blur, Saturation, Fringe;
        public LensSpec(double r, double bezel, double scale, double blur, double sat, double ca = 0) { Radius = r; Bezel = bezel; Scale = scale; Blur = blur; Saturation = sat; Fringe = ca; }
        public static readonly LensSpec Rail = new LensSpec(24, 30, 80, 7, 1.9, 0.05);
        public static readonly LensSpec Pill = new LensSpec(18, 16, 40, 3, 1.9);
        public static readonly LensSpec Inspector = new LensSpec(26, 32, 80, 9, 1.8, 0.04);
        public static readonly LensSpec Ready = new LensSpec(26, 28, 70, 7, 1.9);
        public static readonly LensSpec Tile = new LensSpec(22, 24, 56, 6, 1.9);
        public static readonly LensSpec Mat = new LensSpec(16, 18, 44, 2, 1.8);
        public static readonly LensSpec Indicator = new LensSpec(14, 12, 30, 0.6, 1.6, 0.08);
        public static readonly LensSpec Cta = new LensSpec(34, 22, 46, 2, 1.7, 0.06);
        public static readonly LensSpec Knob = new LensSpec(12, 12, 22, 0.4, 1.4);
        public static readonly LensSpec Thumb = new LensSpec(12, 12, 20, 0.4, 1.4);
    }

    public class LensEffect : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LensEffect), 0);
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
        public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register("Shape", typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(1)));
        public static readonly DependencyProperty FringeProperty = DependencyProperty.Register("Fringe", typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(2)));

        public LensEffect(LensSpec spec, double brightness = 0)
        {
            Shape = new Point4D(spec.Radius, spec.Bezel, spec.Scale, spec.Saturation);
            Fringe = new Point4D(spec.Fringe, brightness, 0, 0);
        }
        // The shader is one for every surface, and an effect that holds it is listed by it (ShaderEffect subscribes to its
        // bytecode changes and never lets go): attached only while its surface is on screen, so a page left behind can go.
        public void Attach()
        {
            if (PixelShader != null) return;
            PixelShader = Look.LensShader;
            UpdateShaderValue(InputProperty); UpdateShaderValue(SizeProperty); UpdateShaderValue(ShapeProperty); UpdateShaderValue(FringeProperty);
        }
        public void Detach() { PixelShader = null; }
        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public Point4D Size { get => (Point4D)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
        public Point4D Fringe { get => (Point4D)GetValue(FringeProperty); set => SetValue(FringeProperty, value); }
        public void Resize(double w, double h) { Size = new Point4D(w, h, 0, 0); }
    }

    // CSS filter saturate() brightness() contrast() for the picture behind the pages
    public class GradeEffect : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(GradeEffect), 0);
        public static readonly DependencyProperty GradeProperty = DependencyProperty.Register("Grade", typeof(Point4D), typeof(GradeEffect), new UIPropertyMetadata(new Point4D(1, 1, 1, 0), PixelShaderConstantCallback(0)));
        public GradeEffect() { PixelShader = Look.Shader("Grade"); UpdateShaderValue(InputProperty); UpdateShaderValue(GradeProperty); }
        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public Point4D Grade { get => (Point4D)GetValue(GradeProperty); set => SetValue(GradeProperty, value); }
    }

    // soft-light tint (c3 -> c1 -> c2 at 120deg) and overlay grain over the world
    public class BlendEffect : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(BlendEffect), 0);
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(Point4D), typeof(BlendEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
        public static readonly DependencyProperty C3Property = DependencyProperty.Register("C3", typeof(Color), typeof(BlendEffect), new UIPropertyMetadata(Colors.Black, PixelShaderConstantCallback(1)));
        public static readonly DependencyProperty C1Property = DependencyProperty.Register("C1", typeof(Color), typeof(BlendEffect), new UIPropertyMetadata(Colors.Black, PixelShaderConstantCallback(2)));
        public static readonly DependencyProperty C2Property = DependencyProperty.Register("C2", typeof(Color), typeof(BlendEffect), new UIPropertyMetadata(Colors.Black, PixelShaderConstantCallback(3)));
        public BlendEffect() { PixelShader = Look.Shader("Blend"); foreach (var p in new[] { InputProperty, SizeProperty, C3Property, C1Property, C2Property }) UpdateShaderValue(p); }
        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public Point4D Size { get => (Point4D)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public Color C3 { get => (Color)GetValue(C3Property); set => SetValue(C3Property, value); }
        public Color C1 { get => (Color)GetValue(C1Property); set => SetValue(C1Property, value); }
        public Color C2 { get => (Color)GetValue(C2Property); set => SetValue(C2Property, value); }
    }

    // Text with CSS letter-spacing (WPF has none): runs of text, each with its own weight and brush, every glyph followed by
    // spacing × font size, laid out with the font's own advances.
    public class Spaced : FrameworkElement
    {
        public readonly System.Collections.Generic.List<(string text, FontWeight weight, Brush brush, double spacing)> Runs = new System.Collections.Generic.List<(string, FontWeight, Brush, double)>();
        public FontFamily Family = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public double Size = 14, Spacing, LineHeight;
        public FontStretch Stretch = FontStretches.Normal;
        public Spaced Add(string text, FontWeight weight, Brush brush, double spacing = double.NaN) { Runs.Add((text, weight, brush, spacing)); InvalidateMeasure(); InvalidateVisual(); return this; }
        public void Set(string text, FontWeight weight, Brush brush) { Runs.Clear(); Add(text, weight, brush); }
        double Sp(double run) => double.IsNaN(run) ? Spacing : run;
        public string Text => string.Concat(Runs.ConvertAll(r => r.text));

        FormattedText F(string s, FontWeight w, Brush b)
        {
            var tf = new Typeface(Family, FontStyles.Normal, w, Stretch);
            return new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, Size, b ?? Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        double height;
        protected override Size MeasureOverride(Size available)
        {
            double x = 0; height = LineHeight > 0 ? LineHeight : 0;
            foreach (var r in Runs)
                foreach (var ch in r.text)
                {
                    var f = F(ch.ToString(), r.weight, r.brush);
                    x += f.WidthIncludingTrailingWhitespace + Sp(r.spacing) * Size;
                    if (LineHeight <= 0) height = Math.Max(height, f.Height);
                }
            // CSS adds the spacing after the last glyph too
            return new Size(Math.Ceiling(x), Math.Ceiling(height));
        }
        protected override void OnRender(DrawingContext dc)
        {
            double x = 0;
            foreach (var r in Runs)
                foreach (var ch in r.text)
                {
                    var f = F(ch.ToString(), r.weight, r.brush);
                    double y = LineHeight > 0 ? (LineHeight - f.Height) / 2 : 0;
                    dc.DrawText(f, new Point(x, y));
                    x += f.WidthIncludingTrailingWhitespace + Sp(r.spacing) * Size;
                }
        }
    }
}
