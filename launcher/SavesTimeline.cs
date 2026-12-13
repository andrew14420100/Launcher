using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        void AskRestoreSaves(SaveBackup bb, string title)
        {
            if (Saves.Busy(Run)) { Error("Gioco in esecuzione", "Chiudi il gioco prima di ripristinare i salvataggi."); return; }
            var cross = Saves.CrossRuntime(bb);
            if (cross != null) { Error("Backup di un altro runtime", cross); return; }
            Ask("Ripristinare questo backup?", "I salvataggi attuali del profilo «" + Saves.ActiveProfile + "» vengono prima salvati in un nuovo backup, poi sostituiti da quelli del " + bb.Date.ToString("dd/MM/yyyy HH:mm") + ".",
                ("Ripristina", true, () => Bg(() => Saves.Restore(bb.File, title), m => { Info("Salvataggi ripristinati", m); Show("saves"); }, ex => Error("Salvataggi non ripristinati", ex.Message))), ("Annulla", false, null));
        }

        void ExportSaves(SaveBackup b)
        {
            using (var d = new System.Windows.Forms.SaveFileDialog { Filter = "Archivio ZIP (*.zip)|*.zip", FileName = System.IO.Path.GetFileName(b.File), Title = "Dove copiare il backup dei salvataggi", OverwritePrompt = false })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                var target = d.FileName;
                Bg(() => { Saves.Export(b, target); return target; }, t => Toast("Backup copiato in " + System.IO.Path.GetDirectoryName(t), "ok"), ex => Error("Backup non esportato", ex.Message));
            }
        }

        // A copy of the saves before something changes which runtime or folder they belong to. A failure is logged: the change goes on.
        void BackupSavesBefore(string reason)
        {
            try
            {
                var b = Saves.AutoBackup(Saves.TitleOf(Game), reason, true);
                if (b != null) Log.W("saves backup " + reason + ": " + System.IO.Path.GetFileName(b.File));
            }
            catch (Exception e) { Log.W("saves backup " + reason + ": " + e.Message); }
        }

        static string DayIt(DateTime d)
        {
            return d.Date == DateTime.Today ? "Oggi" : d.Date == DateTime.Today.AddDays(-1) ? "Ieri" : d.ToString("d MMM", CultureInfo.GetCultureInfo("it-IT"));
        }

        // Salvataggi · Linea del tempo: the last copies of the profile in use, oldest on the left, and the saves as they are now
        UIElement SavesTimeline(List<SaveBackup> all, string title)
        {
            var mine = all.Where(b => b.Profile == null || b.Profile == Saves.ActiveProfile).OrderBy(b => b.Date).ToList();
            var points = mine.Skip(Math.Max(0, mine.Count - 3)).ToList();
            DateTime? now = null; try { now = Saves.LastSave(title); } catch (Exception e) { Log.W("saves timeline: " + e.Message); }

            var head = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            head.Children.Add(new TextBlock { Text = "Linea del tempo", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, FontFamily = (FontFamily)W.FindResource("Display") });
            head.Children.Add(new TextBlock { Text = points.Count > 0 ? "Scegli un punto per ripristinarlo · prima viene copiato il salvataggio attuale" : "I punti compaiono con il primo backup: automatico prima dell'avvio, o con Backup ora", FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(160, 0, 0, 0) });

            int n = points.Count + 1;
            var row = new Grid();
            for (int i = 0; i < n; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
            var line = new Rectangle { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7, 7, 0, 0), Fill = new LinearGradientBrush(Color.FromArgb(0x50, 0x9B, 0x8C, 0xFF), Color.FromArgb(0xC0, 0x9B, 0x5C, 0xFF), 0) };
            Grid.SetColumnSpan(line, n); row.Children.Add(line);
            for (int i = 0; i < n; i++)
            {
                bool present = i == points.Count;
                var dot = new Ellipse { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, StrokeThickness = 1.6,
                    Stroke = present ? Frozen("#C9B6FF") : Ink2, Fill = present ? (Brush)new RadialGradientBrush(Hex("#C08BFF"), Hex("#8A4DFF")) : Frozen("#1A1428") };
                var a = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 10, 0, 2) };
                var b = new TextBlock { FontSize = 12, Foreground = Ink3, TextTrimming = TextTrimming.CharacterEllipsis };
                if (present)
                {
                    a.Text = "Adesso";
                    b.Text = now == null ? "nessun salvataggio" : (now.Value.Date == DateTime.Today ? now.Value.ToString("HH:mm") : DayIt(now.Value) + ", " + now.Value.ToString("HH:mm")) + " · in uso";
                }
                else
                {
                    var p = points[i];
                    a.Text = DayIt(p.Date);
                    var why = (p.Reason ?? (p.Auto ? "automatico" : "manuale")).Replace("automatico ", "");
                    b.Text = p.Date.ToString("HH:mm") + " · " + why;
                }
                var sp = new StackPanel(); sp.Children.Add(dot); sp.Children.Add(a); sp.Children.Add(b);
                UIElement cell = sp;
                if (!present)
                {
                    var pp = points[i];
                    var btn = new Button { Template = Bare, Cursor = Cursors.Hand, FocusVisualStyle = null, Content = sp, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent,
                        ToolTip = "Ripristina il backup del " + pp.Date.ToString("dd/MM/yyyy HH:mm") + " · " + pp.Files + " file · " + Util.Size(pp.Bytes) };
                    AutomationProperties(btn, "Ripristina il backup del " + pp.Date.ToString("dd/MM/yyyy HH:mm"));
                    btn.Click += (s, e) => AskRestoreSaves(pp, title);
                    btn.MouseEnter += (s, e) => dot.Stroke = Brushes.White; btn.MouseLeave += (s, e) => dot.Stroke = Ink2;
                    cell = btn;
                }
                Grid.SetColumn(cell, i); row.Children.Add(cell);
            }
            var stack = new StackPanel(); stack.Children.Add(head); stack.Children.Add(row);
            return Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 20), Child = stack, Margin = new Thickness(0, 0, 0, 16) });
        }
    }
}
