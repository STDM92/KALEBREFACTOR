// FILE: WidenObjects.cs

using KALEB.Contracts;
using KALEB.Workspace;

namespace KALEB.Pathfinding;

/// <summary>
///     Tools to widen obstacles in a GridMap using physical (mm) geometry.
/// </summary>
public static class WidenObjects
{
    // ---------------------------
    // 1) RECOMMENDED: widen by object rectangles (half-size + extra)
    // ---------------------------

    /// <summary>
    ///     Marks cells as Blocked if their cell center lies inside any inflated object rectangle.
    ///     Each rectangle is inflated by half its size (covering the object) PLUS extraMm on each side.
    ///     That yields half-extents: hx' = DimX/2 + extraMm, hy' = DimY/2 + extraMm.
    ///     Notes:
    ///     - Uses a fast center-point-in-OBB test for each cell within the rect's AABB;
    ///     this is usually sufficient and conservative if extraMm >= 2..5 mm.
    ///     - Needs cell size in mm to map cell centers correctly.
    ///     - Existing blocked cells are preserved.
    /// </summary>
    public static GridMap InflateByRectangles(
        GridMap src,
        IEnumerable<StackRectMm> rects,
        double extraMm,
        double cellXmm,
        double cellYmm,
        bool keepExistingBlocked = true,
        IReadOnlyCollection<PointI2>? keepClear = null)
    {
        if (cellXmm <= 0 || cellYmm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellXmm));
        }

        var cols = src.Cols;
        var rows = src.Rows;
        var dst = src.Clone();

        var keep = keepClear is null ? null : new HashSet<PointI2>(keepClear);

        foreach (var r in rects)
        {
            // half extents including 5mm margin (extraMm)
            var hx = r.DimXMm * 0.5 + extraMm;
            var hy = r.DimYMm * 0.5 + extraMm;

            // precompute rotation
            var th = r.RotationDeg * Math.PI / 180.0;
            double c = Math.Cos(th), s = Math.Sin(th);

            // AABB in mm around the inflated OBB (tight for a rotated rect)
            var ex = Math.Abs(c) * hx + Math.Abs(s) * hy;
            var ey = Math.Abs(s) * hx + Math.Abs(c) * hy;

            double minxMm = r.CxMm - ex, maxxMm = r.CxMm + ex;
            double minyMm = r.CyMm - ey, maxyMm = r.CyMm + ey;

            // Convert that mm-AABB to cell index bounds
            var ix0 = Math.Max(0, (int)Math.Floor(minxMm / cellXmm));
            var ix1 = Math.Min(cols - 1, (int)Math.Floor(maxxMm / cellXmm));
            var iy0 = Math.Max(0, (int)Math.Floor(minyMm / cellYmm));
            var iy1 = Math.Min(rows - 1, (int)Math.Floor(maxyMm / cellYmm));

            // Sweep candidate cells; test cell-center against inflated OBB
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                var p = new PointI2(x, y);
                if (keep is not null && keep.Contains(p))
                {
                    continue;
                }

                if (keepExistingBlocked && dst[p] == GridCellState.Blocked)
                {
                    continue; // already blocked; keep as-is
                }

                // cell center in mm
                var cx = (x + 0.5) * cellXmm;
                var cy = (y + 0.5) * cellYmm;

                // translate to rect center, then rotate by -theta into rect-local frame
                var dx = cx - r.CxMm;
                var dy = cy - r.CyMm;
                var lx = c * dx + s * dy; // local x
                var ly = -s * dx + c * dy; // local y

                if (Math.Abs(lx) <= hx + 1e-9 && Math.Abs(ly) <= hy + 1e-9)
                {
                    dst.SetBlocked(p);
                }
            }
        }

        return dst;
    }

    // ---------------------------
    // 2) FALLBACK: mm dilation kernel on a binary grid (no rectangle info)
    // ---------------------------

    /// <summary>
    ///     Euclidean dilation of Blocked / StackAvailable by given radii (mm).
    ///     Use this when you only have a binary occupancy grid (e.g., loaded from PPM).
    /// </summary>
    public static GridMap InflateMm(
        GridMap src,
        double blockedInflateMm,
        double stackInflateMm,
        double cellXmm,
        double cellYmm,
        bool ensureAtLeastOneCell = true,
        IReadOnlyCollection<PointI2>? keepClear = null)
    {
        if (cellXmm <= 0 || cellYmm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellXmm));
        }

        var cols = src.Cols;
        var rows = src.Rows;
        var dst = src.Clone();

        var keep = keepClear is null ? null : new HashSet<PointI2>(keepClear);

        var kBlocked = BuildMmKernel(blockedInflateMm, cellXmm, cellYmm, ensureAtLeastOneCell);
        var kStack = BuildMmKernel(stackInflateMm, cellXmm, cellYmm, ensureAtLeastOneCell);

        var seedsBlocked = new List<PointI2>();
        var seedsStack = new List<PointI2>();
        for (var y = 0; y < rows; y++)
        for (var x = 0; x < cols; x++)
        {
            var p = new PointI2(x, y);
            var s = src[p];
            if (s == GridCellState.Blocked)
            {
                seedsBlocked.Add(p);
            }
            else if (s == GridCellState.StackAvailable)
            {
                seedsStack.Add(p);
            }
        }

        foreach (var seed in seedsBlocked)
        {
            ApplyKernel(dst, seed, kBlocked, keep);
        }

        foreach (var seed in seedsStack)
        {
            ApplyKernel(dst, seed, kStack, keep);
        }

        return dst;
    }

    private static List<(int dx, int dy)> BuildMmKernel(double radiusMm, double cellXmm, double cellYmm,
        bool ensureAtLeastOneCell)
    {
        var kernel = new List<(int dx, int dy)>(32) { (0, 0) };
        if (radiusMm <= 0)
        {
            return kernel;
        }

        var rx = (int)Math.Ceiling(radiusMm / cellXmm);
        var ry = (int)Math.Ceiling(radiusMm / cellYmm);
        var r2 = radiusMm * radiusMm;

        for (var dy = -ry; dy <= ry; dy++)
        {
            var dy2 = dy * cellYmm * (dy * cellYmm);
            for (var dx = -rx; dx <= rx; dx++)
            {
                if (dx == 0 && dy == 0)
                {
                    continue;
                }

                var dx2 = dx * cellXmm * (dx * cellXmm);
                if (dx2 + dy2 <= r2 + 1e-9)
                {
                    kernel.Add((dx, dy));
                }
            }
        }

        if (ensureAtLeastOneCell && kernel.Count == 1)
        {
            kernel.AddRange(new[] { (-1, 0), (1, 0), (0, -1), (0, 1) });
        }

        return kernel;
    }

    private static void ApplyKernel(GridMap dst, PointI2 seed, List<(int dx, int dy)> kernel, HashSet<PointI2>? keep)
    {
        foreach (var (dx, dy) in kernel)
        {
            int nx = seed.X + dx, ny = seed.Y + dy;
            if (!dst.InBounds(nx, ny))
            {
                continue;
            }

            var p = new PointI2(nx, ny);
            if (keep is not null && keep.Contains(p))
            {
                continue;
            }

            dst.SetBlocked(p);
        }
    }

    /// <summary>
    ///     Rectangle definition in millimeters, used for precise widening:
    ///     center (Cx,Cy), size (DimX,DimY), rotation (deg, CCW, Y up in mm space).
    /// </summary>
    public readonly record struct StackRectMm(
        double CxMm,
        double CyMm,
        double DimXMm,
        double DimYMm,
        double RotationDeg
    );
}
