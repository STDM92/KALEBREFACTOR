namespace KALEB.RobotController;

public static class UnitConv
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
}
