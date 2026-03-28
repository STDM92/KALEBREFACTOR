namespace KALEB.CameraSim.Abstractions;

public interface ICameraSimSession : IAsyncDisposable
{
    Task<string> CreateNewGridAsync(string baseFolder, CancellationToken ct = default);
    Task<string> SimulateInitialStacksAsync(CancellationToken ct = default);
    Task<string> StartRobotAsync(CancellationToken ct = default);
    Task<string> FrameStackAsync(int col, int row, CancellationToken ct = default);

    // NEW two-step flow
    Task<string> FrameNextFromRobotAsync(CancellationToken ct = default);
    Task<string> ApplyPendingRemovalAsync(CancellationToken ct = default);

    Task<string> TriggerCameraAsync(CancellationToken ct = default);
    Task<string> RemoveStackAsync(int col, int row, CancellationToken ct = default);

}
