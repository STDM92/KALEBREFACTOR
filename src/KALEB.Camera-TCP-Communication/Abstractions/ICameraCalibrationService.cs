namespace KALEB.Camera_TCP_Communication;

public interface ICameraCalibrationService
{
    /// <summary>
    /// Do camera calibration.
    /// Moves the roboter to the calibration points and take pictures.
    /// </summary>
    /// <param name="ct"></param>
    /// <returns>The returned bool indicates calibration Ok</returns>
    public Task DoCalibrationSequence(CancellationToken ct = default);
}
