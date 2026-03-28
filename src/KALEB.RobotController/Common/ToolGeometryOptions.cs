namespace KALEB.RobotController;

public sealed class ToolGeometryOptions
{
    public double TcpThickness { get; set; } = 5.0;
    public double Clearance { get; set; } = 5.0;
    public double TcpWidth { get; set; } = 100.0;
    public double LugClearance { get; set; } = 3.0;
    public double LugWidth { get; set; } = 12.0;

    // Feste Endausrichtung (optional) — wenn gesetzt, werden die letzten Schritte auf diese Koordinaten ausgerichtet
    // Standardwerte gemäß Anforderung
    public double? AlignmentTargetX { get; set; } = 1269.6;
    public double? AlignmentTargetYPositive { get; set; } = 229.3;
    public double? AlignmentTargetYNegative { get; set; } = 433.7;

    public StackDimensionsOptions StandardStackDimensions { get; set; } = new();

    public sealed class StackDimensionsOptions
    {
        public double DimXmm { get; set; } = 128.0;
        public double DimYmm { get; set; } = 143.0;
        public double LugOffset { get; set; } = 42.5;
    }
}
