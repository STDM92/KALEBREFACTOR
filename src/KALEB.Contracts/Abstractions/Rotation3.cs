using CommunityToolkit.Mvvm.ComponentModel;

namespace KALEB.Contracts;

/// <summary>
/// Double point for 3-dimensional coordinates.
/// </summary>
public sealed partial class Rotation3 : ObservableObject
{
    // Constructors
    public Rotation3() : this(0.0, 0.0, 0.0) { }

    public Rotation3(double x, double y, double z)
    {
        _x = x;
        _y = y;
        _z = z;
    }

    public Rotation3(int x, int y, int z)
    {
        _x = x;
        _y = y;
        _z = z;
    }

    public Rotation3(Rotation3 other)
    {
        if (other == null)
            throw new ArgumentNullException(nameof(other));

        _x = other.X;
        _y = other.Y;
        _z = other.Z;
    }

    // Properties
    [ObservableProperty] private double _x;
    [ObservableProperty] private double _y;
    [ObservableProperty] private double _z;

    // Values
    public static readonly Rotation3 Zero = new(0.0, 0.0, 0.0);

    // Functions
    public static Rotation3 operator +(Rotation3 a, Rotation3 b)
    {
        return new Rotation3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    }

    public static Rotation3 operator -(Rotation3 a, Rotation3 b)
    {
        return new Rotation3(a.X - b.X, a.Y - b.Y,  a.Z - b.Z);
    }

    public override string ToString() => $"({X}, {Y}, {Z})";
}
