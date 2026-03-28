using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;

namespace KALEB.Contracts;

public sealed partial class Pose3 : ObservableObject
{
    // =========================
    // Observable sub-objects
    // =========================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(X))]
    [NotifyPropertyChangedFor(nameof(Y))]
    [NotifyPropertyChangedFor(nameof(Z))]
    private Point3 _position = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rx))]
    [NotifyPropertyChangedFor(nameof(Ry))]
    [NotifyPropertyChangedFor(nameof(Rz))]
    private Rotation3 _rotation = new();

    // =========================
    // Constructors
    // =========================

    public Pose3()
    {
        HookPosition(Position);
        HookRotation(Rotation);
    }

    public Pose3(double x, double y, double z, double rx, double ry, double rz) : this()
    {
        Position = new Point3(x, y, z);
        Rotation = new Rotation3(rx, ry, rz);
    }

    public Pose3(Point3 point, double rx, double ry, double rz) : this()
    {
        Position = new Point3(point);
        Rotation = new Rotation3(rx, ry, rz);
    }

    public Pose3(double x, double y, double z, Rotation3 rotation) : this()
    {
        Position = new Point3(x, y, z);
        Rotation = new Rotation3(rotation);
    }

    public Pose3(Point3 point, Rotation3 rotation) : this()
    {
        Position = new Point3(point);
        Rotation = new Rotation3(rotation);
    }

    // =========================
    // Partial hooks (generated)
    // =========================

    partial void OnPositionChanged(Point3 oldValue, Point3 newValue)
    {
        UnhookPosition(oldValue);
        HookPosition(newValue);

        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        OnPropertyChanged(nameof(Z));
    }

    partial void OnRotationChanged(Rotation3 oldValue, Rotation3 newValue)
    {
        UnhookRotation(oldValue);
        HookRotation(newValue);

        OnPropertyChanged(nameof(Rx));
        OnPropertyChanged(nameof(Ry));
        OnPropertyChanged(nameof(Rz));
    }

    // =========================
    // Event forwarding
    // =========================

    private void HookPosition(Point3 p)
    {
        p.PropertyChanged += OnPositionPropertyChanged;
    }

    private void UnhookPosition(Point3 p)
    {
        p.PropertyChanged -= OnPositionPropertyChanged;
    }

    private void OnPositionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Point3.X))
            OnPropertyChanged(nameof(X));
        else if (e.PropertyName is nameof(Point3.Y))
            OnPropertyChanged(nameof(Y));
        else if (e.PropertyName is nameof(Point3.Z))
            OnPropertyChanged(nameof(Z));
    }

    private void HookRotation(Rotation3 r)
    {
        r.PropertyChanged += OnRotationPropertyChanged;
    }

    private void UnhookRotation(Rotation3 r)
    {
        r.PropertyChanged -= OnRotationPropertyChanged;
    }

    private void OnRotationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Rotation3.X))
            OnPropertyChanged(nameof(Rx));
        else if (e.PropertyName is nameof(Rotation3.Y))
            OnPropertyChanged(nameof(Ry));
        else if (e.PropertyName is nameof(Rotation3.Z))
            OnPropertyChanged(nameof(Rz));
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

    public double Z
    {
        get => Position.Z;
        set => Position.Z = value;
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

    public double Rz
    {
        get => Rotation.Z;
        set => Rotation.Z = value;
    }

    // =========================
    // Values
    // =========================

    public static readonly Pose3 Zero =
        new(new Point3(0, 0, 0), new Rotation3(0, 0, 0));

    public override string ToString()
        => $"({X}:{Rx}, {Y}:{Ry}, {Z}:{Rz})";
}
