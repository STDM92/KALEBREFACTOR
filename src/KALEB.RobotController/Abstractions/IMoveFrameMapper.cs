using KALEB.Contracts;

namespace KALEB.RobotController;

public interface IMoveFrameMapper
{
    // Single pose/move
    RobotMoveMm SlipToBase(RobotMoveMm pose);
    RobotMoveMm BaseToSlip(RobotMoveMm m);

    // Bulk
    IReadOnlyList<RobotMoveMm> SlipToBase(IEnumerable<RobotMoveMm> moves);
    IEnumerable<Pose3> BaseToSlip(IEnumerable<Pose3> poses);

    // Helpers for raw poses (mm + UR axis-angle)
    Pose3 SlipToBasePose(Pose3 pose);

    Pose3 BaseToSlipPose(Pose3 pose);

    Pose3 BaseToSlipWrench(Pose3 wrench);

    // Sometimes you only need Z in SLIP to decide safe heights
    double BasePoseToSlipZ(Point3 pose);
}
