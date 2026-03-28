using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;

namespace KALEB.Contracts;

public sealed partial class Pose2 : ObservableObject
{
    // =========================
    // Observable sub-objects
    // =========================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(X))]
    [NotifyPropertyChangedFor(nameof(Y))]
    private Point2 position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rx))]
    [NotifyPropertyChangedFor(nameof(Ry))]
    private Rotation2 rotation;

    // =========================
    // Constructors
    // =========================

    public Pose2()
    {
        Position = new Point2();
        Rotation = new Rotation2();
    }

    public Pose2(double x, double y, double rx, double ry)
        : this()
    {
        Position = new Point2(x, y);
        Rotation = new Rotation2(rx, ry);
    }

    public Pose2(Point2 position, double rx, double ry)
        : this()
    {
        Position = new Point2(position);
        Rotation = new Rotation2(rx, ry);
    }

    public Pose2(double x, double y, Rotation2 rotation)
        : this()
    {
        Position = new Point2(x, y);
        Rotation = new Rotation2(rotation);
    }

    public Pose2(Point2 position, Rotation2 rotation)
        : this()
    {
        Position = new Point2(position);
        Rotation = new Rotation2(rotation);
    }

    // =========================
    // Hook / Unhook (generated)
    // =========================

    partial void OnPositionChanged(Point2? oldValue, Point2? newValue)
    {
        if (oldValue != null)
            oldValue.PropertyChanged -= OnPositionPropertyChanged;

        if (newValue != null)
            newValue.PropertyChanged += OnPositionPropertyChanged;
    }

    partial void OnRotationChanged(Rotation2? oldValue, Rotation2? newValue)
    {
        if (oldValue != null)
            oldValue.PropertyChanged -= OnRotationPropertyChanged;

        if (newValue != null)
            newValue.PropertyChanged += OnRotationPropertyChanged;
    }

    // =========================
    // Forwarding
    // =========================

    private void OnPositionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Point2.X))
            OnPropertyChanged(nameof(X));
        else if (e.PropertyName is nameof(Point2.Y))
            OnPropertyChanged(nameof(Y));
    }

    private void OnRotationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Rotation2.X))
            OnPropertyChanged(nameof(Rx));
        else if (e.PropertyName is nameof(Rotation2.Y))
            OnPropertyChanged(nameof(Ry));
    }

    // =========================
    // Convenience properties
    // =========================

    public double X
    {
        get => Position.X;
        set => Position.X = value;
    }

    public double Y
    {
        get => Position.Y;
        set => Position.Y = value;
    }

    public double Rx
    {
        get => Rotation.X;
        set => Rotation.X = value;
    }

    public double Ry
    {
        get => Rotation.Y;
        set => Rotation.Y = value;
    }

    // =========================
    // Values
    // =========================

    public static readonly Pose2 Zero =
        new(new Point2(0.0, 0.0), new Rotation2(0.0, 0.0));

    public override string ToString()
        => $"({X}:{Rx}, {Y}:{Ry})";
}
