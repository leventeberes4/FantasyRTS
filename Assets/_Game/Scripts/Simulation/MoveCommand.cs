using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed class MoveCommand
    {
        public int PlayerId { get; }
        public IReadOnlyList<int> UnitIds { get; }
        public Vector3 Destination { get; }
        internal IReadOnlyList<Vector3> Slots { get; }

        internal MoveCommand(int playerId,List<int> ids,List<Vector3> slots)
            : this(playerId,ids,Vector3.Zero)
        {
            if(UnitIds.Count!=slots.Count || ids.Count!=slots.Count)
                throw new System.ArgumentException("Each unit needs exactly one slot.");
            Slots=slots.ToArray();
        }

        public MoveCommand(int playerId, IEnumerable<int> unitIds, Vector3 destination)
        {
            PlayerId = playerId;
            var unique = new List<int>();
            var seen = new HashSet<int>();
            foreach (int id in unitIds)
                if (seen.Add(id)) unique.Add(id);
            UnitIds = unique.AsReadOnly();
            Destination = destination;
        }
    }
}
