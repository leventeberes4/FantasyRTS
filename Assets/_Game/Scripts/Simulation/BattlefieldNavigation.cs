using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    // One static terrain bake. Visual instances never register occupancy.
    public sealed class BattlefieldNavigation
    {
        public readonly NavigationGrid grid;
        public readonly NavigationWorld world;
        NavigationProfileSnapshot snapshot;
        public NavigationProfileSnapshot land
        {
            get
            {
                if(snapshot==null || snapshot.Revision!=world.Revision) snapshot=world.BuildProfileSnapshot(0);
                return snapshot;
            }
        }
        readonly BattlefieldLandscape source;
        public readonly Vector3[] starts=new Vector3[2];
        public readonly List<Site> veins=new List<Site>();
        public readonly byte[] costs;
        public readonly bool connected;
        public readonly int unreachableCells;
        public readonly int worstPairPercent;
        public bool Balanced=>connected && veins.Count==8 && worstPairPercent<=10;
        readonly int w,h,unit;

        public BattlefieldNavigation(BattlefieldLandscape terrain)
        {
            source=terrain;
            var settings=terrain.map.settings;
            unit=settings.navigationMetres;
            w=settings.widthMetres/unit;
            h=settings.depthMetres/unit;
            grid=new NavigationGrid(w,h,unit,Vector3.Zero);
            costs=new byte[w*h];
            int stride=unit/settings.sampleMetres;
            var spans=new bool[w*h];
            foreach(var crossing in terrain.crossings)
            {
                var start=crossing.start*settings.sampleMetres;
                var delta=(crossing.end-crossing.start)*settings.sampleMetres;
                int steps=(int)Math.Ceiling(delta.Length());
                int radius=(int)Math.Ceiling(terrain.settings.roadWidthMetres*.5f/unit);
                for(int step=0;step<=steps;step++)
                {
                    var point=(start+delta*(step/(float)steps))/unit;
                    for(int z=(int)point.Y-radius;z<=(int)point.Y+radius;z++)
                    for(int x=(int)point.X-radius;x<=(int)point.X+radius;x++)
                        if(grid.Contains(x,z)) spans[z*w+x]=true;
                }
            }
            for(int z=0;z<h;z++)
            for(int x=0;x<w;x++)
            {
                bool water=false,road=false,steep=false;
                int low=int.MaxValue,high=int.MinValue;
                byte cost=2;
                for(int dz=0;dz<stride;dz++)
                for(int dx=0;dx<stride;dx++)
                {
                    int u=x*stride+dx,v=z*stride+dz;
                    int i=v*terrain.map.width+u;
                    water|=terrain.water[i];
                    road|=terrain.road[i]>=48;
                    low=Math.Min(low,(int)terrain.height[i]);
                    high=Math.Max(high,(int)terrain.height[i]);
                    var biome=terrain.map.biomes[i];
                    if(biome==Biome.Ridge)
                    {
                        int eastOffset=Math.Min(u+1,terrain.map.width-1)-u;
                        int up=(Math.Min(v+1,terrain.map.depth-1)-v)*terrain.map.width;
                        steep|=Math.Max(Math.Abs(terrain.height[i]-terrain.height[i+eastOffset]),
                            Math.Abs(terrain.height[i]-terrain.height[i+up]))>75*settings.sampleMetres;
                    }
                    if(biome==Biome.Marsh) cost=4;
                    else if(biome==Biome.Forest || biome==Biome.Enchanted || biome==Biome.Ridge)
                        cost=Math.Max(cost,(byte)3);
                }
                if(road && (!water || spans[z*w+x])) cost=1;
                else if(water || steep || high-low>unit*85) cost=0;
                costs[z*w+x]=cost;
                if(cost==0) grid.TrySetBlocked(x,z);
            }
            world=new NavigationWorld(grid);
            for(int i=0;i<costs.Length;i++)
                if(costs[i]>1 && !world.TrySetTraversalCost(i%w,i/w,costs[i]))
                    throw new InvalidOperationException("Unsupported terrain cost");
            int west=h/2*w+w/8,east=h/2*w+w-1-w/8;
            starts[0]=Center(west);
            starts[1]=Center(east);
            var heap=new PathfindingHeap(w*h);
            var left=Distances(west,heap);
            for(int i=0;i<left.Length;i++)
                if(left[i]==int.MaxValue && land.IsWalkable(i%w,i/w)) unreachableCells++;
            connected=left[east]!=int.MaxValue;
            if(!connected) return;
            var right=Distances(east,heap);
            // Home, contested centre and two flank pairs. Compare travel costs
            // from the respective starts instead of reflecting physical sites.
            foreach(var target in new[]{(.18f,.59f),(.43f,.50f),(.28f,.83f),(.28f,.17f)})
            {
                for(int attempt=0;attempt<6;attempt++)
                {
                    float tx=target.Item1+(attempt/2)*(target.Item1>.4f ? -.035f : .045f);
                    int a=Candidate(tx,target.Item2,left,right,-1);
                    if(a<0) continue;
                    int b=Candidate(1-tx,target.Item2,right,left,attempt%2==0 ? left[a] : -1);
                    if(b<0) continue;
                    if(attempt%2!=0) a=Candidate(tx,target.Item2,left,right,right[b]);
                    if(a<0) continue;
                    int min=Math.Min(left[a],right[b]);
                    int diff=(100*Math.Abs(left[a]-right[b])+min-1)/min;
                    if(diff>10) continue;
                    worstPairPercent=Math.Max(worstPairPercent,diff);
                    veins.Add(new Site(Landmark.Vein,Center(a),3));
                    veins.Add(new Site(Landmark.Vein,Center(b),3));
                    break;
                }
            }
        }

        // Keep the original site selection and fairness report. Fire changes
        // route costs only. Rebuild the immutable snapshot on demand.
        public void ApplyFire(BattlefieldFire fire,bool full=false)
        {
            if(!fire.Matches(source)) throw new ArgumentException("Fire belongs to a different battlefield");
            void Update(int i)
            {
                if(costs[i]==0) return;
                byte age=fire.age[i];
                ushort cost=age==0 ? costs[i] : age==BattlefieldFire.Ash ? (ushort)2 : (ushort)9;
                if(!world.TrySetTraversalCost(i%w,i/w,cost)) throw new InvalidOperationException("Unsupported fire cost");
            }
            if(full) for(int i=0;i<costs.Length;i++) Update(i);
            else foreach(int i in fire.Changes) Update(i);
        }

        Vector3 Center(int i)=>new Vector3((i%w+.5f)*unit,0,(i/w+.5f)*unit);

        // A multi-source search from the main roads gives every vein a
        // walkable track without changing the costs used to balance it.
        public void ConnectMines()
        {
            if(veins.Count==0) return;
            var parent=new int[w*h];
            Array.Fill(parent,-1);
            Distances(-1,new PathfindingHeap(w*h),parent);
            int sample=source.map.settings.sampleMetres;
            Array.Clear(source.trail,0,source.trail.Length);
            foreach(var vein in veins)
            {
                if(!grid.TryWorldToCell(vein.pos,out int x,out int z)) continue;
                for(int i=z*w+x;parent[i]>=0;i=parent[i])
                {
                    var a=Center(i);
                    var b=Center(parent[i]);
                    for(int step=0;step<=unit;step++)
                    {
                        var p=Vector3.Lerp(a,b,step/(float)unit)/sample;
                        for(int v=(int)p.Z-2;v<=(int)p.Z+2;v++)
                        for(int u=(int)p.X-2;u<=(int)p.X+2;u++)
                        {
                            if(u<0 || v<0 || u>=source.map.width || v>=source.map.depth) continue;
                            int j=v*source.map.width+u;
                            if(source.water[j]) continue;
                            float dx=u-p.X,dz=v-p.Z;
                            int value=132-(int)((dx*dx+dz*dz)*48);
                            if(value>source.trail[j]) source.trail[j]=(byte)value;
                        }
                    }
                }
            }
        }

        int[] Distances(int start,PathfindingHeap heap,int[] parent=null)
        {
            var dist=new int[w*h];
            Array.Fill(dist,int.MaxValue);
            if(parent==null)
            {
                if(!land.IsWalkable(start%w,start/w)) return dist;
                dist[start]=0;
                heap.InsertOrUpdate(start,0,0);
            }
            else for(int i=0;i<costs.Length;i++)
                if(costs[i]==1 && land.IsWalkable(i%w,i/w))
                {
                    dist[i]=0;
                    heap.InsertOrUpdate(i,0,0);
                }
            while(heap.TryExtractMin(out var node))
            {
                int x=node.Cell%w,z=node.Cell/w;
                for(int d=0;d<8;d++)
                {
                    var direction=(NavigationDirection)d;
                    if(!land.TryGetTransitionCost(x,z,direction,out uint edge)) continue;
                    NavigationDirections.TryOffset(direction,out int dx,out int dz);
                    int next=node.Cell+dz*w+dx;
                    int cost=node.Cost+(int)edge;
                    if(cost>=dist[next]) continue;
                    dist[next]=cost;
                    if(parent!=null) parent[next]=node.Cell;
                    heap.InsertOrUpdate(next,cost,cost);
                }
            }
            return dist;
        }

        int Candidate(float tx,float tz,int[] own,int[] enemy,int match)
        {
            int best=-1;
            double score=double.MaxValue;
            int margin=(int)Math.Ceiling(4f/unit);
            for(int z=Math.Max(margin,(int)((tz-.19f)*h));z<Math.Min(h-margin,(tz+.19f)*h);z++)
            for(int x=Math.Max(margin,(int)((tx-.16f)*w));x<Math.Min(w-margin,(tx+.16f)*w);x++)
            {
                int i=z*w+x;
                if(costs[i]!=2 || own[i]>=enemy[i] || (tx<.5f ? x>=w/2 : x<w/2)) continue;
                var pos=Center(i);
                if(Vector3.Distance(pos,starts[tx<.5f ? 0 : 1])<12 || Math.Abs(pos.X-w*unit*.5f)<8) continue;
                double dx=x+.5-tx*w,dz=z+.5-tz*h;
                double value=dx*dx+dz*dz;
                if(match>0)
                {
                    double delta=(own[i]-match)/4.0;
                    value+=delta*delta;
                }
                if(value>=score) continue;
                bool clear=true;
                foreach(var site in veins) if(Vector3.Distance(site.pos,pos)<15) clear=false;
                for(int v=z-margin;v<=z+margin && clear;v++)
                for(int u=x-margin;u<=x+margin;u++)
                    if(costs[v*w+u]!=2) { clear=false; break; }
                if(!clear) continue;
                score=value;
                best=i;
            }
            return best;
        }
    }
}
