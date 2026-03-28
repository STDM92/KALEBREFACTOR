using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KALEB.Pathfinding.Core;
using KALEB.RobotController.Abstractions;
using Microsoft.Extensions.Options;

namespace KALEB.RobotController;

/// <summary>
/// Builds a standard set of linear moves for push operations from high-level step packages.
/// </summary>
public sealed class PushFlowExecutor
{
    private readonly IOptions<PushFlowOptions> _options;
    private const double DegToRad = Math.PI / 180.0;
    private const double Eps = 1e-6;

    // Precompute Ry(pi) once (tip-down baseline)
    private static readonly double[,] RyPi = new[,] {
        { -1.0, 0.0,  0.0 },
        {  0.0, 1.0,  0.0 },
        { -0.0, 0.0, -1.0 } // -0.0 just to show structure
    };

    public PushFlowExecutor(IOptions<PushFlowOptions> options) => _options = options;

    /// <summary>
    /// Expands a sequence of high-level push steps into concrete robot linear moves according to options.
    /// Assumes tip-down tool (Ry = π) and spins around tool-Z by 0° for Y pushes, 90° for X pushes.
    /// </summary>
    public async Task<IReadOnlyList<RobotMoveMm>> GenerateStandardPushMovesSteps(
        IReadOnlyList<StepPackage> steps,
        IRobotAdapter robot,
        CancellationToken ct = default)
    {
        var opt = _options.Value;
        var moves = new List<RobotMoveMm>();


        if (steps is null || steps.Count == 0) return moves;

        for (int i = 0; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var step = steps[i];

            double x = step.TcpStartPose.xMm;
            double y = step.TcpStartPose.yMm;

            // Approach uses the step's requested spin (deg around tool-Z) if you provide it,
            // else default to 0° (aligned with Y). If your StepPackage has TcpStartPose.rotDeg, use it:
            var approachRot = ConvertTipDownSpinDegToRotVec(step.TcpStartPose.rotDeg);

            // Push segment orientation: 0° for Y pushes, 90° for X pushes (Manhattan moves).
            double spinDeg = (Math.Abs(step.Move.dyMm) < Eps) ? 90.0 : 0.0;
            var pushRot = ConvertTipDownSpinDegToRotVec(spinDeg);

            // 1) Raise to free-move height IF below, while preserving current rotation
            var p = await robot.GetTcpPoseAsync(ct).ConfigureAwait(false);
            if (p.Z < opt.FreeMoveHeightMm - Eps)
            {
                moves.Add(new RobotMoveMm(
                    p.X, p.Y, opt.FreeMoveHeightMm,
                    p.Rx, p.Ry, p.Rz,                              // keep current orientation while low
                    opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));
            }

            // 2) Approach above target XY at free height (with approach orientation)
            moves.Add(new RobotMoveMm(
                x, y, opt.FreeMoveHeightMm,
                approachRot.rx, approachRot.ry, approachRot.rz,
                opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));

            // 3) Push-down to working Z
            double zPush = opt.GapToSlipsheetMm; // simplified
            moves.Add(new RobotMoveMm(
                x, y, zPush,
                approachRot.rx, approachRot.ry, approachRot.rz,
                opt.TcpPushDownSpeedMmPerS, opt.TcpPushDownAccelMmPerS2));

            // 4) Push along the segment at constant Z with push orientation
            double x2 = x + step.Move.dxMm;
            double y2 = y + step.Move.dyMm;
            moves.Add(new RobotMoveMm(
                x2, y2, zPush,
                pushRot.rx, pushRot.ry, pushRot.rz,
                opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));

            // 5) Retract to free height (keep push orientation to avoid twisting near surface)
            moves.Add(new RobotMoveMm(
                x2, y2, opt.FreeMoveHeightMm,
                pushRot.rx, pushRot.ry, pushRot.rz,
                opt.StandardSpeedMmPerS, opt.StandardAccelMmPerS2));
        }

        return moves;
    }

    /// <summary>
    /// Converts a spin (degrees) around tool-Z when tip is down (Ry=π) into a UR rotation vector.
    /// Computes R = Rz(phi) * Ry(pi) and converts to axis-angle (rx,ry,rz).
    /// </summary>
    private static (double rx, double ry, double rz) ConvertTipDownSpinDegToRotVec(double deg)
    {
        double phi = deg * DegToRad;
        var Rz = new[,] {
            { Math.Cos(phi), -Math.Sin(phi), 0.0 },
            { Math.Sin(phi),  Math.Cos(phi), 0.0 },
            { 0.0,            0.0,           1.0 }
        };
        var R = Mul(Rz, RyPi);
        return RotMatToRotVec(R);
    }

    // ---- Linear algebra utilities ----

    private static double[,] Mul(double[,] A, double[,] B)
    {
        var R = new double[3,3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                for (int k = 0; k < 3; k++)
                    R[i,j] += A[i,k] * B[k,j];
        return R;
    }

    private static (double rx, double ry, double rz) RotMatToRotVec(double[,] R)
    {
        double tr = R[0,0] + R[1,1] + R[2,2];
        double cosTh = Math.Clamp((tr - 1.0) / 2.0, -1.0, 1.0);
        double th = Math.Acos(cosTh);

        // Zero rotation
        if (Math.Abs(th) < 1e-12) return (0, 0, 0);

        // Robust handling near pi: the standard formula is fine unless sin(th) ~ 0
        double s = Math.Sin(th);
        if (Math.Abs(s) < 1e-12)
        {
            // Fallback: extract axis from diagonal elements
            // (not strictly necessary for your use, but safer)
            double x = Math.Sqrt(Math.Max(0, (R[0,0] + 1) / 2.0));
            double y = Math.Sqrt(Math.Max(0, (R[1,1] + 1) / 2.0));
            double z = Math.Sqrt(Math.Max(0, (R[2,2] + 1) / 2.0));
            // Pick signs using off-diagonals
            if ((R[2,1] - R[1,2]) < 0) x = -x;
            if ((R[0,2] - R[2,0]) < 0) y = -y;
            if ((R[1,0] - R[0,1]) < 0) z = -z;
            return (x * th, y * th, z * th);
        }

        double denom = 2.0 * s;
        double ax = (R[2,1] - R[1,2]) / denom;
        double ay = (R[0,2] - R[2,0]) / denom;
        double az = (R[1,0] - R[0,1]) / denom;
        return (ax * th, ay * th, az * th);
    }
}
