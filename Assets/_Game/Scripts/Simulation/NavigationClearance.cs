using System;

namespace FantasyRTS.Simulation
{
    internal static class NavigationClearance
    {
        // Exact squared distance from a segment to an axis-aligned closed rectangle.
        // If they do not intersect, a closest pair includes a segment endpoint
        // or a rectangle vertex (including the parallel-edge case).
        public static double SegmentRectangleDistanceSquared(double ax, double az, double bx, double bz,
            double minX, double minZ, double maxX, double maxZ)
        {
            double deltaX = bx - ax, deltaZ = bz - az;
            double enter = 0, exit = 1;
            if (Clip(ax, deltaX, minX, maxX, ref enter, ref exit) &&
                Clip(az, deltaZ, minZ, maxZ, ref enter, ref exit))
                return 0;

            double distance = Math.Min(PointRectangle(ax, az, minX, minZ, maxX, maxZ),
                PointRectangle(bx, bz, minX, minZ, maxX, maxZ));
            distance = Math.Min(distance, PointSegment(minX, minZ, ax, az, deltaX, deltaZ));
            distance = Math.Min(distance, PointSegment(minX, maxZ, ax, az, deltaX, deltaZ));
            distance = Math.Min(distance, PointSegment(maxX, minZ, ax, az, deltaX, deltaZ));
            return Math.Min(distance, PointSegment(maxX, maxZ, ax, az, deltaX, deltaZ));
        }

        private static bool Clip(double origin, double delta, double min, double max,
            ref double enter, ref double exit)
        {
            if (delta == 0)
                return origin >= min && origin <= max;
            double near = (min - origin) / delta;
            double far = (max - origin) / delta;
            if (near > far)
            {
                double swap = near;
                near = far;
                far = swap;
            }
            enter = Math.Max(enter, near);
            exit = Math.Min(exit, far);
            return enter <= exit;
        }

        private static double PointRectangle(double x, double z, double minX, double minZ,
            double maxX, double maxZ)
        {
            double dx = x - Math.Clamp(x, minX, maxX);
            double dz = z - Math.Clamp(z, minZ, maxZ);
            return dx * dx + dz * dz;
        }

        private static double PointSegment(double x, double z, double ax, double az,
            double dx, double dz)
        {
            double lengthSquared = dx * dx + dz * dz;
            double t = lengthSquared == 0 ? 0 :
                Math.Clamp(((x - ax) * dx + (z - az) * dz) / lengthSquared, 0, 1);
            double offsetX = x - (ax + t * dx);
            double offsetZ = z - (az + t * dz);
            return offsetX * offsetX + offsetZ * offsetZ;
        }
    }
}
