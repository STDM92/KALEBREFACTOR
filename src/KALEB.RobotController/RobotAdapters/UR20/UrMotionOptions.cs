namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Default motion policy for expanding XY steps to full UR motion.
///     Units entered as millimeters, mm/s, mm/s^2; converted internally to meters-based units for URScript.
/// </summary>
public sealed class UrMotionOptions
{
    public double FreeMoveHeightMm { get; set; } = 180.0;
    public double GapToSlipsheetMm { get; set; } = 3.0;

    public double StandardSpeedMmPerS { get; set; } = 50.0;
    public double StandardAccelMmPerS2 { get; set; } = 500.0;

    public double StopDecelMmPerS2 { get; set; } = 2000.0;

    public double TcpPushDownSpeedMmPerS { get; set; } = 50.0;
    public double TcpPushDownAccelMmPerS2 { get; set; } = 500.0;

    public double HeightToleranceMm { get; set; } = 0.5;

    // Default tool orientation for approach/push (radians)
    public double Rx { get; set; } = 0.0;
    public double Ry { get; set; } = Math.PI; // e.g., tool facing down
    public double Rz { get; set; } = 0.0;

    // Blend radius in mm for non-push moves (0 = no blend)
    public double BlendMm { get; set; } = 5.0;

    // Safety force limit for Z-axis (Newtons)
    public double ZForceLimitN { get; set; } = 10.0;
}
