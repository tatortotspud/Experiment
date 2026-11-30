using System;
using System.Collections.Generic;
using System.Linq;

namespace DVAutoPilot
{
    public static class Mod
    {
        public static Settings Settings = new Settings();
        public static IGame Game;
        public static void Log(string s) => Game?.Log("[AutoPilot] " + s);
    }

    public enum DriveOutcome { Running, Arrived, Coupled, Failed }

    // Drives one train along a plan: speed limits, holds, points, turntables, reversals. Control (throttle and
    // brakes) is in Driver.Control.cs.
    public partial class Driver
    {
        private readonly IGame g;
        private readonly Car loco;
        private List<Car> cars;
        private readonly IControls ctl;
        private readonly string label;
        private readonly Goal goal;
        private List<Leg> legs;
        private int legIndex = -1;
        private Leg leg;
        private List<Step> path;
        private int cur;
        private double stopInto;
        private double trainLength;
        private readonly HashSet<Car> mine = new HashSet<Car>();

        public DriveOutcome Outcome { get; private set; } = DriveOutcome.Running;
        public string Status { get; private set; } = "";
        public string EndReason { get; private set; }
        public Car Loco => loco;
        public IReadOnlyList<Leg> Legs => legs;
        public int LegIndex => legIndex;

        // What the last tick saw, for the status line and the tests.
        public double Remaining, ObstacleAhead, HoldAhead, Target, V;
        public string HoldReason;

        private Driver(IGame g, Car loco, Goal goal, string label)
        {
            this.g = g; this.loco = loco; this.goal = goal; this.label = label;
            ctl = g.Controls(loco);
        }

        // Plans and returns a driver, or null with the reason.
        public static Driver To(IGame g, Car loco, Goal goal, string label, out string error)
        {
            error = null;
            var d = new Driver(g, loco, goal, label);
            if (d.ctl == null) { error = "this loco has no controls the mod can drive"; return null; }
            d.cars = g.Consist(loco);
            d.mine.UnionWith(d.cars);
            d.trainLength = d.cars.Sum(c => c.Length);
            List<Start> starts = Starts(g, loco, d.cars);
            if (starts == null) { error = "the train isn't on the track properly"; return null; }
            if (!Mod.Settings.CabFirst) goal.CabFirst = false;
            d.legs = Planner.Plan(starts, goal, d.trainLength, out _, out double trailing);
            if (d.legs == null) { error = $"no route to {goal.Track.Name}"; return null; }
            if (trailing > Planner.TrailingAllowance) Mod.Log($"{label}: no way to turn found; running {trailing / 1000:0.0} km cab trailing.");
            Mod.Log($"{label}: {d.legs.Count} leg(s): " + string.Join(" | ", d.legs.Select(l => $"{(l.Dir > 0 ? "cab first" : "cab trailing")} {string.Join(" ", l.Steps)} ({l.End})")));
            d.StartLeg(0);
            return d;
        }

        // ---------- where the train is ----------

        // The two ways the train can set off: cab first (+1) and cab trailing (-1).
        public static List<Start> Starts(IGame g, Car loco, List<Car> cars)
        {
            var list = new List<Start>();
            foreach (int d in new[] { 1, -1 })
            {
                if (!Lead(g, loco, cars, d, out _, out BogiePos b, out bool exitsOut)) return null;
                list.Add(new Start { Track = b.Track, ExitsOut = exitsOut, Dir = d, Remaining = exitsOut ? b.Track.Length - b.Span : b.Span });
            }
            return list;
        }

