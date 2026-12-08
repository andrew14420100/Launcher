using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GimzzyFix;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Fix e miglioramenti: how many of the fixes are in the installed engine, as a ring, and in words what is left
        UIElement FixHero(List<FixReport> rep, string engineVersion, string verifiedAt)
        {
            int total = rep.Count;
            int present = rep.Count(r => r.State == FixState.Applied || r.State == FixState.Integrated);
            int broken = rep.Count(r => r.State == FixState.Incompatible || r.State == FixState.UpdateNeeded);
            var ring = PerfRing("", "");
            var box = (Grid)((Grid)ring.root).Children[0];
            ((Grid)ring.root).Children.Remove(box);
            box.Margin = new Thickness(0, 0, 24, 0);
            ring.set(total == 0 ? double.NaN : (double)present / total, present.ToString());
            var value = box.Children.OfType<TextBlock>().First();
            value.Margin = new Thickness(0, 0, 0, 12); value.FontSize = 20;
            box.Children.Add(new TextBlock { Text = "DI " + total, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 26, 0, 0) });

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(box);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string head = total == 0 ? "Nessun fix nel catalogo"
                : present == total ? "Tutti i fix sono applicati"
                : (total - present - broken) > 0 ? (total - present - broken) + " fix da applicare"
                : broken + (broken == 1 ? " fix non compatibile" : " fix non compatibili");
            text.Children.Add(new TextBlock { Text = head, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display"), TextWrapping = TextWrapping.Wrap });
            var parts = new List<string> { "Motore " + (engineVersion ?? "?"), broken == 0 ? "nessun conflitto" : broken + " da aggiornare per questa build" };
            if (verifiedAt != null && DateTime.TryParse(verifiedAt, out var at))
                parts.Add("ultima verifica " + (at.Date == DateTime.Today ? "oggi alle " + at.ToString("HH:mm") : "il " + at.ToString("d MMMM", System.Globalization.CultureInfo.GetCultureInfo("it-IT"))));
            text.Children.Add(new TextBlock { Text = string.Join(" · ", parts), FontSize = 13, Foreground = Ink2, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(text, 1); g.Children.Add(text);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(24, 20, 24, 20), Child = g, Margin = new Thickness(0, 0, 0, 16) });
        }
    }
}
