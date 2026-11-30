using System;
using System.Collections.Generic;
using System.Linq;

namespace DVAutoPilot
{
    // How tracks join up, where points foul, and where cars stand. Pure: built on Model only.
    public static class Graph
    {
        public struct Edge
        {
            public TrackEnd Enter;     // the end of the next track we come in by
            public Junction Junction;  // points crossed, if any
            public int Branch;         // which branch those points must be set to
            public bool Turntable;     // crossing a turntable pit (bridge <-> spur)
            public bool ExitsOut => Enter.Side == 0; // entering at the in end means travelling towards the out end
        }

        // Where a train can go next, leaving `t` by its out end (exitsOut) or its in end.
        public static IEnumerable<Edge> Next(Track t, bool exitsOut)
        {
            TrackEnd end = t.End(exitsOut ? 1 : 0);
            if (t.Bridge != null)
            {
                foreach (TrackEnd s in t.Bridge.Spurs) yield return new Edge { Enter = s, Turntable = true };
                yield break;
            }
            if (end.Junction != null)
            {
                Junction j = end.Junction;
                if (j.In == end)
                    for (int i = 0; i < j.Out.Count; i++) yield return new Edge { Enter = j.Out[i], Junction = j, Branch = i };
                else
                    yield return new Edge { Enter = j.In, Junction = j, Branch = j.Out.IndexOf(end) };
            }
            else if (end.Plain != null) yield return new Edge { Enter = end.Plain };
            else if (end.Table != null)
            {
                yield return new Edge { Enter = end.Table.Bridge.In, Turntable = true };
                yield return new Edge { Enter = end.Table.Bridge.Out, Turntable = true };
            }
        }

        public static bool DeadEnd(TrackEnd e) => e.Junction == null && e.Plain == null && e.Table == null && e.Track.Bridge == null;

        // ---------- geometry ----------

        public static Vec PointAt(Track t, double span)
        {
            Vec[] p = t.Points;
            if (p == null || p.Length == 0) return new Vec(0, 0, 0);
            if (p.Length == 1) return p[0];
            double u = Math.Max(0, Math.Min(1, span / Math.Max(1e-6, t.Length))) * (p.Length - 1);
            int i = Math.Min(p.Length - 2, (int)u);
            return p[i] + (p[i + 1] - p[i]) * (u - i);
        }

        // How far from the points along this branch before a car on it clears the others (tracks 3.6 m apart).
        private static readonly Dictionary<TrackEnd, double> fouling = new Dictionary<TrackEnd, double>();
        public const double TrackSeparation = 3.6;

        public static double Fouling(TrackEnd e)
        {
            if (e == null || e.Junction == null) return 0;
            if (fouling.TryGetValue(e, out double d)) return d;
            Junction j = e.Junction;
            var others = (j.In == e ? j.Out : j.Out.Where(o => o != e)).ToList();
            d = 0;
            if (e.Track.Points != null && others.All(o => o.Track.Points != null))
            {
                for (double x = 0; x <= Math.Min(80, e.Track.Length); x += 1)
                {
                    Vec p = PointAt(e.Track, e.Side == 0 ? x : e.Track.Length - x);
                    double near = double.MaxValue;
                    foreach (TrackEnd o in others)
                        for (double y = 0; y <= Math.Min(100, o.Track.Length); y += 1)
                            near = Math.Min(near, p.FlatDist(PointAt(o.Track, o.Side == 0 ? y : o.Track.Length - y)));
                    d = x;
                    if (near >= TrackSeparation) break;
                }
            }
            else d = j.In == e ? 5 : 25;
            fouling[e] = d = Math.Max(d, 4);
            return d;
        }

        public static void ClearCaches() { fouling.Clear(); }

        // Length of `t` free of the points at both ends.
        public static double ClearLength(Track t) => t.Length - Fouling(t.In) - Fouling(t.Out);

        // ---------- where cars stand ----------

        public struct Spot
        {
            public Car Car;
            public double Lo, Hi; // span range the car covers on the track
        }

        // Every car's extent on every track it touches. Rebuilt on demand (once per tick by the caller).
        public static Dictionary<Track, List<Spot>> Occupancy(IGame g)
        {
            var map = new Dictionary<Track, List<Spot>>();
            foreach (Car c in g.Cars)
            {
                BogiePos f = g.FrontBogie(c), r = g.RearBogie(c);
                if (f.Track == null || r.Track == null) continue;
                if (f.Track == r.Track)
                {
                    double over = Math.Max(0, (c.Length - Math.Abs(f.Span - r.Span)) / 2);
                    Add(map, f.Track, c, Math.Min(f.Span, r.Span) - over, Math.Max(f.Span, r.Span) + over);
                }
                else
                {
                    double half = c.Length / 2;
                    Add(map, f.Track, c, f.Span - half, f.Span + half);
                    Add(map, r.Track, c, r.Span - half, r.Span + half);
                }
            }
            return map;
        }

        private static void Add(Dictionary<Track, List<Spot>> map, Track t, Car c, double lo, double hi)
        {
            if (!map.TryGetValue(t, out var list)) map[t] = list = new List<Spot>();
            list.Add(new Spot { Car = c, Lo = Math.Max(0, lo), Hi = Math.Min(t.Length, hi) });
        }

        // Cars standing within the fouling stretch of these points.
        public static Car OnPoints(Junction j, Dictionary<Track, List<Spot>> occ, ICollection<Car> ignore)
        {
            foreach (TrackEnd e in new[] { j.In }.Concat(j.Out))
            {
                if (!occ.TryGetValue(e.Track, out var spots)) continue;
                double foul = Math.Max(Fouling(e), 4);
                foreach (Spot s in spots)
                {
                    if (ignore != null && ignore.Contains(s.Car)) continue;
                    bool near = e.Side == 0 ? s.Lo < foul : s.Hi > e.Track.Length - foul;
                    if (near) return s.Car;
                }
            }
            return null;
        }
    }
}
