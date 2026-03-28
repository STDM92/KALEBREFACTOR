using System.Text.Json;
using System.Text.Json.Serialization;

using KALEB.CameraSim.Abstractions;
using KALEB.RobotController.Abstractions;
using KALEB.Contracts;

using NLog;

namespace KALEB.CameraSim;

public sealed class CameraSimSession : ICameraSimSession
{

    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private static readonly JsonSerializerOptions JOpt = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly Random _rng = new();
    private readonly IRobotSimSession _robot;
    private List<BaseCell> _baseCells = default!;
    private List<CellSnap> _currentCells = default!;
    private CellCoord? _pendingPick; // framed but not yet captured

    // persistent per-run data
    private GridDef _grid = default!;
    private int _shotIndex = -1;
    private CellCoord? _framedPick;
    private CellCoord? _pendingRemoval;


    public CameraSimSession(IRobotSimSession robot)
    {
        _robot = robot;
    }

    public string RunFolder { get; private set; } = string.Empty;

    public async Task<string> CreateNewGridAsync(string baseFolder, CancellationToken ct = default)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        RunFolder = Path.Combine(baseFolder, stamp);
        Directory.CreateDirectory(RunFolder);

        // Build random-sized empty grid with per-cell stack dims (110x140)
        var initial = CreateInitialGrid();

        var gridPath = Path.Combine(RunFolder, "snapshot.json");
        await using (var s = File.Create(gridPath))
        {
            await JsonSerializer.SerializeAsync(s, initial, JOpt, ct);
        }

