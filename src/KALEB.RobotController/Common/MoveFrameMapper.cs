using System.Numerics;

using KALEB.Contracts;
using KALEB.Coordinates;

using NLog;

namespace KALEB.RobotController;

public sealed class MoveFrameMapper : IMoveFrameMapper
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    private readonly IFrameService _frames;

    public MoveFrameMapper(IFrameService frames)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
    }

    public RobotMoveMm SlipToBase(RobotMoveMm m)
    {
        var pose = SlipToBasePose(new Pose3(m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz));
        return new RobotMoveMm(pose.X, pose.Y, pose.Z, pose.Rx, pose.Ry, pose.Rz, m.Speed, m.Accel, m.UseJointMove);
    }

    public RobotMoveMm BaseToSlip(RobotMoveMm m)
    {
        var pose = BaseToSlipPose(new Pose3(m.X, m.Y, m.Z, m.Rx, m.Ry, m.Rz));
        return new RobotMoveMm(pose.X, pose.Y, pose.Z, pose.Rx, pose.Ry, pose.Rz, m.Speed, m.Accel, m.UseJointMove);
    }

    public IReadOnlyList<RobotMoveMm> SlipToBase(IEnumerable<RobotMoveMm> moves)
    {
        var list = new List<RobotMoveMm>();
        foreach (var m in moves)
        {
            list.Add(SlipToBase(m));
        }

        return list;
    }

    public IEnumerable<Pose3> BaseToSlip(IEnumerable<Pose3> moves)
    {
        return moves.Select(BaseToSlipPose);
    }

    public Pose3 SlipToBasePose(Pose3 pose)
    {
        var slip = _frames.SlipToBase;

        Pose3 basePose = Pose3.Zero;

        // position mm→m → transform → mm
        basePose.Position = slip.TransformPoint(pose.Position);

        // rotation (UR axis-angle in SLIP → matrix → transform → UR axis-angle in BASE)
        var RtcpSlip = AxisAngleToMatrix(pose.Rx, pose.Ry, pose.Rz);
        var RtcpBase = slip.TransformRotation(RtcpSlip);
        basePose.Rotation = RigidTransform.RotationToUrAxisAngle(RtcpBase);

        return basePose;
    }

    public Pose3 BaseToSlipPose(Pose3 pose)
    {
        // Invert slip→base once
        //var T = _frames.SlipToBase.T;
        //var Tinv = InvertRigidRowMajor(T);
        //var inv = new RigidTransform(Tinv);
        var inv = _frames.SlipToBase.Inverse();

        Pose3 basePose =  Pose3.Zero;

        // position
        var pBase_m = new Point3((pose.X), (pose.Y), (pose.Z));
        basePose.Position = inv.TransformPoint(pBase_m);

        // rotation
        var RtcpBase = AxisAngleToMatrix(pose.Rx, pose.Ry, pose.Rz);
        var RtcpSlip = inv.TransformRotation(RtcpBase);
        basePose.Rotation = RigidTransform.RotationToUrAxisAngle(RtcpSlip);

        return basePose;
    }

    public Pose3 BaseToSlipWrench(Pose3 wrench)
    {
        var inv = _frames.SlipToBase.Inverse();           // base -> slip
        var RbaseToSlip = inv.TransformRotation(Matrix4x4.Identity);

        var fBase = new Vector3((float)wrench.X,  (float)wrench.Y,  (float)wrench.Z);   // N
        var tBase = new Vector3((float)wrench.Rx, (float)wrench.Ry, (float)wrench.Rz);  // Nm

        var fSlip = Vector3.TransformNormal(fBase, RbaseToSlip);
        var tSlip = Vector3.TransformNormal(tBase, RbaseToSlip);

        return new Pose3(fSlip.X, fSlip.Y, fSlip.Z, tSlip.X, tSlip.Y, tSlip.Z);
    }

    public double BasePoseToSlipZ(Point3 position)
    {
        //var T = _frames.SlipToBase.T;            // slip→base
        //var Tinv = InvertRigidRowMajor(T);
        var inv = _frames.SlipToBase.Inverse(); // base -> slip

        //var z = Tinv.M31*pBase_m.X + Tinv.M32*pBase_m.Y + Tinv.M33*pBase_m.Z + Tinv.M43;
        //return z * 1000.0;
        // var pSlip_m = inv.TransformPoint(position);
        return inv.TransformPoint(position).Z;
    }

    // === local helper ===
    private static Matrix4x4 AxisAngleToMatrix(double rx, double ry, double rz)
    {
        var theta = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        if (theta < 1e-12)
        {
            return Matrix4x4.Identity;
        }

        float ax = (float)(rx / theta), ay = (float)(ry / theta), az = (float)(rz / theta);
        float s = (float)Math.Sin(theta), c = (float)Math.Cos(theta), t = 1f - c;

        /*return new System.Numerics.Matrix4x4(
            t*ax*ax + c,     t*ax*ay - s*az, t*ax*az + s*ay, 0,
            t*ax*ay + s*az,  t*ay*ay + c,    t*ay*az - s*ax, 0,
            t*ax*az - s*ay,  t*ay*az + s*ax, t*az*az + c,    0,
            0,0,0,1);*/

        return new Matrix4x4(
            t * ax * ax + c, t * ax * ay + s * az, t * ax * az - s * ay, 0,
            t * ax * ay - s * az, t * ay * ay + c, t * ay * az + s * ax, 0,
            t * ax * az + s * ay, t * ay * az - s * ax, t * az * az + c, 0,
            0, 0, 0, 1);
    }

    private static Matrix4x4 InvertRigidRowMajor(Matrix4x4 T)
    {
        // Extract rotation R (upper-left 3×3) and translation t (row vector)
        // Row-major: rows are basis directions, translation in M41..M43
        var r11 = T.M11;
        var r12 = T.M21;
        var r13 = T.M31;
        var r21 = T.M12;
        var r22 = T.M22;
        var r23 = T.M32;
        var r31 = T.M13;
        var r32 = T.M23;
        var r33 = T.M33;

        // R^T (since R is orthonormal)
        var RT = new Matrix4x4(
            r11, r12, r13, 0f,
            r21, r22, r23, 0f,
            r31, r32, r33, 0f,
            0f, 0f, 0f, 1f);

        // t is a ROW: (tx, ty, tz) = (M41, M42, M43)
        float tx = T.M41, ty = T.M42, tz = T.M43;

        // Row-vector inverse translation: t_inv = -(t * R^T)
        var tInvX = -(tx * RT.M11 + ty * RT.M12 + tz * RT.M13);
        var tInvY = -(tx * RT.M21 + ty * RT.M22 + tz * RT.M23);
        var tInvZ = -(tx * RT.M31 + ty * RT.M32 + tz * RT.M33);

        // Assemble inverse in row-major layout
        var Tinverse = RT;
        Tinverse.M41 = tInvX;
        Tinverse.M42 = tInvY;
        Tinverse.M43 = tInvZ;
        Tinverse.M44 = 1f;
        return Tinverse;
    }
}
