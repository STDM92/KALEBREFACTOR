using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using KALEB.Camera_TCP_Communication;
using KALEB.CameraSim.Abstractions;
using KALEB.Contracts;
using KALEB.Coordinates.Orientation;
using KALEB.Workspace;

using Rosendahl.Logging.Ui;
using KALEB.PLC_TCP_Communication;
using KALEB.RobotController;

using NLog;
using Microsoft.Extensions.Options;
using KALEB.RobotController.RobotAdapters.UR20;

namespace KALEB.UI.Wpf;

public partial class MainViewModel : ObservableObject
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly IMoveFrameMapper _mapper;

    // --- graphic ---
    [ObservableProperty] private double _zoom = 0.75;

    // --- existing ---
    [ObservableProperty] private bool _isBusy;

    // --- NEW: sidebar lights ---
    [ObservableProperty] private bool _isConnectedRobot;
    [ObservableProperty] private bool _isEnabledRobot;
    [ObservableProperty] private bool _isEstopRobot;
    [ObservableProperty] private bool _isOnRobot;
    [ObservableProperty] private bool _isPstopRobot;
    [ObservableProperty] private bool _hasErrorRobot;

    // TcpPose (UI-bound, updated throttled on UI thread)
    [ObservableProperty] private Pose3? _latestBasePoseMm;

    // Move end pose
    [ObservableProperty] private Pose3 _endPose = new();

    // --- NEW: sidebar text lines ---
    [ObservableProperty] private string state = "-";
    [ObservableProperty] private string status = "";

    // Pose readout for the sidebar
    [ObservableProperty] private Pose3 _tcpBasePose = new();
    [ObservableProperty] private Pose3 _tcpSlipPose = new();

    // TcpActualTcpForce (UI-bound, updated throttled on UI thread)
    [ObservableProperty] private Pose3? _latestTcpForce = new();
    [ObservableProperty] private Pose3 _tcpActualForce = new();
    [ObservableProperty] private Pose3 _tcpSlipForce = new();

    // Workspace stack information
    [ObservableProperty] private Dictionary<int, StackInfo> _stackInfos = new();

    // Orchestrator states
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRobotActionRunning))]
    [NotifyPropertyChangedFor(nameof(CanConnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanDisconnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanManualUnload))]
    [NotifyPropertyChangedFor(nameof(CanAutoUnload))]
    [NotifyPropertyChangedFor(nameof(CanHomeRobot))]
    [NotifyPropertyChangedFor(nameof(CanStopRobot))]
    [NotifyPropertyChangedFor(nameof(CanLoadWorkspace))]
    private bool isManualUnloadRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRobotActionRunning))]
    [NotifyPropertyChangedFor(nameof(CanConnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanDisconnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanManualUnload))]
    [NotifyPropertyChangedFor(nameof(CanAutoUnload))]
    [NotifyPropertyChangedFor(nameof(CanHomeRobot))]
    [NotifyPropertyChangedFor(nameof(CanStopRobot))]
    [NotifyPropertyChangedFor(nameof(CanLoadWorkspace))]
    private bool isAutoUnloadRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRobotActionRunning))]
    [NotifyPropertyChangedFor(nameof(CanConnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanDisconnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanManualUnload))]
    [NotifyPropertyChangedFor(nameof(CanAutoUnload))]
    [NotifyPropertyChangedFor(nameof(CanHomeRobot))]
    [NotifyPropertyChangedFor(nameof(CanStopRobot))]
    [NotifyPropertyChangedFor(nameof(CanLoadWorkspace))]
    private bool isHomingRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRobotActionRunning))]
    [NotifyPropertyChangedFor(nameof(CanConnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanDisconnectRobot))]
    [NotifyPropertyChangedFor(nameof(CanManualUnload))]
    [NotifyPropertyChangedFor(nameof(CanAutoUnload))]
    [NotifyPropertyChangedFor(nameof(CanHomeRobot))]
    [NotifyPropertyChangedFor(nameof(CanStopRobot))]
    [NotifyPropertyChangedFor(nameof(CanLoadWorkspace))]
    private bool _isRobotConnectRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanManualUnload))]
    [NotifyPropertyChangedFor(nameof(CanAutoUnload))]
    private bool _isPlcModeActive;

    public bool IsAnyRobotActionRunning =>
        IsManualUnloadRunning || IsAutoUnloadRunning || IsHomingRunning || IsRobotConnectRunning;

    public bool CanConnectRobot => !IsConnectedRobot && !IsRobotConnectRunning;
    public bool CanDisconnectRobot => IsConnectedRobot && !IsAnyRobotActionRunning;
    public bool CanManualUnload => IsConnectedRobot && !IsAnyRobotActionRunning && !IsPlcModeActive;
    public bool CanAutoUnload => IsConnectedRobot && !IsAnyRobotActionRunning && !IsPlcModeActive;
    public bool CanHomeRobot => IsConnectedRobot && !IsAnyRobotActionRunning;

    public bool CanStopRobot => IsConnectedRobot && IsAnyRobotActionRunning;
    public bool CanLoadWorkspace => IsConnectedRobot && !IsAnyRobotActionRunning && !IsPlcModeActive;


    // ==============================
    // Coalescing/throttling support
    // ==============================
    private readonly DispatcherTimer _uiUpdateTimer;
    private readonly TimeSpan _uiUpdateInterval = TimeSpan.FromMilliseconds(50); // 20 Hz

    private readonly object _poseLock = new();
    private Pose3? _poseLatest;
    private int _poseDirty;

    private readonly object _forceLock = new();
    private Pose3? _forceLatest;
    private int _forceDirty;

    private readonly object _stateLock = new();
    private RobotState _stateLatest = RobotState.AllOff;
    private int _stateDirty;

    // Throttled overlay pose update (raised on UI thread on the same tick)
    public event Func<TcpPose[], Task>? TcpPoseOverlayUpdated;

    // Camera Communication
    private readonly ICameraComService _cameraComService;
    private readonly ICameraCommandService _cameraCommandService;
    private readonly ICameraCalibrationService _cameraCalibrationService;

    public CameraComConfig CameraConfig => _cameraComService.ComConfig;
    public RelisteCameraState RelisteCameraState => _cameraComService.State;

    // PLC Communication
    private readonly IPlcComService _plcComService;
    public PlcComConfig PlcConfig => _plcComService.ComConfig;
    public PlcState PlcState => _plcComService.State;
    public PlcReceiveData PlcReceiveData => _plcComService.ReceiveData;
    public PlcSendData PlcSendData => _plcComService.SendData;

    // UR Communication (from appsettings: "UrCom")
    public UrOptions UrCom { get; }
    private readonly IRobotLink _robotLink;

    // Log
    public LogListViewModel LogListVm { get; }

    public MainViewModel(
        IMoveFrameMapper mapper,
        IPlcComService plcComService,
        ICameraComService cameraComService,
        ICameraCommandService cameraCommandService,
        ICameraCalibrationService cameraCalibrationService,
        LogListViewModel logListVm,
        IOptions<UrOptions> urOptions,
        IRobotLink robotLink)
    {
        LogListVm = logListVm;
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _cameraComService = cameraComService ?? throw new ArgumentNullException(nameof(cameraComService));
        _cameraCommandService = cameraCommandService ?? throw new ArgumentNullException(nameof(cameraCommandService));
        _cameraCalibrationService = cameraCalibrationService ?? throw new ArgumentNullException(nameof(cameraCalibrationService));
        _plcComService = plcComService ?? throw new ArgumentNullException(nameof(plcComService));
        _robotLink = robotLink;

        UrCom = (urOptions ?? throw new ArgumentNullException(nameof(urOptions))).Value;

        _plcComService.State.PropertyChanged += PlcState_PropertyChanged;
        _cameraComService.State.PropertyChanged += CameraState_PropertyChanged;

        _uiUpdateTimer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
        {
            Interval = _uiUpdateInterval
        };
        _uiUpdateTimer.Tick += UiUpdateTimerOnTick;
        _uiUpdateTimer.Start();
    }

    // Called from Orchestrator when RobotStateChanged fires (background thread)
    public void ApplyRobotState(RobotState s)
    {
        lock (_stateLock) { _stateLatest = s; }
        System.Threading.Interlocked.Exchange(ref _stateDirty, 1);
    }

    private void UiUpdateTimerOnTick(object? sender, EventArgs e)
    {

        // --- state ---
        if (System.Threading.Interlocked.Exchange(ref _stateDirty, 0) == 1)
        {
            RobotState s;
            lock (_stateLock) { s = _stateLatest; }

            IsConnectedRobot = s.Connected;
            IsEnabledRobot = s.Enabled;
            IsOnRobot = s.PowerOn;
            IsEstopRobot = s.EStop;
            IsPstopRobot = s.ProtectiveStop;
            HasErrorRobot = s.Fault;

            OnPropertyChanged(nameof(CanConnectRobot));
            OnPropertyChanged(nameof(CanDisconnectRobot));
            OnPropertyChanged(nameof(CanManualUnload));
            OnPropertyChanged(nameof(CanAutoUnload));
            OnPropertyChanged(nameof(CanHomeRobot));
            OnPropertyChanged(nameof(CanStopRobot));
            OnPropertyChanged(nameof(CanLoadWorkspace));
            NotifyOnUiThread(() => CalibrateCameraCommand.NotifyCanExecuteChanged());
        }

        // --- pose ---

        var basePose = _robotLink.LatestTcpPoseBaseFrame;
        if (basePose is { } p)
        {
            LatestBasePoseMm = p;

            TcpBasePose.X = p.X;
            TcpBasePose.Y = p.Y;
            TcpBasePose.Z = p.Z;
            TcpBasePose.Rx = p.Rx;
            TcpBasePose.Ry = p.Ry;
            TcpBasePose.Rz = p.Rz;
        }
        else
        {
            //clear UI when no pose available
            LatestBasePoseMm = Pose3.Zero;
        }

        var slipsheetPose = _robotLink.LatestTcpPoseSlipsheetFrame;
        if (slipsheetPose is { } sp)
        {

            TcpSlipPose.X = sp.X;
            TcpSlipPose.Y = sp.Y;
            TcpSlipPose.Z = sp.Z;
            TcpSlipPose.Rx = sp.Rx;
            TcpSlipPose.Ry = sp.Ry;
            TcpSlipPose.Rz = sp.Rz;

            try
            {
                var spin = TipDownSpin.FromUrRotVecRad(sp.Rx, sp.Ry, sp.Rz);
                var uiPose = new TcpPose(sp.X, sp.Y, spin);
                var h = TcpPoseOverlayUpdated;
                if (h is not null) _ = h(new[] { uiPose });
            }
            catch
            {
                TcpSlipPose.X = Pose3.Zero.X;
                TcpSlipPose.Y = Pose3.Zero.Y;
                TcpSlipPose.Z = Pose3.Zero.Z;
                TcpSlipPose.Rx = Pose3.Zero.Rx;
                TcpSlipPose.Ry = Pose3.Zero.Ry;
                TcpSlipPose.Rz = Pose3.Zero.Rz;
            }
        }


        // --- force ---
        var slipForce = _robotLink.LatestTcpForceSlipsheetFrame;
        if (slipForce is { } f)
        {
            LatestTcpForce = f;
            TcpSlipForce.X = f.X;
            TcpSlipForce.Y = f.Y;
            TcpSlipForce.Z = f.Z;
            TcpSlipForce.Rx = f.Rx;
            TcpSlipForce.Ry = f.Ry;
            TcpSlipForce.Rz = f.Rz;
        }

    }

    // PLC commands
    private bool CanConnectPlc => !PlcState.IsConnected;

    [RelayCommand(CanExecute = nameof(CanConnectPlc))]
    private async Task StartPlcComAsync() => await _plcComService.StartAsync();

    [RelayCommand]
    private async Task StopPlcComAsync() => await _plcComService.StopAsync();

    private void PlcState_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlcState.IsConnected))
        {
            NotifyOnUiThread(() =>
            {
                StartPlcComCommand.NotifyCanExecuteChanged();
            });
        }
    }


    // Camera commands
    private bool CanConnectCamera => !RelisteCameraState.Connect;

    [RelayCommand(CanExecute = nameof(CanConnectCamera))]
    private async Task StartCameraComAsync() => await _cameraComService.StartAsync();

    [RelayCommand]
    private async Task StopCameraComAsync() => await _cameraComService.StopAsync();

    private bool CanCalibrateCamera =>
        RelisteCameraState is { CameraOn: true, CalibrationActive: false }; //&& IsOnRobot;

    [RelayCommand(CanExecute = nameof(CanCalibrateCamera))]
    private async Task CalibrateCamera() =>
        await _cameraCalibrationService.DoCalibrationSequence();

    private void CameraState_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is
            nameof(RelisteCameraState.Connect))
        {
            NotifyOnUiThread(() =>
            {
                StartCameraComCommand.NotifyCanExecuteChanged();;
            });
        }
        else if (e.PropertyName is
            nameof(RelisteCameraState.CameraOn) or
            nameof(RelisteCameraState.CalibrationActive))
        {
            NotifyOnUiThread(() =>
            {
                CalibrateCameraCommand.NotifyCanExecuteChanged();
            });
        }
    }

    [RelayCommand]
    private void OpenStackInfoDialog()
    {
        try
        {
            var dialog = new StackInfoDialog(StackInfos);
            dialog.Show();
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to open stack info dialog!");
        }
    }

    private static void NotifyOnUiThread(Action action)
    {
        var dispatcher = Application.Current.Dispatcher;

        if (dispatcher.CheckAccess())
            action();
        else
            dispatcher.Invoke(action);
    }
}
