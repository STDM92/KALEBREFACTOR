using System.Windows;
using System.Windows.Input;

using NLog;

namespace Rosendahl.Logging.Ui;

public partial class ExceptionDialog : Window
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();

    public ExceptionDialog(Exception exception)
    {
        try
        {
            InitializeComponent();
            var vm = new ExceptionDialogViewModel(exception);
            vm.RequestClose += Close;
            DataContext = vm;
        }
        catch (Exception e)
        {
            logger.Error(e, "Could not initialize exception dialog");
        }
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }
}
