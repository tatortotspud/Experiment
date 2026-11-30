using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV.Simulation.Cars;
using UnityEngine;

namespace DVAutoPilot
{
    // IGame for Derail Valley: the only code that touches the game's own classes (see tests/Sim/API.md for
    // where each call was confirmed). Built once the world has loaded.
    public class GameWorld : IGame
    {
        public double Now => Time.time;
        public void Log(string line) => Main.Entry?.Logger.Log(line);

        private readonly List<Track> tracks = new List<Track>();
        private readonly List<Junction> junctions = new List<Junction>();
        private readonly List<Turntable> tables = new List<Turntable>();
        private readonly Dictionary<RailTrack, Track> trackOf = new Dictionary<RailTrack, Track>();
        private readonly Dictionary<Junction, global::Junction> realJ = new Dictionary<Junction, global::Junction>();
        private readonly Dictionary<Turntable, TurntableRailTrack> realT = new Dictionary<Turntable, TurntableRailTrack>();
        private readonly Dictionary<TrainCar, Car> carOf = new Dictionary<TrainCar, Car>();

        public IReadOnlyList<Track> Tracks => tracks;
        public IReadOnlyList<Junction> Junctions => junctions;
        public IReadOnlyList<Turntable> Turntables => tables;

        public static GameWorld Build()
        {
            var w = new GameWorld();
            var rts = RailTrackRegistryBase.RailTracks.Where(t => t != null && t.curve != null).ToList();
            if (rts.Count == 0) return null;
            int id = 0;
            foreach (RailTrack rt in rts)
            {
                double len = rt.GetKinkedPointSet().span;
                int n = Mathf.Clamp((int)(len / 5) + 2, 2, 400);
                var pts = new Vec[n];
                for (int i = 0; i < n; i++) { Vector3 p = rt.curve.GetPointAt(i / (float)(n - 1)); pts[i] = new Vec(p.x, p.y, p.z); }
                var t = new Track(id++, rt.logicTrack?.ID?.FullID ?? rt.name, len) { Points = pts };
                var tid = rt.logicTrack?.ID;
                if (tid != null && !tid.IsGeneric()) { t.Yard = tid.yardId ?? ""; t.Type = tid.trackType ?? ""; }
                w.trackOf[rt] = t;
                w.tracks.Add(t);
            }
            // Ends: points, or plain joins.
            var seenJ = new Dictionary<global::Junction, Junction>();
            foreach (RailTrack rt in rts)
                foreach (int side in new[] { 0, 1 })
                {
                    TrackEnd e = w.trackOf[rt].End(side);
                    global::Junction rj = side == 0 ? rt.inJunction : rt.outJunction;
                    if (rj != null)
                    {
                        if (!seenJ.TryGetValue(rj, out Junction j))
                        {
                            seenJ[rj] = j = w.MakeJunction(rj, junctionsCount: w.junctions.Count);
                            if (j != null) { w.junctions.Add(j); w.realJ[j] = rj; }
                        }
                        continue;
                    }
                    global::Junction.Branch b = side == 0 ? rt.inBranch : rt.outBranch;
                    if (b?.track != null && w.trackOf.TryGetValue(b.track, out Track other)) e.Plain = other.End(b.first ? 0 : 1);
                }
            foreach (TurntableRailTrack trt in UnityEngine.Object.FindObjectsOfType<TurntableRailTrack>()) w.AddTable(trt);
            foreach (Track t in w.tracks) t.Limits = Limits.FromShape(t);
            Mod.Log($"World: {w.tracks.Count} tracks, {w.junctions.Count} points, {w.tables.Count} turntables.");
            return w;
        }

