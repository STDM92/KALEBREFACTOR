namespace KALEB.Contracts;

/// <summary>
/// A 4-corner quadrilateral in image/workspace pixel coordinates.
/// Point order is whatever your JSON uses (X0/Y0 ... X3/Y3).
/// </summary>
public readonly record struct QuadF(
    float TLx, float TLy,
    float TRx, float TRy,
    float BRx, float BRy,
    float BLx, float BLy);
