using KALEB.Contracts;

namespace KALEB.Pathfinding;

public sealed record MotionPlanResult(
    int? PickedStackId,
    bool Success,
    string? FailureReason,
    IReadOnlyList<(double xMm, double yMm)> WaypointsMm,
    (double sxMm, double syMm)? SelectedStackSizeMm,
    (double xMm, double yMm)? SelectedStackPositionMm,
    double? SelectedStackRotationDeg,
    double? SelectedStackRotationOffsetDeg,
    double? SelectedStackLugOffsetMm,
    byte[]? UiWorkspaceImageByte = null,
    byte[]? NewWorkspaceImageByte = null
);
