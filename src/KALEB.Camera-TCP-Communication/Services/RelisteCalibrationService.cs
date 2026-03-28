using System.Numerics;

using KALEB.Contracts;
using KALEB.RobotController;

using NLog;

namespace KALEB.Camera_TCP_Communication;

public class RelisteCalibrationService : ICameraCalibrationService
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private const double Speed = 250.0;
    private const double Acceleration = 1000.0;

    private readonly ICameraCommandService _cameraCommandService;
    private readonly IRobotAdapter _robotAdapter;
    private readonly IMoveFrameMapper _moveFrameMapper;

    public RelisteCalibrationService(ICameraCommandService cameraCommandService, IRobotAdapter robotAdapter, IMoveFrameMapper moveFrameMapper)
    {
        _cameraCommandService = cameraCommandService ?? throw new ArgumentNullException(nameof(cameraCommandService));
        _robotAdapter = robotAdapter ?? throw new ArgumentNullException(nameof(robotAdapter));
        _moveFrameMapper = moveFrameMapper ?? throw new ArgumentNullException(nameof(moveFrameMapper));
    }

    /// <inheritdoc/>
    public async Task DoCalibrationSequence(CancellationToken ct = default)
    {
        int lockId = Random.Shared.Next(1000, 9999);
        if (!_cameraCommandService.TryLockCameraProgram(lockId))
        {
            logger.Warn("Calibration already active or camera busy, don't start!");
            return;
        }

        try
        {
            if (!_robotAdapter.TryLockRobot(lockId))
            {
                logger.Warn("Cant calibrate because robot is in use!");
                return;
            }

            try
            {
                _cameraCommandService.CameraState.CalibrationActive = true;

                if (_cameraCommandService.CameraConfig.CalibrationPose3List == null ||
                    _cameraCommandService.CameraConfig.CalibrationPose3List.Count == 0)
                {
                    uilogger.Error("There are no calibration points configured!");
                    return;
                }
                else if (_cameraCommandService.CameraConfig.CalibrationPose3List.Count < 4)
                {
                    uilogger.Error(
                        "There are too less calibration points configured, minimum 4 calibration points needed!");
                    return;
                }

                var rms = 0.0;
                var slipPoseList = _moveFrameMapper.BaseToSlip(_cameraCommandService.CameraConfig.CalibrationPose3List)
                    .ToList();
                for (int i = 0; i < _cameraCommandService.CameraConfig.CalibrationPose3List.Count; i++)
                {
                    await _robotAdapter.MoveLinearAsync(_cameraCommandService.CameraConfig.CalibrationPose3List[i],
                        Speed, Acceleration, ct);
                    var cameraResponse = await _cameraCommandService.Calibrate(slipPoseList[i], i, lockId, ct);
                    if ( cameraResponse < 0)
                    {
                        uilogger.Error("Calibration failed!");
                        return;
                    }
                    rms = cameraResponse;
                    if (i > 5 && rms > 0)
                    {
                        uilogger.Info($"Current RMS: {rms:F3}");
                    }
                }

                uilogger.Info($"Calibration sequence complete! Final RMS: {rms:F3}");
            }
            catch (Exception e)
            {
                uilogger.Error(e, "Error calibrating camera!");
            }
            finally
            {
                _cameraCommandService.CameraState.CalibrationActive = false;
                _robotAdapter.TryUnlockRobot(lockId);
            }
        }
        finally
        {
            _cameraCommandService.TryUnlockCameraProgram(lockId);
        }
    }

}
