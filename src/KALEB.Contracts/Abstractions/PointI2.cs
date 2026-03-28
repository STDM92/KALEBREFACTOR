namespace KALEB.Contracts;

/// <summary>
///     Integer point for grid coordinates (column = X, row = Y).
/// </summary>
public readonly record struct PointI2(int X, int Y)
{
    public static readonly PointI2 Zero = new(0, 0);

    public static PointI2 operator +(PointI2 a, PointI2 b)
    {
        return new PointI2(a.X + b.X, a.Y + b.Y);
    }

    public static PointI2 operator -(PointI2 a, PointI2 b)
    {
        return new PointI2(a.X - b.X, a.Y - b.Y);
    }

    public PointI2 ScaleDown(float factor)
    {

        int newX = (int)Math.Round(X * factor);
        int newY = (int)Math.Round(Y * factor);

        return new PointI2(newX, newY);
    }
    public PointI2 ScaleUp(float factor)
    {

        int newX = (int)Math.Round(X / factor);
        int newY = (int)Math.Round(Y / factor);

        return new PointI2(newX, newY);
    }
    public override string ToString() => $"({X}, {Y})";
}
