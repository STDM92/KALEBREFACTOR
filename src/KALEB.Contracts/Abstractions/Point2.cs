using CommunityToolkit.Mvvm.ComponentModel;

namespace KALEB.Contracts;

/// <summary>
/// Double point for 3-dimensional coordinates.
/// </summary>
public sealed partial class Point2 : ObservableObject
{
    // Constructors
    public Point2() :this(0,0) {}

    public Point2(double x, double y)
    {
        _x = x;
        _y = y;
    }

    public Point2(int x, int y)
    {
        _x = x;
        _y = y;
    }

    public Point2(Point2 point)
    {
        if (point == null)
            throw new ArgumentNullException(nameof(point));

        _x = point.X;
        _y = point.Y;
    }

    // Properties
    [ObservableProperty] private double _x;
    [ObservableProperty] private double _y;

    // Values
    public static readonly Point2 Zero = new(0.0, 0.0);

    // Functions
    public static Point2 operator +(Point2 a, Point2 b)
    {
        return new Point2(a.X + b.X, a.Y + b.Y);
    }

    public static Point2 operator -(Point2 a, Point2 b)
    {
        return new Point2(a.X - b.X, a.Y - b.Y);
    }

    public Point2 ScaleDown(double factor)
    {
        return new Point2(X * factor, Y * factor);
    }
    public Point2 ScaleUp(double factor)
    {
        return new Point2(X / factor, Y / factor);
    }
    public override string ToString() => $"({X}, {Y})";
}
