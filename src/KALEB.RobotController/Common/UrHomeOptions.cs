using KALEB.Contracts;

namespace KALEB.RobotController;

/// <summary>
///     Homing target and motion parameters for UR robot homing sequence.
///     Pose is defined in BASE frame as [X, Y, Z, Rx, Ry, Rz]. Units: mm and radians.
/// </summary>
public sealed class UrHomeOptions
{
    public Pose3 PreHomePose { get; set; } = new Pose3();
    public double AccelMmPerS2 { get; set; } = 250.0;
    public double SpeedMmPerS { get; set; } = 250.0;
    public double AccelRadPerS2 { get; set; } = 30.0;
    public double SpeedRadPerS { get; set; } = 40.0;
    public JointsRad HomePose { get; set; } = new JointsRad(3.1269121135977116, -1.9852488483411825, -2.8380229699993382, 0.6331635831037044, 1.5780699951389412, 1.5417808584277104);
}
