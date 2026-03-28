using System.Diagnostics;

using OpenCvSharp;
using KALEB.Contracts;
using KALEB.PLC_TCP_Communication;
using KALEB.Workspace;
using Microsoft.Extensions.Options;

namespace KALEB.ImageProcessor;
using NLog;


public readonly record struct StackInfo(int StackId, PointI2 Center, double DistanceToGoal, OpenCvSharp.Rect Bounds, int Area, string Status);






public sealed class StackImageProcessor : IStackImageProcessor
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
    private readonly PlcReceiveData _plcRecv;

    //====== Options ======
    private readonly CostMapOptions _costMapOptions;
    private readonly WorkspaceCompositionOptions _workspaceCompositionOptions;


    public StackImageProcessor(IPlcComService plcComService, IOptions<CostMapOptions>? options = null)
    {
        _plcRecv = plcComService.ReceiveData;
        // Options sind optional für Tests ohne DI; Default greift dann
        _costMapOptions = options?.Value ?? new CostMapOptions();
    }


    public void DeleteStackFromImage(Mat img, PointI2 p, int searchRadius = 5, byte whiteThreshold = 150)
    {

        if (img.Empty())
            throw new ArgumentException("Image is empty.", nameof(img));

        EnsureSupported(img);

        var seed = FindWhiteSeed(img, p, searchRadius, whiteThreshold);
        if (seed is null)
            return; // nothing to do

        var s = seed.Value;

        using var mask = new Mat(img.Rows + 2, img.Cols + 2, MatType.CV_8UC1, Scalar.All(0));

        // Paint region black (background)
        Scalar newVal = img.Channels() == 1
            ? new Scalar(0)
            : new Scalar(0, 0, 0);

        Cv2.FloodFill(
            image: img,
            mask: mask,
            seedPoint: new OpenCvSharp.Point(s.X, s.Y),
            newVal: newVal,
            rect: out _,
            loDiff: new Scalar(0),
            upDiff: new Scalar(0),
            flags: FloodFillFlags.Link4
        );
    }

    public (bool[,] occupancyGrid, float[,] costMap, byte[] workSceneImg, byte[] newRawImage)
        CreateGridAndCostMap(
            float scalingFactor,
            WorkspaceModel workspace,
            PointI2 startStack,
            int selectedStackId)
    {

        var kernel = CreateKernelFromStackId(selectedStackId, workspace);



        var cameraMat = Cv2Helpers.DecodePng(workspace.Picture.ImageBytes);

        if (cameraMat.Empty())
            throw new ArgumentException("Image is empty.", nameof(cameraMat));
        if (kernel.Empty())
            throw new ArgumentException("Kernel is empty.", nameof(kernel));

        //Build workspace scene

        var workspaceSceneComposer = new WorkspaceSceneComposer();
        var workspaceDimensions = workspace.WorkspaceDimensions;
        var chuteDimensions = workspace.ChuteDimensions;
        Scalar backgroundColor = Scalar.White;
        Scalar foregroundColor = Scalar.Black;
        var cameraImagePosition = workspace.Picture?.CameraRoi ?? throw new InvalidOperationException("Workspace.Picture is missing (no image/ROI in snapshot).");

        Mat cameraMatCopy = cameraMat.Clone();

        Mat openingKernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(2, 2));

        Cv2.Erode(cameraMatCopy, cameraMatCopy, openingKernel);
        Cv2.Dilate(cameraMatCopy, cameraMatCopy, openingKernel);

        Cv2.Erode(cameraMat, cameraMat, openingKernel);
        Cv2.Dilate(cameraMat, cameraMat, openingKernel);

        Point2f[] destinationPoints = Cv2Helpers.QuadFToCvPoints(workspace.Picture.CameraRoi);
        var cameraCoordinates = WorkspaceToCameraPoint(startStack, cameraMatCopy, destinationPoints);
        DeleteStackFromImage(cameraMatCopy, cameraCoordinates, 5, 200);
        var newRawImage = Cv2Helpers.EncodePng(cameraMatCopy);

        Mat workspaceScene = workspaceSceneComposer.ComposeWorkspaceScene(
            workspaceDimensions: workspaceDimensions,
            chuteDimensions: chuteDimensions,
            backgroundColor: backgroundColor,
            foregroundColor: foregroundColor,
            cameraImage: cameraMatCopy,
            cameraImageRegion: cameraImagePosition );

        Mat workspaceSceneAllStacks = workspaceSceneComposer.ComposeWorkspaceScene(
            workspaceDimensions: workspaceDimensions,
            chuteDimensions: chuteDimensions,
            backgroundColor: backgroundColor,
            foregroundColor: foregroundColor,
            cameraImage: cameraMat,
            cameraImageRegion: cameraImagePosition );

        if (_plcRecv.SlipsheetClampsActive && workspace.SlipsheetClamps != null)
        {
            foreach (var clamp in workspace.SlipsheetClamps)
            {
                // Remember to flip the coordinates! Physical (X,Y) -> OpenCV (Y,X)
                var rect = new OpenCvSharp.Rect(
                    clamp.Y,
                    clamp.X,
                    clamp.Width,
                    clamp.Height);

                // Draw solid black rectangles on both scenes
                Cv2.Rectangle(workspaceScene, rect, Scalar.White, -1);
                Cv2.Rectangle(workspaceSceneAllStacks, rect, Scalar.White, -1);
            }
        }


        Cv2.Threshold(
            src:workspaceScene,
            dst:workspaceScene,
            thresh:0,
            maxval:255,
            type:ThresholdTypes.Binary);



        Cv2.Threshold(workspaceSceneAllStacks, workspaceSceneAllStacks, 128, 255, ThresholdTypes.Binary);
        Mat coloredScene = workspaceSceneAllStacks.Clone();
        var searchRadius = Math.Max(1, (int)Math.Round(50 * scalingFactor));
        ColorStacksByStatus(coloredScene, workspace, searchRadius: searchRadius, whiteThreshold: 200,
            imageScale: scalingFactor, fontScale: 1.5);

        var coloredScenePng = Cv2Helpers.EncodePng(coloredScene);


        //Scale Image

        Cv2.Resize(
            src:workspaceScene,
            dst:workspaceScene,
            dsize:new OpenCvSharp.Size(),
            fx:scalingFactor,
            fy:scalingFactor,
            interpolation:InterpolationFlags.Area);


        Cv2.Threshold(
            src:workspaceScene,
            dst:workspaceScene,
            thresh:0,
            maxval:255,
            type:ThresholdTypes.Binary);

        //Scale Kernel

        Cv2.Resize(
            src:kernel,
            dst:kernel,
            dsize:new OpenCvSharp.Size(),
            fx:scalingFactor,
            fy:scalingFactor,
            interpolation:InterpolationFlags.Area);
        Cv2.Threshold(
            src:kernel,
            dst:kernel,
            thresh:0,
            maxval:255,
            type:ThresholdTypes.Binary);

        //Define Kernel Center for Inflation
        var kernelWidth = kernel.Cols;
        var kernelHeight = kernel.Rows;
        var kernelCenter = new OpenCvSharp.Point(kernelWidth / 2, kernelHeight / 2);

        // In-place dilate: white regions grow
        var workspaceSceneInflated = workspaceScene.Clone();


        Cv2.Dilate(src: workspaceSceneInflated, dst: workspaceSceneInflated, kernel, anchor: kernelCenter, iterations: 1);



        //Create Occupancy Grid
        var rows = workspaceSceneInflated.Rows;
        var cols = workspaceSceneInflated.Cols;
        var occupancy = new bool[rows, cols];

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                byte v = workspaceSceneInflated.At<byte>(y, x);
                occupancy[y, x] = v > 0; // or == 255, depending on how strict you want it
            }
        }

        //Create Cost Map
        var costMap = new float[rows, cols];
        const float baseCost = 1.0f;

        // Risk-Mapping: 1 -> starke Wandmeidung, 10 -> keine weichen Zusatzkosten
        int riskCfg = _costMapOptions?.Risk ?? 5;
        riskCfg = Math.Clamp(riskCfg, 1, 10);
        // alpha: 1 bei Risk=1, 0 bei Risk=10
        float alpha = (10 - riskCfg) / 9f;
        // niedrige Risiken stärker gewichten
        alpha = MathF.Pow(alpha, 1.4f);

        const float softRadiusPxLowRisk = 20.0f;   // bei scalingFactor=1
        const float maxExtraCostLowRisk = 15.0f;    // Zusatzkosten direkt an der Wand

        float softRadius = softRadiusPxLowRisk * scalingFactor * alpha;
        float maxExtraCost = maxExtraCostLowRisk * alpha;

        // Wenn weiche Kosten deaktiviert sind, setze überall baseCost (außer Hindernisse)
        if (softRadius <= 0f || maxExtraCost <= 0f)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    if (workspaceSceneInflated.At<byte>(y, x) > 0)
                    {
                        costMap[y, x] = float.PositiveInfinity;
                    }
                    else
                    {
                        costMap[y, x] = baseCost;
                    }
                }
            }

            return (occupancy, costMap, coloredScenePng, newRawImage);
        }

        // OpenCV Robustheit: Falls bereits 1-Kanal, nicht nach BGR2GRAY konvertieren
        using var distanceTransformInput = workspaceSceneInflated.Channels() == 1
            ? workspaceSceneInflated.Clone()
            : new Mat();
        if (workspaceSceneInflated.Channels() != 1)
        {
            Cv2.CvtColor(workspaceSceneInflated, distanceTransformInput, ColorConversionCodes.BGR2GRAY);
        }

        Cv2.Threshold(distanceTransformInput, distanceTransformInput, 128, 255, ThresholdTypes.BinaryInv);

        using Mat distance = new Mat();
        Cv2.DistanceTransform(distanceTransformInput, distance, DistanceTypes.L2, DistanceTransformMasks.Precise);

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                // If inside inflated obstacle → "infinite" cost
                if (workspaceSceneInflated.At<byte>(y, x) > 0)
                {
                    costMap[y, x] = float.PositiveInfinity;
                    continue;
                }

                float distanceToObstacle = distance.At<float>(y, x);

                if (distanceToObstacle <= softRadius)
                {
                    // t is the factor on how to apply extra costs, 1 near obstacle(maxExtraCost), 0 at softRadius
                    float t = (softRadius - distanceToObstacle) / softRadius;
                    costMap[y, x] = baseCost + maxExtraCost * t;
                }
                else
                {
                    // far away → base cost
                    costMap[y, x] = baseCost;
                }
            }



        }


        //Console.WriteLine($"Creating Occupancy Grid and Costmap took {stopwatch.ElapsedMilliseconds}ms");

        return (occupancy, costMap, coloredScenePng, newRawImage);

    }

    public byte[] CreateColoredWorkspaceScene(
        float scalingFactor,
        WorkspaceModel workspace)
    {
        // Build workspace scene without deleting any stack
        var cameraMat = Cv2Helpers.DecodePng(workspace.Picture.ImageBytes);
        if (cameraMat.Empty())
            throw new ArgumentException("Image is empty.", nameof(cameraMat));

        var workspaceSceneComposer = new WorkspaceSceneComposer();
        var workspaceDimensions = workspace.WorkspaceDimensions;
        var chuteDimensions = workspace.ChuteDimensions;
        Scalar backgroundColor = Scalar.White;
        Scalar foregroundColor = Scalar.Black;
        var cameraImagePosition = workspace.Picture?.CameraRoi
                                   ?? throw new InvalidOperationException("Workspace.Picture is missing (no image/ROI in snapshot).");

        Mat workspaceScene = workspaceSceneComposer.ComposeWorkspaceScene(
            workspaceDimensions: workspaceDimensions,
            chuteDimensions: chuteDimensions,
            backgroundColor: backgroundColor,
            foregroundColor: foregroundColor,
            cameraImage: cameraMat,
            cameraImageRegion: cameraImagePosition);

        Cv2.Threshold(
            src: workspaceScene,
            dst: workspaceScene,
            thresh: 0,
            maxval: 255,
            type: ThresholdTypes.Binary);

        Mat coloredScene = workspaceScene.Clone();
        var searchRadius = Math.Max(1, (int)Math.Round(50 * scalingFactor));
        ColorStacksByStatus(coloredScene, workspace, searchRadius: searchRadius, whiteThreshold: 200,
            imageScale: scalingFactor, fontScale: 1.5);

        var coloredScenePng = Cv2Helpers.EncodePng(coloredScene);
        //Cv2.ImWrite(@"C:\Users\jakope\Desktop\debug\workspaceSceneColored.png", coloredScene);
        return coloredScenePng;
    }






    // Takes list of stacks and colors them based on their status.

    public byte[] ColorStacksByStatus(
        Mat img,
        WorkspaceModel workspace,
        int searchRadius = 50,
        byte whiteThreshold = 200,
        double imageScale = 1,
        double fontScale = 1)
    {
        if (img.Empty())
            throw new ArgumentException("Image is empty.", nameof(img));

        // Ensure we work on a 3-channel image once, not per stack

        Mat work;

        if (img.Channels() == 1)
        {
            work = new Mat();
            Cv2.CvtColor(img, work, ColorConversionCodes.GRAY2BGR);
        }
        else
        {
            EnsureSupported(img);
            work = img;
        }

        // 1) ROI aus Workspace holen und validieren
        var picture = workspace.Picture;
        if (picture is null)
        {
            // Kein Bild -> nichts einfärben, aber wie bisher PNG erzeugen
            var outMatNoRoi = work;
            if (Math.Abs(imageScale - 1.0) > 1e-9)
            {
                outMatNoRoi = new Mat();
                Cv2.Resize(work, outMatNoRoi, new OpenCvSharp.Size(), imageScale, imageScale, InterpolationFlags.Area);
            }
            var pngNoRoi = Cv2Helpers.EncodePng(outMatNoRoi);
            if (!ReferenceEquals(outMatNoRoi, work)) outMatNoRoi.Dispose();
            if (!ReferenceEquals(work, img)) work.Dispose();
            return pngNoRoi;
        }

        var roiQuad = picture.CameraRoi; // TL,TR,BR,BL
        // Auf leere/ungültige ROI prüfen (Breite/Höhe ~0)
        var roiPoly = new[]
        {
            new OpenCvSharp.Point((int)Math.Round(roiQuad.TLx), (int)Math.Round(roiQuad.TLy)),
            new OpenCvSharp.Point((int)Math.Round(roiQuad.TRx), (int)Math.Round(roiQuad.TRy)),
            new OpenCvSharp.Point((int)Math.Round(roiQuad.BRx), (int)Math.Round(roiQuad.BRy)),
            new OpenCvSharp.Point((int)Math.Round(roiQuad.BLx), (int)Math.Round(roiQuad.BLy))
        };

        var roiRect = Cv2.BoundingRect(roiPoly);
        if (roiRect.Width <= 0 || roiRect.Height <= 0)
        {
            // Ungültige ROI: sauber abbrechen (nichts färben), restliches Verhalten beibehalten
            var outMatNoRoi = work;
            if (Math.Abs(imageScale - 1.0) > 1e-9)
            {
                outMatNoRoi = new Mat();
                Cv2.Resize(work, outMatNoRoi, new OpenCvSharp.Size(), imageScale, imageScale, InterpolationFlags.Area);
            }
            var pngNoRoi = Cv2Helpers.EncodePng(outMatNoRoi);
            if (!ReferenceEquals(outMatNoRoi, work)) outMatNoRoi.Dispose();
            if (!ReferenceEquals(work, img)) work.Dispose();
            return pngNoRoi;
        }


        foreach (var stack in workspace.StacksById.Values)
        {
            // 1) Choose color based on status
            Scalar color = stack.State switch
            {
                "StackAvailable" => Scalar.FromRgb(162, 220, 58),
                _ => Scalar.FromRgb(230, 0, 30)
            };

            // 2) Color the white region of this stack
            var centerPx = new PointI2(
                (int)Math.Round(stack.StackPositionYmm),
                (int)Math.Round(stack.StackPositionXmm)
            );

            ColorWhiteStack(
                work,
                centerPx,
                color,
                roiPoly,
                searchRadius,
                whiteThreshold);

            // 3) Draw the stack ID at the center
            var label = stack.Id.ToString();
            var xOffset = (stack.Id >= 10) ? 19 : 8;

            // Slight offset so text is roughly centered
            var textOrg = new OpenCvSharp.Point(
                (int)Math.Round(centerPx.X - xOffset * fontScale),
                (int)Math.Round(centerPx.Y + 10 * fontScale)
            );
            const int thickness = 1;

            Cv2.PutText(work, label, textOrg, HersheyFonts.HersheySimplex, fontScale,
                Scalar.Black, thickness + 2, LineTypes.AntiAlias);

            Cv2.PutText(work, label, textOrg, HersheyFonts.HersheySimplex, fontScale,
                Scalar.White, thickness, LineTypes.AntiAlias);
        }



        Mat outMat = work;
        if (Math.Abs(imageScale - 1.0) > 1e-9)
        {
            outMat = new Mat();
            Cv2.Resize(work, outMat, new OpenCvSharp.Size(), imageScale, imageScale, InterpolationFlags.Area);
        }

        var png = Cv2Helpers.EncodePng(outMat);

        if (!ReferenceEquals(outMat, work)) outMat.Dispose();
        if (!ReferenceEquals(work, img)) work.Dispose();

        return png;
    }


    private void ColorWhiteStack(Mat img, PointI2 p, Scalar color, OpenCvSharp.Point[] roiPolygon,
        int searchRadius = 5, byte whiteThreshold = 200)
    {
        Mat work = img;

        var seed = FindWhiteSeed(work, p, roiPolygon, searchRadius, whiteThreshold);
        if (seed is null)
        {
            return;
        }

        var s = seed.Value;
        // FloodFill-Maske: standardmäßig gesperrt (255), ROI freigeben (0)
        using var mask = new Mat(work.Rows + 2, work.Cols + 2, MatType.CV_8UC1, Scalar.All(255));
        // ROI in Maskenkoordinaten (+1, +1) verschieben
        var roiPolyMask = roiPolygon
            .Select(pt => new OpenCvSharp.Point(pt.X + 1, pt.Y + 1))
            .ToArray();
        Cv2.FillPoly(mask, new[] { roiPolyMask }, new Scalar(0));

        Cv2.FloodFill(
            image: work,
            mask: mask,
            seedPoint: new OpenCvSharp.Point(s.X, s.Y),
            newVal: color,
            rect: out _,
            loDiff: new Scalar(20),
            upDiff: new Scalar(20),
            flags: FloodFillFlags.Link4
        );
    }


    /// <summary>
    /// Finds all white stacks on black background.
    /// A stack is a roughly square region near the given approxSize (e.g. 145x145 px).
    /// Returns the center in px and the bounding rectangle.
    /// </summary>


    public IReadOnlyList<StackInfo> FindStacks(
        Mat img,
        PointI2 goal,
        int minArea = 50,
        int maxArea = 80_000,
        byte threshold = 128)
    {
        var stopwatch = new Stopwatch();
        stopwatch.Start();
        if (img.Empty())
            throw new ArgumentException("Image is empty.", nameof(img));

        // Grayscale
        using var gray = new Mat();
        if (img.Channels() == 1)
        {
            img.CopyTo(gray);
        }
        else
        {
            Cv2.CvtColor(img, gray, ColorConversionCodes.BGR2GRAY);
        }

        int imgW = gray.Cols;
        int imgH = gray.Rows;

        // Binarize
        using var binary = new Mat();
        Cv2.Threshold(gray, binary, threshold, 255, ThresholdTypes.Binary);

        // Connected components with stats
        var labels    = new Mat();
        var stats     = new Mat();
        var centroids = new Mat();

        int numLabels = Cv2.ConnectedComponentsWithStats(
            binary,
            labels,
            stats,
            centroids,
            PixelConnectivity.Connectivity8,
            MatType.CV_32S);

        var list = new List<StackInfo>();
        int stackId = 0;
        var rand = new Random();

        for (int label = 1; label < numLabels; label++)
        {
            int x = stats.Get<int>(label, (int)ConnectedComponentsTypes.Left);
            int y = stats.Get<int>(label, (int)ConnectedComponentsTypes.Top);
            int w = stats.Get<int>(label, (int)ConnectedComponentsTypes.Width);
            int h = stats.Get<int>(label, (int)ConnectedComponentsTypes.Height);
            int area = stats.Get<int>(label, (int)ConnectedComponentsTypes.Area);

            if (area < minArea || area > maxArea)
                continue;

            bool touchesBorder =
                x == 0 ||
                y == 0 ||
                x + w >= imgW - 1 ||
                y + h >= imgH - 1;

            if (touchesBorder)
                continue;

            if (h == 0)
                continue;

            string statusStr = "";
            double aspect = (double)w / h;
            if (!(0.5 <= aspect && aspect <= 2.0))
                statusStr = "NOK";

            double cx = centroids.Get<double>(label, 0);
            double cy = centroids.Get<double>(label, 1);

            var center = new PointI2((int)Math.Round(cx), (int)Math.Round(cy));
            var rect = new OpenCvSharp.Rect(x, y, w, h);
            var status = rand.NextSingle(); // random color (for debugging)
            if (status < 0.8 && statusStr != "NOK")
            {
                statusStr = "Available";
            }
            else if (status >= 0.8 && statusStr != "NOK")
            {
                statusStr = "Blocked";
            }

            var distanceToGoal =Math.Sqrt(
                Math.Pow(center.X - goal.X, 2) +
                Math.Pow(center.Y - goal.Y, 2));

            list.Add(new StackInfo(stackId, center, distanceToGoal, rect, area, statusStr));

            stackId++;
        }



        var sorted = list
            .OrderBy(s => s.DistanceToGoal)
            .ToList();

        Console.WriteLine("Stacks found (sorted by distance to goal):");
        foreach (var stack in sorted)
        {
            Console.WriteLine(
                $"ID={stack.StackId}, " +
                $"Center=({stack.Center.X},{stack.Center.Y}), " +
                $"DistToGoal={stack.DistanceToGoal:F1}, " +
                $"Area={stack.Area}, " +
                $"Status={stack.Status}"
            );
        }




        stopwatch.Stop();
        Console.WriteLine($"Methode Count Stacks took {stopwatch.ElapsedMilliseconds}ms");
        return sorted;
    }

