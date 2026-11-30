using System;
using System.Collections.Generic;

namespace DVAutoPilot
{
    // The mod's own picture of the railway. Everything outside Game/ works on these and on IGame only, so the
    // same code runs in Derail Valley (Game/GameWorld.cs) and in the test simulator (tests/Sim/SimGame.cs).

    public struct Vec
    {
        public double X, Y, Z;
        public Vec(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vec operator +(Vec a, Vec b) => new Vec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec operator -(Vec a, Vec b) => new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec operator *(Vec a, double k) => new Vec(a.X * k, a.Y * k, a.Z * k);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double FlatDist(Vec o) => Math.Sqrt((X - o.X) * (X - o.X) + (Z - o.Z) * (Z - o.Z));
    }

    // One end of a track. Side 0 is the "in" end (span 0), side 1 the "out" end (span = Length).
    public sealed class TrackEnd
    {
        public Track Track;
        public int Side;
        public Junction Junction;   // the points this end is part of, if any
        public TrackEnd Plain;      // or the end it simply joins
        public Turntable Table;     // or the turntable pit it faces
        public double TableAngle;   // bridge angle (degrees) that lines up with this end
        public TrackEnd(Track t, int side) { Track = t; Side = side; }
        public override string ToString() => $"{Track.Name}/{(Side == 0 ? "in" : "out")}";
    }

    public sealed class Track
    {
        public int Id;
        public string Name;
        public double Length;
        public string Yard = "", Type = "";   // from the game's track ID: e.g. "SM", "S" (storage), "L", "P", "O", "I", "M"
        public readonly TrackEnd In, Out;
        public Turntable Bridge;              // this track is a turntable bridge
        public bool Stall;                    // a roundhouse stall
        public List<Zone> Limits = new List<Zone>(); // speed limits along the track (metres from the in end)
        public Vec[] Points;                  // shape, for the map and positions
        public Track(int id, string name, double length)
        {
            Id = id; Name = name; Length = length;
            In = new TrackEnd(this, 0); Out = new TrackEnd(this, 1);
        }
        public TrackEnd End(int side) => side == 0 ? In : Out;
        public bool Generic => Yard == "";
        public override string ToString() => Name;
    }

    public struct Zone
    {
        public double From, To; // metres from the in end
        public double Kmh;
        public Zone(double from, double to, double kmh) { From = from; To = to; Kmh = kmh; }
    }

    public sealed class Junction
    {
        public int Id;
        public string Name;
        public TrackEnd In;                          // the common (toe) end
        public List<TrackEnd> Out = new List<TrackEnd>(); // the branches
        public Vec Pos;
        public override string ToString() => Name ?? ("J" + Id);
    }

    public sealed class Turntable
    {
        public int Id;
        public string Name;
        public Track Bridge;
        public List<TrackEnd> Spurs = new List<TrackEnd>(); // track ends facing the pit, each with its TableAngle
        public Vec Center;
    }

    public sealed class Car
    {
        public string Id;
        public string Type;        // livery id, e.g. "LocoDE2", "FlatbedEmpty"
        public double Length;      // m, buffer to buffer
        public double Mass;        // t
        public bool IsLoco, IsTender, Steam;
        public object Handle;      // the game's TrainCar (or the simulator's car)
        public override string ToString() => Id;
    }

    // Where a bogie stands.
    public struct BogiePos
    {
        public Track Track;
        public double Span;        // metres from the track's in end
        public BogiePos(Track t, double s) { Track = t; Span = s; }
    }

    public interface IControls
    {
        void Throttle(float v);
        void TrainBrake(float v);
        void IndependentBrake(float v);
        void DynamicBrake(float v);
        void Reverser(int dir);          // +1 forward (cab first), -1 reverse, 0 neutral
        void Sander(bool on);
        bool HasDynamicBrake { get; }
        float Amps { get; }              // 0 if unknown
        float AmpLimit { get; }
        float MotorTemp { get; }         // °C, 0 if unknown
        bool Slipping { get; }
        bool EngineRunning { get; }
        void StartEngine();
    }

    // Everything the mod asks of the game.
    public interface IGame
    {
        double Now { get; }
        void Log(string line);

        IReadOnlyList<Track> Tracks { get; }
        IReadOnlyList<Junction> Junctions { get; }
        IReadOnlyList<Turntable> Turntables { get; }
        IEnumerable<Car> Cars { get; }
        Car PlayerLoco { get; }

        // Cars in coupling order, from one end of the train to the other.
        List<Car> Consist(Car c);
        BogiePos FrontBogie(Car c);
        BogiePos RearBogie(Car c);
        double Speed(Car c);              // m/s along the car's front
        bool Derailed(Car c);

        Car CoupledTo(Car c, bool front);
        bool TryCouple(Car c, bool front);
        void Uncouple(Car c, bool front);
        void ConnectAir(List<Car> consist);
        float BrakePipe(Car c);           // bar
        float BrakeCylinder(Car c);       // bar
        void Handbrake(Car c, float v);

        int Selected(Junction j);
        void Throw(Junction j, int branch);

        double TableAngle(Turntable t);   // degrees
        void TurnTable(Turntable t, double targetAngle, double degPerSecond);
        bool TableLinked(Turntable t, TrackEnd spur);

        IControls Controls(Car loco);
    }
}
