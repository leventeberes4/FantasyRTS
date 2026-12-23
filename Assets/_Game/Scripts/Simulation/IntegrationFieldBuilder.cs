using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>Reusable scalar reverse-Dijkstra workspace. Results belong to the caller.</summary>
    public sealed class IntegrationFieldBuilder
    {
        private readonly SectorLayout layout;
        private readonly SectorDistanceSearch search;

        public IntegrationFieldBuilder(SectorLayout layout)
        {
            this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
            search = new SectorDistanceSearch(layout);
        }

        public void Build(NavigationProfileSnapshot snapshot, int sectorId, IReadOnlyList<IntegrationSeed> seeds,
            IntegrationField output)
        {
            foreach (var operation in BuildSlices(snapshot, sectorId, seeds, output)) { }
        }

        internal IEnumerable<NavigationWorkKind> BuildSlices(NavigationProfileSnapshot snapshot, int sectorId,
            IReadOnlyList<IntegrationSeed> seeds, IntegrationField output)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (seeds == null) throw new ArgumentNullException(nameof(seeds));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (snapshot.Width != layout.Width || snapshot.Depth != layout.Depth)
                throw new ArgumentException("Profile grid does not match the layout.", nameof(snapshot));
            if (!ReferenceEquals(output.Layout, layout))
                throw new ArgumentException("Output must use the builder's layout.", nameof(output));

            var bounds = layout.GetSector(sectorId);
            // Validate coordinates before touching output; blocked/infinite seeds represent
            // unavailable destinations and are omitted by the search.
            for (int i = 0; i < seeds.Count; i++)
                if (!bounds.Contains(seeds[i].X, seeds[i].Z))
                    throw new ArgumentException("Integration seeds must belong to the requested sector.", nameof(seeds));

            foreach (var operation in search.SearchSlices(snapshot, bounds, seeds))
                yield return operation;
            yield return NavigationWorkKind.Sector;
            output.Publish(snapshot, bounds, search, seeds);
        }
    }
}