        // The leading car and bogie when travelling `dir` (relative to the loco's cab), and which way that is on its track.
        public static bool Lead(IGame g, Car loco, List<Car> cars, int dir, out Car lead, out BogiePos bogie, out bool exitsOut)
        {
            BogiePos lf = g.FrontBogie(loco), lr = g.RearBogie(loco);
            exitsOut = true; lead = loco; bogie = lf;
            if (lf.Track == null || lr.Track == null) return false;
            Vec fwd = Graph.PointAt(lf.Track, lf.Span) - Graph.PointAt(lr.Track, lr.Span), mid = Mid(g, loco);
            Func<Vec, double> proj = p => ((p.X - mid.X) * fwd.X + (p.Z - mid.Z) * fwd.Z) * dir;
            if (cars.Count == 1) bogie = dir > 0 ? lf : lr;
            else
            {
                Car a = cars[0], b = cars[cars.Count - 1];
                lead = proj(Mid(g, a)) >= proj(Mid(g, b)) ? a : b;
                Vec other = Mid(g, lead == a ? b : a);
                BogiePos f = g.FrontBogie(lead), r = g.RearBogie(lead);
                bogie = Graph.PointAt(f.Track, f.Span).FlatDist(other) >= Graph.PointAt(r.Track, r.Span).FlatDist(other) ? f : r;
            }
            BogiePos ob = lead == loco && cars.Count == 1 ? (dir > 0 ? lr : lf)
                        : (bogie.Track == g.FrontBogie(lead).Track && bogie.Span == g.FrontBogie(lead).Span ? g.RearBogie(lead) : g.FrontBogie(lead));
            if (bogie.Track == null) return false;
            if (ob.Track == bogie.Track && Math.Abs(ob.Span - bogie.Span) > 0.01) exitsOut = bogie.Span > ob.Span;
            else
            {
                // Bogies on different tracks: compare the track's direction with the way we're heading.
                Vec t0 = Graph.PointAt(bogie.Track, Math.Max(0, bogie.Span - 1)), t1 = Graph.PointAt(bogie.Track, Math.Min(bogie.Track.Length, bogie.Span + 1));
                Vec head = Graph.PointAt(bogie.Track, bogie.Span) - Graph.PointAt(ob.Track, ob.Span);
                exitsOut = (t1.X - t0.X) * head.X + (t1.Z - t0.Z) * head.Z >= 0;
            }
            return true;
        }

        private static Vec Mid(IGame g, Car c)
        {
            BogiePos f = g.FrontBogie(c), r = g.RearBogie(c);
            return (Graph.PointAt(f.Track, f.Span) + Graph.PointAt(r.Track, r.Span)) * 0.5;
        }

        // ---------- legs ----------

        private Car leadCar;
        private int dir;

        private void StartLeg(int i)
        {
            legIndex = i;
            leg = legs[i];
            path = leg.Steps;
            cur = 0;
            dir = leg.Dir;
            Step last = path[path.Count - 1];
            double entryFoul = Graph.Fouling(last.Track.End(last.ExitsOut ? 0 : 1)), farFoul = Graph.Fouling(last.Track.End(last.ExitsOut ? 1 : 0));
            double overhang = 3;
            if (leg.End == LegEnd.Reverse)
                stopInto = Math.Min(trainLength + entryFoul + 5, last.Length - farFoul - 3);
            else if (leg.End == LegEnd.Turntable)
                stopInto = (last.Length + trainLength) / 2 - overhang;
            else if (goal.StopInto.HasValue && i == legs.Count - 1)
                stopInto = Math.Min(goal.StopInto.Value, last.Length - farFoul - 3);
            else if (leg.End == LegEnd.Couple)
                stopInto = last.Length;
            else
                stopInto = trainLength + entryFoul + 10 < last.Length - farFoul ? Math.Max(trainLength + entryFoul + 5, (last.Length + trainLength) / 2 - overhang) : last.Length - farFoul - 3;
            SetDirection();
        }

        // ---------- the tick ----------

        private double occTimer;
        private Dictionary<Track, List<Graph.Spot>> occ = new Dictionary<Track, List<Graph.Spot>>();

        public bool Tick(double dt)
        {
            if (Outcome != DriveOutcome.Running) return false;
            if (cars.Any(c => g.Derailed(c))) return End($"DERAILED on {g.FrontBogie(cars.First(c => g.Derailed(c))).Track?.Name}");
            if (!g.Consist(loco).SequenceEqual(cars) && g.Consist(loco).Count != cars.Count) return End("the train was coupled or uncoupled");
            if ((occTimer -= dt) <= 0) { occTimer = 0.25; occ = Graph.Occupancy(g); }

            double v = g.Speed(loco) * dir; // + = the way this leg goes
            V = v;
            if (reversePending) { WaitToReverse(dt); return true; }

            if (!Lead(g, loco, cars, dir, out leadCar, out BogiePos lb, out _)) return End("lost the train's position");
            int at = -1;
            for (int k = cur; k < path.Count && k <= cur + 4; k++) if (path[k].Track == lb.Track) { at = k; break; }
            if (at < 0) return End($"left the planned route at {lb.Track?.Name}");
            cur = at;
            double into = path[cur].ExitsOut ? lb.Span : path[cur].Length - lb.Span;

            // Distance from the lead bogie to the start of each step ahead.
            var ahead = new double[path.Count];
            double d = path[cur].Length - into;
            for (int k = cur + 1; k < path.Count; k++) { ahead[k] = d; d += path[k].Length; }
            int last = path.Count - 1;
            Remaining = (cur == last ? 0 : ahead[last]) + stopInto - (cur == last ? into : 0);

            HoldReason = null;
            HoldAhead = double.PositiveInfinity;
            ObstacleAhead = Obstacle(into, ahead);
            Points(ahead, v);
            Tables(ahead, v);
            TrackEnd(ahead, into);

            Target = TargetSpeed(into, ahead, v);
            if (Remaining < 0.8 && Math.Abs(v) < Still)
            {
                Drive(v, 0, dt);
                return ArriveLeg();
            }
            Drive(v, Target, dt);
            WatchStall(dt, v);
            Status = $"{label}: {Math.Abs(v) * 3.6:0}/{Target * 3.6:0} km/h, {Math.Max(0, Remaining):0} m to go" +
                     (HoldReason != null ? $" — {HoldReason}" : "") + (protectNote != null ? $" — {protectNote}" : "");
            return Outcome == DriveOutcome.Running;
        }

