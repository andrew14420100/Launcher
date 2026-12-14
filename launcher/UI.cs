// GIMZZY Launcher (unofficial) - the window and its pages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        public Window W;
        public Config Cfg = new Config();
        public Hw Hw;
        public GameInfo Game;
        public Runner Run = new Runner();
        readonly Grid pageHost; readonly StackPanel nav; readonly TextBlock statusText, statusRight, topTitle, toastText;
        readonly Ellipse statusDot; readonly Border toast; readonly Grid rootGrid;
        readonly Dictionary<string, RadioButton> navButtons = new Dictionary<string, RadioButton>();
        string current;
        DispatcherTimer liveTimer;
        bool wasAsleep;
        // views that start or stop something endless with the window's state (minimised or not)
        internal readonly WeakViews WindowStateViews = new WeakViews();
        long pipelinesAtStart = -1;
        public Release PendingUpdate; public string PendingUpdateUrl;

        static readonly (string key, string glyph, string label, string group)[] Pages =
        {
            ("home", "\ue80f", "Home", "GIOCO"), ("graphics", "\ue7f4", "Grafica", "GIOCO"), ("input", "\ue7fc", "Controlli", "GIOCO"), ("play", "\ue768", "Avvio e audio", "GIOCO"),
            ("updates", "\ue895", "Aggiornamenti", "GESTIONE"), ("ports", "\ue7b8", "Gestione port", "GESTIONE"), ("download", "\ue896", "Download", "GESTIONE"), ("files", "\ue8b7", "Motore e file", "GESTIONE"), ("fixes", "\ue90f", "Fix e miglioramenti", "GESTIONE"),
            ("cache", "\ue81e", "Shader e cache", "GESTIONE"), ("saves", "\ue74e", "Salvataggi", "GESTIONE"),
            ("perf", "\ue9d9", "Prestazioni e hardware", "SISTEMA"), ("diag", "\ue9d9", "Diagnostica e riparazione", "SISTEMA"), ("general", "\ue713", "Impostazioni del launcher", "SISTEMA"),
            ("custom", "\ue771", "Personalizzazione", null), ("about", "\ue946", "Informazioni", null),
        };

        // how long each part of the start took, written to the log with the first frame
        readonly Stopwatch startClock = Stopwatch.StartNew(); readonly List<string> startParts = new List<string>();
        void StartPart(string what) { startParts.Add(what + " " + startClock.ElapsedMilliseconds); startClock.Restart(); }
        // "window 669" -> "parte_window_ms=669", one per line, for the benchmark's per-part medians
        internal string StartPartsForMeasure()
        {
            return string.Concat(startParts.Select(sp => { int i = sp.LastIndexOf(' '); return "parte_" + sp.Substring(0, i).Replace(' ', '_') + "_ms=" + sp.Substring(i + 1) + "\n"; }));
        }

        public Shell(Runner run = null, bool splash = true)
        {
            if (run != null) Run = run;
            TrackTyping();
            startParts.Add("before the window " + (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds.ToString("0"));
            string xaml;
            using (var s = typeof(Shell).Assembly.GetManifestResourceStream("MainWindow.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            try { xaml = Custom.ApplyColors(xaml); } catch (Exception e) { Log.W("colors: " + e.Message); }
            W = (Window)XamlReader.Parse(xaml);
            StartPart("window");
            // first of the window's handlers: nothing else at start may hold back the confirmation of an update
            W.Loaded += (s, e) => { if (splash) ConfirmLauncherUpdate(); };
            pageHost = (Grid)W.FindName("PageHost"); nav = (StackPanel)W.FindName("Nav");
            statusText = (TextBlock)W.FindName("StatusText"); statusRight = (TextBlock)W.FindName("StatusRight");
            statusDot = (Ellipse)W.FindName("StatusDot"); topTitle = (TextBlock)W.FindName("TopTitle");
            toast = (Border)W.FindName("Toast"); toastText = (TextBlock)W.FindName("ToastText"); rootGrid = (Grid)W.FindName("RootGrid");
            try { W.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(typeof(Shell).Assembly.GetManifestResourceStream("app.ico")); } catch { }

            ((Button)W.FindName("BtnMin")).Click += (s, e) => W.WindowState = WindowState.Minimized;
            ((Button)W.FindName("BtnMax")).Click += (s, e) => W.WindowState = W.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            ((Button)W.FindName("BtnClose")).Click += (s, e) => W.Close();
            W.StateChanged += (s, e) =>
            {
                var maxGlyph = (System.Windows.Shapes.Path)W.FindName("MaxGlyph"); var maxBtn = (Button)W.FindName("BtnMax");
                bool max = W.WindowState == WindowState.Maximized;
                // maximised: two overlapping squares (restore), otherwise one
                maxGlyph.Data = Geometry.Parse(max ? "M4,1.5 H8.5 A2,2 0 0 1 10.5,3.5 V8 M1.5,5 A1.5,1.5 0 0 1 3,3.5 H7.5 A1.5,1.5 0 0 1 9,5 V9 A1.5,1.5 0 0 1 7.5,10.5 H3 A1.5,1.5 0 0 1 1.5,9 Z"
                    : "M1.5,3.5 A2,2 0 0 1 3.5,1.5 H8.5 A2,2 0 0 1 10.5,3.5 V8.5 A2,2 0 0 1 8.5,10.5 H3.5 A2,2 0 0 1 1.5,8.5 Z");
                maxBtn.ToolTip = max ? "Ripristina" : "Ingrandisci";
                rootGrid.Margin = W.WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                // minimised: endless animations and live readings rest; back on screen they start again from the current state
                bool asleep = W.WindowState == WindowState.Minimized;
                if (asleep != wasAsleep)
                {
                    wasAsleep = asleep;
                    Log.W(asleep ? "window minimised: animations and live readings paused" : "window restored: animations and live readings resumed");
                    UpdatePill();
                    WindowStateViews.Run();
                }
            };
            var inst = Updater.Installed();
            statusRight.Text = "Motore " + inst.version + " · launcher " + AppInfo.LauncherVersion;
            W.SourceInitialized += (s, e) => { try { Custom.ApplyWindowIcons(W); } catch (Exception ex) { Log.W("window icons: " + ex.Message); } };

            sideCol = (ColumnDefinition)W.FindName("SideCol");
            Motion.Mode = Trial("still") ? "none" : Cfg["motion", Cfg.Flag("animations", true) ? "full" : "none"];
            BuildWorld(); StartPart("world");
            BuildChrome(); ApplyBranding(); BuildRail(); SetupGlass(); SetupNotes(); WatchRenderTier(); StartPart("chrome");
            if (Custom.LastDrop.applied != null && Custom.LastDrop.applied.Count > 0) Note("ok", "Immagini aggiornate dalla cartella Immagini", string.Join(", ", Custom.LastDrop.applied), "custom");
            if (Custom.LastDrop.problems != null) foreach (var pr in Custom.LastDrop.problems) Note("warn", "Un file della cartella Immagini non è stato usato", pr, "custom");
            W.Loaded += (s, e) => { DrawRibbons(); if (splash) Splash(); };
            SetupSearch(); SetupKeys(); SetupPad();
            // pages drawn for the space there is (the Home lays itself out again without being rebuilt)
            var resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; Size laid = Size.Empty;
            resize.Tick += (s, e) => { resize.Stop(); if (current == "play" && dialog == null) { var sz = new Size(pageHost.ActualWidth, pageHost.ActualHeight); if (laid.IsEmpty || Math.Abs(sz.Width - laid.Width) > 40 || Math.Abs(sz.Height - laid.Height) > 60) { laid = sz; Rebuild(); } } };
            pageHost.SizeChanged += (s, e) => { resize.Stop(); resize.Start(); };
            W.Closing += (s, e) =>
            {
                if (Run.Running && !reloading)
                {
                    e.Cancel = true;
                    Ask("Il gioco è in esecuzione", "Chiudendo il launcher il gioco continua a funzionare; il log di questa sessione si ferma. Riaprendo il launcher potrai di nuovo seguirne lo stato e arrestarlo in modo sicuro.",
                        ("Chiudi il launcher", true, () => { TeardownRunUi(); Run = new Runner(); W.Close(); }), ("Annulla", false, null));
                }
                else if ((pkgBusy || fixBusy) && !reloading && !closeAnyway)
                {
                    // closing now would cut the install half-way: the next start would undo it, but better not to get there
                    e.Cancel = true;
                    Ask("Installazione in corso", "Se chiudi ora l'operazione si interrompe a metà: al prossimo avvio il launcher rimetterà la versione di prima. Attendendo qualche istante finisce normalmente.",
                        ("Attendi", true, null), ("Chiudi comunque", false, () => { closeAnyway = true; W.Close(); }));
                }
                else if (!reloading) TeardownRunUi();
            };
            Run.Exited += OnEngineExit;
            if (run == null) try { Run.AttachExisting(); } catch (Exception ex) { Log.W("attach: " + ex.Message); }
            SetupRunUi();
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe); StartPart("game");
            try { if (!Run.Running) EnsureEngineSettings(); if (P.Port != null) VerifySoon(P.Port); } catch (Exception ex) { Log.W("ports at start: " + ex.Message); }
            StartPart("ports");
            Show("home"); StartPart("home");
            // the first layout pass, apart from drawing: tells the measure which of the two the first frame waits on
            EventHandler laidOut = null; laidOut = (s, e) => { W.LayoutUpdated -= laidOut; if (splash) StartPart("layout"); }; W.LayoutUpdated += laidOut;
            EnableDrop();
            if (!Run.Running) SetStatus(Game.Ok ? "Pronto per giocare" : "Indica la cartella del gioco", Game.Ok ? "ok" : "warn");
            Task.Run(() => Hw.Read()).ContinueWith(t => { Hw = t.Result; if (current == "diag" || current == "graphics" || current == "input" || current == "perf") Show(current); }, TaskScheduler.FromCurrentSynchronizationContext());
            W.ContentRendered += (s, e) => { if (!splash) return; StartPart("render and first frame"); Log.W("ui ready in " + (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds.ToString("0") + " ms (ms per part: " + string.Join(", ", startParts) + "; effects " + Material + ", " + AutoWhy() + (UiTest && fxTrial.Length > 0 ? "; trial " + string.Join(",", fxTrial) : "") + ")"); RecoverInterruptedInstalls(); LauncherUpdatesStartup(); PortUpdatesStartup(); AutoUpdateCheck(); FixStartup(); if (UiTest) { WatchAnimations(); Log.W("uitest ui thread " + GetCurrentThreadId()); }
                // a power plan left switched by a session the launcher did not see end goes back now
                if (!string.IsNullOrEmpty(Cfg["boost_power_restore", ""])) Bg(() => Runner.EngineAlreadyRunning(), running => { if (!running && !Run.Running) { var r = Booster.End(Cfg); if (r != null) Log.W("game booster at start: " + r); } });
            };
        }

        // ---------- navigation ----------
        bool closeAnyway;
        // Building a page is the expensive part of changing section (every card, every glass surface, the
        // masonry measure), and it used to run inside the click: the rail, the title and the button itself
        // could not even repaint until the new page existed, so a click felt ignored and then the section
        // jumped. Now the chrome answers at once and the build is queued behind input and rendering
        // (DispatcherPriority.Background): the page on screen stays until the new one is ready, and clicking
        // through several sections builds only the last one asked for. A page built moments ago is kept and
        // shown again as it was (see the cache below), which makes going back and forth immediate.
        int navGen; string pendingKey;               // the section being built in the background, if any
        string shownKey; UIElement shownPage;        // what is actually in the host (current moves first)
        DateTime shownAt; string shownStamp; bool shownOk;
        // Pages kept for a quick return: at most a handful, only for half a minute from when they were
        // built, and only while nothing they show can have changed. The stamp covers the state a page
        // reads at build time (active port, game state, an install/fix/check running, a pending update);
        // anything that announces a change by refreshing the page on screen (Show(current), Refresh,
        // Rebuild) empties the cache, because the change may concern another section too. The live pages
        // are never kept: Prestazioni and Download start and stop (and dispose) their readings with
        // Loaded/Unloaded, and Shader e cache owns the liveTimer that Show stops. Personalizzazione is
        // not kept either: it is opened rarely and its previews are among the heaviest pages to hold.
        // Only three pages are kept, and a kept page is parked without its BitmapCaches (the blurred
        // shadow surfaces of every glass pane): those native surfaces are the bulk of what a held page
        // costs in private memory, and WPF recreates them when the page is shown again. A page that is
        // dropped for good (evicted, expired, replaced, or never cached) has its caches and effects
        // released at once instead of waiting for the collector and the native allocator, which on a
        // long session otherwise keep the private memory climbing round after round (the soak).
        static readonly HashSet<string> NeverCached = new HashSet<string> { "perf", "download", "cache", "search", "custom" };
        readonly Dictionary<string, (UIElement page, DateTime builtAt, string stamp, double w, double h, List<(UIElement el, CacheMode mode)> caches)> pageCache =
            new Dictionary<string, (UIElement, DateTime, string, double, double, List<(UIElement, CacheMode)>)>();
        readonly List<string> cacheOrder = new List<string>();   // oldest first
        string StateStamp()
        {
            try { return string.Join("|", P.Port?.Id, Run.State, pkgBusy, luBusy, fixBusy, portUpdBusy, PendingUpdate != null, Game != null && Game.Ok); }
            catch { return "?"; }
        }
        bool TryCached(string key, out (UIElement page, DateTime builtAt, string stamp, double w, double h, List<(UIElement el, CacheMode mode)> caches) hit)
        {
            hit = default;
            if (NeverCached.Contains(key) || !pageCache.TryGetValue(key, out hit)) return false;
            pageCache.Remove(key); cacheOrder.Remove(key);
            // half a minute from the build (not from the last showing, so two sections cannot keep each
            // other fresh for ever), same state, and a window size the page was laid out for
            bool fresh = DateTime.Now - hit.builtAt < TimeSpan.FromSeconds(30) && hit.stamp == StateStamp()
                && Math.Abs(pageHost.ActualWidth - hit.w) <= 40 && Math.Abs(pageHost.ActualHeight - hit.h) <= 60;
            if (!fresh) { ReleasePage(hit.page); return false; }
            foreach (var (el, mode) in hit.caches) el.CacheMode = mode;   // its shadow surfaces, back for the showing
            return true;
        }
        // a page being kept: its BitmapCaches come off (and are remembered), so what stays in memory is
        // the element tree, not a blurred surface per glass pane
        static List<(UIElement el, CacheMode mode)> ParkPage(UIElement page)
        {
            var parked = new List<(UIElement, CacheMode)>();
            foreach (var el in Descendants(page).OfType<UIElement>())
                if (el.CacheMode != null) { parked.Add((el, el.CacheMode)); el.CacheMode = null; }
            return parked;
        }
        // a page dropped for good: caches and effects off now, so their native surfaces go back at once
        // instead of whenever the collector and the allocator get round to it
        static void ReleasePage(UIElement page)
        {
            if (page == null) return;
            foreach (var el in Descendants(page).OfType<UIElement>()) { el.CacheMode = null; el.Effect = null; }
        }
        void ClearPageCache()
        {
            foreach (var kept in pageCache.Values) ReleasePage(kept.page);
            pageCache.Clear(); cacheOrder.Clear();
        }
        bool CacheShown()
        {
            if (shownKey == null || !shownOk || NeverCached.Contains(shownKey)) return false;
            if (pageHost.Children.Count == 0 || !ReferenceEquals(pageHost.Children[0], shownPage)) return false;   // search results took its place
            if (DateTime.Now - shownAt >= TimeSpan.FromSeconds(30) || shownStamp != StateStamp()) return false;
            if (pageCache.TryGetValue(shownKey, out var replaced)) ReleasePage(replaced.page);
            pageCache[shownKey] = (shownPage, shownAt, shownStamp, pageHost.ActualWidth, pageHost.ActualHeight, ParkPage(shownPage));
            cacheOrder.Remove(shownKey); cacheOrder.Add(shownKey);
            while (cacheOrder.Count > 3)
            {
                if (pageCache.TryGetValue(cacheOrder[0], out var evicted)) ReleasePage(evicted.page);
                pageCache.Remove(cacheOrder[0]); cacheOrder.RemoveAt(0);
            }
            return true;
        }
        void SwapPage(string key, UIElement page, DateTime builtAt, string stamp, bool ok, bool entrance, bool world, bool cacheOld)
        {
            // only a plain change of section keeps the page being left: a refresh or a rebuild means
            // something changed, and the page on screen is exactly the one that may be out of date.
            // A page that is not kept is released as it leaves, caches and effects included.
            var leaving = shownPage;
            bool kept = cacheOld && key != shownKey && CacheShown();
            pageHost.Children.Clear(); pageHost.Children.Add(page);
            if (!kept && leaving != null && !ReferenceEquals(leaving, page)) ReleasePage(leaving);
            shownKey = key; shownPage = page; shownAt = builtAt; shownStamp = stamp; shownOk = ok;
            if (world) ApplyWorld(key, true);
            // a kept page may still carry the tail of its last entrance: start from rest either way
            page.BeginAnimation(UIElement.OpacityProperty, null); page.Opacity = 1;
            if (page.RenderTransform is TranslateTransform old) { old.BeginAnimation(TranslateTransform.YProperty, null); old.Y = 0; }
            // The entrance animates the whole glass page (opacity and a slide): on a liquid-glass window
            // with a real graphics card that is the design, and it stays. In Risparmio, with light or
            // opaque glass, or when Windows draws in software, every frame of it repaints every blurred
            // surface, so the page simply appears; reduced motion keeps a short fade, as everywhere else.
            bool cheap = Eco || Material != "liquido" || (RenderCapability.Tier >> 16) < 2;
            if (!entrance || cheap || Motion.Still || !Cfg.Flag("animations", true)) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (!Motion.Full) { page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Motion.Ms(140)) { EasingFunction = ease }); return; }
            page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            var tt = new TranslateTransform(); page.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
        }
        void BuildAndSwap(string key, bool entrance, bool world, bool keepOldOnError, bool cacheOld)
        {
            liveTimer?.Stop();   // before the build: the new page may start its own
            UIElement page; bool ok = true;
            try { page = Build(key); }
            catch (Exception e)
            {
                Log.W("page " + key + ": " + e);
                if (keepOldOnError) return;
                ok = false; page = PageOf("Errore", "La sezione non è stata caricata.", Card(T(e.Message, "Body")));
            }
            SwapPage(key, page, DateTime.Now, StateStamp(), ok, entrance, world, cacheOld);
        }
        public void Show(string key)
        {
            if (key == "search") { RunSearch(); return; }
            // the page already on screen, shown again because something changed (a check finished, a port was verified):
            // redrawn in place, where the user had scrolled to and with what they were typing, without the entrance
            if (key == current && pageHost.Children.Count > 0)
            {
                if (pendingKey == key)
                {
                    // the change arrived before the section itself: build it fresh, now, and keep nothing
                    navGen++; pendingKey = null; ClearPageCache();
                    BuildAndSwap(key, false, true, false, false); return;
                }
                Refresh(); return;
            }
            ((Border)W.FindName("NotesPanel")).Visibility = Visibility.Collapsed;
            Remember(current, key);
            current = key;
            var rb = navButtons[RailKey(key)]; if (rb.IsChecked != true) rb.IsChecked = true;
            var label = Pages.First(p => p.key == key).label;
            var grp = Pages.First(p => p.key == RailKey(key)).group;
            SetTopTitle(key == "home" ? null : label, grp == null ? null : grp.Substring(0, 1) + grp.Substring(1).ToLowerInvariant());
            RailFootFor(key); FitChrome();
            if (TryCached(key, out var hit))
            {
                navGen++; pendingKey = null; liveTimer?.Stop();
                Log.W("page " + key + " from cache (" + (DateTime.Now - hit.builtAt).TotalSeconds.ToString("0") + " s old)");
                SwapPage(key, hit.page, hit.builtAt, hit.stamp, true, true, true, true);
                if (UiTest) Log.W("uitest build " + key);   // the collaudo waits for this line on every navigation
                return;
            }
            int gen = ++navGen;
            if (pageHost.Children.Count == 0) { BuildAndSwap(key, true, true, false, true); return; }   // the first page: nothing to keep on screen meanwhile
            pendingKey = key;
            W.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (gen != navGen || current != key) return;   // a newer section was asked for (or search took over)
                pendingKey = null;
                BuildAndSwap(key, true, true, false, true);
            }));
        }
        // the fields the user has typed in (keys or paste), so a refresh keeps only their text, never a value set by the page
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, object> Typed = new System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, object>();
        static bool typingTracked;
        static void TrackTyping()
        {
            if (typingTracked) return; typingTracked = true;
            EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewTextInputEvent, new System.Windows.Input.TextCompositionEventHandler((s, e) => Mark(s)));
            EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler((s, e) => { if (e.Key == System.Windows.Input.Key.Back || e.Key == System.Windows.Input.Key.Delete) Mark(s); }));
            EventManager.RegisterClassHandler(typeof(TextBox), System.Windows.Input.CommandManager.PreviewExecutedEvent, new System.Windows.Input.ExecutedRoutedEventHandler((s, e) => { if (e.Command == System.Windows.Input.ApplicationCommands.Paste || e.Command == System.Windows.Input.ApplicationCommands.Cut) Mark(s); }));
        }
        static void Mark(object s) { if (s is TextBox t && !Typed.TryGetValue(t, out _)) Typed.Add(t, null); }
        void Refresh()
        {
            // something changed: no kept page can be trusted to show it, whichever section it concerns
            ClearPageCache();
            if (pendingKey != null || shownKey != current) { navGen++; pendingKey = null; BuildAndSwap(current, false, true, false, false); return; }
            var old = pageHost.Children[0];
            var scroll = Descendants(old).OfType<ScrollViewer>().Select(v => (v.VerticalOffset, v.HorizontalOffset)).ToList();
            var boxes = Descendants(old).OfType<TextBox>().ToList();
            var texts = boxes.Select(b => b.Text).ToList();
            int focused = boxes.FindIndex(b => b.IsKeyboardFocusWithin);
            Rebuild();
            if (pageHost.Children.Count == 0 || ReferenceEquals(pageHost.Children[0], old)) return;
            var page = pageHost.Children[0];
            var now = Descendants(page).OfType<TextBox>().ToList();
            // the same page built again has the same fields in the same order: what was typed and not yet used stays, in the
            // field being typed in and in one the user left to click elsewhere (a field the action itself emptied is empty in both)
            if (now.Count == texts.Count)
                for (int i = 0; i < now.Count; i++)
                    if (!now[i].IsReadOnly && string.IsNullOrEmpty(now[i].Text) && !string.IsNullOrEmpty(texts[i]) && (i == focused || Typed.TryGetValue(boxes[i], out _))) { now[i].Text = texts[i]; Mark(now[i]); }
            W.Dispatcher.BeginInvoke(new Action(() =>
            {
                var views = Descendants(page).OfType<ScrollViewer>().ToList();
                if (views.Count == scroll.Count)
                    for (int i = 0; i < views.Count; i++) { views[i].ScrollToVerticalOffset(scroll[i].VerticalOffset); views[i].ScrollToHorizontalOffset(scroll[i].HorizontalOffset); }
                if (focused >= 0 && focused < now.Count && now.Count == texts.Count) { now[focused].Focus(); now[focused].CaretIndex = now[focused].Text.Length; }
            }), DispatcherPriority.Loaded);
        }

        // The same page drawn again in place (after a resize or a change), without the entrance animation.
        void Rebuild()
        {
            if (current == null || current == "search") return;
            navGen++; pendingKey = null; ClearPageCache();
            BuildAndSwap(current, false, false, true, false);
        }
        // --uitest: the elements with an animation running, written when the set changes, so the CPU the tests measure at
        // rest can be put down to what keeps the window redrawing
        // --uitest only: the animation clocks that are running (not those holding their last value), sampled twice a second,
        // written every 5 s when the set changes. WPF keeps them in its time manager, which it does not expose: read by
        // reflection, and if a later .NET moves it the diagnosis says so and stops.
        void WatchAnimations()
        {
            var counts = new Dictionary<string, int>(); int samples = 0; string last = null;
            // what the interface thread runs, by method: the drawing of a frame is one of them (MediaContext.RenderMessageHandler)
            var ops = new Dictionary<string, int>(); var opsSince = DateTime.UtcNow;
            var method = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Dispatcher.CurrentDispatcher.Hooks.OperationCompleted += (s, e) =>
            {
                var d = method?.GetValue(e.Operation) as Delegate;
                var k = (d == null ? "?" : d.Method.DeclaringType?.Name + "." + d.Method.Name) + "@" + e.Operation.Priority;
                ops[k] = (ops.TryGetValue(k, out var n) ? n : 0) + 1;
            };
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            t.Tick += (s, e) =>
            {
                List<string> now;
                try { now = ActiveClocks().ToList(); }
                catch (Exception ex) { t.Stop(); Log.W("uitest clocks: not readable (" + ex.GetType().Name + ")"); return; }
                samples++;
                foreach (var d in now.Distinct()) counts[d] = (counts.TryGetValue(d, out var n) ? n : 0) + 1;
                if (samples < 10) return;
                double secs = Math.Max(.5, (DateTime.UtcNow - opsSince).TotalSeconds); opsSince = DateTime.UtcNow;
                double frames = ops.Where(kv => kv.Key.StartsWith("MediaContext.RenderMessageHandler") || kv.Key.StartsWith("MediaContext.AnimatedRenderMessageHandler")).Sum(kv => kv.Value) / secs;
                Log.W("uitest dispatcher " + current + ": " + (ops.Values.Sum() / secs).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/s, fotogrammi " + frames.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/s · " +
                    string.Join(", ", ops.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key + " " + (kv.Value / secs).ToString("0.0") + "/s")));
                ops.Clear();
                var line = counts.Count == 0 ? "nessuno" : string.Join(", ", counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " (" + kv.Value + "/" + samples + ")"));
                counts.Clear(); samples = 0;
                line = current + ": " + line;
                if (line == last) return;
                last = line;
                Log.W("uitest clocks " + line);
            };
            t.Start();
        }
        static IEnumerable<string> ActiveClocks()
        {
            var mcType = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext", true);
            var from = mcType.GetMethod("From", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(Dispatcher) }, null);
            var mc = from.Invoke(null, new object[] { Dispatcher.CurrentDispatcher });
            var tm = mcType.GetProperty("TimeManager", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(mc);
            var root = tm.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Select(f => f.GetValue(tm)).OfType<ClockGroup>().First();
            var rootChildren = typeof(ClockGroup).GetField("_rootChildren", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? typeof(Clock).GetField("_rootChildren", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? throw new MissingFieldException("ClockGroup._rootChildren");
            var stack = new Stack<Clock>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                if (c is ClockGroup g)
                {
                    if (g.Children != null) foreach (var ch in g.Children) stack.Push(ch);
                    // the time manager's own clock keeps the clocks begun from code (BeginAnimation) apart, held weakly
                    if (c == root && rootChildren.GetValue(c) is System.Collections.IEnumerable weak)
                        foreach (var w in weak) if (w is WeakReference r && r.Target is Clock rc) stack.Push(rc);
                    if (c != root && c.CurrentState == ClockState.Active && !(c.Timeline is ParallelTimeline)) yield return Describe(c.Timeline);
                    continue;
                }
                if (c.CurrentState == ClockState.Active) yield return Describe(c.Timeline);
            }
        }
        static string Describe(Timeline tl)
        {
            string range = tl is DoubleAnimation da ? " " + (da.From?.ToString("0.##") ?? "") + "→" + (da.To?.ToString("0.##") ?? "") : tl is ColorAnimation ca ? " →" + ca.To : "";
            return tl.GetType().Name + range + " " + (tl.Duration.HasTimeSpan ? tl.Duration.TimeSpan.TotalMilliseconds.ToString("0") + " ms" : tl.Duration.ToString()) + (tl.RepeatBehavior == RepeatBehavior.Forever ? " sempre" : "") + (Timeline.GetDesiredFrameRate(tl) is int fps ? " @" + fps : "") + (string.IsNullOrEmpty(tl.Name) ? "" : " [" + tl.Name + "]");
        }

        // --uitest: every page built is written to the log, so the tests can tell a refresh from a needless rebuild
        public static bool UiTest;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
        // --uitest with GIMZZY_UITEST_FX: effects left out (or caches added) one at a time, so the interface test can measure
        // what each one costs; without --uitest the variable is ignored
        static readonly string[] fxTrial = (Environment.GetEnvironmentVariable("GIMZZY_UITEST_FX") ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        internal static bool Trial(string what) => UiTest && Array.IndexOf(fxTrial, what) >= 0;
        UIElement Build(string key)
        {
            var clock = Stopwatch.StartNew();
            UIElement page;
            switch (key)
            {
                case "home": page = HomePage(); break;
                case "play": page = PlayPage(); break;
                case "graphics": page = GraphicsPage(); break;
                case "input": page = InputPage(); break;
                case "files": page = FilesPage(); break;
                case "cache": page = CachePage(); break;
                case "updates": page = UpdatesPage(); break;
                case "diag": page = DiagPage(); break;
                case "perf": page = PerfPage(); break;
                case "download": page = DownloadPage(); break;
                case "ports": page = PortsPage(); break;
                case "saves": page = SavesPage(); break;
                case "fixes": page = FixPage(); break;
                case "custom": page = CustomPage(); break;
                case "about": page = AboutPage(); break;
                default: page = GeneralPage(); break;
            }
            // after the build, not before: the collaudo waits for this line to know the page is there
            if (UiTest && !indexing) Log.W("uitest build " + key);
            // how long a section takes to build, so a slow change of section can be read in the log
            if (!indexing && clock.ElapsedMilliseconds >= 40) Log.W("page " + key + " built in " + clock.ElapsedMilliseconds + " ms");
            return page;
        }

        // ---------- building blocks ----------
        public TextBlock T(string text, string style, double size = 0)
        {
            var t = new TextBlock { Text = text, Style = (Style)W.FindResource(style) };
            if (size > 0) t.FontSize = size;
            return t;
        }
        Border Card(params UIElement[] items)
        {
            var sp = new StackPanel(); foreach (var i in items) if (i != null) sp.Children.Add(i);
            var b = new Border { Style = (Style)W.FindResource("Card"), Child = sp };
            Glass(b);
            return b;
        }
        // A section (.slab): padding 6 22 12, its head (.sh) an icon tile beside the title and description, then its rows.
        Border Card(string title, string sub, params UIElement[] items)
        {
            var list = new List<UIElement> { SectionHead(title, sub) };
            list.AddRange(items);
            var c = Card(list.ToArray()); c.Tag = new CardInfo { Title = title, Sub = sub };
            c.Padding = new Thickness(22, 6, 22, 12);
            return c;
        }
        // A page: its title, then its cards in one or more columns by the space there is ("wide" cards span them).
        UIElement PageOf(string title, string sub, params UIElement[] items) { return PageFrame(current, title, sub, items); }
        static T2 Wide<T2>(T2 e) where T2 : UIElement { Masonry.SetWide(e, true); return e; }
        // A setting: name and description on the left, its control on the right; in a narrow card the control goes below.
        FrameworkElement Row(string label, string help, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 7, 0, 11), Tag = new RowInfo { Label = label, Help = help } };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var left = new StackPanel { Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(label)) { var l = T(label, "Body"); l.FontWeight = FontWeights.SemiBold; left.Children.Add(l); }
            if (!string.IsNullOrEmpty(help)) { var h = T(help, "Muted"); h.Margin = new Thickness(0, 2, 0, 0); left.Children.Add(h); }
            g.Children.Add(left);
            if (!string.IsNullOrEmpty(label)) LabelButtons(control, label);
            if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1); g.Children.Add(control);
            bool stacked = false;
            g.SizeChanged += (s, e) =>
            {
                double need = control is FrameworkElement cf ? (double.IsNaN(cf.Width) ? cf.DesiredSize.Width : cf.Width) : 0;
                bool stack = e.NewSize.Width > 0 && e.NewSize.Width - need < 260;
                // under the label a control of fixed width (a path field, say) is never wider than the row
                if (control is FrameworkElement fm) fm.MaxWidth = stack ? e.NewSize.Width : double.PositiveInfinity;
                if (stack == stacked) return; stacked = stack;
                Grid.SetColumn(control, stack ? 0 : 1); Grid.SetRow(control, stack ? 1 : 0);
                if (control is FrameworkElement f2) { f2.HorizontalAlignment = HorizontalAlignment.Left; f2.Margin = stack ? new Thickness(0, 10, 0, 0) : new Thickness(0); }
                left.Margin = stack ? new Thickness(0) : new Thickness(0, 0, 24, 0);
            };
            return g;
        }
        // A button in a row says which row it acts on (screen readers read it after the name; the interface tests find
        // "Aggiorna" of one port among several by it).
        static void LabelButtons(object e, string label)
        {
            if (e is ButtonBase b) { if (string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetHelpText(b))) System.Windows.Automation.AutomationProperties.SetHelpText(b, label); }
            else if (e is Panel p) foreach (var c in p.Children) LabelButtons(c, label);
            else if (e is Decorator d) LabelButtons(d.Child, label);
        }
        Button Btn(string text, Action click, bool primary = false, string glyph = null)
        {
            object content = text;
            if (glyph != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                content = sp;
            }
            var b = new Button { Content = content, Style = (Style)W.FindResource(primary ? "PrimaryButton" : "BaseButton") };
            b.Click += (s, e) => { try { click?.Invoke(); } catch (Exception ex) { Error("Operazione non riuscita", ex.Message); Log.W("button " + text + ": " + ex); } };
            return b;
        }
        WrapPanel Buttons(params UIElement[] items)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var i in items) { if (i == null) continue; if (i is FrameworkElement f) f.Margin = new Thickness(0, 0, 10, 8); w.Children.Add(i); }
            return w;
        }
        ComboBox Combo(IEnumerable<(string val, string text)> items, string cur, Action<string> set, double width = 230)
        {
            var c = new ComboBox { Width = width };
            foreach (var i in items)
            {
                var ci = new ComboBoxItem { Content = i.text, Tag = i.val };
                c.Items.Add(ci);
                if (string.Equals(i.val, cur, StringComparison.OrdinalIgnoreCase)) c.SelectedItem = ci;
            }
            if (c.SelectedItem == null && c.Items.Count > 0)
            {
                if (!string.IsNullOrEmpty(cur)) { var ci = new ComboBoxItem { Content = cur + " (personalizzato)", Tag = cur }; c.Items.Add(ci); c.SelectedItem = ci; }
                else c.SelectedIndex = 0;
            }
            c.SelectionChanged += (s, e) =>
            {
                var v = (c.SelectedItem as ComboBoxItem)?.Tag as string; if (v == null) return;
                try { set(v); Toast("Salvato"); } catch (Exception ex) { Error("Impostazione non salvata", ex.Message); }
            };
            return c;
        }
        CheckBox Toggle(bool on, Action<bool> set)
        {
            var c = new CheckBox { IsChecked = on };
            c.Checked += (s, e) => { set(true); Toast("Salvato"); };
            c.Unchecked += (s, e) => { set(false); Toast("Salvato"); };
            return c;
        }
        UIElement Chip(string text, Brush color)
        {
            return new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1),
                BorderBrush = color, Background = new SolidColorBrush(Color.FromArgb(0x22, ((SolidColorBrush)color).Color.R, ((SolidColorBrush)color).Color.G, ((SolidColorBrush)color).Color.B)),
                Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = color } };
        }
        Brush Ok => (Brush)W.FindResource("OkBrush");
        Brush Warn => (Brush)W.FindResource("WarnBrush");
        Brush Err => (Brush)W.FindResource("ErrBrush");
        Brush Muted => (Brush)W.FindResource("MutedBrush");
        UIElement Check(bool ok, string label, string detail, bool warnOnly = false)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = ok ? "" : (warnOnly ? "" : ""), FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, Foreground = ok ? Ok : (warnOnly ? Warn : Err), Margin = new Thickness(0, 2, 0, 0) });
            var sp = new StackPanel(); var l = T(label, "Body"); l.FontWeight = FontWeights.SemiBold; sp.Children.Add(l);
            if (!string.IsNullOrEmpty(detail)) sp.Children.Add(T(detail, "Muted"));
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            return g;
        }
        void Bg<TR>(Func<TR> work, Action<TR> done, Action<Exception> fail = null, [System.Runtime.CompilerServices.CallerMemberName] string caller = null)
        {
            if (indexing) return; // pages drawn only to index the settings search load nothing
            // --uitest: each piece of background work with its length, so the CPU the tests measure can be put down to it
            if (UiTest) { var inner = work; work = () => { var c = Stopwatch.StartNew(); try { return inner(); } finally { if (c.ElapsedMilliseconds >= 200) Log.W("uitest bg " + caller + " " + c.ElapsedMilliseconds + " ms"); } }; }
            Task.Run(work).ContinueWith(t =>
            {
                if (t.IsFaulted) { var ex = t.Exception.GetBaseException(); Log.W("bg: " + ex); if (fail != null) fail(ex); else Error("Operazione non riuscita", ex.Message); }
                else done(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public void Toast(string text) { Toast(text, "ok"); }
        public void Toast(string text, string kind)
        {
            if (indexing) return;
            if (UiTest) Log.W("uitest toast " + text);
            toastText.Text = text;
            ((TextBlock)W.FindName("ToastIcon")).Text = kind == "err" ? "\ue783" : kind == "warn" ? "\ue7ba" : kind == "info" ? "\ue946" : "\ue73e";
            var sb = new Storyboard();
            var fade = new DoubleAnimationUsingKeyFrames();
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2300))));
            toast.BeginAnimation(UIElement.OpacityProperty, fade);
            ((TranslateTransform)W.FindName("ToastShift")).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() });
        }
        public void SetStatus(string text, string kind)
        {
            statusText.Text = text;
            statusText.ToolTip = text;
            statusDot.Fill = kind == "ok" ? Ok : kind == "run" ? (Brush)W.FindResource("AccentBrush") : kind == "err" ? Err : Warn;
        }

        // In-window dialog: dark, animated, never a system box.
        Border dialog;
        public void Ask(string title, string text, params (string label, bool primary, Action act)[] buttons)
        {
            if (indexing) return;
            // the primary choice first (it takes the focus: Invio confirms, Esc closes)
            var list = buttons.OrderBy(b => b.primary ? 0 : 1).Select(b => (b.label, b.primary ? "PrimaryButton" : "BaseButton", b.act)).ToArray();
            AskStyled(title, text, list);
        }
        void CloseDialog()
        {
            if (dialog == null) return;
            var d = dialog; dialog = null;
            ((UIElement)W.FindName("Layout")).Effect = null;
            // a closing dialog must not answer any more, mouse or automation: its buttons go dead at once,
            // even while the card is still fading out over the page
            d.IsHitTestVisible = false; d.IsEnabled = false;
            if (!Cfg.Flag("animations", true)) { rootGrid.Children.Remove(d); return; }
            // the fade removes the overlay when it completes; a timer removes it anyway if the animation
            // clock is starved under load, so a closed dialog never lingers invisibly in the tree
            var gone = false;
            void Remove() { if (!gone) { gone = true; rootGrid.Children.Remove(d); } }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
            a.Completed += (s, e) => Remove();
            d.BeginAnimation(UIElement.OpacityProperty, a);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            t.Tick += (s, e) => { t.Stop(); Remove(); };
            t.Start();
        }
        public void Error(string title, string text) { Ask(title, text, ("OK", true, null)); }
        public void Info(string title, string text) { Ask(title, text, ("OK", true, null)); }

        static void Open(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { } }
        static string PickFolder(string description, string start)
        {
            using (var d = new WinForms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true })
            {
                if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) d.SelectedPath = start;
                return d.ShowDialog() == WinForms.DialogResult.OK ? d.SelectedPath : null;
            }
        }

        // ---------- launching ----------
        string Resolution => Cfg["resolution", "1920x1080"];
        string LaunchSummary()
        {
            return (Cfg["console", "series-x"] == "series-s" ? "Xbox Series S" : "Xbox Series X") + "  ·  " + (Resolution == "default" ? "risoluzione del gioco" : Resolution.Replace("x", "×")) + "  ·  " + (Cfg.Flag("intro", true) ? "intro attiva" : "senza intro");
        }
        public void Launch()
        {
            if (Run.Running) { Toast("Il gioco è già in esecuzione"); return; }
            if (preparingLaunch) return;
            // the engine's files may be half-replaced while an install, a fix or an update works on them
            if (pkgBusy || luBusy || fixBusy || GimzzyLauncher.Packaging.InstallLock.Busy(P.EngineRoot))
            {
                Ask("Operazione in corso sul motore", (fixBusy ? "Il launcher sta applicando i fix al motore." : luBusy ? "Il launcher si sta aggiornando." : "È in corso l'installazione o l'aggiornamento del motore.") +
                    " Avvia il gioco appena finisce: i file del motore non sono ancora pronti.", ("OK", true, null));
                return;
            }
            var miss = Runner.MissingEngineFiles();
            if (miss.Count > 0) { Ask("Componenti del motore mancanti", "Nella cartella bin\\ mancano:\n• " + string.Join("\n• ", miss) + "\n\nEstrai di nuovo l'intero archivio ZIP mantenendo la struttura delle cartelle.", ("Diagnostica", false, () => Show("diag")), ("OK", true, null)); return; }
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);
            if (!Game.Ok)
            {
                Ask("Contenuti non trovati", Game.Problem + "\n\nCopia i file della tua copia autorizzata nella cartella Game del pacchetto, oppure indica dove si trovano (anche su un altro disco).",
                    ("Motore e file", true, () => Show("files")), ("Annulla", false, null));
                return;
            }
            var bad = Options.Validate(Options.Load());
            if (bad != null) { Error("options.ini non valido", bad + "\n\nCorreggilo dalla pagina Grafica o ripristina le impostazioni."); return; }
            if (Runner.EngineAlreadyRunning()) { Error("Motore già avviato", "Un'altra istanza di GIMZZY da questo pacchetto è già in esecuzione."); return; }
            long free = Util.FreeBytes(Cfg.CacheDir);
            if (free >= 0 && free < (5L << 30))
            {
                Ask("Poco spazio per la cache shader", "Sul disco della cache restano " + Util.Size(free) + ". La compilazione degli shader può richiedere diversi GB. Avviare comunque?",
                    ("Shader e cache", false, () => Show("cache")), ("Avvia comunque", true, DoLaunch));
                return;
            }
            DoLaunch();
        }
        // The saves backup and the engine icon can take seconds (large saves, a large executable): they run off the window's
        // thread, in order, and the game starts when both are done. A second press meanwhile does nothing.
        bool preparingLaunch;
        void DoLaunch()
        {
            if (preparingLaunch) return;
            try { pipelinesAtStart = -1; EnsureEngineSettings(); }
            catch (Exception e) { Log.W("launch: " + e); Error("Avvio non riuscito", e.Message); SetStatus("Avvio non riuscito", "err"); return; }
            preparingLaunch = true;
            Toast("Avvio del gioco…", "info");
            var title = Saves.TitleOf(Game);
            Bg(() =>
            {
                SaveBackup b = null;
                try { b = Saves.AutoBackup(title); if (b != null) Log.W("saves auto backup before launch: " + System.IO.Path.GetFileName(b.File)); }
                catch (Exception e) { Log.W("saves auto backup: " + e.Message); }
                // the chosen game icons go into the engine's executable first (only when something changed)
                try { var ir = EngineIcon.SyncNow(); if (ir != null) Log.W("engine icon before launch: " + ir); } catch (Exception e) { Log.W("engine icon: " + e.Message); }
                return b;
            }, b =>
            {
                preparingLaunch = false;
                lastLaunchBackup = b;
                StartGame();
            }, e => { preparingLaunch = false; Error("Avvio non riuscito", e.Message); });
        }
        void StartGame()
        {
            try
            {
                // something may have started on the engine's files while the backup ran
                if (Run.Running || pkgBusy || luBusy || fixBusy || Runner.EngineAlreadyRunning()) { Toast("Avvio annullato: un'altra operazione è partita sul motore", "warn"); return; }
                Run.Start(Game, Cfg, Resolution);
                boostedPids = false;
                var boost = Booster.Begin(Cfg, Cfg["after_launch", "minimize"] != "close");
                if (boost.Length > 0) Log.W("game booster: " + boost);
                Gaming(true);
                var after = Cfg["after_launch", "minimize"];
                if (after == "minimize") W.WindowState = WindowState.Minimized;
                else if (after == "close") { TeardownRunUi(); Run = new Runner(); W.Close(); return; }
            }
            catch (Exception e) { Log.W("launch: " + e); Error("Avvio non riuscito", e.Message); SetStatus("Avvio non riuscito", "err"); }
        }
        void OnEngineExit(int code, TimeSpan dur, string problem)
        {
            W.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (W.WindowState == WindowState.Minimized) W.WindowState = WindowState.Normal;
                W.Activate();
                Gaming(false);
                var unboost = Booster.End(Cfg); if (unboost != null) Log.W("game booster: " + unboost);
                RefreshRun();
                AfterEngineExit();
                PortAfterSession(code, dur, problem);
                if (problem != null) Note("err", "Il gioco si è chiuso con un errore", problem.Split('\n')[0], "diag");
                if (problem == null && Run.Residual == null) SessionSummary(dur, code);
                if (problem != null) Ask("Il gioco si è chiuso con un errore", problem, ("Apri Diagnostica", true, () => Show("diag")), ("Chiudi", false, null));
                else if (Run.Residual != null)
                    AskStyled("Processi del gioco ancora attivi", "Il gioco è stato chiuso, ma restano attivi questi processi avviati per il gioco: " + Run.Residual + ".\n\nDi solito si chiudono da soli entro pochi secondi. Puoi terminarli ora: riguarda solo processi del gioco, nessun altro programma.",
                        ("Termina i processi residui", "DangerButton", () => { var n = Run.KillResidual(); Toast(n > 0 ? "Processi residui terminati: " + n : "Nessun processo residuo", "info"); }), ("Lascia così", "BaseButton", null));
            }));
        }
        static string Fmt(TimeSpan t) { return t.TotalHours >= 1 ? ((int)t.TotalHours) + " h " + t.Minutes + " min" : t.TotalMinutes >= 1 ? ((int)t.TotalMinutes) + " min " + t.Seconds + " s" : t.Seconds + " s"; }


        // ---------- GIOCA ----------
        static readonly string[] Sizes = { "3840x2160", "2560x1440", "1920x1080", "1664x936", "1280x720" };
        UIElement PlayPage()
        {
            var start = Card("Opzioni di avvio", "Lette a ogni avvio del gioco.",
                PortChoiceRow(),
                Only("console", Row("Console emulata", "Il gioco vede una Xbox Series X (più memoria) o una Series S (meno memoria video).",
                    Combo(new[] { ("series-x", "Xbox Series X"), ("series-s", "Xbox Series S") }, Cfg["console", "series-x"], v => { Cfg["console"] = v; }))),
                Row("Filmato introduttivo", "Mostra l'introduzione all'avvio. Spento: si va subito al gioco.", Toggle(Cfg.Flag("intro", true), v => Cfg.SetFlag("intro", v))),
                Only("shader_wait", Row("Attendi la compilazione degli shader", "Acceso: il gioco aspetta che gli shader siano pronti. Spento: si gioca subito, con scatti finché la compilazione non termina.", Toggle(Options.Get("shader_wait") != "skip", v => Options.Set("shader_wait", v ? "full" : "skip")))),
                Row("Dopo l'avvio", "Cosa fa il launcher quando il gioco parte.", Combo(new[] { ("minimize", "Riduci il launcher a icona"), ("stay", "Lascia il launcher aperto"), ("close", "Chiudi il launcher") }, Cfg["after_launch", "minimize"], v => Cfg["after_launch"] = v)),
                Only("resolution", Row("Risoluzione", "Si cambia nella pagina Grafica.", Btn(Resolution == "default" ? "Dal gioco" : Resolution.Replace("x", " × "), () => GoTo("graphics", "Risoluzione"), false, "\ue7f4"))));
            return PageOf("Avvio e audio", Game.Ok ? (Custom.IsSet("game_name") ? Custom.Get("game_name") : Game.Title ?? Game.ExeName) + "  ·  " + Game.Dir : "Prima indica la cartella del gioco.",
                LaunchFlow(), SessionCard(), start, AudioCard());
        }
        Border AudioCard()
        {
            return Card("Audio", "Letto dal motore a ogni avvio.",
                Only("audio_gain", Row("Volume di TV e telefoni", "Valori alti possono causare distorsione e crepitii.", Combo(new[] { ("default", "Predefinito (2)"), ("0.5", "0,5"), ("1", "1 (consigliato)"), ("1.5", "1,5"), ("2", "2"), ("3", "3") }, Options.Get("audio_gain"), v => Options.Set("audio_gain", v)))),
                Only("audio_reverb", Row("Riverbero (TV e telefoni)", "Spento contro i crepitii: TV e telefoni restano muti.", Toggle(Options.Get("audio_reverb") != "off", v => Options.Set("audio_reverb", v ? "on" : "off")))));
        }
        // The session as it happens: state, processes, memory, shaders; safe and forced stop.
        Border SessionCard()
        {
            var state = T("", "H2"); state.Margin = new Thickness(0, 0, 0, 2);
            var detail = T("", "Body");
            var bar = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 12, 0, 4), Visibility = Visibility.Collapsed };
            var procs = T("", "Muted"); procs.Margin = new Thickness(0, 10, 0, 0);
            var stopBtn = Btn("Arresta in modo sicuro", AskStop, true, "\ue71a");
            var forceBtn = Btn("Arresto forzato…", AskForce, false, "\ue7ba"); forceBtn.Style = (Style)W.FindResource("DangerButton");
            var logBtn = Btn("Apri play.log", () => Open(P.PlayLog), false, "\ue8a5");
            var card = Card("Sessione", "Stato del gioco in tempo reale: avvio, compilazione degli shader, esecuzione e chiusura sicura.", state, detail, bar, procs, Buttons(stopBtn, forceBtn, logBtn));
            DateTime memAt = DateTime.MinValue; long mem = 0;
            RegisterRunView(card, () =>
            {
                var st = Run.State; bool active = Run.Running && st != RunState.Stopping;
                bool notReady = st == RunState.Ready && !Game.Ok;
                state.Text = notReady ? "Gioco non ancora pronto" : Run.LabelNow(st); state.Foreground = notReady ? Warn : st == RunState.Ready ? (Brush)W.FindResource("TextBrush") : StateColor(st);
                detail.Text = st == RunState.Ready ? (Game.Ok ? "Premi GIOCA per avviare · " + LaunchSummary() : Game.Problem) : RunLine();
                var p = Run.CompileProgress;
                bar.Visibility = st == RunState.Compiling || st == RunState.Stopping ? Visibility.Visible : Visibility.Collapsed;
                bar.IsIndeterminate = st == RunState.Stopping || (st == RunState.Compiling && p < 0); if (p >= 0) bar.Value = p;
                if (Run.Running)
                {
                    if (DateTime.Now - memAt > TimeSpan.FromSeconds(2)) { memAt = DateTime.Now; mem = Run.TreeMemory(); }
                    procs.Text = "Processi del gioco: " + Run.TreeText() + (mem > 0 ? "  ·  memoria " + Util.Size(mem) : "");
                }
                else if (st == RunState.Stopped || st == RunState.Error) procs.Text = "Processi residui: " + (Run.Residual ?? "nessuno") + (Run.WritesNote != null ? "  ·  " + Run.WritesNote : "");
                else procs.Text = "La chiusura è sempre sicura: il gioco salva e scrive la cache shader prima di uscire.";
                stopBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                forceBtn.Visibility = Run.Running ? Visibility.Visible : Visibility.Collapsed;
            });
            return card;
        }
        void StartLive(TextBlock state, TextBlock pipe)
        {
            if (indexing) return;
            liveTimer?.Stop();
            liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            bool busy = false; var pdir = System.IO.Path.Combine(Cfg.CacheDir, "pipelines"); long last = -1; DateTime lastT = DateTime.Now;
            liveTimer.Tick += (s, e) =>
            {
                if (!Run.Running) { liveTimer.Stop(); return; }
                if (W.WindowState == WindowState.Minimized || !W.IsVisible) return;   // while the game is in front: nothing read, nothing drawn
                state.Text = Run.LabelNow(Run.State) + " da " + Fmt(DateTime.Now - Run.Started) + (Run.State == RunState.Compiling ? " · " + Run.CompileText() : "") + " · memoria " + Util.Size(SafeMem());
                if (busy) return; busy = true;
                Bg(() => Directory.Exists(pdir) ? Directory.EnumerateFiles(pdir, "*", SearchOption.AllDirectories).LongCount() : 0L, n =>
                {
                    busy = false;
                    if (pipelinesAtStart < 0) pipelinesAtStart = n;
                    double rate = last >= 0 ? (n - last) / Math.Max(1, (DateTime.Now - lastT).TotalMinutes) : 0;
                    last = n; lastT = DateTime.Now;
                    pipe.Text = "Pipeline nella cache: " + n.ToString("N0") + " (+" + (n - pipelinesAtStart).ToString("N0") + " in questa sessione" + (rate > 0 ? ", " + rate.ToString("0") + "/min: compilazione in corso" : ", nessuna compilazione ora") + ")";
                }, ex => busy = false);
            };
            liveTimer.Start();
        }
        long SafeMem() { try { return Run.TreeMemory(); } catch { return 0; } }

        // ---------- IMPOSTAZIONI GRAFICHE ----------
        static readonly Dictionary<string, (string label, string help)> It = new Dictionary<string, (string, string)>
        {
            { "fullscreen", ("Schermo intero", "Finestra senza bordi sull'intero monitor. Alt+Invio la alterna durante il gioco.") },
            { "upscaler", ("Upscaler", "NVIDIA DLSS (schede RTX) o AMD FSR (tutte le schede) al posto dell'upscaler del gioco.") },
            { "upscaler_mode", ("Modalità upscaler", "Risoluzione interna: Qualità 0,667 · Bilanciata 0,58 · Prestazioni 0,5 · Ultra prestazioni 0,333.") },
            { "upscaler_sharpening", ("Nitidezza", "Nitidezza dell'immagine ricostruita (FSR o NVIDIA Image Scaling con DLSS).") },
            { "frame_generation", ("Generazione dei fotogrammi", "Fotogrammi generati tra quelli del gioco. Richiede DLSS o FSR. Oltre 2x serve una RTX 50 (o MFG Unlocker).") },
            { "frame_generator", ("Generatore di fotogrammi", "DLSS, FSR o DLSS tramite NVIDIA Streamline (il passaggio a/da Streamline richiede il riavvio).") },
            { "mfg_unlocker", ("MFG Unlocker", "Mod di terze parti non inclusa (bin\\mfg\\MFGUnlocker.dll). Non supportata da NVIDIA.") },
            { "reflex", ("NVIDIA Reflex", "Riduce la latenza dei comandi. Boost mantiene la scheda alla frequenza massima. Solo NVIDIA.") },
            { "texture_detail", ("Dettaglio texture", "Texture di uno o due livelli più leggere: per schede con poca memoria video.") },
            { "scaling_mode", ("Scala di rendering del gioco", "Usata solo senza DLSS/FSR.") },
            { "taa", ("Anti-aliasing temporale", "0 disattiva, 1 è il valore del gioco.") },
            { "motion_blur", ("Sfocatura di movimento", null) }, { "motion_blur_limit", ("Limite sfocatura di movimento", null) },
            { "motion_blur_scale", ("Intensità sfocatura di movimento", null) },
            { "gamma", ("Gamma", "15 è il valore del gioco.") },
            { "sync_interval", ("Intervallo di sincronizzazione", "Aggiornamenti del monitor per fotogramma; conta solo senza limite FPS.") },
            { "rt_directional_shadows", ("Ray tracing: ombre del sole", null) }, { "rt_local_shadows", ("Ray tracing: ombre delle luci locali", null) },
            { "rt_lod_light_shadows", ("Ray tracing: ombre delle luci lontane", null) }, { "rt_dynamic_shadows", ("Ray tracing: ombre dinamiche", null) },
            { "bvh_quality", ("Ray tracing: qualità strutture BVH", null) },
            { "graphics_quality_preset", ("Preset di qualità grafica", "Numero del preset del gioco.") },
            { "directional_shadow_quality", ("Qualità ombre del sole", null) }, { "local_shadow_quality", ("Qualità ombre locali", null) },
            { "global_illumination_quality", ("Qualità illuminazione globale", null) }, { "lighting_quality", ("Qualità illuminazione", null) },
            { "reflection_quality", ("Qualità riflessi", null) }, { "mirror_quality", ("Qualità specchi", null) },
            { "water_quality", ("Qualità acqua", null) }, { "volumetrics_quality", ("Qualità effetti volumetrici", null) },
            { "particle_quality", ("Qualità particelle", null) }, { "texture_quality", ("Qualità texture", null) },
            { "tree_quality", ("Qualità alberi", null) }, { "grass_lod", ("Dettaglio erba", null) }, { "lod_scale", ("Distanza di dettaglio", null) },
            { "subsurface_scatter_quality", ("Qualità subsurface scattering", null) }, { "tessellation", ("Tassellatura", null) },
            { "decal_quality", ("Qualità decalcomanie", null) }, { "pom_quality", ("Qualità parallax occlusion", null) },
            { "shadow_soft_shadows", ("Ombre morbide", null) }, { "shadow_long_shadows", ("Ombre lunghe", null) }, { "shadow_grass_shadows", ("Ombre dell'erba", null) },
            { "async_compute_enabled", ("Calcolo asincrono", null) }, { "vrs_enabled", ("Variable Rate Shading", null) },
        };
        static string ItValue(string v)
        {
            switch (v)
            {
                case "default": return "Predefinito";
                case "off": return "Disattivato"; case "on": return "Attivo";
                case "low": return "Bassa"; case "medium": return "Media"; case "high": return "Alta"; case "ultra": return "Ultra";
                case "quality": return "Qualità"; case "balanced": return "Bilanciata"; case "performance": return "Prestazioni"; case "ultra performance": return "Ultra prestazioni";
                case "dlss": return "NVIDIA DLSS"; case "fsr": return "AMD FSR"; case "streamline": return "NVIDIA Streamline (DLSS)";
                case "boost": return "Attivo + Boost"; case "full": return "Piena";
                case "1 level down": return "Un livello in meno"; case "2 levels down": return "Due livelli in meno";
                case "true": return "Attivo"; case "false": return "Disattivato";
                default: return v;
            }
        }
        string SettingsFile => EngineSettings.FileFor(Game);

        // The usual monitor rates rather than 115 entries; a value set elsewhere (F10, options.ini) stays in the list.
        static IEnumerable<int> CommonFps(string current)
        {
            var list = new List<int> { 30, 40, 45, 50, 60, 72, 75, 90, 100, 120, 144 };
            if (int.TryParse(current, out int c) && c >= 30 && c <= 144 && !list.Contains(c)) list.Add(c);
            return list.OrderBy(x => x);
        }

        static UIElement Only(string option, UIElement row) { return Options.Has(option) ? row : null; }
        UIElement GraphicsPage()
        {
            var ini = EngineSettings.Open(SettingsFile);
            string from; var all = EngineSettings.Options(ini, out from).GroupBy(s => s.Key).ToDictionary(x => x.Key, x => x.First());
            Log.W("graphics: " + all.Count + " options from " + from + ", file " + SettingsFile);
            if (all.Count == 0) return PageOf("Grafica", "Descrizione delle impostazioni del motore non trovata.", Card(Check(false, "Né settings.ini né il modello delle impostazioni descrivono opzioni", "File letto: " + SettingsFile + ". Usa il menu F10 per configurare il motore.")));
            // options whose effect the engine documents: marked MOTORE · VERIFICATA; the rest go in the advanced card
            var shown = new HashSet<string> { "resolution", "frame_rate", "fullscreen", "sync_interval", "upscaler", "upscaler_mode", "upscaler_sharpening", "frame_generation", "frame_generator", "mfg_unlocker", "reflex", "texture_detail", "scaling_mode", "taa", "motion_blur", "motion_blur_limit", "motion_blur_scale", "gamma" };
            Func<string, UIElement> S = key =>
            {
                EngineSetting s; if (!all.TryGetValue(key, out s)) return null;
                if (key == "mfg_unlocker" && !File.Exists(System.IO.Path.Combine(P.Bin, "mfg", "MFGUnlocker.dll"))) return null;
                (string label, string help) it; It.TryGetValue(key, out it);
                var row = Row(it.label ?? s.Label, it.help ?? s.About, Combo(s.Values.Select(v => (v, ItValue(v))), s.Value, v => { var f = EngineSettings.Open(SettingsFile); f.Set(key, v, s.Section); f.Save(); }));
                return shown.Contains(key) ? Verified(row) : row;
            };
            Func<string, IEnumerable<(string, string)>, string, string, UIElement> O = (key, items, label, help) => !Options.Has(key) ? null :
                shown.Contains(key) ? Verified(Row(label, help, Combo(items, Options.Get(key), v => Options.Set(key, v)))) : Row(label, help, Combo(items, Options.Get(key), v => Options.Set(key, v)));

            var g = Hw?.Main;
            var auto = Card("Configurazione automatica", g == null ? "Rilevamento dell'hardware in corso…" : "Rilevati: " + g.Name + (g.Vram > 0 ? " con " + Util.Size(g.Vram) : "") + ", " + Util.Size(Hw.Ram) + " di RAM, schermo " + Hw.ScreenW + "×" + Hw.ScreenH + ".",
                T("Imposta risoluzione, upscaler, generazione dei fotogrammi, Reflex e memoria in base alla scheda video. Puoi poi cambiare ogni voce.", "Muted"),
                Buttons(Btn("Configura in base all'hardware", () =>
                {
                    if (Hw == null) { Toast("Attendi il rilevamento dell'hardware"); return; }
                    var f = EngineSettings.Open(SettingsFile); var done = AutoConfig.Apply(Hw, Cfg, f);
                    Info("Configurazione applicata", "• " + string.Join("\n• ", done)); Show("graphics");
                }, true, "")));

            var extendedFps = Options.SupportsExtendedFrameRates(Updater.Installed().version);
            var frameRates = extendedFps
                ? new[] { ("default", "Dal menu F10") }.Concat(CommonFps(Options.Get("frame_rate")).Select(fps => (fps.ToString(), fps + " FPS")))
                : new[] { ("30", "30 FPS"), ("40", "40 FPS"), ("60", "60 FPS") };
            var screen = Card("Schermo", "Risoluzione, modalità finestra e limite dei fotogrammi.",
                Only("resolution", Verified(Row("Risoluzione", "Usata all'avvio (prevale su quella del menu F10).", Combo(new[] { ("default", "Dal gioco / menu F10") }.Concat(Sizes.Select(x => (x, x.Replace("x", " × ")))), Resolution, v => Cfg["resolution"] = v)))),
                S("fullscreen"),
                O("frame_rate", frameRates.ToArray(), "Limite FPS", "Fotogrammi al secondo che il gioco cerca di mantenere (prevale sul menu F10)."),
                S("sync_interval"));
            var up = Card("Upscaling e generazione dei fotogrammi", "Le stesse opzioni del menu F10 nel gioco: le modifiche fatte lì compaiono anche qui.",
                S("upscaler"), S("upscaler_mode"), S("upscaler_sharpening"),
                O("dlss_preset", new[] { ("default", "Predefinito (M)"), ("k", "K"), ("l", "L"), ("m", "M") }, "Preset DLSS", "Modello di ricostruzione DLSS. Solo NVIDIA."),
                S("frame_generation"), S("frame_generator"), S("mfg_unlocker"), S("reflex"));
            var mem = Advanced("Memoria e prestazioni", "Budget di memoria, thread e core: da cambiare solo se il gioco scatta o si blocca.",
                O("stream_budget", new[] { ("default", "Del gioco (Series X: 6236 MB)"), ("5000", "5000 MB"), ("3977", "3977 MB (come Series S)"), ("3000", "3000 MB"), ("2000", "2000 MB") }, "Budget di streaming", "Memoria per texture e geometria in streaming: abbassalo se la memoria video si riempie (F9)."),
                O("card_budget", new[] { ("default", "Memoria reale della scheda"), ("12000", "12 GB"), ("10000", "10 GB"), ("8000", "8 GB"), ("6000", "6 GB"), ("4000", "4 GB") }, "Budget della scheda video", "Memoria della scheda da considerare, se altri programmi la usano."),
                S("texture_detail"),
                O("recording_threads", new[] { ("default", "Predefinito (8)"), ("5", "5 (configurazione del gioco)"), ("6", "6"), ("7", "7"), ("8", "8") }, "Thread di rendering", "Se il gioco si blocca per secondi in zone affollate prova 5."),
                O("cores", new[] { ("fast", "Core più veloci (predefinito)"), ("title", "Come la console"), ("free", "Liberi (gestiti da Windows)") }, "Assegnazione dei core", "Come i thread del gioco vengono assegnati ai core del processore."),
                Only("perf_overlay", Row("Pannello prestazioni all'avvio", "FPS, tempi e memoria (F9 lo mostra o nasconde durante il gioco).", Toggle(Options.Get("perf_overlay") == "on", v => Options.Set("perf_overlay", v ? "on" : "off")))));
            var pic = Advanced("Immagine", "Antialiasing, sfocatura di movimento, gamma: valori letti dal codice del gioco.", S("scaling_mode"), S("taa"), S("motion_blur"), S("motion_blur_limit"), S("motion_blur_scale"), S("gamma"));

            var untested = all.Values.Where(s => !shown.Contains(s.Key)).OrderBy(s => s.Key.StartsWith("rt_") || s.Key == "bvh_quality" ? 0 : It.ContainsKey(s.Key) ? 1 : 2).ThenBy(s => s.Key).ToList();
            var advCard = Advanced("Qualità avanzata e ray tracing", "Valori che il gioco legge ma il cui effetto su PC non è ancora verificato dagli autori del motore: da usare con cautela.", untested.Select(s => S(s.Key)).ToArray());

            var found = Options.OtherVariables().Select(v => (UIElement)Row(v, "Letta dal motore di " + (P.Port?.Name ?? "GIMZZY") + ": il launcher la passa così com'è. Vuota: valore del motore.",
                Field(Options.Get(v) == "default" ? "" : Options.Get(v), t => Options.Set(v, string.IsNullOrWhiteSpace(t) ? "default" : t.Trim())))).ToArray();
            var other = found.Length == 0 ? null : Advanced("Variabili rilevate nel motore", "Opzioni che questo motore dichiara e per cui il launcher non ha una pagina: rilevate a ogni cambio di port o di versione.", found);
            return PageOf("Grafica", "Impostazioni supportate dal motore " + (P.Port?.Name ?? "GIMZZY") + ", salvate subito. Le principali sono qui sotto; quelle avanzate restano chiuse finché non le apri.", ProfilePane(all), auto, screen, up, Wide(mem), Wide(pic), Wide(advCard), other == null ? null : Wide(other));
        }

        // ---------- CONTROLLER E TASTIERA ----------
        UIElement InputPage()
        {
            var pads = new StackPanel(); pads.Children.Add(T("Rilevamento…", "Muted"));
            var hero = ControllerHero();
            Action refresh = () => Bg(() => Hw.Pads(), list =>
            {
                hero.pads(list);
                pads.Children.Clear();
                if (list.Count == 0) pads.Children.Add(Check(false, "Nessun controller collegato", "Collega un DualSense, un DualShock 4 o un controller Xbox via USB o Bluetooth.", true));
                foreach (var p in list) pads.Children.Add(Check(true, p.Name, p.Connection + " · nel launcher: " + (p.Kind == "xbox" ? "navigazione con XInput" : "navigazione letta direttamente dal controller, tasti con i nomi PlayStation")));
            });
            refresh();
            var detected = Card("Controller rilevati", null, pads, Buttons(Btn("Aggiorna", refresh, false, "")));

            // The fix states come from reading the whole engine program (EngineReport): the first read
            // takes seconds, so it runs in the background and fills the hero and this card when it lands.
            // Building the page itself must stay immediate, also the very first time it is opened.
            var fixBox = new StackPanel(); fixBox.Children.Add(T("Lettura dello stato nel motore…", "Muted"));
            Bg(() => EngineReport(), rep =>
            {
                hero.report(rep);
                fixBox.Children.Clear();
                foreach (var r in rep.Where(r => r.Def.Group == "Controller" || r.Def.Group == "Mouse"))
                {
                    bool present = r.State == GimzzyFix.FixState.Applied || r.State == GimzzyFix.FixState.Integrated;
                    bool off = present && r.Def.HasSwitch && SwitchUsable(r) && !FixSwitches.On(Cfg, r.Def.Id);
                    fixBox.Children.Add(Check(present && !off, r.Def.Name + (off ? " (disattivata)" : present ? "" : " · " + GimzzyFix.FixText.It(r.State)), r.Def.Desc, !present || off));
                }
            }, ex =>
            {
                hero.report(null);
                fixBox.Children.Clear();
                fixBox.Children.Add(Check(false, "Stato dei fix non leggibile", ex.Message, true));
            });
            var mods = Card("Modifiche ai controlli", "Stato reale nel motore installato; si attivano e disattivano in Fix e miglioramenti.",
                fixBox,
                RuntimePadSupport(),
                Buttons(Btn("Fix e miglioramenti", () => Show("fixes"), false, "\ue90f")));

            double sens; if (!double.TryParse(Options.Get("mouse_sensitivity"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sens)) sens = 0.0015;
            var slider = new Slider { Minimum = 0.0005, Maximum = 0.005, Value = sens, Width = 230, SmallChange = 0.0001, LargeChange = 0.0005 };
            var sval = T(Options.Get("mouse_sensitivity") == "default" ? "Predefinita (0,0015)" : sens.ToString("0.0000"), "Muted");
            slider.ValueChanged += (s, e) => { sval.Text = slider.Value.ToString("0.0000"); };
            slider.PreviewMouseUp += (s, e) => { Options.Set("mouse_sensitivity", slider.Value.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)); Toast("Salvato"); };
            var sensPanel = new StackPanel(); sensPanel.Children.Add(slider); sensPanel.Children.Add(sval);
            var kb = Card("Mouse e tastiera", null,
                Only("keyboard", Row("Gioca con mouse e tastiera", "WASD, mouse per la visuale, clic per sparare e mirare. Spento se usi solo il controller.", Toggle(Options.Get("keyboard") == "on", v => Options.Set("keyboard", v ? "on" : "off")))),
                Only("mouse_sensitivity", Row("Sensibilità del mouse", "Velocità di rotazione della visuale.", sensPanel)),
                Only("mouse_sensitivity", Row("", null, Btn("Ripristina sensibilità predefinita", () => { Options.Set("mouse_sensitivity", "default"); Show("input"); }))),
                Only("mouse_invert_y", Row("Inverti asse verticale", null, Toggle(Options.Get("mouse_invert_y") == "on", v => Options.Set("mouse_invert_y", v ? "on" : "off")))));

            var keys = new Grid();
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var map = KeyboardMap();
            for (int i = 0; i < map.Count; i++)
            {
                if (i % 2 == 0) keys.RowDefinitions.Add(new RowDefinition());
                var row = new DockPanel { Margin = new Thickness(0, 3, 24, 3) };
                var k = new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Padding = new Thickness(8, 2, 8, 3), Child = new TextBlock { Text = map[i].keys, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
                DockPanel.SetDock(k, Dock.Right); row.Children.Add(k);
                row.Children.Add(T(map[i].action, "Body", 13.5));
                Grid.SetRow(row, i / 2); Grid.SetColumn(row, i % 2); keys.Children.Add(row);
            }
            var keyCard = Card("Comandi da tastiera", "Assegnazione fissa del motore GIMZZY: questa versione non supporta la riassegnazione dei tasti. Guida: Bloc Maiusc.", keys);
            return PageOf("Controlli", "Controller, mouse e tastiera. Collega il controller prima di avviare il gioco.", hero.pane, detected, mods, kb, keyCard);
        }
        static readonly Dictionary<string, string> KeyIt = new Dictionary<string, string>
        {
            { "Move", "Movimento" }, { "Camera", "Visuale" }, { "Shoot / aim", "Spara / mira" }, { "Sprint", "Corsa" }, { "Jump", "Salto" },
            { "Enter / exit car", "Sali / scendi dal veicolo" }, { "Reload / melee", "Ricarica / corpo a corpo" }, { "Cover", "Copertura" },
            { "Weapon wheel", "Ruota delle armi" }, { "Crouch", "Accovacciati" }, { "Look behind", "Guarda indietro" }, { "Interact", "Interagisci" },
            { "Camera view", "Cambia visuale" }, { "Walk", "Cammina" }, { "Phone / d-pad", "Telefono / croce" }, { "Pause", "Pausa" }, { "Menus", "Menu" },
            { "Throttle / brake", "Accelera / frena" }, { "Steer", "Sterza" }, { "Handbrake", "Freno a mano" }, { "Horn", "Clacson" },
        };
        static List<(string action, string keys)> KeyboardMap()
        {
            var r = new List<(string, string)>();
            var f = System.IO.Path.Combine(P.Root, "KEYBOARD.txt");
            if (File.Exists(f))
                foreach (var l in File.ReadAllLines(f))
                {
                    var m = Regex.Match(l, @"^(\S.*?)\s{2,}(\S.*)$");
                    if (!m.Success || l.StartsWith("MOUSE") || l.StartsWith("DRIVING")) continue;
                    var a = m.Groups[1].Value.Trim(); string it; if (KeyIt.TryGetValue(a, out it)) a = it;
                    r.Add((a, m.Groups[2].Value.Trim().Replace("left click", "clic sinistro").Replace("right click", "clic destro").Replace("middle click", "clic centrale").Replace("hold ", "tieni ").Replace("left ", "").Replace("arrows", "frecce").Replace(" or ", " o ").Replace("point with the mouse", "punta con il mouse").Replace("mouse", "mouse")));
                }
            r.Add(("Libera / riprendi il mouse", "F2")); r.Add(("Menu impostazioni", "F10")); r.Add(("Pannello prestazioni", "F9")); r.Add(("Finestra / schermo intero", "Alt+Invio"));
            return r.GroupBy(x => x.Item1).Select(gp => gp.First()).ToList();
        }

        // ---------- GESTIONE FILE ----------
        void ChooseGameDir()
        {
            var d = PickFolder("Seleziona la cartella con i tuoi contenuti autorizzati (quella con MicrosoftGame.Config). Può trovarsi su qualsiasi disco.", Cfg.GameDir);
            if (d == null) return;
            var g = GameInfo.Detect(d, null);
            if (!g.Ok && g.Exe == null) { Error("Cartella non compatibile", g.Problem); return; }
            Cfg.GameDir = g.Dir; Cfg.GameExe = ""; Game = g;
            SetStatus(g.Ok ? "Pronto" : g.Problem, g.Ok ? "ok" : "warn");
            Toast(g.Ok ? "Contenuti trovati e percorso memorizzato" : g.Problem);
        }
        UIElement FilesPage()
        {
            Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe);

            // Motore installato: what the game starts with, its package checked against its own fingerprints, and a new one from a ZIP
            var integ = new StackPanel();
            var engineCard = Card("Motore installato", "Il motore con cui parte il gioco e i file del suo pacchetto.", EngineRow(),
                Row("Integrità del pacchetto", "Motore, librerie e shader confrontati con le impronte SHA-256 del pacchetto.", Btn("Verifica integrità", () =>
                {
                    integ.Children.Clear(); var pb = new ProgressBar { Maximum = 1, Margin = new Thickness(0, 6, 0, 6) }; integ.Children.Add(pb);
                    Bg(() => Integrity.CheckBin((i, n) => pb.Dispatcher.BeginInvoke(new Action(() => { pb.Maximum = n; pb.Value = i; }))), r =>
                    {
                        integ.Children.Clear();
                        integ.Children.Add(r.bad.Count == 0 ? Check(true, "Integri: " + r.ok + " file su " + r.total, null) : Check(false, r.bad.Count + " problemi su " + r.total + " file", string.Join("\n", r.bad.Take(20)) + "\nEstrai di nuovo il pacchetto o ripristina un backup del motore."));
                    });
                })), integ,
                Row("Importa un port o un motore", "Da un file ZIP. Il launcher ne controlla il contenuto prima di sostituire qualcosa.", Btn("Scegli file ZIP…", () => InstallFromFile(null), true)));

            // File del gioco: the folder, its state, the other ways to point at it, then the checks on its files
            var where = Cfg["game_dir", "Game"] == "Game" ? "cartella Game del pacchetto" : (System.IO.Path.IsPathRooted(Cfg["game_dir", "Game"]) ? "percorso assoluto" : "percorso relativo al pacchetto");
            var folder = Row("Cartella del gioco", Game.Dir + " · " + where, Btn("Cambia…", () => { ChooseGameDir(); Show("files"); }));
            var state = Game.Ok
                ? Check(true, (Game.Title ?? "Titolo") + (Game.Publisher != null ? " · " + Game.Publisher : ""), "Eseguibile " + Game.ExeName + " · TitleId " + Game.TitleId + " · versione " + Game.Version)
                : Check(false, "Gioco non pronto", Game.Problem);
            var ways = Buttons(
                Btn("Seleziona eseguibile", () =>
                {
                    using (var d = new WinForms.OpenFileDialog { Title = "Seleziona l'eseguibile compatibile della tua copia autorizzata", Filter = "Eseguibili (*.exe)|*.exe", InitialDirectory = Directory.Exists(Game.Dir) ? Game.Dir : P.Root })
                    {
                        if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                        var dir = System.IO.Path.GetDirectoryName(d.FileName); var g = GameInfo.Detect(dir, System.IO.Path.GetFileName(d.FileName));
                        if (g.Exe == null || !g.ExeName.Equals(System.IO.Path.GetFileName(d.FileName), StringComparison.OrdinalIgnoreCase))
                        { Error("Eseguibile non compatibile", "Il file scelto non è indicato in MicrosoftGame.Config accanto a esso come eseguibile per Xbox Series." + (g.Problem != null ? "\n\n" + g.Problem : "")); return; }
                        Cfg.GameDir = dir; Cfg.GameExe = g.ExeName; Game = g; Toast("Eseguibile memorizzato"); Show("files");
                    }
                }, false, ""),
                Btn("Usa la cartella Game del pacchetto", () => { Cfg["game_dir"] = "Game"; Cfg.GameExe = ""; Directory.CreateDirectory(System.IO.Path.Combine(P.Root, "Game")); Show("files"); }),
                Btn("Apri", () => Open(Game.Dir), false, ""));
            var verifyOut = new StackPanel();
            var verify = Row("Verifica file", "Controlla che i file elencati dal layout del gioco ci siano tutti, senza modificarli.", Btn("Verifica", () =>
            {
                if (!Game.Ok) { Error("Gioco non pronto", Game.Problem); return; }
                verifyOut.Children.Clear(); verifyOut.Children.Add(T("Verifica in corso…", "Muted"));
                var g = Game;
                Bg(() => g.CheckLayout(), r =>
                {
                    verifyOut.Children.Clear();
                    if (r.layout == null) verifyOut.Children.Add(Check(false, "File di layout assente", "Il contenuto non include un file layout*.xml: verificati solo configurazione ed eseguibile.", true));
                    else if (r.missing.Count == 0) verifyOut.Children.Add(Check(true, "Tutti i " + r.listed + " file elencati sono presenti", r.layout));
                    else verifyOut.Children.Add(Check(false, r.missing.Count + " file mancanti su " + r.listed, string.Join("\n", r.missing.Take(30)) + (r.missing.Count > 30 ? "\n…" : "")));
                });
            }));
            var compat = Row("Compatibilità con il motore", "Il motore prepara e collega l'eseguibile senza avviare il gioco.", Btn("Verifica", () =>
            {
                if (!Game.Ok) { Error("Gioco non pronto", Game.Problem); return; }
                if (Run.Running) { Toast("Chiudi prima il gioco"); return; }
                verifyOut.Children.Clear(); verifyOut.Children.Add(T("Il motore prepara e collega l'eseguibile senza avviarlo (può richiedere un minuto)…", "Muted"));
                var g = Game; var env = Runner.BuildEnv(Cfg, Options.Load(), null); var args = Runner.BuildArgs(g.Exe, Cfg, Options.Load(), false);
                Bg(() => Runner.RunTool(args, env, 180000), r =>
                {
                    verifyOut.Children.Clear();
                    var lines = r.output.Split('\n').Where(l => l.Trim().Length > 0).ToList();
                    var tips = Runner.Diagnose(r.output);
                    bool ok = r.code == 0 && tips.Count == 0;
                    verifyOut.Children.Add(Check(ok, ok ? "Compatibile: il motore ha preparato e collegato l'eseguibile" : "Non compatibile con questa build del motore (codice " + r.code + ")",
                        ok ? string.Join("\n", lines.Where(x => x.StartsWith("bound") || x.StartsWith("title") || x.StartsWith("console"))) : string.Join("\n", tips.Select(x => "• " + x))));
                });
            }));
            var gameCard = Card("File del gioco", "La cartella del gioco e il suo eseguibile, memorizzati automaticamente.", folder, state, ways, verify, compat, verifyOut);

            return PageOf("Motore e file", "Cosa è installato sul disco: motore, file del gioco e backup del motore.", DiskPane(), engineCard, gameCard, BackupLink());
        }

        // ---------- SHADER E CACHE ----------
        static readonly (string dir, string label, string help)[] CacheParts =
        {
            ("pipelines", "Pipeline compilate", "Pipeline grafiche pronte per la scheda: le più costose da rigenerare."),
            ("shaders", "Shader tradotti", "Traduzione degli shader della console per DirectX 12."),
            ("dstorage", "Dati DirectStorage decodificati", "Risultati di decompressione riutilizzati tra le sessioni."),
            ("images", "Immagini", "Dati derivati per le immagini."),
        };
        UIElement CachePage()
        {
            var dir = Cfg.CacheDir;
            var sizes = new StackPanel(); sizes.Children.Add(Loading("Calcolo dello spazio occupato…"));
            var total = T("", "Body");
            var checks = new Dictionary<string, CheckBox>();
            var hero = CacheHero();
            Bg(() => (CacheParts.Select(p => (p, Util.DirSize(System.IO.Path.Combine(dir, p.dir)))).ToList(), NewestFile(System.IO.Path.Combine(dir, "pipelines"))), res =>
            {
                var list = res.Item1;
                sizes.Children.Clear();
                long sum = list.Sum(x => x.Item2.bytes); long max = Math.Max(1, list.Max(x => x.Item2.bytes));
                hero.show(sum, Util.FreeBytes(dir), list.First(x => x.p.dir == "pipelines").Item2.files, res.Item2);
                total.Text = "Totale " + Util.Size(sum) + " · liberi sul disco " + Util.Size(Util.FreeBytes(dir));
                foreach (var x in list)
                {
                    var g = new Grid { Margin = new Thickness(0, 6, 0, 8) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                    var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), LayoutTransform = new ScaleTransform(0.7, 0.7) };
                    checks[x.p.dir] = cb; g.Children.Add(cb);
                    var mid = new StackPanel(); var l = T(x.p.label, "Body"); l.FontWeight = FontWeights.SemiBold; mid.Children.Add(l); mid.Children.Add(T(x.p.help, "Muted"));
                    mid.Children.Add(new ProgressBar { Maximum = max, Value = x.Item2.bytes, Margin = new Thickness(0, 6, 0, 0) });
                    Grid.SetColumn(mid, 1); g.Children.Add(mid);
                    var r = T(Util.Size(x.Item2.bytes) + "\n" + x.Item2.files.ToString("N0") + " file", "Muted"); r.TextAlignment = TextAlignment.Right; r.FontSize = 13;
                    Grid.SetColumn(r, 2); g.Children.Add(r);
                    sizes.Children.Add(g);
                }
            });
            var prog = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 4), IsIndeterminate = true };
            var progText = T("", "Muted");
            var where = Card("Posizione e spazio", null,
                Row("Cartella della cache", System.IO.Path.IsPathRooted(Cfg["cache_dir", "cache"]) ? "Percorso assoluto (altro disco)" : "Dentro il pacchetto (percorso relativo)", new TextBlock { Text = dir, Foreground = Brushes.White, MaxWidth = 520, TextWrapping = TextWrapping.Wrap }),
                total, prog, progText,
                Buttons(Btn("Cambia posizione…", () => MoveCache(prog, progText), true, ""), Btn("Importa shader già compilati…", () => ImportCache(prog, progText), false, ""),
                        Btn("Apri", () => { Directory.CreateDirectory(dir); Open(dir); }, false, ""), Btn("Ricalcola", () => Show("cache"), false, "")));
            var clean = Card("Contenuto e pulizia controllata", "Seleziona le parti da svuotare. La cache si ricostruisce da sola ai prossimi avvii (i primi caricamenti saranno più lenti).", sizes,
                Buttons(Btn("Svuota selezionati", () =>
                {
                    var sel = checks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList();
                    if (sel.Count == 0) { Toast("Seleziona almeno una parte"); return; }
                    if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di pulire la cache."); return; }
                    Ask("Svuotare la cache?", "Verranno eliminati: " + string.Join(", ", sel.Select(s => CacheParts.First(p => p.dir == s).label)) + ".\nI file si rigenerano automaticamente.",
                        ("Svuota", true, () => Bg(() => { long freed = 0; foreach (var s in sel) { var d = System.IO.Path.Combine(dir, s); freed += Util.DirSize(d).bytes; if (Directory.Exists(d)) Directory.Delete(d, true); } Log.W("cache cleaned " + string.Join(",", sel)); return freed; },
                            f => { Toast("Liberati " + Util.Size(f)); Show("cache"); })), ("Annulla", false, null));
                }, false, "")));
            var opts = Advanced("Opzioni avanzate della cache", "Il comportamento all'avvio (attendere o no gli shader) si sceglie nella pagina Gioca.",
                Only("dstorage_cache_gb", Row("Spazio massimo per DirectStorage", "Limite della parte dstorage della cache.", Combo(new[] { ("default", "256 GB (predefinito)"), ("128", "128 GB"), ("64", "64 GB"), ("32", "32 GB"), ("16", "16 GB") }, Options.Get("dstorage_cache_gb"), v => Options.Set("dstorage_cache_gb", v)))));
            var pipe = T(Run.Running ? "" : "Il monitoraggio è attivo mentre il gioco è in esecuzione.", "Muted"); var st = T("", "Body");
            if (Run.Running) StartLive(st, pipe);
            var mon = Card("Monitoraggio della compilazione", "Conteggio delle pipeline compilate durante la sessione.", st, pipe);
            return PageOf("Shader e cache", "Gli shader si compilano al primo avvio e restano in cache: svuotarla allunga il prossimo avvio.", hero.pane, where, mon, Wide(clean), Wide(opts));
        }
        void MoveCache(ProgressBar prog, TextBlock text)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di spostare la cache."); return; }
            var target = PickFolder("Seleziona dove tenere la cache shader (consigliato un SSD con almeno 20 GB liberi).", null);
            if (target == null) return;
            var from = Cfg.CacheDir;
            if (Util.IsUnder(target, from)) { Error("Posizione non valida", "La nuova cartella è dentro la cache attuale."); return; }
            var size = Util.DirSize(from);
            long free = Util.FreeBytes(target);
            if (size.files > 0 && free >= 0 && free < size.bytes + (2L << 30)) { Error("Spazio insufficiente", "Servono " + Util.Size(size.bytes) + " più un margine; liberi " + Util.Size(free) + "."); return; }
            Action keep = () => { Cfg.CacheDir = target; Toast("Nuova posizione memorizzata"); Show("cache"); };
            if (size.files == 0) { keep(); return; }
            Ask("Spostare anche gli shader già compilati?", "La cache attuale occupa " + Util.Size(size.bytes) + ". Spostandola i caricamenti restano veloci; altrimenti si ricompila da zero.",
                ("Sposta i dati", true, () =>
                {
                    prog.Visibility = Visibility.Visible; prog.IsIndeterminate = false; prog.Maximum = size.files;
                    Bg(() => { Util.CopyDir(from, target, true, (n, b) => prog.Dispatcher.BeginInvoke(new Action(() => { prog.Value = n; text.Text = "Copiati " + n.ToString("N0") + " file (" + Util.Size(b) + ")"; })), CancellationToken.None);
                        var check = Util.DirSize(target); if (check.files < size.files) throw new IOException("Copia incompleta: la cache originale è stata mantenuta."); Directory.Delete(from, true); return check; },
                       r => { prog.Visibility = Visibility.Collapsed; keep(); }, ex => { prog.Visibility = Visibility.Collapsed; Error("Spostamento non riuscito", ex.Message); });
                }), ("Solo nuova posizione", false, keep), ("Annulla", false, null));
        }
        void ImportCache(ProgressBar prog, TextBlock text)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di importare."); return; }
            var src = PickFolder("Seleziona una cache GIMZZY/larp esistente (la cartella che contiene pipelines e shaders).", null);
            if (src == null) return;
            if (!Directory.Exists(System.IO.Path.Combine(src, "pipelines")) && !Directory.Exists(System.IO.Path.Combine(src, "shaders"))) { Error("Cartella non valida", "Non contiene le cartelle pipelines o shaders di una cache del motore."); return; }
            var to = Cfg.CacheDir;
            if (Util.IsUnder(src, to) || Util.IsUnder(to, src)) { Error("Cartella non valida", "È la cache in uso."); return; }
            var size = Util.DirSize(src);
            if (Util.FreeBytes(to) < size.bytes + (2L << 30)) { Error("Spazio insufficiente", "Servono fino a " + Util.Size(size.bytes) + "; liberi " + Util.Size(Util.FreeBytes(to)) + "."); return; }
            prog.Visibility = Visibility.Visible; prog.IsIndeterminate = false; prog.Maximum = Math.Max(1, size.files);
            Bg(() => Util.CopyDir(src, to, true, (n, b) => prog.Dispatcher.BeginInvoke(new Action(() => { prog.Value = n; text.Text = "Importati " + n.ToString("N0") + " file"; })), CancellationToken.None),
                r => { prog.Visibility = Visibility.Collapsed; Info("Importazione completata", r.files.ToString("N0") + " file nuovi (" + Util.Size(r.bytes) + "); i file già presenti sono stati riutilizzati. Gli shader compilati per un'altra versione del motore o un'altra scheda vengono ignorati e ricompilati dal motore."); Show("cache"); },
                ex => { prog.Visibility = Visibility.Collapsed; Error("Importazione non riuscita", ex.Message); });
        }

        // ---------- AGGIORNAMENTI ----------
        void AutoUpdateCheck()
        {
            var url = Cfg["update_url", ""];
            if (string.IsNullOrWhiteSpace(url) || !Cfg.Flag("update_auto", true) || Updater.GimzzyPort == null) return;
            long last; long.TryParse(Cfg["update_last", "0"], out last);
            if (DateTime.UtcNow.Ticks - last < TimeSpan.FromHours(24).Ticks) return;
            Bg(() => Updater.Fetch(url), m =>
            {
                Cfg["update_last"] = DateTime.UtcNow.Ticks.ToString();
                var r = Updater.Latest(m);
                if (r != null && Util.CompareVersions(r.version, Updater.GimzzyPort?.Version ?? Updater.Installed().version) > 0)
                {
                    PendingUpdate = r; PendingUpdateUrl = url;
                    Toast("Disponibile GIMZZY " + r.version + (Updater.Incompatible(r) == null ? "" : " (non compatibile con le nostre modifiche)"));
                    Note("info", "Motore GIMZZY " + r.version + " disponibile", Updater.Incompatible(r) == null ? "Si installa da Aggiornamenti." : "Non ancora compatibile con le modifiche GIMZZY.", "updates");
                }
            }, ex => Log.W("auto update check: " + ex.Message));
        }
        UIElement UpdatesPage()
        {
            var inst = Updater.Installed();
            var url = new TextBox { Text = Cfg["update_url", ""], Width = 520 };
            var result = new StackPanel();
            var prog = new ProgressBar { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 4) };
            Action<Release, string> showRelease = (r, src) =>
            {
                result.Children.Clear();
                if (r == null) { result.Children.Add(Check(false, "Nessuna versione nel manifest", null, true)); return; }
                bool newer = Util.CompareVersions(r.version, inst.version) > 0;
                var why = Updater.Incompatible(r);
                result.Children.Add(Check(newer && why == null, "Disponibile: " + r.version + (r.date != null ? " del " + r.date : "") + (newer ? "" : " (già aggiornato)"), why ?? (newer ? "Compatibile e verificabile (SHA-256 " + r.sha256.Substring(0, 12) + "…)" : null), !newer));
                if (r.notes != null && r.notes.Count > 0)
                {
                    result.Children.Add(T("Novità", "Body")); foreach (var n in r.notes) result.Children.Add(T("• " + n, "Muted"));
                }
                if (newer && why == null)
                    result.Children.Add(Buttons(Btn("Scarica e installa " + r.version, () =>
                    {
                        if (Run.Running) { Error("Gioco in esecuzione", "Chiudi il gioco prima di aggiornare."); return; }
                        if (pkgBusy || luBusy) { Toast("Un'installazione è già in corso", "info"); return; }
                        prog.Visibility = Visibility.Visible; prog.Value = 0; prog.Maximum = 100; pkgBusy = true;
                        var report = PkgReporter();
                        Bg(() => { var f = Updater.Download(r, src, p => prog.Dispatcher.BeginInvoke(new Action(() => prog.Value = p)), CancellationToken.None); return Updater.Install(f, r.sha256, r, report); },
                            b => { pkgBusy = false; PkgDone(); prog.Visibility = Visibility.Collapsed; Info("Aggiornamento completato", "GIMZZY " + r.version + " è installato. Backup della versione precedente: " + System.IO.Path.GetFileName(b.BackupDir) + ".\nSalvataggi, impostazioni, shader, cache e personalizzazioni non sono stati toccati."); Show("updates"); FixAfterUpdate(); },
                            ex => { pkgBusy = false; PkgDone(); prog.Visibility = Visibility.Collapsed; PackageError(ex); });
                    }, true, "")));
            };
            if (PendingUpdate != null) showRelease(PendingUpdate, PendingUpdateUrl);
            long lastTicks; long.TryParse(Cfg["update_last", "0"], out lastTicks);
            var source = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            var st = T("Fonte degli aggiornamenti del motore (facoltativa)", "Body"); st.FontWeight = FontWeights.SemiBold; source.Children.Add(st);
            source.Children.Add(T("Nel sorgente di GIMZZY non è indicata una fonte ufficiale: se chi mantiene la build pubblica un manifest https (formato in UPDATES-FORMAT.txt), inseriscilo qui. Si installano solo versioni con hash SHA-256 corretto e con tutte le modifiche GIMZZY.", "Muted"));
            source.Children.Add(Row("Indirizzo del manifest", null, url));
            source.Children.Add(Row("Controlla automaticamente", "Una volta al giorno, all'apertura del launcher." + (lastTicks > 0 ? " Ultimo controllo: " + new DateTime(lastTicks, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm") + "." : ""), Toggle(Cfg.Flag("update_auto", true), v => Cfg.SetFlag("update_auto", v))));
            source.Children.Add(Buttons(Btn("Salva e controlla ora", () =>
            {
                var u = url.Text.Trim(); Cfg["update_url"] = u;
                if (u.Length == 0) { Toast("Indirizzo rimosso"); return; }
                result.Children.Clear(); result.Children.Add(T("Controllo in corso…", "Muted"));
                Bg(() => Updater.Fetch(u), m => { Cfg["update_last"] = DateTime.UtcNow.Ticks.ToString(); var r = Updater.Latest(m); PendingUpdate = r; PendingUpdateUrl = u; showRelease(r, u); },
                    ex => { result.Children.Clear(); result.Children.Add(Check(false, "Controllo non riuscito", ex.Message)); });
            }, false, "")));

            var bl = new StackPanel();
            var backups = Updater.Backups();
            if (backups.Count == 0) bl.Children.Add(T("Nessun backup. Ne viene creato uno automaticamente prima di ogni aggiornamento.", "Muted"));
            foreach (var b in backups.Take(10))
            {
                var bb = b;
                bl.Children.Add(Row("Versione " + b.version, (DateTime.TryParse(b.date, out var d) ? d.ToString("dd/MM/yyyy HH:mm") : b.date) + " · " + b.reason,
                    Btn("Ripristina", () => Ask("Ripristinare la versione " + bb.version + "?", "La versione attuale viene salvata in un nuovo backup prima del ripristino. Salvataggi, cache e impostazioni non vengono toccati.",
                        ("Ripristina", true, () => Bg(() => { Updater.Restore(bb.dir); return true; }, _ => { Info("Ripristino completato", "È di nuovo installata la versione " + bb.version + "."); Show("updates"); FixAfterUpdate(); }, ex => PackageError(ex))), ("Annulla", false, null)), false, "")));
            }
            var back = Card("Backup e ripristino del motore", "Copie del motore di " + (P.Port?.Name ?? "GIMZZY") + " e dei file del pacchetto che un aggiornamento ha sostituito.", bl,
                Buttons(Btn("Crea backup ora", () => Bg(() => Updater.Backup("manuale"), d => { Toast("Backup creato"); Show("updates"); }), false, ""), Btn("Apri cartella backup", () => Open(P.Backups), false, "")));
            return PageOf("Aggiornamenti", "Il launcher si aggiorna da GitHub, da solo. I port si installano e si aggiornano dal loro ZIP originale, uno accanto all'altro.", LauncherTrack(), LauncherCard(), PortsSummaryCard(), EngineCard(source, prog, result), back);
        }

        // ---------- DIAGNOSTICA ----------
        UIElement DiagPage()
        {
            var sys = new StackPanel();
            if (Hw == null) sys.Children.Add(T("Rilevamento dell'hardware…", "Muted"));
            else
            {
                sys.Children.Add(Row("Sistema operativo", null, T(Hw.Os, "Body")));
                sys.Children.Add(Row("Processore", Hw.Cores + " core · " + Hw.Threads + " thread", T(Hw.Cpu, "Body")));
                sys.Children.Add(Row("Memoria di sistema", null, T(Util.Size(Hw.Ram), "Body")));
                foreach (var g in Hw.Gpus)
                    sys.Children.Add(Row(g.Name, "Driver " + g.Driver + (g.Vendor == "NVIDIA" ? " (NVIDIA " + Hw.NvidiaVersion(g.Driver) + ")" : "") + (g.DriverDate != null ? " del " + g.DriverDate : ""), T(g.Vram > 0 ? Util.Size(g.Vram) + " VRAM" : g.Vendor, "Body")));
                sys.Children.Add(Row("Schermo principale", null, T(Hw.ScreenW + " × " + Hw.ScreenH, "Body")));
            }
            var deps = new StackPanel();
            if (Hw != null) foreach (var d in Diag.Dependencies(Hw)) deps.Children.Add(Check(d.ok, d.name, d.detail, !d.name.StartsWith("bin") && !d.name.StartsWith("Windows a")));
            var sugg = new StackPanel();
            var all = Hw == null ? new List<string>() : Diag.Suggestions(Hw, Game);
            var logTips = Runner.Diagnose(Diag.Tail(P.PlayLog, 3000));
            foreach (var t in logTips) sugg.Children.Add(Check(false, "Dal log dell'ultima sessione", t));
            foreach (var s in all) sugg.Children.Add(Check(false, s, null, true));
            if (sugg.Children.Count == 0) sugg.Children.Add(Check(true, "Nessun problema rilevato", null));

            var which = P.PlayLog;
            var logBox = new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Height = 300, TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x08, 0x19)) };
            Action load = () => { logBox.Text = Diag.Tail(which, 400); logBox.ScrollToEnd(); };
            load();
            var logCard = Card("Log", null,
                Row("File", null, Combo(new[] { (P.PlayLog, "play.log (ultima sessione)"), (P.PlayLog + ".prev", "play.log precedente"), (P.LauncherLog, "launcher.log") }, which, v => { which = v; load(); })),
                logBox, Buttons(Btn("Aggiorna", load, false, ""), Btn("Apri cartella log", () => { Directory.CreateDirectory(P.Logs); Open(P.Logs); }, false, "")));

            var engineOut = new StackPanel();
            var engine = Card("Motore", "Controlli eseguiti dal motore stesso.", engineOut,
                Buttons(Btn("Controlla percorsi e configurazione", () =>
                {
                    engineOut.Children.Clear(); engineOut.Children.Add(T("Esecuzione di larp config…", "Muted"));
                    var env = Runner.BuildEnv(Cfg, Options.Load(), null);
                    if (Game.Ok) env["LARP_GAME_DIR"] = Game.Dir;
                    Bg(() => Runner.RunTool(new[] { "config" }, env, 30000), r =>
                    {
                        engineOut.Children.Clear();
                        engineOut.Children.Add(Check(r.code == 0, r.code == 0 ? "Configurazione del motore valida" : "Il motore segnala un problema (codice " + r.code + ")", Regex.Replace(r.output, @"\x1b\[[0-9;]*m", "").Trim()));
                    });
                }, true, "")));

            var export = Card("Report diagnostico", "Un file di testo con sistema, dipendenze, impostazioni e log; i percorsi personali sono sostituiti.",
                Buttons(Btn("Esporta report", () =>
                {
                    Bg(() =>
                    {
                        Directory.CreateDirectory(P.Reports);
                        var hw = Hw ?? Hw.Read();
                        var f = System.IO.Path.Combine(P.Reports, "report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                        File.WriteAllText(f, Diag.Report(hw, Game, Cfg), new UTF8Encoding(true));
                        return f;
                    }, f => { Toast("Report esportato"); Process.Start("explorer.exe", "/select,\"" + f + "\""); });
                }, true, "")));
            return PageOf("Diagnostica e riparazione", "Se il gioco non parte o si chiude da solo, inizia da qui.", DiagSummary(), Card("Sistema", null, sys), Card("Dipendenze", null, deps), Card("Suggerimenti", null, sugg), logCard, engine, export);
        }

        // ---------- IMPOSTAZIONI GENERALI ----------
        UIElement GeneralPage()
        {
            var nvState = T("", "Muted");
            bool hasNv = File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
            Action<string> nv = mode =>
            {
                var ps1 = System.IO.Path.Combine(P.Bin, "nvidia-profile.ps1");
                if (!File.Exists(ps1)) { Error("Script mancante", "bin\\nvidia-profile.ps1 non trovato."); return; }
                var psi = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"" + (mode == "remove" ? " -Remove" : ""))
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = P.Root };
                try
                {
                    var p = Process.Start(psi);
                    Bg(() => { p.WaitForExit(); return p.ExitCode; }, code =>
                    {
                        if (code == 0) { if (mode == "remove") File.Delete(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt")); else File.WriteAllText(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt"), "applied " + DateTime.Now.ToString("s")); }
                        Info("Profilo NVIDIA", code == 0 ? (mode == "remove" ? "Impostazione rimossa." : "Impostazione 0x001abc0f applicata a larp.exe.") : "Il driver ha restituito il codice " + code + ".");
                        Show("general");
                    });
                }
                catch (System.ComponentModel.Win32Exception) { Toast("Operazione annullata: servono i permessi di amministratore"); }
            };
            nvState.Text = !hasNv ? "Driver NVIDIA non presente: non necessario." : File.Exists(System.IO.Path.Combine(P.UserData, "nvidia-profile.txt")) ? "Applicato da questo launcher." : "Non applicato.";
            var profileWas = RenderProfile.Choice(Cfg);
            var behaviour = Card("Generale", null,
                Row("Profilo grafico", "Automatica sceglie in base alla scheda video e all'alimentazione: ora " + RenderProfile.Name(RenderProfile.Resolve(Cfg, out var profileWhy)) + " (" + profileWhy + "). Qualità massima: vetro liquido e animazioni fino a 120 fotogrammi al secondo (ora " + RenderProfile.FrameRate + "). Risparmio risorse: vetro leggero, 60 fotogrammi, letture ogni 2 secondi. La fluidità delle animazioni cambia al prossimo avvio.",
                    Named(Combo(new[] { ("auto", "Automatica"), ("max", "Qualità massima"), ("eco", "Risparmio risorse") }, profileWas, v =>
                    {
                        if (v == profileWas) return;
                        Cfg["graphics_profile"] = v; autoMaterial = null;
                        Log.W("graphics profile chosen " + v);
                        // the glass and the readings change now; the frames a second of the animations at the next start
                        Reload();
                    }), "render-profile", "Profilo grafico")),
                Row("Animazioni", "Transizioni e sfondo animato. Spente: meno uso di CPU e GPU.", Toggle(Cfg.Flag("animations", true), v => { Cfg.SetFlag("animations", v); Motion.Mode = v ? "full" : "none"; })),
                Row("Controlla aggiornamenti all'apertura", "Cerca una nuova versione del pacchetto ogni volta che apri il launcher.", Toggle(Cfg.Flag("update_auto", true), v => Cfg.SetFlag("update_auto", v))),
                Row("Lingua", "Lingua dell'interfaccia del launcher.", T("Italiano", "Body")));
            var nvCard = Advanced("Profilo driver NVIDIA", "Impostazione del driver 0x001abc0f per larp.exe, indicata dagli autori di GIMZZY contro i crash. Richiede i permessi di amministratore; nessuna finestra di console viene mostrata.",
                nvState, Buttons(Btn("Applica", () => nv("apply"), true, ""), Btn("Rimuovi", () => nv("remove"), false)));
            if (!hasNv) nvCard.IsEnabled = false;
            var folders = Advanced("Cartelle e ripristino", "Tutte relative alla cartella del launcher: il pacchetto funziona anche spostato su un altro disco.",
                Row("Pacchetto", P.Root, Btn("Apri", () => Open(P.Root), false, "")),
                Row("Dati utente", "Salvataggi, impostazioni, log, backup", Btn("Apri", () => Open(P.UserData), false, "")),
                Row("Ripristina le impostazioni del launcher", "Percorsi e scelte del launcher tornano ai valori iniziali. Salvataggi e cache restano.", Btn("Ripristina", () => Ask("Ripristinare le impostazioni del launcher?", "Verrà eliminato UserData\\launcher.ini.", ("Ripristina", true, () => { File.Delete(P.LauncherIni); Cfg = new Config(); Game = GameInfo.Detect(Cfg.GameDir, Cfg.GameExe); Show("general"); Toast("Impostazioni ripristinate"); }), ("Annulla", false, null)))));
            return PageOf("Impostazioni del launcher", "Come si comporta il launcher. Le impostazioni del gioco sono nelle altre pagine.", MaterialPane(), behaviour, Wide(nvCard), Wide(folders));
        }

        // ---------- testing aid: render each page to an image ----------
        // A long use of the window, compressed: every page opened in turn, many times; after each round the memory still
        // held once the collector has run. A figure that keeps climbing round after round is a leak.
        public void Soak(string file, int rounds)
        {
            HideSplash();
            var lines = new List<string>();
            Func<string> mem = () =>
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                var pr = Process.GetCurrentProcess(); pr.Refresh();
                return "gestita_mb=" + (GC.GetTotalMemory(true) >> 20) + " privata_mb=" + (pr.PrivateMemorySize64 >> 20) + " working_set_mb=" + (pr.WorkingSet64 >> 20);
            };
            lines.Add("giro 0 " + mem());
            var sw = Stopwatch.StartNew(); int shown = 0;
            var built = new List<(string key, WeakReference page)>();
            for (int r = 1; r <= rounds; r++)
            {
                foreach (var p in Pages)
                {
                    Show(p.key); shown++;
                    if (pageHost.Children.Count > 0) built.Add((p.key, new WeakReference(pageHost.Children[0])));
                    for (var until = DateTime.Now.AddMilliseconds(250); DateTime.Now < until; ) { Pump(); Thread.Sleep(15); }
                }
                var m = mem();
                // pages that were left but are still reachable: anything beyond the one on screen is held by something
                built.RemoveAll(b => !b.page.IsAlive);
                lines.Add("giro " + r + " " + m + " pagine_vive=" + built.Count + (built.Count > 1 ? " (" + string.Join(", ", built.GroupBy(b => b.key).Select(g => g.Key + "×" + g.Count())) + ")" : ""));
            }
            lines.Add("pagine_aperte=" + shown + " ms_per_pagina=" + (sw.ElapsedMilliseconds / Math.Max(1, shown)));
            File.WriteAllLines(file, lines);
        }

        // w x h are screen pixels; scale is Windows' display scaling (1.25 = 125 %): the window is laid out in w/scale x h/scale
        // logical units and drawn at 96 x scale DPI, as WPF does on such a screen. What spills out of the window is listed in
        // layout.txt, one line per page and size.
        public void RenderAll(string outDir, int w, int h, double scale = 1)
        {
            Directory.CreateDirectory(outDir);
            string tag = w + "x" + h + (scale != 1 ? "@" + Math.Round(scale * 100) : "");
            double lw = w / scale, lh = h / scale;
            var root = (FrameworkElement)W.Content;
            viewOverride = null; root.LayoutTransform = Transform.Identity;
            W.Width = lw; W.Height = lh; W.UpdateLayout(); HideSplash();
            // Windows keeps a window within the screen, and says so a moment later. Beyond the screen of the machine that
            // renders, the window stays as large as it can and its content is laid out in the size asked, shrunk by f with a
            // layout transform and drawn back at 1/f: the same pixels a window of that size would show.
            Pump(); W.UpdateLayout();
            double shrink = Math.Min(1, Math.Min(W.ActualWidth / lw, W.ActualHeight / lh));
            if (shrink < .999)
            {
                viewOverride = new Size(lw, lh);
                W.Width = lw * shrink; W.Height = lh * shrink;
                root.LayoutTransform = new ScaleTransform(shrink, shrink);
                Pump(); W.UpdateLayout(); FitChrome();
            }
            File.AppendAllText(System.IO.Path.Combine(outDir, "layout.txt"), tag + " finestra: " + Math.Round(lw) + "x" + Math.Round(lh) + " unità logiche" + (shrink < .999 ? ", disegnata dalla finestra ridotta a " + Math.Round(shrink * 100) + " %" : "") + "\r\n");
            Func<Visual, int, int, System.Windows.Media.Imaging.RenderTargetBitmap> draw = (v, pw, ph) =>
            {
                // the window itself when its content is shrunk, so the shrinking is part of what is drawn
                var b = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96 * scale / shrink, 96 * scale / shrink, PixelFormats.Pbgra32);
                b.Render(shrink < .999 ? W : v); return b;
            };
            var layout = new List<string>();
            foreach (var p in Pages)
            {
                Show(p.key);
                // the page enters with a transition (up to about 0.6 s): pump frames until it has settled, longer for pages that read files
                int settle = p.key == "graphics" || p.key == "home" || p.key == "diag" || p.key == "fixes" || p.key == "saves" || p.key == "input" || p.key == "perf" ? 2000 : 1000;
                // the first page of a size is still in the window's opening (the Home reveals itself in stages): let it finish
                if (p.key == Pages[0].key) settle = 5000;
                for (var until = DateTime.Now.AddMilliseconds(settle); DateTime.Now < until; ) { Pump(); Thread.Sleep(30); }
                Pump();
                var rtb = draw((Visual)W.Content, (int)W.ActualWidth, (int)W.ActualHeight);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = File.Create(System.IO.Path.Combine(outDir, tag + "-" + p.key + ".png"))) enc.Save(f);
                layout.Add(tag + " " + p.key + ": " + Spills(pageHost));
                // the whole scrolling page as well, to check what is below the fold
                var sv = pageHost.Children.OfType<UIElement>().SelectMany(c => new[] { c }.Concat(Descendants(c))).OfType<ScrollViewer>().FirstOrDefault();
                if (scale == 1 && sv != null && sv.Content is FrameworkElement ce && sv.ExtentHeight > sv.ViewportHeight + 4)
                {
                    int fw = (int)Math.Ceiling(ce.ActualWidth), fh = (int)Math.Ceiling(ce.ActualHeight);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x0E, 0x22)), null, new Rect(0, 0, fw, fh));
                        dc.DrawRectangle(new VisualBrush(ce) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, fw, fh));
                    }
                    var full = new System.Windows.Media.Imaging.RenderTargetBitmap(fw, fh, 96, 96, PixelFormats.Pbgra32); full.Render(dv);
                    var enc2 = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc2.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(full));
                    using (var f = File.Create(System.IO.Path.Combine(outDir, w + "x" + h + "-" + p.key + "-full.png"))) enc2.Save(f);
                }
            }
            Action<string> snap = name =>
            {
                Pump(); Thread.Sleep(400); Pump();
                var rb = draw((Visual)W.Content, (int)W.ActualWidth, (int)W.ActualHeight);
                var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rb));
                using (var f = File.Create(System.IO.Path.Combine(outDir, tag + "-" + name + ".png"))) en.Save(f);
            };
            searchBox.Text = "dlss"; RunSearch(); snap("search-dlss");
            searchBox.Text = "salvataggi backup"; RunSearch(); snap("search-salvataggi");
            searchBox.Text = ""; Show("home"); Pump();
            SessionSummary(TimeSpan.FromMinutes(74), 0); snap("dialog-summary"); CloseDialog();
            Note("info", "Prova di rendering delle notifiche", "Testo di prova per controllare l'impaginazione del pannello.", "updates");
            ((Button)W.FindName("BtnNotes")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); snap("notes"); ((Border)W.FindName("NotesPanel")).Visibility = Visibility.Collapsed;
            AskStyled("Arresto forzato", "Prova di rendering della finestra di conferma con testo lungo che deve andare a capo senza essere troncato. Vengono chiusi solo i processi avviati da questo launcher per il gioco.", ("Termina subito", "DangerButton", null), ("Annulla", "BaseButton", null));
            snap("dialog-confirm"); CloseDialog(); Pump();
            File.AppendAllLines(System.IO.Path.Combine(outDir, "layout.txt"), layout);
            viewOverride = null; root.LayoutTransform = Transform.Identity;

        }
        // Lets the window work as it would with nobody touching it: everything queued runs, down to the idle work WPF keeps
        // for when the window is still (stopping at ContextIdle left that work queued for the whole soak, and the pages it
        // refers to looked held when a still window lets them go)
        // The size the pages are laid out for: the window's, or the one being rendered when it is larger than the screen
        Size? viewOverride;
        double WinW => viewOverride?.Width ?? (W.ActualWidth > 0 ? W.ActualWidth : W.Width);
        double WinH => viewOverride?.Height ?? (W.ActualHeight > 0 ? W.ActualHeight : W.Height);

        static IEnumerable<DependencyObject> Ancestors(DependencyObject d, DependencyObject stop)
        {
            for (var p = VisualTreeHelper.GetParent(d); p != null && p != stop; p = VisualTreeHelper.GetParent(p)) yield return p;
        }

        // Visible text and controls of the page that end beyond its right edge (cut off, since pages scroll only down)
        static string Spills(FrameworkElement host)
        {
            var found = new List<string>();
            double right = host.ActualWidth + 1;
            foreach (var fe in new[] { (DependencyObject)host }.Concat(Descendants(host)).OfType<FrameworkElement>())
            {
                if (!(fe is TextBlock || fe is Control) || !fe.IsVisible || fe.ActualWidth < 1) continue;
                // what scrolls sideways on purpose (the sections strip) is not cut off
                if (Ancestors(fe, host).OfType<ScrollViewer>().Any(s => s.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled)) continue;
                Rect r;
                try { r = fe.TransformToAncestor(host).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight)); } catch (InvalidOperationException) { continue; }
                if (r.Right > right && r.Left < host.ActualWidth)
                    found.Add((fe is TextBlock t ? "«" + (t.Text.Length > 40 ? t.Text.Substring(0, 40) + "…" : t.Text) + "»" : fe.GetType().Name) + " +" + Math.Round(r.Right - host.ActualWidth) + " px");
            }
            return found.Count == 0 ? "ok" : found.Count + " fuori dal bordo: " + string.Join("; ", found.Take(6));
        }

        static void Pump()
        {
            for (int i = 0; i < 6; i++)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(40);
            }
        }
    }
}
