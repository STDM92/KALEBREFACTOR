using KALEB.Pathfinding;

namespace KALEB.RobotController;

public readonly record struct StepPackage(
    TcpPose TcpStartPose,
    TcpPose TcpEndPose,
    (double dxMm, double dyMm) Move);

public interface IStepPlanner
{
    IReadOnlyList<StepPackage> Build(MotionPlanResult plan);
}
