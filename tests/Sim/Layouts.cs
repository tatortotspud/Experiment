using System;
using System.Collections.Generic;
using System.Linq;
using DVAutoPilot;

// Builds simulator layouts: tracks drawn like a turtle (straights and curves), joined plainly or by points.
public class Builder
{
    public readonly SimGame G = new SimGame();
    private int id;

    // A track from `start` heading `deg` (0 = +x, 90 = +z), along segments of (length, radius); radius > 0
    // curves left, < 0 right, 0 straight.
    public Track T(string name, Vec start, double deg, params double[] segs)
    {
        var pts = new List<Vec> { start };
        double x = start.X, z = start.Z, h = deg * Math.PI / 180, len = 0;
        for (int i = 0; i < segs.Length; i += 2)
        {
            double l = segs[i], r = segs[i + 1];
            for (double d = 0; d < l - 1e-9; d += 2)
            {
                double step = Math.Min(2, l - d);
                if (r != 0) h += step / r;
                x += Math.Cos(h) * step; z += Math.Sin(h) * step;
                pts.Add(new Vec(x, 0, z));
                len += step;
            }
        }
        string[] parts = name.Split('-');
        var t = new Track(id++, name, len) { Points = pts.ToArray(), Yard = parts.Length > 3 ? parts[0] : "", Type = parts.Length > 3 ? parts[3] : "" };
        t.Limits = Limits.FromShape(t);
        G.TrackList.Add(t);
        return t;
    }

    // Continues from the end of `prev` (its out end).
    public Track After(string name, Track prev, params double[] segs) => T(name, EndPos(prev, 1), EndDeg(prev, 1), segs);

    public static Vec EndPos(Track t, int side) => side == 1 ? t.Points[t.Points.Length - 1] : t.Points[0];
    public static double EndDeg(Track t, int side)
    {
        Vec a = side == 1 ? t.Points[t.Points.Length - 2] : t.Points[1], b = side == 1 ? t.Points[t.Points.Length - 1] : t.Points[0];
        return Math.Atan2(b.Z - a.Z, b.X - a.X) * 180 / Math.PI;
    }

    public void Join(TrackEnd a, TrackEnd b) { a.Plain = b; b.Plain = a; }

    public Junction Points(TrackEnd toe, params TrackEnd[] branches)
    {
        var j = new Junction { Id = id++, Name = "J" + G.JunctionList.Count, In = toe, Pos = EndPos(toe.Track, toe.Side) };
        toe.Junction = j;
        foreach (TrackEnd b in branches) { j.Out.Add(b); b.Junction = j; }
        G.JunctionList.Add(j);
        G.Sel[j] = 0;
        return j;
    }

    public Turntable Table(string name, Vec center, double bridgeLength, double angle)
    {
        double a = angle * Math.PI / 180, h = bridgeLength / 2;
        Track bridge = T(name + "-bridge", new Vec(center.X - Math.Cos(a) * h, 0, center.Z - Math.Sin(a) * h), angle, bridgeLength, 0);
        var t = new Turntable { Id = id++, Name = name, Bridge = bridge, Center = center };
        bridge.Bridge = t;
        G.TableList.Add(t);
        G.TableAngles[t] = angle;
        return t;
    }

    // A spur radiating from the pit at `angle` (the bridge angle whose in end meets it), `length` long.
    public Track Spur(Turntable t, string name, double angle, double length, bool stall = false)
    {
        double a = (angle + 180) * Math.PI / 180, r = t.Bridge.Length / 2;
        Vec start = new Vec(t.Center.X + Math.Cos(a) * r, 0, t.Center.Z + Math.Sin(a) * r);
        Track s = T(name, start, angle + 180, length, 0);
        s.In.Table = t; s.In.TableAngle = angle; s.Stall = stall;
        t.Spurs.Add(s.In);
        return s;
    }
}

public static class Layouts
{
    // West to east: yard track Y1 (dead end at its west end), main line with a 150 m curve (50 km/h signs),
    // a wye, a 2% climb, then station B with siding B1 off the main. Y1 faces west, so a loco there facing
    // its buffer must turn somewhere to run cab first to B.
    public static Builder Line(out Track y1, out Track b1)
    {
        var b = new Builder();
        y1 = b.T("A-Y-01-S", new Vec(0, 0, 0), 0, 200, 0);
        Track m1 = b.After("main-1", y1, 600, 0, 300, 150, 500, 0);
        b.Join(y1.Out, m1.In);
        // The wye: legs L1 and L2 meet at the tail.
        Track m2 = b.After("main-2", m1, 160, 0);
        Vec j1 = Builder.EndPos(m1, 1); double h = Builder.EndDeg(m1, 1);
        Track l1 = b.T("wye-leg-1", j1, h, 80 * Math.PI / 2, 80);
        Track m3 = b.After("main-3", m2, 1500, 0);
        Track l2 = b.T("wye-leg-2", Builder.EndPos(m2, 1), h + 180, 80 * Math.PI / 2, -80);
        Track tail = b.After("wye-tail", l1, 120, 0);
        b.Points(m1.Out, m2.In, l1.In);
        b.Points(m3.In, m2.Out, l2.In);
        b.Points(tail.In, l1.Out, l2.Out);
        b.G.Grade[m3] = 0.02;
        Track m4 = b.After("main-4", m3, 300, 0);
        b1 = b.T("B-Y-01-S", Builder.EndPos(m3, 1), Builder.EndDeg(m3, 1), 30, 200, 270, 0);
        b.Points(m3.Out, m4.In, b1.In);
        return b;
    }

    // A roundhouse: turntable with an exit spur to a lead and six stalls.
    public static Builder Roundhouse(out Turntable table, out Track lead, out List<Track> stalls)
    {
        var b = new Builder();
        table = b.Table("TT", new Vec(0, 0, 0), 26, 0);
        Track exit = b.Spur(table, "TT-exit", 0, 60);
        lead = b.After("lead", exit, 400, 0);
        b.Join(exit.Out, lead.In);
        stalls = new List<Track>();
        for (int i = 0; i < 6; i++) stalls.Add(b.Spur(table, $"RH-stall-{i + 1}", 150 + i * 12, 25, stall: true));
        return b;
    }
}
