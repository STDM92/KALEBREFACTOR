//#define UR_LIVE_CLI
// How to Run
//
// Windows (PowerShell)
// $env:UR_IP="192.168.0.3"   # optional; default is 192.168.0.3
// dotnet run --project tests/KALEB.RobotController.Tests `
//   -c Debug `
//   -p:OutputType=Exe `
//   -p:DefineConstants=UR_LIVE_CLI
//
// macOS/Linux
// export UR_IP=192.168.0.3   # optional
// dotnet run --project tests/KALEB.RobotController.Tests \
//   -c Debug \
//   -p:OutputType=Exe \
//   -p:DefineConstants=UR_LIVE_CLI

using Xunit = MyXunitShim;


// Minimal shim so the [Fact(Skip=...)] attribute compiles even if xUnit package is not referenced.
// We place it under MyXunitShim and alias it to Xunit. If the real Xunit is present, this alias will still work.
namespace MyXunitShim
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class FactAttribute : Attribute
    {
        public string Skip { get; set; } = string.Empty;
    }
}

namespace KALEB.RobotController.Tests
{
    public sealed class FirstRealLifeTest
    {
        [Xunit.Fact(Skip = "Manual UR20 hardware CLI; enable by defining UR_LIVE_CLI at top of file.")]
        public void Placeholder()
        {
        }
    }

#if UR_LIVE_CLI
internal static class UrLiveCli
{
    private const double PoseTolMm = 1.0;

