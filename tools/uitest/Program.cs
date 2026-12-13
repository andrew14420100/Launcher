// Collaudo dell'interfaccia del launcher installato, su Windows: lo avvia con --uitest contro una copia locale di
// GitHub, lo usa come una persona (mouse, tastiera, UI Automation) e scrive un report con l'esito di ogni scenario,
// le misure di memoria e CPU e una schermata per ogni scenario non riuscito.
//
//   UiTest.exe <cartella del launcher installato> <cartella del report>
//
// Esce con 0 se tutti gli scenari sono riusciti, 1 altrimenti, 2 se non è stato possibile avviare il collaudo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace UiTest
{
    // The launcher's log read from where the last look stopped: every page built, toast, dialog and note of a
    // --uitest run is written there, so a scenario can tell what happened and not only what is on the screen.
    sealed class LogTail
    {
        readonly string file;
        long pos;
        public readonly List<string> Seen = new List<string>();
        public LogTail(string file) { this.file = file; }

        public List<string> Read()
        {
            var fresh = new List<string>();
            try
            {
                if (!File.Exists(file)) return fresh;
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (s.Length < pos) pos = 0;   // rotated
                    s.Position = pos;
                    using (var r = new StreamReader(s, new UTF8Encoding(false)))
                    {
                        var text = r.ReadToEnd();
                        int end = text.LastIndexOf('\n');
                        if (end < 0) return fresh;
                        pos += new UTF8Encoding(false).GetByteCount(text.Substring(0, end + 1));
                        foreach (var l in text.Substring(0, end + 1).Split('\n'))
                        {
                            var line = l.TrimEnd('\r');
                            if (line.Length == 0) continue;
                            var msg = line.Length > 21 ? line.Substring(21) : line;
                            fresh.Add(msg); Seen.Add(msg);
                        }
                    }
                }
            }
            catch (IOException) { }
            return fresh;
        }

        public void Skip() => Read();

        public string WaitFor(Func<string, bool> match, double seconds, string what)
        {
            var until = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < until)
            {
                var hit = Read().FirstOrDefault(match);
                if (hit != null) return hit;
                Thread.Sleep(150);
            }
            throw new UiFailure("Non comparso nel log entro " + seconds + " s: " + what);
        }
    }

    sealed class Sample
    {
        public string When, Work;
        public double WorkingMb, PrivateMb, CpuPct;
        public double UiPct = double.NaN, Frames = double.NaN;   // the interface thread's share of one processor; frames drawn a second
        public int Handles, Threads, Gdi, User;
    }

    static class Program
    {
        public static string Root, Out, Exe, LogFile;
        public static FakeGitHub Hub;
        public static readonly List<(string name, bool ok, string detail, double seconds)> Results = new List<(string, bool, string, double)>();
        public static readonly List<string> Notes = new List<string>();
        public static readonly List<Sample> Samples = new List<Sample>();
        public static Ui U;
        public static LogTail L;

        static int Main(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("uso: UiTest.exe <cartella del launcher> <cartella del report>"); return 2; }
            Root = Path.GetFullPath(args[0]); Out = Path.GetFullPath(args[1]);
            Exe = Path.Combine(Root, "GIMZZY Launcher.exe");
            LogFile = Path.Combine(Root, "UserData", "logs", "launcher.log");
            if (!File.Exists(Exe)) { Console.Error.WriteLine("Launcher non trovato: " + Exe); return 2; }
            var engine = Path.Combine(Root, "bin", "larp.exe");
            if (!File.Exists(engine)) { Console.Error.WriteLine("Motore non trovato: " + engine); return 2; }
            Directory.CreateDirectory(Out);
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

            using (Hub = new FakeGitHub())
            {
                Scenarios.Prepare(Path.Combine(Out, "pacchetti"), engine);
                Console.WriteLine("GitHub di collaudo su " + Hub.Origin);
                try { Scenarios.RunAll(); }
                catch (Exception e) { Results.Add(("Esecuzione del collaudo", false, e.ToString(), 0)); }
                finally { Stop(); }
            }
            Write();
            int failed = Results.Count(r => !r.ok);
            Console.WriteLine(Results.Count - failed + " scenari riusciti, " + failed + " non riusciti");
            return failed == 0 ? 0 : 1;
        }

        // ---------- the launcher process ----------
        public static Process Start(string fxTrial = null)
        {
            L = new LogTail(LogFile); L.Skip();
            var psi = new ProcessStartInfo(Exe, "--uitest " + Hub.Origin) { WorkingDirectory = Root, UseShellExecute = false };
            psi.EnvironmentVariables["GIMZZY_UITEST_FX"] = fxTrial ?? "";
            var p = Process.Start(psi);
            U = new Ui(p);
            var clock = Stopwatch.StartNew();
            var ready = L.WaitFor(l => l.StartsWith("ui ready in "), 90, "«ui ready» (avvio dell'interfaccia)");
            U.Attach(30);
            Notes.Add("Avvio: " + ready + " · finestra pronta per UI Automation dopo " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s");
            U.Maximize();
            DismissStartupDialogs();
            Thread.Sleep(4000);   // the checks the launcher starts after showing the window
            return p;
        }

        // A Windows message box of the launcher (an error it could not show in its own window): its text goes into the
        // report as an error, and it is closed so the next scenarios are not blocked behind it.
        public static List<string> SystemBoxes = new List<string>();
        // A file or folder chooser is closed with Annulla and counted in `choosers`; anything else is a message box.
        public static int Choosers;
        public static void CloseSystemBoxes()
        {
            for (int i = 0; i < 6; i++)
            {
                var box = U.FileDialog();
                if (box == null) return;
                Func<System.Windows.Automation.ControlType, List<System.Windows.Automation.AutomationElement>> all = t => box.FindAll(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, t)).Cast<System.Windows.Automation.AutomationElement>().ToList();
                bool chooser = all(System.Windows.Automation.ControlType.Edit).Count > 0 || all(System.Windows.Automation.ControlType.Tree).Count > 0;
                if (chooser) Choosers++;
                else
                {
                    var text = string.Join(" ", all(System.Windows.Automation.ControlType.Text).Select(t => t.Current.Name).Where(t => !string.IsNullOrWhiteSpace(t)));
                    SystemBoxes.Add(text);
                    Notes.Add("Finestra di messaggio di Windows: " + text);
                }
                var buttons = all(System.Windows.Automation.ControlType.Button);
                var cancel = buttons.FirstOrDefault(b => b.Current.AutomationId == "2") ?? (chooser ? null : buttons.FirstOrDefault());
                if (cancel != null && cancel.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out var p)) ((System.Windows.Automation.InvokePattern)p).Invoke();
                else { try { box.SetFocus(); } catch (Exception) { } System.Windows.Forms.SendKeys.SendWait("{ESC}"); }
                Thread.Sleep(600);
            }
        }

        // A dialog the launcher opens by itself at start (a note, a recovery) is read into the report and closed.
        public static void DismissStartupDialogs()
        {
            CloseSystemBoxes();
            for (int i = 0; i < 4; i++)
            {
                Thread.Sleep(600);
                var t = U.DialogTitle();
                if (t == null) return;
                Notes.Add("Dialogo all'avvio: «" + t + "»");
                var close = U.ById("dialog-GhostButton") ?? U.ById("dialog-BaseButton") ?? U.ById("dialog-PrimaryButton");
                if (close == null) return;
                U.Press(close);
            }
        }

        public static void Stop()
        {
            if (U == null) return;
            try
            {
                U.Proc.Refresh();
                if (!U.Proc.HasExited)
                {
                    try { U.RequestClose(); } catch (Exception) { }
                    if (!U.Proc.WaitForExit(15000))
                    {
                        // a dialog asked to confirm the close: the test leaves nothing running behind it
                        try { var b = U.Button("Chiudi comunque") ?? U.Button("Chiudi il launcher"); if (b != null) U.Press(b); } catch (Exception) { }
                        if (!U.Proc.WaitForExit(10000)) { U.Proc.Kill(); Notes.Add("Il launcher non si è chiuso entro 25 s: terminato dal collaudo."); }
                    }
                }
            }
            catch (Exception e) { Notes.Add("Chiusura: " + e.Message); }
        }

        // ---------- one scenario ----------
        public static void Scenario(string name, Action body)
        {
            Console.WriteLine("» " + name);
            var clock = Stopwatch.StartNew();
            try
            {
                if (U != null) { U.Proc.Refresh(); if (U.Proc.HasExited) throw new UiFailure("Il launcher non è in esecuzione (codice " + U.Proc.ExitCode + ")"); }
                int boxes = SystemBoxes.Count;
                body();
                CloseSystemBoxes();
                if (SystemBoxes.Count > boxes) throw new UiFailure("Finestra di errore di Windows: " + SystemBoxes.Last());
                Errors(name);
                Results.Add((name, true, Detail, clock.Elapsed.TotalSeconds));
                Console.WriteLine("  ok " + Detail);
            }
            catch (Exception e)
            {
                var file = "fallito-" + (Results.Count + 1).ToString("00") + ".png";
                U?.Screenshot(Path.Combine(Out, file));
                var msg = (e is UiFailure ? e.Message : e.GetType().Name + ": " + e.Message) + (Detail.Length > 0 ? " · " + Detail : "") + " · schermata " + file;
                Results.Add((name, false, msg, clock.Elapsed.TotalSeconds));
                Console.WriteLine("  NON RIUSCITO " + msg);
                // a dialog left open would make every next scenario fail for the same reason
                try { CloseSystemBoxes(); } catch (Exception) { }
                try { for (int i = 0; i < 3 && U?.DialogTitle() != null; i++) U.Press(U.ById("dialog-GhostButton") ?? U.ById("dialog-BaseButton") ?? U.ById("dialog-PrimaryButton")); } catch (Exception) { }
            }
            Detail = "";
        }
        public static string Detail = "";
        public static void Say(string what) => Detail += (Detail.Length > 0 ? " · " : "") + what;
        public static void Check(bool ok, string what) { if (!ok) throw new UiFailure(what); }

        // An exception the launcher caught in a page or a button is a failure of the scenario that caused it.
        static void Errors(string name)
        {
            L.Read();
            var bad = L.Seen.Skip(errorsSeen).Where(l => l.StartsWith("ui error") || l.StartsWith("button ") && l.Contains("Exception") || l.StartsWith("unhandled")).ToList();
            errorsSeen = L.Seen.Count;
            if (bad.Count > 0) throw new UiFailure("Errori nel log del launcher: " + string.Join(" | ", bad.Take(3)));
        }
        static int errorsSeen;

        // ---------- measures ----------
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int flags);

        public static Sample Measure(string when, double cpuSeconds = 0)
        {
            var p = U.Proc; p.Refresh();
            double pct = 0;
            L.Read(); int mark = L.Seen.Count;
            string threads = null, where = null; double uiPct = double.NaN, frames = double.NaN;
            if (cpuSeconds > 0)
            {
                var before = ThreadTimes(p);
                var t0 = p.TotalProcessorTime; var c = Stopwatch.StartNew();
                // first half: which threads work; second half: where in the code they are, sampled every few milliseconds
                Thread.Sleep((int)(cpuSeconds * 500));
                var half = ThreadTimes(p);
                var busyIds = half.Where(kv => kv.Value.ms - (before.TryGetValue(kv.Key, out var b0) ? b0.ms : 0) >= c.Elapsed.TotalMilliseconds * .1).Select(kv => kv.Key).ToList();
                where = busyIds.Count > 0 ? WhereBusy(p, busyIds, (int)(cpuSeconds * 500)) : null;
                var rest = (int)(cpuSeconds * 1000 - c.Elapsed.TotalMilliseconds); if (rest > 0) Thread.Sleep(rest);
                p.Refresh();
                pct = (p.TotalProcessorTime - t0).TotalMilliseconds / c.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
                // where the time went: the busiest threads, named by the module they started in (the interface thread by its id)
                var after = ThreadTimes(p);
                var busy = after.Select(kv => (id: kv.Key, ms: kv.Value.ms - (before.TryGetValue(kv.Key, out var b) ? b.ms : 0), where: kv.Value.where))
                    .Where(x => x.ms >= 50).OrderByDescending(x => x.ms).Take(4).ToList();
                int ui = UiThread();
                if (ui > 0 && after.TryGetValue(ui, out var ua)) uiPct = (ua.ms - (before.TryGetValue(ui, out var ub) ? ub.ms : 0)) / c.Elapsed.TotalMilliseconds * 100;
                // frames drawn in the window, from the launcher's own count of what its interface thread ran
                L.Read();
                var fr = L.Seen.Skip(mark).Where(x => x.StartsWith("uitest dispatcher ")).Select(x => System.Text.RegularExpressions.Regex.Match(x, @"fotogrammi ([0-9.]+)/s"))
                    .Where(m => m.Success).Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                if (fr.Count > 0) frames = fr.Average();
                if (busy.Count > 0) threads = string.Join(", ", busy.Select(x => (x.id == UiThread() ? "interfaccia" : x.where) + " " + (x.ms / c.Elapsed.TotalMilliseconds * 100).ToString("0") + "% di un processore"));
            }
            var s = new Sample { When = when, WorkingMb = p.WorkingSet64 / 1048576.0, PrivateMb = p.PrivateMemorySize64 / 1048576.0, CpuPct = pct,
                Handles = p.HandleCount, Threads = p.Threads.Count, Gdi = GetGuiResources(p.Handle, 0), User = GetGuiResources(p.Handle, 1), UiPct = uiPct, Frames = frames };
            L.Read();
            var work = L.Seen.Skip(mark).Where(l => l.StartsWith("uitest bg ") || l.StartsWith("uitest build ")).Select(l => l.Substring(7)).ToList();
            if (cpuSeconds > 0)
            {
                s.Work = work.Count == 0 ? "nessun lavoro in corso" : string.Join(", ", work.Take(8)) + (work.Count > 8 ? " (+" + (work.Count - 8) + ")" : "");
                if (!double.IsNaN(uiPct)) s.Work += " · thread dell'interfaccia " + uiPct.ToString("0.0") + "% di un processore";
                if (!double.IsNaN(frames)) s.Work += " · " + frames.ToString("0.0") + " fotogrammi/s";
                var anim = L.Seen.LastOrDefault(l => l.StartsWith("uitest clocks "));
                if (anim != null) s.Work += " · animazioni attive (" + anim.Substring(14) + ")";
                if (threads != null) s.Work += " · thread: " + threads;
                if (where != null) s.Work += " · codice in esecuzione nei thread impegnati: " + where;
                var disp = L.Seen.LastOrDefault(x => x.StartsWith("uitest dispatcher "));
                if (disp != null) s.Work += " · interfaccia (" + disp.Substring(18) + ")";
            }
            Samples.Add(s);
            return s;
        }

        // the address the thread's own code starts at: Process.Threads gives the loader's common entry point (ntdll) for all
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr OpenThread(int access, bool inherit, int id);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtQueryInformationThread(IntPtr thread, int cls, out IntPtr info, int size, IntPtr returned);
        static long? StartAddress(int id)
        {
            var h = OpenThread(0x0040, false, id);   // THREAD_QUERY_INFORMATION
            if (h == IntPtr.Zero) return null;
            try { return NtQueryInformationThread(h, 9, out var a, IntPtr.Size, IntPtr.Zero) == 0 ? (long)a : (long?)null; }   // ThreadQuerySetWin32StartAddress
            finally { CloseHandle(h); }
        }
        // A small sampling profiler: each busy thread is paused for an instant, its instruction pointer read and the module it
        // falls in counted. Shows whether the time goes to WPF's composition (wpfgfx), Direct3D in software (d3d10warp), UI
        // Automation, the runtime or the launcher's own code.
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SuspendThread(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetThreadContext(IntPtr h, IntPtr context);
        static string WhereBusy(Process p, List<int> ids, int ms)
        {
            List<(long from, long to, string name)> mods;
            try { mods = p.Modules.Cast<ProcessModule>().Select(m => ((long)m.BaseAddress, (long)m.BaseAddress + m.ModuleMemorySize, m.ModuleName)).ToList(); }
            catch (Exception) { return null; }
            var counts = new Dictionary<string, int>(); int total = 0;
            var raw = System.Runtime.InteropServices.Marshal.AllocHGlobal(1232 + 16);
            var ctx = new IntPtr((raw.ToInt64() + 15) & ~15L);   // CONTEXT is 16-byte aligned on x64
            var handles = ids.Select(id => OpenThread(0x0002 | 0x0008 | 0x0040, false, id)).Where(h => h != IntPtr.Zero).ToList();
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < ms)
                {
                    foreach (var h in handles)
                    {
                        if (SuspendThread(h) == uint.MaxValue) continue;
                        try
                        {
                            System.Runtime.InteropServices.Marshal.WriteInt32(ctx, 0x30, 0x100001);   // ContextFlags = CONTEXT_CONTROL
                            if (!GetThreadContext(h, ctx)) continue;
                            long rip = System.Runtime.InteropServices.Marshal.ReadInt64(ctx, 0xF8);
                            var m = mods.FirstOrDefault(x => rip >= x.from && rip < x.to).name ?? "codice generato (JIT)";
                            counts[m] = (counts.TryGetValue(m, out var n) ? n : 0) + 1; total++;
                        }
                        finally { ResumeThread(h); }
                    }
                    Thread.Sleep(3);
                }
            }
            finally { foreach (var h in handles) CloseHandle(h); System.Runtime.InteropServices.Marshal.FreeHGlobal(raw); }
            if (total == 0) return null;
            return string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key + " " + (kv.Value * 100.0 / total).ToString("0") + "%")) + " (" + total + " campioni)";
        }

        static int UiThread()
        {
            var l = L.Seen.LastOrDefault(x => x.StartsWith("uitest ui thread "));
            return l != null && int.TryParse(l.Substring(17), out var id) ? id : -1;
        }
        // thread id -> (processor time in ms, the module its start address falls in)
        static Dictionary<int, (double ms, string where)> ThreadTimes(Process p)
        {
            var r = new Dictionary<int, (double, string)>();
            List<(long from, long to, string name)> mods;
            try { mods = p.Modules.Cast<ProcessModule>().Select(m => ((long)m.BaseAddress, (long)m.BaseAddress + m.ModuleMemorySize, m.ModuleName)).ToList(); }
            catch (Exception) { mods = new List<(long, long, string)>(); }
            p.Refresh();
            foreach (ProcessThread t in p.Threads)
            {
                try
                {
                    long a = StartAddress(t.Id) is long w && w != 0 ? w : (long)t.StartAddress;
                    var m = mods.FirstOrDefault(x => a >= x.from && a < x.to).name ?? "?";
                    r[t.Id] = (t.TotalProcessorTime.TotalMilliseconds, "thread " + t.Id + " (" + m + ")");
                }
                catch (Exception) { }
            }
            return r;
        }

        // ---------- report ----------
        static void Write()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Collaudo dell'interfaccia (UI Automation) · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine("Launcher: " + Exe + " · " + FileVersionInfo.GetVersionInfo(Exe).ProductVersion);
            sb.AppendLine("Schermo: " + System.Windows.Forms.Screen.PrimaryScreen.Bounds.Size + " · processori logici: " + Environment.ProcessorCount);
            sb.AppendLine("Rete: solo la copia locale di GitHub del collaudo (" + Hub.Origin + "); nessun pacchetto di terzi.");
            sb.AppendLine();
            foreach (var r in Results) sb.AppendLine((r.ok ? "OK    " : "FALLITO ") + r.name + " (" + r.seconds.ToString("0.0") + " s)" + (r.detail.Length > 0 ? "\n        " + r.detail : ""));
            sb.AppendLine();
            sb.AppendLine("Memoria, CPU e risorse del processo");
            sb.AppendLine("  momento                                              working set   privata   CPU    handle  thread  GDI  USER");
            foreach (var s in Samples)
                sb.AppendLine("  " + s.When.PadRight(52) + s.WorkingMb.ToString("0.0").PadLeft(9) + " MB" + s.PrivateMb.ToString("0.0").PadLeft(7) + " MB" +
                    (s.CpuPct > 0 || s.When.Contains("inattivo") ? s.CpuPct.ToString("0.00").PadLeft(6) + "%" : "      -") +
                    s.Handles.ToString().PadLeft(8) + s.Threads.ToString().PadLeft(8) + s.Gdi.ToString().PadLeft(5) + s.User.ToString().PadLeft(6) +
                    (s.Work != null ? "\n      nel frattempo: " + s.Work : ""));
            sb.AppendLine();
            sb.AppendLine("Note");
            foreach (var n in Notes) sb.AppendLine("  " + n);
            sb.AppendLine();
            sb.AppendLine("Richieste alla copia di GitHub: " + Hub.Requests.Count);
            File.WriteAllText(Path.Combine(Out, "collaudo-ui.txt"), sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine(sb.ToString());
        }
    }
}
