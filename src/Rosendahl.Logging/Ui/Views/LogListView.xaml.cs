using NLog;

namespace Rosendahl.Logging.Ui;

public partial class LogListView
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();

    public LogListView()
    {
        try
        {
            InitializeComponent();
        }
        catch (Exception e)
        {
            logger.Error(e, "Could not initialize log view");
        }
    }
}
