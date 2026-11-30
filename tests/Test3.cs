using System; using System.Linq; using System.Collections.Generic; using DVAutoPilot;
// M1 scenario: a loco in a roundhouse stall, facing the pit, drives out over the turntable to the lead, cab first.
public static class T3 {
  public static void Main(){
    Turntable tt; Track lead; List<Track> stalls;
    var b = Layouts.Roundhouse(out tt, out lead, out stalls);
    SimGame g = Harness.Setup(b);
    var train = g.Place(stalls[2], 3, false, SimGame.DE2("L1")); // front at 3 m from the pit end, facing the pit
    Car loco = train.Cars[0].Car;
    var d = Driver.To(g, loco, new Goal { Track = lead }, "L1 out", out string err);
    Harness.Check("planned: " + err + (d == null ? "" : " " + string.Join(" | ", d.Legs.Select(l => string.Join(" ", l.Steps) + " " + l.End))), d != null);
    if (d == null) Environment.Exit(1);
    Harness.Run(g, d, 900);
    Harness.Check($"arrived on the lead ({d.Outcome}: {d.EndReason}; {d.Status})", d.Outcome == DriveOutcome.Arrived && g.FrontBogie(loco).Track == lead);
    Harness.Check("cab first at the end", d.Legs.Last().Dir > 0);
    Harness.NoFaults(g, "stall to lead");

    // And back in: from the lead to stall 5, then it should stand in the stall.
    var back = Driver.To(g, loco, new Goal { Track = stalls[4] }, "L1 in", out err);
    Harness.Check("planned back in: " + err, back != null);
    if (back != null) { Harness.Run(g, back, 900); Harness.Check($"in stall 5 ({back.Outcome}: {back.EndReason})", back.Outcome == DriveOutcome.Arrived && g.RearBogie(loco).Track == stalls[4]); }
    Harness.NoFaults(g, "lead to stall");
    Environment.Exit(Harness.Fails);
  }
}
