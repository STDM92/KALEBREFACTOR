// KALEB.RobotController.Abstractions/IRobotAdapter.cs

using KALEB.Contracts;
using KALEB.Coordinates;
using KALEB.Pathfinding;

namespace KALEB.RobotController;

public interface IRobotController
{

    event EventHandler<RobotInterruptedEventArgs>? RobotInterrupted;

    bool IsWorkspaceInvalidated { get; }

    Task CaptureTcpForceZeroAsync(TimeSpan duration, CancellationToken ct = default);

    Task WaitUntilSystemReadyAsync(CancellationToken ct = default);

    void AcknowledgeWorkspaceInvalidation();

    Task<ExecutionReport> RunPlannedPathAsync(MotionPlanResult plan, CancellationToken ct = default);


    Task<ExecutionReport> RunHomingSequence(CancellationToken ct = default);
    Task StopRobotAsync(CancellationToken ct = default);
}

public interface IRobotAdapter
{
    RobotState LatestRobotState { get; }
    Pose3? LatestTcpPoseBaseFrame { get; }

    Pose3? LatestTcpPoseSlipsheetFrame { get; }
    Pose3? LatestTcpForceBaseFrame { get; }
    Pose3? LatestTcpForceSlipsheetFrame { get; }
    JointsRad? LatestJointsRad { get; }
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task ExecuteMovesAsync(IReadOnlyList<RobotMoveMm> moves, CancellationToken ct = default);
    Task MoveLinearAsync(
        double xMm, double yMm, double zMm, double rX, double rY, double rZ,
        double speedMmPerS, double accelMmPerS2, CancellationToken ct = default);
    Task MoveLinearAsync(
        Pose3 pose,
        double speedMmPerS, double accelMmPerS2, CancellationToken ct = default);
    Task MoveJointAsync(
        Pose3 poseBaseMmRad,
        double speedMmPerS, double accelMmPerS2,
        CancellationToken ct = default);
    Task MoveJointAsync(
        JointsRad jointsRad,
        double aRadPerS2, double vRadPerS,
        CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
    Task EStopAsync(CancellationToken ct = default);
    event EventHandler<Pose3>? BaseFrameTcpPoseChanged;
    event EventHandler<Pose3>? SlipsheetFrameTcpPoseChanged;
    event EventHandler<Pose3>? SlipsheetFrameTcpForceChanged;
    event EventHandler<Pose3>? BaseFrameTcpForceChanged;
    event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;

    public bool TryLockRobot(int lockId);

    public bool TryUnlockRobot(int lockId);

}
