using System;

namespace FantasyRTS.Simulation
{
    public readonly struct MovementProfile
    {
        public const uint LandTerrain = 1;
        public const float ClearanceIncrement = 0.5f;

        public int Id { get; }
        public float Radius { get; }
        public uint AllowedTerrain { get; }
        public ushort CostMultiplier { get; }

        public static MovementProfile DefaultLand =>
            new MovementProfile(0, UnitState.DefaultCollisionRadius, LandTerrain);

        public MovementProfile(int id, float radius, uint allowedTerrain, ushort costMultiplier = 1)
        {
            if (id < 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (radius < 0 || float.IsNaN(radius) || float.IsInfinity(radius))
                throw new ArgumentOutOfRangeException(nameof(radius));
            if (allowedTerrain == 0) throw new ArgumentOutOfRangeException(nameof(allowedTerrain));
            if (costMultiplier == 0) throw new ArgumentOutOfRangeException(nameof(costMultiplier));

            Id = id;
            Radius = radius;
            AllowedTerrain = allowedTerrain;
            CostMultiplier = costMultiplier;
        }
    }

    // Values also define the bit positions in a transition mask.
    public enum NavigationDirection : byte
    {
        North = 0, NorthEast = 1, East = 2, SouthEast = 3,
        South = 4, SouthWest = 5, West = 6, NorthWest = 7
    }

    internal static class NavigationDirections
    {
        private static readonly int[] X = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] Z = { 1, 1, 0, -1, -1, -1, 0, 1 };

        public static bool TryOffset(NavigationDirection direction, out int x, out int z)
        {
            int index = (int)direction;
            if (index >= X.Length)
            {
                x = z = 0;
                return false;
            }
            x = X[index];
            z = Z[index];
            return true;
        }
    }
}