        private Junction MakeJunction(global::Junction rj, int junctionsCount)
        {
            if (rj.inBranch?.track == null || rj.outBranches == null || !trackOf.ContainsKey(rj.inBranch.track)) return null;
            var j = new Junction { Id = junctionsCount, Name = rj.name, Pos = V(rj.transform.position) };
            j.In = trackOf[rj.inBranch.track].End(rj.inBranch.first ? 0 : 1);
            j.In.Junction = j;
            foreach (global::Junction.Branch b in rj.outBranches)
            {
                if (b?.track == null || !trackOf.ContainsKey(b.track)) return null;
                TrackEnd e = trackOf[b.track].End(b.first ? 0 : 1);
                e.Junction = j;
                j.Out.Add(e);
            }
            return j;
        }

        private void AddTable(TurntableRailTrack trt)
        {
            if (trt?.Track == null || trt.trackEnds == null || !trackOf.TryGetValue(trt.Track, out Track bridge)) return;
            var t = new Turntable { Id = tables.Count, Name = trt.name, Bridge = bridge, Center = V(trt.transform.position) };
            bridge.Bridge = t;
            // The bridge's in end, relative to the centre, now.
            Vec inNow = bridge.Points[0] - t.Center;
            double now = trt.currentYRotation;
            foreach (var te in trt.trackEnds)
            {
                if (te?.track == null || !trackOf.TryGetValue(te.track, out Track spur)) continue;
                // The spur's end nearest the pit faces it.
                TrackEnd pit = spur.Points[0].FlatDist(t.Center) <= spur.Points[spur.Points.Length - 1].FlatDist(t.Center) ? spur.In : spur.Out;
                Vec pitPos = pit.Side == 0 ? spur.Points[0] : spur.Points[spur.Points.Length - 1];
                // Which bridge end meets it at te.angle: turn the bridge's in end by (angle - now) and see.
                double r = (te.angle - now) * Math.PI / 180;
                Vec turned = new Vec(inNow.X * Math.Cos(r) + inNow.Z * Math.Sin(r), 0, -inNow.X * Math.Sin(r) + inNow.Z * Math.Cos(r)) + t.Center;
                pit.Table = t;
                pit.TableAngle = turned.FlatDist(pitPos) < bridge.Length / 2 ? te.angle : te.angle + 180;
                spur.Stall = spur.Points.Length > 0 && (te.track.name ?? "").IndexOf("stall", StringComparison.OrdinalIgnoreCase) >= 0;
                t.Spurs.Add(pit);
            }
            tables.Add(t);
            realT[t] = trt;
        }

        private static Vec V(Vector3 p) => new Vec(p.x, p.y, p.z);

        // ---------- cars ----------
        public IEnumerable<Car> Cars
        {
            get
            {
                var all = CarSpawner.Instance?.AllCars;
                if (all == null) yield break;
                foreach (TrainCar tc in all) if (tc != null) yield return Wrap(tc);
            }
        }

        public Car Wrap(TrainCar tc)
        {
            if (tc == null) return null;
            if (carOf.TryGetValue(tc, out Car c)) return c;
            string type = tc.carLivery?.id ?? tc.name;
            c = new Car { Id = tc.ID, Type = type, Handle = tc, IsLoco = tc.IsLoco, Length = tc.logicCar?.length ?? 14,
                          Mass = Reflect.Float(tc, 25000, "massController", "TotalMass") / 1000.0, IsTender = type.ToUpperInvariant().Contains("TENDER"),
                          Steam = type.Contains("S282") || type.Contains("S060") };
            carOf[tc] = c;
            return c;
        }

        private static TrainCar TC(Car c) => (TrainCar)c.Handle;
        public Car PlayerLoco => PlayerManager.Car != null ? Wrap(PlayerManager.Car) : null;
        public List<Car> Consist(Car c) => TC(c).trainset?.cars?.Select(Wrap).ToList() ?? new List<Car> { c };
        public BogiePos FrontBogie(Car c) => Pos(TC(c).FrontBogie);
        public BogiePos RearBogie(Car c) => Pos(TC(c).RearBogie);
        private BogiePos Pos(Bogie b) => b?.track != null && trackOf.TryGetValue(b.track, out Track t) ? new BogiePos(t, b.traveller.Span) : new BogiePos(null, 0);
        public double Speed(Car c) => TC(c).GetForwardSpeed();
        public bool Derailed(Car c) => TC(c).derailed;

