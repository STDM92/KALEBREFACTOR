using System.Windows;
using System.Windows.Threading;

using Pose6 = (double X, double Y, double Z, double Rx, double Ry, double Rz);

namespace KALEB.UI.Wpf;

public partial class WizardWindow : Window
{
    private readonly List<Pose6> _captured = new();
    private readonly Func<Pose6?> _getCurrentBasePose;
    private readonly DispatcherTimer _poll;
    private int _step; // 0..2

    public WizardWindow(Func<Pose6?> getCurrentBasePose)
    {
        InitializeComponent();
        _getCurrentBasePose = getCurrentBasePose ?? throw new ArgumentNullException(nameof(getCurrentBasePose));

        // light live-pose poller (5 Hz is plenty)
        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _poll.Tick += (_, __) => UpdateLivePose(); // already on UI thread
        _poll.Start();

        UpdateStepText();
    }

    public (Pose6 B0, Pose6 B1, Pose6 B2)? Result { get; private set; }

    private void UpdateStepText()
    {
        var stepText = _step switch
        {
            0 => "Step 1/3: Move TCP to Slipsheet (X0, Y0, Z10) and press Next.",
            1 => "Step 2/3: Move TCP to Slip (X0, Y500, Z10) and press Next.",
            2 => "Step 3/3: Move TCP to Slip (X300, Y500, Z10) and press Next.",
            _ => "Done."
        };
        TxtStep.Text = stepText;

        BtnBack.IsEnabled = _step > 0;
        BtnNext.Content = _step < 2 ? "Next" : "Finish";
    }

    private void UpdateLivePose()
    {
        var p = _getCurrentBasePose();
        if (p is null)
        {
            TxtLivePose.Text = "(no live pose)";
            return;
        }

        var (X, Y, Z, Rx, Ry, Rz) = p.Value;
        TxtLivePose.Text = $"X={X:F2}  Y={Y:F2}  Z={Z:F2}  Rx={Rx:F4}  Ry={Ry:F4}  Rz={Rz:F4}";
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        _poll.Stop();
        DialogResult = false;
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_step <= 0)
        {
            return;
        }

        _step--;
        if (_captured.Count > 0)
        {
            _captured.RemoveAt(_captured.Count - 1);
        }

        RefreshCapturedList();
        UpdateStepText();
    }

    private void BtnNext_Click(object sender, RoutedEventArgs e)
    {
        var p = _getCurrentBasePose();
        if (p is null)
        {
            MessageBox.Show(this, "No live TCP pose available. Connect the robot first.",
                "Wizard", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _captured.Add(p.Value);
        RefreshCapturedList();

        if (_step < 2)
        {
            _step++;
            UpdateStepText();
            return;
        }

        // Finish
        if (_captured.Count >= 3)
        {
            Result = (_captured[0], _captured[1], _captured[2]);
            _poll.Stop();
            DialogResult = true;
        }
        else
        {
            MessageBox.Show(this, "Not enough points captured.", "Wizard",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshCapturedList()
    {
        var display = new List<string>();
        for (var i = 0; i < _captured.Count; i++)
        {
            var (X, Y, Z, Rx, Ry, Rz) = _captured[i];
            var label = i switch { 0 => "B0", 1 => "B1", 2 => "B2", _ => $"B{i}" };
            display.Add($"{label}: X={X:F2}, Y={Y:F2}, Z={Z:F2}, Rx={Rx:F4}, Ry={Ry:F4}, Rz={Rz:F4}");
        }

        ListCaptured.ItemsSource = display;
    }

    protected override void OnClosed(EventArgs e)
    {
        _poll.Stop();
        base.OnClosed(e);
    }
}
