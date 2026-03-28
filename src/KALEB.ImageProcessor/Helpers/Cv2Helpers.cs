using KALEB.Contracts;
using KALEB.Workspace;

using OpenCvSharp;

namespace KALEB.ImageProcessor;

public static class Cv2Helpers
{
    public static void SaveToImages(this Mat mat, string fileName)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Images");
        Directory.CreateDirectory(folder);

        Cv2.ImWrite(Path.Combine(folder, fileName), mat);
    }

    public static Mat DecodePng(byte[] pngBytes, bool color = false)
    {
        if (color)
        {
            return Cv2.ImDecode(pngBytes, ImreadModes.Color);
        }

        return Cv2.ImDecode(pngBytes, ImreadModes.Grayscale);
    }


    public static byte[] EncodePng(Mat matImg)
    {
        if (matImg == null || matImg.Empty())
            throw new ArgumentException("Image is null or empty.", nameof(matImg));

        if (!Cv2.ImEncode(".png", matImg, out var pngBytes))
            throw new InvalidOperationException("Failed to encode image as PNG.");

        return pngBytes;
    }

    public static Mat CreateComplexKernelFromStackInfo(WorkspaceModel workspace)
    {


        return null;
    }

    public static Mat CreateKernel(double? startRotationDeg, double stackDimensionX , double stackDimensionY)
    {
        var lugAdditionToX = 15;
        var toolWidth = 5;
        var safetyMargin = 10;
        double kernelWidth = stackDimensionX + lugAdditionToX + toolWidth + safetyMargin;
        double kernelHeight = stackDimensionY +toolWidth + safetyMargin;

        bool isRot90 = false;
        if (startRotationDeg is { } deg)
        {
            deg = NormalizeDeg180(deg);           // [-180, 180)
            isRot90 = Math.Abs(deg) > 45 && Math.Abs(deg) < 135;
        }

        if (isRot90)
            (kernelWidth, kernelHeight) = (kernelHeight, kernelWidth); // swap dimensions

        // OpenCV needs integer kernel size >= 1
        int kernelWidthRounded = Math.Max(1, (int)Math.Ceiling(kernelWidth));
        int kernelHeightRounded = Math.Max(1, (int)Math.Ceiling(kernelHeight));

        if (kernelWidthRounded % 2 == 0) kernelWidthRounded++;
        if (kernelHeightRounded % 2 == 0) kernelHeightRounded++;

        //var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(kernelHeightRounded, kernelWidthRounded));
        var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(152, 152));
        return kernel;
    }



    private static double NormalizeDeg180(double deg)
    {
        deg %= 360.0;
        if (deg >= 180.0) deg -= 360.0;
        if (deg < -180.0) deg += 360.0;
        return deg;
    }

    public static Point2f[] QuadFToCvPoints(QuadF q) => new[]
    {
        new Point2f(q.TLx, q.TLy),
        new Point2f(q.TRx, q.TRy),
        new Point2f(q.BRx, q.BRy),
        new Point2f(q.BLx, q.BLy),
    };


}
