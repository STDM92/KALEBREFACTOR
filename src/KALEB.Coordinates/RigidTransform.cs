using System.Numerics;

using KALEB.Contracts;

namespace KALEB.Coordinates;

/// <summary>
///     Row-major rigid transform using System.Numerics.Matrix4x4.
///     Layout matches Matrix4x4.CreateTranslation:
///     - Rotation in M11..M33 (row-major 3x3)
///     - Translation in M41, M42, M43 (meters)
/// </summary>
public readonly struct RigidTransform
{
    /// <summary>Maps local -> parent (Slip -> Base for your use-case).</summary>
    public readonly Matrix4x4 T;

    public RigidTransform(Matrix4x4 t)
    {
        T = t;
    }

    /// <summary>
    ///     Build from 12 values: R (row-major 3x3) then t (meters).
    ///     JSON order: [R00,R01,R02,  R10,R11,R12,  R20,R21,R22,  tx,ty,tz]
    /// </summary>
    public static RigidTransform FromM12RowMajor(double[] m12)
    {
        if (m12 is null || m12.Length != 12)
        {
            throw new ArgumentException("Expected 12 numbers: R(row-major 3x3) then t (meters).", nameof(m12));
        }

        var T = new Matrix4x4(
            (float)m12[0], (float)m12[1], (float)m12[2], 0f,
            (float)m12[3], (float)m12[4], (float)m12[5], 0f,
            (float)m12[6], (float)m12[7], (float)m12[8], 0f,
            (float)m12[9], (float)m12[10], (float)m12[11], 1f
        );
        return new RigidTransform(T);
    }

    /// <summary>
    ///     Inverse rigid transform. For T = [R t; 0 1], returns T^{-1} = [R^T  -R^T t; 0 1].
    /// </summary>
    public RigidTransform Inverse()
    {
        // Extract R and t
        var r11 = T.M11;
        var r12 = T.M12;
        var r13 = T.M13;
        var r21 = T.M21;
        var r22 = T.M22;
        var r23 = T.M23;
        var r31 = T.M31;
        var r32 = T.M32;
        var r33 = T.M33;
        var tx = T.M41;
        var ty = T.M42;
        var tz = T.M43;

        // R^-1 = R^T; t' = -R^T * t
        var itx = -(r11 * tx + r21 * ty + r31 * tz);
        var ity = -(r12 * tx + r22 * ty + r32 * tz);
        var itz = -(r13 * tx + r23 * ty + r33 * tz);

        var inv = new Matrix4x4(
            r11, r21, r31, 0f,
            r12, r22, r32, 0f,
            r13, r23, r33, 0f,
            itx, ity, itz, 1f
        );
        return new RigidTransform(inv);
    }

    /// <summary>
    ///     Construct a frame from three points:
    ///     X-axis = normalize(P1 - P0),
    ///     Z-axis = normalize((P1-P0) × (P2-P0)),
    ///     Y-axis = Z × X.
    ///     Translation places origin at P0.
    /// </summary>
    public static RigidTransform FromThreePoints(Vector3 P0, Vector3 P1, Vector3 P2)
    {
        var x = Vector3.Normalize(P1 - P0);
        var v = P2 - P0;
        var z = Vector3.Normalize(Vector3.Cross(x, v));
        if (z.LengthSquared() < 1e-12f)
        {
            throw new ArgumentException("Points are collinear.");
        }

        var y = Vector3.Cross(z, x); // right-handed

        var R = new Matrix4x4(
            x.X, y.X, z.X, 0f,
            x.Y, y.Y, z.Y, 0f,
            x.Z, y.Z, z.Z, 0f,
            0f, 0f, 0f, 1f);

        var T = R;
        T.M41 = P0.X;
        T.M42 = P0.Y;
        T.M43 = P0.Z;
        return new RigidTransform(T);
    }

    /// <summary>
    ///     Apply transform to a point (local -> parent). Equivalent to Point3.Transform with this layout.
    /// </summary>
    //public Point3 TransformPoint(Point3 point) => Vector3.Transform(point, T);
    public Point3 TransformPoint(Point3 point)
    {
        return new Point3 ()
        {
            X = T.M11 * point.X + T.M12 * point.Y + T.M13 * point.Z + T.M41,
            Y = T.M21 * point.X + T.M22 * point.Y + T.M23 * point.Z + T.M42,
            Z = T.M31 * point.X + T.M32 * point.Y + T.M33 * point.Z + T.M43
        };
    }

    /// <summary>
    ///     Transform a local rotation into parent coordinates (ignores translation).
    /// </summary>
    public Matrix4x4 TransformRotation(Matrix4x4 rLocal)
    {
        var rp = new Matrix4x4(
            T.M11, T.M21, T.M31, 0f,
            T.M12, T.M22, T.M32, 0f,
            T.M13, T.M23, T.M33, 0f,
            0f, 0f, 0f, 1f);

        return Matrix4x4.Multiply(rLocal, rp);
    }

    // === Row-Major Rotation Multiplication ===
    // Multiplies two rotation matrices assuming Row-Major layout: result = T_parent * R_local
    private static Matrix4x4 MultiplyRotationsRowMajor(Matrix4x4 tParent, Matrix4x4 rLocal)
    {
        // Extract 3x3 rotation from tParent (row-major)
        float r00 = tParent.M11, r01 = tParent.M12, r02 = tParent.M13;
        float r10 = tParent.M21, r11 = tParent.M22, r12 = tParent.M23;
        float r20 = tParent.M31, r21 = tParent.M32, r22 = tParent.M33;

        // Extract 3x3 rotation from rLocal
        float l00 = rLocal.M11, l01 = rLocal.M12, l02 = rLocal.M13;
        float l10 = rLocal.M21, l11 = rLocal.M22, l12 = rLocal.M23;
        float l20 = rLocal.M31, l21 = rLocal.M32, l22 = rLocal.M33;

        // Row-major multiplication: result[i,j] = sum(row_i[k] * col_j[k])
        return new Matrix4x4(
            r00 * l00 + r01 * l10 + r02 * l20, r00 * l01 + r01 * l11 + r02 * l21, r00 * l02 + r01 * l12 + r02 * l22,
            0f,
            r10 * l00 + r11 * l10 + r12 * l20, r10 * l01 + r11 * l11 + r12 * l21, r10 * l02 + r11 * l12 + r12 * l22,
            0f,
            r20 * l00 + r21 * l10 + r22 * l20, r20 * l01 + r21 * l11 + r22 * l21, r20 * l02 + r21 * l12 + r22 * l22,
            0f,
            0f, 0f, 0f, 1f
        );
    }

    /// <summary>
    ///     Convert a rotation matrix to UR axis-angle vector (Rx,Ry,Rz), radians.
    /// </summary>
    public static Rotation3 RotationToUrAxisAngle(Matrix4x4 r)
    {
        var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
        var angle = 2.0 * Math.Acos(Math.Clamp(q.W, -1.0f, 1.0f));
        var s = Math.Sqrt(Math.Max(1e-16, 1.0 - q.W * q.W));
        var axis = s < 1e-12
            ? new Vector3(1, 0, 0)
            : new Vector3((float)(q.X / s), (float)(q.Y / s), (float)(q.Z / s));
        return new Rotation3(axis.X * angle, axis.Y * angle, axis.Z * angle);
    }

    /// <summary>
    ///     Export as [R(row-major 3x3), t] double[12] (meters).
    /// </summary>
    public double[] ToM12RowMajor()
    {
        return new[]
        {
            T.M11, T.M12, T.M13,
            T.M21, T.M22, T.M23,
            T.M31, T.M32, T.M33,
            T.M41, T.M42, (double)T.M43
        };
    }
}

public static class Rot
{
    public static Matrix4x4 RzDeg(double deg)
    {
        var r = deg * Math.PI / 180.0;
        float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
        return new Matrix4x4(
            c, -s, 0, 0,
            s, c, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1);
    }
}
