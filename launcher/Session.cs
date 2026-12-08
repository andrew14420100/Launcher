// GIMZZY Launcher (unofficial) - the game's session: live states, the engine's whole process tree, safe stop.
// The safe stop asks the game window to close (the same as its X button): the engine runs the title's own suspend
// routines (the game saves), writes the shader pipeline cache and ends. Forcing the end is never the default: it is a
// separate action, confirmed by the user, and it only ever touches the processes this launcher started (a job object).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GimzzyLauncher
{
    public enum RunState { Ready, Starting, Compiling, Running, Stopping, Stopped, Error }

    public partial class Runner
    {
        public RunState State { get; private set; } = RunState.Ready;
        public string StateDetail { get; private set; } = "";
        public int PipeTotal { get; private set; }          // pipelines queued at the start (from earlier runs)
        public int PipeLeft { get; private set; } = -1;     // pipelines still being made, -1 not known
        public double Fps { get; private set; } = -1;
        public bool NotResponding { get; private set; }     // asked to close, still open after a long wait
        public string Residual { get; private set; }        // after the end: processes left, null when none
        public string WritesNote { get; private set; }      // after the end: what was checked on disk
        public DateTime StateSince { get; private set; } = DateTime.Now;
        public event Action StateChanged;                   // raised on any thread
        public event Action<double> FpsReported;            // each frame rate the engine writes to its log, on its reader thread

        public bool Running { get { var s = State; return s == RunState.Starting || s == RunState.Compiling || s == RunState.Running || s == RunState.Stopping; } }
        public bool Stopping => State == RunState.Stopping;

        volatile bool stopAsked, forced, finished;
        Action<int> closeLog;
        string cacheDir;
        IntPtr job = IntPtr.Zero;
        readonly object gate = new object();

        void BeginSession(string cache)
        {
            stopAsked = forced = finished = false; NotResponding = false; Residual = null; WritesNote = null;
            PipeTotal = 0; PipeLeft = -1; Fps = -1; cacheDir = cache;
            SetState(RunState.Starting, "Avvio del motore");
        }

        void SetState(RunState s, string detail)
        {
            bool changed;
            lock (gate) { changed = s != State || (detail ?? "") != StateDetail; if (s != State) StateSince = DateTime.Now; State = s; StateDetail = detail ?? ""; }
            if (!changed) return;
            Log.W("session: " + s + (string.IsNullOrEmpty(detail) ? "" : " - " + detail));
            try { StateChanged?.Invoke(); } catch (Exception e) { Log.W("session event: " + e.Message); }
        }
        // Back to "ready" once the end has been shown.
        public void Acknowledge() { if (State == RunState.Stopped || State == RunState.Error) SetState(RunState.Ready, ""); }

        public bool Forced => forced;
        // The label for the state now: a forced stop is not called a safe one.
        public string LabelNow(RunState s) { return s == RunState.Stopping && forced ? "Arresto forzato in corso" : Label(s); }
        public static string Label(RunState s)
        {
            switch (s)
            {
                case RunState.Starting: return "Avvio in corso";
                case RunState.Compiling: return "Compilazione shader";
                case RunState.Running: return "In esecuzione";
                case RunState.Stopping: return "Chiusura sicura in corso";
                case RunState.Stopped: return "Gioco arrestato";
                case RunState.Error: return "Errore di esecuzione";
                default: return "Pronto per giocare";
            }
        }

        // ---------- states read from the engine's log ----------
        static readonly Regex Ansi = new Regex(@"\x1b\[[0-9;]*m", RegexOptions.Compiled);
        static readonly Regex Queued = new Regex(@"pipelines: those of the title's creations in earlier runs are queued listed=\d+ queued=(\d+)", RegexOptions.Compiled);
        static readonly Regex BeingMade = new Regex(@"\((\d+) being made\)", RegexOptions.Compiled);
        static readonly Regex FpsRe = new Regex(@"larp_gpu::host: ([\d.]+) fps,", RegexOptions.Compiled);
        public string CompileText()
        {
            int left = PipeLeft, total = PipeTotal;
            if (left < 0) return "Preparazione degli shader";
            if (total > 0 && left <= total) return "Shader: " + (total - left).ToString("N0") + " di " + total.ToString("N0");
            return left.ToString("N0") + " shader in compilazione";
        }
        public double CompileProgress { get { int left = PipeLeft, total = PipeTotal; return total > 0 && left >= 0 && left <= total ? 1.0 - (double)left / total : -1; } }

        public void OnLine(string raw)
        {
            if (finished) return;
            var l = Ansi.Replace(raw, "");
            Match m;
            if (l.Contains("lifecycle: title: suspending")) { SetState(RunState.Stopping, "Il gioco salva i progressi"); return; }
            if (l.Contains("lifecycle: title: ending")) { SetState(RunState.Stopping, "Scrittura della cache shader e chiusura del motore"); return; }
            if (State == RunState.Stopping) return;
            if ((m = Queued.Match(l)).Success)
            {
                PipeTotal = int.Parse(m.Groups[1].Value); PipeLeft = PipeTotal;
                if (PipeTotal > 0) SetState(RunState.Compiling, CompileText());
                return;
            }
            if (l.Contains("pipelines: every queued one is made")) { PipeLeft = 0; SetState(RunState.Running, ""); return; }
            if ((m = FpsRe.Match(l)).Success)
            {
                double f; if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) { Fps = f; try { FpsReported?.Invoke(f); } catch (Exception e) { Log.W("fps listener: " + e.Message); } }
                var b = BeingMade.Match(l); if (b.Success) PipeLeft = int.Parse(b.Groups[1].Value);
                if (PipeLeft > 0) { if (State != RunState.Compiling) SetState(RunState.Compiling, CompileText()); }
                else SetState(RunState.Running, "");
            }
        }

        // ---------- the process tree ----------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int cls, IntPtr info, int length, IntPtr returned);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        // Every process the engine starts belongs to the session (no limit on its life: closing the launcher leaves the game running).
        void Track(Process p)
        {
            try
            {
                if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
                job = CreateJobObject(IntPtr.Zero, null);
                if (job != IntPtr.Zero && !AssignProcessToJobObject(job, p.Handle)) { Log.W("session: job not assigned (" + Marshal.GetLastWin32Error() + "), the main process only is followed"); CloseHandle(job); job = IntPtr.Zero; }
            }
            catch (Exception e) { Log.W("session job: " + e.Message); job = IntPtr.Zero; }
        }
        // Ids of the session's live processes.
        public List<int> TreePids()
        {
            var l = new List<int>();
            if (job != IntPtr.Zero)
            {
                int cap = 512, size = 8 + cap * IntPtr.Size;
                var buf = Marshal.AllocHGlobal(size);
                try
                {
                    if (QueryInformationJobObject(job, 3, buf, size, IntPtr.Zero))
                    {
                        int n = Marshal.ReadInt32(buf, 4);
                        for (int i = 0; i < Math.Min(n, cap); i++) l.Add((int)(long)Marshal.ReadIntPtr(buf, 8 + i * IntPtr.Size));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                return l;
            }
            try { if (Proc != null && !Proc.HasExited) l.Add(Proc.Id); } catch { }
            return l;
        }
        public string TreeText()
        {
            var parts = new List<string>();
            foreach (var id in TreePids()) try { using (var p = Process.GetProcessById(id)) parts.Add(p.ProcessName + ".exe (" + id + ")"); } catch { }
            return parts.Count == 0 ? "nessun processo" : string.Join(", ", parts);
        }
        public long TreeMemory()
        {
            long sum = 0;
            foreach (var id in TreePids()) try { using (var p = Process.GetProcessById(id)) sum += p.WorkingSet64; } catch { }
            return sum;
        }

        // A launcher opened while the game runs takes the session over (its states start at "in esecuzione").
        public bool AttachExisting()
        {
            if (Running) return true;
            foreach (var p in Process.GetProcessesByName("larp"))
            {
                try
                {
                    if (!string.Equals(Path.GetFullPath(p.MainModule.FileName), Path.GetFullPath(P.Larp), StringComparison.OrdinalIgnoreCase)) continue;
                    BeginSession(null);
                    p.EnableRaisingEvents = true; p.Exited += (s, e) => OnMainExit(p);
                    Proc = p; Started = p.StartTime; closeLog = null;
                    Track(p);
                    SetState(RunState.Running, "Sessione avviata prima dell'apertura del launcher");
                    Log.W("session: attached to the running engine, pid " + p.Id);
                    if (p.HasExited) OnMainExit(p);
                    return true;
                }
                catch { }
            }
            return false;
        }

        // ---------- the game's windows ----------
        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc f, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        public List<IntPtr> GameWindows()
        {
            var pids = new HashSet<int>(TreePids()); var list = new List<IntPtr>();
            if (pids.Count == 0) return list;
            EnumWindows((h, l) =>
            {
                int pid; GetWindowThreadProcessId(h, out pid);
                if (pids.Contains(pid) && IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero)
                {
                    var sb = new StringBuilder(256); GetClassName(h, sb, 256);
                    var c = sb.ToString();
                    if (c != "ConsoleWindowClass" && c != "PseudoConsoleWindow" && !c.StartsWith("IME")) list.Add(h);
                }
                return true;
            }, IntPtr.Zero);
            return list;
        }

        // ---------- safe stop ----------
        public static readonly TimeSpan NoAnswerAfter = TimeSpan.FromSeconds(60);
        // Asks the game to close itself. Returns at once; the states follow what happens.
        public void RequestStop()
        {
            if (!Running || stopAsked) return;
            stopAsked = true; NotResponding = false;
            SetState(RunState.Stopping, "Richiesta di chiusura inviata al gioco");
            var t = new Thread(() =>
            {
                var asked = DateTime.Now; bool sent = false;
                while (!finished)
                {
                    if (!sent)
                    {
                        var wins = GameWindows();
                        if (wins.Count > 0)
                        {
                            foreach (var h in wins) PostMessage(h, 0x0112, (IntPtr)0xF060, IntPtr.Zero); // WM_SYSCOMMAND, SC_CLOSE: the window's own close
                            sent = true; asked = DateTime.Now;
                            Log.W("session: safe close sent to " + wins.Count + " window(s)");
                            SetState(RunState.Stopping, "Il gioco salva i progressi e chiude il motore");
                        }
                        else if (State == RunState.Stopping && StateDetail.StartsWith("Richiesta") && (DateTime.Now - asked).TotalSeconds > 3)
                            SetState(RunState.Stopping, "In attesa che la finestra del gioco sia pronta per chiuderla");
                    }
                    if (sent && !NotResponding && DateTime.Now - asked > NoAnswerAfter)
                    {
                        NotResponding = true;
                        Log.W("session: no answer to the close after " + NoAnswerAfter.TotalSeconds + " s");
                        SetState(RunState.Stopping, "Il gioco non ha ancora terminato la chiusura: puoi attendere oppure usare l'arresto forzato");
                    }
                    Thread.Sleep(400);
                }
            }) { IsBackground = true, Name = "safe stop" };
            t.Start();
        }
        // The emergency end: only this session's processes, never anything else.
        public void ForceStop()
        {
            if (!Running) return;
            forced = true; stopAsked = true;
            SetState(RunState.Stopping, "termino i processi avviati per il gioco");
            Log.W("session: forced stop of " + TreeText());
            bool ok = false;
            if (job != IntPtr.Zero) ok = TerminateJobObject(job, 1);
            if (!ok) try { if (Proc != null && !Proc.HasExited) Proc.Kill(); } catch (Exception e) { Log.W("force: " + e.Message); }
        }

        // ---------- the end ----------
        void OnMainExit(Process p)
        {
            var t = new Thread(() =>
            {
                try
                {
                    var waited = DateTime.Now;
                    while (true)
                    {
                        var rest = TreePids().Where(id => id != p.Id).ToList();
                        if (rest.Count == 0) break;
                        // the engine starting itself again keeps the session going, now with the new process
                        if (!stopAsked)
                        {
                            foreach (var id in rest)
                            {
                                Process n = null; try { n = Process.GetProcessById(id); } catch { }
                                if (n == null) continue;
                                bool larp = false; try { larp = n.ProcessName.Equals("larp", StringComparison.OrdinalIgnoreCase); } catch { }
                                if (!larp) { n.Dispose(); continue; }
                                Proc = n; n.EnableRaisingEvents = true; n.Exited += (s, e) => OnMainExit(n);
                                Log.W("session: the engine started itself again, pid " + n.Id);
                                if (n.HasExited) continue;
                                return;
                            }
                        }
                        if ((DateTime.Now - waited).TotalSeconds > 20) break; // helpers that do not end are reported below
                        Thread.Sleep(250);
                    }
                    Finish(p);
                }
                catch (Exception e) { Log.W("session end: " + e); Finish(p); }
            }) { IsBackground = true, Name = "session end" };
            t.Start();
        }
        void Finish(Process p)
        {
            if (finished) return; finished = true;
            int code = -1; try { code = p.ExitCode; } catch { }
            var dur = DateTime.Now - Started;
            closeLog?.Invoke(code);
            // nothing of the session left, and no engine of this package outside it
            var left = TreePids().Where(id => id != p.Id).ToList();
            var names = new List<string>();
            foreach (var id in left) try { using (var x = Process.GetProcessById(id)) names.Add(x.ProcessName + ".exe (" + id + ")"); } catch { }
            foreach (var x in Process.GetProcessesByName("larp"))
                try { if (x.Id != p.Id && string.Equals(Path.GetFullPath(x.MainModule.FileName), Path.GetFullPath(P.Larp), StringComparison.OrdinalIgnoreCase) && !left.Contains(x.Id)) names.Add("larp.exe (" + x.Id + ")"); } catch { }
            Residual = names.Count == 0 ? null : string.Join(", ", names);
            residualIds = new List<(int, DateTime)>();
            foreach (var n in names) { var m = Regex.Match(n, @"\((\d+)\)$"); if (m.Success) try { using (var x = Process.GetProcessById(int.Parse(m.Groups[1].Value))) residualIds.Add((x.Id, x.StartTime)); } catch { } }
            WritesNote = WaitWrites(new[] { cacheDir, P.Data });
            if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
            Log.W("engine exited " + code + " after " + dur + (forced ? " (forced)" : stopAsked ? " (closed from the launcher)" : "") + "; residual: " + (Residual ?? "none") + "; " + WritesNote);
            string problem = forced || stopAsked ? null : Analyze(code, dur);
            if (forced) SetState(RunState.Stopped, "Arresto forzato completato: i progressi non salvati potrebbero essere andati persi");
            else if (problem != null) SetState(RunState.Error, problem.Split('\n')[0].Trim());
            else SetState(RunState.Stopped, Residual == null ? "Chiusura completata: nessun processo residuo, memoria liberata" : "Chiuso, ma restano processi: " + Residual);
            Exited?.Invoke(code, dur, problem);
        }
        List<(int id, DateTime start)> residualIds = new List<(int, DateTime)>();
        // Ends what the session left (the same processes seen at its end, never another one that took their id).
        public int KillResidual()
        {
            int n = 0;
            foreach (var r in residualIds)
                try { using (var x = Process.GetProcessById(r.id)) if (x.StartTime == r.start && !x.HasExited) { x.Kill(); x.WaitForExit(5000); n++; } } catch { }
            Log.W("session: residual processes ended: " + n);
            residualIds.Clear(); Residual = null;
            return n;
        }
        // The engine's files are complete once nothing holds them open: the newest ones are checked (a few seconds at most).
        static string WaitWrites(IEnumerable<string> dirs)
        {
            var files = new List<string>();
            foreach (var d in dirs.Where(x => !string.IsNullOrEmpty(x) && Directory.Exists(x)))
                try { files.AddRange(new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.LastWriteTime > DateTime.Now.AddMinutes(-3)).OrderByDescending(f => f.LastWriteTime).Take(200).Select(f => f.FullName)); } catch { }
            var until = DateTime.Now.AddSeconds(10); int busy = 0;
            foreach (var f in files)
            {
                while (true)
                {
                    try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) { } break; }
                    catch (FileNotFoundException) { break; }
                    catch (DirectoryNotFoundException) { break; }
                    catch (UnauthorizedAccessException) { break; }
                    catch (IOException) { if (DateTime.Now > until) { busy++; break; } Thread.Sleep(200); }
                }
            }
            return files.Count == 0 ? "nessun file scritto di recente" : busy == 0 ? "scritture su disco completate (" + files.Count + " file recenti verificati)" : busy + " file ancora aperti da un altro programma";
        }
    }
}
