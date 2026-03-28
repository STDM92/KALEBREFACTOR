using KALEB.Contracts;

using NLog;

namespace KALEB.RobotController;

public enum RobotLinkState
{
    Disconnected,
    Connecting,
    Connected,
    ProtectiveStop,
    EmergencyStop,
    Fault
}

public interface IRobotLink
{
    RobotLinkState State { get; }

    RobotState LatestRobotState { get; }
    Pose3? LatestTcpPoseBaseFrame { get; }
    Pose3? LatestTcpPoseSlipsheetFrame { get; }
    Pose3? LatestTcpForceBaseFrame { get; }
    Pose3? LatestTcpForceSlipsheetFrame { get; }
    event EventHandler<RobotLinkState>? StateChanged;
    event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;

    event EventHandler<Pose3>? BaseFrameTcpForceChanged;
    event EventHandler<Pose3>? SlipsheetFrameTcpForceChanged;

    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
}

public sealed class RobotLink(IRobotAdapter robot) : IRobotLink
{
    private static readonly Logger UiLogger = LogManager.GetLogger("UiLogger");


    private readonly object _forceEvtLock = new();

    private EventHandler<RobotStateChangedEventArgs>? _onAdapterState;

    private EventHandler<Pose3>? _onAdapterBaseForce;
    private EventHandler<Pose3>? _onAdapterSlipForce;

    private EventHandler<Pose3>? _baseForceChanged;
    private EventHandler<Pose3>? _slipForceChanged;

    private int _baseForceSubscribers;
    private int _slipForceSubscribers;

    private volatile RobotLinkState _state = RobotLinkState.Disconnected;

    public RobotLinkState State => _state;
    public event EventHandler<RobotLinkState>? StateChanged;
    public event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;
    public RobotState LatestRobotState => robot.LatestRobotState;

    public Pose3? LatestTcpPoseBaseFrame => robot.LatestTcpPoseBaseFrame;
    public Pose3? LatestTcpPoseSlipsheetFrame => robot.LatestTcpPoseSlipsheetFrame;
    public Pose3? LatestTcpForceBaseFrame => robot.LatestTcpForceBaseFrame;
    public Pose3? LatestTcpForceSlipsheetFrame => robot.LatestTcpForceSlipsheetFrame;
    public JointsRad? LatestJointsRad => robot.LatestJointsRad;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (_state is RobotLinkState.Connected or RobotLinkState.Connecting)
        {
            return;
        }

        Set(RobotLinkState.Connecting);

