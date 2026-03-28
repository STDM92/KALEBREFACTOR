using System.Net.Sockets;
using System.Text;

using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Minimal Dashboard client for UR robots (port 29999). Uses ASCII commands with \n termination.
/// </summary>
internal sealed class UrDashboardClient : IAsyncDisposable
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private static readonly Logger portLogger = LogManager.GetLogger("UrDashboardPortLogger");

    private readonly UrOptions _options;
    private TcpClient? _client;
    private NetworkStream? _stream;

    public UrDashboardClient(UrOptions options)
    {
        _options = options;
        portLogger.Debug("\n******************************************************************************\n" +
                         "************************* UR Dashport Client Startup *************************\n" +
                         "******************************************************************************");
    }

    public bool Connected => _client?.Connected == true;

    public async ValueTask DisposeAsync()
    {
        portLogger.Debug("Trying to disconnect...");
        try
        {
            _stream?.Dispose();
        }
        catch
        {
            /* ignore */
        }

        try
        {
            _client?.Close();
        }
        catch
        {
            /* ignore */
        }

        _stream = null;
        _client = null;
        portLogger.Debug("Disconnected");
        await Task.CompletedTask;
    }

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        portLogger.Debug($"Trying to connect dashboard client to: {_options.RobotIp}:{_options.DashboardPort}");
        try
        {
            _client = new TcpClient();
            _client.ReceiveTimeout = _options.ReceiveTimeoutMs;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.SocketConnectTimeoutMs);
            await _client.ConnectAsync(_options.RobotIp, _options.DashboardPort, cts.Token).ConfigureAwait(false);
            _stream = _client.GetStream();
            _stream.ReadTimeout = _options.ReceiveTimeoutMs;
            // Read greeting line if any
            _ = await ReadLineAsync(ct).ConfigureAwait(false);
            portLogger.Debug("Connected");
            return true;
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            return false;
        }
    }

    public async Task<string?> GetRobotModeAsync(CancellationToken ct = default)
    {
        return await SendCommandAsync("robotmode", ct).ConfigureAwait(false);
    }

    public async Task<string?> GetProgramStateAsync(CancellationToken ct = default)
    {
        return await SendCommandAsync("programState", ct).ConfigureAwait(false);
    }

    public async Task<bool> PowerOnAsync(CancellationToken ct = default)
    {
        return IsOk(await SendCommandAsync("power on", ct).ConfigureAwait(false));
    }

    public async Task<bool> BrakeReleaseAsync(CancellationToken ct = default)
    {
        return IsOk(await SendCommandAsync("brake release", ct).ConfigureAwait(false));
    }

    public async Task<bool> StopAsync(CancellationToken ct = default)
    {
        return IsOk(await SendCommandAsync("stop", ct).ConfigureAwait(false));
    }

    public async Task<bool> UnlockProtectiveStopAsync(CancellationToken ct = default)
    {
        return IsOk(await SendCommandAsync("unlock protective stop", ct).ConfigureAwait(false));
    }

    private static bool IsOk(string? resp)
    {
        return resp != null && resp.IndexOf("ok", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private async Task<string?> SendCommandAsync(string cmd, CancellationToken ct)
    {
        if (_stream is null)
        {
            return null;
        }

        portLogger.Debug("SEND: {0}", cmd);

        var line = cmd + "\n";
        var bytes = Encoding.ASCII.GetBytes(line);
        try
        {
            await _stream.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
            return await ReadLineAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        if (_stream is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        var buffer = new byte[1];
        try
        {
            while (true)
            {
                var read = await _stream.ReadAsync(buffer, 0, 1, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var ch = (char)buffer[0];
                if (ch == '\n')
                {
                    break;
                }

                if (ch != '\r')
                {
                    sb.Append(ch);
                }
            }

            var result = sb.ToString();

            if (!string.IsNullOrEmpty(result))
            {
                portLogger.Debug("RECV: {0}", result);
            }

            return result;
        }
        catch
        {
            return null;
        }
    }
}
