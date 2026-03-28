namespace KALEB.Workspace;

public sealed class WorkspaceObjectGeometry
{
    public int HeightMm { get; set; }
    public int WidthMm { get; set; }
    public int PositionX { get; set; }
    public int PositionY { get; set; }
}

public sealed class WorkspaceObjectOptions
{
    public WorkspaceObjectGeometry? Chute { get; set; }
    public WorkspaceObjectGeometry? SlipsheetClamp1 { get; set; }
    public WorkspaceObjectGeometry? SlipsheetClamp2 { get; set; }
    public WorkspaceObjectGeometry? SlipsheetClamp3 { get; set; }
    public WorkspaceObjectGeometry? SlipsheetClamp4 { get; set; }

    public List<WorkspaceObjectGeometry> GetDefinedClamps()
    {
        var list = new List<WorkspaceObjectGeometry>();
        if (SlipsheetClamp1 is not null) list.Add(SlipsheetClamp1);
        if (SlipsheetClamp2 is not null) list.Add(SlipsheetClamp2);
        if (SlipsheetClamp3 is not null) list.Add(SlipsheetClamp3);
        if (SlipsheetClamp4 is not null) list.Add(SlipsheetClamp4);
        return list;
    }
}
