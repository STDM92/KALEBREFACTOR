namespace KALEB.Camera_TCP_Communication;

public interface ICameraComService
{
    /// <summary>
    /// Configuration for camera communication.
    /// This will be set by DI in constructor (from config file)
    /// </summary>
    public CameraComConfig ComConfig { get; }

    /// <summary>
    /// States and information's from camera and communication
    /// </summary>
    public RelisteCameraState State { get; }

    /// <summary>
    /// Send a terminal message and wait for answer
    /// </summary>
    /// <param name="message">Message or command to send, eol will be added</param>
    /// <param name="ct">Cancellation Token for aborting function</param>
    /// <returns>answer, mostly 0 = OK, >= 1 = NOK </returns>
    public Task<string> SendMessageAndWaitForAnswerAsync(string message, CancellationToken ct);

    /// <summary>
    /// Writes all data link messages into json files.
    /// </summary>
    /// <param name="ct">Cancellation Token for aborting function</param>
    /// <returns>Last file created</returns>
    public Task<string?> WriteDataLinkIntoJsonFileAsync(CancellationToken ct);

    /// <summary>
    /// Get last data link messages.
    /// </summary>
    /// <param name="ct">Cancellation Token for aborting function</param>
    /// <returns>Last file created</returns>
    public Task<string?> ReadDataLinkAsync(CancellationToken ct);

    /// <summary>
    /// Start communication, establishes TCP connection to camera and start reading state (cyclic)
    /// </summary>
    public Task StartAsync();

    /// <summary>
    /// Stops communication, TCP connection will be disposed and all related processes stopped.
    /// </summary>
    public Task StopAsync();

}
