using KALEB.Contracts;
using KALEB.Workspace;

namespace KALEB.Pathfinding;

public interface IGridToMm
{
    /// Total mm delta for a sequence of steps (summing each segment).
    (double dx, double dy) StepsToMm(IReadOnlyList<PointI2> steps, WorkspaceModel ws);

    /// Nearest cell index for an absolute mm position.
    PointI2 MmToCell(double xMm, double yMm, WorkspaceModel ws);
}
