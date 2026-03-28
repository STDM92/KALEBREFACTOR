namespace KALEB.RobotController;

public readonly record struct RobotMoveMm(
    double X,
    double Y,
    double Z,
    double Rx,
    double Ry,
    double Rz,
    double Speed,
    double Accel,
    bool UseJointMove = false
);
