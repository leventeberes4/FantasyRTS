using System.Numerics;

namespace FantasyRTS.Simulation
{
    public readonly struct UnitState
    {
        public const float DefaultMovementSpeed = 5f;
        public const float DefaultCollisionRadius = 0.5f;

        public float CollisionRadius { get; }
        public float MovementSpeed { get; }
        public int UnitId { get; }
        public int OwnerId { get; }
        public Vector3 PreviousPosition { get; }
        public Vector3 Position { get; }
        public int CurrentHealth { get; }
        public Vector3? Destination { get; }
        public long SharedMoveId { get; }
        public int MaxHealth { get; }

        internal UnitState(int unitId, int ownerId, Vector3 position, int currentHealth, int maxHealth, float movementSpeed,
            float collisionRadius, Vector3? destination = null, Vector3? previousPosition = null, long sharedMoveId = 0)
        {
            UnitId = unitId;
            OwnerId = ownerId;
            PreviousPosition = previousPosition ?? position;
            Position = position;
            CurrentHealth = currentHealth;
            MaxHealth = maxHealth;
            MovementSpeed = movementSpeed;
            CollisionRadius = collisionRadius;
            Destination = destination;
            SharedMoveId = sharedMoveId;
        }

        public Vector3 InterpolatePosition(double tickFraction)
        {
            if (PreviousPosition == Position || tickFraction >= 1)
                return Position;
            if (tickFraction <= 0)
                return PreviousPosition;

            return Vector3.Lerp(PreviousPosition, Position, (float)tickFraction);
        }
    }
}
