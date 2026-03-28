using System.Diagnostics;
using System.Numerics;

using KALEB.Contracts;

using Microsoft.Extensions.Options;

using NLog;

namespace KALEB.Coordinates;

public sealed class FrameService : IFrameService
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private RigidTransform _slipToBase;

    public FrameService(IOptionsMonitor<FramesOptions> opt)
    {
        _slipToBase = FromOptions(opt.CurrentValue);
        BaseToSlip = _slipToBase.Inverse();
    }

    public RigidTransform SlipToBase => _slipToBase;
    public RigidTransform BaseToSlip { get; private set; }

    public void SetSlipToBase(RigidTransform t)
    {
        _slipToBase = t; // TODO: persist if needed
        BaseToSlip = _slipToBase.Inverse();
    }

    public Pose3 ToSlip(Pose3 basePoseMm)
    {
        return TransformPose(basePoseMm, BaseToSlip);
    }

    public Pose3 ToBase(Pose3 slipPoseMm)
    {
        return TransformPose(slipPoseMm, _slipToBase);
    }

    private static Pose3 TransformPose(Pose3 p, RigidTransform tf)
    {
        Pose3 retPose = new Pose3();
        // position
        retPose.Position = tf.TransformPoint(p.Position);

        // rotation: UR axis-angle (rotation vector) -> matrix, transform, back to UR axis-angle
        var Rloc = PoseOps.AxisAngleToMatrix(p.Rx, p.Ry, p.Rz);
        var Rout = tf.TransformRotation(Rloc);
        retPose.Rotation = RigidTransform.RotationToUrAxisAngle(Rout);

        return retPose;
    }

    private static RigidTransform FromOptions(FramesOptions o)
    {
        // o.SlipToBase: double[12] = r11..r33, tx,ty,tz (units: use mm consistently across pose + translation)
        var m = o.SlipToBase;
        var T = new Matrix4x4(
            (float)m[0], (float)m[1], (float)m[2], 0,
            (float)m[3], (float)m[4], (float)m[5], 0,
            (float)m[6], (float)m[7], (float)m[8], 0,
            (float)m[9], (float)m[10], (float)m[11], 1
        );
        Debug.WriteLine(
            $"SlipToBase[{m.Length}]: " + string.Join(",", m.Select(v => v.ToString("G"))));
        return new RigidTransform(T);
    }
}
