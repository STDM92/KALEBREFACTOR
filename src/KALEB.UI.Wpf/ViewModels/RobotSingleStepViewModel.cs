using System.Collections.ObjectModel;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using KALEB.Camera_TCP_Communication;
using KALEB.Pathfinding;
using KALEB.RobotController;
using KALEB.RobotController.RobotAdapters.UR20;
using KALEB.Workspace;
using KALEB.Contracts;

using NLog;

namespace KALEB.UI.Wpf;

public sealed class MoveItem
{
    public int Index { get; init; }
    public string Kind { get; init; } = string.Empty; // "Linear" or "Joint"
    public string Details { get; init; } = string.Empty; // formatted pose & params

    // Columns used by XAML grid view
    public double Xmm { get; init; }
    public double Ymm { get; init; }
    public double Zmm { get; init; }
    public double rXrad { get; init; }
    public double rYrad { get; init; }
    public double rZrad { get; init; }
    public string Type => Kind;
}

public partial class RobotSingleStepViewModel : ObservableObject
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // Services
    private readonly IPathPlanningService _planner;
    private readonly IStepPlanner _stepPlanner;
    private readonly PushFlowExecutor _pushFlow;
    private readonly IMoveFrameMapper _mapper;
    private readonly IRobotController _robotController;
    private readonly IRobotAdapter _robotAdapter;
    private readonly IRobotLink _robotLink;
    private readonly ICameraCommandService _cameraCommandService;
    private readonly Func<string, TimeSpan, CancellationToken, Task<WorkspaceModel>> _loadWorkspaceAsync;

    // State
    private WorkspaceModel _ws;
    private MotionPlanResult? _plan;
    private readonly List<RobotMoveMm> _baseMoves = new(); // cached base moves used for execution

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadNextPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextStepCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousStepCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetSpeedSliderCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadNextPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextStepCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousStepCommand))]
    private bool hasPlan;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadNextPathCommand))]
    private bool isAtHome = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousStepCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextStepCommand))]
    private int currentStepIndex;

    // UI selection follows the currently executed/active step
    [ObservableProperty]
    private int selectedMoveIndex;

    private bool _syncingSpeedInputs;
    [ObservableProperty]
    private double speedSliderFraction = 1.0;
    [ObservableProperty]
    private double speedSliderPercent = 100.0;

    private bool _syncingAccelerationInputs;
    [ObservableProperty]
    private double accelerationSliderFraction = 1.0;
    [ObservableProperty]
    private double accelerationSliderPercent = 100.0;

    private (double Speed, double Accel) GetScaledMotion(RobotMoveMm move)
    {
        var speedFactor = Math.Clamp(SpeedSliderFraction, 0.0, 1.0);
        var accelFactor = Math.Clamp(AccelerationSliderFraction, 0.0, 1.0);
        return (move.Speed * speedFactor, move.Accel * accelFactor);
    }

    // Stack info shown in the UI
    public partial class StackInfo : ObservableObject
    {
        [ObservableProperty] private double? id; // nullable: blank until a path is loaded
        [ObservableProperty] private double? x;
        [ObservableProperty] private double? y;
        [ObservableProperty] private double? r; // deg
    }

    [ObservableProperty]
    private StackInfo stack = new();

    // User-selectable speed/accel for step execution (if/when used by executor)
    [ObservableProperty] private double stepSpeed = 250; // mm/s default
    [ObservableProperty] private double stepAccel = 250; // mm/s^2 default

    public ObservableCollection<MoveItem> Moves { get; } = new();

    // Cache of the last executed step's end pose (in BASE) for PreviousStep return
    // Includes move type and kinematics (speed/accel) — required to return with the SAME type & speed
    private readonly Stack<(double X, double Y, double Z, double Rx, double Ry, double Rz, bool UseJoint, double Speed, double Accel)> _arrivalHistory = new();

    // Event closing dialog
    public event Action? RequestClose;
    // Progress dialog events
    public event Action<string>? ShowProgress;
    public event Action<string>? UpdateProgress;
    public event Action? HideProgress;
    public RobotSingleStepViewModel(
        WorkspaceModel ws,
        IPathPlanningService planner,
        IStepPlanner stepPlanner,
        PushFlowExecutor pushFlow,
        IMoveFrameMapper mapper,
        IRobotController robotController,
        IRobotAdapter robotAdapter,
        IRobotLink robotLink,
        ICameraCommandService cameraCommandService,
        Func<string, TimeSpan, CancellationToken, Task<WorkspaceModel>> loadWorkspaceAsync)
    {
        _ws = ws ?? throw new ArgumentNullException(nameof(ws));
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _stepPlanner = stepPlanner ?? throw new ArgumentNullException(nameof(stepPlanner));
        _pushFlow = pushFlow ?? throw new ArgumentNullException(nameof(pushFlow));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _robotController = robotController ?? throw new ArgumentNullException(nameof(robotController));
        _robotAdapter = robotAdapter ?? throw new ArgumentNullException(nameof(robotAdapter));
        _robotLink = robotLink ?? throw new ArgumentNullException(nameof(robotLink));
        _cameraCommandService = cameraCommandService ?? throw new ArgumentNullException(nameof(cameraCommandService));
        _loadWorkspaceAsync = loadWorkspaceAsync ?? throw new ArgumentNullException(nameof(loadWorkspaceAsync));
    }

    private void ResetPlanUi()
    {
        Moves.Clear();
        _plan = null;
        CurrentStepIndex = 0;
        HasPlan = false;
        _arrivalHistory.Clear();
        _baseMoves.Clear();
        SelectedMoveIndex = 0;
        // Reset stack info (blank UI)
        Stack.Id = null;
        Stack.X = null;
        Stack.Y = null;
        Stack.R = null;
    }

    private static string FormatMove(RobotMoveMm m)
    {
        var kind = m.UseJointMove ? "Joint" : "Linear";
        return $"{kind} → X={m.X:F1} Y={m.Y:F1} Z={m.Z:F1} Rx={m.Rx:F3} Ry={m.Ry:F3} Rz={m.Rz:F3} v={m.Speed:F1} a={m.Accel:F1}";
    }

    private void FillMovesListWithHome(IReadOnlyList<RobotMoveMm> baseMoves)
    {
        Moves.Clear();
        // Index 0 = Home row
        Moves.Add(new MoveItem
        {
            Index = 0,
            Kind = "Home",
            Details = "Home",
            Xmm = 0,
            Ymm = 0,
            Zmm = 0,
            rXrad = 0,
            rYrad = 0,
            rZrad = 0
        });

        for (var i = 0; i < baseMoves.Count; i++)
        {
            var m = baseMoves[i];
            Moves.Add(new MoveItem
            {
                Index = i + 1, // shift by 1 because 0 is Home
                Kind = m.UseJointMove ? "Joint" : "Linear",
                Details = FormatMove(m),
                Xmm = m.X,
                Ymm = m.Y,
                Zmm = m.Z,
                rXrad = m.Rx,
                rYrad = m.Ry,
                rZrad = m.Rz
            });
        }
        HasPlan = baseMoves.Count > 0;
    }

    private bool CanLoadNextPath => !IsBusy && (IsAtHome || !HasPlan);

    [RelayCommand(CanExecute = nameof(CanLoadNextPath))]
    private async Task LoadNextPathAsync()
    {
        try
        {
            IsBusy = true;

            if (_ws.StacksById.Count == 0)
            {
                await HomeRobotAsync();
                var snapshotPath = await _cameraCommandService.TakePictureAsync(CancellationToken.None);
                _ws = await _loadWorkspaceAsync(snapshotPath, TimeSpan.FromSeconds(5), CancellationToken.None);
            }var motion = await Task.Run(() => _planner.BuildMotionPlan(_ws, CancellationToken.None));


            // 2) Build plan

            if (!motion.Success)
            {
                uilogger.Error($"Planning failed: {motion.FailureReason}.");
                await HomeRobotAsync();
                ResetPlanUi();
                return;
            }

            _plan = motion;
            CurrentStepIndex = 0;
            _arrivalHistory.Clear();
            IsAtHome = false;

            // Fill stack info from plan result
            Stack.Id = motion.PickedStackId;
            if (motion.SelectedStackPositionMm is { } pos)
            {
                Stack.X = pos.xMm;
                Stack.Y = pos.yMm;
            }
            else
            {
                Stack.X = null;
                Stack.Y = null;
            }

            Stack.R = motion.SelectedStackRotationDeg;

            // 3) Generate primitives for display
            var steps = _stepPlanner.Build(motion);
            var slipMoves = await _pushFlow.GenerateStandardPushMovesSteps(steps, _robotLink, CancellationToken.None);

            _baseMoves.Clear();
            _baseMoves.AddRange(_mapper.SlipToBase(slipMoves));

            FillMovesListWithHome(slipMoves);
            CurrentStepIndex = 0;
            SelectedMoveIndex = 0;
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "LoadNextPath failed");
            ResetPlanUi();
        }
        finally
        {
            IsBusy = false;
        }
    }
    private bool CanNextStep => !IsBusy && HasPlan && CurrentStepIndex < Moves.Count - 1;

    [RelayCommand(CanExecute = nameof(CanNextStep))]
   private async Task NextStepAsync()
    {
        if (!HasPlan) return;
        try
        {
            IsBusy = true;

            // Determine next list index and map to base move index
            var nextListIndex = CurrentStepIndex + 1;
            var baseIndex = nextListIndex - 1; // mapping: list i >=1 -> base i-1

            if (baseIndex < 0 || baseIndex >= _baseMoves.Count)
            {
                uilogger.Error("NextStep mapping out of range.");
                return;
            }

            var m = _baseMoves[baseIndex];
            var (speed, accel) = GetScaledMotion(m);

            if (m.UseJointMove)
            {
                await _robotAdapter.MoveJointAsync(
                    new KALEB.Contracts.Pose3(m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz),
                    speed, accel, CancellationToken.None);
            }
            else
            {
                await _robotAdapter.MoveLinearAsync(
                    m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz,
                    speed, accel, CancellationToken.None);
            }

            // On success: advance index and selection
            CurrentStepIndex = nextListIndex;
            SelectedMoveIndex = nextListIndex;

            // If that was the last move, home + reset
            if (nextListIndex == Moves.Count - 1)
            {
                await HomeRobotAsync();

                var snapshotPath = await _cameraCommandService.TakePictureAsync(CancellationToken.None);
                _ws = await _loadWorkspaceAsync(snapshotPath, TimeSpan.FromSeconds(5), CancellationToken.None);

                ResetPlanUi();
            }
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "NextStep failed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanPreviousStep => !IsBusy && HasPlan && CurrentStepIndex > 0;

    [RelayCommand(CanExecute = nameof(CanPreviousStep))]
    private async Task PreviousStepAsync()
    {
        try
        {
            IsBusy = true;
            // If at step 1, go Home and set to 0
            if (CurrentStepIndex == 1)
            {
                await HomeRobotAsync();
                CurrentStepIndex = 0;
                SelectedMoveIndex = 0;
                return;
            }

            // For step >= 2, move to previous list step (index-1)
            if (CurrentStepIndex >= 2)
            {
                var prevListIndex = CurrentStepIndex - 1;
                var baseIndex = (prevListIndex) - 1; // list i -> base i-1

                if (baseIndex < 0 || baseIndex >= _baseMoves.Count)
                {
                    uilogger.Error("PreviousStep mapping out of range.");
                    return;
                }

                var m = _baseMoves[baseIndex];
                var (speed, accel) = GetScaledMotion(m);

                if (m.UseJointMove)
                {
                    await _robotAdapter.MoveJointAsync(
                        new KALEB.Contracts.Pose3(m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz),
                        speed, accel, CancellationToken.None);
                }
                else
                {
                    await _robotAdapter.MoveLinearAsync(
                        m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz,
                        speed, accel, CancellationToken.None);
                }

                CurrentStepIndex = prevListIndex;
                SelectedMoveIndex = prevListIndex;
            }
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "PreviousStep failed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task HomeRobotAsync()
    {
        try
        {
            IsBusy = true;
            await _robotController.RunHomingSequence(CancellationToken.None);
            IsAtHome = true;
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Homing failed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnCurrentStepIndexChanged(int value)
    {
        SelectedMoveIndex = value;
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        try
        {
            await _robotController.StopRobotAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Stop failed");
        }
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        try
        {
            IsBusy = true;
            ShowProgress?.Invoke("Homing robot…");

            // On close: home + snapshot + workspace reload
            await _robotController.RunHomingSequence(CancellationToken.None);
            IsAtHome = true;

            UpdateProgress?.Invoke("Taking picture…");
            var snapshotPath = await _cameraCommandService.TakePictureAsync(CancellationToken.None);

            UpdateProgress?.Invoke("Loading workspace…");
            _ = await _loadWorkspaceAsync(snapshotPath, TimeSpan.FromSeconds(5), CancellationToken.None);
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Close: homing/snapshot failed");
        }
        finally
        {
            HideProgress?.Invoke();
            IsBusy = false;
            RequestClose?.Invoke();
        }
    }

    // Optional clipboard helpers for future UI buttons
    [RelayCommand]
    private void CopyAll()
    {
        try
        {
            var text = string.Join("\n", Moves.Select(m => m.Details));
            Clipboard.SetText(text);
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to copy moves list!");
        }
    }

    [RelayCommand]
    private void CopySelected(MoveItem? selected)
    {
        try
        {
            Clipboard.SetText(selected?.Details ?? "n/a");
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to copy selected move.");
        }
    }

    partial void OnSpeedSliderFractionChanged(double value)
    {
        if (_syncingSpeedInputs) return;

        var clamped = Math.Clamp(value, 0.01, 1.0);
        var roundedPercent = Math.Round(clamped * 100.0, 0);

        _syncingSpeedInputs = true;
        SpeedSliderPercent = roundedPercent;
        SpeedSliderFraction = roundedPercent / 100.0;
        _syncingSpeedInputs = false;
    }

    partial void OnSpeedSliderPercentChanged(double value)
    {
        if (_syncingSpeedInputs) return;

        var clamped = Math.Clamp(Math.Round(value, 0), 1.0, 100.0);

        _syncingSpeedInputs = true;
        SpeedSliderPercent = clamped;
        SpeedSliderFraction = clamped / 100.0;
        _syncingSpeedInputs = false;
    }

    partial void OnAccelerationSliderFractionChanged(double value)
    {
        if (_syncingAccelerationInputs) return;

        var clamped = Math.Clamp(value, 0.01, 1.0);
        var roundedPercent = Math.Round(clamped * 100.0, 0);

        _syncingAccelerationInputs = true;
        AccelerationSliderPercent = roundedPercent;
        AccelerationSliderFraction = roundedPercent / 100.0;
        _syncingAccelerationInputs = false;
    }

    partial void OnAccelerationSliderPercentChanged(double value)
    {
        if (_syncingAccelerationInputs) return;

        var clamped = Math.Clamp(Math.Round(value, 0), 1.0, 100.0);

        _syncingAccelerationInputs = true;
        AccelerationSliderPercent = clamped;
        AccelerationSliderFraction = clamped / 100.0;
        _syncingAccelerationInputs = false;
    }

    private bool CanSetSpeedSlider => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSetSpeedSlider))]
    private async Task SetSpeedSliderAsync()
    {
        try
        {
            IsBusy = true;

            if (_robotAdapter is not Ur20Adapter ur20)
            {
                uilogger.Error("SetSpeedSlider: Robot adapter is not Ur20Adapter (speed slider not supported).");
                return;
            }

            await ur20.SetSpeedSliderAsync(SpeedSliderFraction, CancellationToken.None);
            uilogger.Info($"Speed slider set to {SpeedSliderFraction:0.000} ({SpeedSliderPercent:0.0}%). Acceleration scaling for step execution is {AccelerationSliderFraction:0.000} ({AccelerationSliderPercent:0.0}%).");
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "SetSpeedSlider failed");
        }
        finally
        {
            IsBusy = false;
        }
    }

}
