using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed class UnitRegistry
    {
        public const float DefaultCellSize = 10f;
        public float CellSize { get; }

        private readonly Dictionary<int, UnitState> units = new Dictionary<int, UnitState>();
        private readonly Dictionary<(int x, int z), HashSet<int>> cells = new Dictionary<(int, int), HashSet<int>>();
        private int lastId;
        internal event Action<int> RouteInvalidated;

        public UnitRegistry(float cellSize = DefaultCellSize)
        {
            if (cellSize <= 0 || float.IsNaN(cellSize) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize));

            CellSize = cellSize;
        }

        public int Count => units.Count;

        // IDs belong to this registry and are never reused after removal.
        public int Register(int ownerId, Vector3 position, int currentHealth, int maxHealth,
            float movementSpeed = UnitState.DefaultMovementSpeed, float collisionRadius = UnitState.DefaultCollisionRadius)
        {
            if (movementSpeed < 0 || float.IsNaN(movementSpeed) || float.IsInfinity(movementSpeed))
                throw new System.ArgumentOutOfRangeException(nameof(movementSpeed));

            if (collisionRadius < 0 || float.IsNaN(collisionRadius) || float.IsInfinity(collisionRadius))
                throw new ArgumentOutOfRangeException(nameof(collisionRadius));

            int id = checked(++lastId);
            units.Add(id, new UnitState(id, ownerId, position, currentHealth, maxHealth, movementSpeed, collisionRadius));
            AddToCell(CellAt(position), id);
            return id;
        }

        public bool TryGet(int unitId, out UnitState unit) => units.TryGetValue(unitId, out unit);

        public IEnumerable<UnitState> Units => units.Values;

        // Explicit position changes are teleports. Reset both samples immediately.
        public bool TrySetPosition(int unitId, Vector3 position)
        {
            if (!units.TryGetValue(unitId, out var unit))
                return false;

            SetMotion(unitId, position, unit.Destination, position,
                unit.Destination.HasValue ? unit.SharedMoveId : 0);
            RouteInvalidated?.Invoke(unitId);
            return true;
        }

        internal void SetDestination(int unitId, Vector3? destination, long sharedMoveId = 0)
        {
            var unit = units[unitId];
            SetMotion(unitId, unit.Position, destination, unit.PreviousPosition, sharedMoveId);
            RouteInvalidated?.Invoke(unitId);
        }

        internal void SetMotion(int unitId, Vector3 position, Vector3? destination,
            Vector3? previousPosition = null, long? sharedMoveId = null)
        {
            var unit = units[unitId];
            if (unit.Position.X != position.X || unit.Position.Z != position.Z)
            {
                var previous = CellAt(unit.Position);
                var next = CellAt(position);
                if (previous != next)
                {
                    RemoveFromCell(previous, unitId);
                    AddToCell(next, unitId);
                }
            }

            units[unitId] = new UnitState(unitId, unit.OwnerId, position,
                unit.CurrentHealth, unit.MaxHealth, unit.MovementSpeed, unit.CollisionRadius,
                destination, previousPosition ?? unit.Position,
                sharedMoveId ?? (destination.HasValue || !unit.Destination.HasValue ? unit.SharedMoveId : 0));
        }

        public bool Remove(int unitId)
        {
            if (!units.TryGetValue(unitId, out var unit))
                return false;

            RemoveFromCell(CellAt(unit.Position), unitId);
            units.Remove(unitId);
            RouteInvalidated?.Invoke(unitId);
            return true;
        }

        private int CellIndex(double coordinate)
        {
            // Floor keeps positions just below zero in the negative cell.
            double index = Math.Floor(coordinate / CellSize);
            return (int)Math.Clamp(index, int.MinValue, int.MaxValue);
        }

        private (int x, int z) CellAt(Vector3 position) => (CellIndex(position.X), CellIndex(position.Z));

        private void AddToCell((int x, int z) cell, int id)
        {
            if (!cells.TryGetValue(cell, out var members))
                cells.Add(cell, members = new HashSet<int>());
            members.Add(id);
        }

        private void RemoveFromCell((int x, int z) cell, int id)
        {
            var members = cells[cell];
            members.Remove(id);
            if (members.Count == 0)
                cells.Remove(cell);
        }

        /// <summary>Returns IDs within the inclusive horizontal radius, in no particular order.</summary>
        public List<int> QueryRadius(Vector3 center, float radius)
        {
            var result = new List<int>();
            QueryRadius(center, radius, result);
            return result;
        }

        internal void QueryRadius(Vector3 center, float radius, List<int> result)
        {
            if (radius < 0 || float.IsNaN(radius) || float.IsInfinity(radius))
                throw new ArgumentOutOfRangeException(nameof(radius));

            result.Clear();
            double radiusSquared = (double)radius * radius;
            int minX = CellIndex((double)center.X - radius);
            int maxX = CellIndex((double)center.X + radius);
            int minZ = CellIndex((double)center.Z - radius);
            int maxZ = CellIndex((double)center.Z + radius);

            // Large queries on a sparse grid can cover billions of empty cells.
            double area = ((double)maxX - minX + 1) * ((double)maxZ - minZ + 1);
            if (area > cells.Count)
            {
                foreach (var pair in cells)
                    if (pair.Key.x >= minX && pair.Key.x <= maxX && pair.Key.z >= minZ && pair.Key.z <= maxZ)
                        Collect(pair.Value);
            }
            else
            {
                for (long x = minX; x <= maxX; x++)
                    for (long z = minZ; z <= maxZ; z++)
                        if (cells.TryGetValue(((int)x, (int)z), out var members))
                            Collect(members);
            }

            void Collect(HashSet<int> members)
            {
                foreach (int id in members)
                {
                    var position = units[id].Position;
                    double dx = (double)position.X - center.X;
                    double dz = (double)position.Z - center.Z;
                    if (dx * dx + dz * dz <= radiusSquared)
                        result.Add(id);
                }
            }
        }
    }
}
