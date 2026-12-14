using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GimzzyFix;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        static readonly Brush PadLine = Frozen("#9EFFFFFF"), PadFill = Frozen("#12FFFFFF"), PadHot = Frozen("#FF5FA2"), PadHotFill = Frozen("#33FF3D8B");

        // Controlli: the controller drawn in line, the touchpad lit when it opens the map, and what is in force beside it.
        // Everything on the right is read from the engine's fixes, the options and the controllers Windows sees.
        // The fix report is NOT read here: the first EngineReport() streams the whole engine program
        // (over a hundred megabytes, SHA-256 and markers in one pass), which used to block this page's
        // first opening for seconds. The pane is built at once with "Lettura…" placeholders and the
        // caller hands the report to the third callback when the background read lands.
        (UIElement pane, Action<List<Pad>> pads, Action<List<FixReport>> report) ControllerHero()
        {

            // the drawing: 330 × 190, scaled to fit
            var c = new Canvas { Width = 330, Height = 196 };
            Action<Shape, double, double> put = (s, x, y) => { Canvas.SetLeft(s, x); Canvas.SetTop(s, y); c.Children.Add(s); };
            c.Children.Add(new Path { Stroke = PadLine, StrokeThickness = 1.6, Fill = PadFill, StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse("M78,34 L252,34 C284,34 300,52 308,82 L326,150 C332,176 314,192 292,188 C276,185 264,172 252,158 L236,140 L94,140 L78,158 C66,172 54,185 38,188 C16,192 -2,176 4,150 L22,82 C30,52 46,34 78,34 Z") });
            Func<double, Ellipse> ring = d => new Ellipse { Width = d, Height = d, Stroke = PadLine, StrokeThickness = 1.6 };
            put(ring(36), 68, 58); put(new Ellipse { Width = 12, Height = 12, Fill = PadLine }, 80, 70);
            put(ring(36), 190, 98); put(new Ellipse { Width = 12, Height = 12, Fill = PadLine }, 202, 110);
            c.Children.Add(new Path { Fill = PadLine, Data = Geometry.Parse("M60,104 h10 v-10 h8 v10 h10 v8 h-10 v10 h-8 v-10 h-10 Z") });
            foreach (var (x, y) in new[] { (254.0, 58.0), (240.0, 72.0), (268.0, 72.0), (254.0, 86.0) }) put(ring(14), x - 7 + 6, y - 7 + 6);
            var pad = new Rectangle { Width = 76, Height = 38, RadiusX = 8, RadiusY = 8, StrokeThickness = 1.6, Stroke = PadLine, Fill = Brushes.Transparent };
            put(pad, 127, 44);
            var touchLine = new Line { X1 = 165, Y1 = 14, X2 = 165, Y2 = 44, Stroke = PadHot, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 }, Visibility = Visibility.Collapsed };
            c.Children.Add(touchLine);
            var touchLabel = new TextBlock { Text = "Touchpad: mappa", FontSize = 12, Foreground = Ink2, Visibility = Visibility.Collapsed };
            Canvas.SetLeft(touchLabel, 172); Canvas.SetTop(touchLabel, 0); c.Children.Add(touchLabel);
            var art = new Viewbox { Child = c, Stretch = Stretch.Uniform, MaxWidth = 340, MaxHeight = 200, Margin = new Thickness(6, 4, 28, 4), VerticalAlignment = VerticalAlignment.Center };

            var facts = new Grid { VerticalAlignment = VerticalAlignment.Center };
            facts.ColumnDefinitions.Add(new ColumnDefinition()); facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock connected = null, icons = null, touch = null, mouseFree = null; RowDefinition mouseFreeRow = null;
            Func<string, string, TextBlock> fact = (k, v) =>
            {
                int r = facts.RowDefinitions.Count; facts.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
                var a = new TextBlock { Text = k, FontSize = 13.5, Foreground = Ink3, VerticalAlignment = VerticalAlignment.Center };
                var b = new TextBlock { Text = v, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(16, 0, 0, 0) };
                Grid.SetRow(a, r); Grid.SetRow(b, r); Grid.SetColumn(b, 1); facts.Children.Add(a); facts.Children.Add(b);
                return b;
            };
            connected = fact("Collegato", "Rilevamento…");
            icons = fact("Icone dei tasti", "Lettura…");
            touch = fact("Touchpad del DualSense", "Lettura…");
            if (Options.Has("keyboard")) fact("Mouse e tastiera", Options.Get("keyboard") == "on" ? "Attivi" : "Disattivati");
            // the F2 row exists only when the fix is on: kept collapsed (height 0) until the report says so,
            // so the facts keep their order and nothing jumps when the background read lands
            mouseFree = fact("Liberare il mouse", "F2");
            mouseFreeRow = facts.RowDefinitions[facts.RowDefinitions.Count - 1]; mouseFreeRow.Height = new GridLength(0);
            foreach (UIElement el in facts.Children) if (Grid.GetRow(el) == facts.RowDefinitions.Count - 1) el.Visibility = Visibility.Collapsed;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(art); Grid.SetColumn(facts, 1); g.Children.Add(facts);
            // a narrow page puts the facts under the drawing
            g.SizeChanged += (s, e) =>
            {
                bool narrow = e.NewSize.Width < 560;
                if (narrow == (Grid.GetRow(facts) == 1)) return;
                if (narrow) { g.ColumnDefinitions[1].Width = new GridLength(0); if (g.RowDefinitions.Count == 0) { g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition()); } Grid.SetColumn(facts, 0); Grid.SetRow(facts, 1); facts.Margin = new Thickness(0, 14, 0, 0); }
                else { g.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star); Grid.SetColumn(facts, 1); Grid.SetRow(facts, 0); facts.Margin = new Thickness(0); }
            };
            var pane = Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(26, 22, 26, 22), Child = g, Margin = new Thickness(0, 0, 0, 16) });
            return (pane, list =>
            {
                if (connected == null) return;
                var p = list.FirstOrDefault();
                connected.Text = p == null ? "Nessun controller" : (list.Count > 1 ? p.Name + " + " + (list.Count - 1) : p.Name + " · " + p.Connection);
                connected.Foreground = p == null ? Ink3 : Ink;
            }, rep =>
            {
                // the engine's fix report, read in the background by the caller; null when it could not be read
                Func<string, bool> on = id =>
                {
                    var r = rep?.FirstOrDefault(x => x.Def.Id == id); if (r == null) return false;
                    bool present = r.State == FixState.Applied || r.State == FixState.Integrated;
                    return present && !(r.Def.HasSwitch && SwitchUsable(r) && !FixSwitches.On(Cfg, r.Def.Id));
                };
                bool touchpad = on("dualsense-touchpad");
                pad.StrokeThickness = touchpad ? 1.8 : 1.6;
                pad.Stroke = touchpad ? PadHot : PadLine;
                pad.Fill = touchpad ? PadHotFill : Brushes.Transparent;
                touchLine.Visibility = touchLabel.Visibility = touchpad ? Visibility.Visible : Visibility.Collapsed;
                icons.Text = rep == null ? "Non disponibile" : on("ps5-prompts") ? "PlayStation" : "Xbox";
                touch.Text = rep == null ? "Non disponibile" : touchpad ? "Apre la mappa" : "Come il gioco";
                bool f2 = rep != null && on("f2-mouse-release");
                mouseFreeRow.Height = new GridLength(f2 ? 30 : 0);
                foreach (UIElement el in facts.Children) if (Grid.GetRow(el) == facts.RowDefinitions.Count - 1) el.Visibility = f2 ? Visibility.Visible : Visibility.Collapsed;
            });
        }
    }
}
