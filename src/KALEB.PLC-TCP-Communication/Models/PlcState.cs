using System.ComponentModel;

using NLog;

namespace KALEB.PLC_TCP_Communication;

public class PlcState : INotifyPropertyChanged
{
    // Logger for UI-related messages
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    /// <summary>
    ///     Communication error happened, ether communication was not possible or was interrupted, or data not correct.
    /// </summary>
    public bool ErrorCommunication { get; set; }

    private bool _errorLiveTick;
    /// <summary>
    ///     Error with live tick, counter wasn't increased in time from plc or communication is disturbed (not telegram
    ///     received).
    /// </summary>
    public bool ErrorLiveTick
    {
        get => _errorLiveTick;
        set
        {
            if (_errorLiveTick != value)
            {
                // Log only when ErrorLiveTick is set from false to true (live tick error occurs)
                if (value)
                {
                    uilogger.Error("PLC communication has no live tick!");
                }

                _errorLiveTick = value;
                OnPropertyChanged(nameof(ErrorLiveTick));
            }
        }
    }

    private bool _isConnected;
    /// <summary>
    ///     Connection is established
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
    ///     Try to connect or disconnect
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

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
