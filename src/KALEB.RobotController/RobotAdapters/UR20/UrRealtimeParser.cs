using System.Buffers.Binary;
using System.Diagnostics;

using NLog;

namespace KALEB.RobotController.RobotAdapters.UR20;

/// <summary>
///     Minimal parser for UR Primary/Realtime RobotState messages (big-endian).
///     Only extracts a few fields needed for UI/logic: mode flags, joints, TCP pose.
///     Offsets are based on UR Client Interfaces manual. This parser is intentionally
///     small and tolerant: if a subpackage cannot be parsed, it is skipped.
/// </summary>
internal static class UrRealtimeParser
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    // Envelope type for RobotState
    private const byte ROBOT_STATE = 0x10;

    // Subpackage type IDs (from manual)
    private const byte ROBOT_MODE_DATA = 0x04;
    private const byte JOINT_DATA = 0x0A;
    private const byte CARTESIAN_INFO = 0x12;

    // 5.10 indices (zero-based)
    private const int TOOL_ACTUAL_START_IDX = 55; // cols 56..61  -> idx 55..60
    private const int ROBOT_MODE_IDX = 94; // col 95       -> idx 94
    private const int PROGRAM_STATE_IDX = 131; // col 132      -> idx 131
    private const int SAFETY_STATUS_IDX = 138; // col 139      -> idx 138

    /// <summary>
    ///     Tries to parse a single RobotState envelope from buffer and fill snapshot.
    ///     Returns number of bytes consumed if successful; 0 if not a RobotState.
    /// </summary>
    public static int TryParseRobotState(byte[] buffer, int start, int length, UrStateSnapshot snapshot)
    {
        if (length < 5)
        {
            return 0;
        }

        var span = new ReadOnlySpan<byte>(buffer, start, length);
        var msgLen = BinaryPrimitives.ReadInt32BigEndian(span);
        if (msgLen <= 0 || msgLen > length)
        {
            return 0;
        }

        // If the fifth byte is 0x10, this is Primary/Secondary (typeful).
        // Otherwise, treat as Realtime (flat doubles).
        var b4 = span[4];

        if (b4 == ROBOT_STATE)
        {
            // ---------- Primary/Secondary path (your existing subpackage parsing) ----------
            int offset = 5, end = msgLen;
            while (offset + 5 <= end)
            {
                var pkgLen = BinaryPrimitives.ReadInt32BigEndian(span.Slice(offset));
                if (pkgLen <= 0 || offset + pkgLen > end)
                {
                    break;
                }

                var pkgType = span[offset + 4];
                var pkg = span.Slice(offset, pkgLen);

                switch (pkgType)
                {
                    case ROBOT_MODE_DATA: ParseRobotMode(pkg, snapshot); break;
                    case JOINT_DATA: ParseJointData(pkg, snapshot); break;
                    case CARTESIAN_INFO: ParseCartesianInfo(pkg, snapshot); break;
                }

                offset += pkgLen;
            }
        }
        else
        {
            // ---------- Realtime 30003 path (flat 5.10 doubles) ----------
            // Realtime 30003 path (flat doubles)
            ParseRealtime510(span.Slice(0, msgLen), snapshot);
            return msgLen;
        }

        return msgLen;
    }

    private static void ParseRobotMode(ReadOnlySpan<byte> pkg, UrStateSnapshot snap)
    {
        // Layout per manual (subset used):
        // len(4), type(1)=0x04,
        // time(8), isConnected(1), isPowerOn(1), isEmergencyStopped(1), isProtectiveStopped(1),
        // isProgramRunning(1), ... (we ignore the rest)
        // Note: Depending on controller version, booleans may be bytes.
        try
        {
            var o = 5 + 8; // skip header and time
            if (pkg.Length >= o + 5)
            {
                var isConnected = pkg[o + 0] != 0;
                var isPowerOn = pkg[o + 1] != 0;
                var isEstop = pkg[o + 2] != 0;
                var isPstop = pkg[o + 3] != 0;
                var progRunning = pkg[o + 4] != 0;
                snap.Connected = isConnected;
                snap.PowerOn = isPowerOn;
                snap.EmergencyStop = isEstop;
                snap.ProtectiveStop = isPstop;
                snap.ProgramRunning = progRunning;
            }
        }
        catch
        {
            /* ignore parse errors */
        }
    }

    private static void ParseJointData(ReadOnlySpan<byte> pkg, UrStateSnapshot snap)
    {
        // JOINT_DATA package contains 6 repeated groups. We'll try to read q_actual (double) per joint.
        // Simplified tolerant parse: we scan for doubles starting at an expected offset pattern.
        try
        {
            // A common layout: after header (5), there are 6 x (q_actual(8), q_target(8), ... many doubles). We only need first double of each group.
            var o = 5;
            var groupSize =
                41; // typical size (varies), but doubles are 8-byte aligned after some bytes; we'll fallback by scanning doubles.
            var count = 0;
            // Safer approach: scan for 6 doubles spaced at least 8 bytes; take first 6 as joints.
            var i = o;
            while (i + 8 <= pkg.Length && count < 6)
            {
                var val = ReadDoubleBE(pkg.Slice(i, 8));
                snap.JointsRad[count++] = val;
                // Advance by a heuristic stride to land at next joint's q_actual.
                i += 41; // heuristic stride
            }
        }
        catch
        {
            /* ignore parse errors */
        }
    }

    private static void ParseCartesianInfo(ReadOnlySpan<byte> pkg, UrStateSnapshot snap)
    {
        // Layout: header(5) then 6 doubles: x,y,z,rx,ry,rz in meters/radians
        try
        {
            var o = 5;
            if (pkg.Length >= o + 8 * 6)
            {
                for (var k = 0; k < 6; k++)
                {
                    snap.TcpPoseM_RxRyRz[k] = ReadDoubleBE(pkg.Slice(o + k * 8, 8));
                }
            }
        }
        catch
        {
            /* ignore parse errors */
        }
    }

    private static double ReadDoubleBE(ReadOnlySpan<byte> s)
    {
        // UR is big-endian IEEE-754
        var u = BinaryPrimitives.ReadUInt64BigEndian(s);
        return BitConverter.Int64BitsToDouble((long)u);
    }

    [Conditional("DEBUG")]
    private static void LogHdr(ReadOnlySpan<byte> span)
    {
        if (span.Length < 5)
        {
            return;
        }

        var len = BinaryPrimitives.ReadInt32BigEndian(span);
        var t = span[4];
        Console.WriteLine($"[UR] Envelope len={len}, byte4=0x{t:X2}");
    }


    private static bool LooksLikeSubpkgAt(in ReadOnlySpan<byte> span, int offs, int msgLen)
    {
        if (offs + 5 > msgLen)
        {
            return false;
        }

        var pkLen = BinaryPrimitives.ReadInt32BigEndian(span.Slice(offs));
        if (pkLen < 5 || offs + pkLen > msgLen)
        {
            return false;
        }

        var pkType = span[offs + 4];
        return pkType == ROBOT_MODE_DATA || pkType == JOINT_DATA || pkType == CARTESIAN_INFO;
    }

    private static void ParseRealtime510(ReadOnlySpan<byte> envelope, UrStateSnapshot snap)
    {
        var msgLen = BinaryPrimitives.ReadInt32BigEndian(envelope);
        if (msgLen < 12 || envelope.Length < msgLen)
        {
            return;
        }

        // After the 4-byte length, payload is a flat table of 8-byte doubles
        var pay = envelope.Slice(4, msgLen - 4);
        var nDoubles = pay.Length / 8;

        if (nDoubles <= SAFETY_STATUS_IDX)
        {
            return; // not enough data
        }

        // helper that DOESN'T capture outer variables
        static double ReadDoubleAt(in ReadOnlySpan<byte> p, int idx)
        {
            return ReadDoubleBE(p.Slice(idx * 8, 8));
        }

        // TCP pose: meters + radians
        for (var k = 0; k < 6; k++)
        {
            snap.TcpPoseM_RxRyRz[k] = ReadDoubleAt(pay, TOOL_ACTUAL_START_IDX + k);
        }

        // Mode bits as ints (per UR table)
        var robotMode = (int)ReadDoubleAt(pay, ROBOT_MODE_IDX);
        var programState = (int)ReadDoubleAt(pay, PROGRAM_STATE_IDX);
        var safetyStatus = (int)ReadDoubleAt(pay, SAFETY_STATUS_IDX);

        // Map to booleans (tweak if your firmware tables differ)
        snap.PowerOn = robotMode != 3; // 3 = POWER_OFF; others => on
        snap.ProgramRunning = programState != 0; // 0 = stopped, 1 = running
        snap.EmergencyStop = safetyStatus == 6 || safetyStatus == 7;
        snap.ProtectiveStop = safetyStatus == 3;
        snap.Connected = true;
    }
}
