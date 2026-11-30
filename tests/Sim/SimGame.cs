using System;
using System.Collections.Generic;
using System.Linq;
using DVAutoPilot;

// A small stand-in for Derail Valley: tracks, points, turntables, cars and simple train physics. The mod runs
// on it through IGame exactly as it does in the game. Anything that would break or damage something in the
// game is recorded in Faults, and the scenario tests fail on it.
public class SimGame : IGame
{
    public double Time;
    public double Now => Time;
    public readonly List<string> LogLines = new List<string>();
    public readonly List<string> Faults = new List<string>();
    public bool Echo;
    public void Log(string line) { LogLines.Add($"{Time,7:0.0} {line}"); if (Echo) Console.WriteLine($"{Time,7:0.0} {line}"); }
    public void Fault(string f) { if (Faults.Count < 50) Faults.Add($"{Time:0.0}s: {f}"); }

    public readonly List<Track> TrackList = new List<Track>();
    public readonly List<Junction> JunctionList = new List<Junction>();
    public readonly List<Turntable> TableList = new List<Turntable>();
    public readonly Dictionary<Track, double> Grade = new Dictionary<Track, double>(); // rise per metre towards the out end
    public IReadOnlyList<Track> Tracks => TrackList;
    public IReadOnlyList<Junction> Junctions => JunctionList;
    public IReadOnlyList<Turntable> Turntables => TableList;

    // ---------- cars ----------
    public class Trav { public Track T; public double Span; public int Orient; } // Orient +1: car forward = increasing span
    public class SimCar
    {
        public Car Car;
        public Trav Front, Rear;
        public bool Derailed;
        public float Handbrake;
        public float Cyl;                       // brake cylinder, bar
        public SimControls Ctl;                  // locos only
        public double FMax, Power;              // N, W
        public double LastCouple = -99;          // when TryCouple was last asked on this car
    }
    public class Train { public List<SimCar> Cars = new List<SimCar>(); public List<int> Sign = new List<int>(); public double V; public double Pipe = 5; }
    // Train forward is towards Cars[0]; Sign[i] = +1 if car i faces that way.

    public readonly List<Train> Trains = new List<Train>();
    private readonly Dictionary<Car, SimCar> sim = new Dictionary<Car, SimCar>();

    public IEnumerable<Car> Cars => sim.Keys;
    public Car PlayerLoco { get; set; }
    public SimCar S(Car c) => sim[c];
    public Train Of(Car c) => Trains.First(t => t.Cars.Contains(sim[c]));

    public class Spec
    {
        public string Id, Type; public double Length = 14, Mass = 25; public bool Loco, Tender, Flip;
        public double FMax = 0, Power = 0; public float AmpLimit = 1000;
    }
    public static Spec DE2(string id) => new Spec { Id = id, Type = "LocoDE2", Length = 8, Mass = 38, Loco = true, FMax = 120000, Power = 450000, AmpLimit = 750 };
    public static Spec DE6(string id) => new Spec { Id = id, Type = "LocoDE6", Length = 17, Mass = 120, Loco = true, FMax = 400000, Power = 1600000, AmpLimit = 950 };
    public static Spec Flat(string id, double tonnes = 25) => new Spec { Id = id, Type = "FlatbedEmpty", Length = 14, Mass = tonnes };

    // A train placed with its first car's front coupler at `frontSpan` on `t`, cars running back from there,
    // the train facing towards the out end if `facingOut`.
    public Train Place(Track t, double frontSpan, bool facingOut, params Spec[] specs)
    {
        var con = new Train();
        var pos = new Trav { T = t, Span = frontSpan, Orient = facingOut ? 1 : -1 };
        foreach (Spec sp in specs)
        {
            var car = new Car { Id = sp.Id, Type = sp.Type, Length = sp.Length, Mass = sp.Mass, IsLoco = sp.Loco, IsTender = sp.Tender };
            double over = sp.Length * 0.15, spacing = sp.Length - 2 * over;
            var front = Copy(pos); Move(front, -over, null);
            var rear = Copy(front); Move(rear, -spacing, null);
            var sc = new SimCar { Car = car, Front = sp.Flip ? rear : front, Rear = sp.Flip ? front : rear };
            if (sp.Flip) { sc.Front.Orient = -sc.Front.Orient; sc.Rear.Orient = -sc.Rear.Orient; }
            car.Handle = sc;
            if (sp.Loco) { sc.Ctl = new SimControls { AmpLimitV = sp.AmpLimit, SpeedOf = () => Speed(car) }; sc.FMax = sp.FMax; sc.Power = sp.Power; }
            sim[car] = sc;
            con.Cars.Add(sc);
            con.Sign.Add(sp.Flip ? -1 : 1);
            Move(pos, -sp.Length, null);
        }
        Trains.Add(con);
        return con;
    }

