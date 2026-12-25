using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed partial class FrontierMap
    {
        public readonly BattlefieldLandscape landscape;
        public readonly BattlefieldFire fire;
        public readonly int seed;
        readonly bool[] passable;
        readonly byte[] weights;

        // Bump when generation or the fingerprint format changes incompatibly.
        public const int GeneratorVersion=1;
        public BattleOrder LoadReport()
        {
            uint hash=2166136261u;
            void Mix(uint value)=>hash=unchecked((hash^value)*16777619u);
            void Number(float value)=>Mix(unchecked((uint)BitConverter.SingleToInt32Bits(value)));
            if(landscape!=null)
            {
                Mix(landscape.map.Fingerprint);
                for(int i=0;i<landscape.height.Length;i++)
                {
                    Mix(unchecked((ushort)landscape.height[i]));
                    Mix(landscape.water[i] ? 1u : 0u);
                    Mix(landscape.woodland[i]);
                }
            }
            for(int z=0;z<grid.Depth;z++)
            for(int x=0;x<grid.Width;x++)
            {
                Mix(grid.IsWalkable(x,z) ? 1u : 0u);
                if(weights!=null) Mix(weights[TerrainCell(x,z)]);
            }
            foreach(var site in sites)
            {
                Mix((uint)site.kind);
                Number(site.pos.X);
                Number(site.pos.Z);
                Number(site.radius);
            }
            return new BattleOrder{verb=Verb.Loaded,mapVersion=GeneratorVersion,mapSeed=seed,mapFingerprint=hash};
        }

        // A quarter turn aligns the generated west/east approaches with the
        // north/south lobby defaults. Both grids have 100 cells on each axis.
        public static int TerrainCell(int x,int z)=>x*100+99-z;
        public static Vector3 FromTerrain(float u,float v)=>new Vector3(v-100,0,100-u);
        public static FrontierMap Generate(int seed)
        {
            // The unsigned seed residue selects the layout. Preserve it across
            // retries and signed overflow so peers only need the accepted seed.
            long original=unchecked((uint)seed);
            long family=original%3;
            long variants=(uint.MaxValue-family)/3+1;
            for(int attempt=0;attempt<32;attempt++)
            {
                // Disperse retries so adjacent lobby seeds rarely converge on
                // the same map. Last resort is a verified seed per family.
                long offset=attempt*(1+(original/3*7919)%104729);
                int candidate=attempt==31 ? (family==1 ? 16 : (int)family)
                    : unchecked((int)(family+3*((original/3+offset)%variants)));
                var settings=new BattlefieldSettings{seed=candidate,widthMetres=200,depthMetres=200,
                    chunkMetres=20,regionMetres=48,edgeWarpMetres=10};
                var land=new BattlefieldLandscape(BattlefieldGenerator.Generate(settings),
                    new LandscapeSettings{reliefMetres=14,plotMetres=19});
                var routes=new BattlefieldNavigation(land);
                if(!routes.Balanced) continue;
                routes.ConnectMines();
                return new FrontierMap(land,routes);
            }
            throw new InvalidOperationException("No connected battlefield with four vein pairs.");
        }

        FrontierMap(BattlefieldLandscape terrain,BattlefieldNavigation routes)
        {
            seed=terrain.map.settings.seed;
            landscape=terrain;
            fire=new BattlefieldFire(terrain);
            weights=routes.costs;
            passable=new bool[10000];
            // Exclude isolated pockets from deployment and movement.
            var pending=new Queue<int>();
            var snapshot=routes.land;
            snapshot.TryWorldToCell(routes.starts[0],out int sx,out int sz);
            pending.Enqueue(sz*100+sx);
            while(pending.Count>0)
            {
                int cell=pending.Dequeue(),u=cell%100,v=cell/100;
                int index=(99-u)*100+v;
                if(passable[index]) continue;
                passable[index]=true;
                for(int d=0;d<8;d++)
                {
                    var dir=(NavigationDirection)d;
                    if(!snapshot.TryGetTransitionCost(u,v,dir,out _)) continue;
                    NavigationDirections.TryOffset(dir,out int du,out int dv);
                    if(!passable[index-du*100+dv]) pending.Enqueue(cell+dv*100+du);
                }
            }
            for(int i=0;i<passable.Length;i++)
                if(!passable[i]) grid.TrySetBlocked(i%100,i/100);
            foreach(var vein in routes.veins)
                sites.Add(new Site(Landmark.Vein,FromTerrain(vein.pos.X,vein.pos.Z),vein.radius));
        }

        public void ApplyCosts(NavigationWorld world)
        {
            if(landscape==null) return;
            for(int z=0;z<100;z++)
            for(int x=0;x<100;x++)
            {
                int i=TerrainCell(x,z);
                if(weights[i]==0) continue;
                byte age=fire.age[i];
                world.TrySetTraversalCost(x,z,age==0 ? weights[i] : age==BattlefieldFire.Ash ? (ushort)2 : (ushort)9);
            }
        }

        public float Elevation(float x,float z)
        {
            if(landscape==null) return 0;
            float u=Math.Clamp(100-z,0,199),v=Math.Clamp(100+x,0,199);
            int a=(int)u,b=(int)v;
            float H(int i,int j)=>landscape.height[Math.Min(199,j)*200+Math.Min(199,i)]*.01f;
            float fx=u-a,fz=v-b;
            float y=fx+fz<=1 ? H(a,b)*(1-fx-fz)+H(a+1,b)*fx+H(a,b+1)*fz :
                H(a+1,b+1)*(fx+fz-1)+H(a+1,b)*(1-fz)+H(a,b+1)*(1-fx);
            if(landscape.bank[b*200+a]<16)
            foreach(var span in landscape.crossings)
            {
                if(span.ford) continue;
                var delta=span.end-span.start;
                float t=Math.Clamp(Vector2.Dot(new Vector2(u,v)-span.start,delta)/delta.LengthSquared(),0,1);
                if(Vector2.DistanceSquared(new Vector2(u,v),span.start+delta*t)<=9)
                    return .275f+.01f*(landscape.height[landscape.Sample(span.start)]*(1-t)+landscape.height[landscape.Sample(span.end)]*t);
            }
            return Math.Max(0,y);
        }
    }
}
