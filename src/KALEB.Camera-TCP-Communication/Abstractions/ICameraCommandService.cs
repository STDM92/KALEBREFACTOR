using KALEB.Contracts;

namespace KALEB.Camera_TCP_Communication;

public interface ICameraCommandService
{
    public RelisteCameraState CameraState  { get; }

    public CameraComConfig CameraConfig  { get; }

    /// <summary>
    /// Lock other commands
    /// </summary>
    /// <param name="lockId">With setting an id > 0 there is an owner set only the owner could unlock again.
    /// 1 is the default owner </param>
    /// <returns>true if sam owner (locked already by this id) or lock success</returns>
    public bool TryLockCameraProgram(int lockId = 1);

    /// <summary>
    /// Unlock other commands
    /// </summary>
    /// <param name="lockId">Only unlock if locked id is same as id. Default 1 command unlock itself</param>
    /// <returns>true if success unlock</returns>
    public bool TryUnlockCameraProgram(int lockId = 1);


    /// <summary>
    /// Calibration of camera with given points from roboter positions.
    /// </summary>
    /// <param name="referencePose">The list of calibration points taught in roboter.
    /// The list must contain minimum 1 Point</param>
    /// <param name="index">The id of reference point.
    /// Starting at 0 = new calibration, followup </param>
    /// <returns>The returned double indicates the deviation.
    /// A id below 0 indicates an error, the whole calibration must be repeated.</returns>
    /// <param name="ct">Cancellation Token if you want to interrupt or cancel communication Command.</param>
    public Task<double> Calibrate(Pose3 referencePose, int index, CancellationToken ct = default);

    /// <summary>
    /// Calibration of camera with given points from roboter positions.
    /// </summary>
    /// <param name="referencePose">The list of calibration points taught in roboter.
    /// The list must contain minimum 1 Point</param>
    /// <param name="index">The id of reference point.
    /// Starting at 0 = new calibration, followup </param>
    /// <param name="lockId">Lock other commands with program change
    /// Default = 1</param>
    /// <returns>The returned double indicates the deviation.
    /// A id below 0 indicates an error, the whole calibration must be repeated.</returns>
    /// <param name="ct">Cancellation Token if you want to interrupt or cancel communication Command.</param>
    public Task<double> Calibrate(Pose3 referencePose, int index, int lockId = 1, CancellationToken ct = default);

    /// <summary>
    /// Command for camera to take picture.
    /// </summary>
    /// <param name="ct">Cancellation Token if you want to interrupt or cancel communication Command.</param>
    /// <returns>Json string from data link, if null there was a failure.</returns>
    public Task<string?> TakePictureAsync(CancellationToken ct = default);
}
