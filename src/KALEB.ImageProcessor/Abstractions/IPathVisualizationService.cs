using KALEB.Contracts;
using OpenCvSharp;

namespace KALEB.ImageProcessor;

public interface IPathVisualizationService
{
    public void AddPathWithSegmentLegend(
        Mat img,
        IReadOnlyList<PointI2> path,
        IReadOnlyList<(PointI2 Start, PointI2 End)> segments,
        float scalingFactor,
        Scalar baseColor);
}
