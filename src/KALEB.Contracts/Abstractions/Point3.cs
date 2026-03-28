using System.Numerics;

using CommunityToolkit.Mvvm.ComponentModel;

namespace KALEB.Contracts;

/// <summary>
/// Double point for 3-dimensional coordinates.
/// </summary>
public sealed partial class Point3 : ObservableObject
{
    // Constructors
    public Point3() : this(0, 0, 0) { }

    public Point3(double x, double y, double z)
    {
        _x = x;
        _y = y;
        _z = z;
    }

    public Point3(int x, int y, int z)
    {
        _x = x;
        _y = y;
        _z = z;
    }

    public Point3(Point3 rotation)
    {
        if (rotation == null)
            throw new ArgumentNullException(nameof(rotation));

        _x = rotation.X;
        _y = rotation.Y;
        _z = rotation.Z;
    }

    // Properties
    [ObservableProperty] private double _x;
    [ObservableProperty] private double _y;
    [ObservableProperty] private double _z;

    // Values
    public static readonly Point3 Zero = new(0.0, 0.0, 0.0);

    // Functions
    public static Point3 operator +(Point3 a, Point3 b)
    {
        return new Point3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    }

    public static Point3 operator -(Point3 a, Point3 b)
    {
        return new Point3(a.X - b.X, a.Y - b.Y,  a.Z - b.Z);
    }

    public Point3 ScaleDown(double factor)
    {
        return new Point3(_x * factor, Y * factor, Z * factor);
    }
    public Point3 ScaleUp(double factor)
    {
        return new Point3(_x / factor, Y / factor, Z / factor);
    }
    public override string ToString() => $"({_x}, {Y}, {Z})";
}
