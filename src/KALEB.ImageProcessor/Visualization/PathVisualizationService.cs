using OpenCvSharp;
using KALEB.Contracts;

namespace KALEB.ImageProcessor;

public class PathVisualizationService : IPathVisualizationService
{


     public void AddPathWithSegmentLegend(
        Mat img,
        IReadOnlyList<PointI2> path,
        IReadOnlyList<(PointI2 Start, PointI2 End)> segments,
        float scalingFactor,
        Scalar baseColor)
    {
        if (img.Empty()) throw new ArgumentException("Image is empty.", nameof(img));
        if (path is null || path.Count == 0) return;

        // If grayscale, just use white for everything
        if (img.Channels() == 1)
            baseColor = Scalar.White;

        // Segment colors
        // (B, G, R)
        var palette = img.Channels() == 1
            ? new[] { Scalar.White, Scalar.White }
            : new[]
            {
                new Scalar(0, 0, 255), // red (for x-axis)
                new Scalar(0, 255, 0), // green (for y-axis)
                new Scalar(255, 0, 0) // blue (for circles)
            };

        var thickness = Math.Max(1, (int)Math.Round(2 * scalingFactor));

        // 1) draw segments in alternating colors
        // NOTE: your path points are already in image coords, so we do NOT scale them here.
        foreach (var (s, e) in segments)
        {
            var c = palette[0];
            if (s.X == e.X)
            {
                c = palette[1];
            }

            var p1 = new Point(s.X, s.Y);
            var p2 = new Point(e.X, e.Y);

            Cv2.Line(img, p1, p2, c, thickness, LineTypes.AntiAlias);
        }

        // Optional: draw start/end markers (uses baseColor or first palette)
        Cv2.Circle(img, new Point(path[0].X, path[0].Y), Math.Max(4, (int)Math.Round(4 * scalingFactor)),
            palette[2], -1);
        Cv2.Circle(img, new Point(path[^1].X, path[^1].Y), Math.Max(4, (int)Math.Round(4 * scalingFactor)),
            palette[2], -1);

        // 2) Build and draw legend in top-left
        DrawLegendTopLeft(img, segments, scalingFactor, palette);
    }

    private static void DrawLegendTopLeft(
        Mat img,
        IReadOnlyList<(PointI2 Start, PointI2 End)> segments,
        float scalingFactor,
        Scalar[] palette)
    {
        const HersheyFonts font = HersheyFonts.HersheySimplex;

        // Scale text a bit with scalingFactor (tune to taste)
        var fontScale = Clamp(0.35 + 0.25 * scalingFactor, 0.35, 1.1);
        var thickness = Math.Max(1, (int)Math.Round(1 * scalingFactor));

        var margin = Math.Max(8, (int)Math.Round(10 * scalingFactor));
        var lineGap = Math.Max(6, (int)Math.Round(8 * scalingFactor));

        // Title
        var title = "Path Segments";

        // Measure title
        var titleSize = Cv2.GetTextSize(title, font, fontScale, thickness, out var titleBaseline);
        var y = margin + titleSize.Height;

        // Draw a translucent-ish background box (simple solid box)
        // First compute box height based on number of lines
        var lineSize = Cv2.GetTextSize("0: 0000mm", font, fontScale, thickness, out _);
        var boxW = Math.Max(titleSize.Width, lineSize.Width) + margin * 2;
        var boxH = (titleSize.Height + titleBaseline)
                   + lineGap
                   + segments.Count * (lineSize.Height + lineGap)
                   + margin;

        // Draw background for readability
        var bgColor = img.Channels() == 1
            ? new Scalar(0)
            : new Scalar(220, 220, 220);

        var borderColor = img.Channels() == 1
            ? new Scalar(80)                // dark gray in grayscale
            : new Scalar(80, 80, 80);        // dark gray in BGR

        var bgRect = new Rect(
            0,
            0,
            Math.Min(boxW, img.Cols),
            Math.Min(boxH, img.Rows));


        img[bgRect].SetTo(bgColor);


        var borderThickness = Math.Max(1, (int)Math.Round(2 * scalingFactor));
        Cv2.Rectangle(
            img,
            bgRect,
            borderColor,
            borderThickness,
            LineTypes.AntiAlias);

        // Title text (white)
        var titleColor = img.Channels() == 1 ? Scalar.White : new Scalar(240, 240, 240);
        PutTextWithShadow(img, title, new Point(margin, y), titleColor, font, fontScale, thickness);

        y += lineGap + lineSize.Height;

        // Lines: "1: 630mm" etc, in segment color
        for (int i = 0; i < segments.Count; i++)
        {
            var (s, e) = segments[i];

            var lenPx = DistancePx(s, e);
            var lenMm = lenPx / scalingFactor;
            var text = $"{i + 1}: {lenMm:0}mm";

            var color = img.Channels() == 1 ? Scalar.White : palette[i % palette.Length];
            PutTextWithShadow(img, text, new Point(margin, y), color, font, fontScale, thickness);

            y += lineGap + lineSize.Height;
            if (y > img.Rows - margin) break; // avoid drawing outside
        }
    }

    private static double DistancePx(PointI2 a, PointI2 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static void PutTextWithShadow(Mat img, string text, Point origin, Scalar color,
        HersheyFonts font, double fontScale, int thickness)
    {
        // Shadow
        Cv2.PutText(img, text, new Point(origin.X + 1, origin.Y + 1), font, fontScale,
            img.Channels() == 1 ? new Scalar(0) : Scalar.Black, thickness + 1, LineTypes.AntiAlias);

        // Text
        Cv2.PutText(img, text, origin, font, fontScale, color, thickness, LineTypes.AntiAlias);
    }

    private static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));


}
