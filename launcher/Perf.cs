using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using Win32Exception = System.ComponentModel.Win32Exception;

namespace GimzzyLauncher
{
    // What the PC is doing now, read from Windows once a second: processor time, memory in use, the 3D engines of the
    // graphics cards and their dedicated memory. Anything Windows does not expose (temperatures, an old driver without
    // GPU counters) is reported as missing, never guessed.
    public sealed class LiveHw : IDisposable
    {
        public sealed class Sample
        {
            public double Cpu = double.NaN;          // 0..1 of all logical processors
            public long RamUsed, RamTotal;
            public double Gpu = double.NaN;          // 0..1, busiest 3D engine summed per adapter
            public long VramUsed = -1;
            public long GameBytes;                   // working set of the game's processes, when it runs
        }

        public static long WorkingSet(IEnumerable<int> pids)
        {
            long sum = 0;
            foreach (var id in pids)
                try { using (var p = Process.GetProcessById(id)) sum += p.WorkingSet64; }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
            return sum;
        }

        [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
        [StructLayout(LayoutKind.Sequential)]
        sealed class MemoryStatus { public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)); public uint Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus status);

        ulong lastIdle, lastTotal;
        Pdh engines, memory;
        bool noGpuCounters;
        readonly object gate = new object();

        public Sample Read()
        {
            lock (gate)
            {
                var s = new Sample();
                if (GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    ulong total = kernel.Value + user.Value;   // kernel time includes idle time
                    if (lastTotal != 0 && total > lastTotal) s.Cpu = Math.Max(0, Math.Min(1, 1 - (double)(idle.Value - lastIdle) / (total - lastTotal)));
                    lastIdle = idle.Value; lastTotal = total;
                }
                var m = new MemoryStatus();
                if (GlobalMemoryStatusEx(m)) { s.RamTotal = (long)m.TotalPhys; s.RamUsed = (long)(m.TotalPhys - m.AvailPhys); }
                if (!noGpuCounters) ReadGpu(s);
                return s;
            }
        }

        void ReadGpu(Sample s)
        {
            try
            {
                if (engines == null)
                {
                    // one query for every instance of a counter, collected once per reading (as Task Manager does): reading
                    // each instance through its own PerformanceCounter makes Windows rebuild the whole category for every one
                    engines = Pdh.Open(@"\GPU Engine(*engtype_3D)\Utilization Percentage");
                    if (engines == null) { noGpuCounters = true; Log.W("live hardware: GPU engine counters unavailable"); return; }
                    memory = Pdh.Open(@"\GPU Adapter Memory(*)\Dedicated Usage");
                }
                // as Task Manager counts it: each engine is the sum of what every process uses on it, the GPU is its busiest engine
                var perEngine = new Dictionary<string, double>();
                var read = engines.Read();
                if (read == null) return;   // the first collection of a rate: no value yet
                foreach (var kv in read)
                {
                    var engine = Engine(kv.Key);
                    perEngine[engine] = (perEngine.TryGetValue(engine, out var sum) ? sum : 0) + kv.Value;
                }
                // no 3D engine in use is a reading too: nothing draws right now
                s.Gpu = perEngine.Count == 0 ? 0 : Math.Max(0, Math.Min(1, perEngine.Values.Max() / 100));
                long used = -1;
                var mem = memory?.Read();
                if (mem != null) foreach (var v in mem.Values) used = Math.Max(used, (long)v);
                s.VramUsed = used;
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                // counters switched off or broken in this Windows: say so once and stop asking
                Log.W("live hardware: GPU counters unavailable: " + e.Message);
                noGpuCounters = true;
            }
        }

        // pid_1234_luid_0x00000000_0x0000D1E4_phys_0_eng_0_engtype_3D -> luid_0x00000000_0x0000D1E4_phys_0_eng_0_engtype_3D
        internal static string Engine(string instance)
        {
            int i = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            return i < 0 ? instance : instance.Substring(i);
        }