        private static Coupler K(Car c, bool front) => front ? TC(c).frontCoupler : TC(c).rearCoupler;
        public Car CoupledTo(Car c, bool front) => K(c, front)?.coupledTo?.train is TrainCar o ? Wrap(o) : null;
        public bool TryCouple(Car c, bool front)
        {
            Coupler k = K(c, front);
            if (k == null) return false;
            if (!k.IsCoupled()) k.TryCouple();
            return k.IsCoupled();
        }
        public void Uncouple(Car c, bool front)
        {
            Coupler k = K(c, front);
            if (k?.coupledTo == null) return;
            k.IsCockOpen = false;
            k.coupledTo.IsCockOpen = false;
            k.Uncouple();
        }
        public void ConnectAir(List<Car> consist)
        {
            foreach (Car c in consist)
                foreach (Coupler k in new[] { TC(c).frontCoupler, TC(c).rearCoupler })
                    if (k?.coupledTo != null)
                    {
                        k.ConnectAirHose(k.coupledTo, false);
                        k.IsCockOpen = true;
                        k.coupledTo.IsCockOpen = true;
                    }
        }
        public float BrakePipe(Car c) => TC(c).brakeSystem == null ? 0 : (float)Reflect.Float(TC(c).brakeSystem, 0, null, "brakePipePressure", "brakePipe");
        public float BrakeCylinder(Car c) => TC(c).brakeSystem?.brakeCylinderPressure ?? 0;
        public void Handbrake(Car c, float v) => TC(c).brakeSystem?.SetHandbrakePosition(v, true);

        // ---------- points ----------
        public int Selected(Junction j) => realJ[j].selectedBranch;
        public void Throw(Junction j, int branch)
        {
            global::Junction rj = realJ[j];
            if (rj.selectedBranch != branch) rj.Switch(global::Junction.SwitchMode.REGULAR, (byte)branch);
        }

        // ---------- turntables: turned smoothly by Update ----------
        private readonly Dictionary<Turntable, (double target, double rate)> turning = new Dictionary<Turntable, (double, double)>();
        private readonly Dictionary<Turntable, double> turnSpeed = new Dictionary<Turntable, double>();
        public double TableAngle(Turntable t) => realT[t].currentYRotation;
        public void TurnTable(Turntable t, double target, double rate) => turning[t] = (target, rate);
        public bool TableLinked(Turntable t, TrackEnd spur)
        {
            RailTrack bridge = realT[t].Track;
            return (bridge.inBranch?.track != null && trackOf.TryGetValue(bridge.inBranch.track, out Track a) && a == spur.Track) ||
                   (bridge.outBranch?.track != null && trackOf.TryGetValue(bridge.outBranch.track, out Track b) && b == spur.Track);
        }

        // Every frame: turn tables a little at a time (speeding up and slowing down), never in one jump.
        public void Update(float dt)
        {
            foreach (var kv in turning.ToList())
            {
                TurntableRailTrack trt = realT[kv.Key];
                double a = trt.currentYRotation, d = Driver.DeltaAngle(a, kv.Value.target);
                turnSpeed.TryGetValue(kv.Key, out double sp);
                double stopDist = sp * sp / (2 * 1.5);
                sp = Math.Abs(d) <= stopDist ? Math.Max(0.2, sp - 1.5 * dt) : Math.Min(kv.Value.rate, sp + 1.5 * dt);
                double step = Math.Min(Math.Abs(d), sp * dt);
                turnSpeed[kv.Key] = sp;
                trt.targetYRotation = (float)(a + Math.Sign(d) * step);
                trt.RotateToTargetRotation();
                if (Math.Abs(d) <= 0.01) { turning.Remove(kv.Key); turnSpeed[kv.Key] = 0; }
            }
        }

