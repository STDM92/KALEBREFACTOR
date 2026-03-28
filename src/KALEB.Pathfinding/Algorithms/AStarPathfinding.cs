using KALEB.Contracts;
using KALEB.Workspace;

using NLog;

namespace KALEB.Pathfinding;

/// <summary>
///     A* pathfinding for grid maps. Supports 4-way (Manhattan) and 8-way (Octile) variants.
/// </summary>
public static class AStarPathfinding
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    public enum FirstAxisPreference : byte
    {
        None = 0,
        XFirst = 1,
        YFirst = 2
    }

    public static List<PointI2>? FindPathManhattanWithTurnPenaltyAndCostMap(
        GridMap map,
        float[,] costMap,
        PointI2 start,
        PointI2 goal,
        float turnPenalty = 10f,
        FirstAxisPreference firstAxisPreference = FirstAxisPreference.XFirst,
        float firstAxisBias = 0.25f)
    {
        if (!map.InBounds(start) || !map.InBounds(goal))
            return null;

        if (map.IsBlocked(goal))
            return null;

        int rows = map.Rows;
        int cols = map.Cols;

        if (costMap.GetLength(0) != rows || costMap.GetLength(1) != cols)
            throw new ArgumentException("costMap dimensions must match GridMap.Rows/Cols", nameof(costMap));

        var open = new PriorityQueue<NodeTurnCost, (float f, int h)>();
        var gScore = new Dictionary<(PointI2 p, Dir d), float>();
        var closed = new HashSet<(PointI2 p, Dir d)>();

        int h0 = Heuristics.Manhattan(start, goal);
        var startNode = new NodeTurnCost
        {
            P = start,
            G = 0f,
            F = h0,
            Parent = null,
            Heading = Dir.None
        };

        gScore[(start, Dir.None)] = 0f;
        open.Enqueue(startNode, (startNode.F, h0));

        while (open.Count > 0)
        {
            var cur = open.Dequeue();

            if (closed.Contains((cur.P, cur.Heading)))
                continue;

            if (gScore.TryGetValue((cur.P, cur.Heading), out var bestG) && Math.Abs(cur.G - bestG) > float.Epsilon)
                continue;

            if (cur.P.Equals(goal))
                return Reconstruct(cur);

            closed.Add((cur.P, cur.Heading));

            foreach (var n in GetNeighbors4Ordered(map, cur.P, firstAxisPreference))
            {
                if (!map.InBounds(n) || map.IsBlocked(n))
                    continue;

                float stepCost = costMap[n.Y, n.X];
                if (float.IsInfinity(stepCost))
                    continue;

                var nextDir = DirBetween(cur.P, n);

                float turnCostLocal = (cur.Heading == Dir.None || nextDir == cur.Heading)
                    ? 0f
                    : Math.Max(0f, turnPenalty);

                float axisBias = 0f;

                // Nur den ersten Schritt leicht bevorzugen.
                if (cur.Heading == Dir.None && firstAxisBias > 0f)
                {
                    bool isHorizontal = nextDir == Dir.East || nextDir == Dir.West;
                    bool isVertical = nextDir == Dir.North || nextDir == Dir.South;

                    switch (firstAxisPreference)
                    {
                        case FirstAxisPreference.XFirst:
                            if (isVertical)
                                axisBias = firstAxisBias;
                            break;

                        case FirstAxisPreference.YFirst:
                            if (isHorizontal)
                                axisBias = firstAxisBias;
                            break;
                    }
                }

                float tentativeG = cur.G + stepCost + turnCostLocal + axisBias;

                var key = (n, nextDir);
                if (!gScore.TryGetValue(key, out var knownG) || tentativeG < knownG)
                {
                    gScore[key] = tentativeG;
                    int h = Heuristics.Manhattan(n, goal);

                    var node = new NodeTurnCost
                    {
                        P = n,
                        G = tentativeG,
                        F = tentativeG + h,
                        Parent = cur,
                        Heading = nextDir
                    };

                    open.Enqueue(node, (node.F, h));
                }
            }
        }

        return null;
    }

    private static IEnumerable<PointI2> GetNeighbors4Ordered(
        GridMap map,
        PointI2 p,
        FirstAxisPreference firstAxisPreference)
    {
        if (firstAxisPreference == FirstAxisPreference.XFirst)
        {
            yield return new PointI2(p.X + 1, p.Y);
            yield return new PointI2(p.X - 1, p.Y);
            yield return new PointI2(p.X, p.Y - 1);
            yield return new PointI2(p.X, p.Y + 1);
        }
        else if (firstAxisPreference == FirstAxisPreference.YFirst)
        {
            yield return new PointI2(p.X, p.Y - 1);
            yield return new PointI2(p.X, p.Y + 1);
            yield return new PointI2(p.X + 1, p.Y);
            yield return new PointI2(p.X - 1, p.Y);
        }
        else
        {
            foreach (var n in map.Neighbors4(p))
                yield return n;
        }
    }

    private static List<PointI2> Reconstruct(NodeTurnCost goal)
    {
        var list = new List<PointI2>();
        for (var cur = goal; cur is not null; cur = cur.Parent!)
            list.Add(cur.P);

        list.Reverse();
        return list;
    }

    private sealed class NodeTurnCost
    {
        public float F;
        public float G;
        public Dir Heading;
        public PointI2 P;
        public NodeTurnCost? Parent;
    }

    // ========= Utilities =========

    /// <summary>Compress a 4-way path into straight segments along axes.</summary>
    public static List<Segment> CompressAxisRuns(IReadOnlyList<PointI2> path)
    {
        var segments = new List<Segment>();
        if (path == null || path.Count < 2)
        {
            return segments;
        }

        var segStart = path[0];
        var prev = path[0];
        var dir = path[1] - path[0];
        NormalizeDir(ref dir);

        for (var i = 1; i < path.Count; i++)
        {
            var cur = path[i];
            var step = cur - prev;
            NormalizeDir(ref step);
            if (!step.Equals(dir))
            {
                segments.Add(new Segment(segStart, prev));
                segStart = prev;
                dir = step;
            }

            prev = cur;
        }

        segments.Add(new Segment(segStart, prev));
        return segments;
    }

    private static void NormalizeDir(ref PointI2 d)
    {
        if (d.X != 0)
        {
            d = new PointI2(Math.Sign(d.X), 0);
        }
        else if (d.Y != 0)
        {
            d = new PointI2(0, Math.Sign(d.Y));
        }
        else
        {
            d = PointI2.Zero;
        }
    }

    /// =========== A*Star Manhatten with Turning Penalty =========
    private enum Dir : byte
    {
        None = 0,
        North = 1,
        South = 2,
        East = 3,
        West = 4
    }

    // Node variant that carries heading
    private sealed class NodeTurn
    {
        public int F;
        public int G;
        public Dir Heading;
        public PointI2 P;
        public NodeTurn? Parent;
    }

    private sealed class Node
    {
        public int F; // total estimated cost (G + H or scaled variant)
        public int G; // cost from start to this node (scaled for 8-way)
        public PointI2 P; // grid position
        public Node? Parent; // backpointer
    }

    public readonly record struct Segment(PointI2 From, PointI2 To);

    // ========= Heuristics =========

    public static class Heuristics
    {
        /// <summary>4-way Manhattan distance (unit costs).</summary>
        public static int Manhattan(PointI2 a, PointI2 b)
        {
            return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        }

        /// <summary>
        ///     Chebyshev distance (max(dx,dy)). Use only if 8-way with diagonal cost == straight cost.
        ///     (Not matching the scaled 1414/1000 costs below.)
        /// </summary>
        public static int Chebyshev(PointI2 a, PointI2 b)
        {
            return Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        /// <summary>
        ///     Octile distance scaled to int costs: straight=1000, diag≈1414.
        ///     Use with 8-way search where step costs are scaled the same way.
        /// </summary>
        public static int OctileScaled(PointI2 a, PointI2 b)
        {
            int dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
            int min = Math.Min(dx, dy), max = Math.Max(dx, dy);
            return 1000 * (max - min) + 1414 * min;
        }

        /// <summary>Dijkstra (no heuristic).</summary>
        public static int Zero(PointI2 a, PointI2 b)
        {
            return 0;
        }
    }

    private static Dir DirBetween(PointI2 from, PointI2 to)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y;
        if (dx > 0)
        {
            return Dir.East;
        }

        if (dx < 0)
        {
            return Dir.West;
        }

        if (dy > 0)
        {
            return Dir.South; // NOTE: your grid Y grows downward; swap if you use Y-up
        }

        if (dy < 0)
        {
            return Dir.North;
        }

        return Dir.None;
    }
}
