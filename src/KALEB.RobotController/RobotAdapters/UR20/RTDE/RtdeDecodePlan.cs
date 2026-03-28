using System;
using System.Collections.Generic;
using System.Linq;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal sealed class RtdeDecodePlan
{
    public string RecipeString { get; }
    public string ExpectedTypesCsv { get; }
    public int PayloadBytes { get; }
    public IReadOnlyList<RtdeFieldSpec> Fields { get; }

    public RtdeDecodePlan(IReadOnlyList<RtdeFieldSpec> fields)
    {
        Fields = fields;
        RecipeString = string.Join(',', fields.Select(f => f.Name));
        ExpectedTypesCsv = string.Join(',', fields.Select(f => RtdeTypeUtil.ToRtdeTypeString(f.Type)));
        int total = 0; foreach (var f in fields) total += f.ByteLen; PayloadBytes = total;
    }

    public bool MatchesTypes(string typesCsv)
    {
        if (typesCsv == null) return false;
        static IEnumerable<string> Split(string s) => s
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0);
        var exp = Split(ExpectedTypesCsv).ToArray();
        var got = Split(typesCsv).ToArray();
        if (exp.Length != got.Length) return false;
        for (int i = 0; i < exp.Length; i++)
        {
            if (!string.Equals(exp[i], got[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public void DecodePayload(byte[] payload, ref int ofs, UrStateSnapshot snap)
    {
        var end = ofs + PayloadBytes;
        foreach (var f in Fields)
        {
            f.DecodeInto(payload, ref ofs, snap);
        }
        if (ofs != end)
            throw new InvalidOperationException($"RTDE decode consumed {ofs} but expected {end}");
    }
}
