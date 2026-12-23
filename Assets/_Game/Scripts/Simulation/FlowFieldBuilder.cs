using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>Derives a deterministic descending policy from a completed integration field.</summary>
    public sealed class FlowFieldBuilder
    {
        private readonly SectorLayout layout;
        private readonly byte[] directions;
        private readonly byte[] gatewayDirections;
        private readonly int[] gatewayTargets;

        public FlowFieldBuilder(SectorLayout layout)
        {
            this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
            directions = new byte[layout.LocalCapacity];
            gatewayDirections = new byte[layout.LocalCapacity];
            gatewayTargets = new int[layout.LocalCapacity];
        }

        public void Build(IntegrationField integration, IReadOnlyList<GatewayExit> exits, FlowField output)
        {
            foreach (var operation in BuildSlices(integration, exits, output)) { }
        }

        internal IEnumerable<NavigationWorkKind> BuildSlices(IntegrationField integration,
            IReadOnlyList<GatewayExit> exits, FlowField output)
        {
            if (integration == null) throw new ArgumentNullException(nameof(integration));
            if (exits == null) throw new ArgumentNullException(nameof(exits));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (!integration.IsBuilt || !ReferenceEquals(layout, integration.Layout) ||
                !ReferenceEquals(layout, output.Layout))
                throw new ArgumentException("Built integration and output must use the builder's layout.");

            var snapshot = integration.Snapshot;
            var bounds = integration.Bounds;
            for (int i = 0; i < directions.Length; i++)
            {
                yield return NavigationWorkKind.Sector;
                directions[i] = (byte)FlowDirection.Unreachable;
                gatewayDirections[i] = (byte)FlowDirection.Unreachable;
                gatewayTargets[i] = int.MaxValue;
            }

            for (int i = 0; i < exits.Count; i++)
            {
                yield return NavigationWorkKind.Sector;
                var exit = exits[i];
                if (!exit.TryGetSeed(snapshot, bounds, out var seed))
                    throw new ArgumentException("Invalid gateway crossing or downstream cost.", nameof(exits));
                uint initial = integration.GetSeedCost(exit.X, exit.Z);
                if (initial == IntegrationField.Unreachable || seed.Cost < initial)
                    throw new ArgumentException("Gateway exit does not match the integration seeds.", nameof(exits));
                // A higher-cost duplicate is irrelevant. The cheapest seed governs the field.
                if (seed.Cost != initial) continue;

                NavigationDirections.TryOffset(exit.Direction, out int dx, out int dz);
                int local = LocalIndex(bounds, exit.X, exit.Z);
                int target = (exit.Z + dz) * layout.Width + exit.X + dx;
                if (target < gatewayTargets[local])
                {
                    gatewayTargets[local] = target;
                    gatewayDirections[local] = (byte)exit.Direction;
                }
            }

            for (int z = bounds.MinZ; z < bounds.MaxZExclusive; z++)
            for (int x = bounds.MinX; x < bounds.MaxXExclusive; x++)
            {
                yield return NavigationWorkKind.Sector;
                uint current = integration.GetCost(x, z);
                if (current == IntegrationField.Unreachable) continue;
                int local = LocalIndex(bounds, x, z);
                uint initial = integration.GetSeedCost(x, z);
                if (current == 0 && initial == 0)
                {
                    directions[local] = (byte)FlowDirection.Terminal;
                    continue;
                }

                int bestTarget = int.MaxValue;
                byte bestDirection = (byte)FlowDirection.Unreachable;
                if (current == initial && gatewayDirections[local] != (byte)FlowDirection.Unreachable)
                {
                    bestTarget = gatewayTargets[local];
                    bestDirection = gatewayDirections[local];
                }

                for (int d = 0; d < 8; d++)
                {
                    yield return NavigationWorkKind.Sector;
                    var direction = (NavigationDirection)d;
                    NavigationDirections.TryOffset(direction, out int dx, out int dz);
                    int nx = x + dx, nz = z + dz;
                    if (!bounds.Contains(nx, nz) || !snapshot.TryGetTransitionCost(x, z, direction, out uint edge))
                        continue;
                    uint downstream = integration.GetCost(nx, nz);
                    if (downstream >= current || (ulong)edge + downstream != current)
                        continue;
                    int target = nz * layout.Width + nx;
                    if (target < bestTarget)
                    {
                        bestTarget = target;
                        bestDirection = (byte)d;
                    }
                }

                if (bestDirection == (byte)FlowDirection.Unreachable)
                    throw new ArgumentException("Finite integration cell lacks a valid terminal, gateway or descending successor.",
                        nameof(exits));
                directions[local] = bestDirection;
            }

            output.Publish(integration, directions);
        }

        private int LocalIndex(SectorBounds bounds, int x, int z) =>
            (z - bounds.MinZ) * layout.SectorWidth + x - bounds.MinX;
    }
}
