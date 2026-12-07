// APPLICA-FIX.exe - the GIMZZY fix system on its own, without the launcher. Same logic (FixEngine.cs).
// Window by default; for automation: --verifica | --applica | --ripristina | --originale | --importa <path>,
// with --sorgente <dir>, --pacchetto <dir>, --solo-copia (no build), --no-installa, --report <file>.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GimzzyFix;
using WinForms = System.Windows.Forms;

namespace ApplicaFix
{
    public static class Program
    {
        static string Arg(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        static string PackageRoot(string given)
        {
            var exeDir = Path.GetDirectoryName(Path.GetFullPath(typeof(Program).Assembly.Location));
            foreach (var c in new[] { given, exeDir, Path.GetDirectoryName(exeDir) })
                if (c != null && File.Exists(Path.Combine(c, "bin", "larp.exe"))) return Path.GetFullPath(c);
            return given ?? exeDir;
        }
        public static string DefaultSource(FixHome home) { try { return FixSystem.DefaultSource(home); } catch (Exception e) { home.Log("source: " + e.Message); return null; } }

        [STAThread]
        public static int Main(string[] args)
        {
            var home = new FixHome(PackageRoot(Arg(args, "--pacchetto")));
            bool cli = args.Any(a => new[] { "--verifica", "--applica", "--ripristina", "--originale", "--importa" }.Contains(a));
            if (!cli) { var app = new Application(); return app.Run(new ToolWindow(home)); }
            var sb = new StringBuilder(); int code = 0;
            Action<string> say = s => { sb.AppendLine(s); home.Log("[cli] " + s); };
            try
            {
                var problems = new List<string>();
                var cat = FixSystem.Catalog(home, problems);
                foreach (var p in problems) say("PACCHETTO NON VALIDO: " + p);
                var src = Arg(args, "--sorgente") ?? DefaultSource(home);
                if (args.Contains("--importa")) say(FixSystem.Import(home, Arg(args, "--importa")));
                if (args.Contains("--verifica"))
                {
                    var eng = EngineInfo.Read(home.Larp);
                    say("MOTORE " + home.Larp + " versione " + eng.Version + " sha " + (eng.Sha256 ?? "-") + (eng.Manifest != null ? " manifest " + eng.Manifest : " (nessun manifest)"));
                    foreach (var r in eng.Report(cat)) say("  motore  " + r.Def.Id.PadRight(20) + FixText.It(r.State) + (r.SwitchReady ? " [interruttore]" : "") + "  " + r.Detail);
                    if (FixSystem.IsSource(src))
                    {
                        var idx = FixSystem.Index(src); var fp = FixSystem.Fingerprint(idx);
                        say("SORGENTE " + src + " versione " + FixSystem.SourceVersion(src) + " impronta " + fp.Substring(0, 16));
                        var cmp = FixSystem.CompareWithPrevious(home, fp, idx, cat); if (cmp != null) say("  " + cmp);
                        foreach (var r in FixAnalyzer.Analyze(cat, new SourceTree(src)))
                        {
                            say("  sorgente " + r.Def.Id.PadRight(20) + FixText.It(r.State) + "  " + r.Detail);
                            foreach (var o in r.Ops.Where(o => o.State != "applied" || args.Contains("--dettagli"))) say("      " + (o.Op != null && o.Op.Optional ? "(interruttore) " : "") + o.State + " " + o.File + (o.Detail != null ? " - " + o.Detail : ""));
                        }
                    }
                }
                if (args.Contains("--applica"))
                {
                    if (!FixSystem.IsSource(src)) throw new InvalidOperationException("Indica il sorgente con --sorgente.");
                    var wanted = (Arg(args, "--fix") ?? string.Join(",", cat.Fixes.Select(f => f.Id))).Split(',');
                    var r = FixSystem.ApplyAll(home, cat, src, wanted, !args.Contains("--solo-copia"), !args.Contains("--no-installa"), say, CancellationToken.None);
                    say("APPLICATI: " + string.Join(", ", r.Applied.Applied));
                    say("INTERRUTTORI: " + string.Join(", ", r.Applied.Switches));
                    foreach (var s in r.Applied.Skipped) say("SALTATO: " + s);
                    say("FILE SCRITTI NELLA COPIA: " + string.Join(", ", r.Applied.Written));
                    foreach (var a in r.After) say("  dopo  " + a.Def.Id.PadRight(20) + FixText.It(a.State) + (a.SwitchReady ? " [interruttore]" : ""));
                    say("MANIFEST: " + r.Applied.Manifest);
                    if (r.Comparison != null) say(r.Comparison);
                    say(r.NothingToDo ? "NESSUNA COMPILAZIONE NECESSARIA" : r.Deferred ? "INSTALLAZIONE RIMANDATA ALLA CHIUSURA DEL GIOCO" : r.Installed != null ? "INSTALLATO (backup " + r.Backup + ")" : r.Built ? "COMPILATO" : "SOLO COPIA");
                }
                if (args.Contains("--ripristina"))
                {
                    say("RIPRISTINO: " + FixSystem.Restore(home, false));
                }
                if (args.Contains("--originale"))
                {
                    say("ORIGINALE: " + FixSystem.Restore(home, true));
                }
            }
            catch (Exception e) { say("ERRORE: " + e.Message); code = 2; }
            var rep = Arg(args, "--report");
            if (rep != null) File.WriteAllText(rep, sb.ToString(), new UTF8Encoding(true));
            return code;
        }
    }

