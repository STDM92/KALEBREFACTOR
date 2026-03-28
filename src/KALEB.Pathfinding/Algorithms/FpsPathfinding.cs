using KALEB.Contracts;
using KALEB.Workspace;


using NLog;




namespace KALEB.Pathfinding;

public static class FpsPathfinding
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");


    public enum PathStrategy : byte
    {
        None = 0,
        FastPlanner = 1,
        AStarFallback = 2
    }

    public sealed record PathSearchResult(
        List<PointI2> Path,
        int TurnCount,
        int PathLengthSteps,
        float TotalCost,
        PathStrategy Strategy);

    public static PathSearchResult? FindPathFastOnly(
        GridMap map,
        float[,] costMap,
        PointI2 start,
        PointI2 goal,
        float turnPenalty = 20f,
        AStarPathfinding.FirstAxisPreference firstAxisPreference = AStarPathfinding.FirstAxisPreference.YFirst,
        float firstAxisBias = 0.25f)
    {
        ValidateInputs(map, costMap, start, goal);

        if (start.Equals(goal))
        {
            var trivialPath = new List<PointI2> { start };
            var trivialStats = CalculatePathStats(
                trivialPath,
                costMap,
                turnPenalty,
                firstAxisPreference,
                firstAxisBias);

            return new PathSearchResult(
                trivialPath,
                trivialStats.TurnCount,
                trivialStats.PathLengthSteps,
                trivialStats.TotalCost,
                PathStrategy.FastPlanner);
        }

        if (map.IsBlocked(goal))
            return null;

        PathSearchResult? best = null;

        var candidateCount = 0;

        foreach (var candidate in EnumerateFastCandidates(
                     map,
                     costMap,
                     start,
                     goal,
                     turnPenalty,
                     firstAxisPreference,
                     firstAxisBias))
        {
            candidateCount++;
            if (best is null || IsBetter(candidate, best))
            {
                best = candidate;
            }
        }


        return best;
    }

    public static PathSearchResult? FindPathFastWithFallback(
        GridMap map,
        float[,] costMap,
        PointI2 start,
        PointI2 goal,
        float turnPenalty = 3750f,
        AStarPathfinding.FirstAxisPreference firstAxisPreference = AStarPathfinding.FirstAxisPreference.YFirst,
        float firstAxisBias = 0.25f)
    {
        var fast = FindPathFastOnly(
            map,
            costMap,
            start,
            goal,
            turnPenalty,
            firstAxisPreference,
            firstAxisBias);

        if (fast is not null)
            return fast;

        uilogger.Info("Falling back to A* pathfinding.");
        var aStarPath = AStarPathfinding.FindPathManhattanWithTurnPenaltyAndCostMap(
            map,
            costMap,
            start,
            goal,
            turnPenalty,
            firstAxisPreference,
            firstAxisBias);

        if (aStarPath is null || aStarPath.Count == 0)
            return null;

        var stats = CalculatePathStats(
            aStarPath,
            costMap,
            turnPenalty,
            firstAxisPreference,
            firstAxisBias);

        return new PathSearchResult(
            aStarPath,
            stats.TurnCount,
            stats.PathLengthSteps,
            stats.TotalCost,
            PathStrategy.AStarFallback);
    }

    private static IEnumerable<PathSearchResult> EnumerateFastCandidates(
        GridMap map,
        float[,] costMap,
        PointI2 start,
        PointI2 goal,
        float turnPenalty,
        AStarPathfinding.FirstAxisPreference firstAxisPreference,
        float firstAxisBias)
    {
        foreach (var path in EnumerateDirectAndShiftedPaths(map, start, goal, firstAxisPreference))
        {
            if (path.Count == 0)
                continue;

            var stats = CalculatePathStats(
                path,
                costMap,
                turnPenalty,
                firstAxisPreference,
                firstAxisBias);

            yield return new PathSearchResult(
                path,
                stats.TurnCount,
                stats.PathLengthSteps,
                stats.TotalCost,
                PathStrategy.FastPlanner);
        }
    }

    private static IEnumerable<List<PointI2>> EnumerateDirectAndShiftedPaths(
        GridMap map,
        PointI2 start,
        PointI2 goal,
        AStarPathfinding.FirstAxisPreference firstAxisPreference)
    {
        switch (firstAxisPreference)
        {
            case AStarPathfinding.FirstAxisPreference.XFirst:
                foreach (var path in EnumerateXFirstCandidates(map, start, goal))
                    yield return path;

                foreach (var path in EnumerateYFirstCandidates(map, start, goal))
                    yield return path;
                break;

            case AStarPathfinding.FirstAxisPreference.YFirst:
                foreach (var path in EnumerateYFirstCandidates(map, start, goal))
                    yield return path;

                foreach (var path in EnumerateXFirstCandidates(map, start, goal))
                    yield return path;
                break;

            default:
                foreach (var path in EnumerateXFirstCandidates(map, start, goal))
                    yield return path;

                foreach (var path in EnumerateYFirstCandidates(map, start, goal))
                    yield return path;
                break;
        }
    }

    private static IEnumerable<List<PointI2>> EnumerateXFirstCandidates(
        GridMap map,
        PointI2 start,
        PointI2 goal)
    {
        var direct = TryBuildPathViaIntermediateXThenY(map, start, goal, goal.X);
        if (direct is not null)
            yield return direct;

        foreach (var x in EnumerateReachableXIntersection(map, start, goal))
        {
            if (x == start.X || x == goal.X)
                continue;

            var shifted = TryBuildPathViaIntermediateXThenY(map, start, goal, x);
            if (shifted is not null)
                yield return shifted;
        }
    }

    private static IEnumerable<List<PointI2>> EnumerateYFirstCandidates(
        GridMap map,
        PointI2 start,
        PointI2 goal)
    {
        var direct = TryBuildPathViaIntermediateYThenX(map, start, goal, goal.Y);
        if (direct is not null)
            yield return direct;

        foreach (var y in EnumerateReachableYIntersection(map, start, goal))
        {
            if (y == start.Y || y == goal.Y)
                continue;

            var shifted = TryBuildPathViaIntermediateYThenX(map, start, goal, y);
            if (shifted is not null)
                yield return shifted;
        }
    }

    private static IEnumerable<int> EnumerateReachableXIntersection(
        GridMap map,
        PointI2 start,
        PointI2 goal)
    {
        var fromStart = EnumerateReachableXsOnRow(map, start.Y, start.X).ToHashSet();
        var fromGoal = EnumerateReachableXsOnRow(map, goal.Y, goal.X).ToHashSet();

        foreach (var x in fromStart)
        {
            if (!fromGoal.Contains(x))
                continue;

            if (IsVerticalSegmentFree(map, x, start.Y, goal.Y))
                yield return x;
        }
    }

    private static IEnumerable<int> EnumerateReachableYIntersection(
        GridMap map,
        PointI2 start,
        PointI2 goal)
    {
        var fromStart = EnumerateReachableYsOnColumn(map, start.X, start.Y).ToHashSet();
        var fromGoal = EnumerateReachableYsOnColumn(map, goal.X, goal.Y).ToHashSet();

        foreach (var y in fromStart)
        {
            if (!fromGoal.Contains(y))
                continue;

            if (IsHorizontalSegmentFree(map, y, start.X, goal.X))
                yield return y;
        }
    }

    private static IEnumerable<int> EnumerateReachableXsOnRow(
        GridMap map,
        int y,
        int startX)
    {
        if (!map.InBounds(startX, y) || map.IsBlocked(new PointI2(startX, y)))
            yield break;

        yield return startX;

        for (var x = startX - 1; x >= 0; x--)
        {
            if (map.IsBlocked(new PointI2(x, y)))
                break;

            yield return x;
        }

        for (var x = startX + 1; x < map.Cols; x++)
        {
            if (map.IsBlocked(new PointI2(x, y)))
                break;

            yield return x;
        }
    }

    private static IEnumerable<int> EnumerateReachableYsOnColumn(
        GridMap map,
        int x,
        int startY)
    {
        if (!map.InBounds(x, startY) || map.IsBlocked(new PointI2(x, startY)))
            yield break;

        yield return startY;

        for (var y = startY - 1; y >= 0; y--)
        {
            if (map.IsBlocked(new PointI2(x, y)))
                break;

            yield return y;
        }

        for (var y = startY + 1; y < map.Rows; y++)
        {
            if (map.IsBlocked(new PointI2(x, y)))
                break;

            yield return y;
        }
    }

    private static List<PointI2>? TryBuildPathViaIntermediateXThenY(
        GridMap map,
        PointI2 start,
        PointI2 goal,
        int intermediateX)
    {
        var p1 = start;
        var p2 = new PointI2(intermediateX, start.Y);
        var p3 = new PointI2(intermediateX, goal.Y);
        var p4 = goal;

        if (!IsHorizontalSegmentFree(map, start.Y, p1.X, p2.X))
            return null;

        if (!IsVerticalSegmentFree(map, intermediateX, p2.Y, p3.Y))
            return null;

        if (!IsHorizontalSegmentFree(map, goal.Y, p3.X, p4.X))
            return null;

        return BuildExpandedPath(p1, p2, p3, p4);
    }

    private static List<PointI2>? TryBuildPathViaIntermediateYThenX(
        GridMap map,
        PointI2 start,
        PointI2 goal,
        int intermediateY)
    {
        var p1 = start;
        var p2 = new PointI2(start.X, intermediateY);
        var p3 = new PointI2(goal.X, intermediateY);
        var p4 = goal;

        if (!IsVerticalSegmentFree(map, start.X, p1.Y, p2.Y))
            return null;

        if (!IsHorizontalSegmentFree(map, intermediateY, p2.X, p3.X))
            return null;

        if (!IsVerticalSegmentFree(map, goal.X, p3.Y, p4.Y))
            return null;

        return BuildExpandedPath(p1, p2, p3, p4);
    }

    private static bool IsHorizontalSegmentFree(
        GridMap map,
        int y,
        int x1,
        int x2)
    {
        if (y < 0 || y >= map.Rows)
            return false;

        var minX = Math.Min(x1, x2);
        var maxX = Math.Max(x1, x2);

        for (var x = minX; x <= maxX; x++)
        {
            var p = new PointI2(x, y);
            if (!map.InBounds(p) || map.IsBlocked(p))
                return false;
        }

        return true;
    }

    private static bool IsVerticalSegmentFree(
        GridMap map,
        int x,
        int y1,
        int y2)
    {
        if (x < 0 || x >= map.Cols)
            return false;

        var minY = Math.Min(y1, y2);
        var maxY = Math.Max(y1, y2);

        for (var y = minY; y <= maxY; y++)
        {
            var p = new PointI2(x, y);
            if (!map.InBounds(p) || map.IsBlocked(p))
                return false;
        }

        return true;
    }

    private static List<PointI2> BuildExpandedPath(params PointI2[] waypoints)
    {
        var path = new List<PointI2>();
        if (waypoints.Length == 0)
            return path;

        path.Add(waypoints[0]);

        for (var i = 1; i < waypoints.Length; i++)
        {
            AppendAxisSegment(path, waypoints[i - 1], waypoints[i]);
        }

        return CompressDuplicateRuns(path);
    }

    private static void AppendAxisSegment(
        List<PointI2> path,
        PointI2 from,
        PointI2 to)
    {
        if (from.X != to.X && from.Y != to.Y)
            throw new ArgumentException("Only axis-aligned segments are supported.");

        if (from.X == to.X)
        {
            var step = Math.Sign(to.Y - from.Y);
            if (step == 0)
                return;

            for (var y = from.Y + step; y != to.Y + step; y += step)
            {
                path.Add(new PointI2(from.X, y));
            }

            return;
        }

        var xStep = Math.Sign(to.X - from.X);
        if (xStep == 0)
            return;

        for (var x = from.X + xStep; x != to.X + xStep; x += xStep)
        {
            path.Add(new PointI2(x, from.Y));
        }
    }

    private static List<PointI2> CompressDuplicateRuns(List<PointI2> path)
    {
        if (path.Count <= 1)
            return path;

        var result = new List<PointI2>(path.Count) { path[0] };

        for (var i = 1; i < path.Count; i++)
        {
            if (!path[i].Equals(path[i - 1]))
            {
                result.Add(path[i]);
            }
        }

        return result;
    }

    private static (int TurnCount, int PathLengthSteps, float TotalCost) CalculatePathStats(
        IReadOnlyList<PointI2> path,
        float[,] costMap,
        float turnPenalty,
        AStarPathfinding.FirstAxisPreference firstAxisPreference,
        float firstAxisBias)
    {
        if (path.Count == 0)
            return (0, 0, 0f);

        var pathLengthSteps = Math.Max(0, path.Count - 1);
        var turnCount = 0;
        var totalCost = 0f;

        for (var i = 1; i < path.Count; i++)
        {
            var current = path[i];
            totalCost += costMap[current.Y, current.X];
        }

        for (var i = 1; i < path.Count - 1; i++)
        {
            var a = path[i - 1];
            var b = path[i];
            var c = path[i + 1];

            var dx1 = b.X - a.X;
            var dy1 = b.Y - a.Y;
            var dx2 = c.X - b.X;
            var dy2 = c.Y - b.Y;

            if (dx1 != dx2 || dy1 != dy2)
            {
                turnCount++;
                totalCost += turnPenalty;
            }
        }

        totalCost += GetFirstAxisBias(path, firstAxisPreference, firstAxisBias);

        return (turnCount, pathLengthSteps, totalCost);
    }

    private static float GetFirstAxisBias(
        IReadOnlyList<PointI2> path,
        AStarPathfinding.FirstAxisPreference firstAxisPreference,
        float firstAxisBias)
    {
        if (path.Count < 2 || firstAxisBias <= 0f || firstAxisPreference == AStarPathfinding.FirstAxisPreference.None)
            return 0f;

        for (var i = 1; i < path.Count; i++)
        {
            var dx = path[i].X - path[i - 1].X;
            var dy = path[i].Y - path[i - 1].Y;

            if (dx == 0 && dy == 0)
                continue;

            var isHorizontal = dx != 0;
            var isVertical = dy != 0;

            return firstAxisPreference switch
            {
                AStarPathfinding.FirstAxisPreference.XFirst when isVertical => firstAxisBias,
                AStarPathfinding.FirstAxisPreference.YFirst when isHorizontal => firstAxisBias,
                _ => 0f
            };
        }

        return 0f;
    }

    private static bool IsBetter(PathSearchResult candidate, PathSearchResult currentBest)
    {
        if (Math.Abs(candidate.TotalCost - currentBest.TotalCost) > float.Epsilon)
            return candidate.TotalCost < currentBest.TotalCost;

        if (candidate.TurnCount != currentBest.TurnCount)
            return candidate.TurnCount < currentBest.TurnCount;

        if (candidate.PathLengthSteps != currentBest.PathLengthSteps)
            return candidate.PathLengthSteps < currentBest.PathLengthSteps;

        return candidate.Path.Count < currentBest.Path.Count;
    }

    private static void ValidateInputs(
        GridMap map,
        float[,] costMap,
        PointI2 start,
        PointI2 goal)
    {
        if (!map.InBounds(start))
            throw new ArgumentOutOfRangeException(nameof(start));

        if (!map.InBounds(goal))
            throw new ArgumentOutOfRangeException(nameof(goal));

        if (costMap.GetLength(0) != map.Rows || costMap.GetLength(1) != map.Cols)
            throw new ArgumentException("costMap dimensions must match GridMap.", nameof(costMap));
    }
}
