using System;
using System.Collections.Generic;
using System.Linq;

namespace DVAutoPilot
{
    public enum LegEnd { Stop, Reverse, Turntable, Couple }

    public class Goal
    {
        public Track Track;
        public bool? ExitsOut;          // which way to be travelling on the goal track
        public int? Dir;                // +1 cab first, -1 cab trailing, on arrival
        public LegEnd End = LegEnd.Stop;
        public HashSet<Track> Avoid;    // may only be entered as the goal itself, from the right end
        public HashSet<Track> Block;    // may not be entered at all
        public double? StopInto;        // how far into the goal track the lead stops (null: middle)
        public bool CabFirst = true;    // prefer routes that run cab first
        public Goal With(HashSet<Track> block) =>
            new Goal { Track = Track, ExitsOut = ExitsOut, Dir = Dir, End = End, Avoid = Avoid, Block = block, StopInto = StopInto, CabFirst = CabFirst };
    }

    public class Step
    {
        public Track Track;
        public bool ExitsOut;           // direction of travel on this track
        public Junction Junction;       // points crossed to get onto it (null for the first step and plain joins)
        public int Branch;
        public bool FromTable;          // came onto it across a turntable pit
        public double Length => Track.Length;
        public override string ToString() => Track.Name + (ExitsOut ? ">" : "<");
    }

    public class Leg
    {
        public List<Step> Steps = new List<Step>();
        public int Dir;                 // +1 cab first, -1 cab trailing
        public LegEnd End;
    }

    public class Start
    {
        public Track Track;
        public bool ExitsOut;
        public int Dir;
        public double Remaining;        // metres from the lead to the end of the track we're heading for
        public bool CanBeGoal = true;
    }

    public static class Planner
    {
        public const double ReversePenalty = 150;
        public const double TurntablePenalty = 250;
        public const double ReverseMargin = 15;
        public const double TrailingAllowance = 1000; // cab trailing is fine for this far (short shunts)

        private class Node
        {
            public Track Track; public bool ExitsOut; public int Dir; public bool GoalOk;
            public int Parent = -1; public Junction Junction; public int Branch; public bool Reversed, FromTable;
            public double Cost;
        }

        // The cheapest legs to the goal (null if none). `trailing`: metres run cab trailing.
        public static List<Leg> Plan(List<Start> starts, Goal goal, double trainLength, out double cost, out double trailing)
        {
            List<Leg> best = Search(starts, goal, trainLength, 1, out cost);
            trailing = Trailing(best);
            if (best == null || !goal.CabFirst || trailing <= TrailingAllowance) return best;
            // Too much running cab trailing: look again with it costed heavily (finds a turntable or wye).
            List<Leg> turned = Search(starts, goal, trainLength, 6, out double c2);
            double t2 = Trailing(turned);
            if (turned != null && t2 < trailing)
            {
                cost = c2;
                trailing = t2;
                return turned;
            }
            return best;
        }

        public static double Trailing(List<Leg> legs) =>
            legs == null ? 0 : legs.Where(l => l.Dir < 0).Sum(l => l.Steps.Skip(1).Sum(s => s.Length));

