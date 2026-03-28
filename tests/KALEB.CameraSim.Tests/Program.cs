using System.Text.Json;

using KALEB.CameraSim;

// <-- reference your PalletSimulator.cs namespace

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            // ---- 1) Generate + validate a fresh snapshot from PalletSimulator ----
            var sim = new PalletSimulator();

            int cols = 6, rows = 5;
            double maxOffsetMm = 5.0, maxRotationDeg = 2.5;

            var snap = sim.CreateSnapshot(
                cols,
                rows,
                new PalletSimulator.XY { x = 170, y = 150 },
                new PalletSimulator.XY { x = 0, y = 0 },
                true,
                maxOffsetMm,
                maxRotationDeg,
                0.10
            );

            var outDir = Path.Combine(Path.GetTempPath(), "CameraSim_Test_" + Guid.NewGuid().ToString("N"));
            var outPath = sim.SaveSnapshot(outDir, "snapshot.json", snap);

            Console.WriteLine($"[Info] Wrote test snapshot: {outPath}");
            ValidateSnapshotJson(outPath, cols, rows, maxOffsetMm, maxRotationDeg);

            // ---- 2) If user provided a file path, validate that too ----
            if (args.Length > 0)
            {
                var externalPath = args[0];
                if (!File.Exists(externalPath))
                {
                    throw new FileNotFoundException($"File not found: {externalPath}");
                }

                Console.WriteLine($"[Info] Validating external snapshot: {externalPath}");
                // We can’t know its jitter bounds; use generous limits.
                ValidateSnapshotJson(externalPath, null, null, 50, 45);
            }

            Console.WriteLine("[PASS] All validations succeeded.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[FAIL] " + ex.Message);
            return 1;
        }
    }

    /// <summary>
    ///     Validates schema & values of a snapshot.json. Throws on any failure.
    /// </summary>
    private static void ValidateSnapshotJson(
        string path,
        int? expectedCols,
        int? expectedRows,
        double maxOffsetMm,
        double maxRotationDeg)
    {
        var json = File.ReadAllText(path);
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        // Deserialize into anonymous-ish DTOs to check quickly
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // ---- meta ----
        Require(root.TryGetProperty("meta", out var meta), "Missing 'meta'");
        Require(meta.TryGetProperty("version", out var version) && version.GetInt32() == 2, "'meta.version' != 2");
        Require(meta.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String,
            "Missing/invalid 'meta.timestamp'");
        Require(meta.TryGetProperty("source", out var source) && source.GetString() is string s && s.Length > 0,
            "Missing/invalid 'meta.source'");

        // ---- grid ----
        Require(root.TryGetProperty("grid", out var grid), "Missing 'grid'");
        Require(grid.TryGetProperty("cols", out var colsEl) && colsEl.ValueKind == JsonValueKind.Number,
            "Missing/invalid 'grid.cols'");
        Require(grid.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Number,
            "Missing/invalid 'grid.rows'");
        var cols = colsEl.GetInt32();
        var rows = rowsEl.GetInt32();

        if (expectedCols.HasValue)
        {
            Require(cols == expectedCols, $"cols mismatch: {cols} != {expectedCols}");
        }

        if (expectedRows.HasValue)
        {
            Require(rows == expectedRows, $"rows mismatch: {rows} != {expectedRows}");
        }

        Require(grid.TryGetProperty("originMm", out var origin) && origin.ValueKind == JsonValueKind.Object,
            "Missing/invalid 'grid.originMm'");
        Require(origin.TryGetProperty("x", out var ox) && ox.ValueKind == JsonValueKind.Number, "Missing 'originMm.x'");
        Require(origin.TryGetProperty("y", out var oy) && oy.ValueKind == JsonValueKind.Number, "Missing 'originMm.y'");

        Require(grid.TryGetProperty("cellSizeMm", out var cellSize) && cellSize.ValueKind == JsonValueKind.Object,
            "Missing/invalid 'grid.cellSizeMm'");
        Require(cellSize.TryGetProperty("x", out var sx) && sx.ValueKind == JsonValueKind.Number,
            "Missing 'cellSizeMm.x'");
        Require(cellSize.TryGetProperty("y", out var sy) && sy.ValueKind == JsonValueKind.Number,
            "Missing 'cellSizeMm.y'");

        Require(
            (grid.TryGetProperty("yAxisUpwards", out var up) && up.ValueKind == JsonValueKind.True) ||
            up.ValueKind == JsonValueKind.False,
            "Missing/invalid 'grid.yAxisUpwards'");

        // ---- cells ----
        Require(root.TryGetProperty("cells", out var cells) && cells.ValueKind == JsonValueKind.Array,
            "Missing 'cells' array");
        Require(cells.GetArrayLength() == cols * rows,
            $"cells length {cells.GetArrayLength()} != cols*rows {cols * rows}");

        var allowedStates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Empty", "Blocked", "StackAvailable"
        };

        var i = 0;
        foreach (var cell in cells.EnumerateArray())
        {
            Require(cell.TryGetProperty("x", out var cx) && cx.ValueKind == JsonValueKind.Number,
                $"Cell[{i}] missing 'x'");
            Require(cell.TryGetProperty("y", out var cy) && cy.ValueKind == JsonValueKind.Number,
                $"Cell[{i}] missing 'y'");
            var x = cx.GetInt32();
            var y = cy.GetInt32();
            Require(x >= 0 && x < cols, $"Cell[{i}] x out of range: {x}");
            Require(y >= 0 && y < rows, $"Cell[{i}] y out of range: {y}");

            Require(cell.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String,
                $"Cell[{i}] missing 'state'");
            var state = st.GetString() ?? "";
            Require(allowedStates.Contains(state), $"Cell[{i}] invalid state: {state}");

            // stack is required for StackAvailable (by your generator) but optional for Empty/Blocked
            if (state.Equals("StackAvailable", StringComparison.OrdinalIgnoreCase))
            {
                Require(cell.TryGetProperty("stack", out var stack) && stack.ValueKind == JsonValueKind.Object,
                    $"Cell[{i}] StackAvailable but missing 'stack'");

                Require(stack.TryGetProperty("dimXmm", out var dx) && dx.ValueKind == JsonValueKind.Number,
                    $"Cell[{i}] missing 'stack.dimXmm'");
                Require(stack.TryGetProperty("dimYmm", out var dy) && dy.ValueKind == JsonValueKind.Number,
                    $"Cell[{i}] missing 'stack.dimYmm'");

                // jitter bounds
                Require(stack.TryGetProperty("offsetXmm", out var ofx) && ofx.ValueKind == JsonValueKind.Number,
                    $"Cell[{i}] missing 'offsetXmm'");
                Require(stack.TryGetProperty("offsetYmm", out var ofy) && ofy.ValueKind == JsonValueKind.Number,
                    $"Cell[{i}] missing 'offsetYmm'");
                Require(stack.TryGetProperty("rotationDeg", out var rot) && rot.ValueKind == JsonValueKind.Number,
                    $"Cell[{i}] missing 'rotationDeg'");

                var offx = ofx.GetDouble();
                var offy = ofy.GetDouble();
                var rdeg = rot.GetDouble();

                Require(Math.Abs(offx) <= maxOffsetMm + 1e-9, $"Cell[{i}] offsetXmm {offx} exceeds ±{maxOffsetMm}");
                Require(Math.Abs(offy) <= maxOffsetMm + 1e-9, $"Cell[{i}] offsetYmm {offy} exceeds ±{maxOffsetMm}");
                Require(Math.Abs(rdeg) <= maxRotationDeg + 1e-9,
                    $"Cell[{i}] rotationDeg {rdeg} exceeds ±{maxRotationDeg}");
            }

            i++;
        }

        // ---- change & index ----
        Require(root.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.Object,
            "Missing 'change' object");
        Require(
            root.TryGetProperty("index", out var index) && index.ValueKind == JsonValueKind.Number &&
            index.GetInt32() >= 0,
            "Missing/invalid 'index'");

        Console.WriteLine($"[OK] {Path.GetFileName(path)} → valid snapshot with {cols}x{rows} cells.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
