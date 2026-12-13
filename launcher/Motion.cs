using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace GimzzyLauncher
{
    // The approved design's motion tokens: the same durations and curves the prototype's CSS uses.
    public static class Motion
    {
        public static readonly TimeSpan Instant = Ms(90), Quick = Ms(160), Base = Ms(240), Gentle = Ms(360), Scene = Ms(600), Ambient = Ms(1100), Exit = Ms(130);
        public const int Stagger = 32;

        public static readonly IEasingFunction Out = new Bezier(.16, 1, .3, 1);
        public static readonly IEasingFunction In = new Bezier(.4, 0, 1, 1);
        public static readonly IEasingFunction InOut = new Bezier(.65, 0, .35, 1);
        public static readonly IEasingFunction Spring = new Piecewise(
            "0,0.009,0.035 2.1%,0.141 4.4%,0.723 12.9%,0.938 16.7%,1.017 19.4%,1.067,1.099 24.3%,1.108 26%,1.100,1.078 30.1%,1.011 36.1%,0.991 39.3%,0.98 42.4%,0.982 47.3%,1.001 58.4%,1.003 68.9%,1");
        // the art's own transition in the prototype: cubic-bezier(.2,.7,.2,1)
        public static readonly IEasingFunction Drift = new Bezier(.2, .7, .2, 1);
        public static readonly IEasingFunction Sway = new Bezier(.3, .6, .2, 1);

        public static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

        // "Reduce motion" in the launcher's settings: full, reduced (every animation becomes a 140 ms fade), none
        public static string Mode = "full";
        public static bool Full => Mode == "full";
        public static bool Still => Mode == "none";

        public static DoubleAnimation To(double to, TimeSpan d, IEasingFunction e, double delayMs = 0)
        {
            if (Still) d = TimeSpan.Zero;
            else if (Mode == "reduced") { d = Ms(140); delayMs = 0; }
            var a = new DoubleAnimation(to, new Duration(d)) { EasingFunction = e, BeginTime = Ms(delayMs) };
            return a;
        }
        public static DoubleAnimation FromTo(double from, double to, TimeSpan d, IEasingFunction e, double delayMs = 0)
        {
            var a = To(to, d, e, delayMs); a.From = from;
            if (Mode == "reduced" && from != to) a.From = to; // reduced motion keeps only the fade, which callers drive through opacity
            return a;
        }
    }

    // CSS cubic-bezier(x1,y1,x2,y2), solved for x the way browsers do (Newton, then bisection).
    public sealed class Bezier : IEasingFunction
    {
        readonly double x1, y1, x2, y2;
        public Bezier(double x1, double y1, double x2, double y2) { this.x1 = x1; this.y1 = y1; this.x2 = x2; this.y2 = y2; }
        static double B(double t, double a, double b) => ((1 - 3 * b + 3 * a) * t + (3 * b - 6 * a)) * t * t + 3 * a * t;
        static double D(double t, double a, double b) => 3 * (1 - 3 * b + 3 * a) * t * t + 2 * (3 * b - 6 * a) * t + 3 * a;
        public double Ease(double x)
        {
            if (x <= 0) return 0; if (x >= 1) return 1;
            double t = x;
            for (int i = 0; i < 8; i++)
            {
                double e = B(t, x1, x2) - x; if (Math.Abs(e) < 1e-6) return B(t, y1, y2);
                double d = D(t, x1, x2); if (Math.Abs(d) < 1e-6) break;
                t -= e / d;
            }
            double lo = 0, hi = 1; t = x;
            for (int i = 0; i < 30; i++)
            {
                double v = B(t, x1, x2); if (Math.Abs(v - x) < 1e-6) break;
                if (v < x) lo = t; else hi = t; t = (lo + hi) / 2;
            }
            return B(t, y1, y2);
        }
    }

    // CSS linear(): points with optional positions; missing positions are spread evenly between their neighbours.
    public sealed class Piecewise : IEasingFunction
    {
        readonly double[] xs, ys;
        public Piecewise(string spec)
        {
            var parts = spec.Split(',');
            int n = parts.Length; xs = new double[n]; ys = new double[n];
            for (int i = 0; i < n; i++)
            {
                var p = parts[i].Trim().Split(' ');
                ys[i] = double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture);
                xs[i] = p.Length > 1 ? double.Parse(p[1].TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture) / 100 : double.NaN;
            }
            if (double.IsNaN(xs[0])) xs[0] = 0; if (double.IsNaN(xs[n - 1])) xs[n - 1] = 1;
            for (int i = 1; i < n - 1; i++)
            {
                if (!double.IsNaN(xs[i])) continue;
                int j = i; while (double.IsNaN(xs[j])) j++;
                for (int k = i; k < j; k++) xs[k] = xs[i - 1] + (xs[j] - xs[i - 1]) * (k - i + 1) / (j - i + 1);
            }
        }
        public double Ease(double x)
        {
            if (x <= 0) return ys[0]; if (x >= 1) return ys[ys.Length - 1];
            for (int i = 1; i < xs.Length; i++)
                if (x <= xs[i]) { double s = xs[i] - xs[i - 1]; return s <= 0 ? ys[i] : ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / s; }
            return 1;
        }
    }
    // An endless animation that stops for good. BeginAnimation(dp, null) only takes the clock off its property: the clock,
    // still active, keeps the timing tree ticking, a frame at every refresh of the screen, until the collector finds it.
    public sealed class Endless
    {
        readonly System.Collections.Generic.List<(IAnimatable target, DependencyProperty dp, AnimationClock clock)> parts = new System.Collections.Generic.List<(IAnimatable, DependencyProperty, AnimationClock)>();
        public bool Running => parts.Count > 0;
        public Endless Add(IAnimatable target, DependencyProperty dp, AnimationTimeline a)
        {
            var c = a.CreateClock();
            target.ApplyAnimationClock(dp, c);
            parts.Add((target, dp, c));
            return this;
        }
        public void Stop()
        {
            foreach (var (t, dp, c) in parts) { c.Controller?.Stop(); t.ApplyAnimationClock(dp, null); }
            parts.Clear();
        }
    }
}
