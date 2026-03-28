using System.ComponentModel;

namespace KALEB.PLC_TCP_Communication;

public interface IPlcReceiveData : INotifyPropertyChanged
{
    /// <summary>
    ///     Life tick counter, should count up each comm cycle
    /// </summary>
    public byte LiveTickCnt { get; }

    // *************** Status ***************

    /// <summary>
    ///     E-stop circuit OK and acknowledged
    /// </summary>
    public bool EStopOk { get; }

    /// <summary>
    ///     Automatic mode is active
    /// </summary>
    public bool Automatic { get; }

    /// <summary>
    ///     Manual mode is active
    /// </summary>
    public bool Manual { get; }

    /// <summary>
    ///     Transfer is requested
    /// </summary>
    public bool RequestTransfer { get; }

    /// <summary>
    ///     Transfer is enabled – if false, immediate stop required
    /// </summary>
    public bool EnTransfer { get; }

    /// <summary>
    ///     Slipsheet clamps are active and in position, important for occupancy map.
    /// </summary>
    public bool SlipsheetClampsActive { get; }

    // Messages
    /// <summary>
    ///     Error Transfer area is blocked
    /// </summary>
    public bool ErrTransferBlocked { get; }

    /// <summary>
    ///     Error invalid state
    /// </summary>
    public bool ErrInvalidState { get; }

    /// <summary>
    ///     Error Pallet is not in correct position
    /// </summary>
    public bool ErrPalletNotInPos { get; }
}
