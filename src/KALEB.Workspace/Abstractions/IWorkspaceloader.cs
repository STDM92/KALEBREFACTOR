namespace KALEB.Workspace;

public interface IWorkspaceLoader
{
    Task<WorkspaceModel> LoadJsonToWorkspace(string jsonPath, CancellationToken ct = default);
}
