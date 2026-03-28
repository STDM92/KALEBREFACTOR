using System.Text.Json;

using KALEB.CameraSim.Abstractions;

using NLog;

namespace KALEB.CameraSim;

public sealed class CameraSimSession : ICameraSimSession
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly double _blockedRatio = 0.25;

    private readonly int _cols = 4;
    private readonly double _maxOffsetMm = 5;
    private readonly double _maxRotationDeg = 5;
    private readonly int _rows = 5;
    private volatile bool _started;
    public string RunDirectory { get; private set; } = @"C:\Users\jakope\RiderProjects\KALEB\KALEB\CameraRuns";


    public Task<CameraHealth> PingAsync(CancellationToken ct = default)
    {
        var alive = _started || !string.IsNullOrEmpty(RunDirectory);
        var info = alive ? "Camera Startup OK, waiting for trigger" : "CameraSim no direcotry found";
        return Task.FromResult(new CameraHealth(alive, info, DateTimeOffset.UtcNow));
    }


    public async Task<string> TriggerCamera(string baseFolder, CancellationToken ct = default)
    {
        //Create Run Directory
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        RunDirectory = Path.Combine(baseFolder, stamp);
        Directory.CreateDirectory(RunDirectory);

        //Simulate Pallet
        var sim = new PalletSimulator();
        var snapShot = sim.CreateSnapshot(
            _cols,
            _rows,
            new PalletSimulator.XY { x = 180, y = 180 },
            new PalletSimulator.XY { x = 0, y = 0 },
            true,
            _maxOffsetMm,
            _maxRotationDeg,
            _blockedRatio);

        //write .json
        var jsonPath = Path.Combine(RunDirectory, "snapshot.json");
        var jopt = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        ct.ThrowIfCancellationRequested();
        await using (var fs = File.Create(jsonPath))
        {
            await JsonSerializer.SerializeAsync(fs, snapShot, jopt, ct);
            await fs.FlushAsync(ct);
        }

        return jsonPath;
    }


    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
