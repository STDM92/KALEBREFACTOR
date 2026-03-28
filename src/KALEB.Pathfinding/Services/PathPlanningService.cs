using System.Diagnostics;

using KALEB.Contracts;
using KALEB.ImageProcessor;
using KALEB.Workspace;

using NLog;

namespace KALEB.Pathfinding;

public sealed class PathPlanningServiceAStar : IPathPlanningService
{
    private const float ScalingFactor = 1.0f;

    private readonly IStackImageProcessor _imageProcessor;
    private readonly string _plannerKey; // "astar" or "fps"
    private readonly float _turnPenalty;
    private readonly AStarPathfinding.FirstAxisPreference _firstAxisPreference;
    private readonly float _firstAxisBias;

    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // Default constructor keeps previous behavior (A* only with default penalties)
    public PathPlanningServiceAStar(IStackImageProcessor imageProcessor)
        : this(imageProcessor, "astar", 20f, AStarPathfinding.FirstAxisPreference.XFirst, 0.25f)
    { }

    public PathPlanningServiceAStar(
        IStackImageProcessor imageProcessor,
        string? plannerKey,
        float turnPenalty,
        AStarPathfinding.FirstAxisPreference firstAxisPreference,
        float firstAxisBias)
    {
        _imageProcessor = imageProcessor ?? throw new ArgumentNullException(nameof(imageProcessor));

        // Normalize/sanitize provided values
        var key = (plannerKey ?? "astar").Trim().ToLowerInvariant();
        _plannerKey = key is "fps" or "astar" ? key : "astar";
        _turnPenalty = Math.Max(0f, turnPenalty);
        _firstAxisBias = Math.Max(0f, firstAxisBias);
        _firstAxisPreference =
            Enum.IsDefined(typeof(AStarPathfinding.FirstAxisPreference), firstAxisPreference) &&
            firstAxisPreference != AStarPathfinding.FirstAxisPreference.None
                ? firstAxisPreference
                : AStarPathfinding.FirstAxisPreference.XFirst;
    }

    // UPDATED: No more Task<>, no more Async suffix
    public MotionPlanResult BuildMotionPlan(
        WorkspaceModel workspace,
        CancellationToken ct = default)
    {
        var ws = workspace;
        logger.Info(
            "Planner mode='{0}', TurnPenalty={1}, FirstAxisPreference={2}, FirstAxisBias={3}",
            _plannerKey,
            _turnPenalty,
            _firstAxisPreference,
            _firstAxisBias);
        var goalPoint = ws.GoalPointMm;

        var (waypoints, selectedStack, workspaceImg) = PickNextStackAndPlanPath(goalPoint, ws, ct);
        if (waypoints is null || waypoints.Count == 0 || selectedStack is not { } stackId)
        {
            // Removed Task.FromResult() wrapper
            return new MotionPlanResult(
                selectedStack,
                false,
                "No path found.",
                [],
                null,
                null,
                null,
                null,
                null,
                workspaceImg,
                ws.Picture.ImageBytes
            );
        }

        (double xMm, double yMm)? posMm = null;
        double? rotDeg = null;
        double? rotDegOffsetDeg = null;

        if (TryGetStackPoseMm(ws, stackId, out var centerMm, out var rotationDeg, out double rotationDegOffsetDeg))
        {
            posMm = (centerMm.xMm, centerMm.yMm);
            rotDeg = rotationDeg;
            rotDegOffsetDeg = rotationDegOffsetDeg;
        }

        // Removed Task.FromResult() wrapper
        return new MotionPlanResult(
            stackId,
            true,
            null,
            waypoints,
            GetStackSizeMm(ws, stackId),
            posMm,
            rotDeg,
            rotDegOffsetDeg,
            GetLugOffsetMm(ws, stackId),
            workspaceImg,
            ws.Picture.ImageBytes
        );
    }

    //==============================================================================================================
    // ----------------------------------------------- main methods -----------------------------------------------
    //==============================================================================================================


