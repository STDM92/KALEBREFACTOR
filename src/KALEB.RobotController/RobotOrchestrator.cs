using KALEB.Contracts;
using KALEB.Pathfinding;
using Microsoft.Extensions.Options;
using NLog;

namespace KALEB.RobotController;

/// <summary>
///     Orchestrates planning → push-flow expansion → robot execution.
///     Keeps execution coordination outside of the robot implementation.
/// </summary>
public sealed record ExecutionReport(bool Success, string? Error = null, int MoveCount = 0);

public sealed class RobotOrchestrator : IRobotController
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly UrHomeOptions _homeOptions;
    private readonly IMoveFrameMapper _mapper;
    private readonly PushFlowExecutor _pushFlow;
    private readonly IRobotAdapter _robot;
    private readonly IRobotLink _robotLink;
    private readonly SafetyGate _safetyGate;
    private readonly IStepPlanner _stepPlanner;

    private CancellationTokenSource? _runCts;

    public RobotOrchestrator(
        IStepPlanner stepPlanner,
        PushFlowExecutor pushFlow,
        IRobotAdapter robot,
        IRobotLink robotLink,
        IMoveFrameMapper mapper,
        IOptions<UrHomeOptions> urHomeOptions,
        IOptions<RobotAdapters.UR20.UrMotionOptions> urMotionOptions)
    {
        _stepPlanner = stepPlanner;
        _pushFlow = pushFlow;
        _robot = robot;
        _robotLink = robotLink;
        _mapper = mapper;
        _homeOptions = (urHomeOptions ?? throw new ArgumentNullException(nameof(urHomeOptions))).Value;

        var motionOpts = (urMotionOptions ?? throw new ArgumentNullException(nameof(urMotionOptions))).Value;
        _safetyGate = new SafetyGate(robotLink, robot, mapper, zForceLimitN: motionOpts.ZForceLimitN);
    }

    public event EventHandler<RobotInterruptedEventArgs>? RobotInterrupted
    {
        add => _safetyGate.RobotInterrupted += value;
        remove => _safetyGate.RobotInterrupted -= value;
    }

    public bool IsWorkspaceInvalidated => _safetyGate.IsWorkspaceInvalidated;

    public Task CaptureTcpForceZeroAsync(TimeSpan duration, CancellationToken ct = default)
        => _safetyGate.CaptureTcpForceZeroAsync(duration, ct);

    public Task WaitUntilSystemReadyAsync(CancellationToken ct = default)
        => _safetyGate.WaitUntilSystemReadyAsync(ct);

    public void AcknowledgeWorkspaceInvalidation()
        => _safetyGate.AcknowledgeWorkspaceInvalidation();

    /// <summary>
    ///     Plans the steps from a path plan and executes the resulting push-flow through the robot primitives.
    /// </summary>
    public async Task<ExecutionReport> RunPlannedPathAsync(MotionPlanResult plan, CancellationToken ct = default)
    {
        try
        {
            return await RunWithSafetyAsync(async motionCt =>
            {
                var steps = _stepPlanner.Build(plan);

                var moves = await _pushFlow
                    .GenerateStandardPushMovesSteps(steps, _robotLink, motionCt)
                    .ConfigureAwait(false);

                var baseMoves = _mapper.SlipToBase(moves);

                await _robot.ExecuteMovesAsync(baseMoves, motionCt).ConfigureAwait(false);

                return new ExecutionReport(true, null, moves.Count);
            }, ct, "planned path").ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            return new ExecutionReport(false, ex.Message);
        }
        catch (Exception ex)
        {
            return new ExecutionReport(false, ex.Message);
        }
        finally
        {
            _runCts = null;
        }
    }

