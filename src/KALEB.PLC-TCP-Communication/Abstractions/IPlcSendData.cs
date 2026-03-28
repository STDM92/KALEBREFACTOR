namespace KALEB.PLC_TCP_Communication;

public interface IPlcSendData
{
    // ******************** Live-Tick ********************

    /// <summary>
    ///     Life tick counter, should count up each comm cycle
    /// </summary>
    public byte LiveTickCnt { get; set; }

    // ******************** Data ********************
    /// <summary>
    ///     Rotation of last pushed stack from 0..365°
    /// </summary>
    public ushort RotationLastPushedStack { get; set; }


    // ******************** Status ********************

    /// <summary>
    ///     STO is present at robot
    /// </summary>
    public bool STO_Present { get; set; }

    /// <summary>
    ///     Automatic mode is active
    /// </summary>
    public bool Automatic { get; set; }

    /// <summary>
    ///     Manual mode is active
    /// </summary>
    public bool Manual { get; set; }

    /// <summary>
    ///     Transfer is active
    /// </summary>
    public bool TransferActive { get; set; }

    /// <summary>
    ///     Transfer was finished
    /// </summary>
    public bool TransferFinished { get; set; }

    /// <summary>
    ///     Sheet is empty, no more stacks are present
    /// </summary>
    public bool SheetEmpty { get; set; }

    /// <summary>
    ///     No more unloadable stacks are present, operator action necessary to remove unloadable stacks or fix pallet
    /// </summary>
    public bool NoUnloadableStacksLeft { get; set; }

    /// <summary>
    ///     Area for slipsheet clamps was cleared, clamps can be activated
    /// </summary>
    public bool ReadyForSlipsheetClamp { get; set; }


    // *************** Messages ***************

    /// <summary>
    ///     Error general
    /// </summary>
    public bool ErrGeneral { get; set; }

    /// <summary>
    ///     Error transfer area is blocked
    /// </summary>
    public bool ErrTransferBlocked { get; set; }

    /// <summary>
    ///     Error invalid state
    /// </summary>
    public bool ErrNoPathFound { get; set; }


    /// <summary>
    ///     Error invalid state
    /// </summary>
    public bool ErrInvalidState { get; set; }

    /// <summary>
    ///     Error pathplanning did not find a valid path
    /// </summary>
    public bool ErrPalletNotInPos { get; set; }

    /// <summary>
    ///     Error in camera comunication
    /// </summary>
    public bool ErrCameraCommunication { get; set; }
}
