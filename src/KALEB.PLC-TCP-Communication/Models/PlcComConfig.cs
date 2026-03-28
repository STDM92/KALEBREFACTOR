namespace KALEB.PLC_TCP_Communication;

public sealed class PlcComConfig
{
    /// <summary>
    ///     Byte identifier for telegram start, default 0x02.
    /// </summary>
    public byte StartByte { get; set; } = 0x02;

    /// <summary>
    ///     Byte identifier for telegram end, default 0x03.
    /// </summary>
    public byte EndByte { get; set; } = 0x03;

    /// <summary>
    ///     IPv4 address in format xxx.xxx.xxx.xxx
    /// </summary>
    public string IpV4 { get; set; } = string.Empty;

    /// <summary>
    ///     Port for TCP com, default 2050.
    /// </summary>
    public int Port { get; set; } = 2050;


    private int _comIntervalMs = 200;
    /// <summary>
    ///     The communication interval in milliseconds.
    ///     Determines how often data is polled and pushed.
    ///     The minimum value is 10 ms.
    ///     Default is 200ms;
    /// </summary>
    public int ComIntervalMs
    {
        get => _comIntervalMs;
        set
        {
            _comIntervalMs = value < 10 ? 10 : value;
            if (_liveTickWatchdogTimeMs < _comIntervalMs * 2)
            {
                _liveTickWatchdogTimeMs = _comIntervalMs * 2;
            }
        }
    }

    private int _liveTickWatchdogTimeMs = 1000;
    /// <summary>
    ///     The watchdog time in milliseconds for the live tick.
    ///     The minimum value is twice the communication interval.
    ///     Default is 1000ms.
    /// </summary>
    public int LiveTickWatchdogTimeMs
    {
        get => _liveTickWatchdogTimeMs;
        set => _liveTickWatchdogTimeMs = value < _comIntervalMs * 2 ? _comIntervalMs * 2 : value;
    }

    /// <summary>
    ///     The endian of communication partner, e.g. Siemens is true.
    ///     Default is true.
    /// </summary>
    public bool BigEndian { get; set; } = true;


    private int _connectionRetries = 5;
    /// <summary>
    ///     Number of retry to connect automatically if try to connect or connection lost
    /// </summary>
    public int ConnectionRetries
    {
        get => _connectionRetries;
        set => _connectionRetries = value > 1 ? value : 1;
    }

    /// <summary>
    ///     Automatic start communication after initialising (software Start)
    /// </summary>
    public bool AutoStart { get; set; } = false;
}
