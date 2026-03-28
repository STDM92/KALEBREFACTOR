using System.Text.Json;

using KALEB.Contracts;
using Microsoft.Extensions.Options;

using NLog;

namespace KALEB.Workspace;

public sealed class JsonWorkspaceLoader : IWorkspaceLoader
{
    private readonly WorkspaceOptions _wsOptions;
    private readonly WorkspaceObjectOptions _workspaceObjectOptions;
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    public JsonWorkspaceLoader(IOptions<WorkspaceOptions> wsOptions, IOptions<WorkspaceObjectOptions> workspaceObjectOptions)
    {
        _wsOptions = wsOptions.Value;
        _workspaceObjectOptions = workspaceObjectOptions.Value;
    }

    private static readonly JsonSerializerOptions Opt = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public async Task<WorkspaceModel> LoadJsonToWorkspace(string jsonPath, CancellationToken ct = default)
    {
        uilogger.Info("Loading workspace from path='{0}'", jsonPath ?? "Workspace loader was handed a null path variable.");
        if (string.IsNullOrWhiteSpace(jsonPath)) throw new ArgumentException("Workspace Loader was haded a null or whitespace path variable.", nameof(jsonPath));
        await using var s = File.OpenRead(jsonPath);
        var root = await JsonSerializer.DeserializeAsync<WorkspaceV31>(s, Opt, ct);

        if (root is null)
        {
            var ex = new InvalidDataException("Invalid workspace JSON.");
            uilogger.Error(ex, "Failed to deserialize workspace from {Path}", jsonPath);
            throw ex;
        }

        /*if (root.Meta is null || root.Meta.Version != 3)
        {
            throw new InvalidDataException("Unsupported schema (expect meta.version == 2).");
        }*/ //TODO Add Version to JSON scheme

        var model = WorkspaceModel.From(root);

        // Set goal from options
        var goal = _wsOptions.DropOffPoint;
        model.SetGoalPointMm(goal.X, goal.Y);

        // Load workspace dimensions from options
        model.WorkspaceDimensions = new RectangleI(
            _wsOptions.OriginX,
            _wsOptions.OriginY,
            _wsOptions.WidthMm,
            _wsOptions.HeightMm);

        // Safely load Chute if it's defined in the JSON
        if (_workspaceObjectOptions.Chute is not null)
        {
            model.ChuteDimensions = new RectangleI(
                _workspaceObjectOptions.Chute.PositionX,
                _workspaceObjectOptions.Chute.PositionY,
                _workspaceObjectOptions.Chute.WidthMm,
                _workspaceObjectOptions.Chute.HeightMm);
        }

        // Load all defined Clamps from options into the model
        var definedClamps = _workspaceObjectOptions.GetDefinedClamps();
        foreach (var clamp in definedClamps)
        {
            model.SlipsheetClamps.Add(new RectangleI(
                clamp.PositionX,
                clamp.PositionY,
                clamp.WidthMm,
                clamp.HeightMm
            ));
        }

        return model;
    }
}