        try
        {
            await robot.ConnectAsync(ct).ConfigureAwait(false);

            _onAdapterState = (_, e) =>
            {
                // forward
                try
                {
                    RobotStateChanged?.Invoke(this, e);
                }
                catch (Exception ex)
                {
                    UiLogger.Error(ex, "Unhandled exception in RobotStateChanged subscriber.");
                }

                // map link state
                var s = e.State;
                if (s.EStop)
                {
                    Set(RobotLinkState.EmergencyStop);
                }
                else if (s.ProtectiveStop)
                {
                    Set(RobotLinkState.ProtectiveStop);
                }
                else if (s.Fault)
                {
                    Set(RobotLinkState.Fault);
                }
                else if (s.Connected)
                {
                    Set(RobotLinkState.Connected);
                }
                else
                {
                    Set(RobotLinkState.Disconnected);
                }
            };

            robot.RobotStateChanged += _onAdapterState;

            // publish initial snapshot
            var s0 = robot.LatestRobotState;
            try
            {
                RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(s0));
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "Unhandled exception in initial RobotStateChanged snapshot publish.");
            }

            // set state from snapshot
            if (s0.EStop)
            {
                Set(RobotLinkState.EmergencyStop);
            }
            else if (s0.ProtectiveStop)
            {
                Set(RobotLinkState.ProtectiveStop);
            }
            else if (s0.Fault)
            {
                Set(RobotLinkState.Fault);
            }
            else if (s0.Connected)
            {
                Set(RobotLinkState.Connected);
            }
            else
            {
                Set(RobotLinkState.Disconnected);
            }

            lock (_forceEvtLock)
            {
                EnsureAdapterForceHooksLocked();
            }
        }
        catch
        {
            Set(RobotLinkState.Disconnected);
            throw;
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        try
        {
            if (_onAdapterState != null)
            {
                robot.RobotStateChanged -= _onAdapterState;

                _onAdapterState = null;
            }

            lock (_forceEvtLock)
            {
                if (_onAdapterBaseForce is not null)
                {
                    robot.BaseFrameTcpForceChanged -= _onAdapterBaseForce;
                    _onAdapterBaseForce = null;
                }
                if (_onAdapterSlipForce is not null)
                {
                    robot.SlipsheetFrameTcpForceChanged -= _onAdapterSlipForce;
                    _onAdapterSlipForce = null;
                }
            }

            await robot.DisconnectAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(RobotState.AllOff));
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "Unhandled exception in RobotStateChanged subscriber during disconnect.");
            }

            Set(RobotLinkState.Disconnected);
        }
    }



    public event EventHandler<Pose3>? BaseFrameTcpForceChanged
    {
        add
        {
            if (value is null) return;
            lock (_forceEvtLock)
            {
                _baseForceChanged += value;
                _baseForceSubscribers++;

                EnsureAdapterForceHooksLocked();
            }
        }
        remove
        {
            if (value is null) return;
            lock (_forceEvtLock)
            {
                _baseForceChanged -= value;
                _baseForceSubscribers = Math.Max(0, _baseForceSubscribers - 1);

                TearDownAdapterForceHooksIfUnusedLocked();
            }
        }
    }

    public event EventHandler<Pose3>? SlipsheetFrameTcpForceChanged
    {
        add
        {
            if (value is null) return;
            lock (_forceEvtLock)
            {
                _slipForceChanged += value;
                _slipForceSubscribers++;

                EnsureAdapterForceHooksLocked();
            }
        }
        remove
        {
            if (value is null) return;
            lock (_forceEvtLock)
            {
                _slipForceChanged -= value;
                _slipForceSubscribers = Math.Max(0, _slipForceSubscribers - 1);

                TearDownAdapterForceHooksIfUnusedLocked();
            }
        }
    }

    private void EnsureAdapterForceHooksLocked()
    {
        // Only hook if connected (or connecting but already subscribed after Connect)
        if (_state is RobotLinkState.Disconnected) return;

        if (_onAdapterBaseForce is null)
        {
            _onAdapterBaseForce = (_, f) =>
            {
                var h = _baseForceChanged;
                if (h is null) return;
                try { h.Invoke(this, f); }
                catch (Exception ex) { UiLogger.Error(ex, "Unhandled exception in BaseFrameTcpForceChanged subscriber."); }
            };
            robot.BaseFrameTcpForceChanged += _onAdapterBaseForce;
        }

        if (_onAdapterSlipForce is null)
        {
            _onAdapterSlipForce = (_, f) =>
            {
                var h = _slipForceChanged;
                if (h is null) return;
                try { h.Invoke(this, f); }
                catch (Exception ex) { UiLogger.Error(ex, "Unhandled exception in SlipsheetFrameTcpForceChanged subscriber."); }
            };
            robot.SlipsheetFrameTcpForceChanged += _onAdapterSlipForce;
        }
    }

    private void TearDownAdapterForceHooksIfUnusedLocked()
    {
        if (_baseForceSubscribers == 0 && _onAdapterBaseForce is not null)
        {
            robot.BaseFrameTcpForceChanged -= _onAdapterBaseForce;
            _onAdapterBaseForce = null;
        }

        if (_slipForceSubscribers == 0 && _onAdapterSlipForce is not null)
        {
            robot.SlipsheetFrameTcpForceChanged -= _onAdapterSlipForce;
            _onAdapterSlipForce = null;
        }
    }


    private void Set(RobotLinkState s)
    {
        if (_state == s)
        {
            return;
        }

        _state = s;

        try
        {
            StateChanged?.Invoke(this, s);
        }
        catch
        {
            /* ignore */
        }
    }
}