public bool CheckIfClampRegionIsOccupied(WorkspaceModel workspace)
{
    if (workspace?.Picture?.ImageBytes == null ||
        workspace.SlipsheetClamps == null ||
        workspace.SlipsheetClamps.Count == 0)
    {
        return true; // Fail-safe: Assume occupied if data is missing
    }

    using var cameraMat = Cv2Helpers.DecodePng(workspace.Picture.ImageBytes);
    if (cameraMat.Empty()) return true;

    var wsDims = workspace.WorkspaceDimensions;

    // 1. Compose the scene (Black background so only stacks are white)
    var workspaceSceneComposer = new WorkspaceSceneComposer();
    using Mat workspaceScene = workspaceSceneComposer.ComposeWorkspaceScene(
        workspaceDimensions: wsDims,
        chuteDimensions: workspace.ChuteDimensions,
        backgroundColor: Scalar.Black,
        foregroundColor: Scalar.Black,
        cameraImage: cameraMat,
        cameraImageRegion: workspace.Picture.CameraRoi);

    // 2. Grayscale & Binarize the scene
    using var gray = new Mat();
    if (workspaceScene.Channels() == 3)
        Cv2.CvtColor(workspaceScene, gray, ColorConversionCodes.BGR2GRAY);
    else
        workspaceScene.CopyTo(gray);

    using var binary = new Mat();
    Cv2.Threshold(gray, binary, 128, 255, ThresholdTypes.Binary);

    // 3. Create a strict mask of the Camera ROI to ignore empty background
    using var roiMask = new Mat(wsDims.Height, wsDims.Width, MatType.CV_8UC1, Scalar.Black);

    var roiPointsF = Cv2Helpers.QuadFToCvPoints(workspace.Picture.CameraRoi);
    var roiPoints = roiPointsF.Select(p =>
        new OpenCvSharp.Point((int)Math.Round(p.X), (int)Math.Round(p.Y))).ToArray();

    Cv2.FillPoly(roiMask, new[] { roiPoints }, Scalar.White);

    // 4. Clip the binary image with the mask
    using var maskedBinary = new Mat();
    Cv2.BitwiseAnd(binary, roiMask, maskedBinary);

    // 5. Check each clamp region with FLIPPED coordinates
    var imageRect = new OpenCvSharp.Rect(0, 0, maskedBinary.Cols, maskedBinary.Rows);

    foreach (var clamp in workspace.SlipsheetClamps)
    {
        // FLIP APPLIED HERE:
        // Physical X -> OpenCV Y
        // Physical Y -> OpenCV X
        // Physical Width -> OpenCV Height
        // Physical Height -> OpenCV Width
        var rect = new OpenCvSharp.Rect(
            clamp.Y,
            clamp.X,
            clamp.Width,
            clamp.Height
        );

        var intersection = rect.Intersect(imageRect);

        if (intersection.Width <= 0 || intersection.Height <= 0)
            continue;

        using var clampRegion = new Mat(maskedBinary, intersection);
        int whitePixels = Cv2.CountNonZero(clampRegion);

        // Tolerance: 50 pixels = ~50 square millimeters
        if (whitePixels > 50)
        {
            logger.Info($"Clamp region at Physical(X:{clamp.X}, Y:{clamp.Y}) is OCCUPIED. White pixels found: {whitePixels}");
            return true;
        }
    }

    return false; // All clamp regions are clear
}

