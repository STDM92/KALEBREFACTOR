using System.Net.Sockets;
using System.Text;

using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Simple URScript sender over Primary/Secondary interface (port 30001).
/// </summary>
internal sealed class UrScriptClient : IAsyncDisposable
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private static readonly Logger portLogger = LogManager.GetLogger("UrScriptPortLogger");

    private readonly UrOptions _options;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;

    public UrScriptClient(UrOptions options)
    {
        _options = options;

        portLogger.Debug("\n******************************************************************************\n" +
                         "************************** UR Script Client Startup **************************\n" +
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
        _sendLock.Dispose();
        portLogger.Debug("Disconnected");
        await Task.CompletedTask;
    }

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        portLogger.Debug($"Trying to connect script client to: {_options.RobotIp}:{_options.ScriptPort}");
        try
        {
            _client = new TcpClient();
            _client.ReceiveTimeout = _options.ReceiveTimeoutMs;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.SocketConnectTimeoutMs);
            await _client.ConnectAsync(_options.RobotIp, _options.ScriptPort, cts.Token).ConfigureAwait(false);
            _stream = _client.GetStream();
            _stream.ReadTimeout = _options.ReceiveTimeoutMs;
            portLogger.Debug("Connected");
            return true;
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            portLogger.Debug("Connection failed");
            return false;
        }
    }

    public async Task<bool> SendProgramAsync(string script, CancellationToken ct = default)
    {
        if (_stream is null)
        {
            return false;
        }

        // Ensure ASCII encoding and newline termination
        if (!script.EndsWith("\n"))
        {
            script += "\n";
        }

        portLogger.Debug("SEND:\n{0}", script.TrimEnd('\n'));

        var bytes = Encoding.ASCII.GetBytes(script);
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
