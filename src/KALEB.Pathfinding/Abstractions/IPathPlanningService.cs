using KALEB.Contracts;
using KALEB.Workspace;
using System.Threading;

namespace KALEB.Pathfinding;

public interface IPathPlanningService
{
    // Dropped the Task<> wrapper and the "Async" suffix
    MotionPlanResult BuildMotionPlan(
        WorkspaceModel workspace,
        CancellationToken ct = default);
}
