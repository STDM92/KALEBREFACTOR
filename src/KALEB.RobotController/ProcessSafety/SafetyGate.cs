using KALEB.Contracts;

namespace KALEB.RobotController;

public sealed class SafetyGate : IDisposable
{
    private readonly object _forceLock = new();
    private readonly object _stateLock = new();

    private readonly IRobotLink _robotLink;
    private readonly IRobotAdapter _robotAdapter;
    private readonly IMoveFrameMapper _mapper;
    private readonly double _zForceLimitN;

    private CancellationTokenSource? _activeRunCts;

    private Pose3 _baseFrameForceZeroOffset = Pose3.Zero;
    private Pose3 _lastBaseFrameForceRaw = Pose3.Zero;
    private Pose3 _lastCorrectedSlipsheetFrameForce = Pose3.Zero;

    private RobotState _lastRobotState;
    private bool _isForceMonitoringArmed;
    private bool _isWorkspaceInvalidated;

    private int _interruptionActive; // 0 = ready, 1 = currently interrupted
    private int _stopInFlight;

    private TaskCompletionSource<bool> _systemReadyTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SafetyGate(IRobotLink robotLink, IRobotAdapter robotAdapter, IMoveFrameMapper mapper, double zForceLimitN)
    {
        _robotLink = robotLink ?? throw new ArgumentNullException(nameof(robotLink));
        _robotAdapter = robotAdapter ?? throw new ArgumentNullException(nameof(robotAdapter));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _zForceLimitN = zForceLimitN;

        _lastRobotState = _robotLink.LatestRobotState;

        _robotLink.BaseFrameTcpForceChanged += OnBaseFrameTcpForceChanged;
        _robotLink.SlipsheetFrameTcpForceChanged += OnSlipsheetFrameTcpForceChanged;
        _robotLink.RobotStateChanged += OnRobotStateChanged;

        if (IsSystemReadySnapshot())
        {
            _systemReadyTcs.TrySetResult(true);
        }
    }

    public event EventHandler<RobotInterruptedEventArgs>? RobotInterrupted;

    public bool IsWorkspaceInvalidated
    {
        get
        {
            lock (_stateLock)
            {
                return _isWorkspaceInvalidated;
            }
        }
    }

    public void RegisterActiveRun(CancellationTokenSource runCts)
    {
        _activeRunCts = runCts;
    }

    public void ClearActiveRun()
    {
        _activeRunCts = null;
    }

