using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Motore e file: how the game's disk is shared between the game, the engine with its fixes and backups, the shader
        // cache, everything else and the free room. Folders on another disk are left out of this bar, not counted twice.
        static (DateTime at, string key, List<(string label, long bytes)> parts, string drive, long total, long free) diskSeen;

        UIElement DiskPane()
        {
            var title = new TextBlock { Text = "Spazio sul disco", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink };
            var right = new TextBlock { FontSize = 12.5, Foreground = Ink3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var head = new Grid(); head.Children.Add(title); head.Children.Add(right);
            var bar = new Grid { Height = 12, Margin = new Thickness(0, 16, 0, 12), ClipToBounds = true };
            var track = new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)) };
            bar.Children.Add(track);
            var legend = new WrapPanel();
            legend.Children.Add(new TextBlock { Text = "Misura delle cartelle…", FontSize = 12.5, Foreground = Ink3 });
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(bar); stack.Children.Add(legend);
            var pane = Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = stack, Margin = new Thickness(0, 0, 0, 16) });

            var gameDir = Game?.Dir; var cacheDir = Cfg.CacheDir;
            var engineDirs = new[] { P.Bin, P.Backups, System.IO.Path.Combine(P.FixRoot, "UserData", "fix") };
            var key = gameDir + "|" + cacheDir + "|" + string.Join("|", engineDirs);
            Action<(DateTime, string, List<(string, long)>, string, long, long)> show = r =>
            {
                var (_, _, parts, drive, total, free) = r;
                title.Text = "Spazio sul disco " + drive.TrimEnd('\\');
                if (total <= 0) { legend.Children.Clear(); legend.Children.Add(new TextBlock { Text = "Spazio del disco non leggibile.", FontSize = 12.5, Foreground = Ink3 }); return; }
                right.Text = Util.Size(free) + " liberi su " + Util.Size(total);
                long known = parts.Sum(p => p.Item2);
                var all = parts.Concat(new[] { ("Altri file", Math.Max(0, total - free - known)) }).ToList();
                var colors = new[] { Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0xFF, 0x3D, 0x8B), Color.FromRgb(0xFF, 0x8A, 0x3D), Color.FromRgb(0x5A, 0x55, 0x70) };
                var segs = new StackPanel { Orientation = Orientation.Horizontal };
                legend.Children.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    var brush = new SolidColorBrush(colors[Math.Min(i, colors.Length - 1)]); brush.Freeze();
                    var frac = (double)all[i].Item2 / total;
                    if (frac > 0)
                    {
                        var seg = new Rectangle { Fill = brush, VerticalAlignment = VerticalAlignment.Stretch };
                        seg.Tag = frac; segs.Children.Add(seg);
                    }
                    legend.Children.Add(LegendKey(brush, all[i].Item1 + " " + Util.Size(all[i].Item2)));
                }
                legend.Children.Add(LegendKey(track.Background, "Libero " + Util.Size(free)));
                // the segments take their share of the bar's width as the bar is laid out
                var host = new Border { CornerRadius = new CornerRadius(6), Child = segs, HorizontalAlignment = HorizontalAlignment.Left };
                bar.Children.Clear(); bar.Children.Add(track); bar.Children.Add(host);
                SizeChangedEventHandler fit = (s, e) =>
                {
                    double width = bar.ActualWidth;
                    foreach (Rectangle seg in segs.Children) seg.Width = Math.Max(2, width * (double)seg.Tag);
                    bar.Clip = new RectangleGeometry(new Rect(0, 0, width, bar.ActualHeight), 6, 6);
                };
                bar.SizeChanged += fit;
                if (bar.ActualWidth > 0) fit(bar, null);
            };
            if (diskSeen.key == key && DateTime.UtcNow - diskSeen.at < TimeSpan.FromMinutes(2)) { show(diskSeen); return pane; }
            Bg(() =>
            {
                var root = gameDir != null && Directory.Exists(gameDir) ? System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(gameDir)) : System.IO.Path.GetPathRoot(P.Root);
                Func<string, bool> here = d => d != null && Directory.Exists(d) && string.Equals(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(d)), root, StringComparison.OrdinalIgnoreCase);
                Func<string, string, bool> inside = (d, outer) => outer != null && System.IO.Path.GetFullPath(d).TrimEnd('\\').StartsWith(System.IO.Path.GetFullPath(outer).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
                long game = here(gameDir) ? Util.DirSize(gameDir).bytes : 0;
                // a folder inside the game's is already counted with the game
                long engine = engineDirs.Where(d => here(d) && !inside(d, gameDir)).Sum(d => Util.DirSize(d).bytes);
                long cache = here(cacheDir) && !inside(cacheDir, gameDir) ? Util.DirSize(cacheDir).bytes : 0;
                long total = -1, free = -1;
                try { var di = new DriveInfo(root); total = di.TotalSize; free = di.AvailableFreeSpace; } catch (Exception e) { Log.W("disk: " + e.Message); }
                var parts = new List<(string, long)> { ("Gioco", game), ("Motore e fix", engine), ("Cache shader", cache) };
                return (DateTime.UtcNow, key, parts, root, total, free);
            }, r => { diskSeen = r; show(r); }, e => { legend.Children.Clear(); legend.Children.Add(new TextBlock { Text = "Spazio non misurato: " + e.Message, FontSize = 12.5, Foreground = Ink3 }); });
            return pane;
        }

        static FrameworkElement LegendKey(Brush tone, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4) };
            sp.Children.Add(new Rectangle { Width = 9, Height = 9, RadiusX = 2, RadiusY = 2, Fill = tone, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = Ink2 });
            return sp;
        }
    }
}
