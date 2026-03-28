using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.Extensions.Options;
using NLog;

namespace KALEB.PLC_TCP_Communication;

public class PlcComService : IPlcComService
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // List of bit names to ignore to prevent log spamming
    private static readonly HashSet<string> LogExclusions = new()
    {
        "Heartbeat",
        "LiveTick",
        "Watchdog"
    };

    private readonly int CON_RETRY_DELAY = 1000;

    private int _busyConnecting;
    private int _busyDisConnecting;
    private int _busyStop;

    private CancellationTokenSource? _ctsLoop;
    private CancellationTokenSource? _ctsRcv;
    private NetworkStream? _networkStream;
    private Task? _rcvTelegram;

    private TcpClient? _tcpClient;
    private Task? _workerTask;

    // Snapshots for change tracking
    private PlcReceiveData? _prevReceiveData;
    private PlcSendData? _prevSendData;

    public PlcComService(IOptions<PlcComConfig> comConfig, IPlcSendData sendData, IPlcReceiveData receiveData)
    {
        SendData = (PlcSendData)sendData;
        ReceiveData = (PlcReceiveData)receiveData;
        ComConfig = comConfig.Value;
        logger.Info("PLC communication service initialized");
        if (ComConfig.AutoStart)
        {
            _ = StartAsync();
        }
    }

    public PlcComConfig ComConfig { get; }
    public PlcReceiveData ReceiveData { get; }
    public PlcSendData SendData { get; }
    public PlcState State { get; } = new();

    #region Logging Logic

    private void LogBitChanges<T>(T current, ref T? previous, string direction) where T : class, new()
    {
        try
        {
            if (previous == null)
            {
                previous = CloneState(current);
                return;
            }

            var props = typeof(T).GetProperties()
                .Where(p => p.PropertyType == typeof(bool) && !LogExclusions.Contains(p.Name));

            foreach (var prop in props)
            {
                var oldVal = (bool)prop.GetValue(previous)!;
                var newVal = (bool)prop.GetValue(current)!;

                if (oldVal != newVal)
                {
                    logger.Debug($"[{direction}] {prop.Name} changed: {oldVal} -> {newVal}");
                }
            }

            previous = CloneState(current);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Error during PLC bit change logging.");
        }
    }

    private T CloneState<T>(T source) where T : class, new()
    {
        var clone = new T();
        foreach (var prop in typeof(T).GetProperties().Where(p => p.CanWrite))
        {
            prop.SetValue(clone, prop.GetValue(source));
        }
        return clone;
    }

    #endregion

    public async Task StartAsync()
    {
        try
        {
            if (_workerTask == null || _workerTask.IsCompleted || _workerTask.IsFaulted || (_workerTask.IsCanceled &&
                    Interlocked.CompareExchange(ref _busyStop, 0, 0) == 0))
            {
                State.Connect = true;
                logger.Info("Starting PLC communication");

                State.ErrorLiveTick = false;
                State.ErrorCommunication = false;
                State.IsConnected = false;

                await DisposeWorkerLoopAsync();

                _ctsLoop = new CancellationTokenSource();
                _workerTask = Task.Run(() => WorkerLoop(_ctsLoop.Token), _ctsLoop.Token);
            }
            else
            {
                uilogger.Warn("PLC communication and worker loope is already running!");
            }
        }
        catch (Exception e)
        {
            uilogger.Error(e, "Starting PLC communication was not possible!");
        }
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _busyStop, 1) == 1)
        {
            logger.Warn("Stop PLC communication is already executed!");
            return;
        }

        try
        {
            State.Connect = true;
            uilogger.Info("Stopping PLC communication");
            await DisposeWorkerLoopAsync();
            uilogger.Debug("worker task was awaited.");
            State.ErrorLiveTick = false;
            State.ErrorCommunication = false;
            State.IsConnected = false;
            await DisconnectAsync();
        }
        catch (Exception e)
        {
            uilogger.Error(e, "Stopping PLC communication failed!");
        }
        finally
        {
            Interlocked.Exchange(ref _busyStop, 0);
        }
    }

    private async Task DisposeWorkerLoopAsync()
    {
        if (_ctsLoop != null)
        {
            uilogger.Debug("Cancelling worker loop");
            await _ctsLoop.CancelAsync().ConfigureAwait(false);
        }

        if (_workerTask != null)
        {
            uilogger.Debug("Waiting for worker loop to finish");
            try
            {
                // Give it a timeout so your UI doesn't freeze forever if a socket is hung
                var completedTask = await Task.WhenAny(_workerTask, Task.Delay(2000)).ConfigureAwait(false);
                if (completedTask != _workerTask)
                {
                    logger.Warn("Worker loop did not exit gracefully in time. Forcing cleanup.");
                }
            }
            catch (Exception ex) { logger.Error(ex, "Error during worker task wait"); }

            _workerTask = null;
        }

        _ctsLoop?.Dispose();
        _ctsLoop = null;
    }
    private async Task WorkerLoop(CancellationToken ct)
    {
        uilogger.Debug("Workerloop plc started");
        var lastLifeTick = 0;
        var lastLifeTickIn = DateTime.Now;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (_tcpClient is not { Connected: true } || _networkStream == null)
                {
                    if (!await ConnectAsync(ct)) return;
                }
                else if (_rcvTelegram == null || _rcvTelegram.IsCompleted || _rcvTelegram.IsFaulted || _rcvTelegram.IsCanceled)
                {
                    if (_ctsRcv != null) await _ctsRcv.CancelAsync();
                    if (_rcvTelegram != null)
                    {
                        await _rcvTelegram;
                        _rcvTelegram.Dispose();
                        _rcvTelegram = null;
                    }
                    _ctsRcv?.Dispose();
                    _ctsRcv = new CancellationTokenSource();
                    _rcvTelegram = Task.Run(() => ReceiveFromPlcAsync(_ctsRcv.Token), _ctsRcv.Token);
                }

                var sendTask = SendToPlcAsync();
                var delayTask = Task.Delay(ComConfig.ComIntervalMs, ct);
                await Task.WhenAll(sendTask, delayTask);

                if (ReceiveData.LiveTickCnt != lastLifeTick)
                {
                    lastLifeTick = ReceiveData.LiveTickCnt;
                    lastLifeTickIn = DateTime.Now;
                    State.ErrorLiveTick = false;
                }
                else if ((DateTime.Now - lastLifeTickIn).TotalMilliseconds > ComConfig.LiveTickWatchdogTimeMs)
                {
                    State.ErrorLiveTick = true;
                }
            }
        }
        catch (TaskCanceledException) { }
        catch (Exception e)
        {
            State.ErrorCommunication = true;
            uilogger.Error(e, "Exception in PLC communication");
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task<bool> ConnectAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _busyConnecting, 1) == 1) return false;
        try
        {
            State.Connect = true;
            if (State.IsConnected) State.IsConnected = false;
            if (!await DisconnectAsync(true)) return false;

            _tcpClient = new TcpClient();
            var i = 0;
            while (ComConfig.ConnectionRetries <= 0 || i < ComConfig.ConnectionRetries)
            {
                i++;
                if (ct.IsCancellationRequested) return false;
                try { await _tcpClient.ConnectAsync(ComConfig.IpV4, ComConfig.Port, ct); }
                catch (SocketException) { logger.Warn($"Retry connect {ComConfig.IpV4}"); }

                if (_tcpClient.Connected) break;
                await Task.Delay(CON_RETRY_DELAY, ct);
            }

            if (!_tcpClient.Connected)
            {
                State.ErrorCommunication = true;
                _tcpClient.Dispose();
                _tcpClient = null;
                return false;
            }

            _networkStream = _tcpClient.GetStream();
            _ctsRcv = new CancellationTokenSource();
            _rcvTelegram = Task.Run(() => ReceiveFromPlcAsync(_ctsRcv.Token), _ctsRcv.Token);
            State.IsConnected = true;
            return true;
        }
        finally { Interlocked.Exchange(ref _busyConnecting, 0); }
    }

    private async Task<bool> DisconnectAsync(bool dontResetConnect = false)
    {
        if (Interlocked.Exchange(ref _busyDisConnecting, 1) == 1) return false;
        try
        {
            if (_ctsRcv != null) await _ctsRcv.CancelAsync();
            if (_rcvTelegram != null)
            {
                try
                {
                    // If it's not done, wait for it to finish the cancellation process
                    if (!_rcvTelegram.IsCompleted)
                    {
                        await _rcvTelegram.ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException || ex is TaskCanceledException)
                {
                    // This is normal! The task was told to stop, so it stopped.
                    logger.Debug("Receive task cancelled successfully.");
                }
                catch (Exception ex)
                {
                    // This is an actual error (e.g., Socket lost)
                    logger.Warn($"Receive task ended with error: {ex.Message}");
                }
                finally
                {
                    _rcvTelegram = null;
                }
            }
            if (_networkStream != null) { await _networkStream.DisposeAsync(); _networkStream = null; }
            if (_tcpClient != null) { _tcpClient.Close(); _tcpClient.Dispose(); _tcpClient = null; }
            if (!dontResetConnect) State.Connect = false;
            return true;
        }
        finally
        {
            ReceiveData.ResetImportantValues();
            Interlocked.Exchange(ref _busyDisConnecting, 0);
        }
    }

    private async Task SendToPlcAsync()
    {
        try
        {
            if (_networkStream == null) return;

            // Log changes before we modify the LiveTick
            LogBitChanges(SendData, ref _prevSendData, "OUT");

            SendData.LiveTickCnt = SendData.LiveTickCnt < byte.MaxValue ? (byte)(SendData.LiveTickCnt + 1) : (byte)0;

            var sendDataBytes = SendData.GetSendData(ComConfig.BigEndian);
            var sendBytes = new byte[sendDataBytes.Length + 2];
            sendBytes[0] = ComConfig.StartByte;
            sendBytes[^1] = ComConfig.EndByte;
            Array.Copy(sendDataBytes, 0, sendBytes, 1, sendDataBytes.Length);

            await _networkStream.WriteAsync(sendBytes, 0, sendBytes.Length);
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            logger.Error(ex, "Error sending data to PLC.");
        }
    }

    private async Task ReceiveFromPlcAsync(CancellationToken ct)
    {
        try
        {
            List<byte> buffer = [];
            var temp = new byte[(ReceiveData.ReadBytes + 2) * 2];

            while (!ct.IsCancellationRequested)
            {
                if (_networkStream == null) break;
                var bytesRead = await _networkStream.ReadAsync(temp, 0, temp.Length, ct);
                if (bytesRead == 0) throw new IOException("Connection closed");

                buffer.AddRange(temp.Take(bytesRead));
                HandleBufferAndReadTelegram(buffer);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            State.ErrorCommunication = true;
            uilogger.Error(e, "Error receiving from PLC");
        }
    }

    private void HandleBufferAndReadTelegram(List<byte> buffer)
    {
        var lastStxIndex = buffer.Count;
        int telegramStartIndex;
        do
        {
            lastStxIndex = buffer.Take(lastStxIndex).ToList().LastIndexOf(ComConfig.EndByte);
            telegramStartIndex = lastStxIndex - ReceiveData.ReadBytes - 1;
            if (telegramStartIndex >= 0 && buffer[telegramStartIndex] == ComConfig.StartByte)
            {
                var telegramData = buffer.Skip(telegramStartIndex + 1).Take(ReceiveData.ReadBytes).ToArray();

                ReceiveData.SetReceiveData(telegramData, ComConfig.BigEndian);

                // Log incoming bit changes
                LogBitChanges(ReceiveData, ref _prevReceiveData, "IN ");

                buffer.RemoveRange(0, lastStxIndex + 1);
                break;
            }
        } while (telegramStartIndex >= 0);

        if (buffer.Count > ReceiveData.ReadBytes + 1)
        {
            buffer.RemoveRange(0, buffer.Count - ReceiveData.ReadBytes - 1);
        }
    }
}
