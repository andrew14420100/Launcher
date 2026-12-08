using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        // the launcher's own update as the steps it really goes through: the manifest is found and its signature checked,
        // the package downloaded, its SHA-256 compared, unpacked and checked, handed to GIMZZY Updater, the launcher restarted
        static readonly string[] LuSteps = { "Ricerca", "Firma", "Download", "SHA-256", "Preparazione", "Installazione", "Riavvio" };
        static readonly Brush StepDone = Frozen("#35D08F"), StepIdle = Frozen("#2A2238"), StepEdge = Frozen("#40FFFFFF");
        Action luTrack;

        // how many steps are done and which one is under way (-1: none) for each state
        (int done, int active) LuStage()
        {
            switch (luState)
            {
                case Lu.Checking: return (0, 0);
                case Lu.UpToDate: case Lu.Available: return (2, -1);
                case Lu.Downloading: return (2, 2);
                case Lu.Verifying: return (3, 3);
                case Lu.Waiting: case Lu.Ready: return (5, -1);
                case Lu.Installing: return (5, 5);
                case Lu.Restarting: return (6, 6);
                case Lu.Done: return (7, -1);
                default: return (0, -1);
            }
        }

        UIElement LauncherTrack()
        {
            var title = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 160, 0) };
            var check = Btn("Verifica adesso", () => LauncherCheck(true), false);
            check.HorizontalAlignment = HorizontalAlignment.Right; check.Margin = new Thickness(0);
            var install = Btn("Installa adesso", () => LauncherInstall(false), true);
            install.HorizontalAlignment = HorizontalAlignment.Right; install.Margin = new Thickness(0);
            var head = new Grid { Margin = new Thickness(0, 0, 0, 16) }; head.Children.Add(title); head.Children.Add(check); head.Children.Add(install);

            var row = new Grid();
            var line = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0), Fill = StepEdge };
            var lit = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), Fill = StepDone, Width = 0 };
            for (int i = 0; i < LuSteps.Length; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumnSpan(line, LuSteps.Length); Grid.SetColumnSpan(lit, LuSteps.Length);
            row.Children.Add(line); row.Children.Add(lit);
            var dots = new List<(Border dot, Path tick, TextBlock label)>();
            for (int i = 0; i < LuSteps.Length; i++)
            {
                var tick = new Path { Data = Geometry.Parse("M5.5,10.2 L8.4,13 L14.4,7"), Stroke = Brushes.White, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 20, Height = 20, Margin = new Thickness(-1) };
                var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5), HorizontalAlignment = HorizontalAlignment.Center, Child = tick };
                var label = new TextBlock { Text = LuSteps[i], FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
                var sp = new StackPanel(); sp.Children.Add(dot); sp.Children.Add(label);
                Grid.SetColumn(sp, i); row.Children.Add(sp);
                dots.Add((dot, tick, label));
            }
            var note = new TextBlock { FontSize = 13, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(row); stack.Children.Add(note);

            double colW = 0; int doneNow = 0;
            Action fitLine = () =>
            {
                if (colW <= 0) return;
                line.Margin = new Thickness(colW / 2, 10, colW / 2, 0);
                lit.Margin = new Thickness(colW / 2, 10, 0, 0);
                lit.Width = Math.Max(0, Math.Min(doneNow, LuSteps.Length - 1) * colW);
            };
            row.SizeChanged += (s, e) => { colW = e.NewSize.Width / LuSteps.Length; fitLine(); };
            Action refresh = () =>
            {
                var (done, active) = LuStage();
                doneNow = active >= 0 ? active : done;
                for (int i = 0; i < dots.Count; i++)
                {
                    bool d = i < done && i != active, a = i == active;
                    dots[i].dot.Background = d ? StepDone : a ? (Brush)W.FindResource("AccentBrush") : StepIdle;
                    dots[i].dot.BorderBrush = d ? StepDone : a ? Brushes.White : StepEdge;
                    dots[i].tick.Visibility = d ? Visibility.Visible : Visibility.Collapsed;
                    dots[i].label.Foreground = d || a ? Ink : Ink3;
                }
                fitLine();
                bool busy = luState == Lu.Checking || luState == Lu.Downloading || luState == Lu.Verifying || luState == Lu.Installing || luState == Lu.Restarting;
                title.Text = luState == Lu.UpToDate ? "Il launcher è aggiornato · " + AppInfo.LauncherVersion
                    : luAvail != null && (luState == Lu.Available || luState == Lu.Ready || luState == Lu.Waiting) ? "Launcher " + luAvail.Version + (luState == Lu.Available ? " disponibile" : " pronto")
                    : "Launcher " + AppInfo.LauncherVersion;
                install.Visibility = luAvail != null && !busy && luState != Lu.UpToDate ? Visibility.Visible : Visibility.Collapsed;
                check.Visibility = install.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                check.IsEnabled = !busy;
                var last = LastCheckText();
                note.Text = (StatusText() + (luState == Lu.Idle || luState == Lu.Checking ? "" : " · Ultima verifica: " + last) + ". Ogni passaggio si ferma se la firma o l'impronta non corrispondono.").Replace(".. ", ". ").Replace(". ·", " ·");
            };
            var pane = Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
            pane.Loaded += (s, e) => { luTrack = refresh; refresh(); };
            pane.Unloaded += (s, e) => { if (luTrack == refresh) luTrack = null; };
            return pane;
        }
    }
}
