using System.Globalization;
using System.Numerics;
using System.Text;
using System.Net;
using System.Net.Sockets;

using KALEB.Contracts;
using KALEB.Workspace;
using KALEB.Coordinates;

using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

public sealed class Ur20Adapter : IRobotAdapter, IAsyncDisposable
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private static readonly Logger scriptPortLogger = LogManager.GetLogger("UrScriptPortLogger");

    private const string AccSocketName = "acc";
    private const string DoneToken = "DONE";
    private const string StartToken = "STARTSCRIPT";
    private const string AliveToken = "ALIVE";
    private const double AliveIntervalSeconds = 0.5;

    private readonly UrMotionOptions _motion;
    private readonly UrOptions _options;
    private readonly IMoveFrameMapper _mapper;
    private UrDashboardClient? _dashboard;
    private EventHandler<UrStateSnapshot>? _firstSnapHandler;

    private IUrStateClient? _realtime;
    private UrScriptClient? _script;

    private EventHandler<UrStateSnapshot>? _tcpBridgeHandler;

    private int _robotLockedById = 0;

    public Ur20Adapter(UrOptions options, UrMotionOptions motion, IMoveFrameMapper mapper)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _mapper  = mapper  ?? throw new ArgumentNullException(nameof(mapper));
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }

    public event EventHandler<Pose3>? BaseFrameTcpPoseChanged;
    public event EventHandler<Pose3>? SlipsheetFrameTcpPoseChanged;
    public event EventHandler<Pose3>? BaseFrameTcpForceChanged;
    public event EventHandler<Pose3>? SlipsheetFrameTcpForceChanged;
    public event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;

    public RobotState LatestRobotState { get; private set; } = RobotState.AllOff;


    public Pose3? LatestTcpForceBaseFrame { get; private set; }
    public Pose3? LatestTcpForceSlipsheetFrame { get; private set; }


    public Pose3? LatestTcpPoseBaseFrame { get; private set; }
    public Pose3? LatestTcpPoseSlipsheetFrame { get; private set; }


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

    //====================================================
    //------------------- Live Cylce ---------------------
    //====================================================
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        _dashboard = new UrDashboardClient(_options);
        _script = new UrScriptClient(_options);
        _realtime = new UrRtdeClient(_options);


        _tcpBridgeHandler = OnRealtimeStateUpdated;
        _realtime.StateUpdated += _tcpBridgeHandler;

        var firstSnapTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _firstSnapHandler = (s, e) =>
        {
            firstSnapTcs.TrySetResult(true);
            if (_realtime != null && _firstSnapHandler != null)
            {
                _realtime.StateUpdated -= _firstSnapHandler;
            }

            _firstSnapHandler = null;
        };
        _realtime.StateUpdated += _firstSnapHandler;

        if (!await _dashboard.ConnectAsync(ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("UR Dashboard connection failed");
        }

        if (!await _script.ConnectAsync(ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("UR Script connection failed");
        }

        if (!await _realtime.ConnectAsync(ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("UR Realtime connection failed");
        }

        // Best-effort power on + brake release
        try
        {
            _ = await _dashboard.PowerOnAsync(ct).ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            _ = await _dashboard.BrakeReleaseAsync(ct).ConfigureAwait(false);
        }
        catch
        {
        }

        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(Math.Max(1000, _options.SocketConnectTimeoutMs));
        try
        {
            await firstSnapTcs.Task.WaitAsync(waitCts.Token).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await StopAsync(ct);
        if (_realtime != null)
        {
            if (_tcpBridgeHandler != null)
            {
                _realtime.StateUpdated -= _tcpBridgeHandler;
            }

            if (_firstSnapHandler != null)
            {
                _realtime.StateUpdated -= _firstSnapHandler;
            }

            _tcpBridgeHandler = null;
            _firstSnapHandler = null;

            await _realtime.DisconnectAsync().ConfigureAwait(false);
            await _realtime.DisposeAsync().ConfigureAwait(false);
            _realtime = null;
        }

        if (_script != null)
        {
            await _script.DisposeAsync().ConfigureAwait(false);
            _script = null;
        }

        if (_dashboard != null)
        {
            await _dashboard.DisposeAsync().ConfigureAwait(false);
            _dashboard = null;
        }
    }

    //====================================================
    //---------------- Motion Controls ------------------
    //====================================================
    public async Task ExecuteMovesAsync(IReadOnlyList<RobotMoveMm> moves, CancellationToken ct = default)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        if (_realtime is null)
        {
            throw new InvalidOperationException("UR realtime client is not connected");
        }

        if (moves is null || moves.Count == 0)
        {
            return;
        }

        // Build and send the full path using the ACK-wrapping helper
        await SendAckScriptAsync(
            "kaleb_path",
            sb =>
            {

                logger.Info("Waiting for URScript Achknowledge... ");
                for (var i = 0; i < moves.Count; i++)
                {
                    var m = moves[i];
                    var isLast = i == moves.Count - 1;

                    var a = UrUnitConv.Mmps2ToMps2(m.Accel > 0 ? m.Accel : _motion.StandardAccelMmPerS2);
                    var v = UrUnitConv.MmpsToMps(m.Speed > 0 ? m.Speed : _motion.StandardSpeedMmPerS);
                    var r = isLast ? 0.0 : UrUnitConv.MmBlendToM(_motion.BlendMm); // stop at end

                    if (m.UseJointMove)
                    {
                        AppendMoveJFromPose(sb,
                            UrUnitConv.MmToM(m.X),
                            UrUnitConv.MmToM(m.Y),
                            UrUnitConv.MmToM(m.Z),
                            m.Rx, m.Ry, m.Rz,
                            a, v, r);
                    }
                    else
                    {
                        AppendMoveL(
                            sb,
                            UrUnitConv.MmToM(m.X),
                            UrUnitConv.MmToM(m.Y),
                            UrUnitConv.MmToM(m.Z),
                            m.Rx, m.Ry, m.Rz,
                            a, v, r
                        );
                    }
                }
            },
            TimeSpan.FromSeconds(30),
            ct).ConfigureAwait(false);
        logger.Info("URScript Achknowledge received");
    }

    //Move
    public async Task MoveLinearAsync(
        Pose3 pose, double speedMmPerS, double accelMmPerS2, CancellationToken ct = default)
    {
        await MoveLinearAsync(pose.X, pose.Y, pose.Z, pose.Rx, pose.Ry, pose.Rz, speedMmPerS, accelMmPerS2, ct);
    }

    public async Task MoveLinearAsync(
        double xMm, double yMm, double zMm, double rX, double rY, double rZ,
        double speedMmPerS, double accelMmPerS2, CancellationToken ct = default)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        var effSpeed = speedMmPerS > 0 ? speedMmPerS : _motion.StandardSpeedMmPerS;
        var effAccel = accelMmPerS2 > 0 ? accelMmPerS2 : _motion.StandardAccelMmPerS2;

        await SendAckScriptAsync(
            "kaleb_single_movel",
            sb =>
            {
                AppendMoveL(
                    sb,
                    UrUnitConv.MmToM(xMm), UrUnitConv.MmToM(yMm), UrUnitConv.MmToM(zMm),
                    rX, rY, rZ,
                    UrUnitConv.Mmps2ToMps2(effAccel),
                    UrUnitConv.MmpsToMps(effSpeed),
                    UrUnitConv.MmBlendToM(_motion.BlendMm)
                );
            },
            TimeSpan.FromSeconds(30),
            ct).ConfigureAwait(false);
    }

    //MoveJ with IK Path via pose
    public async Task MoveJointAsync(
        Pose3 poseBaseMmRad,
        double speedMmPerS,
        double accelMmPerS2,
        CancellationToken ct = default)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        // Heuristic: map linear inputs to joint units (tune as needed)
        var vj = Math.Clamp(speedMmPerS / 1000.0, 0.05, 2.0); // rad/s
        var aj = Math.Clamp(accelMmPerS2 / 1000.0, 0.5, 5.0); // rad/s^2

        var x = poseBaseMmRad.X / 1000.0;
        var y = poseBaseMmRad.Y / 1000.0;
        var z = poseBaseMmRad.Z / 1000.0;

        await SendAckScriptAsync(
            "kaleb_movej_pose",
            sb =>
            {
                AppendMoveJFromPose(
                    sb,
                    x, y, z,
                    poseBaseMmRad.Rx, poseBaseMmRad.Ry, poseBaseMmRad.Rz,
                    aj, vj,
                    0.0);
            },
            TimeSpan.FromSeconds(30),
            ct).ConfigureAwait(false);
    }

    //MoveJ directly via joint positions
    public async Task MoveJointAsync(
        JointsRad jointsRad,
        double aRadPerS2,
        double vRadPerS,
        CancellationToken ct = default)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        await SendAckScriptAsync(
            "kaleb_movej_q",
            sb =>
            {
                sb.Append("  movej([")
                    .Append(F(jointsRad.J1)).Append(",")
                    .Append(F(jointsRad.J2)).Append(",")
                    .Append(F(jointsRad.J3)).Append(",")
                    .Append(F(jointsRad.J4)).Append(",")
                    .Append(F(jointsRad.J5)).Append(",")
                    .Append(F(jointsRad.J6)).Append("]")
                    .Append(", a=").Append(F(aRadPerS2))
                    .Append(", v=").Append(F(vRadPerS))
                    .Append(")\n");
            },
            TimeSpan.FromSeconds(30),
            ct).ConfigureAwait(false);
    }


    //====================================================
    //------------ Queries and Stop Controls -------------
    //====================================================
    public Task<Pose3> GetTcpPoseAsync(CancellationToken ct = default)
    {
        var tcp = _realtime?.Latest?.TcpPoseM_RxRyRz;
        if (tcp == null || tcp.Length < 6)
        {
            return Task.FromResult(new Pose3());
        }

        return Task.FromResult(new Pose3(
            tcp[0] * 1000.0, tcp[1] * 1000.0, tcp[2] * 1000.0,
            tcp[3], tcp[4], tcp[5]));
    }

    public Task<Pose3> GetTcpForceAsync(CancellationToken ct = default)
    {
        var tcpForce = _realtime?.Latest?.TcpForce;
        if (tcpForce == null || tcpForce.Length < 6)
        {
            return Task.FromResult(new Pose3());
        }

        return Task.FromResult(new Pose3(
            tcpForce[0], tcpForce[1], tcpForce[2],
            tcpForce[3], tcpForce[4], tcpForce[5]));
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_script != null)
        {
            var decel = 5000;
            //var decel = _motion.StopDecelMmPerS2 > 0 ? _motion.StopDecelMmPerS2 : _motion.StandardAccelMmPerS2;
            var a = UrUnitConv.Mmps2ToMps2(decel);
            _ = await _script.SendProgramAsync($"stopl({a.ToString("0.############", CultureInfo.InvariantCulture)})\n",
                    ct)
                .ConfigureAwait(false);
        }

        try
        {
            if (_dashboard != null)
            {
                await _dashboard.StopAsync(ct).ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }




    public async Task EStopAsync(CancellationToken ct = default)
    {
        try
        {
            if (_script != null)
            {
                _ = await _script.SendProgramAsync("stopj(10.0)\n", ct).ConfigureAwait(false);
            }
        }
        catch
        {
            uilogger.Error("Sending script failed due to script error");
        }

        try
        {
            if (_dashboard != null)
            {
                _ = await _dashboard.StopAsync(ct).ConfigureAwait(false);
            }
        }
        catch
        {
        }

        await DisconnectAsync(ct).ConfigureAwait(false);
    }

    public Task<JointsRad> GetJointsRadAsync(CancellationToken ct = default)
    {
        var joints = _realtime?.Latest?.JointsRad;
        if (joints == null || joints.Length < 6)
        {
            return Task.FromResult(new JointsRad(0, 0, 0, 0, 0, 0));
        }

        return Task.FromResult(new JointsRad(joints[0], joints[1], joints[2], joints[3], joints[4], joints[5]));
    }

    public async Task SetSpeedSliderAsync(double percent, CancellationToken ct = default)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        // UI-friendly: 0..100
        percent = Math.Clamp(percent, 0.1, 100.0); // avoid hard 0.0
        var fraction = percent / 100.0;

        var program = BuildSetSpeedSliderUrScript(fraction);

        var ok = await _script.SendProgramAsync(program, ct).ConfigureAwait(false);
        if (!ok)
        {
            throw new InvalidOperationException("Failed to send speed slider program");
        }

        // No await confirmation here unless you add RTDE later.
        // This call is "fire-and-forget" by design.
    }

    private static string BuildSetSpeedSliderUrScript(double fraction01)
    {
        fraction01 = Math.Clamp(fraction01, 0.001, 1.0);

        // URScript wants dot decimal separator
        var s = fraction01.ToString("0.###", CultureInfo.InvariantCulture);

        // UR-supported trick: controller-local socket command
        return $@"
                    sec kaleb_set_speed():
                      ok = socket_open(""127.0.0.1"", 30003)
                      if ok:
                        socket_send_string(""set speed"")
                        socket_send_string(""{s}"")
                        socket_send_byte(10)
                        socket_close()
                      end
                    end
                    ";
    }

    //====================================================
    //------------- Real-time state update --------------
    //====================================================
    private void OnRealtimeStateUpdated(object? s, UrStateSnapshot snap)
    {
        try
        {
            var connected = snap.Connected;
            var powerOn = snap.PowerOn;
            var eStop = snap.SafetyStatus == UrSafetyStatus.ROBOT_EMERGENCY_STOP;
            bool pStop = snap.SafetyStatus == UrSafetyStatus.AUTOMATIC_MODE_SAFEGUARD_STOP;
            var fault = snap.SafetyStatus == UrSafetyStatus.FAULT;


            var enabled = snap.RobotMode == UrRobotMode.RUNNING;

            // ---- Robot State ----

            var curState = new RobotState(connected, enabled, powerOn, eStop, pStop, fault);

            if (!curState.Equals(LatestRobotState))
            {
                LatestRobotState = curState;
                RobotStateChanged?.Invoke(this, new RobotStateChangedEventArgs(curState));
            }

            //---- TCP Pose ----

            var pose = snap.TcpPoseM_RxRyRz;
            if (pose is { Length: >= 6 })
            {
                var basePose = new Pose3(pose[0] * 1000.0, pose[1] * 1000.0, pose[2] * 1000.0, pose[3], pose[4], pose[5]);
                LatestTcpPoseBaseFrame = basePose;
                LatestTcpPoseSlipsheetFrame = _mapper.BaseToSlipPose(basePose);
                BaseFrameTcpPoseChanged?.Invoke(this, basePose);
                SlipsheetFrameTcpPoseChanged?.Invoke(this, LatestTcpPoseSlipsheetFrame);
            }

            var q = snap.JointsRad;
            if (q is { Length: >= 6 })
            {
                LatestJointsRad = new JointsRad(q[0], q[1], q[2], q[3], q[4], q[5]);
            }

            //---- TCP Force ----

            var force = snap.TcpForce;
            if (force is { Length: >= 6 })
            {
                var currentForceBaseFrame = new Pose3(force[0], force[1], force[2], force[3], force[4], force[5]);
                LatestTcpForceBaseFrame = currentForceBaseFrame;

                var baseHandlers = BaseFrameTcpForceChanged;
                var slipHandlers = SlipsheetFrameTcpForceChanged;

                if (slipHandlers is not null)
                {
                    var slipForce = _mapper.BaseToSlipWrench(currentForceBaseFrame);
                    LatestTcpForceSlipsheetFrame = slipForce;
                    slipHandlers.Invoke(this, slipForce);
                }
                else
                {
                    LatestTcpForceSlipsheetFrame = null;
                }

                baseHandlers?.Invoke(this, currentForceBaseFrame);

            }
        }
        catch
        {
            // swallow in adapter
        }
    }




    //====================================================
    //------------- Script builder helpers --------------
    //====================================================

    private static void AppendMoveL(StringBuilder sb, double x, double y, double z, double rx, double ry, double rz,
        double a, double v, double blendR)
    {
        sb.Append("  movel(p[");
        sb.Append(F(x)).Append(", ");
        sb.Append(F(y)).Append(", ");
        sb.Append(F(z)).Append(", ");
        sb.Append(F(rx)).Append(", ");
        sb.Append(F(ry)).Append(", ");
        sb.Append(F(rz)).Append(']');
        sb.Append(", a=").Append(F(a));
        sb.Append(", v=").Append(F(v));
        if (blendR > 0)
        {
            sb.Append(", r=").Append(F(blendR));
        }

        sb.Append(")\n");
    }

    private static void AppendMoveJFromPose(
        StringBuilder sb,
        double x, double y, double z, double rx, double ry, double rz,
        double aMPerS2, double vMPerS,
        double blendR)
    {
        // Inline-IK: qnear stabilisiert die IK-Lösung (verhindert „random flips“ zwischen Lösungen).
        sb.Append("  _target = p[");
        sb.Append(F(x)).Append(", ");
        sb.Append(F(y)).Append(", ");
        sb.Append(F(z)).Append(", ");
        sb.Append(F(rx)).Append(", ");
        sb.Append(F(ry)).Append(", ");
        sb.Append(F(rz)).Append("]\n");

        sb.Append("  _qnear  = get_actual_joint_positions()\n");
        sb.Append("  _q      = get_inverse_kin(_target, _qnear)\n");

        sb.Append("  movej(_q, a=").Append(F(aMPerS2)).Append(", v=").Append(F(vMPerS));
        if (blendR > 0)
        {
            sb.Append(", r=").Append(F(blendR));
        }
        sb.Append(")\n");
    }


    private static string BuildMovejFromPoseURScript(
        double x, double y, double z, double rx, double ry, double rz,
        double aRadPerS2, double vRadPerS)
    {
        string F2(double d)
        {
            return d.ToString("0.########", CultureInfo.InvariantCulture);
        }

        var sb = new StringBuilder();
        sb.AppendLine("def kaleb_movej_from_pose():");
        sb.AppendLine($"  _target = p[{F2(x)},{F2(y)},{F2(z)},{F2(rx)},{F2(ry)},{F2(rz)}]");
        sb.AppendLine("  _qnear  = get_actual_joint_positions()");
        sb.AppendLine("  _q      = get_inverse_kin(_target, _qnear)");
        sb.AppendLine($"  movej(_q, a={F2(aRadPerS2)}, v={F2(vRadPerS)})");
        sb.AppendLine("end");
        sb.AppendLine("kaleb_movej_from_pose()");
        return sb.ToString();
    }

    private static string BuildMovejFromJointsURScript(JointsRad q, double aRadPerS2, double vRadPerS)
    {
        string F2(double d)
        {
            return d.ToString("0.########", CultureInfo.InvariantCulture);
        }

        var sb = new StringBuilder();
        sb.AppendLine("def kaleb_movej_q():");
        sb.AppendLine(
            $"  movej([{F2(q.J1)},{F2(q.J2)},{F2(q.J3)},{F2(q.J4)},{F2(q.J5)},{F2(q.J6)}], a={F2(aRadPerS2)}, v={F2(vRadPerS)})");
        sb.AppendLine("end");
        sb.AppendLine("kaleb_movej_q()");
        return sb.ToString();
    }

    private static string F(double d)
    {
        return d.ToString("0.############", CultureInfo.InvariantCulture);
    }

    //====================================================
    //----------- Other Helpers and Utilities ------------
    //====================================================

    private async Task WaitForJointsReachedAsync(JointsRad target, double tolRad, int steadySamples,
        CancellationToken ct)
    {
        if (_realtime is null)
        {
            return;
        }

        var okCount = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var cur = await GetJointsRadAsync(ct).ConfigureAwait(false);

            // simple max error per joint (you can add wrap-to-pi if needed)
            var maxErr = Max6(
                Math.Abs(cur.J1 - target.J1),
                Math.Abs(cur.J2 - target.J2),
                Math.Abs(cur.J3 - target.J3),
                Math.Abs(cur.J4 - target.J4),
                Math.Abs(cur.J5 - target.J5),
                Math.Abs(cur.J6 - target.J6));

            okCount = maxErr <= tolRad ? okCount + 1 : 0;
            if (okCount >= steadySamples)
            {
                break;
            }

            await Task.Delay(20, ct).ConfigureAwait(false);
        }
    }

    private static Matrix4x4 AxisAngleToMatrix(double rx, double ry, double rz)
    {
        var theta = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        if (theta < 1e-12)
        {
            return Matrix4x4.Identity;
        }

        float ax = (float)(rx / theta), ay = (float)(ry / theta), az = (float)(rz / theta);
        float s = (float)Math.Sin(theta), c = (float)Math.Cos(theta), t = 1f - c;

        return new Matrix4x4(
            t * ax * ax + c, t * ax * ay - s * az, t * ax * az + s * ay, 0,
            t * ax * ay + s * az, t * ay * ay + c, t * ay * az - s * ax, 0,
            t * ax * az - s * ay, t * ay * az + s * ax, t * az * az + c, 0,
            0, 0, 0, 1);
    }

    private static double AngularDistance(Matrix4x4 Rc, Matrix4x4 Rt)
    {
        // Rerr = Rc * Rt^T
        var RtT = new Matrix4x4(
            Rt.M11, Rt.M21, Rt.M31, 0,
            Rt.M12, Rt.M22, Rt.M32, 0,
            Rt.M13, Rt.M23, Rt.M33, 0,
            0, 0, 0, 1);

        var Rerr = Matrix4x4.Multiply(Rc, RtT);
        double tr = Rerr.M11 + Rerr.M22 + Rerr.M33;
        var cos = (tr - 1.0) * 0.5;
        if (cos > 1.0)
        {
            cos = 1.0;
        }

        if (cos < -1.0)
        {
            cos = -1.0;
        }

        return Math.Acos(cos);
    }


    private static double Max3(double a, double b, double c)
    {
        return Math.Max(a, Math.Max(b, c));
    }

    private static double Max6(double a, double b, double c, double d, double e, double f)
    {
        return Math.Max(a, Math.Max(b, Math.Max(c, Math.Max(d, Math.Max(e, f)))));
    }

    private async Task EnsureConnectedAsync(TimeSpan overallTimeout, TimeSpan retryDelay, CancellationToken ct)
    {
        // Wenn wir scheinbar schon connected sind, sparen wir uns das Reconnect-Spam.
        if (_script is not null && _realtime is not null)
        {
            return;
        }

        using var timeoutCts = new CancellationTokenSource(overallTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        Exception? lastError = null;

        while (true)
        {
            linked.Token.ThrowIfCancellationRequested();

            try
            {
                // Hart aber sauber: bei halboffenen Sockets erst sauber weg.
                await DisconnectAsync(linked.Token).ConfigureAwait(false);
            }
            catch
            {
                // best-effort cleanup
            }

            try
            {
                await ConnectAsync(linked.Token).ConfigureAwait(false);

                // Wenn ConnectAsync durchläuft, ist (dank firstSnapTcs) Realtime i.d.R. auch „up“.
                if (_script is not null && _realtime is not null)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            await Task.Delay(retryDelay, linked.Token).ConfigureAwait(false);
        }





    }


    //====================================================
    //-----------UR Script Done Acknowledgement-----------
    //====================================================

    private (string Ip, int Port) GetDefaultAckSettings()
    {
        // Read defaults from configured options. Values are set in appsettings.json under "UrCom".
        return (_options.AckIp, _options.AckPort);
    }

    private async Task SendAckScriptAsync(
        string functionName,
        Action<StringBuilder> appendBody,
        TimeSpan ackTimeout,
        CancellationToken ct,
        string? pcIp = null,
        int? port = null)
    {
        if (_script is null)
        {
            throw new InvalidOperationException("UR script client is not connected");
        }

        var (defIp, defPort) = GetDefaultAckSettings();
        var ip = pcIp ?? defIp;
        var ackPort = port ?? defPort;

        var ackTask = WaitForDoneAckAsync(ackPort, ackTimeout, ct);

        var sb = new StringBuilder();
        sb.Append("def ").Append(functionName).Append("():\n");
        AppendAccSocketOpen(sb, ip, ackPort);
        AppendAccSocketSignal(sb, StartToken);
        AppendAccHeartbeatThreadStart(sb, AliveIntervalSeconds);

        appendBody(sb);

        AppendAccHeartbeatThreadStop(sb);
        AppendAccSocketDoneAndClose(sb);
        sb.Append("end\n");

        var ok = await _script.SendProgramAsync(sb.ToString(), ct).ConfigureAwait(false);
        if (!ok)
        {
            throw new InvalidOperationException($"Failed to send URScript program '{functionName}'");
        }

        await ackTask.ConfigureAwait(false);
    }

    private static async Task<string?> WaitForLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buffer = new byte[1];

        while (true)
        {
            var read = await stream.ReadAsync(buffer, 0, 1, ct).ConfigureAwait(false);
            if (read == 0)
            {
                return sb.Length == 0 ? null : sb.ToString();
            }

            var ch = (char)buffer[0];
            if (ch == '\n')
            {
                return sb.ToString().TrimEnd('\r');
            }

            sb.Append(ch);
        }
    }

    private static async Task WaitForDoneAckAsync(
        int listenPort,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var acceptTimeoutCts = new CancellationTokenSource(timeout);
        using var acceptLinked = CancellationTokenSource.CreateLinkedTokenSource(ct, acceptTimeoutCts.Token);

        var listener = new TcpListener(IPAddress.Any, listenPort);
        listener.Start();

        try
        {
            using var client = await listener.AcceptTcpClientAsync(acceptLinked.Token).ConfigureAwait(false);
            client.NoDelay = true;

            using var stream = client.GetStream();
            bool isFirstMessage = true;

            while (true)
            {
                using var lineTimeoutCts = new CancellationTokenSource(timeout);
                using var lineLinked = CancellationTokenSource.CreateLinkedTokenSource(ct, lineTimeoutCts.Token);

                string? line;
                try
                {
                    line = await WaitForLineAsync(stream, lineLinked.Token).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(line))
                    {
                        scriptPortLogger.Debug("[ACK-SERVER] RECV: {0}", line);
                    }
                }
                catch (OperationCanceledException) when (lineTimeoutCts.IsCancellationRequested)
                {
                    var expectedSignal = isFirstMessage ? StartToken : $"{AliveToken}' or '{DoneToken}";
                    throw new TimeoutException($"Timeout waiting for robot ACK '{expectedSignal}' on port {listenPort}.");
                }

                if (isFirstMessage)
                {
                    if (string.Equals(line, StartToken, StringComparison.Ordinal))
                    {
                        isFirstMessage = false;
                        continue;
                    }

                    throw new InvalidOperationException(
                        $"Unexpected ACK from robot. Expected '{StartToken}', got '{line ?? "<null>"}'.");
                }

                if (string.Equals(line, AliveToken, StringComparison.Ordinal))
                {

                    continue;
                }

                if (string.Equals(line, DoneToken, StringComparison.Ordinal))
                {
                    return;
                }

                throw new InvalidOperationException(
                    $"Unexpected ACK from robot. Expected '{AliveToken}' or '{DoneToken}', got '{line ?? "<null>"}'.");
            }
        }
        catch (OperationCanceledException) when (acceptTimeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"Timeout waiting for robot ACK connection on port {listenPort}.");
        }
        finally
        {
            try { listener.Stop(); } catch { /* ignore */ }
        }
    }

    private static void AppendAccSocketOpen(StringBuilder sb, string pcIp, int port)
    {
        // URScript erwartet IP als String in Quotes
        sb.Append("  socket_open(\"").Append(pcIp).Append("\", ").Append(port).Append(", \"").Append(AccSocketName).Append("\")\n");
    }

    private static void AppendAccSocketSignal(StringBuilder sb, string token)
    {
        sb.Append("  socket_send_string(\"").Append(token).Append("\", \"").Append(AccSocketName).Append("\")\n");
        sb.Append("  socket_send_byte(10, \"").Append(AccSocketName).Append("\")\n");
    }

    private static void AppendAccHeartbeatThreadStart(StringBuilder sb, double intervalSeconds)
    {
        sb.Append("  global kaleb_hb_run = True\n");
        sb.Append("  thread kaleb_heartbeat():\n");
        sb.Append("      sleep(").Append(F(intervalSeconds)).Append(")\n");
        sb.Append("    while kaleb_hb_run:\n");
        AppendAccSocketSignalIndented(sb, AliveToken, "      ");
        sb.Append("      sleep(").Append(F(intervalSeconds)).Append(")\n");
        sb.Append("    end\n");
        sb.Append("  end\n");
        sb.Append("  kaleb_hb = run kaleb_heartbeat()\n");
    }

    private static void AppendAccHeartbeatThreadStop(StringBuilder sb)
    {
        sb.Append("  kaleb_hb_run = False\n");
        sb.Append("  kill kaleb_hb\n");
    }

    private static void AppendAccSocketDoneAndClose(StringBuilder sb)
    {
        AppendAccSocketSignal(sb, DoneToken);
        sb.Append("  socket_close(\"").Append(AccSocketName).Append("\")\n");
    }

    private static void AppendAccSocketSignalIndented(StringBuilder sb, string token, string indent)
    {
        sb.Append(indent).Append("socket_send_string(\"").Append(token).Append("\", \"").Append(AccSocketName).Append("\")\n");
        sb.Append(indent).Append("socket_send_byte(10, \"").Append(AccSocketName).Append("\")\n");
    }
}
