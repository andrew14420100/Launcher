using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GimzzyLauncher
{
    // Game Booster: changes that last as long as the game, every one undone when it ends. The power plan is switched with
    // the same API as the Control Panel (no administrator rights); the plan in use before is written down first, so a
    // launcher closed or crashed mid-session puts it back at its next start.
    public static class Booster
    {
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);

        public static readonly Guid HighPerformance = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid Ultimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        public static Guid? Active()
        {
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return null;
                try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { LocalFree(p); }
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return null; }
        }
        static bool Exists(Guid g)
        {
            try { uint size = 0; return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) == 0 && size > 0; }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
        }
        // the plan the booster would use on this PC: Ultimate Performance where it was added, else High performance;
        // many laptops (Modern Standby) offer only Balanced, and then there is nothing to switch to
        public static Guid? Target() { return Exists(Ultimate) ? Ultimate : Exists(HighPerformance) ? HighPerformance : (Guid?)null; }
        public static string TargetName() { var t = Target(); return t == Ultimate ? "Prestazioni ottimali" : t == HighPerformance ? "Prestazioni elevate" : null; }

        static bool Set(Guid g) { try { return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; } catch (Exception e) { Log.W("booster: power plan: " + e.Message); return false; } }

        // At the start of a session: switch, noting the plan to go back to. Returns what was done, for the log.
        public static string Begin(Config cfg, bool keepLauncherOpen)
        {
            var done = new List<string>();
            if (cfg.Flag("boost_power", true) && keepLauncherOpen)
            {
                var now = Active(); var target = Target();
                if (now != null && target != null && now.Value != target.Value)
                {
                    cfg["boost_power_restore"] = now.Value.ToString();   // written before switching: the way back survives a crash
                    if (Set(target.Value)) done.Add("piano energetico " + TargetName());
                    else cfg["boost_power_restore"] = "";
                }
            }
            return string.Join(", ", done);
        }
        // the game's processes run above normal priority: set once the engine has started, and gone with them
        public static void Prioritise(IEnumerable<int> pids)
        {
            foreach (var id in pids)
                try { using (var p = Process.GetProcessById(id)) if (p.PriorityClass == ProcessPriorityClass.Normal) p.PriorityClass = ProcessPriorityClass.AboveNormal; }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
        }
        // At the end of a session, and at every start of the launcher: the plan noted before goes back, unless the user
        // chose another one meanwhile.
        public static string End(Config cfg)
        {
            var back = cfg["boost_power_restore", ""];
            if (string.IsNullOrEmpty(back) || !Guid.TryParse(back, out var g)) return null;
            cfg["boost_power_restore"] = "";
            var now = Active();
            if (now != null && now.Value != HighPerformance && now.Value != Ultimate) return "piano energetico lasciato com'è: è stato cambiato durante la sessione";
            return Set(g) ? "piano energetico precedente ripristinato" : "piano energetico precedente non ripristinabile";
        }
    }

    public static class Bench
    {
        public const int Seconds = 90;
        static string File => Path.Combine(P.Data, "benchmark.tsv");
        public static List<BenchResult> History()
        {
            try { return System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File).Select(BenchResult.Parse).Where(r => r != null).ToList() : new List<BenchResult>(); }
            catch (IOException e) { Log.W("benchmark history: " + e.Message); return new List<BenchResult>(); }
        }
        public static void Add(BenchResult r)
        {
            Directory.CreateDirectory(P.Data);
            var all = History(); var keep = all.Skip(Math.Max(0, all.Count - 49)).Select(x => x.Line()).ToList(); keep.Add(r.Line());
            System.IO.File.WriteAllLines(File, keep, new UTF8Encoding(false));
        }
    }

    // GPU temperature where the driver tells it without extra software: nvidia-smi ships with every NVIDIA driver. It runs
    // as one quiet process that prints a line a second, and only while a page that shows the reading is open.
    public sealed class NvidiaSmi : IDisposable
    {
        Process proc; volatile int temp = int.MinValue;
        public int? Temperature => temp == int.MinValue ? (int?)null : temp;
        public static string Path
        {
            get
            {
                var p = System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
                if (System.IO.File.Exists(p)) return p;
                p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe");
                return System.IO.File.Exists(p) ? p : null;
            }
        }
        public bool Start()
        {
            var exe = Path; if (exe == null) return false;
            try
            {
                proc = new Process { StartInfo = new ProcessStartInfo(exe, "--query-gpu=temperature.gpu --format=csv,noheader,nounits -lms 1000")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }, EnableRaisingEvents = true };
                proc.OutputDataReceived += (s, e) =>
                {
                    // one line per GPU: the hottest one counts
                    if (e.Data != null && int.TryParse(e.Data.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) && t > 0 && t < 130) temp = t;
                };
                proc.Start(); proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
                return true;
            }
            catch (Exception e) { Log.W("nvidia-smi: " + e.Message); proc = null; return false; }
        }
        public void Dispose()
        {
            var p = proc; proc = null; if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
    }
}
