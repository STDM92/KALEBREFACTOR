namespace KALEB.PLC_TCP_Communication;

public class PlcSendData : IPlcSendData
{
    // ******************** Live-Tick ********************

    /// <inheritdoc />
    public byte LiveTickCnt { get; set; }


    // ******************** Data ********************

    /// <inheritdoc />
    public ushort RotationLastPushedStack { get; set; }


    // ******************** Status ********************

    /// <inheritdoc />
    public bool STO_Present { get; set; }

    /// <inheritdoc />
    public bool Automatic { get; set; }

    /// <inheritdoc />
    public bool Manual { get; set; }

    /// <inheritdoc />
    public bool TransferActive { get; set; }

    /// <inheritdoc />
    public bool TransferFinished { get; set; }

    /// <inheritdoc />
    public bool SheetEmpty { get; set; }

    /// <inheritdoc />
    public bool NoUnloadableStacksLeft { get; set; }

    /// <inheritdoc />
    public bool ReadyForSlipsheetClamp { get; set; }


    // *************** Messages ***************

    /// <inheritdoc />
    public bool ErrGeneral { get; set; }

    /// <inheritdoc />
    public bool ErrTransferBlocked { get; set; }

    /// <inheritdoc />
    public bool ErrNoPathFound { get; set; }

    /// <inheritdoc />
    public bool ErrInvalidState { get; set; }

    /// <inheritdoc />
    public bool ErrPalletNotInPos { get; set; }

    /// <inheritdoc />
    public bool ErrCameraCommunication { get; set; }

    /// <summary>
    ///     Converts the current property values into a byte array for sending to the PLC.
    /// </summary>
    /// <param name="bigEndian">
    ///     Specifies the endianness for creating the byte array.
    ///     Set to <c>true</c> for big-endian format (e.g., Siemens PLCs), or <c>false</c> for little-endian format.
    /// </param>
    /// <returns>A byte array containing the data to be sent to the PLC.</returns>
    public byte[] GetSendData(bool bigEndian)
    {
        var data = new byte[9];

        data[0] = LiveTickCnt;

        // Byte 1: State
        TypeToArrayConverter.SetBitInByte(ref data[1], 0, STO_Present);
        TypeToArrayConverter.SetBitInByte(ref data[1], 1, Automatic);
        TypeToArrayConverter.SetBitInByte(ref data[1], 2, Manual);
        TypeToArrayConverter.SetBitInByte(ref data[1], 3, TransferActive);
        TypeToArrayConverter.SetBitInByte(ref data[1], 4, TransferFinished);
        TypeToArrayConverter.SetBitInByte(ref data[1], 5, SheetEmpty);
        TypeToArrayConverter.SetBitInByte(ref data[1], 6, NoUnloadableStacksLeft);
        TypeToArrayConverter.SetBitInByte(ref data[1], 7, ReadyForSlipsheetClamp);

        // Byte 2:
        TypeToArrayConverter.SetBitInByte(ref data[2], 0, ErrGeneral);
        TypeToArrayConverter.SetBitInByte(ref data[2], 1, ErrTransferBlocked);
        TypeToArrayConverter.SetBitInByte(ref data[2], 2, ErrInvalidState);
        TypeToArrayConverter.SetBitInByte(ref data[2], 3, ErrPalletNotInPos);
        TypeToArrayConverter.SetBitInByte(ref data[2], 4, ErrCameraCommunication);
        TypeToArrayConverter.SetBitInByte(ref data[2], 5, ErrNoPathFound);

        // Byte 3-4 RotationLastPushedStack
        TypeToArrayConverter.WriteIntoByteArray(ref data, 3, bigEndian, RotationLastPushedStack);

        // Byte 5-8 Res

        return data;
    }
}