    private static Trav Copy(Trav t) => new Trav { T = t.T, Span = t.Span, Orient = t.Orient };

    // Moves a bogie `x` metres along its car's forward direction. Returns false if it fell off.
    private bool Move(Trav b, double x, SimCar who)
    {
        for (int guard = 0; guard < 20; guard++)
        {
            double ns = b.Span + x * b.Orient;
            if (ns >= 0 && ns <= b.T.Length) { b.Span = ns; return true; }
            int side = ns > b.T.Length ? 1 : 0;
            double over = side == 1 ? ns - b.T.Length : -ns;
            TrackEnd from = b.T.End(side);
            TrackEnd into = Through(from, who);
            if (into == null)
            {
                b.Span = side == 1 ? b.T.Length : 0;
                if (who != null && !who.Derailed) { who.Derailed = true; Fault($"{who.Car.Id} DERAILED: ran off {from}"); }
                return false;
            }
            b.T = into.Track;
            b.Span = into.Side == 0 ? 0 : b.T.Length;
            b.Orient = (into.Side == 0 ? 1 : -1) * Math.Sign(x);
            x = over * Math.Sign(x);
        }
        return false;
    }

    // Where a bogie leaving by `from` goes: the set branch through points (trailing points are pushed over, as
    // in the game), across a turntable only if the bridge lines up, nowhere at a buffer stop.
    private TrackEnd Through(TrackEnd from, SimCar who)
    {
        if (from.Track.Bridge != null)
        {
            Turntable t = from.Track.Bridge;
            double want = TableAngles[t] + (from.Side == 0 ? 0 : 180);
            return t.Spurs.FirstOrDefault(s => Math.Abs(Driver.DeltaAngle(want, s.TableAngle)) < 0.5);
        }
        if (from.Junction != null)
        {
            Junction j = from.Junction;
            if (j.In == from) return j.Out[Sel[j]];
            int b = j.Out.IndexOf(from);
            if (Sel[j] != b) { Sel[j] = b; if (who != null) Log($"{who.Car.Id} trailed through {j}"); }
            return j.In;
        }
        if (from.Plain != null) return from.Plain;
        if (from.Table != null)
        {
            Turntable t = from.Table;
            double a = TableAngles[t];
            if (Math.Abs(Driver.DeltaAngle(a, from.TableAngle)) < 0.5) return t.Bridge.In;
            if (Math.Abs(Driver.DeltaAngle(a + 180, from.TableAngle)) < 0.5) return t.Bridge.Out;
            return null; // into the pit
        }
        return null;
    }

    // ---------- points and turntables ----------
    public readonly Dictionary<Junction, int> Sel = new Dictionary<Junction, int>();
    public readonly Dictionary<Turntable, double> TableAngles = new Dictionary<Turntable, double>();
    private readonly Dictionary<Turntable, (double target, double rate)> turning = new Dictionary<Turntable, (double, double)>();

    public int Selected(Junction j) => Sel[j];
    public void Throw(Junction j, int branch)
    {
        if (Sel[j] == branch) return;
        Car on = Graph.OnPoints(j, Graph.Occupancy(this), null);
        if (on != null) { sim[on].Derailed = true; Fault($"points {j} thrown under {on.Id}: DERAILED"); }
        Sel[j] = branch;
    }
    public double TableAngle(Turntable t) => TableAngles[t];
    public void TurnTable(Turntable t, double target, double rate) => turning[t] = (target, rate);
    public bool TableLinked(Turntable t, TrackEnd spur)
    {
        double a = TableAngles[t];
        return Math.Abs(Driver.DeltaAngle(a, spur.TableAngle)) < 0.5 || Math.Abs(Driver.DeltaAngle(a + 180, spur.TableAngle)) < 0.5;
    }

