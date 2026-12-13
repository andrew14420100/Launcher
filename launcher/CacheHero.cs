using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Shader e cache: the cache's size as a ring against the room it has on its disk, the pipelines ready and when the
        // last one was written, with the driver they were compiled for (a new driver makes the card compile them again)
        (UIElement pane, Action<long, long, long, DateTime?> show) CacheHero()
        {
            var ring = PerfRing("", "");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var box = (Grid)((Grid)ring.root).Children[0];
            ((Grid)ring.root).Children.Remove(box);
            box.Margin = new Thickness(0, 0, 22, 0);
            g.Children.Add(box);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var big = new TextBlock { Text = "Calcolo della cache…", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display") };
            var small = new TextBlock { FontSize = 13, Foreground = Ink2, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            text.Children.Add(big); text.Children.Add(small);
            Grid.SetColumn(text, 1); g.Children.Add(text);
            var pane = Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(24, 20, 24, 20), Child = g, Margin = new Thickness(0, 0, 0, 16) });
            var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
            return (pane, (bytes, free, pipelines, newest) =>
            {
                double gb = bytes / 1073741824.0;
                ring.set(free > 0 ? (double)bytes / (bytes + free) : double.NaN, bytes < (1L << 30) ? Util.Size(bytes) : gb.ToString(gb >= 10 ? "0" : "0.0", it) + " GB");
                big.Text = pipelines > 0 ? pipelines.ToString("N0", it) + (pipelines == 1 ? " pipeline pronta" : " pipeline pronte") : "Nessuna pipeline in cache";
                var d = Hw?.Main;
                small.Text = (newest != null ? "Ultima compilata il " + newest.Value.ToString("d MMMM", it) : "Si compilano al primo avvio del gioco")
                    + (d?.Driver != null ? " · driver " + (d.Vendor == "NVIDIA" ? Hw.NvidiaVersion(d.Driver) : d.Driver) : "")
                    + (free >= 0 ? " · " + Util.Size(free) + " liberi sul disco" : "");
            });
        }

        static DateTime? NewestFile(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => (DateTime?)File.GetLastWriteTime(f)).DefaultIfEmpty(null).Max() : null; }
            catch (Exception e) { Log.W("cache newest: " + e.Message); return null; }
        }
    }
}
