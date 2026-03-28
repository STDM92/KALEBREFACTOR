using System.Net;
using System.Net.Sockets;
using System.Text;

using NLog;

using Microsoft.Extensions.Options;

namespace KALEB.Camera_TCP_Communication;
public class RelisteComService : ICameraComService
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly int CON_RETRY_DELAY_MS = 100;
    private readonly int SEND_CHECK_DELAY_MS = 10;
    private readonly int READ_TIMEOUT_MS = 30000;
    private readonly int MAX_BYTES_PER_CYCLE_READ_DATALINK_STREAM = 65536;

    /// <inheritdoc/>
    public CameraComConfig ComConfig { get; }

    /// <inheritdoc/>
    public RelisteCameraState State { get; }

    private TcpClient? _tcpClientTerminal;
    private NetworkStream? _networkStreamTerminal;
    private TcpClient? _tcpClientDatalink;
    private NetworkStream? _networkStreamDatalink;

    private int _busyConnecting;
    private int _busyDisConnecting;
    private int _busyMessage;
    private int _busyDataLink;
    private int _lastMessage;
    private int _listInUse;
    private List<int> _canceledMessages = [];

    private CancellationTokenSource? _ctsStatusLoop;

    private Task? _statusLoopTask;

    public RelisteComService(IOptions<CameraComConfig> comConfig, RelisteCameraState state)
    {
        State = state;
        ComConfig = comConfig.Value;
        if (ComConfig.AutoStart)
            _ = StartAsync();
    }

    /// <inheritdoc/>
    public async Task StartAsync()
    {
        try
        {
            State.Connect = true;

            await DisposeStatusLoopAndCancelSendReceive(); // disable

            uilogger.Debug("Start camerea status loop.");
            _ctsStatusLoop = new CancellationTokenSource();
            if (!await ConnectAsync(_ctsStatusLoop.Token))
            {
                await DisposeStatusLoopAndCancelSendReceive();
                return;
            }
            _statusLoopTask = Task.Run(() => StatusLoop(_ctsStatusLoop.Token), _ctsStatusLoop.Token);
        }
        catch (Exception e)
        {
            State.ErrorCommunication = true;
            uilogger.Error(e, "Faild to start Camera connection!");
        }
    }

    /// <inheritdoc/>
    public async Task StopAsync()
    {
        try
        {
            uilogger.Debug("Stop camera communication.");

            await DisposeStatusLoopAndCancelSendReceive();

            await DisconnectAsync(); // must be called even if StatusLoop finally does ist in case of som other comm error.
        }
        catch (Exception e)
        {
            State.ErrorCommunication = true;
            uilogger.Error(e, "Faild to stop Camera connection!");
        }
    }

    private async Task DisposeStatusLoopAndCancelSendReceive()
    {
        uilogger.Debug("Camera com dispose status loop.");

        if (_ctsStatusLoop != null)
        {
            await _ctsStatusLoop.CancelAsync();
        };

        if (_statusLoopTask != null)
        {
            await _statusLoopTask;

            _statusLoopTask.Dispose();
            _statusLoopTask = null;
        }

        _ctsStatusLoop?.Dispose();
        _ctsStatusLoop = null;
        uilogger.Debug("Camera com status loop disposed.");

        Interlocked.Exchange(ref _lastMessage, 0);
        Interlocked.Exchange(ref _busyMessage, 1);
    }

    private async Task StatusLoop(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (_tcpClientDatalink is not { Connected: true } || _networkStreamDatalink == null ||
                    _tcpClientTerminal is not { Connected: true } || _networkStreamTerminal == null)
                {
                    uilogger.Warn("Camera communication lost! Reconnecting camera.");
                    State.ErrorCommunication = true;

                    bool connectingSuccess = await ConnectAsync(ct);

                    uilogger.Debug($"Reconnected: {connectingSuccess}.");
                    if (!connectingSuccess)
                        throw new Exception("Camera communication connecting failed.");

                }

                string message = "GSS" + ComConfig.SlotNumber;
                string rawState = await SendMessageAndWaitForAnswerAsync(message, CancellationToken.None);
                try
                {
                    if (rawState.StartsWith("0"))
                    {
                        rawState = rawState.Remove(0, 1);
                        var splitRawState = rawState.Split(';');

                        if (splitRawState.Length == 4)
                        {
                            if (int.TryParse(splitRawState[0], out int prgNumber))
                                State.ActiveProgramNumber = prgNumber;
                            else
                                uilogger.Error($"Couldn't Pharse active program number: {splitRawState[0]}.");

                            State.ActiveProgramName = splitRawState[1];

                            if (bool.TryParse(splitRawState[2], out bool inspRun))
                                State.InspectionRunning = inspRun;
                            else
                                uilogger.Error($"Couldn't Pharse inspection running state: {splitRawState[2]}.");

                            if (bool.TryParse(splitRawState[3], out bool camActive))
                                State.CameraOn = camActive;
                            else
                                uilogger.Error($"Couldn't Pharse camera active state: {splitRawState[3]}.");
                        }
                        else
                            uilogger.Error($"State response has to less fields. {message}");
                    }
                    else
                    {
                        uilogger.Error($"Camera communication faulty. Messsage: {message}, Response: {rawState}");
                    }
                }
                catch (Exception e)
                {
                    uilogger.Error(e, "Received Camera State couldn't be resolved.");
                }

                await Task.Delay(ComConfig.StatusPollingTime, ct);
            }
        }
        catch (TaskCanceledException)
        {
            logger.Info("Camera status loop cancelled.");
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            uilogger.Error(ex, "Camera status loop failed!");
        }
        finally
        {
            uilogger.Debug("Camera status loop finished. => disconnecting.");
            await DisconnectAsync();
        }
    }

    private async Task<bool> ConnectAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _busyConnecting, 1) == 1)
        {
            logger.Warn("Connect Camera communication is already executed!");
            return false;
        }

        if (Interlocked.CompareExchange(ref _busyDisConnecting, 1, 1) == 1)
        {
            logger.Warn("Disconnect Camera communication is already executed!");
            return false;
        }

        try
        {
            State.Connect = true;

            if (string.IsNullOrWhiteSpace(ComConfig.IpAddress) || ComConfig.IpAddress.Contains("x.", StringComparison.OrdinalIgnoreCase))
            {
                uilogger.Warn("IPAddress not configured!");
                return false;
            }

            if (!IPAddress.TryParse(ComConfig.IpAddress, out _))
            {
                uilogger.Error("IP address or hostname is invalid!");
                return false;
            }

            if (ComConfig.TerminalPort is <= 0 or > 65535)
            {
                uilogger.Warn("Terminal-Port must be between 0 and 65535!");
                return false;
            }

            if (ComConfig.DatalinkPort is <= 0 or > 65535)
            {
                uilogger.Warn("Datalink-Port must be between 0 and 65535!");
                return false;
            }

            await DisconnectAsync(true);

            _tcpClientTerminal = new TcpClient();
            _tcpClientDatalink= new TcpClient();

            Exception? terminalEx = null;
            Exception? datalinkEx = null;
            int i = 0;
            while ((ComConfig.ConnectionRetries <= 0 || i < ComConfig.ConnectionRetries) &&
                   !ct.IsCancellationRequested)
            {
                i++;

                uilogger.Debug($"try connect Camera, Ip: {ComConfig.IpAddress}, Terminal-Port: {ComConfig.TerminalPort}, Datalink-Port: {ComConfig.DatalinkPort}");
                terminalEx = null;
                try
                {
                    if (!_tcpClientTerminal.Connected)
                        await _tcpClientTerminal.ConnectAsync(ComConfig.IpAddress, ComConfig.TerminalPort, ct);
                }
                catch (ArgumentException e)
                {
                    State.ErrorCommunication = true;
                    uilogger.Error(e, $"Wrong configuration for Camera Terminal connection: {ComConfig.IpAddress}:{ComConfig.TerminalPort}!");
                    return false;
                }
                catch (SocketException e)
                {
                    terminalEx = e;
                    logger.Warn(e, $"Not able to connect to Camera Terminal: {ComConfig.IpAddress}:{ComConfig.TerminalPort}!");
                }

                datalinkEx = null;
                try
                {
                    if (!_tcpClientDatalink.Connected)
                        await _tcpClientDatalink.ConnectAsync(ComConfig.IpAddress, ComConfig.DatalinkPort, ct);
                }
                catch (ArgumentException e)
                {
                    State.ErrorCommunication = true;
                    uilogger.Error(e,
                        $"Wrong configuration for Camera Datalink connection: {ComConfig.IpAddress}:{ComConfig.DatalinkPort}!");
                    return false;
                }
                catch (SocketException e)
                {
                    datalinkEx = e;
                    logger.Warn(e, $"Not able to connect to Camera Datalink: {ComConfig.IpAddress}:{ComConfig.DatalinkPort}!");
                }

                if (_tcpClientTerminal.Connected && _tcpClientDatalink.Connected)
                    break;

                await Task.Delay(CON_RETRY_DELAY_MS, ct);
            }

            if (!_tcpClientTerminal.Connected)
            {
                State.ErrorCommunication = true;
                if (!_tcpClientDatalink.Connected)
                    uilogger.Error(terminalEx, $"Terminal and data link connection to {ComConfig.IpAddress}:{ComConfig.TerminalPort}/{ComConfig.DatalinkPort} was not possible!");
                else
                    uilogger.Error(terminalEx, $"Terminal connection to {ComConfig.IpAddress}:{ComConfig.TerminalPort} was not possible!");

                await DisconnectAsync();
                return false;
            }

            if (!_tcpClientDatalink.Connected)
            {
                State.ErrorCommunication = true;
                uilogger.Error(datalinkEx, $"Datalink connection to {ComConfig.IpAddress}:{ComConfig.DatalinkPort} was not possible!");

                await DisconnectAsync();
                return false;
            }

            _networkStreamTerminal = _tcpClientTerminal.GetStream();
            _networkStreamDatalink = _tcpClientDatalink.GetStream();

            State.ErrorCommunication = false;
            State.IsConnected = true;
            uilogger.Debug("Cammera connected successfully!");
            return true;
        }
        catch (OperationCanceledException)
        {
            logger.Info("Camera communication stopped during connecting.");
            return false;
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            uilogger.Error(ex, "Failed to connect to Camera");
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _busyConnecting, 0);
        }
    }

    private async Task DisconnectAsync(bool dontResetConnect = false)
    {
        if (Interlocked.Exchange(ref _busyDisConnecting, 1) == 1)
        {
            logger.Warn("Disconnect Camera communication is already executed!");
            return;
        }
        try
        {
            uilogger.Debug("Disconnect camera.");

            State.IsConnected = false;
            State.Connect = true;

            // Reset states if disconnecting
            State.InspectionRunning = false;
            State.CameraOn = false;
            State.ActiveProgramName = string.Empty;
            State.ActiveProgramNumber = 0;

            if (_networkStreamTerminal != null)
            {
                await _networkStreamTerminal.DisposeAsync();
                _networkStreamTerminal = null;
            }
            if (_tcpClientTerminal != null)
            {
                _tcpClientTerminal.Dispose();
                _tcpClientTerminal = null;
            }

            if (_networkStreamDatalink != null)
            {
                await _networkStreamDatalink.DisposeAsync();
                _networkStreamDatalink = null;
            }
            if (_tcpClientDatalink != null)
            {
                _tcpClientDatalink.Dispose();
                _tcpClientDatalink = null;
            }

            State.IsConnected = false;
            if (dontResetConnect)
            {
                uilogger.Debug("All connections closed!");
            }
            else
            {
                State.Connect = false;
                uilogger.Debug("Disconnected from camera!");
            }
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Failed to disconnect from Camera.");
            State.ErrorCommunication = true;
        }
        finally
        {
            Interlocked.Exchange(ref _busyDisConnecting, 0);
        }
    }

    /// <inheritdoc/>
    public async Task<string> SendMessageAndWaitForAnswerAsync(string message, CancellationToken ct)
    {
        if (_ctsStatusLoop == null)
        {
            uilogger.Warn("Camera communication is not connected!");
            return string.Empty;
        }

        CancellationToken token;
        CancellationTokenSource? linkedCt = null;
        if (ct.CanBeCanceled)
        {
            linkedCt = CancellationTokenSource.CreateLinkedTokenSource(ct, _ctsStatusLoop.Token);
            token = linkedCt.Token;
        }
        else
        {
            token = _ctsStatusLoop.Token;
        }

        var messageNr = Interlocked.Increment(ref _lastMessage);
        if (messageNr == int.MaxValue)
            Interlocked.Exchange(ref _lastMessage, 0);

        while (Interlocked.CompareExchange(ref _busyMessage, messageNr, messageNr) != messageNr)
        {
            if (token.IsCancellationRequested)
            {
                while (Interlocked.CompareExchange(ref _listInUse, 1, 0) == 1)
                    await Task.Delay(SEND_CHECK_DELAY_MS);

                _canceledMessages.Add(messageNr);
                Interlocked.Exchange(ref _listInUse, 0);
                return string.Empty;
            }
            await Task.Delay(SEND_CHECK_DELAY_MS, token);
        }

        try
        {
            if (_tcpClientTerminal == null)
            {
                uilogger.Warn("Camera communication: No Terminal connected. => Reconnection needed!");
                return string.Empty;
            }

            if (_networkStreamTerminal == null)
            {
                uilogger.Warn("Camera communication: No Terminal networkstream. => Reconnection needed!");
                return string.Empty;
            }

            if (_networkStreamTerminal.DataAvailable)
            {
                uilogger.Debug("Camera send message, fulsh old received.");
                await _networkStreamTerminal.FlushAsync(token);
            }

            uilogger.Debug($"Camera communication: Sending message {message}.");
            await SendMessageAsync(message, token);

            if (token.IsCancellationRequested)
                throw new OperationCanceledException("Terminal send was cancelled.");

            return await ReceiveTerminalAnswerAsync(token);
        }
        catch (OperationCanceledException)
        {
            logger.Debug("Camera communication cancled during sending and receiving message.");
            return string.Empty;
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            uilogger.Error(ex, "Camera communication: Couldn't send message and received answer.");
            return string.Empty;
        }
        finally
        {
            linkedCt?.Dispose();

            while (Interlocked.CompareExchange(ref _listInUse, 1, 0) == 1)
                await Task.Delay(SEND_CHECK_DELAY_MS);

            int inc;
            do
            {
                inc = Interlocked.Increment(ref _busyMessage);
                if (inc == int.MaxValue)
                    Interlocked.Exchange(ref _busyMessage, 1);
                _canceledMessages.Remove(inc);
            } while (_canceledMessages.Contains(inc));

            Interlocked.Exchange(ref _listInUse, 0);
        }
    }

    private async Task SendMessageAsync(string message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new NullReferenceException("Message is not set!");

        if (_networkStreamTerminal == null)
            throw new NullReferenceException("Network stream Terminal is not set!");

        message += ComConfig.EndOfLine;
        byte[] sendData = new byte[message.Length];
        for (int i = 0;  i < message.Length; i++)
            sendData[i] = (byte)message[i];

        await _networkStreamTerminal.WriteAsync(sendData, 0, sendData.Length, ct);
    }

    private async Task<string> ReceiveTerminalAnswerAsync(CancellationToken ct)
    {
        string answer = string.Empty;
        byte[] receiveData = new byte[32];
        while (!answer.Contains(ComConfig.EndOfLine))
        {
            try
            {
                if (ct.IsCancellationRequested)
                    throw new OperationCanceledException();

                if (_networkStreamTerminal == null)
                    throw new NullReferenceException("Network stream Terminal is not set!");

                var timeOutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(READ_TIMEOUT_MS));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeOutCts.Token, ct);
                var rcvBytes = await _networkStreamTerminal.ReadAsync(receiveData, 0, receiveData.Length, linkedCts.Token);

                if (rcvBytes == 0)
                    throw new IOException("Connection closed by Camera");

                for (int i = 0; i < rcvBytes; i++)
                    answer += (char)receiveData[i];
            }
            catch (OperationCanceledException)
            {
                logger.Error("Receiving terminal answer from camera cancelled.");
                return string.Empty;
            }
            catch (IOException ex)
            {
                State.ErrorCommunication = true;
                logger.Error(ex, "Error with connection while receiving terminal answer from Camera");
                return string.Empty;
            }
        }
        return answer.Replace(ComConfig.EndOfLine, string.Empty);
    }

    /// <inheritdoc/>
    public async Task<string?> WriteDataLinkIntoJsonFileAsync(CancellationToken ct)
    {
        if (_ctsStatusLoop == null)
        {
            uilogger.Warn("Camera communication is not connected!");
            return null;
        }

        if (Interlocked.CompareExchange(ref _busyDataLink, 1, 0) != 0)
            return null;

        CancellationTokenSource? linkedCts = null;
        try
        {
            CancellationToken token;
            if (ct.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _ctsStatusLoop.Token);
                token = linkedCts.Token;
            }
            else
            {
                token = _ctsStatusLoop.Token;
            }

            if (_tcpClientTerminal == null)
            {
                uilogger.Warn("Camera Communication: No Datalink connected.");
                return null;
            }

            if (_networkStreamDatalink == null)
            {
                uilogger.Warn("Camera Communication: No Datalink networkstream.");
                return null;
            }

            return await ReceiveDatalinkAndWriteToFilesAsync(token);
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            uilogger.Error(ex, "Camera Communication: Error reading data link.");
            return null;
        }
        finally
        {
            linkedCts?.Dispose();
            Interlocked.Exchange(ref _busyDataLink, 0);
        }
    }

    private async Task<string?> ReceiveDatalinkAndWriteToFilesAsync(CancellationToken ct)
    {
        if (_networkStreamDatalink == null)
            throw new NullReferenceException("Network stream Terminal is not set!");

        // Set directory name and create it
        string jsonPath = ComConfig.JsonFileDir.Replace("${BaseDir}", Environment.ProcessPath);
        jsonPath = jsonPath.Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('.', Path.DirectorySeparatorChar);

        if (Directory.Exists(jsonPath)) // delete oldest files
        {
            var existingFiles = Directory.GetFiles(jsonPath).OrderDescending().ToList();
            for (int i = ComConfig.KeepOldPictureFiles; i < existingFiles.Count; i++)
            {
                File.Delete(existingFiles[i]);
            }
        }
        else
        {
            Directory.CreateDirectory(jsonPath);
        }

        // Add file name and extension
        var jsonFile = Path.Combine(jsonPath, "Picture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        jsonFile = Path.ChangeExtension(jsonFile, "json");

        StreamWriter sw = new StreamWriter(jsonFile);

        byte[] receiveData = new byte[MAX_BYTES_PER_CYCLE_READ_DATALINK_STREAM];

        bool eolAtEnd = false;
        do
        {
            try
            {
                if (ct.IsCancellationRequested)
                    throw new OperationCanceledException();

                if (eolAtEnd)
                {
                    sw.Close();
                    await sw.DisposeAsync();

                    jsonFile = Path.Combine(jsonPath, "Picture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    jsonFile = Path.ChangeExtension(jsonFile, "json");
                    sw = new StreamWriter(jsonFile);
                }

                var rcvBytes = await _networkStreamDatalink.ReadAsync(receiveData, 0, receiveData.Length, ct);
                if (rcvBytes == 0)
                    throw new IOException("Connection closed by Camera");

                var rcvString = Encoding.ASCII.GetString(receiveData, 0, rcvBytes);
                if (rcvString.Contains(ComConfig.EndOfLine))
                {
                    if (rcvString.EndsWith(ComConfig.EndOfLine))
                    {
                        rcvString = rcvString.Replace(ComConfig.EndOfLine, string.Empty);
                        await sw.WriteAsync(rcvString);
                        eolAtEnd = true;
                    }
                    else
                    {
                        uilogger.Warn("Cammera communication: More than one Picture received from the datalink.");
                        var eolIndex = rcvString.IndexOf(ComConfig.EndOfLine, StringComparison.Ordinal);
                        await sw.WriteAsync(rcvString.Substring(0, eolIndex));
                        sw.Close();
                        await sw.DisposeAsync();

                        jsonFile = Path.Combine(jsonPath, "Picture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                        jsonFile = Path.ChangeExtension(jsonFile, "json");
                        sw = new StreamWriter(jsonFile);
                        await sw.WriteAsync(rcvString.Substring(eolIndex +  ComConfig.EndOfLine.Length));
                        eolAtEnd = false;
                    }
                }
                else
                {
                    await sw.WriteAsync(rcvString);
                    eolAtEnd = false;
                }
            }
            catch (OperationCanceledException)
            {
                logger.Error("Camera Communication: Receiving terminal answer from camera cancelled.");
                return null;
            }
            catch (IOException ex)
            {
                State.ErrorCommunication = true;
                logger.Error(ex, "Camera Communication: Error with connection while receiving terminal answer from Camera");
                return null;
            }
        } while (_networkStreamDatalink.DataAvailable || !eolAtEnd);

        sw.Close();
        await sw.DisposeAsync();
        return jsonFile;
    }

    /// <inheritdoc/>
    public async Task<string?> ReadDataLinkAsync(CancellationToken ct)
    {
        if (_ctsStatusLoop == null)
        {
            uilogger.Warn("Camera communication is not connected!");
            return null;
        }

        if (Interlocked.CompareExchange(ref _busyDataLink, 1, 0) != 0)
            return null;

        CancellationTokenSource? linkedCts = null;
        try
        {
            CancellationToken token;
            if (ct.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _ctsStatusLoop.Token);
                token = linkedCts.Token;
            }
            else
            {
                token = _ctsStatusLoop.Token;
            }

            if (_tcpClientTerminal == null)
            {
                uilogger.Warn("Camera Communication: No Datalink connected.");
                return null;
            }

            if (_networkStreamDatalink == null)
            {
                uilogger.Warn("Camera Communication: No Datalink networkstream.");
                return null;
            }

            return await ReceiveDatalinkAndReturnData(token);
        }
        catch (Exception ex)
        {
            State.ErrorCommunication = true;
            uilogger.Error(ex, "Camera Communication: Error reading data link.");
            return null;
        }
        finally
        {
            linkedCts?.Dispose();
            Interlocked.Exchange(ref _busyDataLink, 0);
        }
    }

    private async Task<string?> ReceiveDatalinkAndReturnData(CancellationToken ct)
    {
        if (_networkStreamDatalink == null)
            throw new NullReferenceException("Network stream Terminal is not set!");

        string receivedLine = string.Empty;
        byte[] receiveData = new byte[MAX_BYTES_PER_CYCLE_READ_DATALINK_STREAM];

        bool eolAtEnd = false;
        do
        {
            try
            {
                if (ct.IsCancellationRequested)
                    throw new OperationCanceledException();

                if (eolAtEnd)
                    receivedLine = string.Empty;

                var rcvBytes = await _networkStreamDatalink.ReadAsync(receiveData, 0, receiveData.Length, ct);
                if (rcvBytes == 0)
                    throw new IOException("Connection closed by Camera");

                var rcvString = Encoding.ASCII.GetString(receiveData, 0, rcvBytes);
                if (rcvString.Contains(ComConfig.EndOfLine))
                {
                    if (rcvString.EndsWith(ComConfig.EndOfLine))
                    {
                        receivedLine += rcvString.Replace(ComConfig.EndOfLine, string.Empty);
                        eolAtEnd = true;
                    }
                    else
                    {
                        uilogger.Warn("Cammera communication: More than one Picture received from the datalink.");
                        var eolIndex = rcvString.IndexOf(ComConfig.EndOfLine, StringComparison.Ordinal);
                        receivedLine = rcvString.Substring(eolIndex +  ComConfig.EndOfLine.Length);
                        eolAtEnd = false;
                    }
                }
                else
                {
                    receivedLine += rcvString;
                    eolAtEnd = false;
                }
            }
            catch (OperationCanceledException)
            {
                logger.Error("Camera Communication: Receiving terminal answer from camera cancelled.");
                return null;
            }
            catch (IOException ex)
            {
                State.ErrorCommunication = true;
                logger.Error(ex, "Camera Communication: Error with connection while receiving terminal answer from Camera");
                return null;
            }
        } while (_networkStreamDatalink.DataAvailable || !eolAtEnd);

        return receivedLine;
    }
}
