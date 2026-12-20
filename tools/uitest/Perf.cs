// The navigation speed criterion, apart from UI Automation so the unit tests can judge it too.
//
// A page is slow when opening it again is reliably slow: the median of the repeat rounds over the
// threshold, or at least two repeat rounds over it. One single spike on a shared CI runner (a page
// whose median repeat is under a second, one round stalled by the machine) is reported in the
// timings, not failed: failing the release on it would say nothing about the launcher's speed,
// while a real regression shows in the median and in repeated rounds alike.
using System.Collections.Generic;
using System.Linq;

namespace UiTest
{
    static class Perf
    {
        public const double SlowMs = 3000;

        public static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(x => x).ToList();
            if (sorted.Count == 0) return 0;
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        }

        // times: every round, first included; only the repeats (after the first opening) are judged.
        public static bool IsSlow(IList<double> times)
        {
            var repeats = times.Skip(1).ToList();
            if (repeats.Count == 0) return false;
            return Median(repeats) > SlowMs || repeats.Count(x => x > SlowMs) >= 2;
        }
    }
}
