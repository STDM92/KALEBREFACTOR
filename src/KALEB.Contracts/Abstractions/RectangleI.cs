namespace KALEB.Contracts;

public readonly record struct RectangleI(int X, int Y, int Width, int Height)
{
    public override string ToString() => $"({X}, {Y})";
}