        private bool ArriveLeg()
        {
            switch (leg.End)
            {
                case LegEnd.Reverse:
                    StartLeg(legIndex + 1);
                    return true;
                case LegEnd.Turntable:
                    // Centred on the bridge: turn to the spur the next leg leaves by, then go.
                    Leg next = legs[legIndex + 1];
                    Step bridge = next.Steps[0], spur = next.Steps[1];
                    Turntable t = bridge.Track.Bridge;
                    int side = bridge.ExitsOut ? 1 : 0;
                    TrackEnd s = spur.Track.End(spur.ExitsOut ? 0 : 1);
                    if (!TableReady(t, s, side)) { Status = $"{label}: turning the turntable"; return true; }
                    StartLeg(legIndex + 1);
                    return true;
                default:
                    return Finish(DriveOutcome.Arrived, $"arrived at {goal.Track.Name}");
            }
        }

        // ---------- what's ahead ----------

        // Nearest car not ours ahead of the lead bogie (metres to its near end), within 800 m.
        private double Obstacle(double into, double[] ahead)
        {
            const double nose = 3; // lead bogie to coupler, about
            for (int k = cur; k < path.Count; k++)
            {
                double baseD = k == cur ? 0 : ahead[k];
                if (baseD > 800) break;
                Step s = path[k];
                if (!occ.TryGetValue(s.Track, out var spots)) continue;
                double best = double.PositiveInfinity;
                foreach (Graph.Spot sp in spots)
                {
                    if (mine.Contains(sp.Car)) continue;
                    double near = s.ExitsOut ? sp.Lo : s.Length - sp.Hi; // distance from the track's entry
                    double dist = baseD + near - (k == cur ? into : 0) - nose;
                    if (k == cur && dist < -nose) continue; // behind us
                    best = Math.Min(best, dist);
                }
                if (!double.IsInfinity(best)) return Math.Max(0, best);
            }
            return double.PositiveInfinity;
        }

        // Points ahead: set them our way if nothing stands on them; otherwise wait short of them.
        private void Points(double[] ahead, double v)
        {
            for (int k = cur + 1; k < path.Count && ahead[k] < 400; k++)
            {
                Step s = path[k];
                if (s.Junction == null) continue;
                if (g.Selected(s.Junction) == s.Branch) continue;
                Car on = Graph.OnPoints(s.Junction, occ, mine);
                double holdAt = ahead[k] - Graph.Fouling(path[k - 1].Track.End(path[k - 1].ExitsOut ? 1 : 0)) - Mod.Settings.HoldBeforePoints;
                if (on != null) { Hold(holdAt, $"waiting: {on.Id} stands on the points at {s.Junction}"); return; }
                if (ahead[k] > 15 || Math.Abs(v) < 0.3) { g.Throw(s.Junction, s.Branch); continue; }
                Hold(holdAt, "points not set yet");
                return;
            }
        }

        // A turntable ahead: lined up for us before we go onto (or off) the bridge.
        private void Tables(double[] ahead, double v)
        {
            for (int k = cur + 1; k < path.Count && ahead[k] < 150; k++)
            {
                Step s = path[k], p = path[k - 1];
                if (s.Track.Bridge != null && p.Track.Bridge == null)
                {
                    TrackEnd spur = p.Track.End(p.ExitsOut ? 1 : 0);
                    if (!TableReady(s.Track.Bridge, spur, s.ExitsOut ? 0 : 1)) { Hold(ahead[k] - 4, "waiting for the turntable"); return; }
                }
            }
        }

        private bool TableReady(Turntable t, TrackEnd spur, int bridgeSide)
        {
            double want = spur.TableAngle + (bridgeSide == 0 ? 0 : 180);
            if (g.TableLinked(t, spur) && Math.Abs(DeltaAngle(g.TableAngle(t), want)) < 1) return true;
            g.TurnTable(t, want, Mod.Settings.TableDegPerSecond);
            return false;
        }

