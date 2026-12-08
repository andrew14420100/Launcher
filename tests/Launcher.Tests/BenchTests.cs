using System;
using System.Linq;
using GimzzyLauncher;
using Xunit;

namespace Launcher.Tests
{
    // The benchmark's arithmetic and its history line: what the user reads must come from the readings, unchanged.
    public class BenchTests
    {
        [Fact]
        public void AverageLowAndMinimumComeFromTheReadings()
        {
            var fps = Enumerable.Repeat(60.0, 95).Concat(new[] { 30.0, 31, 40, 41, 42 }).ToList();
            var r = BenchResult.Of(fps, 90);
            Assert.Equal(fps.Average(), r.Avg, 6);
            Assert.Equal(new[] { 30.0, 31, 40, 41, 42 }.Average(), r.Low, 6);   // 5% of 100 readings: the lowest five
            Assert.Equal(30, r.Min);
            Assert.Equal(100, r.Samples);
        }

        [Fact]
        public void NoReadingsNoResult() { Assert.Null(BenchResult.Of(new double[0], 90)); }

        [Fact]
        public void TheHistoryLineReadsBackTheSame()
        {
            var r = BenchResult.Of(new[] { 58.5, 61, 59.9 }, 90);
            r.Limit = "60"; r.Engine = "GIMZZY 3.0.0"; r.Settings = "1920x1080 · limite\t60";
            var back = BenchResult.Parse(r.Line());
            Assert.NotNull(back);
            Assert.Equal(Math.Round(r.Avg, 1), back.Avg, 6);
            Assert.Equal("60", back.Limit);
            Assert.Equal("1920x1080 · limite 60", back.Settings);   // a tab inside a field cannot split the line
            Assert.Equal(r.At.ToString("o"), back.At.ToString("o"));
        }

        [Fact]
        public void ABrokenLineIsSkipped() { Assert.Null(BenchResult.Parse("not\ta\tresult")); Assert.Null(BenchResult.Parse("x\ty\tz\t1\t2\t3\t4\t5\t6")); }
    }
}
