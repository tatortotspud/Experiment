using System; using System.Collections.Generic; using System.Linq; using DVAutoPilot;
// M1 units: speed sign table, planner basics, reversing rule, stand cap.
public static class T1 {
  public static void Main(){
    var C = (Action<string,bool>)Harness.Check;
    C("150 m curve signs 50 km/h", Limits.SignKmhForRadius(150) == 50);
    C("straight track 120 km/h", Limits.SignKmhForRadius(double.PositiveInfinity) == 120);
    C("braking from 80 to 50 needs speed ≤ that at distance", Math.Abs(Limits.Approach(50/3.6, 100, 0.35) - Math.Sqrt(Math.Pow(50/3.6,2)+70)) < 1e-6);
    C("reverse after forward: stop first", Driver.NeedsStop(1, -1, 0));
    C("still rolling the other way: stop first", Driver.NeedsStop(0, 1, -0.2));
    C("same way rolling on: no wait", !Driver.NeedsStop(1, 1, 3));
    C("stand cap: off after 4 s", Driver.StandCap(5) == 0 && Driver.StandCap(1) == 1);

    Track y1, b1;
    var b = Layouts.Line(out y1, out b1);
    SimGame g = Harness.Setup(b);
    var m1 = g.Tracks.First(t => t.Name == "main-1");
    C("the 150 m curve on main-1 gets a 50 km/h zone: " + string.Join(",", m1.Limits.Select(z => $"{z.From:0}-{z.To:0}:{z.Kmh}")), m1.Limits.Any(z => z.Kmh == 50));
    var loco = g.Place(y1, 150, false, SimGame.DE2("L1")).Cars[0].Car; // on Y1 facing west (its buffer)
    var starts = Driver.Starts(g, loco, g.Consist(loco));
    var cab = starts.First(s => s.Dir > 0);
    C("cab first means heading west on Y1 (towards its in end)", !cab.ExitsOut);
    var legs = Planner.Plan(starts, new Goal { Track = b1 }, 8, out double cost, out double trailing);
    C("planned to B1: " + (legs == null ? "none" : string.Join(" | ", legs.Select(l => (l.Dir>0?"+":"-") + string.Join(" ", l.Steps) + " " + l.End))), legs != null);
    C($"turns on the wye: ends cab first, under 1.8 km cab trailing ({trailing:0} m)", legs != null && legs.Last().Dir > 0 && trailing < 1800);
    var plain = Planner.Plan(starts, new Goal { Track = b1, CabFirst = false }, 8, out _, out double t2);
    C($"without cab-first it just runs back ({t2:0} m trailing)", plain != null && t2 > 2500);
    Environment.Exit(Harness.Fails);
  }
}
