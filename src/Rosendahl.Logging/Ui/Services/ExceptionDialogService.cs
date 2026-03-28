using System.Windows;

namespace Rosendahl.Logging.Ui;

public interface IExceptionDialogService
{
    void ShowException(Exception exception);
}

public class ExceptionDialogService : IExceptionDialogService
{
    public void ShowException(Exception exception)
    {
        var dialog = new ExceptionDialog(exception)
        {
            Owner = Application.Current?.MainWindow
        };
        dialog.Show();
    }
}
