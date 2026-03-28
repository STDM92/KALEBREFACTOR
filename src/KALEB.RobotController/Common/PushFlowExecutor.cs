using Microsoft.Extensions.Options;

using NLog;
using KALEB.Coordinates.Orientation;

namespace KALEB.RobotController;

public sealed class PushFlowExecutor
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private const double Eps = 1e-6;

    private readonly IMoveFrameMapper _mapper;
    private readonly IOptions<PushFlowOptions> _options;

    public PushFlowExecutor(IOptions<PushFlowOptions> options, IMoveFrameMapper mapper)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    /// <summary>
    ///     Builds the standard push sequence in the SLIP frame.
    ///     Caller is responsible for mapping SLIP→BASE before executing.
    /// </summary>
    public async Task<IReadOnlyList<RobotMoveMm>> GenerateStandardPushMovesSteps(
        IReadOnlyList<StepPackage> steps,
        IRobotLink robot,
        CancellationToken ct = default)
    {
        var opt = _options.Value;
        var movesSlip = new List<RobotMoveMm>();
        if (steps is null || steps.Count == 0)
        {
            return movesSlip;
        }

        // Compare Z in SLIP frame (consistent decision for initial raise)
        var curBase = robot.LatestTcpPoseSlipsheetFrame;
        if (curBase is null)
            throw new InvalidOperationException("No TCP pose available.");
        var curSlipZ = curBase.Z;

        // Rotations-Kontinuität: über die gesamte Sequenz letzten verwendeten RotVec merken
        (double rx, double ry, double rz)? lastRotNullable = null;

        for (var i = 0; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var step = steps[i];

            var x = step.TcpStartPose.xMm;
            var y = step.TcpStartPose.yMm;

            var pushRotStart = TipDownSpin.ToUrRotVecRad(step.TcpStartPose.rotDeg);
            var pushRotEnd = TipDownSpin.ToUrRotVecRad(step.TcpEndPose.rotDeg);

            // Kontinuität herstellen zwischen Start/Ende und über Iterationen hinweg
            if (lastRotNullable is null)
            {
                // initial: lastRot = pushRotStart (roh)
                lastRotNullable = pushRotStart;
            }

            var lastRot = lastRotNullable!.Value;
            pushRotStart = MakeRotVecContinuous(pushRotStart, lastRot);
            lastRot = pushRotStart;
            pushRotEnd = MakeRotVecContinuous(pushRotEnd, lastRot);
            lastRot = pushRotEnd;
            lastRotNullable = lastRot;

            // 1) Initial raise to free height (in SLIP)
            if (curSlipZ < opt.FreeMoveHeightMm - Eps)
            {
                movesSlip.Add(new RobotMoveMm(x, y, opt.FreeMoveHeightMm,
                    pushRotStart.rx, pushRotStart.ry, pushRotStart.rz,
                    opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));
            }

            // 2) Approach over target
            movesSlip.Add(new RobotMoveMm(x, y, opt.FreeMoveHeightMm,
                pushRotStart.rx, pushRotStart.ry, pushRotStart.rz,
                opt.StandardSpeedMmPerS * 2, opt.StandardAccelMmPerS2 * 4, false));

            // 3) Push-down
            var zPush = opt.GapToSlipsheetMm;
            movesSlip.Add(new RobotMoveMm(
                x, y, zPush,
                pushRotStart.rx, pushRotStart.ry, pushRotStart.rz,
                opt.TcpPushDownSpeedMmPerS, opt.TcpPushDownAccelMmPerS2));

            // 4) Push segment
            var x2 = step.TcpEndPose.xMm;
            var y2 = step.TcpEndPose.yMm;
            movesSlip.Add(new RobotMoveMm(
                x2, y2, zPush,
                pushRotEnd.rx, pushRotEnd.ry, pushRotEnd.rz,
                opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));

            // 5) Retract
            var xRetract = x2;
            if (xRetract > opt.RetreatDistanceMm)
            {
                xRetract = opt.RetreatDistanceMm;


                if (Math.Abs(y2 - y) > Eps)
                {
                    movesSlip.Add(new RobotMoveMm(
                        x2, y2, opt.FreeMoveHeightMm,
                        pushRotEnd.rx, pushRotEnd.ry, pushRotEnd.rz,
                        opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2, false));

                    movesSlip.Add(new RobotMoveMm(
                        xRetract, y2, opt.FreeMoveHeightMm,
                        pushRotEnd.rx, pushRotEnd.ry, pushRotEnd.rz,
                        opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2, true));
                }
            }

            movesSlip.Add(new RobotMoveMm(
                xRetract, y2, opt.FreeMoveHeightMm,
                pushRotEnd.rx, pushRotEnd.ry, pushRotEnd.rz,
                opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2, false));

            // After first iteration, the tool is at free height in SLIP
            curSlipZ = opt.FreeMoveHeightMm;
        }

        var lastMove = movesSlip.Last();
        var waitPositionX = opt.XWaitPositionMm;
        movesSlip.Add(new RobotMoveMm(
            waitPositionX, lastMove.Y, lastMove.Z,
            lastMove.Rx, lastMove.Ry, lastMove.Rz,
            opt.StandardSpeedMmPerS * 2.5, opt.StandardAccelMmPerS2 * 4, false));


        // Return SLIP-frame moves; orchestrator will map to BASE.
        return movesSlip;
    }

    // ---- rotation continuity helper (kept local) ----

    // Wählt die äquivalente RotVec-Darstellung, die am nächsten zur vorherigen liegt
    private static (double rx, double ry, double rz) MakeRotVecContinuous(
        (double rx, double ry, double rz) current,
        (double rx, double ry, double rz) previous)
    {
        // Wenn aktuelle Norm sehr klein, keine sinnvolle Achse ableitbar → unverändert zurück
        var cx = current.rx; var cy = current.ry; var cz = current.rz;
        var px = previous.rx; var py = previous.ry; var pz = previous.rz;

        var norm = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        if (norm < 1e-12)
        {
            return current;
        }

        // Achse normalisieren; sollte bei sehr kleinem norm schon vorher abgefangen sein
        var ax = cx / norm; var ay = cy / norm; var az = cz / norm;
        if (double.IsNaN(ax) || double.IsInfinity(ax) ||
            double.IsNaN(ay) || double.IsInfinity(ay) ||
            double.IsNaN(az) || double.IsInfinity(az))
        {
            return current;
        }

        var twoPi = 2.0 * Math.PI;

        // Kandidaten bilden
        var cand0 = (x: cx, y: cy, z: cz);
        var cand1 = (x: -cx, y: -cy, z: -cz);
        var cand2 = (x: cx + twoPi * ax, y: cy + twoPi * ay, z: cz + twoPi * az);
        var cand3 = (x: cx - twoPi * ax, y: cy - twoPi * ay, z: cz - twoPi * az);

        // Distanzfunktion (euklidisch, ohne sqrt)
        static double Dist2((double x, double y, double z) a, (double x, double y, double z) b)
        {
            var dx = a.x - b.x; var dy = a.y - b.y; var dz = a.z - b.z;
            return dx * dx + dy * dy + dz * dz;
        }

        var prev = (px, py, pz);
        var best = cand0;
        var bestD2 = Dist2((best.x, best.y, best.z), prev);

        var d1 = Dist2((cand1.x, cand1.y, cand1.z), prev);
        if (d1 < bestD2) { best = cand1; bestD2 = d1; }

        var d2 = Dist2((cand2.x, cand2.y, cand2.z), prev);
        if (d2 < bestD2) { best = cand2; bestD2 = d2; }

        var d3 = Dist2((cand3.x, cand3.y, cand3.z), prev);
        if (d3 < bestD2) { best = cand3; /*bestD2 = d3;*/ }

        return (best.x, best.y, best.z);
    }

    // Removed old matrix helpers (Mul, RotMatToRotVec) as they are unused after centralizing conversion.
}
