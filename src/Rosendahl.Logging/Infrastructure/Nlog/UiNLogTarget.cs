using NLog;
using NLog.Targets;

namespace Rosendahl.Logging.Ui;

[Target("UiLog")]
public class UiNLogTarget : TargetWithLayout
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();

    protected override void Write(LogEventInfo logEvent)
    {
        try
        {
            var serviceProvider = UiLogTargetServiceLocator.ServiceProvider;
            if (serviceProvider == null)
            {
                return;
            }

            var uiLogService = serviceProvider.GetService(typeof(IUiLogService)) as IUiLogService;
            uiLogService?.Add(logEvent.Level.Name, logEvent.FormattedMessage, logEvent.TimeStamp,
                logEvent.Exception);
        }
        catch (Exception e)
        {
            logger.Error(e, "Writing log to UI collection wasn't working");
        }
    }
}

public class UiLogTargetServiceLocator
{
    public static IServiceProvider? ServiceProvider { get; set; }
}
