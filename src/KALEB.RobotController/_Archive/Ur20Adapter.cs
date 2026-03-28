using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
// ... existing code ...
namespace KALEB.RobotController
{
    public sealed class Ur20Adapter : IRobotAdapter, IAsyncDisposable
    {
        private readonly UrOptions _options;
        private readonly UrMotionOptions _motion;
        private UrDashboardClient? _dashboard;
        private UrScriptClient? _script;
        private UrRealtimeClient? _realtime;

        private EventHandler<UrStateSnapshot>? _tcpBridgeHandler;
        private EventHandler<UrStateSnapshot>? _firstSnapHandler;

        public event EventHandler<TcpPoseMm>? TcpPoseChangedBase;
        public event EventHandler<RobotStateChangedEventArgs>? RobotStateChanged;
        private RobotState _lastState = RobotState.AllOff;
        private TcpPoseMm? _lastPose;
        private UrJointsRad? _lastJointsRad;

        public RobotState LatestRobotState => _lastState;
        public TcpPoseMm? LatestTcpPose   => _lastPose;
        public UrJointsRad? LatestJointsRad => _lastJointsRad;

        public Ur20Adapter(UrOptions options, UrMotionOptions motion)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        }

        // lifecycle
        public async Task ConnectAsync(CancellationToken ct = default)
        {
            _dashboard = new UrDashboardClient(_options);
            _script = new UrScriptClient(_options);
            _realtime = new UrRealtimeClient(_options);

            // Realtime → TCP Pose Event (named handler to avoid leaks)
            _tcpBridgeHandler = OnRealtimeStateUpdated;
            _realtime.StateUpdated += _tcpBridgeHandler;

            var firstSnapTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _firstSnapHandler = (s, e) =>
            {
                firstSnapTcs.TrySetResult(true);
                if (_realtime != null && _firstSnapHandler != null)
                    _realtime.StateUpdated -= _firstSnapHandler;
                _firstSnapHandler = null;
            };
            _realtime.StateUpdated += _firstSnapHandler;

            // Connect sockets
            if (!await _dashboard.ConnectAsync(ct).ConfigureAwait(false))
                throw new InvalidOperationException("UR Dashboard connection failed");
            if (!await _script.ConnectAsync(ct).ConfigureAwait(false))
                throw new InvalidOperationException("UR Script connection failed");

            // Start realtime and wait for a first snapshot
            if (!await _realtime.ConnectAsync(ct).ConfigureAwait(false))
                throw new InvalidOperationException("UR Realtime connection failed");

            // Power on and brake release via dashboard (best effort)
            try { _ = await _dashboard.PowerOnAsync(ct).ConfigureAwait(false); } catch { /* ignore */ }
            try { _ = await _dashboard.BrakeReleaseAsync(ct).ConfigureAwait(false); } catch { /* ignore */ }

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            waitCts.CancelAfter(Math.Max(1000, _options.SocketConnectTimeoutMs));
            try { await firstSnapTcs.Task.WaitAsync(waitCts.Token).ConfigureAwait(false); } catch { /* ignore */ }
        }

        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            if (_realtime != null)
            {
                if (_tcpBridgeHandler != null) _realtime.StateUpdated -= _tcpBridgeHandler;
                if (_firstSnapHandler != null) _realtime.StateUpdated -= _firstSnapHandler;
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

        // gesamte Move-Liste ausführen
        public async Task ExecuteMovesAsync(IReadOnlyList<RobotMoveMm> moves, CancellationToken ct = default)
        {
            if (_script is null)
                throw new InvalidOperationException("UR script client is not connected");
            if (_realtime is null)
                throw new InvalidOperationException("UR realtime client is not connected");

            var sb = new StringBuilder();
            sb.Append("def kaleb_path():\n");

            double defaultA = UrUnitConv.Mmps2ToMps2(_motion.StandardAccelMmPerS2);
            double defaultV = UrUnitConv.MmpsToMps(_motion.StandardSpeedMmPerS);
            double defaultBlendR = UrUnitConv.MmBlendToM(_motion.BlendMm);

            // remember final target (in meters/rad to match realtime)
            var last = moves[^1];
            var targetM = (
                X: UrUnitConv.MmToM(last.X),
                Y: UrUnitConv.MmToM(last.Y),
                Z: UrUnitConv.MmToM(last.Z),
                Rx: last.Rx, Ry: last.Ry, Rz: last.Rz
            );

            for (int i = 0; i < moves.Count; i++)
            {
                var m = moves[i];
                bool isLast = i == moves.Count - 1;
                double a = UrUnitConv.Mmps2ToMps2(m.Accel > 0 ? m.Accel : _motion.StandardAccelMmPerS2);
                double v = UrUnitConv.MmpsToMps(m.Speed > 0 ? m.Speed : _motion.StandardSpeedMmPerS);
                double r = isLast ? 0.0 : defaultBlendR; // ensure last move is a stop

                AppendMoveL(
                    sb,
                    UrUnitConv.MmToM(m.X),
                    UrUnitConv.MmToM(m.Y),
                    UrUnitConv.MmToM(m.Z),
                    m.Rx, m.Ry, m.Rz,
                    a, v, r
                );
            }

            sb.Append("end\n");

            var ok = await _script.SendProgramAsync(sb.ToString(), ct).ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException("Failed to send URScript program");

            // Block until we’re at the final pose (within tolerance) for N consecutive samples
            await WaitForPoseReachedAsync(targetM, posTolMm: 0.5, rotTolRad: 0.01, steadySamples: 10, ct).ConfigureAwait(false);
        }

        // primitive lineare Bewegung
        public async Task MoveLinearAsync(
            double xMm, double yMm, double zMm, double rX, double rY, double rZ,
            double speedMmPerS, double accelMmPerS2, CancellationToken ct = default)
        {
            if (_script is null)
                throw new InvalidOperationException("UR script client is not connected");

            var sb = new StringBuilder();
            sb.Append("def kaleb_single_movel():\n");
            var effSpeed = speedMmPerS > 0 ? speedMmPerS : _motion.StandardSpeedMmPerS;
            var effAccel = accelMmPerS2 > 0 ? accelMmPerS2 : _motion.StandardAccelMmPerS2;
            var blendR = UrUnitConv.MmBlendToM(_motion.BlendMm);
            AppendMoveL(
                sb,
                UrUnitConv.MmToM(xMm), UrUnitConv.MmToM(yMm), UrUnitConv.MmToM(zMm),
                rX, rY, rZ,
                UrUnitConv.Mmps2ToMps2(effAccel),
                UrUnitConv.MmpsToMps(effSpeed),
                blendR
            );
            sb.Append("end\n");

            var ok = await _script.SendProgramAsync(sb.ToString(), ct).ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException("Failed to send single movel script");
        }

        // joint move
        // ---------- moveJ with IK (Cartesian target) ----------
        public async Task MoveJointAsync(URPose poseBaseMmRad, double speedMmPerS, double accelMmPerS2, CancellationToken ct = default)
        {
            if (_script is null)
                throw new InvalidOperationException("UR script client is not connected");

            // Heuristic mapping linear → joint units; tweak as needed
            var vj = Math.Clamp(speedMmPerS / 1000.0, 0.05, 2.0);  // rad/s approx
            var aj = Math.Clamp(accelMmPerS2 / 1000.0, 0.5,  5.0); // rad/s^2 approx

            var x = poseBaseMmRad.Xmm / 1000.0;
            var y = poseBaseMmRad.Ymm / 1000.0;
            var z = poseBaseMmRad.Zmm / 1000.0;

            var program = BuildMovejFromPoseURScript(
                x, y, z,
                poseBaseMmRad.Rx, poseBaseMmRad.Ry, poseBaseMmRad.Rz,
                aj, vj);

            var ok = await _script.SendProgramAsync(program, ct).ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException("Failed to send movej IK program");

            await WaitForPoseReachedAsync(
                (poseBaseMmRad.Xmm, poseBaseMmRad.Ymm, poseBaseMmRad.Zmm, poseBaseMmRad.Rx, poseBaseMmRad.Ry, poseBaseMmRad.Rz),
                posTolMm: 1.0, rotTolRad: 0.02, steadySamples: 10, ct).ConfigureAwait(false);
        }

        // ---------- moveJ with direct joint target ----------
        public async Task MoveJointAsync(URJoints jointsRad, double aRadPerS2, double vRadPerS, CancellationToken ct = default)
        {
            if (_script is null)
                throw new InvalidOperationException("UR script client is not connected");

            var program = BuildMovejFromJointsURScript(jointsRad, aRadPerS2, vRadPerS);

            var ok = await _script.SendProgramAsync(program, ct).ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException("Failed to send movej joints program");

            await WaitForJointsReachedAsync(jointsRad, tolRad: 0.01, steadySamples: 10, ct).ConfigureAwait(false);
        }
        public Task<TcpPoseMm> GetTcpPoseAsync(CancellationToken ct = default)
        {
            var tcp = _realtime?.Latest?.TcpPoseM_RxRyRz;
            if (tcp == null || tcp.Length < 6)
                return Task.FromResult(new TcpPoseMm(0,0,0, 0,0,0));

            return Task.FromResult(new TcpPoseMm(
                tcp[0]*1000.0, tcp[1]*1000.0, tcp[2]*1000.0,
                tcp[3], tcp[4], tcp[5]));
        }

        public Task<JointsRad> GetJointsRadAsync(CancellationToken ct = default)
        {
            var joints = _realtime?.Latest?.JointsRad;
            if (joints == null || joints.Length < 6)
                return Task.FromResult(new JointsRad(0,0,0, 0,0,0));

            return Task.FromResult(new JointsRad(
                joints[0], joints[1], joints[2], joints[3], joints[4], joints[5]));;
        }


        public async Task StopAsync(CancellationToken ct = default)
        {
            if (_script != null)
            {
                var decel = _motion.StopDecelMmPerS2 > 0 ? _motion.StopDecelMmPerS2 : _motion.StandardAccelMmPerS2;
                var a = UrUnitConv.Mmps2ToMps2(decel);
                _ = await _script.SendProgramAsync($"stopl({a.ToString("0.############", CultureInfo.InvariantCulture)})\n", ct)
                                 .ConfigureAwait(false);
            }
            try { if (_dashboard != null) await _dashboard.StopAsync(ct).ConfigureAwait(false); } catch { /* ignore */ }
        }

        public async Task EStopAsync(CancellationToken ct = default)
        {
            try { if (_script != null) _ = await _script.SendProgramAsync("stopj(10.0)\n", ct).ConfigureAwait(false); } catch { }
            try { if (_dashboard != null) _ = await _dashboard.StopAsync(ct).ConfigureAwait(false); } catch { }
            await DisconnectAsync(ct).ConfigureAwait(false);
        }

        private void OnRealtimeStateUpdated(object? s, UrStateSnapshot snap)
        {
            try
            {
                var connected = snap.Connected;
                var powerOn   = snap.PowerOn;
                var eStop     = snap.EmergencyStop;
                var pStop     = snap.ProtectiveStop;
                bool enabled   = powerOn && !eStop && !pStop;           // refine later when you add IsRealRobotEnabled/RobotMode
                bool fault     = eStop || pStop;
                var p = snap.TcpPoseM_RxRyRz ?? Array.Empty<double>();

                var curState = new RobotState(connected, enabled, powerOn, eStop, pStop, fault);

                if (!curState.Equals(_lastState))
                {
                    _lastState = curState;
                    var handler = RobotStateChanged;
                    handler?.Invoke(this, new RobotStateChangedEventArgs(curState));
                }

                if (p is { Length: >= 6 })
                {
                    var basePose = new TcpPoseMm(p[0]*1000, p[1]*1000, p[2]*1000, p[3], p[4], p[5]);
                    _lastPose = basePose;
                    TcpPoseChangedBase?.Invoke(this, basePose);
                }


            }
            catch { /* swallow in adapter */ }
        }

        private static void AppendMoveL(StringBuilder sb, double x, double y, double z, double rx, double ry, double rz,
            double a, double v, double blendR)
        {
            sb.Append("  movel(p[");
            sb.Append(F(x)).Append(',').Append(' ');
            sb.Append(F(y)).Append(',').Append(' ');
            sb.Append(F(z)).Append(',').Append(' ');
            sb.Append(F(rx)).Append(',').Append(' ');
            sb.Append(F(ry)).Append(',').Append(' ');
            sb.Append(F(rz)).Append(']');
            sb.Append(", a=").Append(F(a));
            sb.Append(", v=").Append(F(v));
            if (blendR > 0)
                sb.Append(", r=").Append(F(blendR));
            sb.Append(")\n");
        }

        private static string F(double d) => d.ToString("0.############", CultureInfo.InvariantCulture);

        // optionales Utility
        public async Task<bool> EnableFreedriveAsync(bool enable, CancellationToken ct = default)
        {
            if (_script == null) return false;
            var line = enable ? "freedrive_mode()\n" : "end_freedrive_mode()\n";
            return await _script.SendProgramAsync(line, ct).ConfigureAwait(false);
        }
        public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);

        private async Task WaitForPoseReachedAsync(
            (double X, double Y, double Z, double Rx, double Ry, double Rz) targetM,
            double posTolMm,
            double rotTolRad,
            int steadySamples,
            CancellationToken ct)
        {
            if (_realtime is null) return;

            double posTolM = posTolMm / 1000.0;
            int okCount = 0;

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void Handler(object? _, UrStateSnapshot snap)
            {
                var p = snap.TcpPoseM_RxRyRz;
                if (p == null || p.Length < 6) return;

                // position error (meters)
                double dx = p[0] - targetM.X;
                double dy = p[1] - targetM.Y;
                double dz = p[2] - targetM.Z;
                double dp = Math.Sqrt(dx * dx + dy * dy + dz * dz);

                // rotation error (simple component-wise max in radians)
                double dr = Math.Max(Math.Max(Math.Abs(p[3] - targetM.Rx), Math.Abs(p[4] - targetM.Ry)), Math.Abs(p[5] - targetM.Rz));

                if (dp <= posTolM && dr <= rotTolRad)
                {
                    if (++okCount >= steadySamples)
                    {
                        tcs.TrySetResult(true);
                    }
                }
                else
                {
                    okCount = 0;
                }
            }

            _realtime.StateUpdated += Handler;
            try
            {
                using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
                await tcs.Task.ConfigureAwait(false);
            }
            finally
            {
                _realtime.StateUpdated -= Handler;
            }
        }

        /// <summary>
        /// Builds a minimal URScript that computes IK for target pose and executes movej.
        /// Uses the current joint position as qnear for a stable solution.
        /// </summary>
        private static string BuildMovejFromPoseURScript(
        double x, double y, double z, double rx, double ry, double rz,
        double aRadPerS2, double vRadPerS)
    {
        string F(double d) => d.ToString("0.########", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.AppendLine("def kaleb_movej_from_pose():");
        sb.AppendLine($"  _target = p[{F(x)},{F(y)},{F(z)},{F(rx)},{F(ry)},{F(rz)}]");
        sb.AppendLine("  _qnear  = get_actual_joint_positions()");
        sb.AppendLine("  _q      = get_inverse_kin(_target, _qnear)");
        sb.AppendLine($"  movej(_q, a={F(aRadPerS2)}, v={F(vRadPerS)})");
        sb.AppendLine("end");
        sb.AppendLine("kaleb_movej_from_pose()");
        return sb.ToString();
    }

    private static string BuildMovejFromJointsURScript(URJoints q, double aRadPerS2, double vRadPerS)
    {
        string F(double d) => d.ToString("0.########", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.AppendLine("def kaleb_movej_q():");
        sb.AppendLine($"  movej([{F(q.J0)},{F(q.J1)},{F(q.J2)},{F(q.J3)},{F(q.J4)},{F(q.J5)}], a={F(aRadPerS2)}, v={F(vRadPerS)})");
        sb.AppendLine("end");
        sb.AppendLine("kaleb_movej_q()");
        return sb.ToString();
    }

    // ---------- Waiters ----------
    private async Task WaitForJointsReachedAsync(URJoints target, double tolRad, int steadySamples, CancellationToken ct)
    {
        if (_realtime is null)
            return; // fallback: skip wait if realtime client absent

        int okCount = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            // Replace with your actual RTDE call that returns a double[6] (radians)
            var q = LatestJointsRad;

            double maxErr =
                Math.Max(Math.Abs(q[0] - target.J0),
                Math.Max(Math.Abs(q[1] - target.J1),
                Math.Max(Math.Abs(q[2] - target.J2),
                Math.Max(Math.Abs(q[3] - target.J3),
                Math.Max(Math.Abs(q[4] - target.J4),
                         Math.Abs(q[5] - target.J5))))));

            okCount = (maxErr <= tolRad) ? okCount + 1 : 0;
            if (okCount >= steadySamples) break;

            await Task.Delay(20, ct).ConfigureAwait(false);
        }
    }




    }
}
