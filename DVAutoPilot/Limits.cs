using System;
using System.Collections.Generic;

namespace DVAutoPilot
{
    // Track speed limits. Derail Valley's speed signs follow the curve radius (the same buckets the AI
    // Traffic mod uses), so a track's limits are worked out from its shape: each stretch of curve gets the
    // sign value for its radius, from where the curve starts to where it ends.
    public static class Limits
    {
        public const double LineKmh = 120;

        public static double SignKmhForRadius(double r)
        {
            if (double.IsInfinity(r) || r >= 1200) return 120;
            if (r >= 900) return 100;
            if (r >= 700) return 90;
            if (r >= 360) return 80;
            if (r >= 230) return 70;
            if (r >= 170) return 60;
            if (r >= 130) return 50;
            if (r >= 95) return 40;
            if (r >= 60) return 30;
            if (r >= 40) return 20;
            return 15;
        }

        // Radius of the circle through three points (infinity when straight).
        public static double Radius(Vec a, Vec b, Vec c)
        {
            double ab = a.FlatDist(b), bc = b.FlatDist(c), ca = c.FlatDist(a);
            double cross = Math.Abs((b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X));
            if (cross < 1e-6) return double.PositiveInfinity;
            return ab * bc * ca / (2 * cross);
        }

        // Limit zones along a track from its shape, sampled every `step` metres over 20 m chords.
        public static List<Zone> FromShape(Track t, double step = 10)
        {
            var zones = new List<Zone>();
            if (t.Points == null || t.Points.Length < 3 || t.Length < 20)
            {
                zones.Add(new Zone(0, t.Length, LineKmh));
                return zones;
            }
            double from = 0, cur = -1;
            for (double s = 0; s < t.Length; s += step)
            {
                double a = Math.Max(0, s - 10), c = Math.Min(t.Length, s + 10);
                double kmh = SignKmhForRadius(Radius(Graph.PointAt(t, a), Graph.PointAt(t, s), Graph.PointAt(t, c)));
                if (cur < 0) { cur = kmh; continue; }
                if (kmh != cur) { zones.Add(new Zone(from, s, cur)); from = s; cur = kmh; }
            }
            zones.Add(new Zone(from, t.Length, cur < 0 ? LineKmh : cur));
            return zones;
        }

        // The lowest limit (km/h) on `t` between spans a and b.
        public static double Lowest(Track t, double a, double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b), best = LineKmh;
            foreach (Zone z in t.Limits)
                if (z.To > lo && z.From < hi) best = Math.Min(best, z.Kmh);
            return best;
        }

        // Speed (m/s) you may be doing now, `distance` metres before a limit `limit` (m/s), braking at `decel`.
        public static double Approach(double limit, double distance, double decel) =>
            Math.Sqrt(limit * limit + 2 * decel * Math.Max(0, distance));
    }
}
