using System;
using System.Collections.Generic;
using System.Linq;
using DVAutoPilot;

// Runs a driver in the simulator and checks the rules the whole time.
public static class Harness
{
    public static int Fails;
    public static void Check(string what, bool ok) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) Fails++; }

    public static SimGame Setup(Builder b)
    {
        Mod.Settings = new Settings();
        Mod.Game = b.G;
        Graph.ClearCaches();
        return b.G;
    }

    // Steps until the driver finishes (or maxSeconds). Records over-limit speeds and standing on points.
    public static void Run(SimGame g, Driver d, double maxSeconds, double dt = 0.05)
    {
        double onPoints = 0, worst = 0;
        string worstAt = null;
        for (double t = 0; t < maxSeconds; t += dt)
        {
            bool running = d.Tick(dt);
            g.Step(dt);
            List<Car> train = g.Consist(d.Loco);
            double v = Math.Abs(g.Speed(d.Loco)) * 3.6;
            foreach (Car c in train)
            {
                BogiePos p = g.FrontBogie(c);
                double lim = Limits.Lowest(p.Track, p.Span - 1, p.Span + 1);
                if (p.Track.Bridge != null) lim = Math.Min(lim, 5);
                if (v - lim > worst) { worst = v - lim; worstAt = $"{p.Track.Name} at {v:0} km/h (limit {lim:0})"; }
            }
            var occ = Graph.Occupancy(g);
            bool standing = v < 0.2 && g.Junctions.Any(j => Graph.OnPoints(j, occ, null) != null && train.Contains(Graph.OnPoints(j, occ, null)));
            onPoints = standing ? onPoints + dt : 0;
            if (onPoints > 8) { g.Fault($"{d.Loco.Id} standing on points"); onPoints = -1e9; }
            // The rule: no faster than the approach speed (+3) in the last 10 m before a stop.
            if (d.Remaining < 10 && d.Remaining > 0.5 && v > Mod.Settings.ApproachKmh + 3) { g.Fault($"approached the stop at {v:0} km/h with {d.Remaining:0} m to go"); }
            if (!running) break;
        }
        if (worst > 2) g.Fault($"over the limit by {worst:0} km/h: {worstAt}");
    }

    public static void NoFaults(SimGame g, string scenario)
    {
        Check($"{scenario}: no faults" + (g.Faults.Count > 0 ? ": " + string.Join("; ", g.Faults.Take(5)) : ""), g.Faults.Count == 0);
    }
}
