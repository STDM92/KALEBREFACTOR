namespace KALEB.Coordinates;

public sealed class FramesOptions
{
    // m11..m33, tx, ty, tz (millimeters)
    public double[] SlipToBase { get; set; } // = new double[] {1,0,0, 0,1,0, 0,0,1, 0.2,0.2,0};

    public readonly record struct TcpPoseMm(double X, double Y, double Z, double Rx, double Ry, double Rz);
}
