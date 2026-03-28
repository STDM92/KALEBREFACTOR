using KALEB.Contracts;
using KALEB.Workspace;

using OpenCvSharp;

namespace KALEB.ImageProcessor;

/// <summary>
/// Provides high-level image processing utilities for detecting, classifying,
/// and visualizing pallet stacks in occupancy grid images.
/// Includes connected components analysis, controlled flood-fill coloring,
/// and per-stack visualization helpers.
/// </summary>
public interface IStackImageProcessor
{
    /// <summary>
    /// Finds the white stack connected to the pixel near <paramref name="p"/> and
    /// deletes it by painting it black (background).
    /// </summary>

    public byte[] AddPathToImage(
        byte[] img,
        IReadOnlyList<PointI2>? path,
        float scalingFactor);

    public byte[] AddPathWithSegmentLegend(
        byte[] rawImg,
        IReadOnlyList<PointI2> waypoints,
        float scalingFactor);



    /// <summary>
    /// Scales image and kernel and inflates image it using given kernel.
    /// Builds occupancy grid from inflated image and computes cost map via distance transform of inflated image.
    /// </summary>
    public (bool[,] occupancyGrid, float[,] costMap, byte[] workSceneImg, byte [] newRawImage) CreateGridAndCostMap(
        float scalingFactor,
        WorkspaceModel workspace,
        PointI2 startStack,
        int selectedStackId);

    /// <summary>
    /// Builds and returns only the colored workspace scene image (PNG-encoded bytes)
    /// for the given workspace without removing any start stack.
    /// </summary>
    public byte[] CreateColoredWorkspaceScene(
        float scalingFactor,
        WorkspaceModel workspace);

    IReadOnlyList<StackInfo> FindStacks(
        Mat img,
        PointI2 goal,
        int minArea = 50,

        int maxArea = 90_000,
        byte threshold = 128
    );


    bool CheckIfClampRegionIsOccupied(WorkspaceModel workspace);
}