        public void Dispose()
        {
            lock (gate)
            {
                engines?.Dispose(); memory?.Dispose();
                engines = memory = null;
            }
        }
    }

    // A PDH query on one counter path with a wildcard instance (\\GPU Engine(*)\\...): every instance in one collection.
    sealed class Pdh : IDisposable
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr items);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        const uint FmtDouble = 0x00000200, FmtNoCap100 = 0x00008000, MoreData = 0x800007D2;
        IntPtr query, counter;

        public static Pdh Open(string path)
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out var q) != 0) return null;
            if (PdhAddEnglishCounter(q, path, IntPtr.Zero, out var c) != 0) { PdhCloseQuery(q); return null; }
            PdhCollectQueryData(q);   // a rate needs two collections: the first one is the baseline
            return new Pdh { query = q, counter = c };
        }

        // instance name -> value; null while there is no valid value yet (or nothing to read)
        public Dictionary<string, double> Read()
        {
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return null;
            uint bytes = 0;
            uint st = PdhGetFormattedCounterArray(counter, FmtDouble | FmtNoCap100, ref bytes, out var count, IntPtr.Zero);
            if (st != MoreData || bytes == 0) return st == 0 ? new Dictionary<string, double>() : null;
            var buf = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArray(counter, FmtDouble | FmtNoCap100, ref bytes, out count, buf) != 0) return null;
                // PDH_FMT_COUNTERVALUE_ITEM_W: the name, then { DWORD CStatus; double } aligned to 8: 24 bytes an item
                var r = new Dictionary<string, double>();
                for (int i = 0; i < count; i++)
                {
                    var item = buf + i * 24;
                    if (Marshal.ReadInt32(item, 8) > 1) continue;   // PDH_CSTATUS_VALID_DATA or NEW_DATA only
                    var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    if (name != null) r[name] = (r.TryGetValue(name, out var v) ? v : 0) + BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                }
                return r;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public void Dispose() { if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; } }
    }

    public partial class Shell
    {
        static readonly Brush MeterBrush = Frozen("#3FB6F5"), BarBrush = Frozen("#2FD6A0"), TrackBrush = Frozen("#1FFFFFFF");

        // Prestazioni e hardware: four rings for the moment, then the same readings as bars with the names of the parts
        UIElement PerfPage()
        {
            var hw = Hw;
            var gpu = hw?.Main;
            var rings = new Grid();
            var rGpu = PerfRing("Scheda video", gpu?.Name ?? "Rilevamento…");
            var rVram = PerfRing("Memoria video", gpu != null && gpu.Vram > 0 ? "di " + Util.Size(gpu.Vram) : "Dedicata");
            var rCpu = PerfRing("Processore", hw?.Cpu ?? "Rilevamento…");
            var rRam = PerfRing("Memoria", "di " + Util.Size(hw?.Ram ?? 0));
            var ringList = new[] { rGpu, rVram, rCpu, rRam };
            foreach (var r in ringList) rings.Children.Add(r.root);
            // four in a row when the page is wide, as in the design; two by two otherwise
            int laid = 0;
            Action<double> layRings = w =>
            {
                int cols = w >= 920 ? 4 : 2; if (cols == laid) return; laid = cols;
                rings.ColumnDefinitions.Clear(); rings.RowDefinitions.Clear();
                for (int i = 0; i < cols; i++) rings.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < 4 / cols; i++) rings.RowDefinitions.Add(new RowDefinition());
                for (int i = 0; i < 4; i++) { Grid.SetColumn(ringList[i].root, i % cols); Grid.SetRow(ringList[i].root, i / cols); }
            };
            layRings(0);
            rings.SizeChanged += (s, e) => layRings(e.NewSize.Width);

            var now = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink2 };
            var note = new TextBlock { FontSize = 12.5, Foreground = Ink3, HorizontalAlignment = HorizontalAlignment.Right, Text = "Letture di Windows · ogni secondo" };
            var head = new Grid { Margin = new Thickness(0, 0, 0, 10) }; head.Children.Add(now); head.Children.Add(note);
            var missing = new TextBlock { FontSize = 12.5, Foreground = Ink3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed,
                Text = "Questo Windows non espone l'uso della scheda video: i valori della GPU compaiono con Windows 10 1709 o successivo e un driver WDDM 2.0." };
            var top = new StackPanel(); top.Children.Add(head); top.Children.Add(rings); top.Children.Add(missing); top.Children.Add(BenchChart());
            var topPane = Wide(new Pane(this, Mat.Lg, 26, LensSpec.Ready, .56) { Padding = new Thickness(22, 18, 22, 18), Child = top, Margin = new Thickness(0, 0, 0, 16) });

            var bGpu = PerfBar(); var bVram = PerfBar(); var bCpu = PerfBar(); var bRam = PerfBar();
            var bFps = PerfBar(); var bGame = PerfBar();
            var fpsRow = Row("Fotogrammi al secondo", "Riportati dal motore nel suo log, rispetto al limite impostato", bFps.root);
            var gameRow = Row("Memoria del gioco", "Tutti i processi della sessione", bGame.root);
            fpsRow.Visibility = gameRow.Visibility = Visibility.Collapsed;
            var detail = Card("Adesso", "Uso di ogni componente in questo momento",
                fpsRow, gameRow,
                Row("Scheda video", gpu == null ? null : gpu.Name + (gpu.Driver != null ? " · driver " + gpu.Driver : ""), bGpu.root),
                Row("Memoria video", gpu != null && gpu.Vram > 0 ? Util.Size(gpu.Vram) + " dedicati" : null, bVram.root),
                Row("Processore", hw == null ? null : hw.Cpu + " · " + hw.Cores + " core, " + hw.Threads + " thread", bCpu.root),
                Row("Memoria di sistema", hw == null ? null : Util.Size(hw.Ram), bRam.root));

            var live = new LiveHw(); bool busy = false;
            // the GPU's temperature from its driver (NVIDIA); the processor's is not readable without a kernel driver
            var smi = gpu?.Vendor == "NVIDIA" ? new NvidiaSmi() : null;
            string gpuPart = rGpu.part.Text;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(Eco ? 2 : 1) };
            Action<LiveHw.Sample> show = s =>
            {
                bool playing = Run.Running;
                now.Text = playing ? (Run.Fps > 0 ? "In gioco · " + Math.Round(Run.Fps) + " FPS" : "In gioco") : "A riposo";
                var t = smi?.Temperature;
                rGpu.part.Text = t != null ? gpuPart + " · " + t + " °C" : gpuPart;
                fpsRow.Visibility = gameRow.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
                if (playing)
                {
                    double cap = double.TryParse(Options.Get("frame_rate"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c) ? c : 60;
                    bFps.set(Run.Fps > 0 ? Run.Fps / cap : double.NaN, Run.Fps > 0 ? Math.Round(Run.Fps) + " FPS" : "—");
                    bGame.set(s.RamTotal > 0 && s.GameBytes > 0 ? (double)s.GameBytes / s.RamTotal : double.NaN, s.GameBytes > 0 ? Util.Size(s.GameBytes) : "—");
                }
                string Pct(double v) => double.IsNaN(v) ? "—" : Math.Round(v * 100) + "%";
                rCpu.set(s.Cpu, Pct(s.Cpu)); bCpu.set(s.Cpu, Pct(s.Cpu));
                double ram = s.RamTotal > 0 ? (double)s.RamUsed / s.RamTotal : double.NaN;
                string ramText = s.RamTotal > 0 ? Gb(s.RamUsed) : "—";
                rRam.set(ram, ramText); bRam.set(ram, s.RamTotal > 0 ? Util.Size(s.RamUsed) : "—");
                rGpu.set(s.Gpu, Pct(s.Gpu)); bGpu.set(s.Gpu, Pct(s.Gpu));
                long vt = gpu?.Vram ?? 0;
                double vram = s.VramUsed >= 0 && vt > 0 ? Math.Min(1, (double)s.VramUsed / vt) : double.NaN;
                rVram.set(vram, s.VramUsed >= 0 ? Gb(s.VramUsed) : "—"); bVram.set(vram, s.VramUsed >= 0 ? Util.Size(s.VramUsed) : "—");
                missing.Visibility = double.IsNaN(s.Gpu) && !double.IsNaN(s.Cpu) ? Visibility.Visible : Visibility.Collapsed;
            };
            timer.Tick += (s, e) =>
            {
                if (busy || W.WindowState == WindowState.Minimized || !W.IsVisible) return;   // nothing to show: nothing read
                busy = true;
                var pids = Run.Running ? Run.TreePids() : null;
                Task.Run(() => { var r = live.Read(); if (pids != null) r.GameBytes = LiveHw.WorkingSet(pids); return r; }).ContinueWith(t => { busy = false; if (t.Status == TaskStatus.RanToCompletion && timer.IsEnabled) show(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
            };
            var page = PageOf("Prestazioni e hardware", "Cosa sta facendo il PC. I valori si aggiornano " + (Eco ? "ogni 2 secondi" : "ogni secondo") + ", anche mentre il gioco è aperto.", topPane, detail, BenchCard(), BoosterCard(), EngineCard());
            // readings only while the page is on screen: leaving it stops the timer, the counters and nvidia-smi
            if (page is FrameworkElement fe)
            {
                fe.Loaded += (s, e) => { if (!timer.IsEnabled && !Trial("perfpause")) { timer.Start(); smi?.Start(); Task.Run(() => live.Read()); } };
                fe.Unloaded += (s, e) => { timer.Stop(); smi?.Dispose(); Task.Run(() => live.Dispose()); };
            }
            return page;
        }

        static string Gb(long bytes) { return (bytes / 1073741824.0).ToString(bytes >= 10L * 1073741824 ? "0" : "0.0", System.Globalization.CultureInfo.GetCultureInfo("it-IT")); }

        // .ring: 78 px, a 6 px track and the reading as an arc from the top, the value in the middle, name and part beside it
        (FrameworkElement root, Action<double, string> set, TextBlock part) PerfRing(string name, string part)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 16, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            const double size = 78, th = 6, rad = (size - th) / 2;
            var box = new Grid { Width = size, Height = size };
            box.Children.Add(new Ellipse { Stroke = TrackBrush, StrokeThickness = th, Margin = new Thickness(0) });
            var fig = new PathFigure { StartPoint = new Point(size / 2, th / 2), IsClosed = false };
            var arcSeg = new ArcSegment { Size = new Size(rad, rad), SweepDirection = SweepDirection.Clockwise };
            fig.Segments.Add(arcSeg);
            var arc = new Path { Data = new PathGeometry { Figures = { fig } }, Stroke = MeterBrush, StrokeThickness = th, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = .6, Color = Hex("#3FB6F5") } };
            box.Children.Add(arc);
            var value = new TextBlock { FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = "—" };
            box.Children.Add(value);
            g.Children.Add(box);
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            tx.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink });
            var partText = new TextBlock { Text = part, FontSize = 12.5, Foreground = Ink2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            tx.Children.Add(partText);
            Grid.SetColumn(tx, 1); g.Children.Add(tx);
            double shownArc = -1;   // nothing shown yet: the first reading always draws
            Action<double, string> set = (v, text) =>
            {
                value.Text = text;
                if (v.Equals(shownArc) || !double.IsNaN(v) && !double.IsNaN(shownArc) && Math.Abs(v - shownArc) < .002) return;   // under a fifth of a degree: the same arc
                shownArc = v;
                arc.Visibility = double.IsNaN(v) || v <= 0.001 ? Visibility.Collapsed : Visibility.Visible;
                if (double.IsNaN(v)) return;
                double a = Math.Min(.9999, Math.Max(0, v)) * 2 * Math.PI;
                arcSeg.Point = new Point(size / 2 + rad * Math.Sin(a), size / 2 - rad * Math.Cos(a));
                arcSeg.IsLargeArc = a > Math.PI;
            };
            return (g, set, partText);
        }

        // a 180 px bar with its value before it
        (FrameworkElement root, Action<double, string> set) PerfBar()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var text = new TextBlock { Text = "—", FontSize = 13, Foreground = Ink2, MinWidth = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            // the fill is a full-width rounded bar sliding in from the left under the track's rounded clip: a transform only
            // redraws, where animating its width or its clip (InvalidateVisual) would lay the page out again on every frame
            var track = new Border { Width = 180, Height = 8, CornerRadius = new CornerRadius(4), Background = TrackBrush, VerticalAlignment = VerticalAlignment.Center,
                Clip = new RectangleGeometry(new Rect(0, 0, 180, 8), 4, 4) };
            var shift = new TranslateTransform(-180, 0);
            var fill = new Border { Width = 180, CornerRadius = new CornerRadius(4), Background = BarBrush, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = shift };
            track.Child = fill;
            sp.Children.Add(text); sp.Children.Add(track);
            double shown = 0;
            Action<double, string> set = (v, t) =>
            {
                text.Text = t;
                double w = double.IsNaN(v) ? 0 : 180 * Math.Min(1, Math.Max(0, v));
                if (Math.Abs(w - shown) < .5) return;   // the same reading: nothing moves, nothing is drawn
                shown = w;
                if (Motion.Still) { shift.BeginAnimation(TranslateTransform.XProperty, null); shift.X = w - 180; }
                else shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(w - 180, Motion.Ms(400)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            };
            return (sp, set);
        }
    }
}
