namespace KALEB.CameraSim.Abstractions;

public interface ICameraSimSession : IAsyncDisposable
{
    Task<CameraHealth> PingAsync(CancellationToken ct = default);
    Task<string> TriggerCamera(string baseFolder, CancellationToken ct = default);
}

public readonly record struct CameraHealth(bool IsAlive, string Info, DateTimeOffset CheckedAt);
