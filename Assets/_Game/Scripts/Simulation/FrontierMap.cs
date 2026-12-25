using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public enum Landmark { Vein, Forest, Mountain, Field }

    public readonly struct Site
    {
        public readonly Landmark kind;
        public readonly Vector3 pos;
        public readonly float radius;
        public Site(Landmark kind, Vector3 pos, float radius)
        {
            this.kind = kind;
            this.pos = pos;
            this.radius = radius;
        }
    }

    public sealed partial class FrontierMap
    {
        public readonly List<Site> sites = new List<Site>();
        readonly HashSet<int> cleared = new HashSet<int>();
        public readonly NavigationGrid grid = new NavigationGrid(100,100,2,new Vector3(-100,0,-100));

        public FrontierMap(int seed)
        {
            this.seed=seed;
            var random = new Random(seed);
            void Pair(Landmark kind, int x, int z, float r)
            {
                foreach (int side in new[]{-1,1})
                {
                    var p = new Vector3(x*side,0,z);
                    sites.Add(new Site(kind,p,r));
                    if (kind == Landmark.Mountain)
                        Block(p,r,true);
                    if (kind == Landmark.Forest)
                        foreach (var cell in ForestCells(sites.Count-1))
                            grid.TrySetBlocked(cell.x,cell.z);
                }
            }

            Pair(Landmark.Vein,random.Next(65,74),random.Next(5,9),3);
            Pair(Landmark.Vein,random.Next(9,24),random.Next(-10,11),3);
            Pair(Landmark.Vein,random.Next(30,60),random.Next(40,66),3);
            Pair(Landmark.Vein,random.Next(30,60),random.Next(-66,-40),3);
            // Reserve open farmland before filling the remaining gaps with blockers.
            foreach (var k in new[]{Landmark.Field,Landmark.Mountain,Landmark.Forest})
            {
                int count = k == Landmark.Forest ? 12 : k==Landmark.Field ? 8 : 4;
                for (int i=0; i<500 && count>0; i++)
                {
                    int r = k == Landmark.Mountain ? random.Next(6,10) : random.Next(5,8);
                    int x = random.Next(r+6,94-r);
                    int z = random.Next(r+14,94-r)*(random.Next(2)==0 ? -1 : 1);
                    var p = new Vector3(x,0,z);
                    if (sites.Exists(s => Vector3.Distance(s.pos,p) < s.radius+r+
                        (s.kind==Landmark.Vein ? 9 : k==Landmark.Forest && s.kind==k ? 0 : 5))) continue;
                    Pair(k,x,z,r);
                    count--;
                }
            }
        }

        // Reflect in local space as well as mirroring each stand's centre.
        public static bool Covers(Site s,float x,float z,float margin=0)
        {
            double u=(x-s.pos.X)*(s.pos.X<0 ? -1 : 1)/(s.radius+margin);
            double v=(z-s.pos.Z)/(s.radius+margin);
            if (s.kind==Landmark.Field) return Math.Abs(u)<=1.32 && Math.Abs(v)<=1;
            double bend=.31*Math.Sin(u*3+s.pos.Z);
            return u*u*.46+(v+bend)*(v+bend)<1+.2*Math.Cos(v*8+s.pos.X*Math.Sign(s.pos.X));
        }

        IEnumerable<(int x,int z)> ForestCells(int index)
        {
            var s=sites[index];
            for (int x=0;x<100;x++)
            for (int z=0;z<100;z++)
            {
                int px=x*2-99,pz=z*2-99;
                if (Math.Abs(px-s.pos.X)>13 || Math.Abs(pz-s.pos.Z)>12 || !Covers(s,px,pz)) continue;
                yield return (x,z);
            }
        }

        public void Burn(int index)
        {
            if (!cleared.Add(index)) return;
            foreach (var cell in ForestCells(index))
            {
                int x=cell.x*2-99,z=cell.z*2-99;
                bool blocked=false;
                for (int i=0;i<sites.Count && !blocked;i++)
                {
                    var s=sites[i];
                    if (s.kind==Landmark.Forest && !cleared.Contains(i)) blocked=Covers(s,x,z);
                    if (s.kind==Landmark.Mountain)
                        blocked=Math.Abs(s.pos.X-x)<=s.radius && Math.Abs(s.pos.Z-z)<=s.radius;
                }
                if (!blocked) grid.TrySetBlocked(cell.x,cell.z,false);
            }
        }

        public void Block(Vector3 p,float radius,bool value)
        {
            for (int x=0;x<100;x++)
            for (int z=0;z<100;z++)
            {
                if (Math.Abs(x*2-99-p.X) <= radius && Math.Abs(z*2-99-p.Z) <= radius)
                    grid.TrySetBlocked(x,z,value || (landscape!=null && !passable[z*100+x]));
            }
        }

        public bool Clear(Vector3 p,float radius)
        {
            for (int x=-3;x<=3;x++)
            for (int z=-3;z<=3;z++)
                if (!grid.IsWalkable(p+new Vector3(radius*x/3,0,radius*z/3))) return false;
            return true;
        }
    }
}
