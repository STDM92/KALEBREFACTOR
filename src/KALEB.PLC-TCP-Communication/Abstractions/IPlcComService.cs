namespace KALEB.PLC_TCP_Communication;

/// <summary>
///     Interface for PLC communication service.
/// </summary>
public interface IPlcComService
{
    /// <summary>
    ///     Last received data from PLC.
    /// </summary>
    public PlcReceiveData ReceiveData { get; }

    /// <summary>
    ///     Data to be sent to the PLC.
    /// </summary>
    public PlcSendData SendData { get; }

    /// <summary>
    ///     Current PLC communication state.
    /// </summary>
    public PlcState State { get; }

    /// <summary>
    ///     Communication config for connection to PLC.
    /// </summary>
    public PlcComConfig ComConfig { get; }

    /// <summary>
    ///     Starts the PLC communication service.
    /// </summary>
    public Task StartAsync();

    /// <summary>
    ///     Stops the PLC communication service.
    /// </summary>
    public Task StopAsync();
}
