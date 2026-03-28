using KALEB.ImageProcessor;
using KALEB.Pathfinding;
using KALEB.Workspace;

using NLog;

namespace KALEB.RobotController;

/// <summary>
/// Builds a sequence of robot push "step packages" from a motion plan.
/// Each step package contains an absolute TCP start pose, TCP end pose, and the commanded translation (dx,dy) in mm.
/// </summary>
/// <remarks>
/// Coordinate frames used in this planner:
/// <list type="bullet">
/// <item><description><b>WORLD</b>: The pallet/workspace coordinate system (your waypoints and deltas live here).</description></item>
/// <item><description><b>STACK-LOCAL</b>: A coordinate system attached to the stack. <b>Important:</b> stack-local +X is defined by the lug direction (not by long/short side).</description></item>
/// </list>
///
/// Dimensional meaning:
/// <list type="bullet">
/// <item><description><c>dimX</c> is the stack size along stack-local +X (lug direction).</description></item>
/// <item><description><c>dimY</c> is the stack size along stack-local +Y (perpendicular to lug direction).</description></item>
/// </list>
///
/// Key idea:
/// We derive the contacted face from the WORLD push direction, then convert that face normal into STACK-LOCAL.
/// This ensures we always pick the correct half-dimension (dimX/2 vs dimY/2) for the approach distance,
/// regardless of stack rotation, and avoids the classic "X pushes too close, Y pushes too far" bug.
/// </remarks>
public sealed class StepPlanner : IStepPlanner
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // Tool geometry / clearances (mm) from configuration
    private readonly double tcpThickness;   // tool thickness across push axis (used to place TCP center)
    private readonly double lugXOffset;
    private readonly double clearance;      // desired gap between stack face and tool (additional to tool thickness)
    private readonly double tcpWidth;       // tool width (used for lug lateral avoidance)
    private readonly double lugClearance;   // extra clearance from lug
    private readonly double lugWidth;       // lug width (used for lug lateral avoidance)
    private readonly (double DimXmm, double DimYmm, double LugOffset) StandardStackDimensions;

    // Alignment targets (absolute WORLD coords)
    private readonly double? alignmentTargetX;

    public StepPlanner(Microsoft.Extensions.Options.IOptions<ToolGeometryOptions> toolGeometryOptions)
    {
        var o = toolGeometryOptions.Value;
        tcpThickness = o.TcpThickness;
        clearance = o.Clearance;
        tcpWidth = o.TcpWidth;
        lugClearance = o.LugClearance;
        lugWidth = o.LugWidth;
        lugXOffset = 6.5;
        var s = o.StandardStackDimensions;
        StandardStackDimensions = (s.DimXmm, s.DimYmm, s.LugOffset);
        alignmentTargetX = o.AlignmentTargetX;
    }

    /// <summary>
    /// Converts the motion plan waypoints into step packages containing absolute TCP start/end poses.
    /// </summary>
    /// <param name="plan">Motion plan produced by the path planner (waypoints in mm).</param>
    /// <returns>List of step packages (one per segment of movement).</returns>
    public IReadOnlyList<StepPackage> Build(MotionPlanResult plan)
    {
        var packages = new List<StepPackage>();
        if (plan.WaypointsMm.Count == 0)
            return packages;

        var waypoints = new List<(double xMm, double yMm)>(plan.WaypointsMm);

        // Convert waypoint list into linear segments (X1,Y1 -> X2,Y2).
        // We skip repeated points to avoid degenerate segments.
        var segs = new List<(double X1mm, double Y1mm, double X2mm, double Y2mm)>();
        var x1 = waypoints[0].xMm;
        var y1 = waypoints[0].yMm;

        foreach (var p in waypoints)
        {
            var x2 = p.xMm;
            var y2 = p.yMm;

            if (Math.Abs(x2 - x1) < 1e-9 && Math.Abs(y2 - y1) < 1e-9)
                continue;

            segs.Add((x1, y1, x2, y2));
            x1 = x2;
            y1 = y2;
        }

        if (segs.Count == 0)
            return packages;

        // Decide up-front whether we need an additional synthetic alignment segment.
        // This lets us treat it as the real last segment for TCP pose calculation,
        // so lug avoidance can still be applied correctly.
        bool hasSyntheticAlignmentSegment = false;
        (double X1mm, double Y1mm, double X2mm, double Y2mm) syntheticAlignmentSegment = default;

        var lastOriginalSeg = segs[^1];
        var lastOriginalDx = lastOriginalSeg.X2mm - lastOriginalSeg.X1mm;
        var lastOriginalDy = lastOriginalSeg.Y2mm - lastOriginalSeg.Y1mm;
        var lastOriginalXDom = Math.Abs(lastOriginalDx) >= Math.Abs(lastOriginalDy);

        if (!lastOriginalXDom && alignmentTargetX.HasValue)
        {
            var alignStartX = lastOriginalSeg.X2mm;
            var alignStartY = lastOriginalSeg.Y2mm;
            var alignEndX = alignmentTargetX.Value;
            var alignEndY = alignStartY;

            if (Math.Abs(alignEndX - alignStartX) >= 1e-9)
            {
                hasSyntheticAlignmentSegment = true;
                syntheticAlignmentSegment = (alignStartX, alignStartY, alignEndX, alignEndY);
            }
        }

        // Build step packages for original segments.
        for (var i = 0; i < segs.Count; i++)
        {
            var (sx, sy, ex, ey) = segs[i];
            var dx = ex - sx;
            var dy = ey - sy;

            if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9)
                continue;

            var isLastSegment = !hasSyntheticAlignmentSegment && i == segs.Count - 1;

            // Only apply a one-time rotation offset on the first step.
            var offsetThisStep = (i == 0) ? (plan.SelectedStackRotationOffsetDeg ?? 0.0) : 0.0;

            var tcpStart = ComputeTcpPose(
                plan,
                (sx, sy),
                (dx, dy),
                offsetThisStep,
                isStartPose: true,
                isLastSegment: isLastSegment,
                isSyntheticAlignmentSegment: false);

            var tcpEnd = ComputeTcpPose(
                plan,
                (ex, ey),
                (dx, dy),
                0.0,
                isStartPose: false,
                isLastSegment: isLastSegment,
                isSyntheticAlignmentSegment: false);

            var cmdDx = dx;
            var cmdDy = dy;

            if (Math.Abs(dx) >= Math.Abs(dy))
            {
                // push along WORLD X
                cmdDx += (dx >= 0 ? +1.0 : -1.0) * clearance;
            }
            else
            {
                // push along WORLD Y
                cmdDy += (dy >= 0 ? +1.0 : -1.0) * clearance;
            }

            packages.Add(new StepPackage(tcpStart, tcpEnd, (cmdDx, cmdDy)));
        }

        // Append synthetic alignment segment as a real TCP segment,
        // but keep command deltas at zero to preserve existing execution logic.
        if (hasSyntheticAlignmentSegment)
        {
            var (sx, sy, ex, ey) = syntheticAlignmentSegment;
            var dx = ex - sx;
            var dy = ey - sy;

            var tcpStart = ComputeTcpPose(
                plan,
                (sx, sy),
                (dx, dy),
                0.0,
                isStartPose: true,
                isLastSegment: true,
                isSyntheticAlignmentSegment: true);

            var tcpEnd = ComputeTcpPose(
                plan,
                (ex, ey),
                (dx, dy),
                0.0,
                isStartPose: false,
                isLastSegment: true,
                isSyntheticAlignmentSegment: true);

            packages.Add(new StepPackage(tcpStart, tcpEnd, (0.0, 0.0)));
        }

        return packages;
    }

    /// <summary>
    /// Computes the TCP pose for a given stack center (WORLD) and the movement delta (WORLD) of the current step.
    /// Shared implementation for both TCP start and TCP end poses.
    /// </summary>
    private TcpPose ComputeTcpPose(
        MotionPlanResult plan,
        (double cx, double cy) stackCenterMm,
        (double dx, double dy) stepDeltaMm,
        double stackRotationOffsetDeg,
        bool isStartPose,
        bool isLastSegment,
        bool isSyntheticAlignmentSegment)
    {
        if (plan.SelectedStackSizeMm is null)
            throw new InvalidOperationException("SelectedStackSizeMm missing.");

        var stackRotation = SnapToNearest90(plan.SelectedStackRotationDeg ?? 0.0);
        if (stackRotationOffsetDeg != 0.0)
        {
            stackRotation = plan.SelectedStackRotationDeg ?? 0.0;
        }

        var lugY = plan.SelectedStackLugOffsetMm ?? 0.0;

        static (double x, double y) Rot((double x, double y) v, double deg)
        {
            var r = deg * Math.PI / 180.0;
            var c = Math.Cos(r);
            var s = Math.Sin(r);
            return (v.x * c - v.y * s, v.x * s + v.y * c);
        }

        static (double x, double y) FaceNormalLocalFromDelta(double dx, double dy, double stackRotDeg)
        {
            (double x, double y) pushW =
                Math.Abs(dx) >= Math.Abs(dy)
                    ? (dx >= 0 ? +1 : -1, 0)
                    : (0, dy >= 0 ? +1 : -1);

            var faceN_W = (-pushW.x, -pushW.y);
            var faceN_L_cont = Rot(faceN_W, -stackRotDeg);

            if (Math.Abs(faceN_L_cont.x) >= Math.Abs(faceN_L_cont.y))
                return (faceN_L_cont.x >= 0 ? +1 : -1, 0);

            return (0, faceN_L_cont.y >= 0 ? +1 : -1);
        }

        var (stackCx, stackCy) = stackCenterMm;
        var (dx, dy) = stepDeltaMm;

        var faceN_L = FaceNormalLocalFromDelta(dx, dy, stackRotation);

        var half = Math.Abs(faceN_L.x) > 0.5
            ? StandardStackDimensions.DimXmm * 0.5
            : StandardStackDimensions.DimYmm * 0.5;

        var standOff = isStartPose
            ? half + clearance + tcpThickness * 0.5
            : half + tcpThickness * 0.5;

        var baseL = (
            faceN_L.x * standOff,
            faceN_L.y * standOff
        );

        // Lug face is stack-local +X.
        var lugOnPushFace = faceN_L.x > 0.5;

        (double x, double y) lugOff_L = (0, 0);
        if (lugOnPushFace && tcpWidth * 0.5 >= (StandardStackDimensions.LugOffset + lugClearance))
        {
            var clearanceDist = tcpWidth * 0.5 - (StandardStackDimensions.LugOffset - lugClearance);
            var side = lugY >= 0 ? -1.0 : +1.0;
            lugOff_L = (0, side * clearanceDist);
        }

        var offW = Rot((baseL.Item1 + lugOff_L.x, baseL.Item2 + lugOff_L.y), +stackRotation);

        var tx = stackCx + offW.x;
        var ty = stackCy + offW.y;

        var faceN_W = Rot(faceN_L, +stackRotation);
        var baseToolRot = Math.Abs(faceN_W.x) > 0.7 ? 0.0 : 90.0;

        var stackRotationOffsetSign = SignedOffsetFromNearest90(stackRotation);
        stackRotationOffsetDeg *= stackRotationOffsetSign;

        var rotDeg = baseToolRot + stackRotationOffsetDeg;

        var isXDominant = Math.Abs(dx) >= Math.Abs(dy);

        // Final X alignment is only applied to the TCP END pose of the real last segment
        // or of the synthetic alignment segment.
        // alignmentTargetX is treated as the target for the stack reference position,
        // therefore TCP must be shifted by half the active standard stack dimension.
        if ((isLastSegment || isSyntheticAlignmentSegment) &&
            !isStartPose &&
            isXDominant &&
            dx > 0 &&
            alignmentTargetX.HasValue)
        {
            tx = alignmentTargetX.Value - half;
        }

        return new TcpPose(tx, ty, rotDeg);
    }

    private double SignedLugXOffset((double x, double y) faceN_L)
    {
        // lugXOffset soll nur bei X-Faces wirken.
        // Anforderung: Offset wird NEGATIV, wenn wir am +X-Face schieben.
        //            Offset wird POSITIV, wenn wir am -X-Face schieben.
        if (Math.Abs(faceN_L.x) <= 0.5)
            return 0.0;

        return faceN_L.x > 0.0 ? -lugXOffset : +lugXOffset;
    }

    static double Wrap180(double deg)
    {
        deg = (deg + 180.0) % 360.0;
        if (deg < 0) deg += 360.0;
        return deg - 180.0;
    }

    // Snap any angle to the nearest multiple of 90 degrees (…,-270,-180,-90,0,90,180,270,…)
    static double SnapToNearest90(double deg)
    {
        return 90.0 * Math.Round(deg / 90.0);
    }

    static double SignedOffsetFromNearest90(double stackRotDeg)
    {
        var sign = 1;
        var nearest90 = 90.0 * Math.Round(stackRotDeg / 90.0);

        var delta = Wrap180(stackRotDeg - nearest90);
        if (delta < 0)
        {
            sign = -1;
        }

        return sign;
    }
}
