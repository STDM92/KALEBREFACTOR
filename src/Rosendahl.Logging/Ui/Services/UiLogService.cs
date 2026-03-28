using System.Collections.ObjectModel;
using System.Windows;

using Microsoft.Extensions.Options;

namespace Rosendahl.Logging.Ui;

public interface IUiLogService
{
    ObservableCollection<LogEntry> LogEntries { get; }

    /// <summary>
    ///     Adds a new LogEntry and removes old entries according to the configured days and maximum entry count.
    ///     - Removes Debug/Trace/Info entries older than <see cref="_daysInfoEntries" /> days.
    ///     - Removes all entries older than <see cref="_daysEntries" /> days.
    ///     - Removes the oldest entries if more than <see cref="_maxEntryCnt" /> are present.
    /// </summary>
    /// <param name="level">The log level (e.g., "Info", "Error", "Debug").</param>
    /// <param name="message">The log message.</param>
    /// <param name="timeStamp">The timestamp of the entry.</param>
    /// <param name="exception">Optional: The associated exception.</param>
    void Add(string level, string message, DateTime timeStamp, Exception? exception);

    /// <summary>
    ///     Removes the specified log entry from the collection.
    /// </summary>
    /// <param name="entry">The log entry to remove.</param>
    void Remove(LogEntry entry);

    /// <summary>
    ///     Removes the specified list of log entries from the collection.
    ///     If the list is null or empty, no action is taken.
    /// </summary>
    /// <param name="entries">The list of log entries to remove.</param>
    void Remove(List<LogEntry>? entries);

    /// <summary>
    ///     Sets the filter for log levels to be displayed or retained.
    ///     Only log entries with levels included in the filter will remain in the collection.
    ///     If the filter is null or empty, all log levels are allowed.
    /// </summary>
    /// <param name="filterLevels">
    ///     A list of log levels to keep; all others will be removed. If null or empty, no filtering is
    ///     applied.
    /// </param>
    void SetLoggedLevelsFilter(List<string>? filterLevels);
}

public class UiLogService : IUiLogService
{
    private readonly int _daysEntries;
    private readonly int _daysInfoEntries;

    private readonly int _maxEntryCnt;
    private List<string>? _loggedLevelsFilter;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UiLogService" /> class using configuration options.
    /// </summary>
    /// <param name="configOptions">
    ///     Optional configuration options for <see cref="UiLogConfig" />.
    ///     If <paramref name="configOptions" /> is <c>null</c>, default values are used:
    ///     <list type="bullet">
    ///         <item>
    ///             <description><c>_maxEntryCnt</c>: 1000</description>
    ///         </item>
    ///         <item>
    ///             <description><c>_daysInfoEntries</c>: 2</description>
    ///         </item>
    ///         <item>
    ///             <description><c>_daysEntries</c>: 5</description>
    ///         </item>
    ///     </list>
    ///     If <paramref name="configOptions" /> is provided, values are taken from the configuration:
    ///     <list type="bullet">
    ///         <item>
    ///             <description><c>_maxEntryCnt</c>: <c>configOptions.Value.MaxUiLogCnt</c></description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 <c>_daysInfoEntries</c>: The lesser of <c>configOptions.Value.DaysInfoLog</c> and
    ///                 <c>configOptions.Value.DaysLog</c>
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description><c>_daysEntries</c>: <c>configOptions.Value.DaysInfoLog</c></description>
    ///         </item>
    ///     </list>
    /// </param>
    /// <remarks>
    ///     <para>
    ///         If dependency injection is used and <paramref name="configOptions" /> is not registered, this constructor
    ///         allows the service to fall back to safe defaults instead of throwing an exception.
    ///     </para>
    ///     <para>
    ///         <b>Note:</b> Making <paramref name="configOptions" /> nullable is not standard practice in ASP.NET Core
    ///         applications.
    ///         It is generally better to ensure all dependencies are registered and let the DI container throw an error if
    ///         something is missing.
    ///     </para>
    /// </remarks>
    public UiLogService(IOptions<UiLogConfig>? configOptions)
    {
        if (configOptions == null)
        {
            _maxEntryCnt = 1000;
            _daysInfoEntries = 2;
            _daysEntries = 5;
        }
        else
        {
            _maxEntryCnt = configOptions.Value.MaxUiLogCnt;

            _daysEntries = configOptions.Value.DaysLog > 0 ? configOptions.Value.DaysLog : 5;

            if (configOptions.Value.DaysInfoLog > _daysEntries)
            {
                _daysInfoEntries = _daysEntries;
            }
            else if (configOptions.Value.DaysInfoLog <= 0)
            {
                _daysInfoEntries = _daysEntries < 2 ? _daysInfoEntries : 2;
            }
            else
            {
                _daysInfoEntries = configOptions.Value.DaysInfoLog;
            }
        }
    }

    public ObservableCollection<LogEntry> LogEntries { get; } = new();

    public void Add(string level, string message, DateTime timeStamp, Exception? exception)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            // Level filter: Only add if the level is allowed
            if (_loggedLevelsFilter == null || _loggedLevelsFilter.Contains(level))
            {
                LogEntries.Add(new LogEntry(level, message, timeStamp, exception));
            }

            // Store the current time to ensure consistent comparisons
            var now = DateTime.Now;

            // 1. Remove old Debug/Trace/Info entries (daysInfoEntries)
            var infoLevels = new[] { "Debug", "Trace", "Info" };
            var infoThreshold = now.AddDays(-_daysInfoEntries);

            var oldInfoEntries = LogEntries
                .Where(e => infoLevels.Contains(e.Level, StringComparer.OrdinalIgnoreCase) &&
                            e.TimeStamp < infoThreshold)
                .ToList();

            foreach (var entry in oldInfoEntries)
            {
                LogEntries.Remove(entry);
            }

            // 2. Remove all entries older than daysEntry (regardless of level)
            var oldestThreshold = now.AddDays(-_daysEntries);

            var tooOldEntries = LogEntries
                .Where(e => e.TimeStamp < oldestThreshold)
                .ToList();

            foreach (var entry in tooOldEntries)
            {
                LogEntries.Remove(entry);
            }

            // 3. Remove the oldest entries if count exceeds maxEntryCnt
            var excessCount = LogEntries.Count - _maxEntryCnt;
            if (excessCount > 0)
            {
                var oldestEntries = LogEntries
                    .OrderBy(e => e.TimeStamp)
                    .Take(excessCount)
                    .ToList();

                foreach (var entry in oldestEntries)
                {
                    LogEntries.Remove(entry);
                }
            }
        });
    }

    public void Remove(LogEntry entry)
    {
        Application.Current.Dispatcher.Invoke(() => { LogEntries.Remove(entry); });
    }

    public void Remove(List<LogEntry>? entries)
    {
        if (entries is not { Count: > 0 })
        {
            return;
        }

        Application.Current.Dispatcher.Invoke(() =>
        {
            foreach (var entry in entries)
            {
                LogEntries.Remove(entry);
            }
        });
    }

    public void SetLoggedLevelsFilter(List<string>? filterLevels)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (filterLevels is { Count: > 0 })
            {
                _loggedLevelsFilter = filterLevels;
                var toRemoveEntries =
                    LogEntries.Where(entry => !_loggedLevelsFilter.Contains(entry.Level)).ToList();
                foreach (var entry in toRemoveEntries)
                {
                    LogEntries.Remove(entry);
                }
            }
            else
            {
                _loggedLevelsFilter = null;
            }
        });
    }
}