    private (List<(double xMm, double yMm)>? waypointsMm, int? stackId, byte[]? workspaceImg)
        PickNextStackAndPlanPath(
            (double xMm, double yMm)? goalPoint,
            WorkspaceModel workspace,
            CancellationToken ct)
    {
        if (goalPoint is null)
            return (null, null, null);

        var goal = goalPoint.Value;
        var availableCandidates = GetAvailableCandidatesSortedByGoalDistance(workspace, goal);

        if (availableCandidates.Count == 0)
            return (null, null, workspace.Picture.ImageBytes);

        var timestamp = Stopwatch.GetTimestamp();
        if (_plannerKey == "fps")
        {
            var bestFastCandidate = EvaluateCandidates(
                availableCandidates,
                workspace,
                goal,
                ct,
                useFastPlanner: true);

            if (bestFastCandidate is not null)
            {
                workspace.ReplacePng(bestFastCandidate.RawWorkspaceImage);
                var elapsedWithFallback = Stopwatch.GetElapsedTime(timestamp);
                uilogger.Info("Planner=fps: fast path found (stack {0}). Time to find path was {1:F3}ms", bestFastCandidate.StackId, elapsedWithFallback.TotalMilliseconds);
                return (bestFastCandidate.WaypointsMm, bestFastCandidate.StackId, bestFastCandidate.DebugWorkspaceImage);
            }

            uilogger.Info("Planner=fps: no fast path found for any stack -> global fallback to A*.");
        }

        // Either mode is 'astar' or fps fast stage failed globally: run A* for all
        var bestAStarCandidate = EvaluateCandidates(
            availableCandidates,
            workspace,
            goal,
            ct,
            useFastPlanner: false);

        if (bestAStarCandidate is null)
        {
            logger.Warn("A*: no valid path found for any available stack.");
            return (null, null, workspace.Picture.ImageBytes);
        }

        workspace.ReplacePng(bestAStarCandidate.RawWorkspaceImage);
        var elapsed = Stopwatch.GetElapsedTime(timestamp);
        logger.Info("Planner={0}: selected stack {1} with A*. Time to find path was {2:F3}ms", _plannerKey, bestAStarCandidate.StackId, elapsed.TotalMilliseconds);
        return (bestAStarCandidate.WaypointsMm, bestAStarCandidate.StackId, bestAStarCandidate.DebugWorkspaceImage);
    }

    private List<StackCandidate> GetAvailableCandidatesSortedByGoalDistance(
        WorkspaceModel workspace,
        (double xMm, double yMm) goal)
    {
        return workspace.StacksById
            .Select(kv =>
            {
                var id = kv.Key;
                var stack = kv.Value;
                var dx = stack.StackPositionXmm - goal.xMm;
                var dy = stack.StackPositionYmm - goal.yMm;
                var goalDistance = Math.Sqrt(dx * dx + dy * dy);

                return new StackCandidate(id, goalDistance);
            })
            .Where(candidate =>
                TryIfStackAvailable(workspace, candidate.StackId, out var state) &&
                state == "StackAvailable")
            .OrderBy(candidate => candidate.GoalDistanceMm)
            .ThenBy(candidate => candidate.StackId)
            .ToList();
    }

    private PathCandidateEvaluation? EvaluateCandidates(
        IReadOnlyList<StackCandidate> candidates,
        WorkspaceModel workspace,
        (double xMm, double yMm) goal,
        CancellationToken ct,
        bool useFastPlanner)
    {
        PathCandidateEvaluation? best = null;

        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();

            var evaluation = EvaluateSingleCandidate(workspace, candidate, goal, useFastPlanner);
            if (evaluation is null)
                continue;

            if (best is null || IsBetterCandidate(evaluation, best))
            {
                best = evaluation;
            }
        }

