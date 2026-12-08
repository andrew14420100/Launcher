// GIMZZY Launcher (unofficial) - the sections added in 1.1: Salvataggi, Personalizzazione, Gestione Fix, Informazioni,
// plus the look (backgrounds, skyline, splash, branding) and the fix system's hooks (new engine at start, pending installs).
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
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using GimzzyFix;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    // The fixes that can be turned on and off at start: each one's environment variable, from the fix catalogue.
    public static class FixSwitches
    {
        static List<(string id, string env)> map;
        public static List<(string id, string env)> Map
        {
            get
            {
                if (map == null)
                {
                    try { map = FixSystem.Catalog(new FixHome(P.Root)).Fixes.Where(f => f.Runtime.StartsWith("env ")).Select(f => (f.Id, f.Runtime.Substring(4).Trim())).ToList(); }
                    catch (Exception e) { Log.W("fix switches: " + e.Message); map = new List<(string, string)>(); }
                }
                return map;
            }
        }
        public static bool On(Config cfg, string id) { return cfg.Flag("fix_" + id, true); }
        public static void AddEnv(Config cfg, Dictionary<string, string> env, string engineVersion = null)
        {
            foreach (var m in Map) if (!On(cfg, m.id)) env[m.env] = "0";
            bool playStation = On(cfg, "ps5-prompts");
            // V4 reads its native F10 choice at startup, before installing the prompt hook.
            if (Packaging.Semver.Compare(engineVersion ?? Updater.Installed().version, "4.0.0") >= 0)
                env["LARP_KEY_ICONS"] = playStation ? "playstation" : "off";
            else
                env["LARP_PROMPTS"] = playStation ? "playstation" : "xbox";
        }
    }

    public partial class Shell
    {
        bool reloading;
        Color? primary;
        public Color Primary { get { if (primary == null) { try { primary = Custom.ColorOf("color_primary"); } catch { primary = Color.FromRgb(0xFF, 0x3D, 0x8B); } } return primary.Value; } }

        // ---------- branding ----------
        void ApplyBranding()
        {
            W.Title = Custom.LauncherTitle;
            SetTopTitle(null);
            var name = Custom.SidebarName;
            ((TextBlock)W.FindName("SideName")).Text = name;
            ((TextBlock)W.FindName("LogoLetter")).Text = name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "G";
            ((TextBlock)W.FindName("SideSub")).Text = " · Launcher";
            var logo = Custom.Load(Custom.ImagePath("logo"), 192);
            if (logo != null)
            {
                var img = (Image)W.FindName("LogoImage"); img.Source = logo; img.Visibility = Visibility.Visible;
                ((TextBlock)W.FindName("LogoLetter")).Visibility = Visibility.Collapsed;
                ((Border)W.FindName("LogoBox")).Background = Brushes.Transparent;
            }
        }

        // Closes this window and opens it again with the new colours, names and pictures (the game keeps running).
        public void Reload()
        {
            var n = new Shell(Run, false);
            n.W.WindowStartupLocation = WindowStartupLocation.Manual;
            n.W.Left = W.Left; n.W.Top = W.Top; n.W.Width = W.Width; n.W.Height = W.Height;
            var state = W.WindowState; var page = current;
            Run.Exited -= OnEngineExit; TeardownRunUi();
            reloading = true;
            Application.Current.MainWindow = n.W;
            n.W.Show(); if (state == WindowState.Maximized) n.W.WindowState = WindowState.Maximized;
            n.Show(page);
            W.Close();
        }

        // ---------- splash ----------
        void Splash()
        {
            if (!Cfg.Flag("animations", true)) return;
            var sp = (Grid)W.FindName("Splash");
            var bg = Custom.Load(Custom.ImagePath("splash_bg"), 1920);
            ((Image)W.FindName("SplashImage")).Source = bg;
            if (bg == null) ((Rectangle)sp.Children[0]).Opacity = 0.55;
            var logo = Custom.Load(Custom.ImagePath("logo"), 256);
            if (logo != null)
            {
                var li = (Image)W.FindName("SplashLogo"); li.Source = logo; li.Visibility = Visibility.Visible;
                ((TextBlock)W.FindName("SplashLetter")).Visibility = Visibility.Collapsed;
                ((Border)W.FindName("SplashLogoBox")).Background = Brushes.Transparent;
            }
            else ((TextBlock)W.FindName("SplashLetter")).Text = ((TextBlock)W.FindName("LogoLetter")).Text;
            ((TextBlock)W.FindName("SplashName")).Text = Custom.LauncherName;
            sp.Visibility = Visibility.Visible; sp.Opacity = 1;
            ((TranslateTransform)W.FindName("SplashBarShift")).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-80, 220, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            var st = new ScaleTransform(1, 1); var box = (Border)W.FindName("SplashLogoBox"); box.RenderTransformOrigin = new Point(0.5, 0.5); box.RenderTransform = st;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease });
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(1150), EasingFunction = ease };
            fade.Completed += (s, e) => HideSplash();
            sp.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        void HideSplash()
        {
            var sp = (Grid)W.FindName("Splash");
            sp.BeginAnimation(UIElement.OpacityProperty, null); sp.Visibility = Visibility.Collapsed;
            ((TranslateTransform)W.FindName("SplashBarShift")).BeginAnimation(TranslateTransform.XProperty, null);
        }

        // ---------- background ----------
        string bgPath; BitmapImage bgFull, bgSoft;
        void UpdateBackdrop(string key)
        {
            var art = (Canvas)W.FindName("Art"); var img = (Image)W.FindName("BgImage"); var shade = (Rectangle)W.FindName("BgShade");
            bool hero = key == "home";
            var p = Custom.ImagePath("home_bg") ?? Custom.ImagePath("cover");
            RefreshGlassSoon(460);
            if (p == null)
            {
                img.Visibility = Visibility.Collapsed; shade.Visibility = Visibility.Collapsed; art.Visibility = Visibility.Visible;
                Fade(art, hero ? 1 : 0.42);
                return;
            }
            if (p != bgPath) { bgPath = p; bgFull = Custom.Load(p, 3840); bgSoft = Custom.Load(p, 72); }
            if (bgFull == null) { img.Visibility = Visibility.Collapsed; art.Visibility = Visibility.Visible; return; }
            art.Visibility = Visibility.Collapsed; img.Visibility = Visibility.Visible; shade.Visibility = Visibility.Visible;
            // Elsewhere the picture is drawn from a tiny copy: soft like a blur, at no cost while the page moves.
            img.Source = hero ? bgFull : bgSoft;
            var dim = HomeLayout.Load().BgDim;
            Fade(img, hero ? 1 : 0.6); shade.Opacity = hero ? (dim == "leggera" ? 0.55 : dim == "forte" ? 1 : 0.8) : 1;
        }
        void Fade(UIElement e, double to)
        {
            if (Cfg.Flag("animations", true)) e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase() });
            else { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = to; }
        }
        void Skyline(double w, double h, double horizon)
        {
            var rnd = new Random(20261206);
            var city = new GeometryGroup(); var lights = new GeometryGroup();
            double x = w * 0.15; int lit = 0;
            while (x < w)
            {
                double bw = w * (0.016 + rnd.NextDouble() * 0.028);
                double near = Math.Max(0, 1 - Math.Abs(x + bw / 2 - w * 0.6) / (w * 0.32));
                double bh = h * (0.05 + rnd.NextDouble() * 0.07 + near * near * 0.20 * (0.5 + rnd.NextDouble()));
                city.Children.Add(new RectangleGeometry(new Rect(x, horizon - bh, bw, bh + 2)));
                if (rnd.NextDouble() < 0.22) city.Children.Add(new RectangleGeometry(new Rect(x + bw * 0.45, horizon - bh - h * 0.035, Math.Max(1.5, bw * 0.07), h * 0.035)));
                double ws = Math.Max(2, h * 0.0045);
                for (double wy = horizon - bh + ws * 3; wy < horizon - ws * 2 && lit < 700; wy += ws * 3.2)
                    for (double wx = x + ws * 1.5; wx < x + bw - ws * 1.5; wx += ws * 2.6)
                        if (rnd.NextDouble() < 0.16) { lights.Children.Add(new RectangleGeometry(new Rect(wx, wy, ws, ws))); lit++; }
                x += bw + w * 0.0025 * rnd.NextDouble();
            }
            city.Freeze(); lights.Freeze();
            ((System.Windows.Shapes.Path)W.FindName("Skyline")).Data = city;
            ((System.Windows.Shapes.Path)W.FindName("SkyWindows")).Data = lights;
        }

        // ---------- pictures in pages ----------
        Border Banner(string path, UIElement overlay, double height)
        {
            var g = new Grid();
            g.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0xE0, 0x0B, 0x07, 0x14), Color.FromArgb(0x10, 0x0B, 0x07, 0x14), new Point(0, 1), new Point(0.6, 0)) });
            if (overlay is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Bottom; fe.Margin = new Thickness(30, 0, 30, 24); g.Children.Add(fe); }
            return new Border
            {
                Height = height, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 0, 6), ClipToBounds = true, BorderThickness = new Thickness(1), BorderBrush = (Brush)W.FindResource("CardBorder"),
                Background = new ImageBrush(Custom.Load(path, 2560)) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center }, Child = g,
            };
        }
        Border Poster(string path, double width)
        {
            return new Border
            {
                Width = width, Height = width * 1.5, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)),
                Background = new ImageBrush(Custom.Load(path, (int)(width * 3))) { Stretch = Stretch.UniformToFill },
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Primary, BlurRadius = 46, ShadowDepth = 0, Opacity = 0.5 },
            };
        }

        // ---------- fix states, as the installed engine declares them ----------
        static FixCatalog cat; static (string sha, DateTime mtime, long size) engineKey; static EngineInfo engineInfo; static bool enginePrompts;
        static FixCatalog Cat { get { return cat ?? (cat = FixSystem.Catalog(new FixHome(P.Root))); } }
        static EngineInfo Engine()
        {
            var fi = new FileInfo(P.Larp);
            if (engineInfo != null && fi.Exists && engineKey.mtime == fi.LastWriteTimeUtc && engineKey.size == fi.Length) return engineInfo;
            engineInfo = EngineInfo.Read(P.Larp);
            engineKey = (engineInfo.Sha256, fi.Exists ? fi.LastWriteTimeUtc : DateTime.MinValue, fi.Exists ? fi.Length : 0);
            try
            {
                var markers = File.Exists(P.Larp) ? Encoding.ASCII.GetString(File.ReadAllBytes(P.Larp)) : "";
                enginePrompts = markers.Contains("LARP_PROMPTS") || markers.Contains("LARP_KEY_ICONS");
            }
            catch { enginePrompts = false; }
            return engineInfo;
        }
        static readonly Dictionary<string, string> FeatureOf = new Dictionary<string, string>
        {
            { "ps5-prompts", "ps5-prompts" }, { "dualsense-touchpad", "dualsense-touchpad" }, { "mouse-capture", "mouse-capture" }, { "f2-mouse-release", "f2-mouse-release" },
            { "window-title", "custom-title" }, { "window-icons", "custom-icons" }, { "engine-branding", "gimzzy-attribution" },
        };
        static List<FixReport> EngineReport()
        {
            var info = Engine(); var list = info.Report(Cat);
            if (enginePrompts)
            {
                var prompts = list.FirstOrDefault(r => r.Def.Id == "ps5-prompts" && (r.State == FixState.Unknown || r.State == FixState.NotApplied));
                if (prompts != null)
                {
                    prompts.State = FixState.Integrated;
                    prompts.Detail = "Selezione delle icone disponibile nel motore.";
                }
            }
            if (info.Manifest == null)
            {
                var feats = Updater.Installed().features;
                foreach (var r in list.Where(r => r.State == FixState.Unknown))
                {
                    string f;
                    if (FeatureOf.TryGetValue(r.Def.Id, out f) && feats.Contains(f)) { r.State = FixState.Applied; r.Detail = "Dichiarata dal file di versione del pacchetto."; }
                    else if (r.Def.Kind == "setting") { r.State = FixState.Integrated; r.Detail = "Impostazione del motore."; }
                    else if (r.Def.Id == "runtime-module" || r.Def.Id == "window-title" || r.Def.Id == "window-icons") { r.State = FixState.NotApplied; r.Detail = "Assente in questo motore: «Applica tutti i fix compatibili» la aggiunge."; }
                }
            }
            return list;
        }
        static bool SwitchUsable(FixReport r) { return r.SwitchReady || (r.Def.Id == "ps5-prompts" && enginePrompts); }
        Brush StateBrush(FixState s) { return s == FixState.Applied || s == FixState.Integrated ? Ok : s == FixState.Incompatible ? Err : s == FixState.Unknown ? Muted : Warn; }
        UIElement FixStates(params string[] groups)
        {
            var sp = new StackPanel();
            List<FixReport> rep; try { rep = EngineReport(); } catch (Exception e) { sp.Children.Add(Check(false, "Stato dei fix non leggibile", e.Message, true)); return sp; }
            foreach (var r in rep.Where(r => groups.Contains(r.Def.Group)))
            {
                bool present = r.State == FixState.Applied || r.State == FixState.Integrated;
                bool off = present && r.Def.HasSwitch && SwitchUsable(r) && !FixSwitches.On(Cfg, r.Def.Id);
                sp.Children.Add(Check(present && !off, r.Def.Name + (off ? " (disattivata)" : present ? "" : " · " + FixText.It(r.State)), r.Def.Desc, !present || off));
            }
            return sp;
        }
        UIElement HomeMods()
        {
            var c = Card("Modifiche attive", "Lette dal motore installato. Si gestiscono in Fix e miglioramenti.", FixStates("Controller", "Mouse", "Finestra", "Avvio"), Buttons(Btn("Fix e miglioramenti", () => Show("fixes"), false, "")));
            return c;
        }

        // ---------- fix system: start, end of a session, after an update ----------
        static bool fixBusy; static CancellationTokenSource fixCts; static readonly StringBuilder fixLog = new StringBuilder(); static List<FixReport> srcReport; static string srcInfo;
        TextBox fixLogBox;
        static FixHome FixHomeOf() { return new FixHome(P.Root); }
        void FixSay(string m)
        {
            lock (fixLog) fixLog.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + m);
            W.Dispatcher.BeginInvoke(new Action(() => { if (fixLogBox != null) { lock (fixLog) fixLogBox.Text = fixLog.ToString(); fixLogBox.ScrollToEnd(); } }));
        }
        void FixStartup()
        {
            var home = FixHomeOf();
            Bg(() =>
            {
                // an engine replaced by an update, a fix or a restore gets the chosen game icons again
                try { var ir = EngineIcon.SyncNow(); if (ir != null) Log.W("engine icon at start: " + ir); } catch (Exception e) { Log.W("engine icon: " + e.Message); }
                var info = Engine();
                var known = home.Get("engine_sha");
                bool changed = known.Length > 0 && info.Sha256 != null && known != info.Sha256;
                if (info.Sha256 != null) home.Set("engine_sha", info.Sha256);
                if (changed) home.Log("new engine detected: " + info.Version + " " + info.Sha256);
                string pending = null;
                if (FixSystem.HasPending(home) && !FixSystem.EngineRunning(home)) pending = FixSystem.RunPending(home);
                return (changed, info.Version, pending);
            }, r =>
            {
                if (r.pending != null) { engineInfo = null; Toast("Completata l'operazione sui fix rimandata alla chiusura del gioco"); }
                if (!r.changed) return;
                if (home.Get("auto", "off") == "on") { Toast("Nuovo motore " + r.Version + ": verifica e applicazione automatica dei fix"); StartFixJob(true); }
                else Toast("Nuovo motore " + r.Version + " rilevato: verifica i fix in Fix e miglioramenti");
            }, ex => Log.W("fix startup: " + ex.Message));
        }
        void AfterEngineExit()
        {
            var home = FixHomeOf();
            if (home.Get("icon_pending") == "1")
                Bg(() => { Thread.Sleep(1200); return EngineIcon.SyncNow(); }, r => { if (r == "applied") Toast("Icone del gioco applicate al motore"); }, ex => Log.W("engine icon after exit: " + ex.Message));
            if (!FixSystem.HasPending(home)) return;
            Bg(() => { Thread.Sleep(1500); return FixSystem.RunPending(home); }, r => { engineInfo = null; if (r != null) Info("Fix e miglioramenti", "Il gioco è stato chiuso: è stata completata l'operazione sui fix rimasta in attesa."); if (current == "fixes") Show("fixes"); },
                ex => Error("Operazione sui fix non completata", ex.Message));
        }
        public void FixAfterUpdate()
        {
            engineInfo = null;
            var home = FixHomeOf();
            try { var info = Engine(); if (info.Sha256 != null) home.Set("engine_sha", info.Sha256); } catch { }
            if (home.Get("auto", "off") == "on") StartFixJob(true);
        }
        void StartFixJob(bool auto)
        {
            if (fixBusy) { Toast("Un'operazione sui fix è già in corso"); return; }
            var home = FixHomeOf(); var c = Cat;
            fixBusy = true; fixCts = new CancellationTokenSource(); var ct = fixCts.Token;
            lock (fixLog) fixLog.Clear();
            FixSay(auto ? "Verifica e applicazione automatica dopo l'aggiornamento." : "Applicazione di tutti i fix compatibili.");
            if (current == "fixes") Show("fixes");
            Task.Run(() =>
            {
                var src = FixSystem.DefaultSource(home);
                if (!FixSystem.IsSource(src)) throw new InvalidOperationException("Sorgente della build non trovato. Indica in Fix e miglioramenti la cartella del sorgente del motore installato (quella con Cargo.toml).");
                FixSay("Sorgente: " + src);
                return FixSystem.ApplyAll(home, c, src, c.Fixes.Where(f => f.Kind == "source").Select(f => f.Id), true, true, FixSay, ct);
            }).ContinueWith(t =>
            {
                fixBusy = false; engineInfo = null;
                if (t.IsFaulted)
                {
                    var m = t.Exception.GetBaseException().Message; FixSay("ERRORE: " + m);
                    Error("Fix non applicati", m + "\n\nIl motore installato non è stato modificato.");
                }
                else
                {
                    var r = t.Result; var a = r.Applied;
                    var lines = new List<string>();
                    lines.Add(a.Applied.Count > 0 ? "Applicati: " + string.Join(", ", a.Applied.Select(id => Cat[id].Name)) + "." : "Nessun fix nuovo da applicare.");
                    if (a.Switches.Count > 0) lines.Add("Interruttori aggiunti: " + string.Join(", ", a.Switches.Select(id => Cat[id].Name)) + ".");
                    foreach (var s in a.Skipped) lines.Add("Non applicato: " + s);
                    lines.Add(r.NothingToDo ? "Il motore installato è già aggiornato." : r.Deferred ? "Il gioco è aperto: il nuovo motore sarà installato alla sua chiusura." : r.Installed != null ? (r.Backup == null ? "Motore già identico." : "Motore installato (backup del precedente in UserData\\fix\\backups).") : "");
                    srcReport = r.After; srcInfo = "Versione " + r.Version + (r.Comparison != null ? " · " + r.Comparison : "");
                    Info("Fix e miglioramenti", string.Join("\n\n", lines.Where(l => l.Length > 0)));
                    var inst = Updater.Installed(); statusRight.Text = "Motore " + inst.version + " · " + Custom.LauncherName + " " + AppInfo.LauncherVersion;
                }
                if (current == "fixes") Show("fixes");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- GESTIONE FIX ----------
        UIElement FixPage()
        {
            var home = FixHomeOf();
            var info = Engine();
            List<FixReport> rep = EngineReport();
            var eng = Card("Motore installato", null,
                Row("Versione", info.Gimzzy ? "Build GIMZZY" : "Build non riconosciuta", T(info.Version ?? "?", "H2")),
                Row("Impronta", "SHA-256 di bin\\larp.exe", T(info.Sha256 == null ? "-" : info.Sha256.Substring(0, 16) + "…", "Muted")),
                Check(info.Manifest != null, info.Manifest != null ? "Il motore dichiara i propri fix" : "Il motore non dichiara i propri fix",
                    info.Manifest != null ? "Gli stati sono letti dall'eseguibile installato." : "Build compilata prima del sistema fix: gli stati vengono dal file di versione. «Applica tutti i fix compatibili» aggiunge titolo e icone personalizzabili e gli interruttori.", true),
                FixSystem.HasPending(home) ? Check(false, "Operazione in attesa", FixSystem.PendingText(home), true) : null);

            var srcBox = new TextBox { Text = home.Get("source_dir"), Width = 560 };
            if (srcBox.Text.Length == 0) Bg(() => { try { return FixSystem.DefaultSource(home) ?? ""; } catch { return ""; } }, s => { if (srcBox.Text.Length == 0) srcBox.Text = s; });
            var srcText = T(srcInfo ?? "Premi «Verifica tutti i fix» per confrontare il sorgente con la build precedente.", "Muted");
            Action saveSrc = () =>
            {
                var s = srcBox.Text.Trim();
                if (s.Length == 0) { home.Set("source_dir", ""); return; }
                var found = FixSystem.FindSource(s);
                if (found == null) throw new InvalidOperationException("Nella cartella non c'è un sorgente del motore (Cargo.toml e apps\\larp\\src\\run.rs).");
                home.Set("source_dir", found); srcBox.Text = found;
            };
            var src = Card("Sorgente della build", "I fix si applicano a una copia di lavoro in UserData\\fix\\work: il sorgente scelto non viene mai modificato.",
                Row("Cartella del sorgente", null, srcBox),
                Buttons(Btn("Scegli…", () => { var d = PickFolder("Cartella del sorgente della build del motore (con Cargo.toml)", srcBox.Text); if (d != null) { srcBox.Text = d; saveSrc(); srcReport = null; srcInfo = null; Show("fixes"); } }, false, ""),
                        Btn("Usa il sorgente del pacchetto", () => { home.Set("source_dir", ""); srcBox.Text = ""; srcReport = null; srcInfo = null; Show("fixes"); }, false)),
                srcText);

            fixLogBox = new TextBox { IsReadOnly = true, Height = 150, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            lock (fixLog) fixLogBox.Text = fixLog.Length > 0 ? fixLog.ToString() : "Nessuna operazione in questa sessione.";
            var busy = new ProgressBar { IsIndeterminate = true, Visibility = fixBusy ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 8) };
            var actions = Card("Azioni", "Si applicano solo i fix compatibili con la build; quelli già integrati dagli sviluppatori non vengono duplicati. Prima di installare viene salvata una copia del motore; se il gioco è aperto l'installazione avviene alla sua chiusura.",
                Buttons(
                    Btn("Verifica tutti i fix", () =>
                    {
                        try { saveSrc(); } catch (Exception e) { Error("Sorgente non valido", e.Message); return; }
                        engineInfo = null; srcText.Text = "Analisi in corso…";
                        Bg(() =>
                        {
                            var s = FixSystem.DefaultSource(home);
                            if (!FixSystem.IsSource(s)) return ((List<FixReport>)null, "Nessun sorgente: stati letti solo dal motore installato.");
                            var idx = FixSystem.Index(s); var fp = FixSystem.Fingerprint(idx);
                            var cmp = FixSystem.CompareWithPrevious(home, fp, idx, Cat);
                            return (FixAnalyzer.Analyze(Cat, new SourceTree(s)), "Sorgente versione " + FixSystem.SourceVersion(s) + (cmp != null ? " · " + cmp : ""));
                        }, r => { srcReport = r.Item1; srcInfo = r.Item2; home.Log("verify: " + srcInfo); Show("fixes"); Toast("Verifica completata"); });
                    }, false, ""),
                    Btn("Applica tutti i fix compatibili", () =>
                    {
                        try { saveSrc(); } catch (Exception e) { Error("Sorgente non valido", e.Message); return; }
                        if (FixSystem.Cargo() == null) { Error("Compilatore non trovato", "Per applicare i fix serve Rust (cargo) installato su questo PC: https://rustup.rs. Gli interruttori e le personalizzazioni funzionano anche senza."); return; }
                        Ask("Applicare i fix compatibili?", "Il sorgente viene copiato in UserData\\fix\\work, i fix compatibili applicati alla copia e il motore compilato (alcuni minuti). Il motore installato viene sostituito solo se la compilazione riesce, dopo un backup. Impostazioni grafiche, salvataggi, shader, cache e personalizzazioni non vengono toccati.",
                            ("Applica", true, () => StartFixJob(false)), ("Annulla", false, null));
                    }, true, ""),
                    Btn("Importa pacchetto Fix…", () =>
                        Ask("Importa pacchetto Fix", "Un pacchetto è un archivio ZIP o una cartella con un file .gfix (anche il vecchio GIMZZY-FIX-DA-CONDIVIDERE, che viene riconosciuto ma i suoi script non vengono eseguiti).",
                            ("Archivio ZIP…", true, () => { using (var d = new WinForms.OpenFileDialog { Filter = "Archivio ZIP (*.zip)|*.zip" }) if (d.ShowDialog() == WinForms.DialogResult.OK) ImportFix(d.FileName); }),
                            ("Cartella…", false, () => { var d = PickFolder("Cartella del pacchetto Fix", null); if (d != null) ImportFix(d); }), ("Annulla", false, null)), false, ""),
                    Btn("Ripristina modifiche", () => Ask("Ripristinare il motore precedente?", "Torna il motore com'era prima dell'ultima modifica fatta da Fix e miglioramenti (il motore attuale viene salvato prima).",
                        ("Ripristina", true, () => Bg(() => FixSystem.Restore(home, false), m => { engineInfo = null; Info("Ripristino", m); Show("fixes"); })), ("Annulla", false, null)), false, ""),
                    Btn("Ripristina versione originale", () => Ask("Ripristinare la versione originale?", "Torna il motore della build com'era prima di qualsiasi fix applicato da qui (il motore attuale viene salvato prima).",
                        ("Ripristina", true, () => Bg(() => FixSystem.Restore(home, true), m => { engineInfo = null; Info("Ripristino", m); Show("fixes"); })), ("Annulla", false, null)), false, ""),
                    fixBusy ? Btn("Interrompi", () => { fixCts?.Cancel(); Toast("Interruzione richiesta"); }, false, "") : null),
                Row("Dopo ogni aggiornamento", "Verifica e applica automaticamente i fix compatibili quando il motore cambia.", Toggle(home.Get("auto", "off") == "on", v => home.Set("auto", v ? "on" : "off"))),
                busy, fixLogBox,
                Buttons(Btn("Apri log", () => { if (File.Exists(home.LogFile)) Open(home.LogFile); else Toast("Nessun log"); }, false, ""), Btn("Apri cartella fix", () => { Directory.CreateDirectory(home.Dir); Open(home.Dir); }, false, "")));

            var list = new StackPanel();
            foreach (var r in rep)
            {
                var fix = r.Def; var rr = r;
                var g = new Grid { Margin = new Thickness(0, 8, 0, 10) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
                var l = T(fix.Name, "Body"); l.FontWeight = FontWeights.SemiBold; left.Children.Add(l);
                left.Children.Add(T(fix.Desc + (fix.Package != "integrato" ? "  (pacchetto " + fix.Package + ")" : ""), "Muted"));
                var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                chips.Children.Add(Chip("Motore: " + FixText.It(r.State), StateBrush(r.State)));
                var s = srcReport?.FirstOrDefault(x => x.Def.Id == fix.Id);
                if (s != null && fix.Kind == "source") chips.Children.Add(Chip("Sorgente: " + FixText.It(s.State), StateBrush(s.State)));
                left.Children.Add(chips);
                var why = s != null && (s.State == FixState.Incompatible || s.State == FixState.UpdateNeeded) ? s.Detail : r.State == FixState.Incompatible || r.State == FixState.UpdateNeeded ? r.Detail : null;
                if (!string.IsNullOrEmpty(why)) { var wt = T(why, "Muted"); wt.Foreground = Warn; left.Children.Add(wt); }
                g.Children.Add(left);
                UIElement ctl = null;
                bool present = r.State == FixState.Applied || r.State == FixState.Integrated;
                if (fix.HasSwitch || fix.Id == "ps5-prompts")
                {
                    var tg = Toggle(FixSwitches.On(Cfg, fix.Id), v => Cfg.SetFlag("fix_" + fix.Id, v));
                    tg.IsEnabled = present && SwitchUsable(r);
                    tg.ToolTip = tg.IsEnabled ? "Vale dal prossimo avvio del gioco." : present ? "Questo motore non ha l'interruttore: «Applica tutti i fix compatibili» lo aggiunge." : "Fix non presente nel motore.";
                    ctl = tg;
                }
                else if (fix.Id == "intro") ctl = Toggle(Cfg.Flag("intro", true), v => Cfg.SetFlag("intro", v));
                else if (fix.Id == "fullscreen")
                {
                    var ini = EngineSettings.Open(SettingsFile); var cur = ini.Get("fullscreen", "default");
                    ctl = Toggle(cur == "on" || cur == "true", v => { var f = EngineSettings.Open(SettingsFile); var st = EngineSettings.Parse(f).FirstOrDefault(x => x.Key == "fullscreen"); f.Set("fullscreen", v ? "on" : "off", st?.Section); f.Save(); });
                }
                else if (fix.Id == "window-title" || fix.Id == "window-icons") ctl = Btn("Personalizzazione", () => Show("custom"), false, "");
                if (ctl != null) { Grid.SetColumn(ctl, 1); g.Children.Add(ctl); }
                list.Children.Add(g);
            }
            var fixes = Card("Fix", "Stati possibili: Applicata, Non applicata, Già integrata nella build, Incompatibile, Aggiornamento necessario. Gli interruttori valgono dal prossimo avvio del gioco.", list);
            return PageOf("Fix e miglioramenti", "Le modifiche GIMZZY al motore: verifica, applicazione sicura alle nuove build, ripristino.", eng, actions, fixes, src);
        }
        void ImportFix(string path)
        {
            var home = FixHomeOf();
            Bg(() => FixSystem.Import(home, path), m => { cat = null; Info("Pacchetto Fix", m); Show("fixes"); });
        }

        // ---------- SALVATAGGI ----------
        UIElement SavesPage()
        {
            var title = Saves.TitleOf(Game);
            var dir = Saves.SavesDir(title);
            var last = T("…", "Body"); var slots = new StackPanel();
            Bg(() => Saves.Current(title), set =>
            {
                last.Text = set.Slots.Count == 0 ? "Nessun salvataggio" : set.Newest.ToString("dddd d MMMM yyyy, HH:mm");
                slots.Children.Clear();
                foreach (var sl in set.Slots.OrderByDescending(x => x.Modified))
                    slots.Children.Add(Check(true, sl.Container, "Ultima modifica " + sl.Modified.ToString("dd/MM/yyyy HH:mm") + " · " + Util.Size(sl.Bytes) + " · " + sl.Version));
                if (set.Problems.Count > 0 && set.Slots.Count > 0) slots.Children.Add(Check(false, "Controllo dei salvataggi", string.Join("\n", set.Problems), true));
            });
            var profiles = new ComboBox { Width = 230 };
            foreach (var n in Saves.ProfileNames()) profiles.Items.Add(new ComboBoxItem { Content = n, Tag = n });
            profiles.SelectedIndex = 0;
            profiles.SelectionChanged += (s, e) =>
            {
                var n = (profiles.SelectedItem as ComboBoxItem)?.Tag as string; if (n == null || n == Saves.ActiveProfile) return;
                if (Saves.Busy(Run)) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare profilo: i salvataggi in uso non vengono toccati mentre giochi."); Show("saves"); return; }
                Ask("Usare il profilo «" + n + "»?", "I salvataggi attuali restano nel profilo «" + Saves.ActiveProfile + "» (con un backup) e il gioco userà quelli di «" + n + "».",
                    ("Cambia profilo", true, () => Bg(() => { Saves.SwitchProfile(n, title); return true; }, _ => { Toast("Profilo «" + n + "» in uso"); Show("saves"); }, ex => { Error("Profilo non cambiato", ex.Message); Show("saves"); })),
                    ("Annulla", false, () => Show("saves")));
            };
            var profRow = new StackPanel { Orientation = Orientation.Horizontal };
            profRow.Children.Add(profiles);
            var np = Btn("Nuovo…", () => Prompt("Nuovo profilo", "Nome del profilo (vuoto, da usare per una nuova partita o per importare salvataggi):", "", n => { Saves.NewProfile(n, title); Toast("Profilo creato"); Show("saves"); }), false, "");
            np.Margin = new Thickness(10, 0, 0, 0); profRow.Children.Add(np);
            var cur = Card("Salvataggi in uso", null,
                Row("Percorso dei salvataggi", "Dentro il pacchetto, in UserData: gli aggiornamenti del motore non lo toccano.", new TextBlock { Text = dir, Foreground = Brushes.White, FontSize = 13, MaxWidth = 560, TextWrapping = TextWrapping.Wrap }),
                Row("Profilo in uso", "Ogni profilo ha i propri salvataggi.", profRow),
                Row("Ultimo salvataggio", null, last),
                slots,
                Buttons(Btn("Apri cartella dei salvataggi", () => { Directory.CreateDirectory(dir); Open(dir); }, false, ""),
                        Btn("Backup ora", () => Bg(() => Saves.Backup(title, "manuale", false), b => { Toast(b == null ? "Nessun salvataggio da copiare" : "Backup creato"); Show("saves"); }), true, "")));

            var known = Saves.KnownSources(title);
            var imp = Card("Importa salvataggi", "Da una cartella di salvataggi precedenti (un altro pacchetto GIMZZY, larp, una copia di backup). Prima viene creato un backup e verificata la compatibilità.",
                known.Count > 0 ? T("Trovati su questo PC:", "Muted") : null,
                known.Count > 0 ? Buttons(known.Select(k => (UIElement)Btn(k.label, () => ImportSaves(k.dir, title), false, "")).ToArray()) : null,
                Buttons(Btn("Scegli cartella…", () => { var d = PickFolder("Cartella con i salvataggi da importare (anche la cartella data o saves di una copia precedente)", null); if (d != null) ImportSaves(d, title); }, true, "")));

            var bl = new StackPanel();
            var backups = Saves.List();
            if (backups.Count == 0) bl.Children.Add(T("Nessun backup. Ne viene creato uno prima di ogni importazione, ripristino o cambio di profilo.", "Muted"));
            foreach (var b in backups.Take(12))
            {
                var bb = b;
                bl.Children.Add(Row(bb.Date.ToString("dd/MM/yyyy HH:mm") + " · " + (bb.Profile ?? "?"), (bb.Reason ?? "") + " · " + bb.Files + " file · " + Util.Size(bb.Bytes) + (bb.Auto ? " · automatico" : ""),
                    Btn("Ripristina", () =>
                    {
                        if (Saves.Busy(Run)) { Error("Gioco in esecuzione", "Chiudi il gioco prima di ripristinare i salvataggi."); return; }
                        Ask("Ripristinare questo backup?", "I salvataggi attuali del profilo «" + Saves.ActiveProfile + "» vengono prima salvati in un nuovo backup, poi sostituiti da quelli del " + bb.Date.ToString("dd/MM/yyyy HH:mm") + ".",
                            ("Ripristina", true, () => Bg(() => Saves.Restore(bb.File, title), m => { Info("Salvataggi ripristinati", m); Show("saves"); })), ("Annulla", false, null));
                    }, false, "")));
            }
            var keep = Combo(new[] { ("5", "5"), ("10", "10"), ("20", "20"), ("50", "50") }, Saves.KeepAuto.ToString(), v => Saves.Set("backup_auto_keep", v), 120);
            var bk = Card("Backup", "Archivi ZIP in UserData\\Salvataggi\\backup, verificati dopo la creazione. Quelli manuali non vengono mai eliminati.",
                Row("Backup automatico prima di ogni avvio", "Solo se i salvataggi sono cambiati dall'ultimo backup.", Toggle(Saves.Get("backup_auto", "on") == "on", v => Saves.Set("backup_auto", v ? "on" : "off"))),
                Row("Backup automatici da conservare", null, keep),
                bl,
                Buttons(Btn("Ripristina da file…", () =>
                {
                    if (Saves.Busy(Run)) { Error("Gioco in esecuzione", "Chiudi il gioco prima di ripristinare i salvataggi."); return; }
                    using (var d = new WinForms.OpenFileDialog { Filter = "Archivio ZIP (*.zip)|*.zip", Title = "Backup dei salvataggi (anche quelli esportati dalla versione precedente del launcher)" })
                        if (d.ShowDialog() == WinForms.DialogResult.OK) { var f = d.FileName; Bg(() => Saves.Restore(f, title), m => { Info("Salvataggi ripristinati", m); Show("saves"); }); }
                }, false, ""), Btn("Apri cartella dei backup", () => { Directory.CreateDirectory(Saves.BackupDir); Open(Saves.BackupDir); }, false, "")));
            return PageOf("Salvataggi", "Percorso, profili, importazione dei vecchi salvataggi e backup. Titolo " + title + ".", cur, imp, bk);
        }
        void ImportSaves(string dir, string title)
        {
            if (Saves.Busy(Run)) { Error("Gioco in esecuzione", "Chiudi il gioco prima di importare: i salvataggi in uso non vengono toccati mentre giochi."); return; }
            Bg(() => Saves.Find(dir), set =>
            {
                var why = Saves.Incompatible(set, title);
                if (why != null) { Error("Salvataggi non importabili", why); return; }
                var text = "Trovati " + set.Slots.Count + " salvataggi (" + string.Join(", ", set.Slots.Select(s => s.Container).Distinct()) + "), l'ultimo del " + set.Newest.ToString("dd/MM/yyyy HH:mm") + ".\n" +
                    (set.TitleId != null ? "Titolo " + set.TitleId + ": compatibile.\n" : "La cartella non indica il titolo: verranno usati per " + title + ".\n") +
                    (set.Users[0] != Saves.EngineUser ? "Utente " + set.Users[0] + ": adattato all'utente del motore.\n" : "") +
                    "\nPrima dell'importazione viene creato un backup dei salvataggi attuali.";
                Ask("Importa salvataggi", text,
                    ("Sostituisci quelli attuali", true, () => Bg(() => Saves.Import(set, title, Saves.ImportMode.Replace), m => { Info("Importazione completata", m); Show("saves"); })),
                    ("Nuovo profilo…", false, () => Prompt("Nuovo profilo", "Nome del profilo per i salvataggi importati:", "Importati " + DateTime.Now.ToString("dd-MM"), n => Bg(() => Saves.Import(set, title, Saves.ImportMode.NewProfile, n), m => { Info("Importazione completata", m); Show("saves"); }))),
                    ("Annulla", false, null));
            });
        }
        void Prompt(string title, string text, string def, Action<string> ok)
        {
            CloseDialog();
            var box = new TextBox { Text = def, Width = 460, Margin = new Thickness(0, 4, 0, 18) };
            var overlay = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 5, 2, 12)) };
            var card = new Border { Style = (Style)W.FindResource("Card"), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(28), Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x2C)) };
            var sp = new StackPanel(); sp.Children.Add(T(title, "H2", 21)); sp.Children.Add(T(text, "Body")); sp.Children.Add(box);
            var bp = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var go = Btn("OK", () => { var v = box.Text; CloseDialog(); try { ok(v); } catch (Exception e) { Error("Operazione non riuscita", e.Message); } }, true);
            var no = Btn("Annulla", CloseDialog); no.Margin = new Thickness(10, 0, 0, 0); go.Margin = new Thickness(10, 0, 0, 0);
            bp.Children.Add(no); bp.Children.Add(go); sp.Children.Add(bp); card.Child = sp; overlay.Child = card;
            Grid.SetColumnSpan(overlay, 2); rootGrid.Children.Add(overlay); dialog = overlay;
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) go.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
        }

        // ---------- PERSONALIZZAZIONE ----------
        UIElement CustomPage()
        {
            List<FixReport> rep = null; try { rep = EngineReport(); } catch { }
            Func<string, bool> has = id => rep != null && rep.Any(r => r.Def.Id == id && (r.State == FixState.Applied || r.State == FixState.Integrated) && Engine().Manifest != null);
            bool titleOk = has("window-title"), iconsOk = has("window-icons");

            var names = new StackPanel();
            foreach (var kv in Custom.Texts)
            {
                var key = kv.Key;
                var box = new TextBox { Text = Custom.Get(key), Width = 360 };
                if (key == "game_name" && !Custom.IsSet(key)) box.Text = "";
                string help = key == "game_title" ? "Sostituisce per tutta la sessione «Americas | … | FPS». Vuoto: il titolo del motore, con l'attribuzione GIMZZY." + (titleOk ? "" : " Richiede il motore con i fix applicati (Fix e miglioramenti).")
                    : key == "game_name" ? "Mostrato in Home e Gioca. Vuoto: il nome letto dai file del gioco."
                    : key == "launcher_title" ? "Barra delle applicazioni, Alt+Tab e intestazione del launcher." : key == "sidebar_name" ? "Accanto al logo, in alto a sinistra." : "Schermata iniziale, Home e barra di stato.";
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(box);
                var save = Btn("Salva", () =>
                {
                    Custom.Set(key, box.Text);
                    if (key.StartsWith("launcher") || key == "sidebar_name") Reload(); else { Toast("Salvato"); Show("custom"); }
                }, true); save.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(save);
                var def = Btn("Predefinito", () => { Custom.Reset(key); if (key.StartsWith("launcher") || key == "sidebar_name") Reload(); else Show("custom"); }); def.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(def);
                box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); };
                names.Children.Add(Row(kv.Value.label, help, row));
            }

            var colors = new StackPanel();
            foreach (var key in new[] { "color_primary", "color_secondary" })
            {
                var k = key;
                var box = new TextBox { Text = Custom.Get(k), Width = 110 };
                var sw = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 10, 0), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)), Background = new SolidColorBrush(Custom.ColorOf(k)) };
                box.TextChanged += (s, e) => { var c = Custom.NormColor(box.Text); if (c != null) sw.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); };
                var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(sw); row.Children.Add(box);
                foreach (var pre in k == "color_primary" ? new[] { "#FF3D8B", "#FF5E3A", "#FFB000", "#00D1C1", "#3DA5FF", "#B04DFF" } : new[] { "#7B2FF7", "#3D2BFF", "#00A3FF", "#14B8A6", "#E0218A", "#FF6A3D" })
                {
                    var pc = pre; var chip = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pc)), ToolTip = pc, VerticalAlignment = VerticalAlignment.Center };
                    chip.MouseLeftButtonUp += (s, e) => box.Text = pc; row.Children.Add(chip);
                }
                colors.Children.Add(Row(k == "color_primary" ? "Colore principale" : "Colore secondario", k == "color_primary" ? "Pulsanti, evidenziazioni, bagliori." : "Seconda tinta dei gradienti.", row));
                colors.Tag = (colors.Tag as List<(string, TextBox)> ?? new List<(string, TextBox)>()); ((List<(string, TextBox)>)colors.Tag).Add((k, box));
            }
            var colorCard = Card("Colori dell'interfaccia", "Applicati a tutte le sezioni.", colors,
                Buttons(Btn("Applica colori", () => { foreach (var (k, b) in (List<(string, TextBox)>)colors.Tag) Custom.Set(k, b.Text); Reload(); }, true, ""),
                        Btn("Colori predefiniti", () => { Custom.Reset("color_primary"); Custom.Reset("color_secondary"); Reload(); }, false, "")));

            var imgs = new StackPanel();
            foreach (var slot in Custom.Slots) imgs.Children.Add(ImageRow(slot, slot.Key.StartsWith("game_icon") && !iconsOk));

            var hasLogo = Custom.ImagePath("logo") != null;
            var oneRow = Row("Un solo logo per tutto", hasLogo ? "Il logo caricato diventa l'icona di launcher, eseguibile, collegamento, finestra del gioco, barra delle applicazioni e Alt+Tab. Spento: ogni icona usa l'immagine scelta qui sotto." : "Carica prima un logo (sezione Immagini e icone).",
                Toggle(Custom.OneIconChosen, v =>
                {
                    Custom.SetOneIcon(v);
                    try { Custom.ApplyExeIcon(); } catch (Exception e) { Error("Icona dell'eseguibile non cambiata", e.Message); }
                    try { Custom.ApplyWindowIcons(W); } catch { }
                    SyncEngineIcon();
                }));
            if (!hasLogo && !Custom.OneIconChosen) oneRow.IsEnabled = false;
            var engRow = Row("Icona del gioco nel motore", EngineIcon.State() + " Viene aggiornata da sola a ogni avvio e dopo fix e aggiornamenti; il motore originale resta salvato in UserData\\fix\\icon.",
                Btn("Applica ora", () => SyncEngineIcon(), false, ""));
            var sc = Custom.ShortcutFile;
            var scRow = Row("Collegamento sul desktop", sc != null ? "Presente: " + System.IO.Path.GetFileName(sc) + ". Nome e icona seguono la personalizzazione." : "Non presente. Il collegamento usa il nome e l'icona del launcher.",
                sc != null ? Btn("Rimuovi", () => { Custom.RemoveShortcut(); Toast("Collegamento rimosso"); Show("custom"); }, false, "")
                           : Btn("Crea", () => { try { Custom.MakeShortcut(); Toast("Collegamento creato sul desktop"); } catch (Exception e) { Error("Collegamento non creato", e.Message); } Show("custom"); }, true, ""));
            var iconsCard = Card("Icone e collegamenti", "Dove compaiono le icone personalizzate fuori dal launcher.", oneRow, engRow, scRow);
            var lay = HomeLayout.Load();
            var layoutCard = Card("Home", "Lo sfondo della Home è l'immagine «Sfondo della Home» (o, se manca, la copertina); il logo prende il posto del nome del gioco.",
                Row("Oscuramento dello sfondo", "Quanto lo sfondo viene scurito dietro al testo e al pulsante GIOCA.", Combo(new[] { ("leggera", "Leggero"), ("media", "Medio"), ("forte", "Forte") }, lay.BgDim, v => { var l = HomeLayout.Load(); l.BgDim = v; l.Save(); })));
            var preview = Card("Anteprima della finestra del gioco", "Come appariranno titolo e icone al prossimo avvio del gioco.", GamePreview());
            var reset = Card("Ripristina tutto", "Nomi, titoli, colori e immagini tornano ai valori predefiniti.",
                Buttons(Btn("Ripristina tutte le personalizzazioni", () => Ask("Ripristinare tutto?", "Tutte le personalizzazioni vengono eliminate da UserData\\Personalizzazione.", ("Ripristina", true, () => { Custom.ResetAll(); Reload(); }), ("Annulla", false, null)), false, ""),
                        Btn("Apri cartella", () => { Directory.CreateDirectory(Custom.Dir); Open(Custom.Dir); }, false, "")));
            return PageOf("Personalizzazione", "Salvata in UserData\\Personalizzazione: resta dopo la chiusura, il riavvio e gli aggiornamenti. Usa solo immagini di cui hai i diritti d'uso.",
                Card("Nomi e titoli", null, names), preview, iconsCard, layoutCard, Card("Immagini e icone", "ICO, PNG, JPG o WEBP. Le icone diventano file ICO multi-risoluzione (16-256 px) senza deformare le proporzioni; le immagini grandi vengono ridotte al massimo a 4K.", imgs), colorCard, reset);
        }
        UIElement GamePreview()
        {
            var title = Custom.Get("game_title"); if (string.IsNullOrWhiteSpace(title)) title = "Americas | Larp, GIMZZY build (modified) | 60 fps …";
            Func<string, int, ImageSource> icon = (key, px) =>
            {
                try
                {
                    var path = Custom.ImagePath(key);
                    var bytes = path != null ? File.ReadAllBytes(path) : Custom.DefaultIcon();
                    var dec = new IconBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    return dec.Frames.OrderBy(f => Math.Abs(f.PixelWidth - px)).First();
                }
                catch { return null; }
            };
            var bar = new Border { CornerRadius = new CornerRadius(10, 10, 0, 0), Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24)), Padding = new Thickness(12, 8, 12, 8), Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
            var bsp = new StackPanel { Orientation = Orientation.Horizontal };
            bsp.Children.Add(new Image { Source = icon("game_icon_small", 16), Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0) });
            bsp.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 470 });
            bar.Child = bsp;
            var body = new Border { Width = 520, Height = 60, HorizontalAlignment = HorizontalAlignment.Left, Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x0F, 0x4D), Primary, 0), CornerRadius = new CornerRadius(0, 0, 10, 10), Margin = new Thickness(0, 0, 0, 14) };
            var alt = new StackPanel { Orientation = Orientation.Horizontal };
            Func<string, string, ImageSource, double, UIElement> mock = (label, sub, src, size) =>
            {
                var b = new Border { CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), Padding = new Thickness(14), Margin = new Thickness(0, 0, 14, 0), MinWidth = 150 };
                var sp = new StackPanel(); sp.Children.Add(new Image { Source = src, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left });
                sp.Children.Add(new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
                sp.Children.Add(T(sub, "Muted", 11.5)); b.Child = sp; return b;
            };
            alt.Children.Add(mock("Alt+Tab", "icona grande", icon("game_icon_big", 48), 48));
            alt.Children.Add(mock("Barra delle applicazioni", "pulsante del gioco", icon("game_icon_taskbar", 32), 32));
            alt.Children.Add(mock("Barra del titolo", "icona piccola", icon("game_icon_small", 16), 16));
            var sp2 = new StackPanel(); sp2.Children.Add(bar); sp2.Children.Add(body); sp2.Children.Add(alt);
            return sp2;
        }
        FrameworkElement ImageRow(ImageSlot slot, bool needsFix)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var path = Custom.ImagePath(slot.Key);
            UIElement prev;
            if (slot.Kind == "icon")
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                try
                {
                    var bytes = path != null ? File.ReadAllBytes(path) : Custom.DefaultIcon();
                    var dec = new IconBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    foreach (var px in new[] { 16, 24, 32, 48 })
                    {
                        var f = dec.Frames.OrderBy(x => Math.Abs(x.PixelWidth - px)).First();
                        var im = new Image { Source = f, Width = px, Height = px, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Bottom, SnapsToDevicePixels = true };
                        RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); sp.Children.Add(im);
                    }
                }
                catch (Exception e) { sp.Children.Add(T("Anteprima non disponibile: " + e.Message, "Muted")); }
                prev = sp;
            }
            else
            {
                double w = slot.Kind == "logo" ? 90 : 178, h = slot.Kind == "logo" ? 90 : 100;
                var img = Custom.Load(path, 400);
                var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
                if (img != null) b.Background = new ImageBrush(img) { Stretch = slot.Kind == "logo" ? Stretch.Uniform : Stretch.UniformToFill };
                else { b.Background = (Brush)W.FindResource("SunsetBrush"); b.Child = new TextBlock { Text = "Predefinita", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
                prev = b;
            }
            g.Children.Add(prev);
            var mid = new StackPanel { Margin = new Thickness(10, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
            var l = T(slot.Label, "Body"); l.FontWeight = FontWeights.SemiBold; mid.Children.Add(l);
            mid.Children.Add(T(slot.Help, "Muted"));
            var srcName = Custom.SourceName(slot.Key);
            mid.Children.Add(T(path == null ? "Predefinita" : "Personalizzata" + (srcName != null ? ": " + srcName : ""), "Muted"));
            if (needsFix) { var n = T("Per la finestra del gioco serve il motore con i fix applicati (Fix e miglioramenti).", "Muted"); n.Foreground = Warn; mid.Children.Add(n); }
            Grid.SetColumn(mid, 1); g.Children.Add(mid);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var pick = Btn("Scegli…", () =>
            {
                using (var d = new WinForms.OpenFileDialog { Title = slot.Label, Filter = "Immagini (*.png;*.jpg;*.jpeg;*.webp;*.ico;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.ico;*.bmp" })
                {
                    if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                    Custom.Import(slot.Key, d.FileName);
                    AfterImage(slot.Key);
                }
            }, true, "");
            var def = Btn("Predefinita", () => { Custom.ResetImage(slot.Key); AfterImage(slot.Key); }, false);
            def.IsEnabled = path != null; def.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(pick); btns.Children.Add(def);
            Grid.SetColumn(btns, 2); g.Children.Add(btns);
            return g;
        }
        // The game's icons are written into the engine's executable at once (or when the game closes, if it is open).
        void SyncEngineIcon()
        {
            Bg(() => EngineIcon.SyncNow(), r =>
            {
                if (r == "pending") Toast("Icone del gioco: saranno applicate alla chiusura del gioco");
                else if (r == "applied") Toast("Icone applicate al gioco: finestra, barra delle applicazioni e Alt+Tab");
                else if (r == "restored") Toast("Il gioco torna all'icona predefinita");
                if (current == "custom") Show("custom");
            }, ex => Error("Icone del gioco non applicate", ex.Message));
        }
        void AfterImage(string key)
        {
            if (key.StartsWith("game_icon") || (key == "logo" && Custom.OneIconChosen)) SyncEngineIcon();
            if (key == "launcher_icon_exe" || (key == "logo" && Custom.OneIconChosen))
            {
                try { Custom.ApplyExeIcon(); }
                catch (Exception e) { Error("Icona dell'eseguibile non cambiata", e.Message); }
            }
            if (key.StartsWith("game_") || key == "cover" || key == "launcher_icon_exe") { Toast(key.StartsWith("game_") ? "Salvata: vale dal prossimo avvio del gioco" : "Immagine aggiornata"); Show("custom"); }
            else Reload();
        }

        // ---------- INFORMAZIONI ----------
        UIElement AboutPage()
        {
            Func<string, string, Button> doc = (label, file) => Btn(label, () => { var f = System.IO.Path.Combine(P.Root, file); if (File.Exists(f) || Directory.Exists(f)) Open(f); else Toast(file + " non trovato"); }, false, "");
            var id = Card(Custom.LauncherName + " " + AppInfo.LauncherVersion, null,
                T("Progetto indipendente e non ufficiale: un launcher per il motore GIMZZY (larp). Non è un prodotto di Rockstar Games, Take-Two Interactive, Microsoft, NVIDIA o AMD e non è approvato né sostenuto da loro.", "Body"),
                T("Nomi, titoli e immagini scelti in Personalizzazione sono solo tuoi e restano su questo PC.", "Muted"));
            var content = Card("Contenuti del gioco", null,
                T("Il pacchetto non contiene file del gioco: usa solo una copia di tua proprietà. Il launcher non scarica né modifica i file del gioco e non aggira DRM, licenze, controlli di autorizzazione o altre protezioni.", "Body"),
                T("Le immagini importate (logo, icone, copertina, sfondi) devono essere tue o usate nel rispetto dei relativi diritti d'uso.", "Muted"));
            var engine = Card("Motore e attribuzione", null,
                T("Motore: larp, build modificata da GIMZZY (GPL-3.0-or-later), con codice portato da Darner (GPL-3.0). Il sorgente completo è nella cartella source del pacchetto.", "Body"),
                T("Per licenza (GPL sezione 7(b)) le copie e le versioni modificate conservano l'attribuzione «GIMZZY»: il titolo predefinito della finestra, la riga «GIMZZY build» del menu F10 e del log, COPYRIGHT-GIMZZY.txt. Un titolo personalizzato scelto qui vale solo per il tuo uso su questo PC; il pacchetto distribuito mantiene il titolo con l'attribuzione.", "Muted"),
                Buttons(doc("COPYRIGHT-GIMZZY", "COPYRIGHT-GIMZZY.txt"), doc("Crediti", "CREDITS.txt"), doc("Sorgente", "source")));
            var lic = Card("Licenze", null,
                T(Custom.LauncherName + " è distribuito sotto GPL-3.0-or-later, come il motore che avvia.", "Body"),
                T("Componenti di terze parti con licenza propria: NVIDIA DLSS, Streamline e Reflex; AMD FidelityFX; Microsoft DirectX 12 Agility SDK e Visual C++ Runtime; SDL3 (zlib).", "Muted"),
                Buttons(doc("Licenza GPL", "LICENSE.txt"), doc("Componenti di terze parti", "THIRD-PARTY-NOTICES.txt"), doc("Leggimi", "LEGGIMI.txt"), doc("Novità", "CHANGES.txt")));
            return PageOf("Informazioni", "Identità del progetto, licenze e avvisi legali.", id, content, engine, lic);
        }
    }
}
