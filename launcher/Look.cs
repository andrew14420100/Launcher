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

        static PixelShader lens; static bool lensTried;
        internal static PixelShader LensShader
        {
            get
            {
                if (lensTried) return lens;
                lensTried = true;
                var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("shaders/Lens.ps");
                if (s == null) { Log.W("glass: lens shader not in this build, refraction off"); return null; }
                try { lens = new PixelShader(); lens.SetStreamSource(s); lens.Freeze(); }
                catch (Exception e) { Log.W("glass: lens shader not loaded: " + e.Message); lens = null; }
                return lens;
            }
        }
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

        public LensEffect(LensSpec spec)
        {
            PixelShader = Look.LensShader;
            Shape = new Point4D(spec.Radius, spec.Bezel, spec.Scale, spec.Saturation);
            Fringe = new Point4D(spec.Fringe, 0, 0, 0);
            UpdateShaderValue(InputProperty); UpdateShaderValue(SizeProperty); UpdateShaderValue(ShapeProperty); UpdateShaderValue(FringeProperty);
        }
        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public Point4D Size { get => (Point4D)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public Point4D Shape { get => (Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
        public Point4D Fringe { get => (Point4D)GetValue(FringeProperty); set => SetValue(FringeProperty, value); }
        public void Resize(double w, double h) { Size = new Point4D(w, h, 0, 0); }
    }
}
