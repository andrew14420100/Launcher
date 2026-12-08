// GIMZZY Launcher (unofficial) - files held open by another program (the game, an antivirus scan, Explorer, an editor):
// short waits and retries, then a plain explanation that names the file and, on Windows, the program that holds it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace GimzzyLauncher.Packaging
{
    public sealed class FileHeldException : IOException
    {
        public readonly string File;
        public readonly List<string> Holders;
        public FileHeldException(string file, List<string> holders, Exception inner)
            : base("File in uso: " + file + (holders.Count > 0 ? " (" + string.Join(", ", holders) + ")" : ""), inner) { File = file; Holders = holders; }

        // "«bin\version.ini» è aperto da Microsoft Defender": the file relative to the port, the program if Windows can say.
        public string Describe(string root)
        {
            var shown = File;
            if (root != null && File.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                shown = File.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1);
            return "«" + shown + "» è aperto da " + (Holders.Count > 0 ? string.Join(", ", Holders) : "un altro programma (il gioco, l'antivirus o una finestra di Esplora file)");
        }
    }

    public static class FileLocks
    {
        // How long a held file is waited for before giving up: antivirus scans and Explorer usually let go within seconds.
        public static TimeSpan Patience = TimeSpan.FromSeconds(12);
        static bool OnWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        // Sharing and lock violations, and the "access denied" an antivirus gives while it scans a file. Missing files, full disks
        // and invalid paths are never waited for.
        public static bool IsHeld(Exception e)
        {
            if (e is FileHeldException) return false;
            if (e is UnauthorizedAccessException) return true;
            if (!(e is IOException) || e is FileNotFoundException || e is DirectoryNotFoundException || e is PathTooLongException || e is EndOfStreamException) return false;
            if (!OnWindows) return false; // no sharing locks elsewhere: an I/O error there is a real one
            int code = e.HResult & 0xFFFF;
            return code == 32 || code == 33 || code == 5;
        }

        public static void Retry(Action a, string path, CancellationToken ct = default(CancellationToken)) { Retry<object>(() => { a(); return null; }, path, ct); }

        // Runs the operation until it succeeds or the file stays held for longer than Patience; then FileHeldException, naming
        // the file (for a folder, the first file in it that is held) and whoever holds it.
        public static T Retry<T>(Func<T> f, string path, CancellationToken ct = default(CancellationToken))
        {
            var until = DateTime.UtcNow + Patience;
            for (int i = 1; ; i++)
            {
                try { return f(); }
                catch (Exception e) when (IsHeld(e))
                {
                    if (DateTime.UtcNow >= until) throw Held(path, e);
                    if (ct.WaitHandle.WaitOne(Math.Min(200 * i, 1500))) ct.ThrowIfCancellationRequested();
                }
            }
        }

        public static FileHeldException Held(string path, Exception inner)
        {
            var file = Directory.Exists(path) ? FirstHeld(path) ?? path : path;
            return new FileHeldException(file, Holders(file), inner);
        }

        // Waits until no file under these paths is held, so an update stops before it changes anything.
        public static void WaitFree(IEnumerable<string> paths, CancellationToken ct = default(CancellationToken))
        {
            var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories) : System.IO.File.Exists(p) ? new[] { p } : new string[0]).ToList();
            foreach (var f in files) Retry(() => { using (Open(f, FileShare.None)) { } }, f, ct);
        }

        public static string FirstHeld(string dir)
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { using (Open(f, FileShare.None)) { } }
                catch (Exception e) when (IsHeld(e)) { return f; }
                catch { }
            }
            return null;
        }

        // Read access that never blocks the game or another reader.
        public static FileStream Open(string file, FileShare share = FileShare.ReadWrite | FileShare.Delete)
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, share, 1 << 16, FileOptions.SequentialScan);
        }
        public static string ReadText(string file) { using (var s = Open(file)) using (var r = new StreamReader(s, Encoding.UTF8, true)) return r.ReadToEnd(); }

        // ---------- the programs that hold a file (Windows Restart Manager) ----------
        public static List<string> Holders(string file)
        {
            var names = new List<string>();
            if (!OnWindows || !System.IO.File.Exists(file)) return names;
            try
            {
                uint session; var key = new StringBuilder(64);
                if (RmStartSession(out session, 0, key) != 0) return names;
                try
                {
                    if (RmRegisterResources(session, 1, new[] { file }, 0, null, 0, null) != 0) return names;
                    uint needed = 0, count = 0, reasons = 0;
                    int r = RmGetList(session, out needed, ref count, null, ref reasons);
                    if (r != 234 || needed == 0) return names; // 234: more data, the list has entries
                    var info = new RM_PROCESS_INFO[needed]; count = needed;
                    if (RmGetList(session, out needed, ref count, info, ref reasons) != 0) return names;
                    for (int i = 0; i < count; i++)
                    {
                        var name = info[i].strAppName;
                        if (string.IsNullOrWhiteSpace(name)) try { name = Process.GetProcessById(info[i].Process.dwProcessId).ProcessName; } catch { name = "processo " + info[i].Process.dwProcessId; }
                        if (info[i].Process.dwProcessId == Process.GetCurrentProcess().Id) name += " (questo launcher)";
                        if (!names.Contains(name)) names.Add(name);
                    }
                }
                finally { RmEndSession(session); }
            }
            catch (Exception) { }
            return names;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RM_UNIQUE_PROCESS { public int dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
            public int ApplicationType; public uint AppStatus; public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
        }
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);
        [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint pSessionHandle);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications, RM_UNIQUE_PROCESS[] rgApplications, uint nServices, string[] rgsServiceNames);
        [DllImport("rstrtmgr.dll")]
        static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[] rgAffectedApps, ref uint lpdwRebootReasons);
    }

    // Every file under a folder with its SHA-256: taken before an update, compared after a rollback.
    public sealed class FolderPrint
    {
        public readonly string Dir;
        public readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        FolderPrint(string dir) { Dir = dir; }

        public static FolderPrint Of(string dir, CancellationToken ct = default(CancellationToken))
        {
            var p = new FolderPrint(dir);
            if (!Directory.Exists(dir)) return p;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                p.Files[f.Substring(dir.Length).TrimStart(Path.DirectorySeparatorChar)] = FileLocks.Retry(() => Hash(f), f, ct);
            }
            return p;
        }

        public static string Hash(string file)
        {
            using (var s = FileLocks.Open(file)) using (var h = SHA256.Create()) return Sha256Text.ToHex(h.ComputeHash(s));
        }

        // What differs now from the print: missing, changed and extra files, relative to the folder.
        public List<string> Differences(string prefix = "")
        {
            var now = Of(Dir);
            var d = new List<string>();
            foreach (var kv in Files)
            {
                string h;
                if (!now.Files.TryGetValue(kv.Key, out h)) d.Add("manca " + prefix + kv.Key);
                else if (h != kv.Value) d.Add("diverso " + prefix + kv.Key);
            }
            d.AddRange(now.Files.Keys.Where(k => !Files.ContainsKey(k)).Select(k => "in più " + prefix + k));
            return d;
        }
    }
}

