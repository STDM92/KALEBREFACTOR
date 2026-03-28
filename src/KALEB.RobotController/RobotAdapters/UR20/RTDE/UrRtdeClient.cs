using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal sealed class UrRtdeClient : IUrStateClient
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // RTDE package types (subset)
    private const byte RTDE_REQUEST_PROTOCOL_VERSION = 0x56; // 'V'
    private const byte RTDE_CONTROL_PACKAGE_SETUP_OUTPUTS = 0x4F; // 'O'
    private const byte RTDE_CONTROL_PACKAGE_START = 0x53; // 'S'
    private const byte RTDE_DATA_PACKAGE = 0x55; // 'U'
    private const byte RTDE_TEXT_MESSAGE = 0x4D; // 'M'

    private readonly UrOptions _options;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _readerCts;
    private Task? _readerTask;

    // Hard staleness watchdog
    private Task? _watchdogTask;
    private CancellationTokenSource? _watchdogCts;
    private long _lastFrameTicks; // Stopwatch ticks of last valid data frame

    private byte _recipeId;

    private uint _lastRobotStatus;
    private uint _lastSafetyStatus;

    // Atomic snapshot & sequencing
    private UrStateSnapshot _latest = new UrStateSnapshot { Connected = false };
    private long _seq;

    // Reusable small buffers to avoid per-frame allocations
    private readonly byte[] _hdr = new byte[3];

    // reusable payload buffer (grows as needed)
    private byte[] _payloadBuffer = Array.Empty<byte>();

    // Transition tracking
    private bool _previousConnected;
    private UrRobotMode _previousRobotMode = UrRobotMode.DISCONNECTED;
    private int _previousSafetyMode;
    private uint _previousRobotBits;
    private uint _previousSafetyBits;

    // Recipe/plan
    private readonly UrRtdeRecipeSelection _selection;
    private RtdeDecodePlan _plan;

    public UrRtdeClient(UrOptions options)
    {
        _options = options;
        _selection = new UrRtdeRecipeSelection();
        _plan = UrRtdeDecodePlanFactory.Build(_selection);
    }

    public bool Connected => _client?.Connected == true;
    public UrStateSnapshot Latest => System.Threading.Volatile.Read(ref _latest);

    public event EventHandler<UrStateSnapshot>? StateUpdated;
    public event EventHandler<ConnectionChangedEventArgs>? ConnectionChanged;
    public event EventHandler<RobotModeChangedEventArgs>? RobotModeChanged;
    public event EventHandler<SafetyModeChangedEventArgs>? SafetyModeChanged;
    public event EventHandler<StatusBitsChangedEventArgs>? StatusBitsChanged;

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        try
        {
            _client = new TcpClient();
            _client.ReceiveTimeout = _options.ReceiveTimeoutMs;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.SocketConnectTimeoutMs);

            await _client.ConnectAsync(_options.RobotIp, _options.RtdePort, cts.Token).ConfigureAwait(false);

            _stream = _client.GetStream();
            _stream.ReadTimeout = _options.ReceiveTimeoutMs;

            await RequestProtocolV2(ct).ConfigureAwait(false);
            await SetupOutputsV2(ct).ConfigureAwait(false);
            await Start(ct).ConfigureAwait(false);

            // Start staleness watchdog
            _lastFrameTicks = 0;
            _watchdogCts = new CancellationTokenSource();
            _watchdogTask = RunWatchdog(_watchdogCts.Token);

            _readerCts = new CancellationTokenSource();
            _readerTask = ReaderLoop(_readerCts.Token);
            return true;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "RTDE connect/handshake failed");
            await DisposeAsync().ConfigureAwait(false);
            return false;
        }
    }

    public async Task DisconnectAsync()
    {
        try
        {
            _readerCts?.Cancel();
            if (_readerTask != null)
            {
                try { await _readerTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
        finally
        {
            _readerTask = null;
            _readerCts?.Dispose(); _readerCts = null;

            _watchdogCts?.Cancel();
            try { if (_watchdogTask != null) await _watchdogTask.ConfigureAwait(false); } catch { /* ignore */ }
            _watchdogTask = null; _watchdogCts?.Dispose(); _watchdogCts = null;

            if (_stream != null) { try { await _stream.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ } _stream = null; }
            if (_client != null) { try { _client.Close(); _client.Dispose(); } catch { /* ignore */ } _client = null; }

            PublishDisconnectedSnapshot();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }

    private async Task ReaderLoop(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _client?.Connected == true && _stream != null)
            {
                var (type, rx) = await ReadOneFrame(ct).ConfigureAwait(false);
                if (type == 0) continue;

                switch (type)
                {
                    case RTDE_DATA_PACKAGE:
                    {
                        var payloadLen = rx.Length;
                        if (payloadLen < 1)
                            break;
                        var rid = rx[0];
                        if (rid != _recipeId)
                        {
                            logger.Warn("RTDE data frame with unexpected recipe id {0} (expected {1})", rid, _recipeId);
                            break;
                        }
                        int ofs = 1;
                        if (payloadLen - ofs < _plan.PayloadBytes)
                        {
                            logger.Warn("RTDE payload too short: have {0} expected >= {1}", payloadLen - ofs, _plan.PayloadBytes);
                            break;
                        }

                        var now = DateTimeOffset.UtcNow;
                        var seq = Interlocked.Increment(ref _seq);

                        var snap = new UrStateSnapshot
                        {
                            Connected = true,
                            TimestampUtc = now,
                            Sequence = seq
                        };

                        _plan.DecodePayload(rx, ref ofs, snap);

                        // Atomic publish
                        Interlocked.Exchange(ref _latest, snap);

                        // mark fresh
                        Volatile.Write(ref _lastFrameTicks, Stopwatch.GetTimestamp());

                        // Transitions
                        if (!_previousConnected)
                        {
                            _previousConnected = true;
                            SafeRaise(() => ConnectionChanged?.Invoke(this, new ConnectionChangedEventArgs(true, now, seq)));
                        }

                        if (snap.RobotMode != _previousRobotMode)
                        {
                            var old = _previousRobotMode; _previousRobotMode = snap.RobotMode;
                            SafeRaise(() => RobotModeChanged?.Invoke(this, new RobotModeChangedEventArgs(old, snap.RobotMode, now, seq)));
                        }

                        if (snap.SafetyModeRaw != _previousSafetyMode)
                        {
                            var old = _previousSafetyMode; _previousSafetyMode = snap.SafetyModeRaw;
                            SafeRaise(() => SafetyModeChanged?.Invoke(this, new SafetyModeChangedEventArgs(old, snap.SafetyModeRaw, now, seq)));
                        }

                        if (snap.RobotStatusBits != _previousRobotBits || snap.SafetyStatusBits != _previousSafetyBits)
                        {
                            var oldRobot = _previousRobotBits; var oldSafety = _previousSafetyBits;
                            _previousRobotBits = snap.RobotStatusBits; _previousSafetyBits = snap.SafetyStatusBits;
                            SafeRaise(() => StatusBitsChanged?.Invoke(this, new StatusBitsChangedEventArgs(oldRobot, snap.RobotStatusBits, oldSafety, snap.SafetyStatusBits, now, seq)));
                        }

                        SafeRaise(() => StateUpdated?.Invoke(this, snap));
                        break;
                    }
                    case RTDE_TEXT_MESSAGE:
                        TryLogTextMessageV2(rx, rx.Length);
                        break;
                    default:
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.Error(ex, "RTDE reader failed");
            try { await DisposeAsync(); } catch { /* ignore */ }
        }
    }

    private async Task RunWatchdog(CancellationToken ct)
    {
        const double timeoutMs = 3000.0;
        var freq = (double)Stopwatch.Frequency;
        bool staleRaised = false;
        DateTimeOffset lastFrameAt = default;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(250, ct).ConfigureAwait(false);
            var last = Volatile.Read(ref _lastFrameTicks);
            if (last == 0)
            {
                if (!staleRaised)
                {
                    staleRaised = true;
                    lastFrameAt = DateTimeOffset.UtcNow;
                    logger.Warn("RTDE waiting for first frame...");
                }
                continue;
            }

            var ageMs = (Stopwatch.GetTimestamp() - last) * 1000.0 / freq;
            if (ageMs > timeoutMs)
            {
                logger.Warn("RTDE stale: no frames for {0:F0} ms", ageMs);
                PublishDisconnectedSnapshot();
                Volatile.Write(ref _lastFrameTicks, 0);
            }
        }
    }

    private void PublishDisconnectedSnapshot()
    {
        var now = DateTimeOffset.UtcNow;
        var seq = Interlocked.Increment(ref _seq);
        var snap = new UrStateSnapshot
        {
            Connected = false,
            TimestampUtc = now,
            Sequence = seq
        };

        Interlocked.Exchange(ref _latest, snap);

        if (_previousConnected)
        {
            _previousConnected = false;
            SafeRaise(() => ConnectionChanged?.Invoke(this, new ConnectionChangedEventArgs(false, now, seq)));
        }
        SafeRaise(() => StateUpdated?.Invoke(this, snap));
    }

    private async Task RequestProtocolV2(CancellationToken ct)
    {
        if (_stream is null) throw new InvalidOperationException("No stream");

        var payload = new byte[2] { 0x00, 0x02 };
        await SendFrameAsync(_stream, RTDE_REQUEST_PROTOCOL_VERSION, payload, ct).ConfigureAwait(false);

        var (type, resp) = await ReadOneFrame(ct).ConfigureAwait(false);
        logger.Info("RTDE V: type=0x{0:X2} len={1}", type, resp.Length);

        if (type != RTDE_REQUEST_PROTOCOL_VERSION || resp.Length < 1)
            throw new IOException("RTDE protocol negotiation failed (bad response).");

        var accepted = resp[0] != 0;
        if (!accepted)
            throw new IOException("RTDE protocol v2 was rejected by controller (accepted=0).");
    }

    private async Task SetupOutputsV2(CancellationToken ct)
    {
        if (_stream is null) throw new InvalidOperationException("No stream");

        var vars = _plan.RecipeString;
        var nameBytes = Encoding.ASCII.GetBytes(vars);

        var freqHz = _options.RtdeFrequencyHz <= 0 ? 125.0 : _options.RtdeFrequencyHz;
        var freqBytes = GetDoubleBytesBE(freqHz);

        var payload = new byte[8 + nameBytes.Length];
        Buffer.BlockCopy(freqBytes, 0, payload, 0, 8);
        Buffer.BlockCopy(nameBytes, 0, payload, 8, nameBytes.Length);

        await SendFrameAsync(_stream, RTDE_CONTROL_PACKAGE_SETUP_OUTPUTS, payload, ct).ConfigureAwait(false);

        var (type, resp) = await ReadOneFrame(ct).ConfigureAwait(false);
        logger.Info("RTDE O: type=0x{0:X2} len={1}", type, resp.Length);

        if (type != RTDE_CONTROL_PACKAGE_SETUP_OUTPUTS || resp.Length < 1)
            throw new IOException("RTDE setup outputs failed (bad response).");

        _recipeId = resp[0];
        var types = resp.Length > 1 ? Encoding.ASCII.GetString(resp, 1, resp.Length - 1) : string.Empty;

        if (_recipeId == 0 || types.Contains("NOT_FOUND", StringComparison.OrdinalIgnoreCase))
            throw new IOException($"RTDE setup outputs invalid recipe. recipeId={_recipeId}, types='{types}'");

        if (!_plan.MatchesTypes(types))
        {
            throw new IOException($"RTDE types mismatch. Expected='{_plan.ExpectedTypesCsv}' Got='{types}'");
        }

        logger.Info("RTDE configured. Recipe={0} Hz={1:F1} Types={2}", _recipeId, freqHz, types);
    }

    private async Task Start(CancellationToken ct)
    {
        if (_stream is null) throw new InvalidOperationException("No stream");

        await SendFrameAsync(_stream, RTDE_CONTROL_PACKAGE_START, Array.Empty<byte>(), ct).ConfigureAwait(false);

        var (type, resp) = await ReadOneFrame(ct).ConfigureAwait(false);
        logger.Info("RTDE S: type=0x{0:X2} len={1}", type, resp.Length);

        if (type != RTDE_CONTROL_PACKAGE_START || resp.Length < 1)
            throw new IOException("RTDE start failed (bad response).");

        if (resp[0] == 0)
            throw new IOException("RTDE start was rejected by controller (accepted=0).");
    }

    private async Task SendFrameAsync(NetworkStream stream, byte type, byte[] payload, CancellationToken ct)
    {
        ushort len = (ushort)(3 + payload.Length);
        var hdr = new byte[3];
        hdr[0] = (byte)(len >> 8); hdr[1] = (byte)(len & 0xFF); hdr[2] = type;
        await stream.WriteAsync(hdr, 0, hdr.Length, ct).ConfigureAwait(false);
        if (payload.Length > 0)
            await stream.WriteAsync(payload, 0, payload.Length, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task ReadExactAsync(NetworkStream stream, byte[] buffer, int offset, int count, CancellationToken ct)
    {
        var ofs = 0;
        while (ofs < count)
        {
            var n = await stream.ReadAsync(buffer, offset + ofs, count - ofs, ct).ConfigureAwait(false);
            if (n <= 0) throw new IOException("Socket closed");
            ofs += n;
        }
    }

    private static byte[] GetDoubleBytesBE(double value)
    {
        var raw = BitConverter.DoubleToInt64Bits(value);
        return new[]
        {
            (byte)(raw >> 56),(byte)(raw >> 48),(byte)(raw >> 40),(byte)(raw >> 32),
            (byte)(raw >> 24),(byte)(raw >> 16),(byte)(raw >> 8),(byte)(raw)
        };
    }

    private void SafeRaise(Action raise)
    {
        try { raise(); } catch (Exception ex) { uilogger.Error(ex, "RTDE event handler threw"); }
    }

    private async Task<(byte type, byte[] payload)> ReadOneFrame(CancellationToken ct)
    {
        if (_stream is null) return (0, Array.Empty<byte>());

        await ReadExactAsync(_stream, _hdr, 0, 3, ct).ConfigureAwait(false);
        var len = (ushort)((_hdr[0] << 8) | _hdr[1]);
        var type = _hdr[2];

        int payloadLen = len - 3;
        if (payloadLen < 0 || payloadLen > 0xFFFF) throw new IOException($"Bad RTDE frame length: {len}");

        if (payloadLen == 0)
            return (type, Array.Empty<byte>());
        if (_payloadBuffer.Length < payloadLen)
            _payloadBuffer = new byte[payloadLen];

        await ReadExactAsync(_stream, _payloadBuffer, 0, payloadLen, ct).ConfigureAwait(false);
        return (type, _payloadBuffer);
    }

    private void TryLogTextMessageV2(byte[] payload, int payloadLen)
    {
        try
        {
            int ofs = 0;
            var msgLen = payload[ofs++];
            var msg = Encoding.ASCII.GetString(payload, ofs, msgLen); ofs += msgLen;
            var srcLen = payload[ofs++];
            var src = Encoding.ASCII.GetString(payload, ofs, srcLen); ofs += srcLen;
            var lvl = payload[ofs++];
            logger.Info("RTDE TEXT MESSAGE[{0}] from {1}: {2}", lvl, src, msg);
        }
        catch
        {
            // ignore
        }
    }

}
