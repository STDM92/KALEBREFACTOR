namespace KALEB.RobotController;

public sealed class PushFlowOptions
{
    public double FreeMoveHeightMm { get; set; } = 150.0;
    public double GapToSlipsheetMm { get; set; } = 30.0;

    public double StandardSpeedMmPerS { get; set; } = 1500.0;
    public double StandardAccelMmPerS2 { get; set; } = 500.0;

    public double StandardSpeedRadPerS { get; set; } = 100.0;
    public double StandardAccelRadPerS2 { get; set; } = 50.0;

    public double TcpPushDownSpeedMmPerS { get; set; } = 750.0;
    public double TcpPushDownAccelMmPerS2 { get; set; } = 600.0;

    public double HeightToleranceMm { get; set; } = 0.5;
    public double RetreatDistanceMm { get; set; } = 1000.0;
    public double XWaitPositionMm { get; set; } = 600.0;
}