        return best;
    }

    private PathCandidateEvaluation? EvaluateSingleCandidate(
        WorkspaceModel workspace,
        StackCandidate candidate,
        (double xMm, double yMm) goal,
        bool useFastPlanner)
    {
        if (!TryGetStackPoseMm(workspace, candidate.StackId, out var start, out _, out _))
        {
            logger.Debug("Skipping stack {0}: pose unavailable.", candidate.StackId);
            return null;
        }

        var startCell = new PointI2(
            (int)Math.Round(start.yMm),
            (int)Math.Round(start.xMm));

        var startCellScaled = startCell.ScaleDown(ScalingFactor);

        var goalCell = new PointI2(
            (int)Math.Round(goal.yMm),
            (int)Math.Round(goal.xMm));

        var goalCellScaled = goalCell.ScaleDown(ScalingFactor);

        var (occupancyGridMap, costMap, coloredWorkScene, newRawImage) =
            _imageProcessor.CreateGridAndCostMap(ScalingFactor, workspace, startCell, candidate.StackId);


        var map = GridMap.FromOccupancy(occupancyGridMap);

        if (useFastPlanner)
        {
            var fastResult = FpsPathfinding.FindPathFastOnly(
                map,
                costMap,
                startCellScaled,
                goalCellScaled,
                turnPenalty: _turnPenalty,
                firstAxisPreference: _firstAxisPreference,
                firstAxisBias: _firstAxisBias);


            if (fastResult is null || fastResult.Path.Count == 0)
            {
                logger.Debug("Fast Planner: no path found for stack {0}.", candidate.StackId);
                return null;
            }

            var (waypoints, waypointsMm) = ConvertGridPathToCenterWaypointsMmCompressed(
                fastResult.Path,
                ScalingFactor);

            var debugWorkspaceImage = _imageProcessor.AddPathWithSegmentLegend(coloredWorkScene, waypoints, 1);

            logger.Debug(
                "Fast Planner candidate stack {0}: turns={1}, steps={2}, score={3:F2}, goalDistance={4:F2} mm.",
                candidate.StackId,
                fastResult.TurnCount,
                fastResult.PathLengthSteps,
                fastResult.TotalCost,
                candidate.GoalDistanceMm);

            return new PathCandidateEvaluation(
                candidate.StackId,
                candidate.GoalDistanceMm,
                fastResult.TurnCount,
                fastResult.PathLengthSteps,
                fastResult.TotalCost,
                waypointsMm,
                debugWorkspaceImage,
                newRawImage);
        }

        var timestamp = Stopwatch.GetTimestamp();

        var pathCells = AStarPathfinding.FindPathManhattanWithTurnPenaltyAndCostMap(
            map,
            costMap,
            startCellScaled,
            goalCellScaled,
            turnPenalty: _turnPenalty,
            firstAxisPreference: _firstAxisPreference,
            firstAxisBias: _firstAxisBias);

        if (pathCells is null || pathCells.Count == 0)
        {
            var timeNoPath = Stopwatch.GetElapsedTime(timestamp);
            uilogger.Debug("A*: no path found for stack {0}. Search time was {1}ms.", candidate.StackId, timeNoPath.TotalMilliseconds);
            return null;
        }

        var elapsed = Stopwatch.GetElapsedTime(timestamp);
        uilogger.Debug("A*: path found for stack {0} in {1:F3}ms.", candidate.StackId, elapsed.TotalMilliseconds);
        var stats = CalculatePathStats(pathCells, costMap, _turnPenalty);
        var (aStarWaypoints, aStarWaypointsMm) = ConvertGridPathToCenterWaypointsMmCompressed(pathCells, ScalingFactor);
        var aStarDebugWorkspaceImage = _imageProcessor.AddPathWithSegmentLegend(coloredWorkScene, aStarWaypoints, 1);

        logger.Debug(
            "A* candidate stack {0}: turns={1}, steps={2}, score={3:F2}, goalDistance={4:F2} mm.",
            candidate.StackId,
            stats.TurnCount,
            stats.PathLengthSteps,
            stats.TotalCost,
            candidate.GoalDistanceMm);

        return new PathCandidateEvaluation(
            candidate.StackId,
            candidate.GoalDistanceMm,
            stats.TurnCount,
            stats.PathLengthSteps,
            stats.TotalCost,
            aStarWaypointsMm,
            aStarDebugWorkspaceImage,
            newRawImage);
    }

    private static bool IsBetterCandidate(
        PathCandidateEvaluation candidate,
        PathCandidateEvaluation currentBest)
    {
        if (Math.Abs(candidate.TotalCost - currentBest.TotalCost) > float.Epsilon)
            return candidate.TotalCost < currentBest.TotalCost;


        if (candidate.PathLengthSteps != currentBest.PathLengthSteps)
            return candidate.PathLengthSteps < currentBest.PathLengthSteps;

        if (candidate.TurnCount != currentBest.TurnCount)
            return candidate.TurnCount < currentBest.TurnCount;

        if (Math.Abs(candidate.GoalDistanceMm - currentBest.GoalDistanceMm) > double.Epsilon)
            return candidate.GoalDistanceMm < currentBest.GoalDistanceMm;

        return candidate.StackId < currentBest.StackId;
    }

    //==============================================================================================================

    private static (int TurnCount, int PathLengthSteps, float TotalCost) CalculatePathStats(
        IReadOnlyList<PointI2> pathCells,
        float[,] costMap,
        float turnPenalty)
    {
        if (pathCells.Count == 0)
            return (0, 0, 0f);

        var pathLengthSteps = Math.Max(0, pathCells.Count - 1);
        var turnCount = 0;
        var totalCost = 0f;

        for (var i = 1; i < pathCells.Count; i++)
        {
            var current = pathCells[i];
            totalCost += costMap[current.Y, current.X];
        }

        for (var i = 1; i < pathCells.Count - 1; i++)
        {
            var a = pathCells[i - 1];
            var b = pathCells[i];
            var c = pathCells[i + 1];

            var dx1 = b.X - a.X;
            var dy1 = b.Y - a.Y;
            var dx2 = c.X - b.X;
            var dy2 = c.Y - b.Y;

            if (dx1 != dx2 || dy1 != dy2)
            {
                turnCount++;
                totalCost += Math.Max(0f, turnPenalty);
            }
    }

        return (turnCount, pathLengthSteps, totalCost);
    }

    private static (IReadOnlyList<PointI2>, List<(double xMm, double yMm)>) ConvertGridPathToCenterWaypointsMmCompressed(
        IReadOnlyList<PointI2> pathCellsUnscaled,
        float scalingFactor)
    {
        if (pathCellsUnscaled.Count == 0) return ([], []);

        var pts = new List<PointI2>();

        pts.Add(pathCellsUnscaled[0]);

        for (int i = 1; i < pathCellsUnscaled.Count - 1; i++)
        {
            var a = pathCellsUnscaled[i - 1];
            var b = pathCellsUnscaled[i];
            var c = pathCellsUnscaled[i + 1];

            var dx1 = b.X - a.X;
            var dy1 = b.Y - a.Y;
            var dx2 = c.X - b.X;
            var dy2 = c.Y - b.Y;

            if (dx1 != dx2 || dy1 != dy2)
                pts.Add(b);
        }

        pts.Add(pathCellsUnscaled[^1]);

        var outMm = new List<(double xMm, double yMm)>(pts.Count);
        var outPoints = new List<PointI2>(pts.Count);

        foreach (var p in pts)
        {
            outMm.Add((p.Y / scalingFactor, p.X / scalingFactor));
            outPoints.Add(new PointI2((int)Math.Round(p.Y / scalingFactor), (int)Math.Round(p.X / scalingFactor)));
        }

        return (outPoints, outMm);
    }

    //==============================================================================================================
    // --------------------------------------------- helper methods ------------------------------------------------
    //==============================================================================================================

    private sealed record StackCandidate(
        int StackId,
        double GoalDistanceMm);

    private sealed record PathCandidateEvaluation(
        int StackId,
        double GoalDistanceMm,
        int TurnCount,
        int PathLengthSteps,
        float TotalCost,
        List<(double xMm, double yMm)> WaypointsMm,
        byte[] DebugWorkspaceImage,
        byte[] RawWorkspaceImage);

    private static (double sxMm, double syMm)? GetStackSizeMm(WorkspaceModel ws, int stackId)
    {
        if (ws.StacksById.TryGetValue(stackId, out var s))
        {
            return (s.DimXmm, s.DimYmm);
        }

        return null;
    }

    private static bool TryGetStackPoseMm(
        WorkspaceModel workspace,
        int stackId,
        out (double xMm, double yMm) centerMm,
        out double rotationDeg,
        out double rotationOffsetDeg)
    {
        if (workspace.TryGetStackPoseMm(stackId, out var c, out var r, out var ro))
        {
            centerMm = (c.x, c.y);
            rotationDeg = r;
            rotationOffsetDeg = ro;
            return true;
        }

        centerMm = default;
        rotationDeg = 0;
        rotationOffsetDeg = 0;
        return false;
    }

    private static bool TryIfStackAvailable(
        WorkspaceModel workspace,
        int stackId,
        out string stackState)
    {
        if (workspace.TryGetStackState(stackId, out string state))
        {
            stackState = state;
            return true;
        }

        stackState = "NA";
        return false;
    }

    private static double? GetLugOffsetMm(WorkspaceModel ws, int stackId)
    {
        if (ws.StacksById.TryGetValue(stackId, out var s))
        {
            return s.LugOffset;
        }

        return null;
    }
}
