using System.Text.Json;

namespace KALEB.CameraSim;

/// <summary>
///     Standalone builder that creates a full pallet snapshot (grid + stacks) in one go.
///     No external dependencies beyond System.*.
/// </summary>
public sealed class PalletSimulator
{
    private readonly Random _rng;

    public PalletSimulator(int? seed = null)
    {
        _rng = seed.HasValue ? new Random(seed.Value) : new Random();
    }

    /// <summary>
    ///     Creates a snapshot object (grid + simulated stacks) matching your current schema.
    /// </summary>
    public SnapshotV2 CreateSnapshot(
        int cols = 6,
        int rows = 5,
        XY? cellSizeMm = null,
        XY? originMm = null,
        bool yAxisUpwards = false,
        double maxOffsetMm = 5.0,
        double maxRotationDeg = 2.5,
        double blockedRatio = 0.1
    )
    {
        var size = cellSizeMm ?? new XY { x = 170, y = 150 };
        var origin = originMm ?? new XY { x = 0, y = 0 };

        var grid = new GridDef
        {
            cols = cols,
            rows = rows,
            originMm = origin,
            cellSizeMm = size,
            yAxisUpwards = yAxisUpwards
        };

        var cells = new List<Cell>(cols * rows);
        var lugSwitch = false;

        for (var y = 0; y < rows; y++)
        {
            lugSwitch = !lugSwitch;
            for (var x = 0; x < cols; x++)
            {
                var blocked = _rng.NextDouble() < blockedRatio;

                // Small jitter like your example
                var ox = RandSym(maxOffsetMm);
                var oy = RandSym(maxOffsetMm);
                double rot = RandSym(maxRotationDeg);
                // Generate lug info: pick a face (cardinal) and a tangent offset direction with optional magnitude
                var faces = new[]
                {
                    new LugInfo { x =  1, y =  0 }, // East
                    new LugInfo { x = -1, y =  0 }, // West
                    new LugInfo { x =  0, y =  1 }, // North
                    new LugInfo { x =  0, y = -1 }  // South
                };
                var lug = faces[_rng.Next(faces.Length)];

                if (lug.x != 0)
                {
                    // Face along X ⇒ tangent along Y
                    lug.tx = 0;
                    lug.ty = (sbyte)(_rng.Next(2) == 0 ? -1 : 1);
                    var half = size.y / 2.0;
                    var mm = Math.Max(0.0, _rng.NextDouble() * Math.Max(0.0, half - 5.0));
                    lug.offsetMm = 25;
                }
                else
                {
                    // Face along Y ⇒ tangent along X
                    lug.tx = (sbyte)(_rng.Next(2) == 0 ? -1 : 1);
                    lug.ty = 0;
                    var half = size.x / 2.0;
                    var mm = Math.Max(0.0, _rng.NextDouble() * Math.Max(0.0, half - 5.0));
                    lug.offsetMm = 25;
                }

                var luginfo = lug;

                cells.Add(new Cell
                {
                    x = x,
                    y = y,
                    state = blocked ? "Blocked" : "StackAvailable",
                    stack = new StackPose
                    {
                        dimXmm = 143,
                        dimYmm = 140,
                        offsetXmm = Math.Round(ox, 1),
                        offsetYmm = Math.Round(oy, 1),
                        rotationDeg = Math.Round(rot, 1),
                        lug = luginfo
                    }
                });
            }
        }


        return new SnapshotV2
        {
            meta = new Meta
            {
                version = 2,
                timestamp = DateTime.UtcNow.ToString("O"),
                source = "CameraSim"
            },
            grid = grid,
            cells = cells,
            change = new Dictionary<string, object>(),
            index = 0
        };
    }

    /// <summary>
    ///     Creates the snapshot and writes it to a file (e.g., "snapshot.json").
    /// </summary>
    public string SaveSnapshot(string folderPath, string fileName, SnapshotV2 snapshot)
    {
        Directory.CreateDirectory(folderPath);

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        var path = Path.Combine(folderPath, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(snapshot, options));
        return path;
    }

    // ——— Helpers ———
    private double RandSym(double max)
    {
        return (_rng.NextDouble() * 2 - 1) * max;
    }

    // ——— DTOs (match your existing JSON shape) ———
    public struct XY
    {
        public double x { get; set; }
        public double y { get; set; }
    }

    public sealed class Meta
    {
        public int version { get; set; }
        public string timestamp { get; set; } = "";
        public string source { get; set; } = "";
    }

    public sealed class GridDef
    {
        public int cols { get; set; }
        public int rows { get; set; }
        public XY originMm { get; set; }
        public XY cellSizeMm { get; set; }
        public bool yAxisUpwards { get; set; }
    }

    public sealed class Cell
    {
        public int x { get; set; }

        public int y { get; set; }

        // "Empty" | "Blocked" | "StackAvailable"
        public string state { get; set; } = "Empty";
        public StackPose? stack { get; set; }
    }

    public sealed class LugInfo
    {
        /// <summary>
        ///     Face normal (cardinal) in stack-local axes: {-1,0,+1} per axis.
        ///     (1,0)=+X (East), (-1,0)=-X (West), (0,1)=+Y (North), (0,-1)=+Y (South), (0,0)=none.
        ///     Constraint: Math.Abs(x)+Math.Abs(y) ∈ {0,1}.
        /// </summary>
        public sbyte x { get; set; } // -1, 0, +1 (face normal X)
        public sbyte y { get; set; } // -1, 0, +1 (face normal Y)

        /// <summary>
        ///     Tangent unit direction along the face where the lug is offset. Must be perpendicular to (x,y).
        ///     For X faces (±X), tangent is along ±Y (tx=0, ty=±1). For Y faces (±Y), tangent is along ±X (tx=±1, ty=0).
        ///     Constraint: Math.Abs(tx)+Math.Abs(ty) ∈ {0,1} and x*tx + y*ty == 0.
        /// </summary>
        public sbyte tx { get; set; } // -1,0,+1 (tangent X)
        public sbyte ty { get; set; } // -1,0,+1 (tangent Y)

        /// <summary>
        ///     Optional magnitude of offset along the tangent axis in millimeters (non-negative). Sign is in (tx,ty).
        /// </summary>
        public double? offsetMm { get; set; }

    }

    public sealed class StackPose
    {
        public double dimXmm { get; set; }
        public double dimYmm { get; set; }
        public double offsetXmm { get; set; }
        public double offsetYmm { get; set; }
        public double rotationDeg { get; set; }
        public LugInfo lug { get; set; } = new();
    }

    public sealed class SnapshotV2
    {
        public Meta meta { get; set; } = default!;
        public GridDef grid { get; set; } = default!;
        public List<Cell> cells { get; set; } = default!;
        public Dictionary<string, object> change { get; set; } = default!;
        public int index { get; set; }
    }
}
