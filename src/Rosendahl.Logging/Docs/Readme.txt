This Project is used for logging functionalities
- RosendahlNlogBootstrapper for easy configuration and registration of Nlog
- Ui:
  -> Nlog target
  -> Log list view for displaying ui-log messages with acknowledgment(remove from list) and auto clean up
- Examples for configurations using in your project. Please adjust to your needing.
- Using logger:
  -> private static readonly Logger logger = LogManager.GetCurrentClassLogger();
     logger.Info("LogMessage");
  -> private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");
     uilogger.Error(ex, "LogMessage");

