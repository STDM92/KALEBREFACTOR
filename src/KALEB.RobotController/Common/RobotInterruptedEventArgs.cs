using System;

using KALEB.Contracts;

namespace KALEB.RobotController;

public enum RobotInterruptionReason
{
    None = 0,
    ForceExceeded = 1,
    ProtectiveStop = 2,
    EmergencyStop = 3,
    Fault = 4,
    Disconnected = 5
}

public sealed class RobotInterruptedEventArgs : EventArgs
{
    public RobotInterruptedEventArgs(
        RobotInterruptionReason reason,
        bool interruptedActiveRun,
        bool workspaceInvalidated,
        RobotState robotState,
        Pose3? correctedSlipsheetFrameForce = null,
        DateTimeOffset? occurredAt = null)
    {
        Reason = reason;
        InterruptedActiveRun = interruptedActiveRun;
        WorkspaceInvalidated = workspaceInvalidated;
        RobotState = robotState;
        CorrectedSlipsheetFrameForce = correctedSlipsheetFrameForce;
        OccurredAt = occurredAt ?? DateTimeOffset.UtcNow;
    }

    public RobotInterruptionReason Reason { get; }
    public bool InterruptedActiveRun { get; }
    public bool WorkspaceInvalidated { get; }
    public RobotState RobotState { get; }
    public Pose3? CorrectedSlipsheetFrameForce { get; }
    public DateTimeOffset OccurredAt { get; }
}
