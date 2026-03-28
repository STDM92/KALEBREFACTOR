using System.Numerics;
using System.Text.Json;
using KALEB.Contracts;
using KALEB.RobotController;

using Microsoft.Extensions.Options;

using NLog;

namespace KALEB.Camera_TCP_Communication;

public class RelisteCommandService : ICameraCommandService
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private int _interlockCameraProgram = 0;

    private readonly IRobotAdapter _robotAdapter;
    private readonly ICameraComService _comService;
    public RelisteCameraState CameraState => _comService.State;

    public CameraComConfig CameraConfig => _comService.ComConfig;

    public RelisteCommandService(ICameraComService comService, IRobotAdapter robotAdapter)
    {
        _comService = comService;
        _robotAdapter = robotAdapter;
    }

    /// <inheritdoc/>
    public bool TryLockCameraProgram(int lockId = 1)
    {
        if (lockId <= 0)
            lockId = 1;

        int oldId = Interlocked.CompareExchange(ref _interlockCameraProgram, lockId, 0);

        if (oldId == 0)
            return true; // lock success

        if (lockId > 1 && oldId == lockId)
            return true; // same owner

        logger.Warn($"Camera program already locked by {_interlockCameraProgram}");
        return false; // not able to lock
    }

    /// <inheritdoc/>
    public bool TryUnlockCameraProgram(int lockId = 1)
    {
        if (lockId <= 0)
            lockId = 1;

        if (Interlocked.CompareExchange(ref _interlockCameraProgram, 0, lockId) == lockId)
            return true;

        if (lockId > 1)
            logger.Warn($"Unlock camera program failed. Locked by {_interlockCameraProgram}, not {lockId}");
        return false;
    }

    /// <inheritdoc/>
    public async Task<double> Calibrate(Pose3 referencePose, int index, CancellationToken ct = default)
    {
        return await Calibrate(referencePose, index,1, ct);
    }

    /// <inheritdoc/>
    public async Task<double> Calibrate(Pose3 referencePose, int index, int lockId = 1, CancellationToken ct = default)
    {
        if (!TryLockCameraProgram(lockId))
        {
            logger.Warn("Calibrate command not possible, other camera program is active.");
            return -1.0;
        }

        try
        {
            string message, response;

            if (index <= 0)
            {
                message = "SS" + _comService.ComConfig.SlotNumber;
                response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct);
                if (response != "0")
                {
                    uilogger.Error($"Camera communication faulty. Messsage: {message}, Response: {response}");
                    return -1.0;
                }

                message = "SNJ" + _comService.ComConfig.JobNrCalibrate + ";" + _comService.ComConfig.SlotNumber;
                response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct);
                if (response != "0")
                {
                    uilogger.Error($"Camera communication faulty. Messsage: {message}, Response: {response}");
                    return -1.0;
                }
            }
            else if (_comService.State.ActiveProgramNumber != _comService.ComConfig.JobNrCalibrate)
            {
                uilogger.Warn(
                    $"Requested referencing id {index} but Reliste has wrong job number! Restart Calibration.");
                logger.Warn($"Requested JobNr: {_comService.ComConfig.JobNrCalibrate}, Current Camera Job Number: {_comService.State.ActiveProgramNumber}");
                return -1.0;
            }

            message = "SR" + _comService.ComConfig.RegisterForCalibration + "S";
            message += JsonSerializer.Serialize(new CalibrationMessageData(index, referencePose));
            response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct);
            if (response != "0")
            {
                uilogger.Error($"Camera communication faulty. Messsage: {message}, Response: {response}");
                Interlocked.Exchange(ref _interlockCameraProgram, 0);
                return -1.0;
            }

            message = "TRIGW" + _comService.ComConfig.SlotNumber;
            response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct);
            if (response != "0")
            {
                uilogger.Error($"Camera communication faulty. Messsage: {message}, Response: {response}");
                Interlocked.Exchange(ref _interlockCameraProgram, 0);
                return -1.0;
            }

            var rcvDataLink = await _comService.ReadDataLinkAsync(ct);
            if (string.IsNullOrWhiteSpace(rcvDataLink))
            {
                uilogger.Error($"Camera communication receiving Datalink wasn't possible");
                return -1.0;
            }

            var responseData = JsonSerializer.Deserialize<CalibrationRcvData>(rcvDataLink);
            if (responseData.Index != index)
            {
                uilogger.Error(
                    $"Camera communication faulty. Reliste responded with wrong calibration id: {responseData.Index}, expected: {index}!");
                return -1.0;
            }

            return responseData.RMS;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Error while trying to take picture.");
            return -1.0;
        }
        finally
        {
            TryUnlockCameraProgram(); // unlock default, so only if default id = 1
        }
    }

    private class CalibrationMessageData(int index, Pose3 pose)
    {
        public int Index { get; set; } = index;
        public double X { get; set; } = pose.X;
        public double Y { get; set; } = pose.Y;
        public double Z { get; set; } = pose.Z;
        public double Rx { get; set; } = pose.Rx;
        public double Ry { get; set; } = pose.Ry;
        public double Rz { get; set; } = pose.Rz;
    }

    private class CalibrationRcvData(int index, double rms)
    {
        public int Index { get; set; } = index;
        public double RMS { get; set; } = rms;
    }

    /// <inheritdoc/>
    public async Task<string?> TakePictureAsync(CancellationToken ct = default)
    {
        if (!TryLockCameraProgram()) // default lock with id = 1
        {
            uilogger.Debug("TakePictureAsync skipped: camera program already running.");
            return null;
        }

        try
        {
            // Switch on station
            var message = "SS" + _comService.ComConfig.SlotNumber + ";1";
            var response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct).ConfigureAwait(false);
            if (response != "0")
            {
                uilogger.Error($"Camera communication faulty. Message: {message}, Response: {response}");
                return null;
            }

            // Select job number
            message = "SNJ" + _comService.ComConfig.JobNrTakePicture + ";" + _comService.ComConfig.SlotNumber;
            response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct).ConfigureAwait(false);
            if (response != "0")
            {
                uilogger.Error($"Camera communication faulty. Message: {message}, Response: {response}");
                return null;
            }

            // Trigger and wait for program
            message = "TRIGW" + _comService.ComConfig.SlotNumber;
            response = await _comService.SendMessageAndWaitForAnswerAsync(message, ct).ConfigureAwait(false);
            if (response != "0")
            {
                uilogger.Error($"Camera communication faulty. Message: {message}, Response: {response}");
                return null;
            }

            // Get picture json
            var cameraJsonFile = await _comService.WriteDataLinkIntoJsonFileAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cameraJsonFile))
            {
                uilogger.Error("Camera communication faulty, no picture received.");
                return null;
            }

            return cameraJsonFile;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            uilogger.Error(ex, "Error while trying to take picture.");
            return null;
        }
        finally
        {
            TryUnlockCameraProgram(); // default unlock
        }
    }
}


