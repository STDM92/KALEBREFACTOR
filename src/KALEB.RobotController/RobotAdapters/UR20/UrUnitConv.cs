namespace KALEB.RobotController.RobotAdapters.UR20;

public static class UrUnitConv
{
    public static double MmToM(double mm)
    {
        return mm / 1000.0;
    }

    public static double MmpsToMps(double v)
    {
        return v / 1000.0;
    }

    public static double Mmps2ToMps2(double a)
    {
        return a / 1000.0;
    }

    public static double MmBlendToM(double r)
    {
        return r / 1000.0;
    }

    public static double DegToRad(double deg)
    {
        return deg / 1000.0;
    }
}
