using KALEB.Pathfinding;

namespace KALEB.Pathfinding;

public sealed class PlannerOptions
{
    public string PlannerKey { get; set; } = "astar";
    public float TurnPenalty { get; set; } = 20f;
    public AStarPathfinding.FirstAxisPreference FirstAxisPreference { get; set; } =
        AStarPathfinding.FirstAxisPreference.XFirst;
    public float FirstAxisBias { get; set; } = 0.25f;

    public void Normalize()
    {
        var key = (PlannerKey ?? "astar").Trim().ToLowerInvariant();
        PlannerKey = key is "fps" or "astar" ? key : "astar";

        if (TurnPenalty < 0f)
            TurnPenalty = 0f;

        if (FirstAxisBias < 0f)
            FirstAxisBias = 0f;

        if (!Enum.IsDefined(typeof(AStarPathfinding.FirstAxisPreference), FirstAxisPreference))
        {
            FirstAxisPreference = AStarPathfinding.FirstAxisPreference.XFirst;
        }
    }
}
