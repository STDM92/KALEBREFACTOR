using System;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal static class RtdeWire
{
    public static double ReadDoubleBE(byte[] buf, int ofs)
    {
        long raw = ((long)buf[ofs + 0] << 56) | ((long)buf[ofs + 1] << 48) | ((long)buf[ofs + 2] << 40) |
                   ((long)buf[ofs + 3] << 32) | ((long)buf[ofs + 4] << 24) | ((long)buf[ofs + 5] << 16) |
                   ((long)buf[ofs + 6] << 8) | buf[ofs + 7];
        return BitConverter.Int64BitsToDouble(raw);
    }

    public static int ReadInt32BE(byte[] buf, int ofs)
        => (buf[ofs] << 24) | (buf[ofs + 1] << 16) | (buf[ofs + 2] << 8) | buf[ofs + 3];

    public static uint ReadUInt32BE(byte[] buf, int ofs)
        => (uint)((buf[ofs] << 24) | (buf[ofs + 1] << 16) | (buf[ofs + 2] << 8) | buf[ofs + 3]);

    public static ulong ReadUInt64BE(byte[] buf, int ofs)
        => ((ulong)buf[ofs] << 56) | ((ulong)buf[ofs + 1] << 48) | ((ulong)buf[ofs + 2] << 40) |
           ((ulong)buf[ofs + 3] << 32) | ((ulong)buf[ofs + 4] << 24) | ((ulong)buf[ofs + 5] << 16) |
           ((ulong)buf[ofs + 6] << 8) | buf[ofs + 7];

    public static ushort ReadUInt16BE(byte[] buf, int ofs)
        => (ushort)((buf[ofs] << 8) | buf[ofs + 1]);

    public static int ByteLenOf(RtdeType t) => RtdeTypeUtil.ByteLenOf(t);
}
