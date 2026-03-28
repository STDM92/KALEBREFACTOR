using System.Windows;
using System.Windows.Input;

using NLog;

namespace KALEB.UI.Wpf;

public partial class RobotSingleStepWindow : Window
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private ProgressDialog? _progressDialog;

    public RobotSingleStepWindow(RobotSingleStepViewModel vm)
    {
        InitializeComponent();
        vm.RequestClose += Close;
        DataContext = vm;

        // Wire progress popup events
        vm.ShowProgress += OnShowProgress;
        vm.UpdateProgress += OnUpdateProgress;
        vm.HideProgress += OnHideProgress;

        // Ensure visibility/activation when shown modelessly
        Loaded += (_, _) =>
        {
            try
            {
                // Bring to front and center over owner if needed
                if (Owner != null)
                {
                    WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }

                // Activation tricks for transparent, chrome-less windows
                Topmost = true;
                Activate();
                Focus();
                Topmost = false;
            }
            catch (Exception e)
            {
                logger.Warn(e, "RobotSingleStepWindow activation on Loaded failed");
            }
        };

        // Ensure progress dialog is closed if window closes
        Closed += (_, _) =>
        {
            try { _progressDialog?.Close(); } catch { /* ignore */ }
            _progressDialog = null;
        };
    }

    private void OnShowProgress(string message)
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                _progressDialog?.Close();
                _progressDialog = new ProgressDialog(message)
                {
                    Owner = this
                };
                _progressDialog.Show();
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to show progress dialog");
            }
        });
    }

    private void OnUpdateProgress(string message)
    {
        Dispatcher.Invoke(() =>
        {
            try { _progressDialog?.SetMessage(message); } catch { /* ignore */ }
        });
    }

    private void OnHideProgress()
    {
        Dispatcher.Invoke(() =>
        {
            try { _progressDialog?.Close(); } catch { /* ignore */ }
            _progressDialog = null;
        });
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }
}

