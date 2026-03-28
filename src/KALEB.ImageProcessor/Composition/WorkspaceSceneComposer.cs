using KALEB.Contracts;
using OpenCvSharp;

namespace KALEB.ImageProcessor;

public class WorkspaceSceneComposer
{
    public Mat ComposeWorkspaceScene(
        RectangleI workspaceDimensions,
        RectangleI chuteDimensions,
        Scalar backgroundColor,
        Scalar foregroundColor,
        Mat cameraImage,
        QuadF cameraImageRegion)
    {
        var img = BuildEmptyWorkspace(workspaceDimensions.Width, workspaceDimensions.Height, backgroundColor);
        DrawRectangle(img, chuteDimensions, foregroundColor);


        Point2f[] destinationPoints = Cv2Helpers.QuadFToCvPoints(cameraImageRegion);


        // Configurable threshold for removing small white blobs from the camera image (in pixels)
        const double SmallBlobAreaThreshold = 100.0;

        PlaceCameraImageOnWorkspace(img, cameraImage, destinationPoints, SmallBlobAreaThreshold);
        //Cv2.ImWrite(@"C:\Users\jakope\RiderProjects\KALEB\KALEB\src\KALEB.Workspace\bin\Debug\net8.0\TestBilder\workspace.png", img);
        return img;
    }

    private static Mat BuildEmptyWorkspace(int dimx, int dimy, Scalar color)
    {
        var img = new Mat(dimy, dimx, MatType.CV_8UC3, color);
        return img;
    }

    private static void DrawRectangle(Mat img, RectangleI rectangle, Scalar color)
    {
        img[new Rect(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height )].SetTo(color);
    }

    private static void PlaceCameraImageOnWorkspace(Mat img, Mat cameraImage, RectangleI cameraImageRegion, double maxBlobArea)
    {
        // Pre-clean small white blobs before further processing
        RemoveSmallWhiteBlobs(cameraImage, maxBlobArea);

        var requested = new Rect(
            cameraImageRegion.X,
            cameraImageRegion.Y,
            cameraImageRegion.Width,
            cameraImageRegion.Height);

        var bounds = new Rect(0, 0, img.Width, img.Height);

        var roi = requested & bounds;

        if (roi.Width <= 0 || roi.Height <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(cameraImageRegion),
                $"Camera ROI {requested} is outside workspace bounds {bounds}.");

        using var resized = new Mat();
        Cv2.Resize(cameraImage, resized, new Size(roi.Width, roi.Height));

        using var resizedBgr = new Mat();
        Cv2.CvtColor(resized, resizedBgr, ColorConversionCodes.GRAY2BGR);

        resizedBgr.CopyTo(img[roi]);

    }

    private static void PlaceCameraImageOnWorkspace(Mat img, Mat cameraImage, Point2f[] destinationPoints, double maxBlobArea)
    {
        // Pre-clean small white blobs before further processing
        RemoveSmallWhiteBlobs(cameraImage, maxBlobArea);

        Point2f[] sourcePoints = new Point2f[]
        {
            new Point2f(0, 0),
            new Point2f(cameraImage.Width, 0),
            new Point2f(cameraImage.Width, cameraImage.Height),
            new Point2f(0, cameraImage.Height)
        };

        // Berechne die Transformationsmatrix
        using var matrix = Cv2.GetPerspectiveTransform(sourcePoints, destinationPoints);

        // Wir wandeln das Graustufenbild (falls nötig) in BGR um
        using var cameraImageBgr = new Mat();
        if (cameraImage.Channels() == 1)
            Cv2.CvtColor(cameraImage, cameraImageBgr, ColorConversionCodes.GRAY2BGR);
        else
            cameraImage.CopyTo(cameraImageBgr);

        // "Warp" das Bild direkt an die Zielposition im Workspace
        // Wir nutzen das vorhandene 'img' als Ziel.
        Cv2.WarpPerspective(cameraImageBgr, img, matrix, img.Size(), InterpolationFlags.Linear, BorderTypes.Transparent);


        //DrawWalls around workspace
        int thickness = 2;
        Scalar color = Scalar.White;
        Cv2.Rectangle(img, new Rect(0, 0, img.Width, img.Height), color, thickness, LineTypes.Link8);
    }

    // Removes small connected white blobs (area <= maxBlobArea) by painting them black in-place
    private static void RemoveSmallWhiteBlobs(Mat img, double maxBlobArea)
    {
        if (img == null) throw new ArgumentNullException(nameof(img));
        if (maxBlobArea <= 0) return; // Nothing to remove

        using var gray = new Mat();
        if (img.Channels() == 1)
            img.CopyTo(gray);
        else
            Cv2.CvtColor(img, gray, ColorConversionCodes.BGR2GRAY);

        // Threshold to isolate white regions. Using a high threshold to capture only bright whites.
        using var binary = new Mat();
        Cv2.Threshold(gray, binary, 200, 255, ThresholdTypes.Binary);

        // Find contours (connected white components)
        Cv2.FindContours(binary, out var contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        if (contours == null || contours.Length == 0) return;

        // Create a mask for small blobs
        using var smallBlobsMask = new Mat(img.Size(), MatType.CV_8UC1, Scalar.Black);
        foreach (var contour in contours)
        {
            double area = Cv2.ContourArea(contour);
            if (area <= maxBlobArea)
            {
                Cv2.DrawContours(smallBlobsMask, new[] { contour }, -1, Scalar.White, -1, LineTypes.Link8);
            }
        }

        // Paint small blobs black in the original image
        if (Cv2.CountNonZero(smallBlobsMask) > 0)
        {
            if (img.Channels() == 1)
            {
                img.SetTo(new Scalar(0), smallBlobsMask);
            }
            else
            {
                img.SetTo(new Scalar(0, 0, 0), smallBlobsMask);
            }
        }
    }



}
