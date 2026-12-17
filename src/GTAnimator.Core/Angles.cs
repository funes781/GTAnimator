using System.Numerics;

namespace GTAnimator.Core;

/// <summary>XYZ angles in degrees (for edit fields) &lt;-&gt; quaternion.</summary>
public static class Angles
{
    public static Quaternion ToQuaternion(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X);
        var y = Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y);
        var z = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z);
        return Quaternion.Concatenate(Quaternion.Concatenate(x, y), z);
    }

    public static Vector3 FromQuaternion(Quaternion q)
    {
        var x = MathF.Atan2(2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        var y = MathF.Asin(Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1));
        var z = MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z));
        return new Vector3(x, y, z) * (180f / MathF.PI);
    }
}
