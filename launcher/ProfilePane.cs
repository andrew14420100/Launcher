using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        static readonly Brush ProfileEdge = Frozen("#24FFFFFF"), ProfileFill = Frozen("#0DFFFFFF"), ProfileHover = Frozen("#17FFFFFF"),
            ProfileOnEdge = Frozen("#FF5FA2"), ProfileOnFill = Frozen("#26FF3D8B"), ChipFill = Frozen("#1CFFFFFF");

        // Grafica · Profilo: four starting points; the one whose values are all in force is marked, a click applies another,
        // and under each the last benchmark taken with it
        UIElement ProfilePane(Dictionary<string, EngineSetting> all)
        {
            var g = Hw?.Main;
            var profiles = GraphicsProfiles.For(g?.Vendor, g?.Name, k => all.TryGetValue(k, out var s) ? s.Values : null);
            if (profiles.Count == 0) return null;
            var history = Bench.History();

            var head = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            head.Children.Add(new TextBlock { Text = "Profilo", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display") });
            head.Children.Add(new TextBlock { Text = "Solo opzioni documentate dal motore · i valori misurati arrivano dal benchmark", FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(90, 0, 0, 0) });

            var grid = new UniformGrid { Columns = profiles.Count, Rows = 0 };
            var cards = new List<(GraphicsProfile p, Border face, Border tick)>();
            Action mark = () =>
            {
                Func<string, string> cur = k => all.TryGetValue(k, out var s) ? s.Value : null;
                foreach (var c in cards)
                {
                    bool on = c.p.Matches(cur);
                    c.face.BorderBrush = on ? ProfileOnEdge : ProfileEdge; c.face.BorderThickness = new Thickness(on ? 1.5 : 1);
                    c.face.Background = on ? ProfileOnFill : ProfileFill;
                    c.tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                }
            };
            foreach (var p in profiles)
            {
                var body = new DockPanel { LastChildFill = false };
                var title = new Grid();
                title.Children.Add(new TextBlock { Text = p.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display"), Margin = new Thickness(0, 0, 26, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                var tick = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
                    Child = new Path { Data = Geometry.Parse("M5.5,10.2 L8.6,13.2 L14.6,7"), Stroke = Frozen("#1A0F2E"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round } };
                title.Children.Add(tick);
                DockPanel.SetDock(title, Dock.Top); body.Children.Add(title);
                var about = new TextBlock { Text = p.About, FontSize = 12.5, Foreground = Ink3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
                DockPanel.SetDock(about, Dock.Top); body.Children.Add(about);
                var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                foreach (var s in p.Settings.Where(s => s.chip != null))
                    chips.Children.Add(new Border { Background = ChipFill, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(0, 0, 6, 6),
                        Child = new TextBlock { Text = s.chip, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ink2 } });
                DockPanel.SetDock(chips, Dock.Top); body.Children.Add(chips);
                var m = GraphicsProfiles.LastMeasured(p, history);
                var measured = new TextBlock { FontSize = 12.5, Foreground = m == null ? Ink3 : Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
                    Text = m == null ? "Non ancora misurato" : "Media " + Math.Round(m.Avg) + " FPS · 5% più bassi " + Math.Round(m.Low),
                    ToolTip = m == null ? null : m.At.ToString("d MMMM, HH:mm", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " · " + m.Settings + " · " + m.Engine };
                DockPanel.SetDock(measured, Dock.Bottom); body.Children.Add(measured);

                var face = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 14), MinHeight = 172, Child = body, BorderBrush = ProfileEdge, BorderThickness = new Thickness(1), Background = ProfileFill };
                var btn = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Margin = new Thickness(0, 0, 12, 0), Content = face,
                    ToolTip = string.Join(" · ", p.Settings.Select(s => s.key + " = " + s.value)) };
                AutomationProperties(btn, "Profilo " + p.Name);
                btn.MouseEnter += (s, e) => { if (face.BorderBrush != ProfileOnEdge) face.Background = ProfileHover; };
                btn.MouseLeave += (s, e) => { if (face.BorderBrush != ProfileOnEdge) face.Background = ProfileFill; };
                var pp = p;
                btn.Click += (s, e) =>
                {
                    if (Run.Running) { Toast("Le modifiche valgono anche durante il gioco: il motore le legge subito", "info"); }
                    var f = EngineSettings.Open(SettingsFile);
                    foreach (var x in pp.Settings) f.Set(x.key, x.value, all[x.key].Section);
                    f.Save();
                    Log.W("graphics profile " + pp.Name + ": " + string.Join(", ", pp.Settings.Select(x => x.key + "=" + x.value)));
                    Toast("Profilo " + pp.Name + " applicato");
                    Rebuild();
                };
                cards.Add((p, face, tick));
                grid.Children.Add(btn);
            }
            // the last card has no gap after it; four in a row on a wide page, two on a narrow one
            ((Button)grid.Children[grid.Children.Count - 1]).Margin = new Thickness(0);
            grid.SizeChanged += (s, e) =>
            {
                int cols = e.NewSize.Width < 620 && profiles.Count > 2 ? 2 : profiles.Count;
                if (grid.Columns == cols) return;
                grid.Columns = cols;
                for (int i = 0; i < grid.Children.Count; i++) ((Button)grid.Children[i]).Margin = new Thickness(0, 0, (i + 1) % cols == 0 ? 0 : 12, cols < profiles.Count && i < cols ? 12 : 0);
            };
            mark();

            var bench = Btn("Misura con il benchmark", () => GoTo("perf", "Benchmark"), false);
            bench.HorizontalAlignment = HorizontalAlignment.Right; bench.Margin = new Thickness(0, 14, 0, 0);
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(grid); stack.Children.Add(bench);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
        }
        // the label of a row whose option the engine documents, followed by the MOTORE · VERIFICATA mark of the design
        static readonly Brush VerFill = Frozen("#1A2FD6A0"), VerEdge = Frozen("#592FD6A0"), VerInk = Frozen("#7BEDBE");
        FrameworkElement Verified(FrameworkElement row)
        {
            if (!(row is Grid g) || !(g.Children[0] is StackPanel left) || left.Children.Count == 0 || !(left.Children[0] is TextBlock label)) return row;
            left.Children.RemoveAt(0);
            label.VerticalAlignment = VerticalAlignment.Center;
            var line = new WrapPanel();
            line.Children.Add(label);
            line.Children.Add(new Border { Background = VerFill, BorderBrush = VerEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(8, 1, 0, 1), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Il motore legge questa opzione e ne documenta l'effetto",
                Child = new TextBlock { Text = "MOTORE · VERIFICATA", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = VerInk } });
            left.Children.Insert(0, line);
            return row;
        }
        static void AutomationProperties(UIElement e, string name) { System.Windows.Automation.AutomationProperties.SetName(e, name); }
        static T Named<T>(T e, string id, string name) where T : UIElement { System.Windows.Automation.AutomationProperties.SetAutomationId(e, id); System.Windows.Automation.AutomationProperties.SetName(e, name); return e; }

        // the profile in force, for the benchmark's record (null when the values match none)
        string CurrentProfileName()
        {
            try
            {
                var ini = EngineSettings.Open(SettingsFile);
                string from; var all = EngineSettings.Options(ini, out from).GroupBy(s => s.Key).ToDictionary(x => x.Key, x => x.First());
                var g = Hw?.Main;
                return GraphicsProfiles.For(g?.Vendor, g?.Name, k => all.TryGetValue(k, out var s) ? s.Values : null)
                    .FirstOrDefault(p => p.Matches(k => all.TryGetValue(k, out var s) ? s.Value : null))?.Name;
            }
            catch (Exception e) { Log.W("graphics profile: " + e.Message); return null; }
        }
    }
}