    // ---------- IGame: cars ----------
    public List<Car> Consist(Car c) => Of(c).Cars.Select(x => x.Car).ToList();
    public BogiePos FrontBogie(Car c) => new BogiePos(sim[c].Front.T, sim[c].Front.Span);
    public BogiePos RearBogie(Car c) => new BogiePos(sim[c].Rear.T, sim[c].Rear.Span);
    // Like the game, the reading jitters a little even when standing.
    public double Noise = 0.08;
    private readonly Random rnd = new Random(1);
    public double Speed(Car c) { Train k = Of(c); double v = k.V * k.Sign[k.Cars.IndexOf(sim[c])]; return Math.Abs(v) < 0.2 ? v + (rnd.NextDouble() * 2 - 1) * Noise : v; }
    public bool Derailed(Car c) => sim[c].Derailed;
    public Car CoupledTo(Car c, bool front)
    {
        Train k = Of(c); int i = k.Cars.IndexOf(sim[c]);
        int n = i + ((k.Sign[i] > 0) == front ? -1 : 1);
        return n >= 0 && n < k.Cars.Count ? k.Cars[n].Car : null;
    }
    public bool TryCouple(Car c, bool front) { sim[c].LastCouple = Time; return false; }
    public void Uncouple(Car c, bool front)
    {
        Train k = Of(c); int i = k.Cars.IndexOf(sim[c]);
        int n = i + ((k.Sign[i] > 0) == front ? -1 : 1);
        if (n < 0 || n >= k.Cars.Count) return;
        int cut = Math.Max(i, n);
        var b = new Train { V = k.V, Pipe = 0 };
        b.Cars.AddRange(k.Cars.Skip(cut)); b.Sign.AddRange(k.Sign.Skip(cut));
        k.Cars.RemoveRange(cut, k.Cars.Count - cut); k.Sign.RemoveRange(cut, k.Sign.Count - cut);
        Trains.Add(b);
    }
    public void ConnectAir(List<Car> consist) { }
    public float BrakePipe(Car c) => (float)Of(c).Pipe;
    public float BrakeCylinder(Car c) => sim[c].Cyl;
    public void Handbrake(Car c, float v) => sim[c].Handbrake = v;
    public IControls Controls(Car loco) => sim.TryGetValue(loco, out SimCar s) ? s.Ctl : null;

    // ---------- the step ----------
    public const double G = 9.81;

    public void Step(double dt)
    {
        Time += dt;
        foreach (var kv in turning.ToList())
        {
            double a = TableAngles[kv.Key], d = Driver.DeltaAngle(a, kv.Value.target), step = kv.Value.rate * dt;
            TableAngles[kv.Key] = Math.Abs(d) <= step ? kv.Value.target : a + Math.Sign(d) * step;
            if (Math.Abs(d) <= step) turning.Remove(kv.Key);
        }
        foreach (Train k in Trains.ToList()) StepTrain(k, dt);
        Contacts();
    }

