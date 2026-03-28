using System.Net.Sockets;

using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Realtime client (port 30003) that reads RobotState stream and publishes snapshots.
/// </summary>
internal sealed class UrRealtimeClient : IUrStateClient
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly object _gate = new();
    private readonly UrOptions _options;
    private TcpClient? _client;
    private CancellationTokenSource? _readerCts;
    private Task? _readerTask;
    private NetworkStream? _stream;

    public UrRealtimeClient(UrOptions options)
    {
        _options = options;
    }

    public bool Connected => _client?.Connected == true;

    public UrStateSnapshot Latest { get; private set; } = new();

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }

    public event EventHandler<UrStateSnapshot>? StateUpdated;

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        try
        {
            _client = new TcpClient();
            _client.ReceiveTimeout = _options.ReceiveTimeoutMs;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.SocketConnectTimeoutMs);
            await _client.ConnectAsync(_options.RobotIp, _options.RealtimePort, cts.Token).ConfigureAwait(false);
            _stream = _client.GetStream();
            _stream.ReadTimeout = _options.ReceiveTimeoutMs;

            _readerCts = new CancellationTokenSource();
            _readerTask = Task.Run(() => ReaderLoop(_readerCts.Token));
            return true;
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            return false;
        }
    }

    private async Task ReaderLoop(CancellationToken ct)
    {
        var buffer = new byte[8192];
        var count = 0;
        var lastPush = DateTime.UtcNow.AddSeconds(-1);

        void EnsureCapacity(int needed)
        {
            if (buffer.Length - count < needed)
            {
                Array.Resize(ref buffer, Math.Max(buffer.Length * 2, count + needed));
            }
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (_stream is null)
                {
                    break;
                }

                EnsureCapacity(2048);
                var read = await _stream.ReadAsync(buffer, count, Math.Min(2048, buffer.Length - count), ct)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new IOException("Realtime socket closed");
                }

                count += read;

                var consumedTotal = 0;
                while (count - consumedTotal >= 5)
                {
                    var snap = new UrStateSnapshot
                    {
                        Connected = true,
                        PowerOn = Latest.PowerOn,
                        EmergencyStop = Latest.EmergencyStop,
                        ProtectiveStop = Latest.ProtectiveStop,
                        ProgramRunning = Latest.ProgramRunning,
                        TcpPoseM_RxRyRz = (double[])Latest.TcpPoseM_RxRyRz.Clone(),
                        JointsRad = (double[])Latest.JointsRad.Clone()
                    };

                    var consumed =
                        UrRealtimeParser.TryParseRobotState(buffer, consumedTotal, count - consumedTotal, snap);
                    if (consumed == 0)
                    {
                        break; // need more data
                    }

                    consumedTotal += consumed;

                    var now = DateTime.UtcNow;
                    if ((now - lastPush).TotalMilliseconds >= 50) // ~20 Hz
                    {
                        lastPush = now;
                        Latest = snap;
                        try
                        {
                            StateUpdated?.Invoke(this, snap);
                        }
                        catch
                        {
                            uilogger.Error("Error in StateUpdated handler");
                        }
                    }
                }

                if (consumedTotal > 0)
                {
                    // Shift remaining bytes to front
                    Buffer.BlockCopy(buffer, consumedTotal, buffer, 0, count - consumedTotal);
                    count -= consumedTotal;
                }
            }
        }
        catch
        {
            var down = new UrStateSnapshot { Connected = false };
            Latest = down;
            try
            {
                StateUpdated?.Invoke(this, down);
            }
            catch
            {
            }
        }
    }

    public async Task DisconnectAsync()
    {
        try
        {
            _readerCts?.Cancel();
        }
        catch
        {
        }

        try
        {
            if (_readerTask != null)
            {
                await _readerTask.ConfigureAwait(false);
            }
        }
        catch
        {
        }

        _readerTask = null;
        _readerCts?.Dispose();
        _readerCts = null;

        try
        {
            _stream?.Dispose();
        }
        catch
        {
        }

        try
        {
            _client?.Close();
        }
        catch
        {
        }

        _stream = null;
        _client = null;
    }
}
