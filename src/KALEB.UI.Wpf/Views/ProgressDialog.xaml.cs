using System.Windows;

namespace KALEB.UI.Wpf;

public partial class ProgressDialog : Window
{
    public ProgressDialog(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }

    public void SetMessage(string message)
    {
        MessageText.Text = message;
    }
}
