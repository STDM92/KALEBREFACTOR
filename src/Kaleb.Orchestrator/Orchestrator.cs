using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using KALEB.Camera_TCP_Communication;
using KALEB.ImageProcessor;
using KALEB.Pathfinding;
using KALEB.PLC_TCP_Communication;
using KALEB.RobotController;
using KALEB.UI.Wpf;
using KALEB.Workspace;

using NLog;

namespace KALEB.Orchestrator;

public sealed class Orchestrator
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger UiLogger = LogManager.GetLogger("UiLogger");

    readonly bool _isDebug = false;

    private readonly ICameraCommandService _cameraCommandService;
    private readonly Func<MainWindow> _createMainWindow;
    private readonly IStackImageProcessor _imageProcessor;
    private readonly IMoveFrameMapper _mapper;
    private readonly IPathPlanningService _planner;

    // --- PLC Communication ---
    private readonly IPlcComService _plcComService;
    private readonly PushFlowExecutor _pushFlow;
    private readonly IRobotAdapter _robotAdapter;
    private readonly IRobotController _robotController;
    private readonly IRobotLink _robotLink;
    private readonly IStepPlanner _stepPlanner;
    private readonly IWorkspaceLoader _workspaceLoader;
    private readonly PlcReceiveData _plcRecv;
    private readonly PlcSendData _plcSend;

    // --- Auto-unload / Homing ---
    private CancellationTokenSource? _autoUnloadCts;
    private CancellationTokenSource? _homingCts;
    private bool _clampRegionOccupied = false;
    private bool _lastPlcRequestTransfer;
    private bool _lastPlcClampState;

    // --- UI wiring ---
    private Func<TcpPose[], Task>? _onOverlay;
    private EventHandler<RobotInterruptedEventArgs>? _onRobotInterrupted;
    private EventHandler<RobotStateChangedEventArgs>? _onState;
    private CancellationTokenSource? _plcUnloadCts;

    // --- Restart flags ---
    private RobotInterruptionReason _restartReason;
    private int _restartRequested; // 0/1
    private CancellationTokenSource? _runCts;

    // --- Workspace ---
    private string? _snapshotPath;
    private WorkspaceModel? _ws;

    // --- PLC state ---
    private PlcWorkspaceRefreshState _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.Ready;

    public Orchestrator(
        IPathPlanningService planner,
        IRobotController robotController,
        IRobotLink robotLink,
        IWorkspaceLoader workspaceLoader,
        IStackImageProcessor imageProcessor,
        ICameraCommandService cameraCommandService,
        Func<MainWindow> createMainWindow,
        IStepPlanner stepPlanner,
        PushFlowExecutor pushFlow,
        IMoveFrameMapper mapper,
        IRobotAdapter robotAdapter,
        IPlcComService plcComService)
    {
        _planner = planner;
        _robotController = robotController;
        _robotLink = robotLink;
        _workspaceLoader = workspaceLoader;
        _imageProcessor = imageProcessor;
        _createMainWindow = createMainWindow;
        _cameraCommandService = cameraCommandService ?? throw new ArgumentNullException(nameof(cameraCommandService));
        _stepPlanner = stepPlanner ?? throw new ArgumentNullException(nameof(stepPlanner));
        _pushFlow = pushFlow ?? throw new ArgumentNullException(nameof(pushFlow));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _robotAdapter = robotAdapter ?? throw new ArgumentNullException(nameof(robotAdapter));
        _plcComService = plcComService ?? throw new ArgumentNullException(nameof(plcComService));
        _plcRecv = _plcComService.ReceiveData;
        _plcSend = _plcComService.SendData;

        Logger.Debug("Orchestrator constructed");
    }

    public MainWindow CreateMainWindow()
    {
        var win = _createMainWindow();
        var vm = (MainViewModel)win.DataContext;

        vm.ApplyRobotState(RobotState.AllOff);

        _onState = (_, e) => { UiAsync(win, () => vm.ApplyRobotState(e.State)).Forget(UiLogger); };

        _onRobotInterrupted = (_, e) =>
        {
            Interlocked.Exchange(ref _restartRequested, 1);
            _restartReason = e.Reason;

            UiLogger.Warn(
                $"Robot interrupted. Reason={e.Reason}, InterruptedActiveRun={e.InterruptedActiveRun}, WorkspaceInvalidated={e.WorkspaceInvalidated}");
        };

        _onOverlay = async poses =>
        {
            try
            {
                await win.ShowTcpPosesAsync(poses);
            }
            catch
            {
                /* ignore UI shutdown race */
            }
        };

        vm.TcpPoseOverlayUpdated += _onOverlay;

        _robotLink.RobotStateChanged += _onState;
        _robotController.RobotInterrupted += _onRobotInterrupted;

        win.Closed += (_, _) =>
        {
            if (_onState != null)
            {
                _robotLink.RobotStateChanged -= _onState;
            }

            if (_onRobotInterrupted != null)
            {
                _robotController.RobotInterrupted -= _onRobotInterrupted;
            }

            if (_onOverlay != null)
            {
                vm.TcpPoseOverlayUpdated -= _onOverlay;
            }

            _autoUnloadCts?.Cancel();
            _homingCts?.Cancel();
            _runCts?.Cancel();
            _plcUnloadCts?.Cancel();
        };

        win.LoadWorkspaceRequested += async (_, _) =>
            await TriggerCameraAndLoadWorkspaceAsync(win, CancellationToken.None, true);

        win.ConnectRequested += async (_, _) =>
        {
            await UiAsync(win, () => vm.IsRobotConnectRunning = true);
            try
            {
                await _robotLink.ConnectAsync().ConfigureAwait(false);
                await _robotController.CaptureTcpForceZeroAsync(TimeSpan.FromSeconds(2), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "Connection to robot failed!");
            }
            finally
            {
                await UiAsync(win, () => vm.IsRobotConnectRunning = false);
            }
        };

        win.DisconnectRequested += async (_, _) =>
        {
            try
            {
                await _robotLink.DisconnectAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "Disconnect from robot failed!");
            }
        };

        win.StopRequested += async (_, _) =>
        {
            try
            {
                _autoUnloadCts?.Cancel();
                await ExecuteStopAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "Stop event failed during executing!");
            }

            try
            {
                if (_ws is not null)
                {
                    await UiAsync(win, () => win.RenderWorkspaceAsync(_ws));
                }
            }
            catch (Exception ex)
            {
                UiLogger.Error(ex, "RenderWorkspace failed!");
            }
        };

        win.ManualUnloadRequested += async (_, _) =>
        {
            if (_plcComService.State.IsConnected)
            {
                UiLogger.Warn("Manual unload is disabled while PLC mode is active.");
                return;
            }

            await HandleSingleUnloadAsync(win);
        };

        win.AutoUnloadRequested += (_, _) =>
        {
            if (_plcComService.State.IsConnected)
            {
                UiLogger.Warn("Auto unload is disabled while PLC mode is active.");
                return;
            }

            var cts = ResetCts(ref _autoUnloadCts);
            _ = HandleAutoUnloadAsync(win, cts.Token);
        };

        win.HomingRequested += (_, _) =>
        {
            var cts = ResetCts(ref _homingCts);
            _ = HandleHoming(win, cts.Token);
        };

        _plcUnloadCts = ResetCts(ref _plcUnloadCts);
        _ = HandlePlcUnloadLoopAsync(win, _plcUnloadCts.Token);

        Logger.Debug("Main window created");
        return win;
    }

    private static CancellationTokenSource ResetCts(ref CancellationTokenSource? cts)
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        return cts;
    }

    private async Task TriggerCameraAndLoadWorkspaceAsync(MainWindow win, CancellationToken ct, bool homeBeforeCamera)
    {
        if (homeBeforeCamera)
        {
            await HandleHoming(win, ct).ConfigureAwait(false);
        }

        if (!_cameraCommandService.CameraState.IsConnected && !_isDebug)
        {
            UiLogger.Error("Camera not connected. Workspace could not be loaded. Connect camera and try again.");
            return;
        }

        try
        {
            if (!_isDebug)
            {
                _snapshotPath = await _cameraCommandService.TakePictureAsync(ct).ConfigureAwait(false);
            }
            else
            {
                _snapshotPath = @"debugWorkspace.json";
            }

            if (string.IsNullOrWhiteSpace(_snapshotPath))
            {
                UiLogger.Error("Camera did not return a snapshot path. Workspace could not be loaded.");
                return;
            }

            _ws = await LoadWorkspaceAsync(_snapshotPath, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            if (_ws is null)
            {
                UiLogger.Error("Workspace load returned null.");
                return;
            }

            _ws.MarkValidForExecution();

            var ws = _ws;
            var coloredScene = _imageProcessor.CreateColoredWorkspaceScene(1.0f, _ws);

            await UiAsync(win, () =>
            {
                if (win.DataContext is MainViewModel mvm)
                {
                    mvm.StackInfos = ws.StacksById;
                }
            });

            await UiAsync(win, () => win.ShowWorkspaceImageAsync(coloredScene));
            await UiAsync(win, () => win.RenderWorkspaceAsync(ws));
        }
        catch (OperationCanceledException)
        {
            UiLogger.Info("Generate/load canceled or timed out.");
            throw;
        }
        catch (Exception ex)
        {
            UiLogger.Error(ex, "Workspace could not be loaded! See error trace for details.");
            throw;
        }
    }

    private async Task HandleSingleUnloadAsync(MainWindow win)
    {
        var vmMain = (MainViewModel)win.DataContext;
        var workspace = _ws ?? new WorkspaceModel();

        if (!_cameraCommandService.CameraState.IsConnected)
        {
            UiLogger.Warn("Camera not connected. Connect camera and try again.");
            return;
        }

        try
        {
            await UiAsync(win, () => vmMain.IsManualUnloadRunning = true);

            var vm = new RobotSingleStepViewModel(
                workspace,
                _planner,
                _stepPlanner,
                _pushFlow,
                _mapper,
                _robotController,
                _robotAdapter,
                _robotLink,
                _cameraCommandService,
                LoadWorkspaceRequiredAsync);

            var dlg = new RobotSingleStepWindow(vm) { Owner = win };

            dlg.Closed += async (_, _) =>
            {
                try
                {
                    await UiAsync(win, () => vmMain.IsManualUnloadRunning = false);
                }
                catch
                {
                    /* ignore shutdown race */
                }
            };

            dlg.Show();
        }
        catch (Exception ex)
        {
            UiLogger.Error(ex, "Could not open RobotSingleStepWindow");
            await UiAsync(win, () => vmMain.IsManualUnloadRunning = false);
        }
    }

private async Task HandleAutoUnloadAsync(MainWindow win, CancellationToken ct)
{
    var autoUnloadToken = ct;
    var vmMain = await UiAsync(win, () => (MainViewModel)win.DataContext);
    await UiAsync(win, () => vmMain.IsAutoUnloadRunning = true);

    try
    {
        await TriggerCameraAndLoadWorkspaceAsync(win, ct, true).ConfigureAwait(false);
        if (_ws is null)
        {
            Logger.Error("Workspace not loaded.");
            return;
        }

        MotionPlanResult? currentMotion = null;

        while (!ct.IsCancellationRequested)
        {
            if (await EnsureWorkspaceReadyForExecutionAsync(win, ct).ConfigureAwait(false))
            {
                if (_ws is null)
                    return;

                currentMotion = null; // invalidate any preplanned motion
                continue;
            }

            if (_ws is null)
                return;

            if (!HasAvailableStacks(_ws))
            {
                await HandleHoming(win, ct).ConfigureAwait(false);
                Logger.Info("No stacks available. Auto unload finished.");
                break;
            }

            // If no preplanned motion is available, plan now
            if (currentMotion is null)
            {
                currentMotion = await Task.Run(() => _planner.BuildMotionPlan(_ws, ct), ct).ConfigureAwait(false);

                if (!currentMotion.Success)
                {
                    UiLogger.Error($"Planning failed: {currentMotion.FailureReason}.");
                    break;
                }
            }

            await UiAsync(win, () => win.ShowWorkspaceImageAsync(currentMotion.UiWorkspaceImageByte));

            var runCts = ResetCts(ref _runCts);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, runCts.Token);
            var runAttemptToken = linked.Token;

            Task<MotionPlanResult>? nextMotionTask = null;

            try
            {

                // Start next planning in parallel from predicted workspace
                if (_ws is not null && currentMotion.NewWorkspaceImageByte is { Length: > 0 })
                {
                    var predictedWorkspace = BuildPredictedWorkspaceForNextPlan(_ws, currentMotion);
                    nextMotionTask = Task.Run(() =>
                        _planner.BuildMotionPlan(predictedWorkspace, linked.Token),
                        linked.Token);
                }

                var run = await _robotController.RunPlannedPathAsync(currentMotion, linked.Token).ConfigureAwait(false);

                if (!run.Success && !linked.IsCancellationRequested)
                {
                    UiLogger.Error($"Robot run failed: {run.Error}.");
                    break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (autoUnloadToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                UiLogger.Warn($"Robot run canceled due to {_restartReason}. Waiting until ready and restarting...");

                await EnsureWorkspaceReadyForExecutionAsync(win, autoUnloadToken).ConfigureAwait(false);

                if (_ws is null)
                    return;

                currentMotion = null; // discard preplanned motion
                continue;
            }

            if (runAttemptToken.IsCancellationRequested ||
                Interlocked.CompareExchange(ref _restartRequested, 0, 0) == 1)
            {
                UiLogger.Warn(
                    $"Run finished but restart is requested (reason: {_restartReason}). Restarting sequence.");

                await EnsureWorkspaceReadyForExecutionAsync(win, autoUnloadToken).ConfigureAwait(false);

                if (_ws is null)
                    return;

                currentMotion = null; // discard preplanned motion
                continue;
            }

            if (_ws.RemoveStack(currentMotion.PickedStackId))
            {

                if (currentMotion.NewWorkspaceImageByte is { Length: > 0 })
                {
                    _ws.ReplacePng(currentMotion.NewWorkspaceImageByte);
                }
                Logger.Info($"Removed stack {currentMotion.PickedStackId} from workspace and updated workspace image.");
            }

            await UiAsync(win, () => win.RenderWorkspaceAsync(_ws));

            // Consume preplanned motion for next loop iteration
            if (nextMotionTask is not null)
            {
                var nextMotion = await nextMotionTask.ConfigureAwait(false);

                if (nextMotion.Success)
                {
                    currentMotion = nextMotion;
                }
                else
                {
                    currentMotion = null;
                    Logger.Warn($"Preplanning next motion failed: {nextMotion.FailureReason}");
                }
            }
            else
            {
                currentMotion = null;
            }
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        throw;
    }
    catch (OperationCanceledException)
    {
        UiLogger.Info("Auto unload canceled.");
    }
    catch (Exception ex)
    {
        UiLogger.Error(ex, "Auto unload failed!");
    }
    finally
    {
        await UiAsync(win, () => vmMain.IsAutoUnloadRunning = false);
    }
}
    private async Task HandleHoming(MainWindow win, CancellationToken ct)
    {
        var vmMain = await UiAsync(win, () => (MainViewModel)win.DataContext);
        await UiAsync(win, () => vmMain.IsHomingRunning = true);

        try
        {
            await _robotController.RunHomingSequence(ct).ConfigureAwait(false);
            await _robotController.CaptureTcpForceZeroAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);

            if (_ws is not null)
            {
                await UiAsync(win, () => win.RenderWorkspaceAsync(_ws));
            }
        }
        catch (OperationCanceledException)
        {
            UiLogger.Info("Homing was canceled.");
            throw;
        }
        catch (Exception ex)
        {
            UiLogger.Error(ex, "Homing stopped!");
            throw;
        }
        finally
        {
            await UiAsync(win, () => vmMain.IsHomingRunning = false);
        }
    }

    private async Task ExecuteStopAsync()
    {
        try
        {
            await _robotController.StopRobotAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            UiLogger.Fatal(ex, "Stop failed!");
        }
    }

    private async Task<WorkspaceModel?> LoadWorkspaceAsync(string snapshotPath, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        if (string.IsNullOrWhiteSpace(snapshotPath))
        {
            UiLogger.Warn("No snapshot path provided.");
            return null;
        }

        var ws = await _workspaceLoader.LoadJsonToWorkspace(snapshotPath, cts.Token).ConfigureAwait(false);
        Logger.Debug($"{snapshotPath} loaded to workspace.");
        return ws;
    }

    private static Task UiAsync(MainWindow win, Action action)
    {
        return win.Dispatcher.InvokeAsync(action).Task;
    }

    private static Task<T> UiAsync<T>(MainWindow win, Func<T> func)
    {
        return win.Dispatcher.InvokeAsync(func).Task;
    }

    private static Task UiAsync(MainWindow win, Func<Task> func)
    {
        return win.Dispatcher.InvokeAsync(func).Task.Unwrap();
    }

    private async Task<WorkspaceModel> LoadWorkspaceRequiredAsync(
        string snapshotPath,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var ws = await LoadWorkspaceAsync(snapshotPath, timeout, ct).ConfigureAwait(false);
        if (ws is null)
        {
            throw new InvalidOperationException($"Workspace could not be loaded from '{snapshotPath}'.");
        }

        return ws;
    }

    private async Task<bool> EnsureWorkspaceReadyForExecutionAsync(MainWindow win, CancellationToken ct)
    {
        var restartRequestedNow = Interlocked.CompareExchange(ref _restartRequested, 0, 0) == 1;
        var workspaceInvalidatedFromRobot = _robotController.IsWorkspaceInvalidated;

        var workspaceInvalidated = workspaceInvalidatedFromRobot;
        var workspaceMissingOrInvalid = _ws is null || !_ws.IsValidForExecution;


        if (!restartRequestedNow && !workspaceInvalidated && !workspaceMissingOrInvalid)
        {
            return false;
        }

        if (restartRequestedNow && !workspaceInvalidated && !workspaceMissingOrInvalid)
        {
            UiLogger.Warn($"Execution restart requested due to {_restartReason}. Waiting for system ready.");
        }

        if (workspaceInvalidated)
        {
            _ws?.MarkInvalidForExecution();
        }

        await _robotController.WaitUntilSystemReadyAsync(ct).ConfigureAwait(false);

        if (_ws is null || !_ws.IsValidForExecution || _robotController.IsWorkspaceInvalidated)
        {
            var reason =
                _ws is null
                    ? "workspace is null"
                    : !_ws.IsValidForExecution
                        ? "workspace is marked invalid for execution"
                        : "robot controller invalidated workspace";

            UiLogger.Warn($"Workspace refresh required before execution because {reason}.");

            await HandleHoming(win, ct).ConfigureAwait(false);
            await TriggerCameraAndLoadWorkspaceAsync(win, ct, false).ConfigureAwait(false);

            if (_robotController.IsWorkspaceInvalidated)
            {
                _robotController.AcknowledgeWorkspaceInvalidation();
            }

            _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.Ready;
        }

        Interlocked.Exchange(ref _restartRequested, 0);
        _restartReason = RobotInterruptionReason.None;
        return true;
    }

    // --- PLC Unload Logic and Helpers ---

private async Task HandlePlcUnloadLoopAsync(MainWindow win, CancellationToken ct)
{
    const int pollDelayMs = 100;

    // This state variable holds our look-ahead pipeline task across PLC cycles!
    Task<MotionPlanResult>? nextPlcMotionTask = null;

    try
    {
        ResetPlcOutputs();
        _lastPlcRequestTransfer = false;
        _lastPlcClampState = false;

        //check if PLC request stack was on before connecting, wait until new high edge is detected
        bool requireRequestLowOnConnect = true;
        bool loggedRequestHighWarning = false;
        bool isFirstReadDone = false;

        while (!ct.IsCancellationRequested)
        {
            var plcConnected = _plcComService.State.IsConnected;
            await SetPlcModeUiAsync(win, plcConnected);

            MirrorPlcModes();

            if (!plcConnected)
            {
                ResetPlcOutputs();
                _lastPlcRequestTransfer = false;
                nextPlcMotionTask = null;
                isFirstReadDone = false;
                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);

                requireRequestLowOnConnect = true;
                loggedRequestHighWarning = false;

                continue;
            }
            if (_plcRecv.LiveTickCnt == 0 && !isFirstReadDone)
            {
                await Task.Delay(pollDelayMs, ct);
                continue;
            }
            isFirstReadDone = true;

            // --- NEW: Edge detection for Clamp State Change ---
            if (_plcRecv.SlipsheetClampsActive != _lastPlcClampState)
            {
                // 1. Immediately update the tracker so this only fires once per change!
                _lastPlcClampState = _plcRecv.SlipsheetClampsActive;

                UiLogger.Info($"Slipsheet clamp state changed to: {_lastPlcClampState}. Invalidating workspace and pre-planned paths.");

                // 2. Drop the Ready signal immediately
                _plcSend.ReadyForSlipsheetClamp = false;

                // 3. Invalidate workspace to force a new picture
                if (_ws is not null)
                {
                    _ws.MarkInvalidForExecution();
                }

                // 4. Invalidate the look-ahead path since the physical environment just changed
                nextPlcMotionTask = null;
            }
            // --------------------------------------------------

            if (requireRequestLowOnConnect)
            {
                if (_plcRecv.RequestTransfer)
                {
                    _plcSend.ErrGeneral = true;

                    // Log only once to avoid spamming the log file every 100ms
                    if (!loggedRequestHighWarning)
                    {
                        UiLogger.Warn("PLC connected but RequestTransfer is already HIGH. Setting ErrGeneral and waiting for signal to drop.");
                        loggedRequestHighWarning = true;
                    }

                    await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                    continue; // Skip the rest of the loop until the signal goes low
                }
                else
                {
                    if (loggedRequestHighWarning)
                    {
                        UiLogger.Info("RequestTransfer dropped low. Clearing ErrGeneral and arming for new requests.");
                    }

                    _plcSend.ErrGeneral = false;
                    requireRequestLowOnConnect = false; // We are now safe to look for real flanks
                }
            }

            if (_ws is not null && !_plcRecv.EStopOk)
            {
                _ws.MarkInvalidForExecution();
                nextPlcMotionTask = null; // INVALIDATE: E-Stop hit
            }

            var validAutomaticRequest =
                _plcRecv.Automatic &&
                _plcRecv.EnTransfer &&
                _plcRecv.RequestTransfer;


            if (!_plcRecv.EnTransfer)
            {
                _plcSend.TransferFinished = false;
                _plcSend.TransferActive = false;
                _lastPlcRequestTransfer = false;
                nextPlcMotionTask = null; // INVALIDATE: Transfer disabled

                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                continue;
            }

            if (!_plcRecv.RequestTransfer && !_plcSend.TransferActive)
            {
                _lastPlcRequestTransfer = false;
                _plcSend.TransferFinished = false;
                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                continue;
            }

            if (!_plcRecv.RequestTransfer)
            {
                _lastPlcRequestTransfer = false;
                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                continue;
            }

            if (!validAutomaticRequest)
            {
                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                continue;
            }

            if (_lastPlcRequestTransfer)
            {
                await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
                continue;
            }

            _lastPlcRequestTransfer = true;
            _plcSend.TransferActive = true;
            _plcSend.TransferFinished = false;
            _plcSend.SheetEmpty = false;
            _plcSend.ErrGeneral = false;
            _plcSend.ErrTransferBlocked = false;
            _plcSend.ErrInvalidState = false;
            _plcSend.ErrPalletNotInPos = false;
            _plcSend.ErrCameraCommunication = false;

            UiLogger.Info("PLC requested new stack transfer. Executing unload cycle.");

            try
            {
                MotionPlanResult? currentMotion = null;

                // 1. Unwrap the pre-planned task if we have one
                if (nextPlcMotionTask is not null)
                {
                    try
                    {
                        currentMotion = await nextPlcMotionTask.ConfigureAwait(false);
                        if (!currentMotion.Success)
                        {
                            currentMotion = null; // Fallback to synchronous planning if it failed in the background
                            Logger.Warn($"Background pre-planning failed ({currentMotion?.FailureReason}). Will plan synchronously.");
                        }
                    }
                    catch (Exception ex)
                    {
                        currentMotion = null;
                        Logger.Warn(ex, "Background pre-planning threw an exception. Will plan synchronously.");
                    }
                }

                // 2. Execute the cycle and capture BOTH the result and the task for the NEXT cycle
                var (result, newlyPlannedTask) = await ExecuteSingleUnloadCycleAsync(win, currentMotion, ct).ConfigureAwait(false);

                // 3. Store the look-ahead task for the next iteration
                nextPlcMotionTask = newlyPlannedTask;
                _plcSend.TransferActive = false;
                if (!_plcRecv.SlipsheetClampsActive)
                {
                    _clampRegionOccupied = IsClampRegionOccupied();
                    _plcSend.ReadyForSlipsheetClamp = !_clampRegionOccupied;
                }
                else
                {
                    // If the clamps are already active, we drop the 'Ready' signal.
                    _plcSend.ReadyForSlipsheetClamp = false;
                }

                switch (result)
                {
                    case PlcUnloadCycleResult.Success:
                        _plcSend.TransferFinished = true;
                        _plcSend.NoUnloadableStacksLeft = false;
                        _plcSend.SheetEmpty = false;
                        _plcSend.ErrGeneral = false;
                        _plcSend.ErrTransferBlocked = false;
                        _plcSend.ErrInvalidState = false;
                        _plcSend.ErrPalletNotInPos = false;
                        _plcSend.ErrNoPathFound = false;
                        break;

                    case PlcUnloadCycleResult.CompletedNoUnloadableStacks:
                        _plcSend.TransferFinished = true;
                        _plcSend.NoUnloadableStacksLeft = true;
                        _plcSend.SheetEmpty = false;
                        _plcSend.ErrGeneral = false;
                        _plcSend.ErrTransferBlocked = false;
                        _plcSend.ErrInvalidState = false;
                        _plcSend.ErrPalletNotInPos = false;
                        _plcSend.ErrNoPathFound = false;
                        break;

                    case PlcUnloadCycleResult.CompletedPalletEmpty:
                        _plcSend.TransferFinished = true;
                        _plcSend.NoUnloadableStacksLeft = false;
                        _plcSend.SheetEmpty = true;
                        _plcSend.ErrGeneral = false;
                        _plcSend.ErrTransferBlocked = false;
                        _plcSend.ErrInvalidState = false;
                        _plcSend.ErrPalletNotInPos = false;
                        _plcSend.ErrNoPathFound = false;
                        break;

                    case PlcUnloadCycleResult.PlanningFailed:
                        _plcSend.ErrNoPathFound = true;
                        break;

                    case PlcUnloadCycleResult.Aborted:
                        // leave handshake incomplete; PLC may re-request
                        _plcSend.ErrTransferBlocked = true;
                        break;

                    case PlcUnloadCycleResult.Faulted:
                        _plcSend.ErrGeneral = true;
                        break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _plcSend.TransferActive = false;
                _plcSend.ErrGeneral = true;
                nextPlcMotionTask = null; // INVALIDATE on hard crash
                UiLogger.Error(ex, "PLC unload cycle failed.");
            }

            await Task.Delay(pollDelayMs, ct).ConfigureAwait(false);
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        // normal shutdown
    }
    catch (Exception ex)
    {
        UiLogger.Error(ex, "PLC unload loop failed.");
    }
    finally
    {
        ResetPlcOutputs();

        try
        {
            await SetPlcModeUiAsync(win, false);
        }
        catch
        {
            // ignore UI shutdown race
        }
    }
}

private bool IsClampRegionOccupied()
{
    // Fail safely: If we don't have a workspace, a picture, or clamp definitions,
    // assume the region is occupied to prevent the PLC from firing the clamps blindly.
    if (_ws?.Picture?.ImageBytes == null ||
        _ws.SlipsheetClamps.Count == 0)
    {
        return true;
    }

    // Call the DI Image Processor
    return _imageProcessor.CheckIfClampRegionIsOccupied(_ws);
}
private async Task<(PlcUnloadCycleResult Result, Task<MotionPlanResult>? NextTask)> ExecuteSingleUnloadCycleAsync(
    MainWindow win,
    MotionPlanResult? preplannedMotion,
    CancellationToken ct)
{
    // EnsureWorkspaceReadyForExecutionAsync returns true if it had to do a refresh/homing/recovery.
    // If it did, our preplanned motion is for an old state and must be destroyed!
    if (await EnsureWorkspaceReadyForExecutionAsync(win, ct).ConfigureAwait(false))
    {
        preplannedMotion = null;
        if (_ws is null) return (PlcUnloadCycleResult.Faulted, null);
    }

    if (_plcWorkspaceRefreshState == PlcWorkspaceRefreshState.HomedWaitingForNextRequestRefresh)
    {
        Logger.Info("PLC request received after homed wait state. Refreshing workspace from camera.");
        await TriggerCameraAndLoadWorkspaceAsync(win, ct, false).ConfigureAwait(false);

        if (_ws is null)
        {
            UiLogger.Error("Workspace reload after homed wait state returned null.");
            return (PlcUnloadCycleResult.Faulted, null);
        }

        preplannedMotion = null; // INVALIDATE: The camera took a new picture!
        _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.Ready;
    }

    if (_ws is null)
    {
        UiLogger.Error("Workspace not loaded.");
        return (PlcUnloadCycleResult.Faulted, null);
    }

    if (!HasAvailableStacks(_ws))
    {
        if (_plcWorkspaceRefreshState != PlcWorkspaceRefreshState.HomedWaitingForNextRequestRefresh)
        {
            Logger.Info("No unloadable stacks available. Homing and waiting for next request.");
            await HandleHoming(win, ct).ConfigureAwait(false);
            _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.HomedWaitingForNextRequestRefresh;
        }

        return HasAnyStacks(_ws)
            ? (PlcUnloadCycleResult.CompletedNoUnloadableStacks, null)
            : (PlcUnloadCycleResult.CompletedPalletEmpty, null);
    }

    // If we invalidated the preplanned motion (or didn't have one), plan it now.
    if (preplannedMotion is null)
    {
        preplannedMotion = await Task.Run(() => _planner.BuildMotionPlan(_ws, ct), ct).ConfigureAwait(false);
    }

    if (!preplannedMotion.Success)
    {
        UiLogger.Error($"Planning failed: {preplannedMotion.FailureReason}.");
        await UiAsync(win, () => win.ShowWorkspaceImageAsync(preplannedMotion.UiWorkspaceImageByte));
        return (PlcUnloadCycleResult.PlanningFailed, null);
    }

    await UiAsync(win, () => win.ShowWorkspaceImageAsync(preplannedMotion.UiWorkspaceImageByte));

    var runCts = ResetCts(ref _runCts);
    using var watcherCts = new CancellationTokenSource();
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, runCts.Token);
    var runAttemptToken = linked.Token;

    var plcAbortWatcher = Task.Run(async () =>
    {
        try
        {
            while (!watcherCts.Token.IsCancellationRequested && !runAttemptToken.IsCancellationRequested)
            {
                if (!_plcComService.State.IsConnected)
                {
                    UiLogger.Warn("PLC disconnected during active unload cycle. Canceling active run.");
                    runCts.Cancel();
                    _ws.MarkInvalidForExecution();
                    break;
                }

                if (!_plcComService.ReceiveData.EnTransfer)
                {
                    await _robotController.StopRobotAsync().ConfigureAwait(false);
                    UiLogger.Warn("PLC EnTransfer dropped during active unload cycle. Canceling active run.");
                    runCts.Cancel();
                    _ws.MarkInvalidForExecution();
                    break;
                }

                await Task.Delay(50, watcherCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown of watcher
        }
        catch (Exception ex)
        {
            UiLogger.Error(ex, "PLC abort watcher failed.");
            runCts.Cancel();
        }
    }, CancellationToken.None);

    Task<MotionPlanResult>? nextMotionTask = null;

    try
    {
        // Start next planning in parallel from predicted workspace
        // Important: We pass the main 'ct' to the Task.Run, NOT the 'linked.Token',
        // because the 'linked' CancellationTokenSource is disposed at the end of this method!
        if (_ws is not null && preplannedMotion.NewWorkspaceImageByte is { Length: > 0 })
        {
            var predictedWorkspace = BuildPredictedWorkspaceForNextPlan(_ws, preplannedMotion);
            nextMotionTask = Task.Run(() =>
                _planner.BuildMotionPlan(predictedWorkspace, ct),
                ct);
        }

        // Fire and await the robot
        var run = await _robotController.RunPlannedPathAsync(preplannedMotion, linked.Token).ConfigureAwait(false);

        if (!run.Success && !linked.IsCancellationRequested)
        {
            UiLogger.Error($"Robot run failed: {run.Error}.");
            return (PlcUnloadCycleResult.Faulted, null);
        }

        var plcRotation = ClampStackRotationForPlc(preplannedMotion.SelectedStackRotationDeg ?? 0);
        Logger.Info($"Sending stack rotation {plcRotation} to PLC.");
        _plcComService.SendData.RotationLastPushedStack = plcRotation;

    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        throw;
    }
    catch (OperationCanceledException)
    {
        UiLogger.Warn($"PLC unload run canceled due to {_restartReason}. Recovering workspace...");
        await EnsureWorkspaceReadyForExecutionAsync(win, ct).ConfigureAwait(false);
        return (PlcUnloadCycleResult.Aborted, null); // Invalidate look-ahead on abort
    }
    finally
    {
        watcherCts.Cancel();

        try
        {
            await plcAbortWatcher.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // normal shutdown of watcher
        }
    }

    if (runAttemptToken.IsCancellationRequested || Interlocked.CompareExchange(ref _restartRequested, 0, 0) == 1)
    {
        UiLogger.Warn($"PLC unload finished but restart is requested (reason: {_restartReason}).");
        await EnsureWorkspaceReadyForExecutionAsync(win, ct).ConfigureAwait(false);
        return (PlcUnloadCycleResult.Aborted, null); // Invalidate look-ahead on abort
    }

    // Apply the predicted state changes to the LIVE workspace now that the robot succeeded
    if (_ws.RemoveStack(preplannedMotion.PickedStackId))
    {
        if (preplannedMotion.NewWorkspaceImageByte is { Length: > 0 })
        {
             _ws.ReplacePng(preplannedMotion.NewWorkspaceImageByte);
        }
        Logger.Info($"Removed stack {preplannedMotion.PickedStackId} from workspace and updated image.");
    }

    await UiAsync(win, () => win.RenderWorkspaceAsync(_ws));

    if (!HasAvailableStacks(_ws))
    {
        Logger.Info("No unloadable stacks remain after successful unload cycle. Homing and waiting for next request.");

        await HandleHoming(win, ct).ConfigureAwait(false);
        _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.HomedWaitingForNextRequestRefresh;

        return HasAnyStacks(_ws)
            ? (PlcUnloadCycleResult.CompletedNoUnloadableStacks, null)
            : (PlcUnloadCycleResult.CompletedPalletEmpty, null);
    }

    _plcWorkspaceRefreshState = PlcWorkspaceRefreshState.Ready;

    // Return the successful cycle AND the background task doing the math for the next one!
    return (PlcUnloadCycleResult.Success, nextMotionTask);
}
    private async Task SetPlcModeUiAsync(MainWindow win, bool isActive)
    {
        await UiAsync(win, () =>
        {
            if (win.DataContext is MainViewModel vm)
            {
                vm.IsPlcModeActive = isActive;
            }
        });
    }

    private void ResetPlcOutputs()
    {
        var send = _plcComService.SendData;

        send.TransferActive = false;
        send.TransferFinished = false;
        send.SheetEmpty = false;
        send.ErrGeneral = false;

        send.ErrGeneral = false;
        send.ErrTransferBlocked = false;
        send.ErrInvalidState = false;
        send.ErrPalletNotInPos = false;
        send.ErrCameraCommunication = false;
    }

    private void MirrorPlcModes()
    {
        var send = _plcComService.SendData;
        var recv = _plcComService.ReceiveData;

        send.Automatic = recv.Automatic;
        send.Manual = recv.Manual;
    }

    private static bool HasAnyStacks(WorkspaceModel ws)
    {
        return ws.StacksById.Count > 0;
    }

    private static bool HasAvailableStacks(WorkspaceModel ws)
    {
        return ws.StacksById.Values.Any(s => s.State == "StackAvailable");
    }
    private static ushort ClampStackRotationForPlc(double rotationDeg)
    {
        var normalized = rotationDeg % 360.0;

        if (normalized > 180.0)
        {
            normalized -= 360.0;
        }
        else if (normalized <= -180.0)
        {
            normalized += 360.0;
        }

        if (normalized > 135.0 || normalized <= -135.0)
        {
            return 0;
        }

        if (normalized > 45.0)
        {
            return 90;
        }

        if (normalized > -45.0)
        {
            return 180;
        }

        return 270;
    }

    private enum PlcUnloadCycleResult
    {
        Success,
        CompletedNoUnloadableStacks,
        CompletedPalletEmpty,
        PlanningFailed,
        Aborted,
        Faulted
    }

    private enum PlcWorkspaceRefreshState
    {
        Ready,
        HomedWaitingForNextRequestRefresh
    }

    private WorkspaceModel CloneWorkspaceForPlanning(WorkspaceModel ws)
    {
        return ws.DeepClone();
    }

    private WorkspaceModel BuildPredictedWorkspaceForNextPlan(
        WorkspaceModel ws,
        MotionPlanResult currentMotion)
    {
        var predicted = CloneWorkspaceForPlanning(ws);
        predicted.RemoveStack(currentMotion.PickedStackId);
        predicted.ReplacePng(currentMotion.NewWorkspaceImageByte);
        return predicted;
    }

}

internal static class TaskExtensions
{
    public static void Forget(this Task task, Logger? log = null)
    {
        task.ContinueWith(t =>
        {
            if (t.IsFaulted && t.Exception is not null)
            {
                log?.Error(t.Exception, "Fire-and-forget task failed.");
            }
        }, TaskScheduler.Default);
    }
}
