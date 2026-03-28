using System.Numerics;

using NLog;

namespace KALEB.Coordinates;

public static class PoseOps
{
    private static readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger uilogger = LogManager.GetLogger("UiLogger");

    public static Matrix4x4 AxisAngleToMatrix(double rx, double ry, double rz)
    {
        var angle = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        if (angle < 1e-12)
        {
            return Matrix4x4.Identity;
        }

        var ax = rx / angle;
        var ay = ry / angle;
        var az = rz / angle;
        var q = Quaternion.CreateFromAxisAngle(new Vector3((float)ax, (float)ay, (float)az), (float)angle);
        return Matrix4x4.CreateFromQuaternion(q);
    }

    // ZYX yaw (around +Z), radians
    public static double YawFromAxisAngle(double rx, double ry, double rz)
    {
        var angle = Math.Sqrt(rx * rx + ry * ry + rz * rz);
        if (angle < 1e-12)
        {
            return 0.0;
        }

        var ax = rx / angle;
        var ay = ry / angle;
        var az = rz / angle;
        var q = Quaternion.CreateFromAxisAngle(new Vector3((float)ax, (float)ay, (float)az), (float)angle);
        return YawFromQuaternion(q);
    }

    public static double YawFromQuaternion(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        var siny_cosp = 2 * (q.W * q.Z + q.X * q.Y);
        var cosy_cosp = 1 - 2 * (q.Y * q.Y + q.Z * q.Z);
        return Math.Atan2(siny_cosp, cosy_cosp);
    }
}
