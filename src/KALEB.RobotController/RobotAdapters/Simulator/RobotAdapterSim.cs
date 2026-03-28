// needed because you use StepPackage

// needed for IOptions<PushFlowOptions>

using KALEB.Contracts;
using KALEB.Coordinates;

using NLog;

namespace KALEB.RobotController.RobotAdapters.Simulator;

/// <summary>
///     Lightweight simulated robot adapter that implements only the low-level motion primitives
///     required by IRobotAdapter. Use an IRobotController to orchestrate paths and steps.
/// </summary>
public sealed class RobotAdapterSim : IRobotAdapter
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private volatile bool _connected;
    private Pose3 _pose = new(0, 0, 200, 0, 0, 0);
    private Pose3 _force = new(0, 0, 0, 0, 0, 0);

    private int _robotLockedById = 0;

    public event EventHandler<Pose3>? TcpPoseChanged;
    public event EventHandler<Pose3>? SlipsheetFrameTcpForceChanged;
    public event EventHandler<Pose3>? BaseFrameTcpForceChanged;
    public event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;
    public event Action<Pose3>? TargetPoseSet;
    public event Action? TargetPoseCleared;
    public RobotState LatestRobotState { get; private set; } = RobotState.AllOff;

    public Pose3? LatestTcpPoseBaseFrame { get; private set; }
    public Pose3? LatestTcpPoseSlipsheetFrame { get; private set; }

    public Pose3? LatestTcpForceBaseFrame { get; private set; }
    public Pose3? LatestTcpForceSlipsheetFrame { get; private set; }

    public JointsRad? LatestJointsRad { get; private set; }

    // Lock handling
    public bool TryLockRobot(int lockId)
    {
        if (lockId <= 0)
            lockId = 1;

        int oldId = Interlocked.CompareExchange(ref _robotLockedById, lockId, 0);

        if (oldId == 0)
            return true; // lock success

        if (lockId > 1 && oldId == lockId)
            return true; // same owner

        logger.Warn($"Robot already locked by {_robotLockedById}");
        return false;
    }

    public bool TryUnlockRobot(int lockId)
    {
        if (Interlocked.CompareExchange(ref _robotLockedById, 0, lockId) == lockId)
            return true;

        logger.Warn($"Unlock robot failed. Locked by {_robotLockedById}, not {lockId}");
        return false;
    }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        // tiny artificial delay to mimic handshake
        await Task.Delay(50, ct);
        _connected = true;

        // initial snapshots/events
        LatestRobotState = new RobotState(true, true, true, false, false, false);
        try
        {
            RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(LatestRobotState));
        }
        catch
        {
            /* swallow in sim */
        }

        LatestTcpPoseBaseFrame = _pose;
        try
        {
            TcpPoseChanged?.Invoke(this, _pose);
        }
        catch
        {
            /* swallow in sim */
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await Task.Yield();
        _connected = false;

        // publish off snapshot
        LatestRobotState = RobotState.AllOff;
        try
        {
            RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(LatestRobotState));
        }
        catch
        {
            /* swallow in sim */
        }
    }

    public async Task<Pose3> GetTcpPoseAsync(CancellationToken ct = default)
    {
        await Task.Yield();
        return _pose;
    }

    public async Task<Pose3> GetTcpForceAsync(CancellationToken ct = default)
    {
        await Task.Yield();
        return _force;
    }

    public async Task ExecuteMovesAsync(IReadOnlyList<RobotMoveMm> moves, CancellationToken ct = default)
    {
        const double eStopProbability = 0.01; // 1%


        // --- 10% chance to trigger an emergency stop ---
        if (Random.Shared.NextDouble() < eStopProbability)
        {
            await EStopAsync(ct);
        }

        if (!_connected)
        {
            throw new InvalidOperationException("Adapter not connected.");
        }

        foreach (var m in moves)
        {
            ct.ThrowIfCancellationRequested();
            await MoveLinearAsync(m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz, m.Speed, m.Accel, ct);
        }
    }

    public async Task MoveLinearAsync(
        Pose3 pose, double speedMmPerS, double accelMmPerS2, CancellationToken ct = default)
    {
        await MoveLinearAsync(pose.X, pose.Y, pose.Z, pose.Rx, pose.Ry, pose.Rz, speedMmPerS, accelMmPerS2, ct);
    }

    public async Task MoveLinearAsync(
        double xMm, double yMm, double zMm,
        double rX, double rY, double rZ,
        double speedMmPerS, double accelMmPerS2,
        CancellationToken ct = default)
    {
        const double safeStopProbability = 0.001; // 0.1%

        if (Random.Shared.NextDouble() < safeStopProbability)
        {
            await StopAsync(ct);
        }


        if (!_connected)
        {
            throw new InvalidOperationException("Adapter not connected.");
        }

        // Simple kinematics-free sim: delay by distance/speed, then snap pose.
        var dx = xMm - _pose.X;
        var dy = yMm - _pose.Y;
        var dz = zMm - _pose.Z;
        var distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var speed = Math.Max(1e-6, speedMmPerS);
        var durationMs = (int)Math.Max(1, distance / speed * 1000.0);

        // Ignore accel in sim (kept for signature compatibility).
        await Task.Delay(durationMs, ct);

        _pose = new Pose3(xMm, yMm, zMm, rX, rY, rZ);
        LatestTcpPoseBaseFrame = _pose;
        try
        {
            TcpPoseChanged?.Invoke(this, _pose);
        }
        catch
        {
            /* swallow in sim */
        }
    }

    // Interface-konforme Überladung: TcpPoseMm
    public async Task MoveJointAsync(
        Pose3 poseBaseMmRad,
        double speedMmPerS,
        double accelMmPerS2,
        CancellationToken ct = default)
    {
        await MoveJointAsync(
            poseBaseMmRad.X, poseBaseMmRad.Y, poseBaseMmRad.Z,
            poseBaseMmRad.Rx, poseBaseMmRad.Ry, poseBaseMmRad.Rz,
            speedMmPerS, accelMmPerS2, ct);
    }

    // Interface-konforme Überladung: direkte Joints
    public async Task MoveJointAsync(
        JointsRad jointsRad,
        double aRadPerS2,
        double vRadPerS,
        CancellationToken ct = default)
    {
        if (!_connected)
        {
            throw new InvalidOperationException("Adapter not connected.");
        }

        await Task.Delay(20, ct); // minimal delay to emulate motion
        LatestJointsRad = jointsRad;
        // Pose bleibt in dieser einfachen Sim unberührt
    }


    public async Task StopAsync(CancellationToken ct = default)
    {
        // In a real adapter you’d interrupt motion; in sim we’re cooperative via ct.
        await Task.Yield();
        throw new OperationCanceledException("Simulated Safe-Stop triggered.");
    }

    public async Task EStopAsync(CancellationToken ct = default)
    {
        // Hard stop behavior; in sim just mark disconnected to block further moves.
        await Task.Yield();
        _connected = false;
        LatestRobotState = new RobotState(false, false, false, true, true, true);
        try
        {
            RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(LatestRobotState));
        }
        catch
        {
        }

        throw new OperationCanceledException("Simulated E-Stop triggered.");
    }

    public event EventHandler<Pose3>? BaseFrameTcpPoseChanged;
    public event EventHandler<Pose3>? SlipsheetFrameTcpPoseChanged;

    public async Task MoveJointAsync(
        double xMm, double yMm, double zMm,
        double rX, double rY, double rZ,
        double speedMmPerS, double accelMmPerS2,
        CancellationToken ct = default)
    {
        const double safeStopProbability = 0.001; // 0.1%

        if (Random.Shared.NextDouble() < safeStopProbability)
        {
            await StopAsync(ct);
        }


        if (!_connected)
        {
            throw new InvalidOperationException("Adapter not connected.");
        }

        // Simple kinematics-free sim: delay by distance/speed, then snap pose.
        var dx = xMm - _pose.X;
        var dy = yMm - _pose.Y;
        var dz = zMm - _pose.Z;
        var distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var speed = Math.Max(1e-6, speedMmPerS);
        var durationMs = (int)Math.Max(1, distance / speed * 1000.0);

        // Ignore accel in sim (kept for signature compatibility).
        await Task.Delay(durationMs, ct);

        _pose = new Pose3(xMm, yMm, zMm, rX, rY, rZ);
        LatestTcpPoseBaseFrame = _pose;
        try
        {
            TcpPoseChanged?.Invoke(this, _pose);
        }
        catch
        {
            /* swallow in sim */
        }
    }

    public async Task<JointsRad> GetJointsRadAsync(CancellationToken ct = default)
    {
        await Task.Yield();
        return LatestJointsRad ?? new JointsRad(0, 0, 0, 0, 0, 0);
    }
}
