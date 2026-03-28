namespace Rosendahl.Logging.Ui;

public class LogEntry
{
    public LogEntry(string level, string message, DateTime timeStamp, Exception? exception = null)
    {
        Level = level;
        Message = message;
        TimeStamp = timeStamp;
        Exception = exception;
    }

    public string Level { get; set; }
    public string Message { get; set; }
    public DateTime TimeStamp { get; set; }
    public Exception? Exception { get; set; }
}