        _shotIndex = -1;
        _currentCells = new List<CellSnap>(); // nothing yet
        return gridPath; // UI normalizes this to the folder
    }




    public async Task<string> SimulateInitialStacksAsync(CancellationToken ct = default)
    {
        _shotIndex = 0;
        _framedPick = null;
        _pendingRemoval = null;

        // Create a full snapshot with random states and stack pose for available cells
        _currentCells = GenerateSnapshotCells();
        var snapshot = MakeSnapshot(_currentCells, _shotIndex, lastPicked:  null, currentPick:null);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snapshot, JOpt, ct);
        return path;
    }

    public async Task<string> StartRobotAsync(CancellationToken ct = default)
    {
        if (_pendingPick is null)
            _pendingPick = await _robot.UnloadOneAsync(ct);  // reserve & frame

        var snap = MakeSnapshot(_currentCells, _shotIndex, lastPicked: null, currentPick: _pendingPick);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snap, JOpt, ct);
        return path;
    }



    public async Task<string> TriggerCameraAsync(CancellationToken ct = default)
    {
        if (_shotIndex < 0) _shotIndex = 0; else _shotIndex++;

        (int x, int y, string state)? lastPicked = null;

        if (_pendingPick is { } p)
        {
            var (px, py) = p;
            var cell = _currentCells.FirstOrDefault(c => c.x == px && c.y == py);
            if (cell != null)
            {
                lastPicked = (cell.x, cell.y, MapState(cell.state)); // state BEFORE removal
                cell.state = 0;  // Empty
                cell.stack = null;
            }
            else
            {
                lastPicked = (px, py, "StackAvailable");
            }
        }
        // Frame the next one (reserve in robot)
        _pendingPick = await _robot.UnloadOneAsync(ct);

        var snapshot = MakeSnapshot(_currentCells, _shotIndex, lastPicked, _pendingPick);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snapshot, JOpt, ct);
        return path;
    }

    public async Task<string> RemoveStackAsync(int col, int row, CancellationToken ct = default)
    {
        // sanity: must exist and be StackAvailable
        var cell = _currentCells.FirstOrDefault(c => c.x == col && c.y == row)
                   ?? throw new ArgumentException($"No cell at ({col},{row}).");

        if (MapState(cell.state) != "StackAvailable")
            throw new InvalidOperationException($"Cell ({col},{row}) is not StackAvailable.");

        // Keep robot as source of truth: reserve & perform that exact unload
        var coord = new KALEB.Contracts.CellCoord(col, row);
        _robot.OverrideNextUnload(coord);
        var done = await _robot.UnloadOneAsync(ct);
        if (done is not { } u || u.Col != col || u.Row != row)
            throw new InvalidOperationException("Robot did not unload the expected cell.");

        // Apply to camera’s internal view and write snapshot.json
        var lastPicked = (cell.x, cell.y, MapState(cell.state)); // state BEFORE removal
        cell.state = 0;   // Empty
        cell.stack = null;

        var snapshot = MakeSnapshot(_currentCells, ++_shotIndex, lastPicked /* keep your existing MakeSnapshot; don't add new fields */, null);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snapshot, JOpt, ct);
        return path;
    }


    public async Task<string> FrameNextFromRobotAsync(CancellationToken ct = default)
    {
        if (_framedPick is { } prev) _pendingRemoval = prev;               // remember old frame for removal
        _framedPick = await _robot.UnloadOneAsync(ct);                      // reserve & frame next

        var snap = MakeSnapshot(_currentCells, _shotIndex, lastPicked: null, currentPick: _framedPick);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snap, JOpt, ct);
        return path;
    }

    public async Task<string> ApplyPendingRemovalAsync(CancellationToken ct = default)
    {
        if (_shotIndex < 0) _shotIndex = 0; else _shotIndex++;

        (int x, int y, string state)? lastPicked = null;

        if (_pendingRemoval is { } pr)
        {
            var (px, py) = pr;
            var cell = _currentCells.FirstOrDefault(c => c.x == px && c.y == py);
            if (cell != null)
            {
                lastPicked = (cell.x, cell.y, MapState(cell.state)); // state BEFORE removal
                cell.state = 0; cell.stack = null;
            }
            else lastPicked = (px, py, "StackAvailable");

            _pendingRemoval = null;
        }

        var snap = MakeSnapshot(_currentCells, _shotIndex, lastPicked, _framedPick);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snap, JOpt, ct);
        return path;
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    // ---------------- internals ----------------

    // Build random-sized grid and base cells with fixed dims (110x140), state=0
    private object CreateInitialGrid()
    {
        var cols = 6;
        var rows = 5;

        _grid = new GridDef
        {
            cols = cols,
            rows = rows,
            originMm = new XY { x = 0, y = 0 },
            cellSizeMm = new XY { x = 170, y = 150 },
            yAxisUpwards = true
        };

        _baseCells = new List<BaseCell>(cols * rows);
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < cols; x++)
            {
                _baseCells.Add(new BaseCell
                {
                    x = x,
                    y = y,
                    // Pre-define dims; offsets & rotation are added at snapshot time
                    stack = new StackShape
                    {
                        dimXmm = 143,
                        dimYmm = 125
                    }
                });
            }
        }

        // grid.json: all cells present, state=0, stack has dims only (no pose)
        var cellsForGrid = _baseCells.Select(c => new
        {
            c.x,
            c.y,
            state = "Empty",
            stack = new { c.stack!.dimXmm, c.stack!.dimYmm }
        });

        return new
        {
            meta = new { version = 2, timestamp = DateTime.UtcNow.ToString("O"), source = "CameraSim" },
            grid = _grid,
            cells = cellsForGrid
        };
    }

    // Create a full cells array with random states; for Available (2) add pose + dims from base
    private List<CellSnap> GenerateSnapshotCells()
    {
        var list = new List<CellSnap>(_baseCells.Count);
        foreach (var b in _baseCells)
        {
            var state = PickState(); // 0/1/2 = Empty/Obstacle/Available

            StackPose? stack = null;
            if (b.stack is not null)
            {
                stack = new StackPose
                {
                    dimXmm = b.stack.dimXmm,
                    dimYmm = b.stack.dimYmm,
                    offsetXmm = Round1(_rng.NextDouble() * 10 - 5), // -10..+10
                    offsetYmm = Round1(_rng.NextDouble() * 10 - 5), // -10..+10
                    rotationDeg = Round1(_rng.NextDouble() * 5 - 2.5) // -2.5..+2.5
                };
            }

            list.Add(new CellSnap
            {
                x = b.x,
                y = b.y,
                state = state,
                stack = stack
            });
        }

        return list;
    }

    public async Task<string> FrameStackAsync(int col, int row, CancellationToken ct = default)
    {
        // sanity check: the cell must exist (optionally ensure it's pickable)
        var cell = _currentCells.FirstOrDefault(c => c.x == col && c.y == row);
        if (cell == null) throw new ArgumentException($"No cell at ({col},{row}).");
        // Optional strictness: require it to be StackAvailable
        // if (MapState(cell.state) != "StackAvailable")
        //     throw new InvalidOperationException($"Cell ({col},{row}) is not StackAvailable.");

        // Tell robot this is the next unload (but don’t unload yet)
        var coord = new CellCoord(col, row);
        _robot.OverrideNextUnload(coord);

        // Update the current frame and write a snapshot (no removal yet)
        _pendingPick = coord;

        var snapshot = MakeSnapshot(_currentCells, _shotIndex,
            lastPicked: null,
            currentPick: _pendingPick);
        var path = Path.Combine(RunFolder, "snapshot.json");
        await using var s = File.Create(path);
        await JsonSerializer.SerializeAsync(s, snapshot, JOpt, ct);
        return path;
    }


    // Tune the distribution here (e.g., 50% empty, 20% obstacle, 30% available)
    private int PickState()
    {
        var r = _rng.NextDouble();
        if (r < 0.10)
        {
            return 1; // 10% Obstacle
        }

        return 2; // 90% Available
    }

    private object MakeSnapshot(List<CellSnap> cells, int index,
        (int x, int y, string state)? lastPicked,
        CellCoord? currentPick)
    {
        var cellsForJson = cells.Select(c => new
        {
            c.x,
            c.y,
            state = MapState(c.state),
            stack = c.stack
        });

        var change = new
        {
            lastPicked = lastPicked is null ? null
                : new { lastPicked.Value.x, lastPicked.Value.y, lastPicked.Value.state },
            currentPick = currentPick is null ? null
                : new { currentPick.Value.Col, currentPick.Value.Row }
        };

        return new
        {
            meta = new { version = 2, timestamp = DateTime.UtcNow.ToString("O"), source = "CameraSim" },
            grid = _grid,
            cells = cellsForJson,
            change,
            index
        };
    }

    private static double Round1(double v)
    {
        return Math.Round(v, 1);
    }

    // ---- DTOs ----

    private static string MapState(int s)
    {
        return s switch
        {
            0 => "Empty",
            1 => "Blocked",
            2 => "StackAvailable",
            _ => "Empty"
        };
    }

    private sealed class GridDef
    {
        public int cols { get; set; }
        public int rows { get; set; }
        public XY originMm { get; set; } = default!;
        public XY cellSizeMm { get; set; } = default!;
        public bool yAxisUpwards { get; set; }
    }

    private sealed class XY
    {
        public int x { get; set; }
        public int y { get; set; }
    }

    private sealed class BaseCell
    {
        public int x { get; set; }
        public int y { get; set; }
        public StackShape? stack { get; set; } // dims only
    }

    private sealed class StackShape
    {
        public int dimXmm { get; set; }
        public int dimYmm { get; set; }
    }

    private sealed class CellSnap
    {
        public int x { get; set; }
        public int y { get; set; }
        public int state { get; set; } // 0=Empty,1=Obstacle,2=Available
        public StackPose? stack { get; set; } // only for Available
    }

    private sealed class StackPose
    {
        public int dimXmm { get; set; }
        public int dimYmm { get; set; }
        public double offsetXmm { get; set; }
        public double offsetYmm { get; set; }
        public double rotationDeg { get; set; }
    }
}
