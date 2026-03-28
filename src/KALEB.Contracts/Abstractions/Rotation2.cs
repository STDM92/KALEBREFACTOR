using CommunityToolkit.Mvvm.ComponentModel;

namespace KALEB.Contracts;

/// <summary>
/// Double point for 3-dimensional coordinates.
/// </summary>
public sealed partial class Rotation2 : ObservableObject
{
    // Constructors
    public Rotation2() : this(0, 0) {}

    public Rotation2(double x, double y)
    {
        _x = x;
        _y = y;
    }

    public Rotation2(int x, int y)
    {
        _x = x;
        _y = y;
    }

    public Rotation2(Rotation2 other)
    {
        if (other == null)
            throw new ArgumentNullException(nameof(other));

        _x = other.X;
        _y = other.Y;
    }

    // Properties
    [ObservableProperty] private double _x;
    [ObservableProperty] private double _y;

    // Values
    public static readonly Rotation2 Zero = new(0.0, 0.0);

    // Functions
    public static Rotation2 operator +(Rotation2 a, Rotation2 b)
    {
        return new Rotation2(a.X + b.X, a.Y + b.Y);
    }

    public static Rotation2 operator -(Rotation2 a, Rotation2 b)
    {
        return new Rotation2(a.X - b.X, a.Y - b.Y);
    }

    public override string ToString() => $"({X}, {Y})";
}
