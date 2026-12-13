using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Diagnostica: the six checks at a glance, made when the page opens, each leading to where it is explained or fixed
        UIElement DiagSummary()
        {
            var items = new List<(string name, string detail, bool ok, Action go)>();
            if (Hw != null)
            {
                var deps = Diag.Dependencies(Hw);
                var win = deps.FirstOrDefault(d => d.name.StartsWith("Windows a"));
                items.Add(("Sistema", Hw.Os, win.name == null || win.ok, () => GoTo("diag", "Sistema")));
                var miss = deps.Where(d => !d.ok).ToList();
                items.Add(("Dipendenze", miss.Count == 0 ? deps.Count + " controlli superati" : "Manca: " + miss[0].name + (miss.Count > 1 ? " e altre " + (miss.Count - 1) : ""), miss.Count == 0, () => GoTo("diag", "Dipendenze")));
            }
            else items.Add(("Sistema", "Rilevamento dell'hardware…", true, () => GoTo("diag", "Sistema")));
            var engMiss = Runner.MissingEngineFiles();
            items.Add(("Motore", engMiss.Count == 0 ? (P.Port?.Name ?? "GIMZZY") + " " + Updater.Installed().version : "Mancano " + engMiss.Count + " file in bin\\", engMiss.Count == 0, () => Show("files")));
            items.Add(("File del gioco", Game.Ok ? (Game.Title ?? Game.ExeName ?? "Trovati") : "Cartella del gioco da indicare", Game.Ok, () => Show("files")));
            string bad = null; try { bad = Options.Validate(Options.Load()); } catch (Exception e) { bad = e.Message; }
            items.Add(("Configurazione", bad == null ? "options.ini valido" : "options.ini da correggere", bad == null, () => Show("graphics")));
            long free = Util.FreeBytes(Cfg.CacheDir);
            items.Add(("Spazio sul disco", free < 0 ? "Disco della cache non raggiungibile" : Util.Size(free) + " liberi", free >= (5L << 30), () => Show("cache")));

            int problems = items.Count(i => !i.ok);
            var head = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            head.Children.Add(new TextBlock { Text = problems == 0 ? "Controllo: tutto in ordine" : "Controllo: " + (problems == 1 ? "una cosa da vedere" : problems + " cose da vedere"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = problems == 0 ? Ink2 : Warn });
            head.Children.Add(new TextBlock { Text = "Adesso, all'apertura della pagina", FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right });

            var grid = new UniformGrid { Columns = 3 };
            foreach (var it in items)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
                var tone = it.ok ? Ok : Warn;
                var c = tone is SolidColorBrush sb ? sb.Color : Colors.White;
                var mark = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                    Child = Icons.Draw(it.ok ? Icons.Stroke["check"] : Icons.Stroke["warn"], 13, tone, 2) };
                g.Children.Add(mark);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = it.name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink });
                sp.Children.Add(new TextBlock { Text = it.detail, FontSize = 12, Foreground = Ink3, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
                Grid.SetColumn(sp, 1); g.Children.Add(sp);
                var face = new Border { Child = g, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 11, 14, 12), Background = Frozen("#0DFFFFFF"), BorderBrush = Frozen("#1FFFFFFF"), BorderThickness = new Thickness(1) };
                var b = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Content = face, Margin = new Thickness(0, 0, 10, 10) };
                AutomationProperties(b, it.name + ": " + it.detail);
                var go = it.go; b.Click += (s, e) => go();
                b.MouseEnter += (s, e) => face.Background = Frozen("#17FFFFFF"); b.MouseLeave += (s, e) => face.Background = Frozen("#0DFFFFFF");
                grid.Children.Add(b);
            }
            grid.SizeChanged += (s, e) => { int cols = e.NewSize.Width < 700 ? 2 : 3; if (grid.Columns != cols) grid.Columns = cols; };
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(grid);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 12, 10), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
        }
    }
}