// --- helpers -----------------------------------------------------------

    private static void EnsureSupported(Mat img)
    {
        if (img.Type().Depth != MatType.CV_8U)
            throw new NotSupportedException($"Only 8-bit images are supported. Got: {img.Type()}");
    }

    /// <summary>
    /// Find a seed pixel that is "white-ish" near p.
    /// </summary>
    private static PointI2? FindWhiteSeed(Mat img, PointI2 p, OpenCvSharp.Point[] roiPolygon, int searchRadius, byte whiteThreshold)
    {
        // Suche auf ROI begrenzen
        var roiRect = Cv2.BoundingRect(roiPolygon);

        int xMin = Math.Max(roiRect.X, p.X - searchRadius);
        int xMax = Math.Min(roiRect.X + roiRect.Width - 1, p.X + searchRadius);
        int yMin = Math.Max(roiRect.Y, p.Y - searchRadius);
        int yMax = Math.Min(roiRect.Y + roiRect.Height - 1, p.Y + searchRadius);

        // Für präzise Inside-ROI-Prüfung (Quad), Polygon-Test verwenden
        var roiPolyF = roiPolygon.Select(q => new Point2f(q.X, q.Y)).ToArray();

        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                // Punkt muss innerhalb der ROI liegen (>= 0 bedeutet innen oder auf Rand)
                if (Cv2.PointPolygonTest(roiPolyF, new Point2f(x, y), measureDist: false) < 0)
                    continue;

                byte intensity = GetIntensity(img, x, y);
                if (intensity >= whiteThreshold)
                    return new PointI2(x, y);
            }
        }

        return null;
    }

    // Beibehaltung der bisherigen Signatur für existierende Aufrufer (vollständiges Bild als ROI)
    private static PointI2? FindWhiteSeed(Mat img, PointI2 p, int searchRadius, byte whiteThreshold)
    {
        var fullPoly = new[]
        {
            new OpenCvSharp.Point(0, 0),
            new OpenCvSharp.Point(img.Cols - 1, 0),
            new OpenCvSharp.Point(img.Cols - 1, img.Rows - 1),
            new OpenCvSharp.Point(0, img.Rows - 1)
        };
        return FindWhiteSeed(img, p, fullPoly, searchRadius, whiteThreshold);
    }

    private static byte GetIntensity(Mat img, int x, int y)
    {
        if (img.Channels() == 1)
        {
            return img.At<byte>(y, x);
        }

        // BGR
        var pixel = img.At<Vec3b>(y, x);
        // simple average is good enough for binary bitmaps
        return (byte)((pixel.Item0 + pixel.Item1 + pixel.Item2) / 3);
    }


    public byte[] AddPathToImage(byte[] rawImg, IReadOnlyList<PointI2>? path, float scalingFactor)
    {
        var img = new Mat();
        img = Cv2Helpers.DecodePng(rawImg, true);
        if (img.Empty()) throw new ArgumentException("Image is empty.", nameof(img));
        if (path is null)
            return null;

        // Convert grid points -> image points (scaled)
        var pts = path.Select(p =>
            new OpenCvSharp.Point(
                (int)Math.Round(p.X * scalingFactor),
                (int)Math.Round(p.Y * scalingFactor)))
            .ToArray();

        // Draw the path as a polyline
        var color = img.Channels() == 1 ? Scalar.White : new Scalar(255, 255, 255);
        var thickness = Math.Max(1, (int)Math.Round(2 * scalingFactor));

        Cv2.Polylines(img, new[] { pts }, false, color, thickness, LineTypes.AntiAlias);

        // Optional: mark start/end
        Cv2.Circle(img, pts[0], Math.Max(2, (int)Math.Round(4 * scalingFactor)), color, -1);
        Cv2.Circle(img, pts[^1], Math.Max(2, (int)Math.Round(4 * scalingFactor)), color, -1);

        // Compute length and draw it
        var lengthPx = ComputePathLengthPx(path);
        var lengthMm = lengthPx / scalingFactor;

        DrawPathLengthLabel(img, pts, lengthMm, color);

        var imgWithPath = Cv2Helpers.EncodePng(img);

        return imgWithPath;

    }

    private static double ComputePathLengthPx(IReadOnlyList<PointI2> path)
    {
        if (path.Count < 2) return 0;

        double len = 0;
        for (int i = 1; i < path.Count; i++)
        {
            var dx = path[i].X - path[i - 1].X;
            var dy = path[i].Y - path[i - 1].Y;
            len += Math.Sqrt(dx * dx + dy * dy);
        }
        return len;
    }

    private static void DrawPathLengthLabel(Mat img, OpenCvSharp.Point[] pts, double lengthMm, Scalar color)
    {
        // Place text near the midpoint of the path (or pick start/end if you prefer)
        var mid = pts[pts.Length / 2];

        var text = $"{lengthMm:0} mm"; // or 0.0 for decimals
        var font = HersheyFonts.HersheySimplex;
        var fontScale = 0.6; // tweak
        var thickness = 1;

        // Shadow for readability
        Cv2.PutText(img, text, new OpenCvSharp.Point(mid.X + 1, mid.Y + 1), font, fontScale, Scalar.Black, thickness + 1);
        Cv2.PutText(img, text, mid, font, fontScale, color, thickness);
    }


    public byte[] AddPathWithSegmentLegend(
        byte [] rawImg,
        IReadOnlyList<PointI2> waypoints,
        float scalingFactor)
    {
        var img = new Mat();
        img = Cv2Helpers.DecodePng(rawImg, true);
        if (img.Empty()) throw new ArgumentException("Image is empty.", nameof(img));
        if (waypoints is null || waypoints.Count < 2) return rawImg;

        // Segment colors (B, G, R)
        var palette = img.Channels() == 1
            ? new[] { Scalar.White, Scalar.White }
            : new[]
            {
                new Scalar(0, 0, 255), // red (x-axis / horizontal)
                new Scalar(0, 255, 0), // green (y-axis / vertical)
                new Scalar(255, 0, 0), // blue point
            };

        var thickness = Math.Max(1, (int)Math.Round(2 * scalingFactor));

        // Build segments from waypoints
        // segments[i] = (path[i], path[i+1])
        var segments = new (PointI2 Start, PointI2 End)[waypoints.Count - 1];
        for (int i = 0; i < waypoints.Count - 1; i++)
            segments[i] = (waypoints[i], waypoints[i + 1]);

        // Draw segments
        foreach (var (s, e) in segments)
        {
            // Preserve your original intent:
            // vertical => green, otherwise => red
            // (diagonal will be red)
            var c = palette[0];
            if (s.X == e.X)
                c = palette[1];

            Cv2.Line(img, new Point(s.Y, s.X), new Point(e.Y, e.X), c, thickness, LineTypes.AntiAlias);
        }

        // Start/end markers
        Cv2.Circle(
            img,
            new Point(waypoints[0].Y, waypoints[0].X),
            Math.Max(2, (int)Math.Round(4 * scalingFactor)),
            palette[2],
            -1);

        // Color end marker by "last segment orientation"
        var lastSeg = segments[^1];
        var endColor = palette[0];
        if (lastSeg.Start.Y == lastSeg.End.Y)
            endColor = palette[1];

        Cv2.Circle(
            img,
            new Point(waypoints[^1].Y, waypoints[^1].X),
            Math.Max(2, (int)Math.Round(4 * scalingFactor)),
            palette[2],
            -1);

        // Legend
        DrawLegendTopLeft(img, segments, scalingFactor, palette);

        return Cv2Helpers.EncodePng(img);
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
        var thickness = 0;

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

        // Draw background (dark rectangle) for readability
        // (if grayscale, still fine)
        var bgColor = img.Channels() == 1 ? new Scalar(0) : new Scalar(250, 250, 250);
        var bgRect = new Rect(0, 0, Math.Min(boxW, img.Cols), Math.Min(boxH, img.Rows));
        img[bgRect].SetTo(bgColor);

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



    //========================== DELETE AFTER DEBUG=========================

    private static PointI2 WorkspaceToCameraPoint(PointI2 workspacePoint, Mat cameraImage, Point2f[] destinationPoints)
    {
        if (cameraImage.Empty())
            throw new ArgumentException("cameraImage is empty.", nameof(cameraImage));

        // HARD-CODED destination quad in WORKSPACE coordinates (where camera image corners were placed)
        // IMPORTANT: order must correspond to the sourcePoints order below.
        // Your current order is kept as-is:
        // dst[0]= (1302,897)
        // dst[1]= (24,934)
        // dst[2]= (1,39)
        // dst[3]= (1279,2)


        // Source quad in CAMERA image pixel coordinates
        // Must match the same corner order as destinationPoints.
        var sourcePoints = new[]
        {
            new Point2f(0, 0),
            new Point2f(cameraImage.Width - 1, 0),
            new Point2f(cameraImage.Width - 1, cameraImage.Height - 1),
            new Point2f(0, cameraImage.Height - 1),
        };

        // Homography camera -> workspace
        using var H = Cv2.GetPerspectiveTransform(sourcePoints, destinationPoints);

        // Inverse homography workspace -> camera
        using var Hinv = H.Inv();

        // Apply inverse to the workspace point
        var pWs = new Point2f(workspacePoint.X, workspacePoint.Y);
        var pCamArr = Cv2.PerspectiveTransform(new[] { pWs }, Hinv);
        var pCam = pCamArr[0];

        // Round to integer pixel coordinates
        var camX = (int)Math.Round(pCam.X);
        var camY = (int)Math.Round(pCam.Y);

        // Optional clamp (keeps you from indexing outside image bounds)
        camX = Math.Clamp(camX, 0, cameraImage.Cols - 1);
        camY = Math.Clamp(camY, 0, cameraImage.Rows - 1);

        return new PointI2(camX, camY);
    }

    private static Mat CreateKernelFromStackId(int selectedStackId, WorkspaceModel workspace)
    {
        workspace.TryGetStackDimensionsMmAndRotationDeg(selectedStackId, out var stackDimensionsMm, out var stackRotationDeg);

        var kernel = Cv2Helpers.CreateKernel(stackRotationDeg, stackDimensionsMm.x, stackDimensionsMm.y);

        //Cv2.ImWrite(@"C:\Users\jakope\Desktop\debug\kernel.png", kernel);

        return kernel;
    }







}
