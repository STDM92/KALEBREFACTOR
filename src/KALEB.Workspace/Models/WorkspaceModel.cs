// FILE: KALEB.Pathfinding/IO/WorkspaceModel.cs

using KALEB.Contracts;

namespace KALEB.Workspace;

/// <summary>
///     Clean domain model used by algorithms and UI.
///     Build this from <see cref="WorkspaceV2" /> via <see cref="From(WorkspaceV2)" />.
/// </summary>
public sealed class WorkspaceModel
{
    public PointI2? CurrentPick { get; init; }
    /// <summary>
    /// Manhattan distance (mm) from each stack center (absolute mm) to GoalPointMm.
    /// Key = StackId.
    /// </summary>
    public Dictionary<int, double> StackGoalManhattanMm { get; } = new();
    public WorkspaceImage? Picture { get; private set; }


    public Dictionary<int, StackInfo> StacksById { get; } = new();

    public (double xMm, double yMm)? GoalPointMm { get; private set; }

    // Dimensions for composing workspace scenes, to be initialized from options at load time
    public RectangleI WorkspaceDimensions { get; set; } = new RectangleI(0, 0, 0, 0);
    public RectangleI ChuteDimensions { get; set; } = new RectangleI(0, 0, 0, 0);
    public List<RectangleI> SlipsheetClamps { get; set; } = new();


    public void SetGoalPointMm(double xMm, double yMm)
    {
        GoalPointMm = (xMm, yMm);

        StackGoalManhattanMm.Clear();
        foreach (var id in StacksById.Keys)
        {
            if (TryGetStackToGoalDistanceMm(id, out var d))
                StackGoalManhattanMm[id] = d;
        }
    }


    public bool TryGetStackPoseMm(int stackId, out (double x, double y) centerMm, out double rotationDeg, out double rotationOffsetDeg)
    {
        centerMm = default;
        rotationDeg = 0;
        rotationOffsetDeg = 0;
        if (!StacksById.TryGetValue(stackId, out var s))
        {
            return false;
        }
        centerMm = (s.StackPositionXmm, s.StackPositionYmm);
        rotationDeg = s.RotationDeg;
        rotationOffsetDeg = s.RotationOffsetFromTargetDeg;
        return true;
    }

    public bool TryGetStackDimensionsMmAndRotationDeg(int stackId, out (double x, double y) dimensionsMm, out double rotationDeg)
    {
        dimensionsMm = default;
        rotationDeg = 0;
        if (!StacksById.TryGetValue(stackId, out var s))
        {
            return false;
        }
        dimensionsMm = (s.DimXmm, s.DimYmm);
        rotationDeg = s.RotationDeg;
        return true;
    }


    public bool TryGetStackState(int stackId, out string stackState)
    {
        stackState = "NA";
        if (!StacksById.TryGetValue(stackId, out var s))
        {
            return false;
        }
        stackState = s.State;
        return true;
    }

    public bool TryGetStackToGoalDistanceMm(int stackId, out double distMm)
    {
        distMm = double.PositiveInfinity;

        if (GoalPointMm is null)
            return false;

        if (!TryGetStackPoseMm(stackId, out var stackPos, out _, out _))
            return false;

        var goal = GoalPointMm.Value;

        distMm = Math.Abs(stackPos.x - goal.xMm) + Math.Abs(stackPos.y - goal.yMm);
        return true;
    }

