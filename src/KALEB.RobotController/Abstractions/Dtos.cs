namespace KALEB.RobotController;

/// <summary>Joint angles in radians (UR order J1..J6).</summary>
public readonly struct JointsRad
{
    public readonly double J1, J2, J3, J4, J5, J6;

    public JointsRad(double j1, double j2, double j3, double j4, double j5, double j6)
    {
        J1 = j1;
        J2 = j2;
        J3 = j3;
        J4 = j4;
        J5 = j5;
        J6 = j6;
    }
}
