using KALEB.Contracts;

namespace KALEB.Coordinates;

public interface IFrameService
{
    // Existing
    RigidTransform SlipToBase { get; }

    // NEW: cached inverse transform
    RigidTransform BaseToSlip { get; }
    void SetSlipToBase(RigidTransform t);

    // NEW: pose helpers (TcpPoseMm is declared inside FramesOptions)
    Pose3 ToSlip(Pose3 basePoseMm);
    Pose3 ToBase(Pose3 slipPoseMm);
}
