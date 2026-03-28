namespace KALEB.UI.Wpf;

public sealed class ChuteOptions
{
    public double LengthMm { get; set; } = 120.0;

    public DropoffOptions Dropoff { get; set; } = new();

    public sealed class DropoffOptions
    {
        public double AlongMm { get; set; } = 60.0;
        public double LateralOffsetMm { get; set; } = 0.0;
    }
}