    // A compact dark window with the same functions as the launcher's Gestione Fix.
    public class ToolWindow : Window
    {
        readonly FixHome home; FixCatalog cat;
        readonly TextBox srcBox = new TextBox(), logBox = new TextBox();
        readonly StackPanel list = new StackPanel();
        readonly TextBlock engineText = new TextBlock();
        readonly List<Button> buttons = new List<Button>();
        static readonly Brush Bg = new SolidColorBrush(Color.FromRgb(0x0E, 0x08, 0x19)), Card = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x2C)),
            Txt = new SolidColorBrush(Color.FromRgb(0xF3, 0xEC, 0xFF)), Mut = new SolidColorBrush(Color.FromRgb(0xA9, 0x9B, 0xC4)),
            Pink = new SolidColorBrush(Color.FromRgb(0xFF, 0x3D, 0x8B));

        public ToolWindow(FixHome h)
        {
            home = h;
            Title = "APPLICA-FIX · GIMZZY"; Width = 980; Height = 760; Background = Bg; Foreground = Txt; FontFamily = new FontFamily("Segoe UI"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(typeof(ToolWindow).Assembly.GetManifestResourceStream("app.ico")); } catch { }
            var root = new DockPanel { Margin = new Thickness(22) };
            var head = new StackPanel(); DockPanel.SetDock(head, Dock.Top);
            head.Children.Add(new TextBlock { Text = "Gestione Fix GIMZZY", FontSize = 26, FontWeight = FontWeights.Black });
            head.Children.Add(new TextBlock { Text = "Verifica, applica e ripristina le correzioni sulla build installata. Stessa logica del launcher.", Foreground = Mut, Margin = new Thickness(0, 2, 0, 14) });
            head.Children.Add(Row("Pacchetto", new TextBlock { Text = home.Root, Foreground = Txt, VerticalAlignment = VerticalAlignment.Center }));
            srcBox.Text = Program.DefaultSource(home) ?? ""; srcBox.Width = 560; Dark(srcBox);
            var srcRow = new StackPanel { Orientation = Orientation.Horizontal }; srcRow.Children.Add(srcBox);
            srcRow.Children.Add(Btn("Scegli…", () =>
            {
                using (var d = new WinForms.FolderBrowserDialog { Description = "Cartella del sorgente della build installata (con Cargo.toml)" })
                    if (d.ShowDialog() == WinForms.DialogResult.OK) { var s = FixSystem.FindSource(d.SelectedPath); if (s == null) Say("La cartella non contiene un sorgente GIMZZY/larp."); else { srcBox.Text = s; home.Set("source_dir", s); Verify(); } }
            }, false));
            head.Children.Add(Row("Sorgente", srcRow));
            engineText.Foreground = Mut; engineText.TextWrapping = TextWrapping.Wrap; engineText.Margin = new Thickness(0, 4, 0, 10); head.Children.Add(engineText);
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            bar.Children.Add(Btn("Verifica tutti i fix", Verify, true));
            bar.Children.Add(Btn("Applica tutti i fix compatibili", ApplyAll, true));
            bar.Children.Add(Btn("Importa pacchetto Fix…", Import, false));
            bar.Children.Add(Btn("Ripristina modifiche", () => Restore(false), false));
            bar.Children.Add(Btn("Ripristina versione originale", () => Restore(true), false));
            bar.Children.Add(Btn("Apri log", () => { if (File.Exists(home.LogFile)) Process.Start(new ProcessStartInfo(home.LogFile) { UseShellExecute = true }); }, false));
            head.Children.Add(bar);
            root.Children.Add(head);
            logBox.IsReadOnly = true; logBox.Height = 150; logBox.FontFamily = new FontFamily("Cascadia Mono, Consolas"); logBox.FontSize = 12; logBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; logBox.TextWrapping = TextWrapping.Wrap; Dark(logBox);
            DockPanel.SetDock(logBox, Dock.Bottom); root.Children.Add(logBox);
            root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12) });
            Content = root;
            Loaded += (s, e) => Verify();
        }
        static void Dark(TextBox t) { t.Background = Card; t.Foreground = Txt; t.BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255)); t.Padding = new Thickness(8, 5, 8, 5); }
        FrameworkElement Row(string label, UIElement c)
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var l = new TextBlock { Text = label, Width = 90, Foreground = Mut, VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(l); g.Children.Add(c); return g;
        }
        Button Btn(string text, Action a, bool primary)
        {
            var b = new Button { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 8), Foreground = Brushes.White, BorderThickness = new Thickness(0),
                Background = primary ? (Brush)new LinearGradientBrush(Color.FromRgb(0x7B, 0x2F, 0xF7), Color.FromRgb(0xFF, 0x3D, 0x8B), 0) : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Cursor = System.Windows.Input.Cursors.Hand };
            b.Click += (s, e) => { try { a(); } catch (Exception ex) { Say("Errore: " + ex.Message); } };
            buttons.Add(b); return b;
        }
        void Say(string s) { Dispatcher.BeginInvoke(new Action(() => { logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + Environment.NewLine); logBox.ScrollToEnd(); })); }
        void Busy(bool on) { foreach (var b in buttons) b.IsEnabled = !on; Cursor = on ? System.Windows.Input.Cursors.Wait : null; }
        static Brush StateBrush(FixState s)
        {
            switch (s)
            {
                case FixState.Applied: case FixState.Integrated: return new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
                case FixState.NotApplied: case FixState.UpdateNeeded: return new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x4D));
                case FixState.Incompatible: return new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x7A));
                default: return new SolidColorBrush(Color.FromRgb(0xA9, 0x9B, 0xC4));
            }
        }
        void Show(List<FixReport> src, List<FixReport> eng)
        {
            list.Children.Clear();
            foreach (var f in cat.Fixes)
            {
                var r = src?.FirstOrDefault(x => x.Def.Id == f.Id); var e = eng.First(x => x.Def.Id == f.Id);
                var card = new Border { Background = Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
                var g = new DockPanel();
                var chips = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(chips, Dock.Right);
                chips.Children.Add(Chip("Motore: " + FixText.It(e.State), StateBrush(e.State)));
                if (r != null) chips.Children.Add(Chip("Sorgente: " + FixText.It(r.State), StateBrush(r.State)));
                g.Children.Add(chips);
                var t = new StackPanel();
                t.Children.Add(new TextBlock { Text = f.Name + "  ·  " + f.Group + (f.Package != "integrato" ? "  ·  pacchetto " + f.Package : ""), FontWeight = FontWeights.SemiBold, FontSize = 14 });
                t.Children.Add(new TextBlock { Text = f.Desc, Foreground = Mut, TextWrapping = TextWrapping.Wrap });
                var det = r?.Detail ?? e.Detail; if (!string.IsNullOrEmpty(det)) t.Children.Add(new TextBlock { Text = det, Foreground = Mut, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
                g.Children.Add(t); card.Child = g; list.Children.Add(card);
            }
        }
        static UIElement Chip(string text, Brush b) { return new Border { BorderBrush = b, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = text, Foreground = b, FontSize = 12 } }; }

        void Run<T>(Func<T> work, Action<T> done)
        {
            Busy(true);
            Task.Run(work).ContinueWith(t => { Busy(false); if (t.IsFaulted) Say("Errore: " + t.Exception.GetBaseException().Message); else done(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        void Verify()
        {
            var src = srcBox.Text.Trim();
            Run(() =>
            {
                var problems = new List<string>(); cat = FixSystem.Catalog(home, problems); foreach (var p in problems) Say("Pacchetto non valido: " + p);
                var eng = EngineInfo.Read(home.Larp);
                List<FixReport> sr = null; string cmp = null;
                if (FixSystem.IsSource(src)) { var idx = FixSystem.Index(src); cmp = FixSystem.CompareWithPrevious(home, FixSystem.Fingerprint(idx), idx, cat); sr = FixAnalyzer.Analyze(cat, new SourceTree(src)); }
                return (eng, sr, cmp);
            }, x =>
            {
                engineText.Text = "Motore installato: versione " + x.eng.Version + (x.eng.Manifest == null ? " · non dichiara i fix (verifica con il sorgente)" : " · dichiara i propri fix") + (FixSystem.HasPending(home) ? " · installazione in attesa della chiusura del gioco" : "");
                Show(x.sr, x.eng.Report(cat));
                if (x.cmp != null) Say(x.cmp);
                Say(x.sr == null ? "Motore verificato. Indica il sorgente della build per verificare e applicare i fix." : "Verifica completata.");
            });
        }
        void ApplyAll()
        {
            var src = srcBox.Text.Trim();
            if (!FixSystem.IsSource(src)) { Say("Indica prima il sorgente della build installata."); return; }
            home.Set("source_dir", src);
            var ids = cat.Fixes.Select(f => f.Id).ToList();
            Run(() => FixSystem.ApplyAll(home, cat, src, ids, true, true, Say, CancellationToken.None), r =>
            {
                foreach (var s in r.Applied.Skipped) Say("Non applicato: " + s);
                Say(r.NothingToDo ? "Nulla da fare: il motore ha già tutti i fix compatibili." : r.Deferred ? "Compilato. Verrà installato alla chiusura del gioco." : "Fatto. Backup: " + (r.Backup ?? "-"));
                Verify();
            });
        }
        void Import()
        {
            string path = null;
            using (var d = new WinForms.OpenFileDialog { Title = "Pacchetto Fix (ZIP) — Annulla per scegliere una cartella", Filter = "Archivio ZIP (*.zip)|*.zip" })
                if (d.ShowDialog() == WinForms.DialogResult.OK) path = d.FileName;
            if (path == null) using (var d = new WinForms.FolderBrowserDialog { Description = "Cartella del pacchetto Fix" }) if (d.ShowDialog() == WinForms.DialogResult.OK) path = d.SelectedPath;
            if (path == null) return;
            Run(() => FixSystem.Import(home, path), m => { Say(m); Verify(); });
        }
        void Restore(bool original)
        {
            Run(() =>
            {
                return FixSystem.Restore(home, original);
            }, m => { Say(m); Verify(); });
        }
    }
}
