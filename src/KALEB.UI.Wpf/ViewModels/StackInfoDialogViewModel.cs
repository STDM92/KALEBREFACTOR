using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using NLog;

using KALEB.Workspace;

namespace KALEB.UI.Wpf;

public partial class StackInfoDialogViewModel(Dictionary<int, StackInfo> stackInfos) : ObservableObject
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    [ObservableProperty] private Dictionary<int, StackInfo> _stackInfos = stackInfos;

    public KeyValuePair<int, StackInfo>? SelectedStackInfo;

    // Event closing dialog
    public event Action? RequestClose;

    [RelayCommand]
    private void CopyAll()
    {
        try
        {
            string copiedText = StackInfo.ToCsvHeader();

            foreach (var item in StackInfos.OrderBy(i => i.Key))
            {
                copiedText += "\n" + item.Value.ToValueString();
            }

            Clipboard.SetText(copiedText);
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to copy stack informations!");
        }
    }

    private void CopySelected()
    {
        try
        {
            Clipboard.SetText(SelectedStackInfo?.ToString() ?? "n/a");
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Failed to copy selected stack information.");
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
            uilogger.Error(exception, "Failed to close stack informations dialog.");
        }
    }


}