        private static List<Leg> Search(List<Start> starts, Goal goal, double trainLength, double trailFactor, out double cost)
        {
            cost = double.PositiveInfinity;
            var nodes = new List<Node>();
            var heap = new Heap();
            var closed = new HashSet<(Track, bool, int, bool)>();
            foreach (Start s in starts)
            {
                nodes.Add(new Node { Track = s.Track, ExitsOut = s.ExitsOut, Dir = s.Dir, GoalOk = s.CanBeGoal, Cost = 0 });
                heap.Push(nodes.Count - 1, s.Dir < 0 ? s.Remaining * trailFactor : 0);
            }

            while (heap.Count > 0)
            {
                int id = heap.Pop(out double c);
                Node n = nodes[id];
                if (!closed.Add((n.Track, n.ExitsOut, n.Dir, n.GoalOk))) continue;

                if (n.GoalOk && n.Track == goal.Track && (goal.ExitsOut == null || goal.ExitsOut == n.ExitsOut) && (goal.Dir == null || goal.Dir == n.Dir))
                {
                    cost = c;
                    return Build(nodes, id, goal.End);
                }
                if (n.Parent >= 0 && goal.Avoid != null && goal.Avoid.Contains(n.Track) && n.Track != goal.Track) continue;

                double factor = n.Dir < 0 ? trailFactor : 1;
                foreach (Graph.Edge e in Graph.Next(n.Track, n.ExitsOut))
                {
                    Track next = e.Enter.Track;
                    if (goal.Block != null && goal.Block.Contains(next) && next != goal.Track) continue;
                    if (goal.Avoid != null && goal.Avoid.Contains(next) && !(next == goal.Track && (goal.ExitsOut == null || goal.ExitsOut == e.ExitsOut))) continue;
                    double extra = 0;
                    if (e.Turntable)
                    {
                        Track bridge = next.Bridge != null ? next : n.Track;
                        if (trainLength > bridge.Length - 1) continue; // only what fits on the bridge
                        if (next.Bridge != null) extra = TurntablePenalty;
                    }
                    nodes.Add(new Node { Track = next, ExitsOut = e.ExitsOut, Dir = n.Dir, GoalOk = true, Parent = id,
                                         Junction = e.Junction, Branch = e.Branch, FromTable = e.Turntable && n.Track.Bridge != null });
                    heap.Push(nodes.Count - 1, c + next.Length * factor + extra);
                }

                // Reverse: on a track we drove onto, that the whole train fits on (never the bridge).
                bool startNode = n.Parent < 0;
                double room = startNode ? 0 : n.Track.Length;
                if (!startNode && n.Track.Bridge == null && room >= trainLength + ReverseMargin &&
                    (goal.Avoid == null || !goal.Avoid.Contains(n.Track)))
                {
                    nodes.Add(new Node { Track = n.Track, ExitsOut = !n.ExitsOut, Dir = -n.Dir, Parent = id, Reversed = true,
                                         GoalOk = goal.End != LegEnd.Couple });
                    heap.Push(nodes.Count - 1, c + ReversePenalty);
                }
            }
            return null;
        }

        private static List<Leg> Build(List<Node> nodes, int id, LegEnd finalEnd)
        {
            var chain = new List<Node>();
            for (int i = id; i >= 0; i = nodes[i].Parent) chain.Add(nodes[i]);
            chain.Reverse();
            var legs = new List<Leg>();
            var leg = new Leg { Dir = chain[0].Dir };
            leg.Steps.Add(new Step { Track = chain[0].Track, ExitsOut = chain[0].ExitsOut });
            for (int i = 1; i < chain.Count; i++)
            {
                Node n = chain[i];
                if (n.Reversed || n.FromTable)
                {
                    leg.End = n.Reversed ? LegEnd.Reverse : LegEnd.Turntable;
                    legs.Add(leg);
                    leg = new Leg { Dir = n.Dir };
                    if (n.Reversed)
                    {
                        leg.Steps.Add(new Step { Track = n.Track, ExitsOut = n.ExitsOut });
                        continue;
                    }
                    // Off the bridge: the new leg starts on the bridge, then crosses the pit.
                    Node b = chain[i - 1];
                    leg.Steps.Add(new Step { Track = b.Track, ExitsOut = b.ExitsOut });
                }
                leg.Steps.Add(new Step { Track = n.Track, ExitsOut = n.ExitsOut, Junction = n.Junction, Branch = n.Branch, FromTable = n.FromTable || (n.Track.Bridge != null) });
            }
            leg.End = finalEnd;
            legs.Add(leg);
            return legs;
        }

        // A small binary min-heap of (node id, cost).
        private class Heap
        {
            private readonly List<(int id, double c)> a = new List<(int, double)>();
            public int Count => a.Count;
            public void Push(int id, double c)
            {
                a.Add((id, c));
                for (int i = a.Count - 1; i > 0;)
                {
                    int p = (i - 1) / 2;
                    if (a[p].c <= a[i].c) break;
                    var tmp = a[p]; a[p] = a[i]; a[i] = tmp;
                    i = p;
                }
            }
            public int Pop(out double c)
            {
                var top = a[0];
                a[0] = a[a.Count - 1];
                a.RemoveAt(a.Count - 1);
                for (int i = 0; ;)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < a.Count && a[l].c < a[m].c) m = l;
                    if (r < a.Count && a[r].c < a[m].c) m = r;
                    if (m == i) break;
                    var tmp = a[m]; a[m] = a[i]; a[i] = tmp;
                    i = m;
                }
                c = top.c;
                return top.id;
            }
        }
    }
}
