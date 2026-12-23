using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed class MoveCommandQueue
    {
        private readonly UnitRegistry registry;
        private readonly Queue<MoveCommand> pending = new Queue<MoveCommand>();
        private readonly List<NavigationAssignedSlot> assigned = new List<NavigationAssignedSlot>();
        private long sharedMoveId;
        private SharedDestinationResolver sharedDestinations;
        public event Action<int, IReadOnlyList<NavigationAssignedSlot>, long> GroupAccepted;

        public MoveCommandQueue(UnitRegistry registry, SimulationClock clock, bool subscribeToClock = true)
        {
            this.registry = registry;
            if (subscribeToClock) clock.Ticked += ProcessTick;
        }

        public void ConfigureSharedDestinations(SharedDestinationResolver resolver)
        {
            sharedDestinations = resolver;
        }

        public bool TrySubmit(MoveCommand command)
        {
            if (!IsValid(command))
                return false;

            pending.Enqueue(command);
            return true;
        }

        private bool IsValid(MoveCommand command)
        {
            if (command == null || command.UnitIds.Count == 0)
                return false;

            foreach (int id in command.UnitIds)
                if (!registry.TryGet(id, out var unit) || unit.OwnerId != command.PlayerId)
                    return false;

            return true;
        }

        public void ProcessTick(long tick)
        {
            while (pending.Count > 0)
            {
                var command = pending.Dequeue();
                // A target may have disappeared while this order was waiting.
                if (!IsValid(command))
                    continue;

                AssignDestinations(command);
                GroupAccepted?.Invoke(command.PlayerId, assigned, tick);
            }
        }

        private void AssignDestinations(MoveCommand command)
        {
            assigned.Clear();
            long group = command.UnitIds.Count > 1 ? checked(++sharedMoveId) : 0;
            foreach (int id in command.UnitIds)
            {
                var destination = command.Destination;
                if (group != 0 && sharedDestinations != null &&
                    registry.TryGet(id, out var unit) &&
                    !sharedDestinations.TryResolve(unit, destination, out destination))
                {
                    registry.SetDestination(id, null);
                    continue;
                }
                registry.SetDestination(id, destination, group);
                assigned.Add(new NavigationAssignedSlot(id, destination));
            }
        }
    }
}
