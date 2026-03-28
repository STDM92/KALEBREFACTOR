using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Options;

using NLog;

namespace Rosendahl.Logging.Ui;

public partial class LogListViewModel : ObservableObject
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // Available log levels for filters
    private readonly List<string> _availableLevels;
    private readonly IExceptionDialogService _exceptionDialogService;

    private readonly IUiLogService _uiLogService;

    // Current active filter levels (gets set by check box)
    [ObservableProperty] private bool _isDebugActive;

    [ObservableProperty] private bool _isErrorActive;

    [ObservableProperty] private bool _isFatalActive;

    [ObservableProperty] private bool _isInfoActive;


    [ObservableProperty] private bool _isWarnActive;

    // Current selected log entry
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AckSelectedCommand))]
    private LogEntry? _selectedLogEntry;

    public LogListViewModel(IUiLogService uiLogService, IExceptionDialogService exceptionDialogService,
        IOptions<UiLogConfig> configOptions)
    {
        _uiLogService = uiLogService;
        _exceptionDialogService = exceptionDialogService;

        _availableLevels = configOptions.Value.AvailableLevels is { Count: > 0 }
            ? configOptions.Value.AvailableLevels
            : ["Fatal", "Error", "Warn", "Info"];
        uiLogService.SetLoggedLevelsFilter(_availableLevels);

        var activeLevels = configOptions.Value.ActiveLevels is { Count: > 0 }
            ? configOptions.Value.ActiveLevels
            : ["Fatal", "Error", "Warn"];

        activeLevels.RemoveAll(l => !_availableLevels.Contains(l));

        _isDebugActive = activeLevels.Contains("Debug");
        _isInfoActive = activeLevels.Contains("Info");
        _isWarnActive = activeLevels.Contains("Warn");
        _isErrorActive = activeLevels.Contains("Error");
        _isFatalActive = activeLevels.Contains("Fatal");

        // initialisation of filtered view
        FilteredLogEntries = CollectionViewSource.GetDefaultView(LogEntries);
        FilteredLogEntries.Filter = FilterByLevel;

        // Sort by TimeStamp descending (newest first)
        FilteredLogEntries.SortDescriptions.Clear();
        FilteredLogEntries.SortDescriptions.Add(
            new SortDescription(nameof(LogEntry.TimeStamp), ListSortDirection.Descending)
        );

        logger.Debug("Log-List-VM loaded.\nAvailable Levels:" + string.Join(", ", AvailableLevels) +
                     "\nActiveLevels: " + string.Join(", ", activeLevels));
    }

    // Log-Eentry from service
    public ObservableCollection<LogEntry> LogEntries => _uiLogService.LogEntries;

    // Filtered view for ListView
    public ICollectionView FilteredLogEntries { get; }
    public IEnumerable<string> AvailableLevels => _availableLevels;

    partial void OnIsDebugActiveChanged(bool value)
    {
        FilteredLogEntries.Refresh();
    }

    partial void OnIsInfoActiveChanged(bool value)
    {
        FilteredLogEntries.Refresh();
    }

    partial void OnIsWarnActiveChanged(bool value)
    {
        FilteredLogEntries.Refresh();
    }

    partial void OnIsErrorActiveChanged(bool value)
    {
        FilteredLogEntries.Refresh();
    }

    partial void OnIsFatalActiveChanged(bool value)
    {
        FilteredLogEntries.Refresh();
    }

    // filter function for collection
    private bool FilterByLevel(object obj)
    {
        if (obj is LogEntry entry)
        {
            return (IsDebugActive && entry.Level == "Debug")
                   || (IsInfoActive && entry.Level == "Info")
                   || (IsWarnActive && entry.Level == "Warn")
                   || (IsErrorActive && entry.Level == "Error")
                   || (IsFatalActive && entry.Level == "Fatal");
        }

        return false;
    }


    // Acknowledge all filtered entries
    [RelayCommand]
    private void AckAll()
    {
        try
        {
            var toRemove = FilteredLogEntries.Cast<LogEntry>().ToList();
            _uiLogService.Remove(toRemove);
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Ack All wasn't working.");
        }
    }

    // Acknowledge current selected entry
    [RelayCommand(CanExecute = nameof(CanAckSelected))]
    private void AckSelected()
    {
        try
        {
            if (SelectedLogEntry != null)
            {
                _uiLogService.Remove(SelectedLogEntry);
            }
        }
        catch (Exception exception)
        {
            uilogger.Error(exception, "Ack Selected wasn't working.");
        }
    }

    private bool CanAckSelected()
    {
        return SelectedLogEntry != null;
    }


    // Exception view, if available, called from message as command
    [RelayCommand]
    private void ShowExceptionIfPresent(Exception? exception)
    {
        try
        {
            if (exception != null)
            {
                _exceptionDialogService.ShowException(exception);
            }
        }
        catch (Exception e)
        {
            uilogger.Error(e, "Open Exception Dialog wasn't working.");
        }
    }

    #region TestCratelog

    // private void TestExceptions()
    // {
    //     throw new NullReferenceException("Test Exception with this message.");
    // }
    //
    // private void TestExceptionsInner()
    // {
    //     try
    //     {
    //         TestExceptions();
    //     }
    //     catch (Exception ex)
    //     {
    //         throw new InvalidOperationException("Exception failed!", ex);
    //     }
    // }

    // [RelayCommand]
    // private void CreatTestLogs()
    // {
    //     try
    //     {
    //         uilogger.Debug("This is a Test log Message for Debug");
    //         uilogger.Debug(
    //             new Exception("Tis is a Test Exception message.",
    //                 new NullReferenceException("Ther was never a inner exception")),
    //             "This is a Test log Message for Debug with Exeption");
    //         uilogger.Info(
    //             "This is a Test Log Message for Info, with extrem long text wich has to be displayed anyway. Another Sentens with more and more text for an really long message with a also really unnecessary Information in this Tex. Maby a little bit more of text in this long Message. And More and more and more. This is now the End. No Idea what to write more");
    //         uilogger.Info(
    //             "This is a Test Log Message for Info with line breaks: \nAlso with extrem long text wich has to be displayed anyway. \nAnother Sentens with more and more text for an really long message with a also really unnecessary Information in this Tex. \nMaby a little bit more of text in this long Message. And More and more and more. This is now the End. No Idea what to write more");
    //         uilogger.Info(new Exception("Tis is a Test Exception message."),
    //             "This is a Test Log Message for Info with ex");
    //         uilogger.Warn(new Exception("Tis is a Test Exception message."),
    //             "This is a Test Log Message for Warn with ex");
    //         uilogger.Warn("This is a Test Log Message for Warn");
    //     }
    //     catch (Exception exception)
    //     {
    //         uilogger.Error(exception, "Create Testlogs Faild!");
    //     }
    //
    //     try
    //     {
    //         TestExceptions();
    //     }
    //     catch (Exception exception)
    //     {
    //         uilogger.Error(exception, "Test Exception Faild!");
    //     }
    //
    //     try
    //     {
    //         TestExceptionsInner();
    //     }
    //     catch (Exception exception)
    //     {
    //         uilogger.Fatal(exception, "Test ExceptionInner Faild!");
    //     }
    //
    // }

    #endregion
}
