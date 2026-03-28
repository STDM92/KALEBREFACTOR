using KALEB.Contracts;

namespace KALEB.Workspace;

// FILE: KALEB.Pathfinding/IO/WorkspaceMutations.cs

public class DebugHelpers
{
    /// <summary>
    ///     Removes a stack that covers the given cell from the workspace and clears its cells to Empty.
    ///     Returns true if a stack was found and removed.
    /// </summary>
    /// <summary>
    ///     Offline-debug helper: "unload" the stack sitting in <paramref name="cell" />.
    ///     Returns true if something changed. Also returns the cleared cells (currently one),
    ///     and the removed StackInfo if there was a stack.
    /// </summary>


    public static bool TryDeleteStackFromWorkspace(
        WorkspaceModel ws,
        int? stackId)
    {
        if (stackId is not { } id)
        {
            return false;
        }

        return ws.StacksById.Remove(id, out _);
    }
}
