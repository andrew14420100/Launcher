// GIMZZY Updater.exe - replaces the launcher's programs while the launcher is closed, then starts the new one and
// waits for it to confirm it works; on any failure the previous programs go back and the previous launcher starts.
// Started only by the launcher, from a copy of itself in UserData\launcher-update\run. No window, no admin rights.
using System;
using System.IO;
using System.Text;
using GimzzyLauncher.SelfUpdate;

namespace GimzzyUpdater
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            SwapArgs a;
            try { a = SwapArgs.Parse(args); }
            catch (Exception) { return 2; }   // not started by the launcher: nothing to do
            var logFile = Path.Combine(a.Root, "UserData", "logs", "updater.log");
            Action<string> log = m =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(logFile));
                    File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + m + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            };
            log("GIMZZY Updater " + typeof(Program).Assembly.GetName().Version + " started from " + AppDomain.CurrentDomain.BaseDirectory);
            try { var code = Swap.Run(a, new ProcessSwapHost(log), log); log("updater finished with code " + code); return code; }
            catch (Exception e) { log("updater error: " + e); return 1; }
        }
    }
}
