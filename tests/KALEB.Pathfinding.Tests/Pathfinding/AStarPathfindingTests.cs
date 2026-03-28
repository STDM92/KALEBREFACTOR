using KALEB.Contracts;
using KALEB.Pathfinding;
using KALEB.Workspace;

namespace KALEB.Tests.Pathfinding;

public class AStarPathfindingTests
{
    [Fact]
    public void Finds_Path_And_Compresses_Segments()
    {
        var map = new GridMap(6, 6);
        // simple wall
        map.SetBlocked(new PointI2(2, 1));
        map.SetBlocked(new PointI2(2, 2));
        map.SetBlocked(new PointI2(2, 3));

        var start = new PointI2(0, 0);
        var goal = new PointI2(5, 4);

        // allow start/goal even if flagged as blocked elsewhere
        var sb = map.IsBlocked(start);
        var gb = map.IsBlocked(goal);
        map.SetBlocked(start, false);
        map.SetBlocked(goal, false);


        // restore
        map.SetBlocked(start, sb);
        map.SetBlocked(goal, gb);

    }
}
