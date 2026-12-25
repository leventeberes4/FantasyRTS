using System;

namespace FantasyRTS.Simulation
{
    // One byte per 2 m cell. Unexplored, remembered and currently visible.
    public sealed class FrontierSight
    {
        public readonly byte[] cells=new byte[10000];

        public bool Visible(float x,float z)
        {
            int u=(int)Math.Floor((x+100)*.5f),v=(int)Math.Floor((z+100)*.5f);
            return u>=0 && v>=0 && u<100 && v<100 && cells[v*100+u]==2;
        }

        public void Update(BattleState source,int owner)
        {
            for(int i=0;i<cells.Length;i++) if(cells[i]==2) cells[i]=1;
            foreach(var a in source.pieces)
            {
                if(a.owner!=owner || a.hp<=0) continue;
                int radius=a.Air ? 32 : a.kind==Kind.Hero ? 26 : a.Building ? 16 : 22;
                int cx=(int)((a.x+100)*.5f),cz=(int)((a.z+100)*.5f);
                for(int z=Math.Max(0,cz-radius/2);z<=Math.Min(99,cz+radius/2);z++)
                for(int x=Math.Max(0,cx-radius/2);x<=Math.Min(99,cx+radius/2);x++)
                {
                    float dx=x*2-99-a.x,dz=z*2-99-a.z;
                    if(dx*dx+dz*dz<=radius*radius) cells[z*100+x]=2;
                }
            }
        }

        public BattleState Frame(BattleState source,FrontierMap map,int owner)
        {
            Update(source,owner);
            var frame=new BattleState{seed=source.seed,tick=source.tick,winner=source.winner};
            frame.gold[owner]=source.gold[owner];
            frame.essence[owner]=source.essence[owner];
            frame.gold[3-owner]=frame.essence[3-owner]=0;
            foreach(var a in source.pieces)
            {
                if(a.owner==owner) frame.pieces.Add(a);
                else if(Visible(a.x,a.z))
                    frame.pieces.Add(new ArmyPiece{id=a.id,owner=a.owner,kind=a.kind,x=a.x,z=a.z,
                        hp=a.hp,work=a.work,shot=a.shot,victim=a.victim});
            }
            foreach(var fire in source.fires)
            {
                var p=fire.Area(map).pos;
                if(Visible(p.X,p.Z)) frame.fires.Add(fire);
            }
            if(map.fire!=null && (map.fire.Burned!=0 || map.fire.Active.Count!=0))
                for(int i=0;i<map.fire.age.Length;i++)
                    if(map.fire.age[i]!=0 && cells[(99-i%100)*100+i/100]==2)
                        frame.burnCells.Add((i<<8)|map.fire.age[i]);
            return frame;
        }
    }
}
