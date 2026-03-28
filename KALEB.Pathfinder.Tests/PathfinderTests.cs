using KALEB.Contracts;
using KALEB.Pathfinding;
using KALEB.Workspace;

using Xunit;

namespace KALEB.Tests;

public class PathfinderTests
{
    [Fact]
    public async Task Can_FindPath_FromSnapshot()
    {
       /* // Adjust this path to where your snapshot.json is produced
        var snapshotPath = Path.GetFullPath(
            @"C:\Users\Johan\Documents\Programming\KALEB\Camera Snapshots\20250830_135940\snapshot.json");

        Assert.True(File.Exists(snapshotPath), $"Snapshot not found: {snapshotPath}");
        // 1. Load workspace
        var ws = await new JsonWorkspaceLoader().LoadJsonToWorkspace(snapshotPath);

        // 2. Build gridmap
        var map = GridMap.From(ws);

        // pick a start and goal cell (you’ll adapt to your chute/start pos)
        var start = new PointI2(0, 0);
        var goal = new PointI2(ws.Cols - 1, ws.Rows - 1);

        // 3. Run A*
        var path = AStarPathfinding.FindPath(map, start, goal);

        Assert.NotNull(path);
        Assert.True(path.Count > 0, "Path should contain at least one step");

        // 4. Print result for debugging
        Console.WriteLine($"Path length: {path.Count}");
        foreach (var cell in path)
        {
            Console.WriteLine($"  {cell.X},{cell.Y}");
        }

        // 5. Optional: mm conversion
        var mm = new GridToMm();
        var (dx, dy) = mm.StepsToMm(path, ws);
        Console.WriteLine($"Total move in mm: Δx={dx}, Δy={dy}");
        */
    }
}
