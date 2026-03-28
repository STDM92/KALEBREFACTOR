namespace KALEB.RobotController;

public readonly record struct RobotState(
    bool Connected,
    bool Enabled,
    bool PowerOn,
    bool EStop,
    bool ProtectiveStop,
    bool Fault)
{
    public static RobotState AllOff { get; } = new(false, false, false, true, true, true);
}

public sealed class RobotStateChangedEventArgs : EventArgs
{
    public RobotStateChangedEventArgs(RobotState state)
    {
        State = state;
    }

    public RobotState State { get; }
}
