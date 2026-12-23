using System;
using System.Collections.Generic;
using System.Numerics;
#if OPT_001
using System.Diagnostics;
#endif

namespace FantasyRTS.Simulation
{
    public sealed class GridPathfinder
    {
        private readonly NavigationGrid grid;
        private readonly int[] costs;
        private readonly int[] parents;
        // A cell's entries are valid only when its stamp matches the current search.
        // Expanded entries use the negative stamp. A better cost can reopen a cell.
        private readonly int[] stamps;
        private readonly PathfindingHeap open;
        private int generation;

        public GridPathfinder(NavigationGrid grid)
        {
            this.grid = grid;
            int count = checked(grid.Width * grid.Depth);
            costs = new int[count];
            parents = new int[count];
            stamps = new int[count];
            open = new PathfindingHeap(count);
        }

        // Excludes the start and preserves the exact requested endpoint.
        public bool TryFindPath(Vector3 start, Vector3 goal, out List<Vector3> waypoints)
        {
            waypoints = new List<Vector3>();
            if (!grid.TryWorldToCell(start, out int sx, out int sz) || !grid.IsWalkable(sx, sz)
                || !grid.TryWorldToCell(goal, out int gx, out int gz) || !grid.IsWalkable(gx, gz))
                return false;

#if OPT_001
            var trace = PathTrace.Replay;
            long stamp = trace == null ? 0 : Stopwatch.GetTimestamp();
#endif
            bool direct = CanTraverse(start, goal);
#if OPT_001
            if (trace != null) trace.Los = Stopwatch.GetTimestamp() - stamp;
#endif
            if (direct)
            {
                waypoints.Add(goal);
                return true;
            }

            int width = grid.Width;
            int first = sz * width + sx;
            int last = gz * width + gx;
            open.Clear();
            if (generation == int.MaxValue)
            {
                Array.Clear(stamps, 0, stamps.Length);
                generation = 0;
            }
            int search = ++generation;
            costs[first] = 0;
            parents[first] = first;
            stamps[first] = search;
#if OPT_001
            int discovered = 1;
#endif
            open.InsertOrUpdate(first, Estimate(sx, sz), 0);
#if OPT_001
            if (trace != null) trace.Adds++;
#endif

            while (open.Count > 0)
            {
#if OPT_001
                if (trace != null)
                {
                    trace.PeakOpen = Math.Max(trace.PeakOpen, open.Count);
                    stamp = Stopwatch.GetTimestamp();
                }
#endif
                open.TryExtractMin(out var current);
#if OPT_001
                if (trace != null)
                {
                    trace.Pop += Stopwatch.GetTimestamp() - stamp;
                    trace.Pops++;
                    PathTrace.Visits[current.Cell]++;
                }
#endif
                stamps[current.Cell] = -search;

                if (current.Cell == last)
                {
#if OPT_001
                    if (trace != null)
                    {
                        trace.Cells = discovered;
                        stamp = Stopwatch.GetTimestamp();
                    }
#endif
                    waypoints.Add(goal);
                    for (int id = parents[last]; id != first; id = parents[id])
                    {
                        grid.TryGetCellCenter(id % width, id / width, out var center);
                        waypoints.Add(center);
                    }
                    waypoints.Reverse();
#if OPT_001
                    if (trace != null) trace.Reconstruct = Stopwatch.GetTimestamp() - stamp;
#endif
                    return true;
                }

                int x = current.Cell % width;
                int z = current.Cell / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if ((dx == 0 && dz == 0) || !grid.IsWalkable(nx, nz))
                        continue;
                    bool diagonal = dx != 0 && dz != 0;
                    if (diagonal && (!grid.IsWalkable(nx, z) || !grid.IsWalkable(x, nz)))
                        continue;

                    int next = nz * width + nx;
                    int cost = current.Cost + (diagonal ? 14 : 10);
                    bool seen = stamps[next] == search || stamps[next] == -search;
                    if (seen && cost >= costs[next])
                        continue;

#if OPT_001
                    if (!seen) discovered++;
#endif
                    stamps[next] = search;
                    costs[next] = cost;
                    parents[next] = current.Cell;
#if OPT_001
                    if (trace != null) stamp = Stopwatch.GetTimestamp();
#endif
                    open.InsertOrUpdate(next, cost + Estimate(nx, nz), cost);
#if OPT_001
                    if (trace != null)
                    {
                        trace.Push += Stopwatch.GetTimestamp() - stamp;
                        trace.Adds++;
                    }
#endif
                }
            }
            return false;

            int Estimate(int x, int z)
            {
                int dx = Math.Abs(gx - x);
                int dz = Math.Abs(gz - z);
                return 10 * Math.Max(dx, dz) + 4 * Math.Min(dx, dz);
            }
        }

        // Walk crossed grid boundaries in order. At a corner both side cells must be clear.
        public bool CanTraverse(Vector3 from, Vector3 to)
        {
            if (!grid.TryWorldToCell(from, out int x, out int z) || !grid.IsWalkable(x, z)
                || !grid.TryWorldToCell(to, out int endX, out int endZ))
                return false;

            int dx = Math.Sign(endX - x);
            int dz = Math.Sign(endZ - z);
            double spanX = (double)to.X - from.X;
            double spanZ = (double)to.Z - from.Z;
            while (x != endX || z != endZ)
            {
#if OPT_001
                if (PathTrace.Replay != null) PathTrace.Replay.Crossings++;
#endif
                double tx = x == endX ? double.PositiveInfinity :
                    (grid.Origin.X + (x + (dx > 0 ? 1 : 0)) * (double)grid.CellSize - from.X) / spanX;
                double tz = z == endZ ? double.PositiveInfinity :
                    (grid.Origin.Z + (z + (dz > 0 ? 1 : 0)) * (double)grid.CellSize - from.Z) / spanZ;
                if (Math.Abs(tx - tz) < 1e-9)
                {
                    if (!grid.IsWalkable(x + dx, z) || !grid.IsWalkable(x, z + dz))
                        return false;
                    x += dx;
                    z += dz;
                }
                else if (tx < tz)
                    x += dx;
                else
                    z += dz;

                if (!grid.IsWalkable(x, z))
                    return false;
            }
            return true;
        }
    }
}
