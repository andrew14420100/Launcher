// APPLICA-FIX.exe - the GIMZZY fix system on its own, without the launcher. Same logic (FixEngine.cs).
// Window by default; for automation: --verifica | --applica | --ripristina | --originale | --importa <path>,
// with --sorgente <dir>, --pacchetto <dir>, --solo-copia (no build), --no-installa, --report <file>.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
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

        // The engine APPLICA-FIX works on: the same target the launcher's fix page uses. The launcher keeps
        // its ports in UserData\ports.json (the GIMZZY port may live in ports\<id>, not beside this program),
        // so that register is read first; the classic package layout (bin\larp.exe in the root) is the
        // fallback when there is no register. No valid target: a clear problem, and nothing is compiled.
        public class Target { public FixHome Home; public string Name, Problem; }
        static string Str(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v as string : null; }
        static bool Bool(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) && v is bool && (bool)v; }
        static bool IsFixable(Dictionary<string, object> port, string exe)
        {
            if (port == null) return false;
            if (exe != null && Path.GetFileName(exe).Equals("larp.exe", StringComparison.OrdinalIgnoreCase)) return true;
            object prof; if (port.TryGetValue("Profile", out prof) && Bool(prof as Dictionary<string, object>, "Gimzzy")) return true;
            foreach (var key in new[] { "Id", "ProfileId", "Family" })
            {
                var id = Str(port, key);
                if (id != null && (id.Equals("gimzzy", StringComparison.OrdinalIgnoreCase) || id.Equals("larp", StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
        static Target FromRegister(string launcherRoot)
        {
            var file = Path.Combine(launcherRoot, "UserData", "ports.json");
            if (!File.Exists(file)) return null;
            Dictionary<string, object> state;
            try { state = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(File.ReadAllText(file)); }
            catch (Exception e) { return new Target { Problem = "Registro dei port non leggibile (" + file + "): " + e.Message }; }
            object raw; var ports = state != null && state.TryGetValue("Ports", out raw) ? (raw as ArrayList ?? new ArrayList()).OfType<Dictionary<string, object>>().Where(x => x != null).ToList() : new List<Dictionary<string, object>>();
            if (ports.Count == 0) return new Target { Problem = "Nel registro dei port (" + file + ") non c'è nessun port installato: installa prima il port GIMZZY/larp dal launcher." };
            var activeId = Str(state, "Active");
            var active = ports.FirstOrDefault(x => Str(x, "Id") == activeId) ?? ports[0];
            Func<Dictionary<string, object>, string> rootOf = port =>
            {
                var rel = Str(port, "Root");
                if (string.IsNullOrEmpty(rel) || rel == ".") return launcherRoot;
                var full = Path.GetFullPath(Path.Combine(launcherRoot, rel));
                var under = Path.GetFullPath(launcherRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return full.StartsWith(under, StringComparison.OrdinalIgnoreCase) ? full : null;
            };
            Func<Dictionary<string, object>, string> exeOf = port =>
            {
                var root = rootOf(port); if (root == null) return null;
                return GimzzyLauncher.Packaging.PackageInstaller.EngineIn(Path.Combine(root, "bin"), Str(port, "Engine"))
                       ?? Path.Combine(root, "bin", Str(port, "Engine") ?? "larp.exe");
            };
            var chosen = IsFixable(active, exeOf(active)) ? active
                : ports.FirstOrDefault(x => Str(x, "Id") == "gimzzy" || Bool(x.TryGetValue("Profile", out raw) ? raw as Dictionary<string, object> : null, "Gimzzy"));
            if (chosen == null)
            {
                // no GIMZZY/larp port registered: the classic root package, if it is there
                var classic = Path.Combine(launcherRoot, "bin", "larp.exe");
                if (File.Exists(classic)) return new Target { Home = new FixHome(launcherRoot), Name = "Pacchetto GIMZZY" };
                return new Target { Problem = "Nessun port GIMZZY/larp nel registro (" + file + ") e nessun bin\\larp.exe in " + launcherRoot + ": installa il port GIMZZY dal launcher, oppure indica con --pacchetto la cartella del pacchetto classico." };
            }
            var chosenRoot = rootOf(chosen);
            if (chosenRoot == null) return new Target { Problem = "Il port «" + (Str(chosen, "Name") ?? Str(chosen, "Id")) + "» nel registro punta fuori dalla cartella del launcher: non lo uso per i fix." };
            var exe = exeOf(chosen);
            var name = (Str(chosen, "Name") ?? Str(chosen, "Id") ?? "GIMZZY") + (string.IsNullOrEmpty(Str(chosen, "Version")) ? "" : " " + Str(chosen, "Version"));
            var home = new FixHome(chosenRoot, exe);
            return new Target
            {
                Home = home,
                Name = name,
                Problem = File.Exists(exe) ? null : "Motore del port «" + name + "» non trovato: " + exe + ". Reinstalla il port dal launcher prima di applicare i fix.",
            };
        }
        public static Target ResolveTarget(string given)
        {
            var exeDir = Path.GetDirectoryName(Path.GetFullPath(typeof(Program).Assembly.Location));
            var candidates = new[] { given, exeDir, Path.GetDirectoryName(exeDir) }
                .Where(c => !string.IsNullOrEmpty(c)).Select(c => Path.GetFullPath(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Nearest candidate first: a register decides for its folder, a classic bin\larp.exe for its own.
            // Never fall through from a broken register to a different package's engine.
            foreach (var c in candidates)
            {
                var t = FromRegister(c);
                if (t != null)
                {
                    if (t.Home != null) return t;
                    if (File.Exists(Path.Combine(c, "bin", "larp.exe"))) return new Target { Home = new FixHome(c), Name = "Pacchetto GIMZZY" };
                    return new Target { Home = new FixHome(c), Name = "Pacchetto GIMZZY", Problem = t.Problem };
                }
                if (File.Exists(Path.Combine(c, "bin", "larp.exe"))) return new Target { Home = new FixHome(c), Name = "Pacchetto GIMZZY" };
            }
            var root = given ?? exeDir;
            return new Target
            {
                Home = new FixHome(root),
                Name = "Pacchetto GIMZZY",
                Problem = "Nessun motore GIMZZY/larp trovato: cercato UserData\\ports.json e bin\\larp.exe in " + string.Join(", ", candidates) + ". Metti APPLICA-FIX nella cartella del launcher (o del pacchetto) oppure indica la cartella con --pacchetto.",
            };
        }
        public static string DefaultSource(FixHome home) { try { return FixSystem.DefaultSource(home); } catch (Exception e) { home.Log("source: " + e.Message); return null; } }

        [STAThread]
        public static int Main(string[] args)
        {
            var target = ResolveTarget(Arg(args, "--pacchetto"));
            var home = target.Home;
            bool cli = args.Any(a => new[] { "--verifica", "--applica", "--ripristina", "--originale", "--importa" }.Contains(a));
            if (!cli) { var app = new Application(); return app.Run(new ToolWindow(target)); }
            var sb = new StringBuilder(); int code = 0;
            Action<string> say = s => { sb.AppendLine(s); home.Log("[cli] " + s); };
            try
            {
                say("TARGET " + target.Name + " · " + home.Larp);
                bool needsEngine = args.Any(a => new[] { "--verifica", "--applica", "--ripristina", "--originale" }.Contains(a));
                if (target.Problem != null)
                {
                    say("ERRORE: " + target.Problem);
                    if (needsEngine) code = 2;
                }
                var problems = new List<string>();
                var cat = FixSystem.Catalog(home, problems);
                foreach (var p in problems) { say("PACCHETTO NON VALIDO: " + p); code = 3; }
                if (target.Problem != null && needsEngine) throw new InvalidOperationException(target.Problem);
                var src = Arg(args, "--sorgente") ?? DefaultSource(home);
                if (args.Contains("--importa")) say(FixSystem.Import(home, Arg(args, "--importa")));
                if (args.Contains("--verifica"))
                {
                    var eng = EngineInfo.Read(home.Larp);
                    say("MOTORE " + home.Larp + " versione " + eng.Version + " sha " + (eng.Sha256 ?? "-") + (eng.Manifest != null ? " manifest " + eng.Manifest : " (nessun manifest)"));
                    foreach (var r in eng.Report(cat)) say("  motore  " + r.Def.Id.PadRight(20) + FixText.It(r.State) + (r.SwitchReady ? " [interruttore]" : "") + "  " + r.Detail);
                    if (!FixSystem.IsSource(src))
                    {
                        say("ERRORE: sorgente assente o non valido" + (src != null ? " (" + src + ")" : "") + ": indica con --sorgente la cartella del sorgente della build installata (con Cargo.toml e apps\\larp\\src\\run.rs). Verifica del solo motore completata.");
                        code = 4;
                    }
                    else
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
                    if (!FixSystem.IsSource(src)) throw new InvalidOperationException("Sorgente assente o non valido: indica con --sorgente la cartella del sorgente della build installata (con Cargo.toml).");
                    var wanted = (Arg(args, "--fix") ?? string.Join(",", cat.Fixes.Select(f => f.Id))).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    var unknown = wanted.Where(id => cat[id] == null).ToList();
                    if (unknown.Count > 0) throw new InvalidOperationException("Fix sconosciuti in --fix: " + string.Join(", ", unknown) + ". Fix disponibili: " + string.Join(", ", cat.Fixes.Select(f => f.Id)) + ".");
                    var r = FixSystem.ApplyAll(home, cat, src, wanted, !args.Contains("--solo-copia"), !args.Contains("--no-installa"), say, CancellationToken.None);
                    say("APPLICATI: " + string.Join(", ", r.Applied.Applied));
                    say("INTERRUTTORI: " + string.Join(", ", r.Applied.Switches));
                    foreach (var s in r.Applied.Skipped) say("SALTATO: " + s);
                    say("FILE SCRITTI NELLA COPIA: " + string.Join(", ", r.Applied.Written));
                    foreach (var a in r.After) say("  dopo  " + a.Def.Id.PadRight(20) + FixText.It(a.State) + (a.SwitchReady ? " [interruttore]" : ""));
                    say("MANIFEST: " + r.Applied.Manifest);
                    if (r.Comparison != null) say(r.Comparison);
                    say(r.NothingToDo ? "NESSUNA COMPILAZIONE NECESSARIA" : r.Deferred ? "INSTALLAZIONE RIMANDATA ALLA CHIUSURA DEL GIOCO" : r.Installed != null ? "INSTALLATO (backup " + r.Backup + ")" : r.Built ? "COMPILATO" : "SOLO COPIA");
                    var missing = wanted.Where(id => cat[id].Kind == "source").Where(id => { var a = r.After.FirstOrDefault(x => x.Def.Id == id); return a == null || (a.State != FixState.Applied && a.State != FixState.Integrated); }).ToList();
                    if (r.Applied.Skipped.Count > 0 || missing.Count > 0)
                    {
                        say("ERRORE: non tutti i fix richiesti sono applicati" + (missing.Count > 0 ? " (mancano: " + string.Join(", ", missing) + ")" : "") + ": vedi SALTATO qui sopra.");
                        code = 5;
                    }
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
        readonly FixHome home; readonly Program.Target target; FixCatalog cat;
        readonly TextBox srcBox = new TextBox(), logBox = new TextBox();
        readonly StackPanel list = new StackPanel();
        readonly TextBlock engineText = new TextBlock();
        readonly List<Button> buttons = new List<Button>();
        static readonly Brush Bg = new SolidColorBrush(Color.FromRgb(0x0E, 0x08, 0x19)), Card = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x2C)),
            Txt = new SolidColorBrush(Color.FromRgb(0xF3, 0xEC, 0xFF)), Mut = new SolidColorBrush(Color.FromRgb(0xA9, 0x9B, 0xC4)),
            Pink = new SolidColorBrush(Color.FromRgb(0xFF, 0x3D, 0x8B));

        public ToolWindow(Program.Target t)
        {
            target = t; home = t.Home;
            Title = "APPLICA-FIX · GIMZZY"; Width = 980; Height = 760; Background = Bg; Foreground = Txt; FontFamily = new FontFamily("Segoe UI"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(typeof(ToolWindow).Assembly.GetManifestResourceStream("app.ico")); } catch { }
            var root = new DockPanel { Margin = new Thickness(22) };
            var head = new StackPanel(); DockPanel.SetDock(head, Dock.Top);
            head.Children.Add(new TextBlock { Text = "Gestione Fix GIMZZY", FontSize = 26, FontWeight = FontWeights.Black });
            head.Children.Add(new TextBlock { Text = "Verifica, applica e ripristina le correzioni sulla build installata. Stessa logica del launcher.", Foreground = Mut, Margin = new Thickness(0, 2, 0, 14) });
            head.Children.Add(Row("Motore", new TextBlock { Text = target.Name + " · " + home.Larp, Foreground = Txt, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }));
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
            Loaded += (s, e) => { if (target.Problem != null) Say("Errore: " + target.Problem); Verify(); };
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
                engineText.Text = target.Name + " · " + home.Larp + " · versione " + x.eng.Version + (x.eng.Manifest == null ? " · non dichiara i fix (verifica con il sorgente)" : " · dichiara i propri fix") + (FixSystem.HasPending(home) ? " · installazione in attesa della chiusura del gioco" : "");
                Show(x.sr, x.eng.Report(cat));
                if (x.cmp != null) Say(x.cmp);
                Say(x.sr == null ? "Motore verificato, sorgente assente o non valido: indica il sorgente della build per verificare e applicare i fix." : "Verifica completata.");
            });
        }
        void ApplyAll()
        {
            if (target.Problem != null) { Say("Errore: " + target.Problem); return; }
            var src = srcBox.Text.Trim();
            if (!FixSystem.IsSource(src)) { Say("Indica prima il sorgente della build installata."); return; }
            home.Set("source_dir", src);
            var ids = cat.Fixes.Select(f => f.Id).ToList();
            Run(() => FixSystem.ApplyAll(home, cat, src, ids, true, true, Say, CancellationToken.None), r =>
            {
                foreach (var s in r.Applied.Skipped) Say("Non applicato: " + s);
                Say(r.Applied.Skipped.Count > 0 ? "Completato con " + r.Applied.Skipped.Count + " fix non applicati (vedi sopra): il motore non ha tutti i fix richiesti."
                    : r.NothingToDo ? "Nulla da fare: il motore ha già tutti i fix compatibili." : r.Deferred ? "Compilato. Verrà installato alla chiusura del gioco." : "Fatto. Backup: " + (r.Backup ?? "-"));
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
            if (target.Problem != null) { Say("Errore: " + target.Problem); return; }
            Run(() =>
            {
                return FixSystem.Restore(home, original);
            }, m => { Say(m); Verify(); });
        }
    }
}
