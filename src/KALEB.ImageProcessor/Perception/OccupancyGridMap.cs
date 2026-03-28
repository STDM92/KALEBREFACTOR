using KALEB.Contracts;

namespace KALEB.ImageProcessor;


public sealed class OccupancyGridMap
{
    private readonly bool[,] _blocked;

    public OccupancyGridMap(int cols, int rows)
    {
        if (cols <= 0) throw new ArgumentOutOfRangeException(nameof(cols));
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));

        Cols = cols;
        Rows = rows;
        _blocked = new bool[cols, rows];
    }

    public int Cols { get; }
    public int Rows { get; }

    public bool InBounds(PointI2 p)
    {
        return p.X >= 0 && p.X < Cols &&
               p.Y >= 0 && p.Y < Rows;
    }

    public bool IsBlocked(PointI2 p)
    {
        // Treat out-of-bounds as blocked, which is what A* expects anyway
        if (!InBounds(p))
            return true;

        return _blocked[p.X, p.Y];
    }

    public void SetBlocked(PointI2 p, bool blocked = true)
    {
        if (!InBounds(p))
            throw new ArgumentOutOfRangeException(nameof(p), $"Point {p} is outside the grid.");

        _blocked[p.X, p.Y] = blocked;
    }

    public IEnumerable<PointI2> Neighbors4(PointI2 p)
    {
        // 4-way connectivity: up, down, left, right
        // Matches your Manhattan heuristic in AStarPathfinder
        var dirs = new (int dx, int dy)[]
        {
            (1, 0),
            (-1, 0),
            (0, 1),
            (0, -1)
        };

        foreach (var (dx, dy) in dirs)
        {
            var n = new PointI2(p.X + dx, p.Y + dy);
            if (InBounds(n))
                yield return n;
        }
    }

    // Optional helper if you want to iterate the full grid
    public IEnumerable<PointI2> AllPoints()
    {
        for (var y = 0; y < Rows; y++)
        for (var x = 0; x < Cols; x++)
            yield return new PointI2(x, y);
    }
}
