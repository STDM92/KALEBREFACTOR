// FILE: KALEB.Pathfinding/Core/GridMap.cs

using KALEB.Contracts;

namespace KALEB.Workspace;
// for WorkspaceModel

/// <summary>
///     Discrete occupancy grid for pathfinding.
///     Coordinates are integer cell indices: (0..Cols-1, 0..Rows-1).
/// </summary>
public sealed class GridMap
{
    private readonly GridCellState[,] _cells;

    /// <summary>Create an empty grid (all cells = Empty).</summary>
    public GridMap(int cols, int rows)
    {
        if (cols <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cols));
        }

        if (rows <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rows));
        }

        Cols = cols;
        Rows = rows;
        _cells = new GridCellState[Cols, Rows];
        // default enum value = Empty
    }

    public int Cols { get; }
    public int Rows { get; }

    /// <summary>Indexer by (x, y).</summary>
    public GridCellState this[int x, int y]
    {
        get
        {
            if (!InBounds(x, y))
            {
                throw new ArgumentOutOfRangeException();
            }

            return _cells[x, y];
        }
        private set
        {
            if (!InBounds(x, y))
            {
                throw new ArgumentOutOfRangeException();
            }

            _cells[x, y] = value;
        }
    }

    /// <summary>Indexer by PointI2.</summary>
    public GridCellState this[PointI2 p]
    {
        get => this[p.X, p.Y];
        private set => this[p.X, p.Y] = value;
    }

    /// <summary>Set a cell’s state (used by loader/snapshots).</summary>
    public void SetState(PointI2 cell, GridCellState state)
    {
        this[cell] = state;
    }

    public void SetBlocked(PointI2 cell)
    {
        SetState(cell, GridCellState.Blocked);
    }

    public void SetBlocked(int x, int y)
    {
        SetBlocked(new PointI2(x, y));
    }

    // NEW: match tests that pass a bool
    public void SetBlocked(PointI2 cell, bool blocked)
    {
        SetState(cell, blocked ? GridCellState.Blocked : GridCellState.Empty);
    }

    public void SetBlocked(int x, int y, bool blocked)
    {
        SetBlocked(new PointI2(x, y), blocked);
    }

    /// <summary>True if cell is not walkable (occupied/blocked).</summary>
    public bool IsBlocked(PointI2 p)
    {
        if (!InBounds(p))
        {
            return true;
        }

        var s = this[p];
        return s is GridCellState.StackAvailable or GridCellState.Blocked or GridCellState.Wall;
    }

    /// <summary>4-neighborhood (Von Neumann). Returns only in-bounds neighbors.</summary>
    public IEnumerable<PointI2> Neighbors4(PointI2 p)
    {
        // up, down, left, right
        var nx = p.X - 1;
        if (nx >= 0)
        {
            yield return new PointI2(nx, p.Y);
        }

        nx = p.X + 1;
        if (nx < Cols)
        {
            yield return new PointI2(nx, p.Y);
        }

        var ny = p.Y - 1;
        if (ny >= 0)
        {
            yield return new PointI2(p.X, ny);
        }

        ny = p.Y + 1;
        if (ny < Rows)
        {
            yield return new PointI2(p.X, ny);
        }
    }

    /// <summary>Defensive check without throwing.</summary>
    public bool InBounds(PointI2 p)
    {
        return InBounds(p.X, p.Y);
    }

    public bool InBounds(int x, int y)
    {
        return (uint)x < (uint)Cols && (uint)y < (uint)Rows;
    }

    /// <summary>Deep copy of the grid.</summary>
    public GridMap Clone()
    {
        var g = new GridMap(Cols, Rows);
        for (var y = 0; y < Rows; y++)
        for (var x = 0; x < Cols; x++)
        {
            g._cells[x, y] = _cells[x, y];
        }

        return g;
    }

    public static GridMap FromOccupancy(bool[,] occupancy, bool trueIsBlocked = true)
    {
        var rows = occupancy.GetLength(0);
        var cols = occupancy.GetLength(1);

        var map = new GridMap(cols, rows); // Cols = X, Rows = Y :contentReference[oaicite:3]{index=3}

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                bool flag = occupancy[y, x]; // note: [row, col]
                var state = flag == trueIsBlocked
                    ? GridCellState.Blocked
                    : GridCellState.Empty;

                map.SetState(new PointI2(x, y), state);
            }
        }

        return map;
    }


}
