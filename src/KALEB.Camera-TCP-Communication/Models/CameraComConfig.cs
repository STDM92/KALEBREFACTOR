using KALEB.Contracts;

namespace KALEB.Camera_TCP_Communication;

public class CameraComConfig
{
    public string IpAddress { get; set; } = string.Empty;

    public int TerminalPort { get; set; } = 21;

    public int DatalinkPort { get; set; } = 6666;

    public string EndOfLine { get; set; } = "\r\n";

    private int _connectionRetries = 5;
    /// <summary>
    /// Number of retry to connect automatically if try to connect or connection lost
    /// </summary>
    public int ConnectionRetries { get => _connectionRetries; set => _connectionRetries = value > 1 ? value : 1; }

    private int _statusPollingTime = 2000;
    /// <summary>
    /// Polling time for camera status.
    /// Default is 2000ms. Min Value is 50ms.
    /// </summary>
    public int StatusPollingTime { get => _statusPollingTime; set => _statusPollingTime = value > 50 ? value : 50; }

    /// <summary>
    /// Automatic start communication after initialising (software Start)
    /// </summary>
    public bool AutoStart { get; set; } = false;

    public int SlotNumber { get; set; } = 0;

    public int JobNrTakePicture { get; set; } = 2;

    public int JobNrCalibrate { get; set; } = 2;

    public int RegisterForCalibration { get; set; } = 100;

    public string JsonFileDir { get; set; } = "C:/temp/PathFinder/Camera";

    public int KeepOldPictureFiles  { get; set; } = 30;

    public List<Pose3>? CalibrationPose3List { get; set; }
}
