using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GimzzyLauncher
{
    // A benchmark is the game played for a fixed time, measured with the frame rates the engine itself reports in its log.
    public sealed class BenchResult
    {
        public DateTime At; public double Avg, Low, Min; public int Samples, Seconds;
        public string Settings, Engine, Limit;
        public string Line() { var c = CultureInfo.InvariantCulture; return string.Join("\t", At.ToString("o", c), Avg.ToString("0.0", c), Low.ToString("0.0", c), Min.ToString("0.0", c), Samples, Seconds, Clean(Limit), Clean(Engine), Clean(Settings)); }
        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' '); }
        public static BenchResult Parse(string l)
        {
            var f = l.Split('\t'); if (f.Length < 9) return null; var c = CultureInfo.InvariantCulture;
            try { return new BenchResult { At = DateTime.Parse(f[0], c, DateTimeStyles.RoundtripKind), Avg = double.Parse(f[1], c), Low = double.Parse(f[2], c), Min = double.Parse(f[3], c), Samples = int.Parse(f[4], c), Seconds = int.Parse(f[5], c), Limit = f[6], Engine = f[7], Settings = f[8] }; }
            catch (FormatException) { return null; }
        }
        // the average, the 5% of readings at the bottom (one reading is the engine's average over its own interval) and the lowest one
        public static BenchResult Of(IList<double> fps, int seconds)
        {
            if (fps.Count == 0) return null;
            var s = fps.OrderBy(x => x).ToList();
            int n = Math.Max(1, (int)Math.Ceiling(s.Count * .05));
            return new BenchResult { At = DateTime.Now, Avg = fps.Average(), Low = s.Take(n).Average(), Min = s[0], Samples = fps.Count, Seconds = seconds };
        }
    }
}
