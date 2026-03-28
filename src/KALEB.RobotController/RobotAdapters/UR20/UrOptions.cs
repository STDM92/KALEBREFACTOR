namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Connection options for a UR20 robot. All sockets are optional and can be configured.
/// </summary>
public sealed class UrOptions
{
    //public string RobotIp { get; set; } = "192.168.0.3";
    public string RobotIp { get; set; } = "localhost";
    public int DashboardPort { get; set; } = 29999;
    public int ScriptPort { get; set; } = 30001;
    public int RealtimePort { get; set; } = 30003;
    public int RtdePort { get; set; } = 30004;
    public double RtdeFrequencyHz { get; set; } = 1; // desired streaming frequency (server may cap)

    // Optional timeouts (ms)
    public int SocketConnectTimeoutMs { get; set; } = 3000;
    public int ReceiveTimeoutMs { get; set; } = 3000; // infinite

    // ACK callback (PC) endpoint for URScript programs that signal completion
    // Defaults chosen to preserve current behavior
    public string AckIp { get; set; } = "192.168.1.99";
    public int AckPort { get; set; } = 5005;
}
