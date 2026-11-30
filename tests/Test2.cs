using System; using System.Linq; using DVAutoPilot;
// M1 scenario: a DE2 facing a buffer on Y1 drives to siding B1, 4 km away over a 50 km/h curve, a wye and a 2% climb.
public static class T2 {
  public static void Main(){
    Track y1, b1;
    var b = Layouts.Line(out y1, out b1);
    SimGame g = Harness.Setup(b);
    var train = g.Place(y1, 150, false, SimGame.DE2("L1"), SimGame.Flat("F1"), SimGame.Flat("F2"));
    Car loco = train.Cars[0].Car;
    var d = Driver.To(g, loco, new Goal { Track = b1 }, "L1 to B1", out string err);
    Harness.Check("planned: " + err, d != null);
    if (d == null) Environment.Exit(1);
    Harness.Run(g, d, 1800);
    Harness.Check($"arrived ({d.Outcome}: {d.EndReason}; {d.Status})", d.Outcome == DriveOutcome.Arrived);
    Harness.Check("on B1", g.FrontBogie(loco).Track == b1 && g.Consist(loco).All(c => g.RearBogie(c).Track == b1));
    Harness.Check($"ran the last leg cab first", d.Legs.Last().Dir > 0);
    Harness.NoFaults(g, "Y1 to B1");
    Console.WriteLine($"time {g.Time:0} s; " + string.Join(" / ", g.LogLines.Where(l => l.Contains("leg") || l.Contains("stopping")).Take(4)));
    Environment.Exit(Harness.Fails);
  }
}
