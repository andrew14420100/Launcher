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

        // Backup del motore: an advanced matter, so a line in the look of an advanced section that opens the backups where
        // they are managed (Aggiornamenti)
        Border BackupLink()
        {
            var (head, chev) = AdvancedHead("Backup del motore", "Per tornare a una versione precedente se qualcosa non va.");
            var card = Card(head);
            card.Tag = new CardInfo { Title = "Backup del motore" };
            card.Padding = new Thickness(22, 0, 22, 0);
            card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
            card.Focusable = true; card.FocusVisualStyle = null;
            System.Windows.Automation.AutomationProperties.SetName(card, "Backup del motore: apri i backup in Aggiornamenti");
            Action open = () => GoTo("updates", "Backup e ripristino del motore");
            head.MouseLeftButtonUp += (s, e) => open();
            card.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter || e.Key == System.Windows.Input.Key.Space) { e.Handled = true; open(); } };
            var rest = chev.Background;
            card.GotKeyboardFocus += (s, e) => chev.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
            card.LostKeyboardFocus += (s, e) => chev.Background = rest;
            return card;
        }
    }
}
