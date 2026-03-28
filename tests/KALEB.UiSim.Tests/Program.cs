using System.Net.Sockets;
using System.Text;

namespace KALEB.UiSim.Tests;

// FILE: Program.cs
// .NET 8 single-file console that sends a movel sequence to a UR controller via the Secondary interface (30002).
// Usage: build & run while the robot is in Run/Play, no Protective/E-Stop active.

// FILE: Program.cs
// .NET 8 single-file console that sends a movel sequence to a UR controller via port 30001 (Primary Script interface).
// Make sure the robot is in Run/Play (no E-Stop/Protective Stop). You should see KALEB textmsgs on the pendant.

// FILE: Program.cs (.NET 8)
// Sends a SINGLE URScript movel command to the controller. No wrappers, no messages.

internal static class Program
{
    // === CONFIG ===
    private const string RobotIp = "192.168.0.3"; // your UR IP

    private const int ScriptPort = 30001; // 30001 = Primary Script (same as your UrScriptClient)
    // If you really want 30002 (Secondary), change ScriptPort to 30002.

    // === The ONE pose you want to move to (meters, radians) ===
    // This is the +100 mm along slipsheet X (in base) we computed:
    private const string Pose = "p[-0.572619, 0.642011, 0.190183, -0.000253, -3.141406, 0.000243]";

    // Motion params
    private const double Accel = 1.0; // m/s^2
    private const double Speed = 0.15; // m/s
    private const double Blend = 0.0; // m (0 = stop)

    public static void Main()
    {
        // EXACTLY ONE LINE. newline at the end is important.
        var cmd = $"movel({Pose}, a={Accel}, v={Speed}, r={Blend})\n";

        try
        {
            using var client = new TcpClient { NoDelay = true };
            client.Connect(RobotIp, ScriptPort);
            using var ns = client.GetStream();
            var bytes = Encoding.ASCII.GetBytes(cmd);
            ns.Write(bytes, 0, bytes.Length);
            ns.Flush();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
    }
}
