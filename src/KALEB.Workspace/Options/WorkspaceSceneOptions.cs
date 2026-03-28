using KALEB.Contracts;

namespace KALEB.Workspace;

public sealed class WorkspaceSceneOptions
{
    public RectangleI WorkspaceDimensions { get; set; } = new();
    public DropOffPosition DropOffPoint { get; set; } = new();

    public RectangleI ChuteDimensions { get; set; } = new();

    public sealed class WorkspaceOptions
    {
        public RectangleI Dimensions { get; set; }
    }

    public sealed class DropOffPosition
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    public sealed class ChuteOptions
    {
        public RectangleI Dimensions { get; set; }
    }


}
