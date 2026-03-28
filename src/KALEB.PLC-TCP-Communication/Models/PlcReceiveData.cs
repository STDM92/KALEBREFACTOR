using System.ComponentModel;

using NLog;

namespace KALEB.PLC_TCP_Communication;

public class PlcReceiveData : IPlcReceiveData
{
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    ///     Count of bytes in telegram
    /// </summary>
    public readonly int ReadBytes = 7;


    /// <inheritdoc />
    public byte LiveTickCnt { get; private set; }

    // *************** Status ***************

    private bool _esTopOk;
    /// <inheritdoc />
    public bool EStopOk
    {
        get => _esTopOk;
        private set
        {
            if (_esTopOk != value)
            {
                _esTopOk = value;
                OnPropertyChanged(nameof(EStopOk));
            }
        }
    }

    private bool _automatic;
    /// <inheritdoc />
    public bool Automatic
    {
        get => _automatic;
        private set
        {
            if (_automatic != value)
            {
                _automatic = value;
                OnPropertyChanged(nameof(Automatic));
            }
        }
    }

    private bool _manual;
    /// <inheritdoc />
    public bool Manual
    {
        get => _manual;
        private set
        {
            if (_manual != value)
            {
                _manual = value;
                OnPropertyChanged(nameof(Manual));
            }
        }
    }

    private bool _requestTransfer;
    /// <inheritdoc />
    public bool RequestTransfer
    {
        get => _requestTransfer;
        private set
        {
            if (_requestTransfer != value)
            {
                _requestTransfer = value;
                OnPropertyChanged(nameof(RequestTransfer));
            }
        }
    }

    private bool _enTransfer;
    /// <inheritdoc />
    public bool EnTransfer
    {
        get => _enTransfer;
        private set
        {
            if (_enTransfer != value)
            {
                _enTransfer = value;
                OnPropertyChanged(nameof(EnTransfer));
            }
        }
    }

    private bool _slipsheetClampsActive;
    /// <inheritdoc />
    public bool SlipsheetClampsActive
    {
        get => _slipsheetClampsActive;
        private set
        {
            if (_slipsheetClampsActive != value)
            {
                _slipsheetClampsActive = value;
                OnPropertyChanged(nameof(SlipsheetClampsActive));
            }
        }
    }


    // *************** Messages ***************

    private bool _errTransferBlocked;
    /// <inheritdoc />
    public bool ErrTransferBlocked
    {
        get => _errTransferBlocked;
        private set
        {
            if (value != _errTransferBlocked)
            {
                _errTransferBlocked = value;
                if (value)
                {
                    uilogger.Error("Plc -> Transfer Blocked!");
                }

                OnPropertyChanged(nameof(ErrTransferBlocked));
            }
        }
    }

    private bool _errInvalidState;
    /// <inheritdoc />
    public bool ErrInvalidState
    {
        get => _errInvalidState;
        private set
        {
            if (value != _errInvalidState)
            {
                _errInvalidState = value;
                if (value)
                {
                    uilogger.Error("Plc -> Invalid State!");
                }

                OnPropertyChanged(nameof(ErrInvalidState));
            }
        }
    }

    private bool _errPalletNotInPos;
    /// <inheritdoc />
    public bool ErrPalletNotInPos
    {
        get => _errPalletNotInPos;
        private set
        {
            if (value != _errPalletNotInPos)
            {
                _errPalletNotInPos = value;
                if (value)
                {
                    uilogger.Error("Plc -> Error Pallet Not In Pos!");
                }

                OnPropertyChanged(nameof(ErrPalletNotInPos));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    ///     Sets the properties of the class based on the received byte array.
    /// </summary>
    /// <param name="data">
    ///     The received byte array (must be exactly 4 bytes):
    ///     <list type="bullet">
    ///         <item>
    ///             <description>Byte 0: Live tick count</description>
    ///         </item>
    ///         <item>
    ///             <description>Byte 1: Reserved (not used)</description>
    ///         </item>
    ///         <item>
    ///             <description>Byte 2: Status flags (EStopOk, Automatic, RequestTransfer, EnTransfer)</description>
    ///         </item>
    ///         <item>
    ///             <description>Byte 3: Error messages (ErrTransferBlocked, ErrInvalidState, ErrPalletNotInPos)</description>
    ///         </item>
    ///     </list>
    /// </param>
    /// <param name="bigEndian">
    ///     Specifies the endianness for interpreting the byte array.
    ///     Set to <c>true</c> for big-endian format (e.g., Siemens PLCs), or <c>false</c> for little-endian format.
    /// </param>
    /// <exception cref="ArgumentException">
    ///     Thrown if the data array does not have exactly 4 bytes.
    /// </exception>
    public void SetReceiveData(byte[]? data, bool bigEndian)
    {
        if (data == null || data?.Length != (ReadBytes))
        {
            throw new ArgumentException($"Data array must have exactly {ReadBytes} bytes.");
        }

        // Byte 0: LiveTickCnt
        LiveTickCnt = data[0];

        // Byte 1 : Status
        EStopOk = TypeToArrayConverter.GetBitFromByte(data[1], 0);
        Automatic = TypeToArrayConverter.GetBitFromByte(data[1], 1);
        Manual = TypeToArrayConverter.GetBitFromByte(data[1], 2);
        RequestTransfer = TypeToArrayConverter.GetBitFromByte(data[1], 3);
        EnTransfer = TypeToArrayConverter.GetBitFromByte(data[1], 4);
        SlipsheetClampsActive = TypeToArrayConverter.GetBitFromByte(data[1], 5);

        // Byte 2 : Messages
        ErrTransferBlocked = TypeToArrayConverter.GetBitFromByte(data[2], 0);
        ErrInvalidState = TypeToArrayConverter.GetBitFromByte(data[2], 1);
        ErrPalletNotInPos = TypeToArrayConverter.GetBitFromByte(data[2], 2);

        // Byte 3-6 Res
    }

    public void ResetImportantValues()
    {
        try
        {
            EStopOk = false;
            EnTransfer = false;
            Automatic = false; //TODO
            Manual = false; //TODO
        }
        catch (Exception e)
        {
            logger.Error(e, "Reset important values failed!");
        }
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
