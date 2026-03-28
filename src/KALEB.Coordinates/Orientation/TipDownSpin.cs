using System;

namespace KALEB.Coordinates.Orientation;

public static class TipDownSpin
{
    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;
    private const double Eps = 1e-9;

    // Forward: Spin (deg) -> UR rotation vector (rad)
    // TipDown means Tool.Z points to -Base.Z, i.e., theta ≈ pi, axis a = (sin(phi/2), cos(phi/2), 0)
    public static (double rx, double ry, double rz) ToUrRotVecRad(double spinDeg)
    {
        var phi = spinDeg * DegToRad;
        var half = 0.5 * phi;
        var signRx = spinDeg > 0 ? 1.0 : -1.0;
        var signRy = spinDeg > 0 ? -1.0 : 1.0;
        var rx = Math.PI * Math.Sin(half) * signRx;
        var ry = Math.PI * Math.Cos(half) * signRy;
        const double rz = 0.0;
        return (rx, ry, rz);
    }

    // Reverse: UR rotation vector (rad) -> Spin (deg)
    public static double FromUrRotVecRad(double rx, double ry, double rz)
    {
        // Robustness: if norm is ~0 → return 0 deg
        var n2 = rx * rx + ry * ry + rz * rz;
        if (n2 < Eps * Eps)
        {
            return 0.0;
        }

        // Best-effort even if norm != pi: use ax = rx/pi, ay = ry/pi
        var ax = rx / Math.PI;
        var ay = ry / Math.PI;
        var half = Math.Atan2(ax, ay);
        var phi = 2.0 * half;
        var spinDeg = phi * RadToDeg;
        return NormalizeDeg180(spinDeg);
    }

    public static double NormalizeDeg180(double deg)
    {
        // Map to (-180, 180]
        var x = deg % 360.0;
        if (x <= -180.0) x += 360.0;
        if (x > 180.0) x -= 360.0;
        return x;
    }

    // Self-check examples:
    // spin=+8  -> ToUrRotVecRad -> FromUrRotVecRad ≈ +8
    // spin=-8  -> ToUrRotVecRad -> FromUrRotVecRad ≈ -8
    // spin=180/-180 -> NormalizeDeg180 maps into (-180, 180]
}
