using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using NLog;

namespace Rosendahl.Logging.Ui;

public partial class ExceptionDialogViewModel(Exception exception) : ObservableObject
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    [ObservableProperty] private string _detail = exception.ToString();

    [ObservableProperty] private string _message = exception.Message;

    [ObservableProperty] private string _type = exception.GetType().Name;

    // Event closing dialog
    public event Action? RequestClose;

    [RelayCommand]
    private void Copy()
    {
        try
        {
            Clipboard.SetText(BuildFullExceptionText());
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to copy exception!");
        }
    }

    [RelayCommand]
    private void Close()
    {
        try
        {
            RequestClose?.Invoke();
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to close exception dialog.");
        }
    }

    private string BuildFullExceptionText()
    {
        return Detail;
    }
}
