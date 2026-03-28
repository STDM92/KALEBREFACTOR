using System.Text.Json.Serialization;

namespace KALEB.Workspace;

/// <summary>
/// Raw JSON DTO for schema v3.
/// Mirrors the snapshot JSON exactly but uses clean C# naming.
/// No application logic here.
/// </summary>
public sealed class WorkspaceV3
{
    public WorkspaceMeta? Meta { get; set; }

    [JsonPropertyName("slipsheet")]
    public SlipSheetData? SlipSheet { get; set; }

    [JsonPropertyName("cells")]
    public List<Cell>? Cells { get; set; }

    [JsonPropertyName("Image")]
    public ImageData? Image { get; set; }

    // ---------------------------------------------------------------------

    public sealed class WorkspaceMeta
    {
        public string? Source { get; set; }

        public string? ProgramName { get; set; }

        public string? ProgramDescription { get; set; }

        public string? Timestamp { get; set; }
    }

    // ---------------------------------------------------------------------

    public sealed class SlipSheetData
    {
        public double Height { get; set; }

        [JsonPropertyName("Tilt_Deg")]
        public double TiltDeg { get; set; }
    }

    // ---------------------------------------------------------------------

    /// <summary>
    /// One detected stack entry from the camera snapshot.
    /// All positions are absolute millimeters in the camera/slipsheet frame.
    /// </summary>
    public sealed class Cell
    {
        [JsonPropertyName("ID")]
        public int Id { get; set; }

        public double X { get; set; }
        public double Y { get; set; }

        [JsonPropertyName("DimX")]
        public double DimXmm { get; set; }

        [JsonPropertyName("DimY")]
        public double DimYmm { get; set; }

        public string State { get; set; } = "Unknown";

        [JsonPropertyName("Rotation_Deg")]
        public double RotationDeg { get; set; }

        [JsonPropertyName("RotationOffsetFromTarget_Deg")]
        public double RotationOffsetFromTargetDeg { get; set; }

        public double HeightMean { get; set; }
        public double HeightLowTail { get; set; }
        public double HeightHighTail { get; set; }

        public double PlaneRms { get; set; }

        [JsonPropertyName("PlaneTilt_Deg")]
        public double PlaneTiltDeg { get; set; }

        public double DistanceMin { get; set; }
    }

    // ---------------------------------------------------------------------

    /// <summary>
    /// Image as byte array and metadata.
    /// </summary>
    public sealed class ImageData
    {
        public string? ImageAsByteArray { get; set; }
        public string? ImageFormat { get; set; }

        public double X0 { get; set; }
        public double Y0 { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public double X3 { get; set; }
        public double Y3 { get; set; }
    }
}
