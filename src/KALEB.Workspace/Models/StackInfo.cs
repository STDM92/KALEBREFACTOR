namespace KALEB.Workspace;

public sealed class StackInfo
{
    /// <summary>
    /// Unique identifier of the stack.
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// Stack footprint dimension in X direction (width) in millimeters.
    /// </summary>
    public double DimXmm { get; init; }

    /// <summary>
    /// Stack footprint dimension in Y direction (height) in millimeters.
    /// </summary>
    public double DimYmm { get; init; }

    /// <summary>
    /// Stack center position on the X axis in millimeters.
    /// </summary>
    public double StackPositionXmm { get; init; }

    /// <summary>
    /// Stack center position on the Y axis in millimeters.
    /// </summary>
    public double StackPositionYmm { get; init; }

    /// <summary>
    /// Height of stack
    /// </summary>
    public double StackHeight  { get; init; }

    /// <summary>
    /// Rotation around the stack center in degrees.
    /// </summary>
    public double RotationDeg { get; init; }

    /// <summary>
    /// Rotation offset from nominal target in degrees.
    /// </summary>
    public double RotationOffsetFromTargetDeg { get; init; }

    /// <summary>
    /// Current stack state.
    /// </summary>
    public string State { get; init; } = "Unknown";

    /// <summary>
    /// Optional lug offset value.
    /// </summary>
    public double? LugOffset { get; init; }

    /// <summary>
    /// Returns a human-readable string including property names and values.
    /// Suitable for logging and debugging.
    /// </summary>
    public override string ToString()
        => $"Id: {Id}, " +
           $"Size [X×Y]: {DimXmm} × {DimYmm} mm, " +
           $"Position [X,Y]: ({StackPositionXmm}, {StackPositionYmm}) mm, " +
           $"Rotation: {RotationDeg}°, " +
           $"Rotation Offset: {RotationOffsetFromTargetDeg}°, " +
           $"State: {State}, " +
           $"Lug Offset: {LugOffset?.ToString() ?? "n/a"}";

    /// <summary>
    /// Returns a comma-separated list of values without property names.
    /// Suitable for CSV export or value comparison.
    /// </summary>
    public string ToValueString()
        => string.Join(", ",
            Id,
            DimXmm,
            DimYmm,
            StackPositionXmm,
            StackPositionYmm,
            RotationDeg,
            RotationOffsetFromTargetDeg,
            State,
            LugOffset?.ToString() ?? "n/a"
        );

    /// <summary>
    /// Returns a comma-separated CSV header matching <see cref="ToValueString"/>.
    /// </summary>
    public static string ToCsvHeader()
        => string.Join(", ",
            "Id",
            "Width [mm]",
            "Height [mm]",
            "Pos X [mm]",
            "Pos Y [mm]",
            "Rotation [deg]",
            "Rotation Offset [deg]",
            "State",
            "Lug Offset"
        );

    /// <summary>
    /// Returns a cloned StackInfo object for use in WorkspaceDeepClone./>.
    /// </summary>
    public StackInfo DeepClone()
    {
        return new StackInfo
        {
            Id = Id,
            DimXmm = DimXmm,
            DimYmm = DimYmm,
            StackPositionXmm = StackPositionXmm,
            StackPositionYmm = StackPositionYmm,
            StackHeight = StackHeight,
            RotationDeg = RotationDeg,
            RotationOffsetFromTargetDeg = RotationOffsetFromTargetDeg,
            State = State,
            LugOffset = LugOffset
        };
    }
}

