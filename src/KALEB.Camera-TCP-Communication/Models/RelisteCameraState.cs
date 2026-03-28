using System.ComponentModel;

using KALEB.PLC_TCP_Communication;

using NLog;

namespace KALEB.Camera_TCP_Communication;

public class RelisteCameraState : INotifyPropertyChanged
{
    public RelisteCameraState(IPlcSendData plcSendData)
    {
        _plcSendData = plcSendData;
    }

    // Logger for UI-related messages
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly IPlcSendData _plcSendData;

    /// <summary>
    /// Communication error happened, ether communication was not possible or was interrupted, or data not correct.
    /// </summary>
    public bool ErrorCommunication
    {
        get => _plcSendData.ErrCameraCommunication;
        set
        {
            if (_plcSendData.ErrCameraCommunication != value)
            {
                _plcSendData.ErrCameraCommunication = value;
                OnPropertyChanged(nameof(ErrorCommunication));
            }
        }
    }

    // Indicates if the Camera is connected
    private bool _isConnected;

    /// <summary>
    /// Connection is established
    /// </summary>
    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (_isConnected != value)
            {
                _isConnected = value;
                OnPropertyChanged(nameof(IsConnected));
            }
        }
    }

    private bool _connect;
    /// <summary>
    /// Try to connect or disconnect
    /// </summary>
    public bool Connect
    {
        get => _connect;
        set
        {
            if (_connect != value)
            {
                _connect = value;
                OnPropertyChanged(nameof(Connect));
            }
        }
    }

    private bool _calibrationActive;

    /// <summary>
    /// Calibration (sequence) is active
    /// </summary>
    public bool CalibrationActive
    {
        get => _calibrationActive;
        set
        {
            if (_calibrationActive != value)
            {
                _calibrationActive = value;
                OnPropertyChanged(nameof(CalibrationActive));
            }
        }
    }

    private int _activeProgramNumber;
    /// <summary>
    /// Current active program number
    /// </summary>
    public int ActiveProgramNumber
    {
        get => _activeProgramNumber;
        set
        {
            if (_activeProgramNumber != value)
            {
                _activeProgramNumber = value;
                OnPropertyChanged(nameof(ActiveProgramNumber));
            }
        }
    }

    private string _activeProgramName = string.Empty;
    /// <summary>
    /// Current active program name
    /// </summary>
    public string ActiveProgramName
    {
        get => _activeProgramName;
        set
        {
            if (_activeProgramName != value)
            {
                _activeProgramName = value;
                OnPropertyChanged(nameof(ActiveProgramName));
            }
        }
    }

    private bool _inspectionRunning;
    /// <summary>
    /// Inspection is running
    /// </summary>
    public bool InspectionRunning
    {
        get => _inspectionRunning;
        set
        {
            if (_inspectionRunning != value)
            {
                _inspectionRunning = value;
                OnPropertyChanged(nameof(InspectionRunning));
            }
        }
    }

    private bool _cameraOn;
    /// <summary>
    /// Camera is active
    /// </summary>
    public bool CameraOn
    {
        get => _cameraOn;
        set
        {
            if (_cameraOn != value)
            {
                _cameraOn = value;
                OnPropertyChanged(nameof(CameraOn));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
