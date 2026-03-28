namespace KALEB.Application.Tests;

// FILE: Program.cs
#if false
using System;
using System.Buffers.Binary;
using System.Net.Sockets;

class Program
{
    // Robot network
    const string RobotIp = "192.168.0.10"; // <-- set your robot's IP
    const int    RobotPort = 30003;        // RTDE (realtime) port

    // Slipsheet feature pose in Base coordinates (from Installation, m/rad)
    static readonly double[] SlipsheetInBase = { 0.520, 0.300, 0.000, 0.0, 0.0, 3.1416 };

    static void Main()
    {
        Console.WriteLine("[UR] Connecting to robot RTDE...");

        using var client = new TcpClient(RobotIp, RobotPort);
        using var stream = client.GetStream();

        // Read one full RTDE packet (1108–1116 bytes)
        var buf = new byte[1116];
        stream.Read(buf, 0, buf.Length);

        // Extract TCP pose at offset 444 (6 doubles, big-endian)
        var tcpBase = new double[6];
        for (int i = 0; i < 6; i++)
        {
            var span = buf.AsSpan(444 + 8 * i, 8);
            if (BitConverter.IsLittleEndian)
            {
                Span<byte> tmp = stackalloc byte[8];
                span.CopyTo(tmp);
                tmp.Reverse();
                tcpBase[i] = BitConverter.ToDouble(tmp);
            }
            else
            {
                tcpBase[i] = BitConverter.ToDouble(span);
            }
        }

        Console.WriteLine($"[UR] TCP in Base: {FormatPose(tcpBase)}");

        // Convert to Slipsheet frame
        var tcpSlip = PoseMath.BaseToFeature(tcpBase, SlipsheetInBase);

        Console.WriteLine($"[UR] TCP in Slipsheet: {FormatPose(tcpSlip)}");
        Console.WriteLine($"[UR] TCP in Slipsheet (mm/deg): {FormatPoseMmDeg(tcpSlip)}");
    }

    static string FormatPose(double[] p)
        => $"p[{p[0]:F4}, {p[1]:F4}, {p[2]:F4}, {p[3]:F4}, {p[4]:F4}, {p[5]:F4}]";

    static string FormatPoseMmDeg(double[] p)
    {
        double mm(double m) => m * 1000.0;
        double deg(double r) => r * 180.0 / Math.PI;
        return $"[{mm(p[0]):F1} mm, {mm(p[1]):F1} mm, {mm(p[2]):F1} mm, " +
               $"{deg(p[3]):F2}°, {deg(p[4]):F2}°, {deg(p[5]):F2}°]";
    }
}
#endif
