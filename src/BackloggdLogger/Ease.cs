namespace BackloggdLogger;

static partial class Theme
{
    // Fluent motion curves as CSS cubic-bezier(x1, y1, x2, y2): each maps linear progress t in [0, 1]
    // to eased progress. Decelerate for every move from rest, Easy for opacity, Continue for a move that
    // takes over from another one.
    public static class Ease
    {
        static readonly Bezier DecelerateCurve = new(0, 0, 0, 1);
        static readonly Bezier EasyCurve = new(0.33, 0, 0.67, 1);

        public static double Decelerate(double t) => DecelerateCurve.At(t);
        public static double Easy(double t) => EasyCurve.At(t);

        // Where a move from one value to another is at progress u when it starts with a speed already (push: that
        // speed times the duration) and ends at rest: a cubic Hermite curve.
        public static double Continue(double from, double to, double push, double u) =>
            ((2 * u - 3) * u * u + 1) * from + ((u - 2) * u + 1) * u * push + (3 - 2 * u) * u * u * to;

        // The most push that never overshoots a target ahead, and that goes at most room past the start when the
        // target lies behind (the curve's push part peaks at 4/27).
        public static double LimitPush(double from, double to, double push, double room)
        {
            var limit = push * (to - from) > 0 ? 3 * Math.Abs(to - from) : 27 / 4.0 * room;
            return Math.Clamp(push, -limit, limit);
        }

        public static double CubicBezier(double x1, double y1, double x2, double y2, double t) => new Bezier(x1, y1, x2, y2).At(t);

#if DEBUG
        static Ease() => System.Diagnostics.Debug.Assert(SelfTest(), "Theme.Ease self-test failed");
#endif

        // Endpoints are exact; the midpoints are the closed forms of these curves (Decelerate's x is u^3
        // and y is 3u^2 - 2u^3, so at t = 0.5, u = 0.5^(1/3); Easy is symmetric).
        public static bool SelfTest()
        {
            static bool Near(double a, double b) => Math.Abs(a - b) < 1e-4;
            var u = Math.Pow(0.5, 1 / 3.0);
            var mid = 3 * u * u - 2 * u * u * u;
            foreach (var f in new Func<double, double>[] { Decelerate, Easy })
                if (!Near(f(0), 0) || !Near(f(1), 1) || !Near(f(-1), 0) || !Near(f(2), 1)) return false;
            for (var t = 0.0; t < 1; t += 0.05)
                if (Decelerate(t + 0.05) < Decelerate(t)) return false;
            return Near(Decelerate(0.5), mid) && Near(Easy(0.5), 0.5) && Near(Easy(0.25), 1 - Easy(0.75));
        }

        readonly struct Bezier(double x1, double y1, double x2, double y2)
        {
            // Polynomial coefficients of x(u) and y(u) for control points (0,0), (x1,y1), (x2,y2), (1,1).
            readonly double _cx = 3 * x1, _bx = 3 * (x2 - x1) - 3 * x1, _ax = 1 - 3 * x1 - (3 * (x2 - x1) - 3 * x1);
            readonly double _cy = 3 * y1, _by = 3 * (y2 - y1) - 3 * y1, _ay = 1 - 3 * y1 - (3 * (y2 - y1) - 3 * y1);

            double X(double u) => ((_ax * u + _bx) * u + _cx) * u;
            double Y(double u) => ((_ay * u + _by) * u + _cy) * u;
            double DX(double u) => (3 * _ax * u + 2 * _bx) * u + _cx;

            public double At(double t)
            {
                if (t <= 0) return 0;
                if (t >= 1) return 1;
                // Newton steps from u = t; bisection when the slope is flat (Decelerate's x'(0) is 0).
                var u = t;
                for (var i = 0; i < 8; i++)
                {
                    var err = X(u) - t;
                    if (Math.Abs(err) < 1e-7) return Y(u);
                    var d = DX(u);
                    if (Math.Abs(d) < 1e-6) break;
                    u -= err / d;
                    if (u is < 0 or > 1) break;
                }
                double lo = 0, hi = 1;
                u = t;
                for (var i = 0; i < 40; i++)
                {
                    var x = X(u);
                    if (Math.Abs(x - t) < 1e-7) break;
                    if (x < t) lo = u; else hi = u;
                    u = (lo + hi) / 2;
                }
                return Y(u);
            }
        }
    }
}