public async Task<ExecutionReport> RunHomingSequence(CancellationToken ct = default)
{
    try
    {
        return await RunWithSafetyAsync(async motionCt =>
        {
            var homingSpeedMmPerS = _homeOptions.SpeedMmPerS;
            var homingSpeedRadPerS = _homeOptions.SpeedRadPerS;
            var homingAccelMmPerS2 = _homeOptions.AccelMmPerS2;
            var homingAccelRadPerS2 = _homeOptions.AccelRadPerS2;
            var homePoseInJoints = _homeOptions.HomePose;

            // Adjust as needed. 0.02 rad ≈ 1.15°
            const double jointToleranceRad = 0.02;

            var actualJoints = _robot.LatestJointsRad
                               ?? throw new InvalidOperationException("LatestActualJoints is null.");

            if (IsAtJointTarget(actualJoints, homePoseInJoints, jointToleranceRad))
            {
                return new ExecutionReport(true, null, 0);
            }

            var curBase = _robotLink.LatestTcpPoseBaseFrame
                          ?? throw new InvalidOperationException("LatestTcpPoseBaseFrame is null.");

            var liftSlip = _mapper.BaseToSlipPose(curBase);
            liftSlip.Z = _homeOptions.PreHomePose.Z;
            var liftBase = _mapper.SlipToBasePose(liftSlip);

            await _robot.MoveLinearAsync(
                liftBase.X, liftBase.Y, liftBase.Z,
                liftBase.Rx, liftBase.Ry, liftBase.Rz,
                homingSpeedMmPerS, homingAccelMmPerS2, motionCt).ConfigureAwait(false);

            if (liftSlip.X > 700)
            {
                liftSlip.X = 700;
                var retractBase = _mapper.SlipToBasePose(liftSlip);
                await _robot.MoveLinearAsync(
                    retractBase.X, retractBase.Y, retractBase.Z,
                    retractBase.Rx, retractBase.Ry, retractBase.Rz,
                    homingSpeedMmPerS, homingAccelMmPerS2, motionCt);
            }

            actualJoints = _robot.LatestJointsRad
                           ?? throw new InvalidOperationException("LatestActualJoints is null.");

            if (!IsAtJointTarget(actualJoints, homePoseInJoints, jointToleranceRad))
            {
                await _robot.MoveJointAsync(
                    homePoseInJoints,
                    homingSpeedRadPerS,
                    homingAccelRadPerS2,
                    motionCt).ConfigureAwait(false);
            }

            return new ExecutionReport(true, null, 3);
        }, ct, "homing").ConfigureAwait(false);
    }
    catch (OperationCanceledException ex)
    {
        return new ExecutionReport(false, ex.Message);
    }
    catch (Exception ex)
    {
        return new ExecutionReport(false, ex.Message);
    }
    finally
    {
        _runCts = null;
    }
}
    public async Task StopRobotAsync(CancellationToken ct = default)
    {
        try
        {
            _runCts?.Cancel();
        }
        catch
        {
            /* ignore */
        }

        await _robot.StopAsync(ct).ConfigureAwait(false);
    }

    private async Task<T> RunWithSafetyAsync<T>(
        Func<CancellationToken, Task<T>> motionAsync,
        CancellationToken externalCt,
        string context)
    {
        _runCts?.Cancel();
        _runCts?.Dispose();

        _runCts = new CancellationTokenSource();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalCt, _runCts.Token);
        var runToken = linked.Token;

        try
        {
            _safetyGate.RegisterActiveRun(_runCts);
            _safetyGate.ArmForceMonitoring();

            return await motionAsync(runToken).ConfigureAwait(false);
        }
        finally
        {
            _safetyGate.DisarmForceMonitoring();
            _safetyGate.ClearActiveRun();

            _runCts?.Dispose();
            _runCts = null;
        }
    }
    private static double NormalizeAngleRad(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }

    private static double AngularDifferenceRad(double a, double b)
    {
        return NormalizeAngleRad(a - b);
    }

    private static bool IsWithinAngularTolerance(double actual, double target, double toleranceRad)
    {
        return Math.Abs(AngularDifferenceRad(actual, target)) <= toleranceRad;
    }

    private static bool IsAtJointTarget(JointsRad actual, JointsRad target, double toleranceRad)
    {
        return IsWithinAngularTolerance(actual.J1, target.J1, toleranceRad)
               && IsWithinAngularTolerance(actual.J2, target.J2, toleranceRad)
               && IsWithinAngularTolerance(actual.J3, target.J3, toleranceRad)
               && IsWithinAngularTolerance(actual.J4, target.J4, toleranceRad)
               && IsWithinAngularTolerance(actual.J5, target.J5, toleranceRad)
               && IsWithinAngularTolerance(actual.J6, target.J6, toleranceRad);
    }
}
