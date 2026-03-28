using System;

namespace KALEB.ImageProcessor;

public sealed class WorkspaceCompositionOptions
{
    // Wird aus Planner-Section gebunden: Planner: { PlannerKey, Risk }
    public int ClampPosition1 { get; set; } = 5; // 1..10, wird beim Verwenden zusätzlich geklammert
}
