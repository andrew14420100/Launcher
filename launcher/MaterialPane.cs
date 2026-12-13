using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Impostazioni · Qualità degli effetti: the four materials side by side, each with a sample of its surface; the one in
        // force is marked, and Automatica says what it picked on this PC and why
        UIElement MaterialPane()
        {
            var chosen = Cfg["material", "auto"] == "vetro" ? "auto" : Cfg["material", "auto"];
            var auto = AutoMaterial(out var why);
            var options = new[]
            {
                ("auto", "Automatica", "Consigliata", "Ora " + MaterialName(auto) + " su questo PC: " + why + "."),
                ("liquido", "Vetro liquido", "GPU · basso", "Rifrazione, luci che seguono il mouse."),
                ("leggero", "Vetro leggero", "GPU · minimo", "Sfocatura fissa, nessuna rifrazione."),
                ("opaco", "Opaco", "Nessun costo", "Superfici piene, ideale in remoto."),
            };

            var head = new Grid { Margin = new Thickness(0, 0, 0, 14), Tag = new RowInfo { Label = "Qualità degli effetti", Help = "Automatica, vetro liquido, vetro leggero o opaco." } };
            head.Children.Add(new TextBlock { Text = "Qualità degli effetti", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display") });
            head.Children.Add(new TextBlock { Text = "Non cambia l'identità grafica: cambia solo quanto lavora la scheda video", FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(170, 0, 0, 0) });

            var grid = new UniformGrid { Columns = options.Length, Rows = 0 };
            foreach (var (key, name, badge, about) in options)
            {
                bool on = key == chosen;
                var body = new StackPanel();
                var sample = new Grid { Height = 58, Margin = new Thickness(0, 4, 0, 14) };
                sample.Children.Add(MaterialSample(key == "auto" ? auto : key));
                sample.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -10, -6, 0), Padding = new Thickness(7, 2, 7, 3),
                    CornerRadius = new CornerRadius(6), Background = Frozen("#E6140C22"), BorderBrush = Frozen("#33FFFFFF"), BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = badge, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Ink }
                });
                body.Children.Add(sample);
                body.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink });
                body.Children.Add(new TextBlock { Text = about, FontSize = 12, Foreground = Ink3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                var face = new Border
                {
                    CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 16, 16, 14), Child = body,
                    BorderBrush = on ? Frozen("#7BEDBE") : ProfileEdge, BorderThickness = new Thickness(on ? 1.5 : 1), Background = on ? Frozen("#142FD6A0") : ProfileFill
                };
                var btn = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(0, 0, 12, 0), Content = face };
                AutomationProperties(btn, "Qualità degli effetti: " + name + (on ? ", in uso" : ""));
                if (!on)
                {
                    btn.MouseEnter += (s, e) => face.Background = ProfileHover;
                    btn.MouseLeave += (s, e) => face.Background = ProfileFill;
                }
                var k = key;
                btn.Click += (s, e) =>
                {
                    if (k == chosen) return;
                    Cfg["material"] = k; autoMaterial = null;
                    Log.W("material " + k);
                    Reload();
                };
                grid.Children.Add(btn);
            }
            ((Button)grid.Children[grid.Children.Count - 1]).Margin = new Thickness(0);
            grid.SizeChanged += (s, e) =>
            {
                // .mats.m4: two columns below a 1280 px window, as in the prototype
                int cols = e.NewSize.Width < 620 || W.ActualWidth < 1280 ? 2 : options.Length;
                if (grid.Columns == cols) return;
                grid.Columns = cols;
                for (int i = 0; i < grid.Children.Count; i++) ((Button)grid.Children[i]).Margin = new Thickness(0, 0, (i + 1) % cols == 0 ? 0 : 12, cols < options.Length && i < cols ? 12 : 0);
            };
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(grid);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
        }

        // a still sample of each material: the liquid one lit from above with a bright rim, the light one a flat veil, the
        // opaque one a solid surface
        static FrameworkElement MaterialSample(string material)
        {
            var g = new Grid();
            if (material == "liquido")
            {
                g.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = new LinearGradientBrush(Color.FromArgb(0x70, 0x9A, 0x8C, 0xB8), Color.FromArgb(0x40, 0x5A, 0x4C, 0x78), 90) });
                g.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1, 1.25, 1, 1), BorderBrush = new LinearGradientBrush(Color.FromArgb(0xB0, 255, 255, 255), Color.FromArgb(0x18, 255, 255, 255), 90) });
            }
            else if (material == "leggero")
            {
                g.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = Frozen("#3A2E2445") });
                g.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = Frozen("#33FFFFFF") });
            }
            else
            {
                g.Children.Add(new Border { CornerRadius = new CornerRadius(12), Background = Frozen("#FF171024"), BorderThickness = new Thickness(1), BorderBrush = Frozen("#1FFFFFFF") });
            }
            return g;
        }
    }
}
