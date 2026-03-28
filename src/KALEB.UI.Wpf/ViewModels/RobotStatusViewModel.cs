// KALEB.UI.Wpf/ViewModels/RobotStatusViewModel.cs
using System.ComponentModel;
using System.Runtime.CompilerServices;

using KALEB.Contracts;
using KALEB.Coordinates;
using KALEB.RobotController;

using NLog;

namespace KALEB.UI.Wpf;

public sealed class RobotStatusViewModel : INotifyPropertyChanged
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private bool _hasError;
    private bool _isConnected;
    private bool _isEnabled;
    private bool _isEstop;
    private bool _isOn;
    private bool _isPstop;
    private string _state = "-";
    private string _tcpPoseText = "—";

    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            _isConnected = value;
            OnPropertyChanged();
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            _isEnabled = value;
            OnPropertyChanged();
        }
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            _isOn = value;
            OnPropertyChanged();
        }
    }

    public bool IsEstop
    {
        get => _isEstop;
        set
        {
            _isEstop = value;
            OnPropertyChanged();
        }
    }

    public bool IsPstop
    {
        get => _isPstop;
        set
        {
            _isPstop = value;
            OnPropertyChanged();
        }
    }

    public bool HasError
    {
        get => _hasError;
        set
        {
            _hasError = value;
            OnPropertyChanged();
        }
    }

    public string State
    {
        get => _state;
        set
        {
            _state = value;
            OnPropertyChanged();
        }
    }

    public string TcpPoseText
    {
        get => _tcpPoseText;
        set
        {
            _tcpPoseText = value;
            OnPropertyChanged();
        }
    }

    public Pose3? LatestBasePoseMm { get; private set; }

    public bool HasLivePose => LatestBasePoseMm is not null;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateFrom(RobotState s)
    {
        IsConnected = s.Connected;
        IsEnabled = s.Enabled;
        IsOn = s.PowerOn;
        IsEstop = s.EStop;
        IsPstop = s.ProtectiveStop;
        HasError = s.Fault;

        State = $"Conn={(s.Connected ? 1 : 0)} En={(s.Enabled ? 1 : 0)} Pwr={(s.PowerOn ? 1 : 0)} " +
                $"EStop={(s.EStop ? 1 : 0)} PStop={(s.ProtectiveStop ? 1 : 0)} Fault={(s.Fault ? 1 : 0)}";
    }

    public void UpdatePose(Pose3 p)
    {

        LatestBasePoseMm = p;

        static double Deg(double rad)
        {
            return rad * (180.0 / Math.PI);
        }

        TcpPoseText =
            $"X={p.X:0.0}mm  Y={p.Y:0.0}mm  Z={p.Z:0.0}mm   /n" +
            $"Rx={p.Rx:0.000}radion ({Deg(p.Rx):0.00}°)  /n" +
            $"Ry={p.Ry:0.000}rad ({Deg(p.Ry):0.00}°)  /n" +
            $"Rz={p.Rz:0.000}rad ({Deg(p.Rz):0.00}°)/n";
        OnPropertyChanged(nameof(HasLivePose));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