    public bool TryGetClosestStackToGoal(out int stackId, out double distMm)
    {
        stackId = default;
        distMm = double.PositiveInfinity;

        if (GoalPointMm is null)
            return false;

        foreach (var (id, s) in StacksById)
        {
            if (!string.Equals(s.State, "StackAvailable", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!TryGetStackToGoalDistanceMm(id, out var d))
                continue;

            // keep cache in sync (optional but now correct)
            StackGoalManhattanMm[id] = d;

            if (d < distMm)
            {
                distMm = d;
                stackId = id;
            }
        }

        return !double.IsInfinity(distMm);
    }



    public static WorkspaceModel From(WorkspaceV31 raw)
    {
        if (raw.SlipSheet is null)
        {

            throw new InvalidDataException("workspace.slipsheet missing");
        }
        if(raw.SlipSheet.Height > 20)
        {
            var slipsheetHeightCorrection = Math.Round(raw.SlipSheet.Height - 5);
            throw new InvalidDataException($"Pallet to high. Lower by at least {slipsheetHeightCorrection} mm.");
        }
        if(raw.SlipSheet.Height < -20)
        {
            var slipsheetHeightCorrection = Math.Round(raw.SlipSheet.Height - (-5));
            throw new InvalidDataException($"Pallet to low. Raise by at least {slipsheetHeightCorrection} mm.");
        }
        if(raw.SlipSheet.TiltDeg > 5 || raw.SlipSheet.TiltDeg < -5)
        {
            throw new InvalidDataException("workspace.slipsheet.tiltDeg out of range");
        }

        WorkspaceImage? picture = null;

        if (raw.Image?.ImageAsByteArray is not null)
        {
            var bytes = Convert.FromBase64String(raw.Image.ImageAsByteArray);

            picture = new WorkspaceImage
            {
                ImageBytes = bytes,
                CameraRoi = ImageMapping.ToWorkspaceQuad_TL_TR_BR_BL(raw.Image)
            };




        }




        var model = new WorkspaceModel
        {
            CurrentPick = null,
            Picture = picture
        };

        if (raw.Cells is not null)
        {
            foreach (var c in raw.Cells)
            {
                var info = new StackInfo
                {
                    Id = c.Id,
                    DimXmm = c.DimXmm,
                    DimYmm = c.DimYmm,
                    StackPositionXmm = c.X,
                    StackPositionYmm = c.Y,
                    StackHeight = c.HeightMean,
                    RotationDeg = c.RotationDeg,
                    RotationOffsetFromTargetDeg = c.RotationOffsetFromTargetDeg,
                    State = c.State,
                    LugOffset = c.LugOffset,
                };

                model.StacksById[info.Id] = info;
            }
        }




        return model;
    }

    public bool RemoveStack(int? stackId)
    {
        if (stackId is null)
            return false;

        var removed = StacksById.Remove(stackId.Value);
        StackGoalManhattanMm.Remove(stackId.Value);
        return removed;
    }

    public void ReplacePng(byte[] newPngBytes)
    {
        if (newPngBytes is null || newPngBytes.Length == 0)
            throw new ArgumentException("PNG byte array is empty.", nameof(newPngBytes));

        if (Picture is null)
            throw new InvalidOperationException("Workspace has no picture to replace.");

        Picture = new WorkspaceImage
        {
            ImageBytes = newPngBytes,
            CameraRoi = Picture.CameraRoi // keep existing ROI
        };
    }

    //Flag to indicate if the workspace is valid for execution and ready to be used for unload planning

    public bool IsValidForExecution { get; private set; }

    public void MarkInvalidForExecution() => IsValidForExecution = false;
    public void MarkValidForExecution() => IsValidForExecution = true;




    public void DebugSavePicture(
        string? directory = null,
        string? fileNameWithoutExtension = null,
        bool overwrite = false)
    {
        var pic = Picture;
        if (pic is null || pic.ImageBytes.Length == 0)
            return;

        directory ??= @"C:\Users\jakope\RiderProjects\KALEB\KALEB\src\KALEB.Workspace\bin\Debug\net8.0\TestBilder";

        Directory.CreateDirectory(directory);

        // If you later store format, you can switch this.
        var ext = ".bmp";

        var baseName = string.IsNullOrWhiteSpace(fileNameWithoutExtension)
            ? $"camera_{DateTime.Now:yyyyMMdd_HHmmss_fff}"
            : fileNameWithoutExtension;

        var fullPath = Path.Combine(directory, baseName + ext);

        if (!overwrite)
        {
            var i = 1;
            while (File.Exists(fullPath))
            {
                fullPath = Path.Combine(directory, $"{baseName}_{i}{ext}");
                i++;
            }
        }

        File.WriteAllBytes(fullPath, pic.ImageBytes);
    }


    public WorkspaceModel DeepClone()
    {
        var clone = new WorkspaceModel
        {
            CurrentPick = CurrentPick,
            GoalPointMm = GoalPointMm,
            WorkspaceDimensions = WorkspaceDimensions,
            ChuteDimensions = ChuteDimensions,
            Picture = Picture is null
                ? null
                : new WorkspaceImage
                {
                    ImageBytes = Picture.ImageBytes.ToArray(),
                    CameraRoi = Picture.CameraRoi
                }
        };

        clone.IsValidForExecution = IsValidForExecution;

        foreach (var kvp in StackGoalManhattanMm)
        {
            clone.StackGoalManhattanMm[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in StacksById)
        {
            clone.StacksById[kvp.Key] = kvp.Value.DeepClone();
        }

        foreach (var clamp in SlipsheetClamps)
        {
            clone.SlipsheetClamps.Add(clamp);
        }

        return clone;
    }
}



public sealed class WorkspaceImage
{
    public byte[] ImageBytes { get; init; } = Array.Empty<byte>();
    public QuadF CameraRoi { get; init; }

}

