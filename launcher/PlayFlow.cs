using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using GimzzyFix;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // Avvio e audio: what pressing GIOCA does, in order, each step with the setting in force and a way to it
        UIElement LaunchFlow()
        {
            int fixes = -1;
            try { fixes = EngineReport().Count(r => (r.State == FixState.Applied || r.State == FixState.Integrated) && !(r.Def.HasSwitch && SwitchUsable(r) && !FixSwitches.On(Cfg, r.Def.Id))); }
            catch (Exception e) { Log.W("launch flow: " + e.Message); }
            var after = Cfg["after_launch", "minimize"];
            var steps = new List<(string name, string state, string icon, Action go)>
            {
                ("Backup", Saves.Get("backup_auto", "on") == "on" ? "Copia dei salvataggi" : "Disattivato", Icons.Stroke["salvataggi"], () => Show("saves")),
                ("Fix", fixes < 0 ? "Stato non leggibile" : fixes == 0 ? "Nessuno attivo" : fixes == 1 ? "1 attivo" : fixes + " attivi", Icons.Stroke["fix"], () => Show("fixes")),
                ("Shader", !Options.Has("shader_wait") ? "Come il motore" : Options.Get("shader_wait") == "skip" ? "Si gioca subito" : "Attende la compilazione", Icons.Stroke["shader"],
                    () => GoTo("play", "Attendi la compilazione degli shader")),
                ("Avvio", (Cfg["console", "series-x"] == "series-s" ? "Xbox Series S" : "Xbox Series X") + " · " + (Resolution == "default" ? "risoluzione del gioco" : Resolution.Replace("x", "×")), Icons.Stroke["avvio"],
                    () => GoTo("play", "Console emulata")),
                ("Launcher", after == "close" ? "Si chiude" : after == "stay" ? "Resta aperto" : "Riduci a icona", Icons.Section.TryGetValue("schermo", out var scr) ? scr : Icons.Stroke["impostazioni"],
                    () => GoTo("play", "Dopo l'avvio")),
            };

            var head = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            head.Children.Add(new TextBlock { Text = "Cosa succede quando premi Gioca", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display") });
            head.Children.Add(new TextBlock { Text = "Ogni passaggio apre l'impostazione che lo controlla", FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(280, 0, 0, 0) });

            // the line runs behind the circles, from the first centre to the last
            var row = new Grid();
            var line = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 0, 0), RadiusX = 1, RadiusY = 1,
                Fill = new LinearGradientBrush(Hex("#9B5CFF"), Hex("#FF5FA2"), 0) { Opacity = .8 } };
            Grid.SetColumnSpan(line, steps.Count);
            for (int i = 0; i < steps.Count; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(line);
            row.SizeChanged += (s, e) => { double half = e.NewSize.Width / steps.Count / 2; line.Margin = new Thickness(half, 22, half, 0); };
            for (int i = 0; i < steps.Count; i++)
            {
                var st = steps[i];
                var dot = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), HorizontalAlignment = HorizontalAlignment.Center,
                    Background = new LinearGradientBrush(Hex("#B04DFF"), Hex("#FF5FA2"), 45), BorderBrush = Frozen("#66FFFFFF"), BorderThickness = new Thickness(1),
                    Child = Icons.Draw(st.icon, 18, Brushes.White, 1.8) };
                var sp = new StackPanel();
                sp.Children.Add(dot);
                sp.Children.Add(new TextBlock { Text = st.name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 2) });
                sp.Children.Add(new TextBlock { Text = st.state, FontSize = 12, Foreground = Ink3, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) });
                var b = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Content = sp, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
                AutomationProperties(b, st.name + ": " + st.state);
                var go = st.go; b.Click += (s, e) => go();
                b.MouseEnter += (s, e) => dot.BorderBrush = Brushes.White; b.MouseLeave += (s, e) => dot.BorderBrush = Frozen("#66FFFFFF");
                Grid.SetColumn(b, i); row.Children.Add(b);
            }
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(row);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
        }
    }
}
