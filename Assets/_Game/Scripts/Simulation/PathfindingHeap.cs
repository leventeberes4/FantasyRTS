using System;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("FantasyRTS.Simulation.Tests")]

namespace FantasyRTS.Simulation
{
    internal sealed class PathfindingHeap
    {
        internal readonly struct Node
        {
            public readonly int Cell;
            public readonly int Score;
            public readonly int Cost;

            public Node(int cell, int score, int cost)
            {
                Cell = cell;
                Score = score;
                Cost = cost;
            }
        }

        private readonly Node[] nodes;
        // Zero means absent, otherwise the value is the heap index plus one.
        private readonly int[] positions;
        public int Count { get; private set; }

        public PathfindingHeap(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            nodes = new Node[capacity];
            positions = new int[capacity];
        }

        public void Clear()
        {
            for (int i = 0; i < Count; i++)
                positions[nodes[i].Cell] = 0;
            Count = 0;
        }

        internal void ClearOne()
        {
            if (Count > 0) positions[nodes[--Count].Cell] = 0;
        }

        public void InsertOrUpdate(int cell, int score, int cost)
        {
            if ((uint)cell >= (uint)positions.Length)
                throw new ArgumentOutOfRangeException(nameof(cell));

            var node = new Node(cell, score, cost);
            int index = positions[cell] - 1;
            if (index < 0)
            {
                // Every valid cell has at most one entry, so the grid bounds capacity.
                index = Count++;
                Put(index, node);
                SiftUp(index);
                return;
            }

            bool movesUp = Less(node, nodes[index]);
            Put(index, node);
            if (movesUp)
                SiftUp(index);
            else
                SiftDown(index);
        }

        public bool TryExtractMin(out Node result)
        {
            if (Count == 0)
            {
                result = default;
                return false;
            }

            result = nodes[0];
            positions[result.Cell] = 0;
            Count--;
            if (Count > 0)
            {
                Put(0, nodes[Count]);
                SiftDown(0);
            }
            return true;
        }

        private static bool Less(Node a, Node b)
        {
            if (a.Score != b.Score)
                return a.Score < b.Score;
            if (a.Cost != b.Cost)
                return a.Cost < b.Cost;
            return a.Cell < b.Cell;
        }

        private void Put(int index, Node node)
        {
            nodes[index] = node;
            positions[node.Cell] = index + 1;
        }

        private void SiftUp(int index)
        {
            Node node = nodes[index];
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (!Less(node, nodes[parent]))
                    break;
                Put(index, nodes[parent]);
                index = parent;
            }
            Put(index, node);
        }

        private void SiftDown(int index)
        {
            Node node = nodes[index];
            while (index < Count / 2)
            {
                int child = index * 2 + 1;
                if (child + 1 < Count && Less(nodes[child + 1], nodes[child]))
                    child++;
                if (!Less(nodes[child], node))
                    break;
                Put(index, nodes[child]);
                index = child;
            }
            Put(index, node);
        }
    }
}
