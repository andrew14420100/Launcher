using UiTest;
using Xunit;

namespace Launcher.Tests
{
    // The navigation scenario's speed criterion (tools/uitest/Perf.cs): a reliably slow page fails,
    // one stalled round on a shared runner does not.
    public class UiPerfTests
    {
        [Fact]
        public void OneSpikeWithFastMedianIsNotSlow()
        {
            // the Release run that blocked 2.0.4: graphics first 1087 ms, median of repeats 934 ms,
            // one repeat over 3 s that the old max-only criterion failed without printing it
            Assert.False(Perf.IsSlow(new double[] { 1087, 934, 3200, 900 }));
        }

        [Fact]
        public void MedianOverThresholdIsSlow()
        {
            Assert.True(Perf.IsSlow(new double[] { 1200, 3100, 3300, 900 }));
        }

        [Fact]
        public void TwoRoundsOverThresholdAreSlow()
        {
            Assert.True(Perf.IsSlow(new double[] { 1200, 3100, 900, 3200, 800 }));
        }

        [Fact]
        public void FirstOpeningAloneIsNotJudged()
        {
            Assert.False(Perf.IsSlow(new double[] { 9000, 800, 900, 850 }));
            Assert.False(Perf.IsSlow(new double[] { 9000 }));
        }

        [Fact]
        public void MedianOfEvenCountAveragesTheMiddleTwo()
        {
            Assert.Equal(950, Perf.Median(new double[] { 900, 1000 }));
            Assert.Equal(934, Perf.Median(new double[] { 3200, 900, 934 }));
        }
    }
}
