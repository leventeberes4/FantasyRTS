using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    // One fire cell per navigation cell. Age zero is untouched and 255 is ash.
    // Time advances in half-second steps, independently of render frame rate.
    public sealed class BattlefieldFire
    {
        public const int StepTicks=10, BurnSteps=Wildfire.Duration/StepTicks;
        public const byte Ash=255;
        public readonly int width,depth,metres;
        public readonly byte[] age;
        readonly byte[] fuel,reach;
        readonly int[] origin;
        readonly List<int> active=new List<int>();
        readonly List<int> changes=new List<int>();
        readonly int stride;
        readonly BattlefieldLandscape terrain;
        public IReadOnlyList<int> Active=>active;
        public IReadOnlyList<int> Changes=>changes;
        public int Burned { get; private set; }
        internal bool Matches(BattlefieldLandscape other)=>ReferenceEquals(terrain,other);

        public BattlefieldFire(BattlefieldLandscape terrain)
        {
            this.terrain=terrain;
            var settings=terrain.map.settings;
            metres=settings.navigationMetres;
            width=settings.widthMetres/metres;
            depth=settings.depthMetres/metres;
            stride=metres/settings.sampleMetres;
            age=new byte[width*depth];
            fuel=new byte[age.Length];
            reach=new byte[age.Length];
            origin=new int[age.Length];
            for(int i=0;i<age.Length;i++) fuel[i]=Fuel(i%width,i/width);
        }

        byte Fuel(int x,int z)
        {
            int moisture=0;
            for(int v=0;v<stride;v++)
            for(int u=0;u<stride;u++)
            {
                int i=(z*stride+v)*terrain.map.width+x*stride+u;
                var b=terrain.map.biomes[i];
                if(terrain.water[i] || terrain.road[i]>0 ||
                    (b!=Biome.Forest && b!=Biome.Enchanted && b!=Biome.Farmland)) return 0;
                moisture+=terrain.map.moisture[i];
            }
            return (byte)(1+moisture/(stride*stride*96));
        }

        public bool Ignite(float x,float z,int spreadMetres=36)
        {
            if(!(x>=0 && z>=0 && x<width*metres && z<depth*metres)) return false;
            if(spreadMetres<0 || spreadMetres>255) throw new ArgumentOutOfRangeException(nameof(spreadMetres));
            int i=(int)(z/metres)*width+(int)(x/metres);
            if(fuel[i]==0 || age[i]!=0) return false;
            changes.Clear();
            Light(i,spreadMetres,i);
            return true;
        }

        void Light(int i,int range,int source)
        {
            origin[i]=source;
            reach[i]=(byte)range;
            age[i]=1;
            changes.Add(i);
            active.Add(i);
        }

        public void Step()
        {
            changes.Clear();
            // New cells don't propagate until the next step. Stable iteration
            // also fixes the order of competing fronts for a given input.
            int count=active.Count;
            for(int n=0;n<count;n++)
            {
                int i=active[n];
                if(age[i]==fuel[i] && reach[i]>=metres)
                {
                    void Spread(int j)
                    {
                        if(fuel[j]==0 || age[j]!=0) return;
                        int source=origin[i],x=j%width,z=j/width;
                        int dx=(x-source%width)*metres,dz=(z-source/width)*metres;
                        int noise=BattlefieldGenerator.Noise(terrain.map.settings.seed,x*metres,z*metres,14,81);
                        int radius=reach[i]*(620+noise*4/10)/1024;
                        if(dx*dx+dz*dz<=radius*radius) Light(j,reach[i],source);
                    }
                    if(i%width>0) Spread(i-1);
                    if(i%width<width-1) Spread(i+1);
                    if(i>=width) Spread(i-width);
                    if(i<age.Length-width) Spread(i+width);
                }
                if(++age[i]>BurnSteps) { age[i]=Ash; Burned++; }
                changes.Add(i);
            }
            int keep=0;
            for(int n=0;n<active.Count;n++)
                if(age[active[n]]!=Ash) active[keep++]=active[n];
            active.RemoveRange(keep,active.Count-keep);
        }

        public void Reset()
        {
            Array.Clear(age,0,age.Length);
            active.Clear();
            changes.Clear();
            Burned=0;
        }
    }
}
