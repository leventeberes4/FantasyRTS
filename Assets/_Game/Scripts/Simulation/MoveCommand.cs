using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed class MoveCommand
    {
        public int PlayerId { get; }
        public IReadOnlyList<int> UnitIds { get; }
        public Vector3 Destination { get; }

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