    private void StepTrain(Train k, double dt)
    {
        if (k.Cars.Any(c => c.Derailed)) { k.V = 0; return; }
        double mass = k.Cars.Sum(c => c.Car.Mass) * 1000, drive = 0, resist = 0;
        SimControls lead = k.Cars.Select(c => c.Ctl).FirstOrDefault(c => c != null);
        float train = lead?.TrainBrakeV ?? 0;
        // Air: released brake charges the pipe; applying brakes drops it.
        k.Pipe = train < 0.05f ? Math.Min(5, k.Pipe + dt * 1.5 / (1 + 0.1 * k.Cars.Count)) : Math.Max(5 - 1.5 * train, k.Pipe - dt * 2);
        for (int i = 0; i < k.Cars.Count; i++)
        {
            SimCar c = k.Cars[i];
            double m = c.Car.Mass * 1000;
            double wantCyl = (5 - k.Pipe) * 0.8 + (c.Ctl != null ? c.Ctl.IndV * 4 : 0);
            c.Cyl = (float)(c.Cyl + (Math.Min(4, wantCyl) - c.Cyl) * Math.Min(1, dt * 1.5));
            double brakeF = c.Cyl / 4 * m * G * 0.12 + c.Handbrake * m * G * 0.08;
            if (brakeF > m * G * 0.2 && Math.Abs(k.V) > 1) Fault($"{c.Car.Id}: wheels locked under braking");
            resist += brakeF + m * G * 0.0015;
            double grade = Grade.TryGetValue(c.Front.T, out double gr) ? gr : 0;
            drive -= m * G * grade * c.Front.Orient * k.Sign[i]; // uphill along consist forward slows it
            if (c.Ctl != null) drive += LocoForce(c, k.V * k.Sign[i], dt) * k.Sign[i];
        }
        double v = k.V, a;
        if (Math.Abs(v) < 0.01 && Math.Abs(drive) <= resist) { k.V = 0; return; }
        double dirn = Math.Abs(v) > 0.01 ? Math.Sign(v) : Math.Sign(drive);
        a = (drive - resist * dirn) / mass;
        double nv = v + a * dt;
        if (Math.Sign(nv) != Math.Sign(v) && Math.Abs(v) > 0.01 && Math.Abs(drive) <= resist) nv = 0;
        k.V = nv;
        for (int i = 0; i < k.Cars.Count; i++)
        {
            SimCar c = k.Cars[i];
            double x = k.V * dt * k.Sign[i];
            Move(c.Front, x, c);
            Move(c.Rear, x, c);
        }
    }

    // Tractive force (N, along the car's forward), with wheel slip, current and motor heating.
    private double LocoForce(SimCar c, double carV, double dt)
    {
        SimControls k = c.Ctl;
        if (k.Blown) return 0;
        if (k.ReverserChangedAtSpeed) { k.Blown = true; Fault($"{c.Car.Id}: reverser moved while rolling: TRACTION MOTORS BLOWN"); return 0; }
        double f = k.ThrottleV * c.FMax * k.ReverserV;
        double pLimit = c.Power / Math.Max(1, Math.Abs(carV));
        if (Math.Abs(f) > pLimit) f = Math.Sign(f) * pLimit;
        if (k.ReverserV != 0 && Math.Sign(carV) != 0 && Math.Sign(carV) != k.ReverserV && Math.Abs(carV) > 0.3 && k.ThrottleV > 0.05)
        { k.Blown = true; Fault($"{c.Car.Id}: power against the direction of travel: TRACTION MOTORS BLOWN"); return 0; }
        double adhesion = c.Car.Mass * 1000 * G * 0.25 * (k.SandV ? 1.2 : 1);
        k.SlippingV = Math.Abs(f) > adhesion;
        if (k.SlippingV) f = Math.Sign(f) * adhesion * 0.7;
        k.AmpsV = (float)(Math.Abs(f) / Math.Max(1, c.FMax) * k.AmpLimitV * 1.25);
        double heat = Math.Pow(k.AmpsV / k.AmpLimitV, 2) * 1.2;
        k.TempV += (float)((heat - (k.TempV - 30) * 0.01 * (1 + Math.Abs(carV) / 4)) * dt);
        if (k.TempV >= 120) { k.Blown = true; Fault($"{c.Car.Id}: traction motors overheated ({k.TempV:0} °C): BLOWN"); }
        return f;
    }

    // Cars of different trains touching: couple (if asked, gently), else buffer up; hard hits are damage.
    private void Contacts()
    {
        var occ = Graph.Occupancy(this);
        foreach (var kv in occ)
        {
            var spots = kv.Value.OrderBy(s => s.Lo).ToList();
            for (int i = 0; i + 1 < spots.Count; i++)
            {
                Graph.Spot a = spots[i], b = spots[i + 1];
                Train ka = Of(a.Car), kb = Of(b.Car);
                if (ka == kb || a.Hi <= b.Lo) continue;
                double va = SpanVel(a.Car, kv.Key), vb = SpanVel(b.Car, kv.Key), closing = va - vb;
                if (closing * 3.6 > 5) Fault($"{a.Car.Id} hit {b.Car.Id} at {closing * 3.6:0.0} km/h");
                bool couple = Time - sim[a.Car].LastCouple < 2 || Time - sim[b.Car].LastCouple < 2;
                if (couple && closing * 3.6 < 8) { Merge(ka, kb, a.Car, b.Car, kv.Key); return; }
                // Buffers: share the momentum, push apart.
                double ma = ka.Cars.Sum(c => c.Car.Mass), mb = kb.Cars.Sum(c => c.Car.Mass);
                double common = (va * ma + vb * mb) / (ma + mb);
                if (closing > 0)
                {
                    SetSpanVel(ka, a.Car, kv.Key, common);
                    SetSpanVel(kb, b.Car, kv.Key, common);
                }
            }
        }
    }

