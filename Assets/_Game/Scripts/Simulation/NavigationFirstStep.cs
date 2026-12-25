using System;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed partial class NavigationPlanner
    {
        private FirstStepSearch firstStep;

        // Small battlefields can afford a bounded first waypoint while the
        // hierarchical planner publishes shared fields. All agents share the
        // same expansion allowance, including when a group is re-ordered.
        public void EnableFirstStep(int expansionsPerTick)
        {
            if(expansionsPerTick<=0) throw new ArgumentOutOfRangeException(nameof(expansionsPerTick));
            firstStep=new FirstStepSearch(world.CellCount,expansionsPerTick);
        }

        internal bool SameGoalCell(Vector3 a,Vector3 b) =>
            world.TryWorldToCell(a,out int x,out int z) && world.TryWorldToCell(b,out int u,out int v) &&
            x==u && z==v;

        internal bool Retarget(UnitState unit,Vector3 destination)
        {
            if(!agents.TryGetValue(unit.UnitId,out var agent) || agent.Partition==null ||
                agent.Trapped || unit.Destination!=agent.Destination) return false;
            var snapshot=agent.Partition.Topology.Snapshot;
            if(snapshot.Revision!=world.Revision || !snapshot.TryWorldToCell(destination,out int x,out int z) ||
                z*snapshot.Width+x!=agent.GoalCell ||
                !world.IsSegmentTraversable(snapshot.Profile.Id,destination,destination)) return false;
            if(agent.Destination!=destination)
            {
                agent.Destination=destination;
                agent.Direct=agent.DirectChecked=agent.TerminalChecked=false;
                CancelFallback(agent);
            }
            return true;
        }

        private NavigationStep PendingStep(Agent agent,Vector3 position,int x,int z)
        {
            if(firstStep==null) return default;
            var snapshot=agent.Partition.Topology.Snapshot;
            int cell=z*snapshot.Width+x;
            int next=firstStep.Next(snapshot,cell,agent.GoalCell,lastTick);
            if(next<0 || next==cell) return default;
            world.TryGetCellCenter(next%snapshot.Width,next/snapshot.Width,out var target);
            if(!world.IsSegmentTraversable(snapshot.Profile.Id,position,target))
            {
                world.TryGetCellCenter(x,z,out target);
                if(At(position,target) || !world.IsSegmentTraversable(snapshot.Profile.Id,position,target))
                    return default;
            }
            return new NavigationStep(NavigationStepState.Move,target);
        }

        private sealed class FirstStepSearch
        {
            readonly int limit;
            readonly PathfindingHeap open;
            readonly int[] cost,parent,next,visited,path;
            int visitedCount,pathCount;
            NavigationProfileSnapshot cached;
            int goal=-1,remaining;
            long tick=-1;

            public FirstStepSearch(int cells,int limit)
            {
                this.limit=limit;
                open=new PathfindingHeap(cells);
                cost=new int[cells];
                parent=new int[cells];
                next=new int[cells];
                visited=new int[cells];
                path=new int[cells];
                Array.Fill(cost,int.MaxValue);
                Array.Fill(next,-1);
            }

            public int Next(NavigationProfileSnapshot snapshot,int start,int end,long now)
            {
                if(tick!=now) { remaining=limit; tick=now; }
                if(cached==snapshot && goal==end && next[start]!=-1) return next[start];
                if(remaining==0 || start==end) return -1;
                if(cached!=snapshot || goal!=end)
                {
                    cached=snapshot;
                    goal=end;
                    while(pathCount>0) next[path[--pathCount]]=-1;
                }
                int w=snapshot.Width,gx=end%w,gz=end/w;
                while(visitedCount>0) cost[visited[--visitedCount]]=int.MaxValue;
                open.Clear();
                cost[start]=0;
                visited[visitedCount++]=start;
                open.InsertOrUpdate(start,0,0);
                while(remaining>0 && open.TryExtractMin(out var node))
                {
                    remaining--;
                    int cell=node.Cell;
                    if(cell==end)
                    {
                        // Cache the suffix as well, so moving into a new cell
                        // or following another unit doesn't restart the search.
                        while(cell!=start)
                        {
                            if(next[parent[cell]]==-1) path[pathCount++]=parent[cell];
                            next[parent[cell]]=cell;
                            cell=parent[cell];
                        }
                        return next[start];
                    }
                    int x=cell%w,z=cell/w;
                    for(int d=0;d<8;d++)
                    {
                        var direction=(NavigationDirection)d;
                        if(!snapshot.TryGetTransitionCost(x,z,direction,out uint edge)) continue;
                        NavigationDirections.TryOffset(direction,out int dx,out int dz);
                        int neighbor=cell+dz*w+dx;
                        long g=node.Cost+(long)edge;
                        if(g>=cost[neighbor]) continue;
                        int ax=Math.Abs(gx-x-dx),az=Math.Abs(gz-z-dz);
                        long f=g+10*Math.Max(ax,az)+4*Math.Min(ax,az);
                        if(f>=int.MaxValue) continue;
                        if(cost[neighbor]==int.MaxValue) visited[visitedCount++]=neighbor;
                        cost[neighbor]=(int)g;
                        parent[neighbor]=cell;
                        open.InsertOrUpdate(neighbor,(int)f,(int)g);
                    }
                }
                return -1;
            }
        }
    }
}