    public static async Task<int> RunCliAsync(string[] args)
    {
        PrintBanner();

        string ip = "192.168.0.3";
        if (string.IsNullOrWhiteSpace(ip)) ip = "192.168.0.3";

        var options = new UrOptions
        {
            RobotIp = ip
        };
        var motion = new UrMotionOptions
        {
            // defaults are reasonable; ensure no blending for predictability
            BlendMm = 0.0
        };

        await using var adapter = new Ur20Adapter(options, motion);

        var latest = new UrStateSnapshot();
        Console.WriteLine("Pause");
        adapter.StateUpdated += (s, snap) => { if (snap != null) latest = snap; };

        Console.WriteLine($"Connecting to UR20 at {ip} ...");
        var connected = await adapter.ConnectAsync();
        if (!connected)
        {
            Console.WriteLine("Failed to connect to UR20. Exiting.");
            return 2;
        }

        var statusCts = new CancellationTokenSource();

        Console.WriteLine($"Connected to UR20 at {ip}.");
        PrintStatus(latest); // <-- one-time status at start


        // Safety check on start
        if (latest.EmergencyStop || latest.ProtectiveStop)
        {
            Console.WriteLine("Safety stop active. Checking again in 10s...");
            await Task.Delay(TimeSpan.FromSeconds(10));

            if (latest.EmergencyStop || latest.ProtectiveStop)
            {
                Console.WriteLine("Still active after 10s. Exiting.");
                statusCts.Cancel();
                return 3;
            }

            Console.WriteLine("Safety cleared. Continuing.");
        }

        // CLI loop
        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("Waiting for move command, select axis x, y, z (or q to quit)...");
            Console.Write("> ");
            var axisLine = Console.ReadLine();
            if (axisLine == null) continue;
            axisLine = axisLine.Trim().ToLowerInvariant();
            if (axisLine == "q") break;
            if (axisLine != "x" && axisLine != "y" && axisLine != "z")
            {
                Console.WriteLine("Invalid axis. Please enter x, y, z, or q.");
                continue;
            }

            Console.WriteLine($"Confirm axis {axisLine.ToUpperInvariant()}? (y/n)");
            Console.Write("> ");
            var confirm = Console.ReadLine();
            if (confirm == null || !confirm.Trim().Equals("y", StringComparison.OrdinalIgnoreCase))
                continue;

            Console.WriteLine("Enter distance in mm (e.g., -50, 12.5):");
            Console.Write("> ");
            var distText = Console.ReadLine();
            if (!double.TryParse(distText, NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceMm))
            {
                Console.WriteLine("Could not parse distance. Try again.");
                continue;
            }

            if (latest.EmergencyStop || latest.ProtectiveStop)
            {
                Console.WriteLine("Safety stop active. Exiting.");
                break;
            }

            var startPose = await adapter.GetTcpPoseAsync();
            var steps = new List<StepPackage>(1);

            // Configure motion policy per move as required
            if (axisLine == "x" || axisLine == "y")
            {
                // Keep Z constant
                motion.FreeMoveHeightMm = startPose.Z;
                motion.GapToSlipsheetMm = 80.0;

                var tcp = new TcpPose(startPose.X, startPose.Y, 0.0);
                var move = axisLine == "x" ? (dxMm: distanceMm, dyMm: 0.0) : (dxMm: 0.0, dyMm: distanceMm);
                steps.Add(new StepPackage(tcp, move, (0, 0, 0, 0)));


                Console.WriteLine($"Executing: {axisLine.ToUpperInvariant()} += {distanceMm.ToString("0.###", CultureInfo.InvariantCulture)} mm ...");

                var ok = await adapter.SubmitPathAsync(steps);
                if (!ok) throw new Exception("SubmitPathAsync failed.");

                // Expected pose
                var expectedX = startPose.X + (axisLine == "x" ? distanceMm : 0.0);
                var expectedY = startPose.Y + (axisLine == "y" ? distanceMm : 0.0);
                // Z is not part of relevant axes for X/Y moves per requirement; we still record it for display
                var expectedZ = startPose.Z;

                await WaitForPoseAsync(adapter, expectedX, expectedY, expectedZ, axisLine, PoseTolMm, TimeSpan.FromSeconds(30));
            }
            else // "z"
            {
                var targetZ = startPose.Z + distanceMm;
                motion.FreeMoveHeightMm = targetZ; // crucial: adapter ends path at freeZ
                motion.GapToSlipsheetMm = 1.0;

                var tcp = new TcpPose(startPose.X, startPose.Y, 0.0);
                steps.Add(new StepPackage(tcp, (0.0, 0.0), (0, 0, 0, 0)));

                Console.WriteLine($"Executing: Z += {distanceMm.ToString("0.###", CultureInfo.InvariantCulture)} mm ...");

                var ok = await adapter.SubmitPathAsync(steps);
                if (!ok) throw new Exception("SubmitPathAsync failed.");

                await WaitForPoseAsync(adapter, startPose.X, startPose.Y, targetZ, axisLine, PoseTolMm, TimeSpan.FromSeconds(30));
            }

            Console.WriteLine("Move complete.");
        }

        // Clean shutdown
        statusCts.Cancel();
        await adapter.DisposeAsync();
        Console.WriteLine("Disconnected. Bye.");
        return 0;
    }


    private static readonly object _consoleLock = new();

    private static string BuildStatusLine(UrStateSnapshot s)
    {
        var tcp = s.TcpPoseM_RxRyRz ?? Array.Empty<double>();
        double x = tcp.Length >= 1 ? tcp[0] * 1000.0 : 0.0;
        double y = tcp.Length >= 2 ? tcp[1] * 1000.0 : 0.0;
        double z = tcp.Length >= 3 ? tcp[2] * 1000.0 : 0.0;

        return string.Format(CultureInfo.InvariantCulture,
            "Connected={0} PowerOn={1} EStop={2} PStop={3} ProgramRunning={4} TCP(mm): X={5:0.0}, Y={6:0.0}, Z={7:0.0}",
            s.Connected, s.PowerOn, s.EmergencyStop, s.ProtectiveStop, s.ProgramRunning, x, y, z);
    }

    private static void PrintStatus(UrStateSnapshot s)
    {
        lock (_consoleLock)
        {
            Console.WriteLine(BuildStatusLine(s));
        }
    }

    private static async Task WaitForPoseAsync(Ur20Adapter adapter, double expectedX, double expectedY, double expectedZ,
        string relevantAxis, double tolMm, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        UrTcpPoseMm last = default;
        while (sw.Elapsed < timeout)
        {
            last = await adapter.GetTcpPoseAsync();

            bool within;
            switch (relevantAxis)
            {
                case "x": within = Math.Abs(last.X - expectedX) <= tolMm; break;
                case "y": within = Math.Abs(last.Y - expectedY) <= tolMm; break;
                case "z": within = Math.Abs(last.Z - expectedZ) <= tolMm; break;
                default: within = false; break;
            }

            if (within)
            {
                var msg = string.Format(CultureInfo.InvariantCulture,
                    "Expected vs Actual TCP(mm): EX={0:0.###}, EY={1:0.###}, EZ={2:0.###} | AX={3:0.###}, AY={4:0.###}, AZ={5:0.###}",
                    expectedX, expectedY, expectedZ, last.X, last.Y, last.Z);
                Console.WriteLine(msg);
                return;
            }

            await Task.Delay(75); // ~13 Hz
        }

        throw new TimeoutException(string.Format(CultureInfo.InvariantCulture,
            "Motion timeout. Expected {0} within ±{1} mm. Last TCP(mm): X={2:0.###}, Y={3:0.###}, Z={4:0.###}",
            relevantAxis.ToUpperInvariant(), tolMm, last.X, last.Y, last.Z));
    }

    private static void PrintBanner()
    {
        Console.WriteLine("============================================================");
        Console.WriteLine(" UR20 LIVE CLI - MANUAL HARDWARE TEST");
        Console.WriteLine(" Ensure the robot workspace is CLEAR. Verify safety before use.");
        Console.WriteLine(" If EmergencyStop or ProtectiveStop is active, the app will exit.");
        Console.WriteLine(" Configure IP via UR_IP env var; default is 192.168.0.3");
        Console.WriteLine("============================================================");
    }
}
#endif

#if UR_LIVE_CLI
namespace KALEB.RobotController.Tests
{
    internal static class Program
    {
        public static async Task Main(string[] args)
            => Environment.Exit(await UrLiveCli.RunCliAsync(args));
    }
}
#endif
}
