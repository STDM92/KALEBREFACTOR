using System.Windows;
using System.Windows.Input;

using NLog;

using KALEB.Workspace;

namespace KALEB.UI.Wpf;

public partial class StackInfoDialog : Window
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();

    public StackInfoDialog(Dictionary<int, StackInfo> stackInfos)
    {
        try
        {
            InitializeComponent();
            var vm = new StackInfoDialogViewModel(stackInfos);
            vm.RequestClose += Close;
            DataContext = vm;
        }
        catch (Exception e)
        {
            logger.Error(e, "Could not initialize stack information dialog");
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