        // ---------- controls ----------
        private readonly Dictionary<Car, GameControls> controls = new Dictionary<Car, GameControls>();
        public IControls Controls(Car loco)
        {
            if (controls.TryGetValue(loco, out GameControls k)) return k;
            var o = TC(loco).GetComponent<SimController>()?.controlsOverrider;
            if (o == null) return null;
            return controls[loco] = new GameControls(TC(loco), o);
        }

        private class GameControls : IControls
        {
            private readonly TrainCar car;
            private readonly BaseControlsOverrider o;
            public GameControls(TrainCar car, BaseControlsOverrider o) { this.car = car; this.o = o; }
            public void Throttle(float v) => o.Throttle?.Set(v);
            public void TrainBrake(float v) => o.Brake?.Set(v);
            public void IndependentBrake(float v) => o.IndependentBrake?.Set(v);
            public void DynamicBrake(float v) => o.DynamicBrake?.Set(v);
            public void Reverser(int dir) => o.Reverser?.Set(dir > 0 ? 1f : dir < 0 ? 0f : 0.5f);
            public void Sander(bool on) => o.Sander?.Set(on ? 1f : 0f);
            public bool HasDynamicBrake => o.DynamicBrake != null;
            private DV.HUD.LocoIndicatorReader Ind => car.loadedInterior?.GetComponent<DV.HUD.LocoIndicatorReader>();
            public float Amps => Ind?.amps?.Value ?? 0;
            public float AmpLimit => (car.carLivery?.id ?? "").ToUpperInvariant().Contains("DE2") ? 750 : 950;
            public float MotorTemp => Ind?.tmTemp?.Value ?? 0;
            public bool Slipping => Reflect.Bool(car, "WheelslipController", "IsWheelslipping", "wheelslip");
            public bool EngineRunning => (Ind?.engineRpm?.Value ?? 1000) > 100;
            public void StartEngine() => Reflect.CallStatic("StartupHelper", "Startup", car);
        }
    }

    // Small reflection helpers for game members not confirmed in other mods: logged once if missing.
    public static class Reflect
    {
        private static readonly HashSet<string> warned = new HashSet<string>();
        public static bool Bool(Component on, string typeName, params string[] members)
        {
            try
            {
                Component c = on.GetComponents<Component>().FirstOrDefault(x => x != null && x.GetType().Name == typeName);
                if (c == null) return false;
                foreach (string m in members)
                {
                    const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    object v = c.GetType().GetProperty(m, all)?.GetValue(c, null) ?? c.GetType().GetField(m, all)?.GetValue(c);
                    if (v is bool b) return b;
                    if (v is float f) return f > 0.1f;
                }
            }
            catch (Exception e) { Warn(typeName, e.Message); }
            return false;
        }
        // A number from obj (or from its member `via`), by the first of `names` that exists.
        public static double Float(object obj, double fallback, string via, params string[] names)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                if (via != null) obj = obj?.GetType().GetField(via, all)?.GetValue(obj) ?? obj?.GetType().GetProperty(via, all)?.GetValue(obj, null);
                if (obj == null) return fallback;
                foreach (string n in names)
                {
                    object v = obj.GetType().GetProperty(n, all)?.GetValue(obj, null) ?? obj.GetType().GetField(n, all)?.GetValue(obj);
                    if (v is float f) return f;
                    if (v is double d) return d;
                }
            }
            catch (Exception e) { Warn(via + "." + names[0], e.Message); }
            return fallback;
        }
        public static void CallStatic(string typeName, string method, object arg)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t;
                    try { t = a.GetTypes().FirstOrDefault(x => x.Name == typeName); } catch { continue; }
                    MethodInfo m = t?.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(x => x.Name == method && x.GetParameters().Length == 1);
                    if (m != null) { m.Invoke(null, new[] { arg }); return; }
                }
                Warn(typeName + "." + method, "not found");
            }
            catch (Exception e) { Warn(typeName + "." + method, e.Message); }
        }
        private static void Warn(string what, string why) { if (warned.Add(what)) Mod.Log($"(unverified game API) {what}: {why}"); }
    }
}
