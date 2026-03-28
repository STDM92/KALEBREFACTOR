// FILE: KALEB.Pathfinding/Core/GridCellState.cs

namespace KALEB.Workspace;

/// <summary>
///     Discrete occupancy states for grid cells used by pathfinding.
/// </summary>
public enum GridCellState
{
    Empty = 0, // walkable
    StackAvailable = 1, // occupied by a stack (not walkable)
    Blocked = 2, // hard obstacle (not walkable)
    Wall = 3 // wall, not walkable
}
