namespace KALEB.Workspace;

public sealed class WorkspaceOptions
{
    // Workspace scene rectangle in pixels/mm as used by image composer
    public int HeightMm { get; set; }
    public int WidthMm { get; set; }
    public int OriginX { get; set; }
    public int OriginY { get; set; }

    public DropOffOptions DropOffPoint { get; set; } = new();

    public sealed class DropOffOptions
    {
        public double X { get; set; }
        public double Y { get; set; }
    }
}