    private double SpanVel(Car c, Track t) { SimCar s = sim[c]; Train k = Of(c); Trav tr = s.Front.T == t ? s.Front : s.Rear; return k.V * k.Sign[k.Cars.IndexOf(s)] * tr.Orient; }
    private void SetSpanVel(Train k, Car c, Track t, double sv) { SimCar s = sim[c]; Trav tr = s.Front.T == t ? s.Front : s.Rear; k.V = sv / (k.Sign[k.Cars.IndexOf(s)] * tr.Orient); }

    private void Merge(Train ka, Train kb, Car ca, Car cb, Track t)
    {
        // ka lies at lower spans: its touching car goes last, kb's touching car first.
        double sa = SpanVel(ca, t), sb = SpanVel(cb, t), ma = ka.Cars.Sum(c => c.Car.Mass), mb = kb.Cars.Sum(c => c.Car.Mass);
        if (ka.Cars[0].Car == ca && ka.Cars.Count > 1) { ka.Cars.Reverse(); ka.Sign.Reverse(); for (int i = 0; i < ka.Sign.Count; i++) ka.Sign[i] = -ka.Sign[i]; ka.V = -ka.V; }
        if (kb.Cars[kb.Cars.Count - 1].Car == cb && kb.Cars.Count > 1) { kb.Cars.Reverse(); kb.Sign.Reverse(); for (int i = 0; i < kb.Sign.Count; i++) kb.Sign[i] = -kb.Sign[i]; kb.V = -kb.V; }
        // Same "forward" for both: compare how each sees increasing span on this track.
        int fa = ka.Sign[ka.Cars.IndexOf(sim[ca])] * (sim[ca].Front.T == t ? sim[ca].Front.Orient : sim[ca].Rear.Orient);
        int fb = kb.Sign[kb.Cars.IndexOf(sim[cb])] * (sim[cb].Front.T == t ? sim[cb].Front.Orient : sim[cb].Rear.Orient);
        if (fa != fb) for (int i = 0; i < kb.Sign.Count; i++) kb.Sign[i] = -kb.Sign[i];
        ka.Cars.AddRange(kb.Cars); ka.Sign.AddRange(kb.Sign);
        Trains.Remove(kb);
        double common = (sa * ma + sb * mb) / (ma + mb);
        SetSpanVel(ka, ca, t, common);
        ka.Pipe = Math.Min(ka.Pipe, 0);
        Log($"{ca.Id} coupled to {cb.Id}");
    }
}

public class SimControls : IControls
{
    public float ThrottleV, TrainBrakeV, IndV, DynV, AmpsV, TempV = 30, AmpLimitV = 1000;
    public int ReverserV;
    public bool SandV, SlippingV, Blown, ReverserChangedAtSpeed, Running = true;
    public Func<double> SpeedOf;
    public void Throttle(float v) => ThrottleV = Math.Max(0, Math.Min(1, v));
    public void TrainBrake(float v) => TrainBrakeV = Math.Max(0, Math.Min(1, v));
    public void IndependentBrake(float v) => IndV = Math.Max(0, Math.Min(1, v));
    public void DynamicBrake(float v) => DynV = v;
    public void Reverser(int dir)
    {
        if (dir != ReverserV && SpeedOf != null && Math.Abs(SpeedOf()) > 0.3) ReverserChangedAtSpeed = true;
        ReverserV = dir;
    }
    public void Sander(bool on) => SandV = on;
    public bool HasDynamicBrake => false;
    public float Amps => AmpsV;
    public float AmpLimit => AmpLimitV;
    public float MotorTemp => TempV;
    public bool Slipping => SlippingV;
    public bool EngineRunning => Running;
    public void StartEngine() => Running = true;
}
