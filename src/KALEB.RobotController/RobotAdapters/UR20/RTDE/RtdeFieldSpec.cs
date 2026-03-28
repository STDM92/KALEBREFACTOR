using System;
using System.Collections.Generic;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal enum RtdeType
{
    BOOL,
    UINT8,
    INT32,
    UINT32,
    UINT64,
    DOUBLE,
    VECTOR3D,
    VECTOR6D,
    VECTOR6INT32,
    VECTOR6UINT32
}

internal delegate void RtdeDecodeAction(byte[] buf, ref int ofs, UrStateSnapshot snap);

internal sealed record RtdeFieldSpec(string Name, RtdeType Type, int ByteLen, RtdeDecodeAction DecodeInto)
{
    public override string ToString() => $"{Name}:{Type}";
}

internal static class RtdeTypeUtil
{
    private static readonly IReadOnlyDictionary<RtdeType, int> s_len = new Dictionary<RtdeType, int>
    {
        { RtdeType.BOOL, 1 },
        { RtdeType.UINT8, 1 },
        { RtdeType.INT32, 4 },
        { RtdeType.UINT32, 4 },
        { RtdeType.UINT64, 8 },
        { RtdeType.DOUBLE, 8 },
        { RtdeType.VECTOR3D, 8 * 3 },
        { RtdeType.VECTOR6D, 8 * 6 },
        { RtdeType.VECTOR6INT32, 4 * 6 },
        { RtdeType.VECTOR6UINT32, 4 * 6 }
    };

    public static int ByteLenOf(RtdeType t) => s_len[t];

    public static string ToRtdeTypeString(RtdeType t) => t switch
    {
        RtdeType.BOOL => "BOOL",
        RtdeType.UINT8 => "UINT8",
        RtdeType.INT32 => "INT32",
        RtdeType.UINT32 => "UINT32",
        RtdeType.UINT64 => "UINT64",
        RtdeType.DOUBLE => "DOUBLE",
        RtdeType.VECTOR3D => "VECTOR3D",
        RtdeType.VECTOR6D => "VECTOR6D",
        RtdeType.VECTOR6INT32 => "VECTOR6INT32",
        RtdeType.VECTOR6UINT32 => "VECTOR6UINT32",
        _ => throw new ArgumentOutOfRangeException(nameof(t), t, null)
    };
}