        public static double DeltaAngle(double a, double b)
        {
            double d = (b - a) % 360;
            if (d > 180) d -= 360;
            if (d < -180) d += 360;
            return d;
        }

        // A track that ends ahead (buffer stop): stop well short of it.
        private void TrackEnd(double[] ahead, double into)
        {
            Step last = path[path.Count - 1];
            TrackEnd far = last.Track.End(last.ExitsOut ? 1 : 0);
            if (!Graph.DeadEnd(far)) return;
            double toEnd = (cur == path.Count - 1 ? last.Length - into : ahead[path.Count - 1] + last.Length) - 3 - 3;
            Hold(toEnd, null);
        }

        private void Hold(double at, string why)
        {
            if (at < HoldAhead) { HoldAhead = Math.Max(0, at); if (why != null) HoldReason = why; }
        }

        // ---------- speed ----------

        private double TargetSpeed(double into, double[] ahead, double v)
        {
            Settings S = Mod.Settings;
            double a = Math.Min(S.BrakingDecel, learnedDecel) * 0.8; // a margin for the brakes coming on gradually
            double lag = Math.Max(0, v) * 2.5;                         // and air brakes take a moment to bite
            double target = S.MaxSpeedKmh / 3.6;
            Func<double, double> lim = kmh => Math.Max(5, kmh - S.LimitMarginKmh) / 3.6;

            // Limits under the whole train (the tail rule): from the lead back a train length.
            double back = trainLength;
            for (int k = cur; k >= 0 && back > 0; k--)
            {
                Step s = path[k];
                double fromD = k == cur ? into : s.Length, toD = Math.Max(0, fromD - back);
                double a0 = s.ExitsOut ? toD : s.Length - fromD, a1 = s.ExitsOut ? fromD : s.Length - toD;
                target = Math.Min(target, lim(Limits.Lowest(s.Track, a0, a1)));
                if (s.Track.Bridge != null || (k + 1 < path.Count && path[k + 1].Track.Bridge != null)) target = Math.Min(target, 5 / 3.6);
                back -= fromD;
            }
            // Limits ahead: slow down in time for each.
            for (int k = cur; k < path.Count; k++)
            {
                Step s = path[k];
                double baseD = k == cur ? -into : ahead[k];
                if (baseD > 3000) break;
                foreach (Zone z in s.Track.Limits)
                {
                    double start = s.ExitsOut ? z.From : s.Length - z.To, end = s.ExitsOut ? z.To : s.Length - z.From;
                    double dist = baseD + start;
                    if (baseD + end < 0) continue;
                    target = Math.Min(target, Limits.Approach(lim(z.Kmh), dist - lag, a));
                }
                if (s.Track.Bridge != null || s.FromTable) target = Math.Min(target, Limits.Approach(5 / 3.6, baseD - 10, a));
            }
            if (dir < 0) target = Math.Min(target, S.CabTrailingKmh / 3.6);
            if (leadCar != null && !leadCar.IsLoco && !leadCar.IsTender) target = Math.Min(target, S.ShuntKmh / 3.6);

            // Approach speed near cars and the destination; stops.
            double approach = S.ApproachKmh / 3.6, zone = S.ApproachDistance;
            target = Math.Min(target, Limits.Approach(approach, ObstacleAhead - zone - lag, a));
            target = Math.Min(target, Limits.Approach(approach, Remaining - zone - lag, a)); // every stop, reversals too
            double stopAt = Math.Min(Remaining - 0.3, Math.Min(ObstacleAhead - 6, HoldAhead));
            target = Math.Min(target, Limits.Approach(0, stopAt - 0.5 - Math.Min(lag, 0.5 * stopAt), a));
            if (stopAt > 0.8 && target < 0.6) target = Math.Max(target, Math.Min(0.6, Limits.Approach(0, stopAt, a))); // creep, don't stop short
            return Math.Max(0, target);
        }

        // ---------- ending ----------

        private bool Finish(DriveOutcome o, string why)
        {
            Outcome = o;
            EndReason = why;
            ctl.Throttle(0);
            ctl.IndependentBrake(1);
            Status = $"{label}: {why}";
            Mod.Log($"{label}: {why}.");
            return false;
        }

        private bool End(string why) => Finish(DriveOutcome.Failed, "stopped: " + why);

        public void Abort(string why) { if (Outcome == DriveOutcome.Running) End(why); }

        private double stallTime;
        private void WatchStall(double dt, double v)
        {
            stallTime = throttle > 0.8f * Mod.Settings.MaxThrottle && Target > 1 && Math.Abs(v) < 0.2 ? stallTime + dt : 0;
            if (stallTime > 25) End("the train won't move (brakes dragging, or too heavy?)");
        }
    }
}