namespace GimzzyLauncher.Packaging
{
    // A program's text without its code: the runs of printable ASCII (at least 3 bytes), each followed by '\0', in chunks of
    // about a megabyte that never cut a run. Strings, option names and version markers are all in there; most of an
    // executable's bytes are not, so searching this is several times faster than searching the whole file as text.
    public static class ExeText
    {
        public const int MinRun = 3;
        public static IEnumerable<string> Chunks(Stream s, Action<byte[], int> sink = null)
        {
            const int Flush = 1 << 20;
            var buf = new byte[1 << 20];
            var outc = new char[Flush + (1 << 16)];
            int o = 0;          // chars written to outc
            int runStart = 0;   // where the run being read starts in outc
            int read;
            while ((read = s.Read(buf, 0, buf.Length)) > 0)
            {
                sink?.Invoke(buf, read);
                for (int i = 0; i < read; i++)
                {
                    byte b = buf[i];
                    if (b >= 0x20 && b < 0x7F)
                    {
                        if (o == outc.Length) Array.Resize(ref outc, outc.Length * 2);   // a very long run
                        outc[o++] = (char)b;
                        continue;
                    }
                    if (o - runStart >= MinRun)
                    {
                        if (o == outc.Length) Array.Resize(ref outc, outc.Length * 2);
                        outc[o++] = '\0';
                        if (o >= Flush) { yield return new string(outc, 0, o); o = 0; }
                    }
                    else o = runStart;
                    runStart = o;
                }
            }
            if (o - runStart >= MinRun) { if (o == outc.Length) Array.Resize(ref outc, o + 1); outc[o++] = '\0'; } else o = runStart;
            if (o > 0) yield return new string(outc, 0, o);
        }
    }
}
