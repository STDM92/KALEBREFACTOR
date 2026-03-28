using System;

namespace KALEB.ImageProcessor;

public sealed class CostMapOptions
{
    // Wird aus Planner-Section gebunden: Planner: { PlannerKey, Risk }
    public int Risk { get; set; } = 5; // 1..10, wird beim Verwenden zusätzlich geklammert
}
