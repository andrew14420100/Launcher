using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        static (string file, DateTime written, long length, string sha) engineFingerprint;

        // Motore installato: the port and version the game starts with, a short fingerprint of its package (the manifest of
        // its files when there is one, otherwise its program), when it was installed, and whether all its files are there.
        FrameworkElement EngineRow()
        {
            var miss = Runner.MissingEngineFiles();
            var pill = miss.Count == 0 ? StatePill("Completo", Ok) : StatePill(miss.Count == 1 ? "Manca 1 file" : "Mancano " + miss.Count + " file", Warn);
            var row = Row((P.Port?.Name ?? "GIMZZY") + " " + Updater.Installed().version, "Impronta in calcolo…", pill);
            var help = (TextBlock)((StackPanel)((Grid)row).Children[0]).Children[1];
            var file = File.Exists(P.BinManifest) ? P.BinManifest : P.Larp;
            if (!File.Exists(file)) { help.Text = "Il programma del motore non è nella cartella bin."; return row; }
            var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
            var installed = File.GetLastWriteTime(File.Exists(P.VersionIni) ? P.VersionIni : file);
            Action<string> show = sha => help.Text = "Impronta " + sha.Substring(0, 4) + "…" + sha.Substring(sha.Length - 4) + " · installato il " + installed.ToString("d MMMM yyyy", it);
            var fi = new FileInfo(file);
            var seen = engineFingerprint;
            if (seen.file == file && seen.written == fi.LastWriteTimeUtc && seen.length == fi.Length) { show(seen.sha); return row; }
            Bg(() => Util.Sha256(file), sha => { engineFingerprint = (file, fi.LastWriteTimeUtc, fi.Length, sha); show(sha); },
                e => help.Text = "Impronta non calcolata: " + e.Message);
            return row;
        }

        // Backup del motore: an advanced matter, so a single line that opens the backups where they are managed (Aggiornamenti)
        Border BackupLink()
        {
            var card = Card("Backup del motore", "Per tornare a una versione precedente se qualcosa non va.");
            var head = (Grid)((StackPanel)card.Child).Children[0];
            var text = (StackPanel)head.Children[1];
            var title = (TextBlock)text.Children[0];
            text.Children.RemoveAt(0);
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(title);
            line.Children.Add(new Border
            {
                Margin = new Thickness(10, 1, 0, 0), Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "AVANZATE", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Ink3 }
            });
            text.Children.Insert(0, line);
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var chevron = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Grid.SetColumn(chevron, 2); head.Children.Add(chevron);
            card.Padding = new Thickness(22, 4, 18, 14);
            card.Cursor = Cursors.Hand; card.Focusable = true; card.FocusVisualStyle = null;
            System.Windows.Automation.AutomationProperties.SetName(card, "Backup del motore: apri i backup in Aggiornamenti");
            Action open = () => GoTo("updates", "Backup e ripristino del motore");
            card.MouseLeftButtonUp += (s, e) => open();
            card.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter || e.Key == System.Windows.Input.Key.Space) { e.Handled = true; open(); } };
            card.GotKeyboardFocus += (s, e) => chevron.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
            card.LostKeyboardFocus += (s, e) => chevron.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            return card;
        }
    }
}
