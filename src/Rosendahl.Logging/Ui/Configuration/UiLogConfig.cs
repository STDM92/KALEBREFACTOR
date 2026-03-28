namespace Rosendahl.Logging.Ui;

public class UiLogConfig
{
    public int MaxUiLogCnt { get; set; }
    public int DaysInfoLog { get; set; }
    public int DaysLog { get; set; }
    public List<string>? AvailableLevels { get; set; }
    public List<string>? ActiveLevels { get; set; }
}