    public void ArmForceMonitoring()
    {
        lock (_stateLock)
        {
            _isForceMonitoringArmed = true;

            if (_systemReadyTcs.Task.IsCompleted && !IsSystemReady_NoLock())
            {
                _systemReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        // Immediate force check when arming, in case the force is already bad.
        Pose3 correctedForce;
        lock (_forceLock)
        {
            correctedForce = _lastCorrectedSlipsheetFrameForce;
        }

        if (!IsForceOk(correctedForce.Z))
        {
            HandleForceExceeded(correctedForce);
        }
        else
        {
            TryCompleteReadyIfPossible();
        }
    }

    public void DisarmForceMonitoring()
    {
        lock (_stateLock)
        {
            _isForceMonitoringArmed = false;
        }

        TryCompleteReadyIfPossible();
    }

    public async Task CaptureTcpForceZeroAsync(TimeSpan duration, CancellationToken ct = default)
    {
        var sampleInterval = TimeSpan.FromMilliseconds(50);
        var stopAt = DateTime.UtcNow + duration;

        double sx = 0, sy = 0, sz = 0, srx = 0, sry = 0, srz = 0;
        var n = 0;

        while (DateTime.UtcNow < stopAt)
        {
            ct.ThrowIfCancellationRequested();

            Pose3 sample;
            lock (_forceLock)
            {
                sample = _lastBaseFrameForceRaw;
            }

            sx += sample.X;
            sy += sample.Y;
            sz += sample.Z;
            srx += sample.Rx;
            sry += sample.Ry;
            srz += sample.Rz;
            n++;

            await Task.Delay(sampleInterval, ct).ConfigureAwait(false);
        }

        if (n <= 0)
        {
            return;
        }

        var avg = new Pose3(sx / n, sy / n, sz / n, srx / n, sry / n, srz / n);

        lock (_forceLock)
        {
            _baseFrameForceZeroOffset = new Pose3(
                -avg.X,
                -avg.Y,
                -avg.Z,
                -avg.Rx,
                -avg.Ry,
                -avg.Rz);
        }

        TryCompleteReadyIfPossible();
    }

    public async Task WaitUntilSystemReadyAsync(CancellationToken ct = default)
    {
        while (true)
        {
            Task waitTask;
            lock (_stateLock)
            {
                if (IsSystemReady_NoLock())
                {
                    return;
                }

                waitTask = _systemReadyTcs.Task;
            }

            var cancelTask = Task.Delay(Timeout.Infinite, ct);
            var finished = await Task.WhenAny(waitTask, cancelTask).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            await finished.ConfigureAwait(false);
        }
    }

    public void AcknowledgeWorkspaceInvalidation()
    {
        lock (_stateLock)
        {
            _isWorkspaceInvalidated = false;
        }
    }

    public void Dispose()
    {
        _robotLink.BaseFrameTcpForceChanged -= OnBaseFrameTcpForceChanged;
        _robotLink.SlipsheetFrameTcpForceChanged -= OnSlipsheetFrameTcpForceChanged;
        _robotLink.RobotStateChanged -= OnRobotStateChanged;
    }

    private void OnBaseFrameTcpForceChanged(object? sender, Pose3 baseFrameForce)
    {
        lock (_forceLock)
        {
            _lastBaseFrameForceRaw = baseFrameForce;
        }
    }

    private void OnSlipsheetFrameTcpForceChanged(object? sender, Pose3 slipsheetFrameForce)
    {
        Pose3 correctedForce;

        lock (_forceLock)
        {
            correctedForce = new Pose3(
                slipsheetFrameForce.X + _baseFrameForceZeroOffset.X,
                slipsheetFrameForce.Y + _baseFrameForceZeroOffset.Y,
                slipsheetFrameForce.Z + _baseFrameForceZeroOffset.Z,
                slipsheetFrameForce.Rx + _baseFrameForceZeroOffset.Rx,
                slipsheetFrameForce.Ry + _baseFrameForceZeroOffset.Ry,
                slipsheetFrameForce.Rz + _baseFrameForceZeroOffset.Rz);

            _lastCorrectedSlipsheetFrameForce = correctedForce;
        }

        bool armed;
        lock (_stateLock)
        {
            armed = _isForceMonitoringArmed;

            if (_systemReadyTcs.Task.IsCompleted && !IsSystemReady_NoLock())
            {
                _systemReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        if (armed && !IsForceOk(correctedForce.Z))
        {
            HandleForceExceeded(correctedForce);
        }
        else
        {
            TryCompleteReadyIfPossible();
        }
    }

    private void OnRobotStateChanged(object? sender, RobotStateChangedEventArgs e)
    {
        lock (_stateLock)
        {
            _lastRobotState = e.State;

            if (_systemReadyTcs.Task.IsCompleted && !IsSystemReady_NoLock())
            {
                _systemReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        var reason = GetInterruptionReason(e.State);
        if (reason != RobotInterruptionReason.None)
        {
            HandleRobotStateInterruption(reason, e.State);
        }
        else
        {
            TryCompleteReadyIfPossible();
        }
    }

    private void HandleForceExceeded(Pose3 correctedForce)
    {
        var robotState = _robotLink.LatestRobotState;
        var interruptedActiveRun = CancelActiveRunIfAny();

        lock (_stateLock)
        {
            _isWorkspaceInvalidated = true;
        }

        DebouncedStopAndRetractRobotAsync();

        RaiseInterruptedOnce(
            new RobotInterruptedEventArgs(
                RobotInterruptionReason.ForceExceeded,
                interruptedActiveRun,
                workspaceInvalidated: true,
                robotState,
                correctedForce));
    }

    private void HandleRobotStateInterruption(RobotInterruptionReason reason, RobotState robotState)
    {
        var interruptedActiveRun = CancelActiveRunIfAny();

        lock (_stateLock)
        {
            _isWorkspaceInvalidated = true;
        }

        RaiseInterruptedOnce(
            new RobotInterruptedEventArgs(
                reason,
                interruptedActiveRun,
                workspaceInvalidated: true,
                robotState,
                correctedSlipsheetFrameForce: null));
    }

    private bool CancelActiveRunIfAny()
    {
        var cts = _activeRunCts;
        if (cts is null)
        {
            return false;
        }

        try
        {
            cts.Cancel();
        }
        catch
        {
            // ignored intentionally
        }

        return true;
    }

    private void DebouncedStopAndRetractRobotAsync()
    {
        if (Interlocked.CompareExchange(ref _stopInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _robotAdapter.StopAsync(CancellationToken.None).ConfigureAwait(false);

                Pose3 currentPose = _robotLink.LatestTcpPoseSlipsheetFrame ?? throw new InvalidOperationException("No TCP pose available.");

                Pose3 retractPose = currentPose;
                retractPose.Z += 2;

                Pose3 retractPoseBaseFrame = _mapper.SlipToBasePose(retractPose);

                await _robotAdapter.MoveLinearAsync(
                    retractPoseBaseFrame.X,
                    retractPoseBaseFrame.Y,
                    retractPoseBaseFrame.Z,
                    retractPoseBaseFrame.Rx,
                    retractPoseBaseFrame.Ry,
                    retractPoseBaseFrame.Rz,
                    5.0,
                    10.0,
                    CancellationToken.None).ConfigureAwait(false);

            }
            catch
            {
                // ignored intentionally
            }
            finally
            {
                Interlocked.Exchange(ref _stopInFlight, 0);
                TryCompleteReadyIfPossible();
            }
        });
    }

    private void RaiseInterruptedOnce(RobotInterruptedEventArgs args)
    {
        if (Interlocked.CompareExchange(ref _interruptionActive, 1, 0) != 0)
        {
            return;
        }

        RobotInterrupted?.Invoke(this, args);
    }

    private void TryCompleteReadyIfPossible()
    {
        bool ready;

        lock (_stateLock)
        {
            ready = IsSystemReady_NoLock();
            if (ready)
            {
                Interlocked.Exchange(ref _interruptionActive, 0);
            }
        }

        if (ready)
        {
            _systemReadyTcs.TrySetResult(true);
        }
    }

    private bool IsSystemReadySnapshot()
    {
        lock (_stateLock)
        {
            return IsSystemReady_NoLock();
        }
    }

    private bool IsSystemReady_NoLock()
    {
        if (!IsRobotStateReady(_lastRobotState))
        {
            return false;
        }

        if (_isForceMonitoringArmed)
        {
            double z;
            lock (_forceLock)
            {
                z = _lastCorrectedSlipsheetFrameForce.Z;
            }

            if (!IsForceOk(z))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsRobotStateReady(RobotState s)
    {
        if (!s.Connected) return false;
        if (s.EStop) return false;
        if (s.ProtectiveStop) return false;
        if (s.Fault) return false;

        return true;
    }

    private bool IsForceOk(double forceZ)
    {
        return forceZ < _zForceLimitN;
    }

    private static RobotInterruptionReason GetInterruptionReason(RobotState state)
    {
        if (!state.Connected)
        {
            return RobotInterruptionReason.Disconnected;
        }

        if (state.EStop)
        {
            return RobotInterruptionReason.EmergencyStop;
        }

        if (state.ProtectiveStop)
        {
            return RobotInterruptionReason.ProtectiveStop;
        }

        if (state.Fault)
        {
            return RobotInterruptionReason.Fault;
        }

        return RobotInterruptionReason.None;
    }
}
