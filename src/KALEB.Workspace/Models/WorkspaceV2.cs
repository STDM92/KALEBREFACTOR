// FILE: KALEB.Pathfinding/IO/WorkspaceV2.cs

namespace KALEB.Workspace;

/// <summary>
///     Raw JSON DTO for schema v2 (camelCase on disk; case-insensitive deserialization).
///     Keep this close to the file structure and free of app logic.
/// </summary>
public sealed class WorkspaceV2
{
    public WorkspaceMeta? Meta { get; set; }
    public GridSpec? Grid { get; set; }
    public List<Cell>? Cells { get; set; }
    public CameraInfo? Camera { get; set; }
    public RobotSpec? Robot { get; set; }
    public SimulationSpec? Sim { get; set; }
    public ChangeSpec? Change { get; set; }

    public sealed class WorkspaceMeta
    {
        public int Version { get; set; }
        public string? Timestamp { get; set; }
        public string? Source { get; set; }
    }

    public sealed class GridSpec
    {
        public int Cols { get; set; }
        public int Rows { get; set; }
        public OriginMm OriginMm { get; set; } = new();
        public CellSizeMm CellSizeMm { get; set; } = new();
        public bool YAxisUpwards { get; set; } = true;
    }

    public sealed class OriginMm
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    public sealed class CellSizeMm
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    public sealed class Cell
    {
        public int X { get; set; }
        public int Y { get; set; }

        // Keep as string because JSON has tokens like "StackAvailable", "Empty", etc.
        public string State { get; set; } = "Empty";

        public StackMeta? Stack { get; set; }
        public string? Note { get; set; }
    }

    public sealed class StackMeta
    {
        public double? DimXmm { get; set; }
        public double? DimYmm { get; set; }
        public double? OffsetXmm { get; set; }
        public double? OffsetYmm { get; set; }
        public double? RotationDeg { get; set; }
        public LugDto? Lug { get; set; }
    }

    public sealed class LugDto
    {
        public sbyte? X { get; set; }
        public sbyte? Y { get; set; }
        public sbyte? Tx { get; set; }
        public sbyte? Ty { get; set; }
        public double? OffsetMm { get; set; }
    }

    public sealed class CameraInfo
    {
        public string? Name { get; set; }
        public string? FrameId { get; set; }
        public string? Serial { get; set; }
    }

    public sealed class RobotSpec
    {
        public bool Carrying { get; set; }
    }

    public sealed class SimulationSpec
    {
        public string? Policy { get; set; }
    }

    public sealed class ChangeSpec
    {
        public Pick? CurrentPick { get; set; }

        public sealed class Pick
        {
            public int Col { get; set; }
            public int Row { get; set; }
        }
    }
}
