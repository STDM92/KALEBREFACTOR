using KALEB.Contracts;
/*
namespace KALEB.Pathfinding.Planning;

public sealed class GridToMm : IGridToMm
{
    public (double dx, double dy) StepsToMm(IReadOnlyList<PointI2> steps, WorkspaceModel ws)
    {
        if (steps is null || steps.Count < 2)
        {
            return (0, 0);
        }

        double dx = 0, dy = 0;
        var (cellXmm, cellYmm) = ws.CellSizeMm;

        for (var i = 1; i < steps.Count; i++)
        {
            var a = steps[i - 1];
            var b = steps[i];
            dx += (b.X - a.X) * cellXmm;

            var stepDy = (b.Y - a.Y) * cellYmm;
            dy += ws.YAxisUpwards ? stepDy : -stepDy;
        }

        return (dx, dy);
    }

    public PointI2 MmToCell(double xMm, double yMm, WorkspaceModel ws)
    {
        var (ox, oy) = ws.OriginMm;
        var (cx, cy) = ws.CellSizeMm;

        // nearest cell center
        var ix = (int)Math.Round((xMm - ox) / cx - 0.5);
        var iy = (int)Math.Round((yMm - oy) / cy - 0.5);

        // clamp to grid
        ix = Math.Clamp(ix, 0, ws.Cols - 1);
        iy = Math.Clamp(iy, 0, ws.Rows - 1);

        return new PointI2(ix, iy);
    }
}*/
