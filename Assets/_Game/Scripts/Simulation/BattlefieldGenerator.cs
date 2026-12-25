using System;

namespace FantasyRTS.Simulation
{
    public enum Biome : byte { Meadow, Forest, Farmland, Ridge, Enchanted, Marsh, Water }
    public enum BattlefieldLayout { Automatic, Plains, Woodland, BrokenRidges }
    public enum WaterMode { Automatic, River, Ponds, Dry }

    [Serializable]
    public sealed class BattlefieldSettings
    {
        public int seed = 1739;
        public BattlefieldLayout layout;
        public WaterMode waterMode;
        public int widthMetres = 512, depthMetres = 512;
        public int sampleMetres = 1, navigationMetres = 2, chunkMetres = 32;
        public int regionMetres = 96, edgeWarpMetres = 21;
        public int forestPercent = 25, farmlandPercent = 13, ridgePercent = 12;
        public int enchantedPercent = 8, marshPercent = 7, waterPercent = 5;

        public BattlefieldSettings Copy() => (BattlefieldSettings)MemberwiseClone();

        public string Validate()
        {
            if (!Enum.IsDefined(typeof(BattlefieldLayout),layout) || !Enum.IsDefined(typeof(WaterMode),waterMode))
                return "Unknown layout or water mode.";
            if (widthMetres < 128 || depthMetres < 128 || widthMetres > 2048 || depthMetres > 2048)
                return "Map dimensions must be between 128 and 2048 metres.";
            if (sampleMetres < 1 || sampleMetres > 4 || navigationMetres < 1 || navigationMetres > 8 ||
                chunkMetres < 8 || chunkMetres > 128 || navigationMetres % sampleMetres != 0 ||
                chunkMetres % navigationMetres != 0 || widthMetres % chunkMetres != 0 || depthMetres % chunkMetres != 0)
                return "Use whole samples per navigation cell, whole cells per chunk and whole chunks per map axis.";
            if (regionMetres < 32 || regionMetres > 256 || edgeWarpMetres < 0 || edgeWarpMetres > 64)
                return "Region size must be 32 to 256 m and edge warp 0 to 64 m.";
            int total = 0;
            foreach (int value in new[]{forestPercent, farmlandPercent, ridgePercent, enchantedPercent, marshPercent, waterPercent})
            {
                if (value < 0 || value > 100) return "Each coverage target must be between 0 and 100.";
                total += value;
            }
            return total > 90 ? "Leave at least 10% of the map for open meadow." : null;
        }
    }

    // Sample arrays run west to east, starting at the south-west corner.
    // These are generation data only. No flags here directly change a movement profile.
    public sealed class BattlefieldMasks
    {
        public readonly BattlefieldSettings settings;
        public readonly BattlefieldLayout layout;
        public readonly WaterMode waterMode;
        internal readonly int[] roadAnchors;
        public readonly int width, depth;
        public readonly byte[] elevation, moisture, canopy, openness;
        public readonly Biome[] biomes;
        public readonly int[] counts = new int[7];
        public uint Fingerprint { get; internal set; }

        internal BattlefieldMasks(BattlefieldSettings input)
        {
            settings = input.Copy();
            width = settings.widthMetres / settings.sampleMetres;
            depth = settings.depthMetres / settings.sampleMetres;
            layout=input.layout==BattlefieldLayout.Automatic
                ? (BattlefieldLayout)(1+unchecked((uint)input.seed)%3) : input.layout;
            waterMode=input.waterPercent==0 ? WaterMode.Dry :
                input.waterMode!=WaterMode.Automatic ? input.waterMode :
                layout==BattlefieldLayout.Plains ? WaterMode.Ponds : WaterMode.River;
            roadAnchors=BattlefieldGenerator.RoadAnchors(layout,input.seed,depth);
            int n = width * depth;
            elevation = new byte[n];
            moisture = new byte[n];
            canopy = new byte[n];
            openness = new byte[n];
            biomes = new Biome[n];
        }
    }

    public static class BattlefieldGenerator
    {
        public const int Version = 2;
        internal static int[] RoadAnchors(BattlefieldLayout layout,int seed,int depth)
        {
            int Row(int percent,int channel) =>
                depth*(percent*100+Hash(seed,0,0,channel)-512)/10000;
            switch(layout)
            {
                case BattlefieldLayout.Plains: return new[]{Row(50,81)};
                case BattlefieldLayout.Woodland: return new[]{Row(27,82),Row(72,83)};
                default: return new[]{Row(18,84),Row(50,85),Row(82,86)};
            }
        }
        const int One = 1024;

        // Integer lattice noise keeps generation independent of Unity, frame order
        // and platform-specific floating-point interpolation.
        static int Hash(int seed, int x, int z, int channel)
        {
            unchecked
            {
                uint h = (uint)seed ^ (uint)x*0x9E3779B1u ^ (uint)z*0x85EBCA77u ^ (uint)channel*0xC2B2AE3Du;
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                return (int)((h ^ (h >> 16)) & 1023);
            }
        }

        static int Smooth(int f) => ((f*f >> 10)*(3*One-2*f)) >> 10;
        static int Mix(int a,int b,int t) => a + (((b-a)*t) >> 10);
        static byte Byte(int value) => (byte)Math.Clamp(value >> 2,0,255);

        internal static int Noise(int seed,int x,int z,int size,int channel)
        {
            // Fixed offset covers the largest supported coordinate warp.
            x += 8192;
            z += 8192;
            int ix=x/size, iz=z/size;
            int tx=Smooth((x%size)*One/size), tz=Smooth((z%size)*One/size);
            return Mix(Mix(Hash(seed,ix,iz,channel),Hash(seed,ix+1,iz,channel),tx),
                       Mix(Hash(seed,ix,iz+1,channel),Hash(seed,ix+1,iz+1,channel),tx),tz);
        }

        public static BattlefieldMasks Generate(BattlefieldSettings input)
        {
            if (input==null) throw new ArgumentNullException(nameof(input));
            string error=input.Validate();
            if (error!=null) throw new ArgumentException(error,nameof(input));
            var map=new BattlefieldMasks(input);
            var s=map.settings;
            int n=map.biomes.Length;
            var drainage=new ushort[n];
            var magic=new ushort[n];
            var arable=new ushort[n];
            var clearings=new bool[n];
            int seed=s.seed, scale=s.regionMetres;
            int riverWidth=Math.Max(4,s.widthMetres/18);

            for (int j=0;j<map.depth;j++)
            {
                int z=j*s.sampleMetres;
                int river=s.widthMetres/2+(Noise(seed,0,z,scale*2,1)-512)*s.widthMetres/2048
                    +(Noise(seed,0,z,scale,2)-512)*scale/2048;
                for (int i=0;i<map.width;i++)
                {
                    int k=j*map.width+i, x=i*s.sampleMetres;
                    int u=x+(Noise(seed,x,z,scale/2,3)-512)*s.edgeWarpMetres/512;
                    int v=z+(Noise(seed,x,z,scale/2,4)-512)*s.edgeWarpMetres/512;
                    int fine=Noise(seed,u,v,scale/6,5)-512;
                    int bend=(Noise(seed,x,z,scale,6)-512)*scale/4096;
                    int bank=Math.Abs(x-river+bend+fine/200);
                    int valley=map.waterMode==WaterMode.River ? Math.Max(0,One-bank*One/(riverWidth*2)) : 0;
                    int basin=Noise(seed,u,v,scale,7);
                    int wet=(basin*3+Noise(seed,u,v,scale/2,8))/4+valley/2+fine/12;

                    int open=0;
                    if(map.layout==BattlefieldLayout.Plains)
                    {
                        // A broad warped basin with irregular wooded margins.
                        int a=(u-s.widthMetres/2)*100/s.widthMetres;
                        int b=(v-map.roadAnchors[0]*s.sampleMetres)*100/s.depthMetres;
                        open=Math.Clamp(1450-a*a/2-b*b+fine/3,0,One);
                    }
                    else
                    {
                        bool woodland=map.layout==BattlefieldLayout.Woodland;
                        int width=s.depthMetres/(woodland ? 7 : 12);
                        foreach(int anchor in map.roadAnchors)
                        {
                            int bendZ=(Noise(seed,x,anchor*s.sampleMetres,scale,9)-512)*width/640;
                            int gap=Math.Abs(v-anchor*s.sampleMetres+bendZ);
                            open=Math.Max(open,One-gap*One/width);
                        }
                        if(woodland) open=Math.Min(One,open/2+Noise(seed,u,v,scale,87)*2/3);
                    }
                    int dx=Math.Min(x,s.widthMetres-x)-s.widthMetres/8;
                    int dz=z-s.depthMetres/2;
                    int radius=Math.Min(s.widthMetres,s.depthMetres)/8;
                    int home=Math.Max(0,One-(int)((long)(dx*dx+dz*dz)*One/(radius*radius)));
                    clearings[k]=dx*dx+dz*dz<=radius*radius/4;
                    open=Math.Max(open,home);
                    int spine=One-Math.Abs(Noise(seed,u+v/2,v-u/3,scale,10)-512)*2;
                    int height=(spine*3+Noise(seed,u,v,scale*2,11)*4)/7+fine/10-valley/3-open/3;
                    int woods=(Noise(seed,u,v,scale,12)*5+Noise(seed,u,v,scale/3,13)+wet)/7
                        +fine/9-open/2;
                    map.elevation[k]=Byte(height);
                    map.moisture[k]=Byte(wet);
                    map.canopy[k]=Byte(woods);
                    map.openness[k]=Byte(open);
                    int pond=(basin-800)*3+420-open/2+fine/12;
                    int water=map.waterMode==WaterMode.River ? Math.Max(pond,One-bank*430/riverWidth+fine/20)
                        : basin+fine/5-open/2;
                    drainage[k]=(ushort)Math.Clamp(water-home,0,1023);
                    magic[k]=(ushort)Noise(seed,u,v,scale*2,14);
                    arable[k]=(ushort)Math.Clamp(Noise(seed,u,v,scale,15)-Math.Abs(height-395)/3+
                        fine/14-open/4,0,1023);
                }
            }

            // Rank correlated scores, so a change of seed doesn't turn a wetland
            // profile into a desert. Whole contour bands stay together at ties.
            var scores=new ushort[n];
            var histogram=new int[1024];
            void Assign(Biome from,Biome to,int percent,ushort[] values)
            {
                if (percent==0) return;
                Array.Clear(histogram,0,histogram.Length);
                for (int i=0;i<n;i++)
                    if (!clearings[i] && map.biomes[i]==from) histogram[values[i]]++;
                int need=n*percent/100, cutoff=1023;
                while (cutoff>0 && need>histogram[cutoff]) need-=histogram[cutoff--];
                if (need*2<histogram[cutoff]) cutoff++;
                for (int i=0;i<n;i++)
                    if (!clearings[i] && map.biomes[i]==from && values[i]>=cutoff) map.biomes[i]=to;
            }

            if(map.waterMode!=WaterMode.Dry) Assign(Biome.Meadow,Biome.Water,s.waterPercent,drainage);
            for (int i=0;i<n;i++) scores[i]=(ushort)(map.elevation[i]*4);
            Assign(Biome.Meadow,Biome.Ridge,s.ridgePercent,scores);
            for (int i=0;i<n;i++)
                scores[i]=(ushort)Math.Max(0,map.moisture[i]*4-map.elevation[i]-map.openness[i]*2);
            Assign(Biome.Meadow,Biome.Marsh,s.marshPercent,scores);
            for (int i=0;i<n;i++) scores[i]=(ushort)(map.canopy[i]*4);
            Assign(Biome.Meadow,Biome.Forest,s.forestPercent+s.enchantedPercent,scores);
            Assign(Biome.Forest,Biome.Enchanted,s.enchantedPercent,magic);
            Assign(Biome.Meadow,Biome.Farmland,s.farmlandPercent,arable);

            // Include the complete mask data in the preview's reproducibility check.
            uint hash=2166136261;
            void Append(byte b) => hash=unchecked((hash^b)*16777619);
            for (int i=0;i<n;i++)
            {
                map.counts[(int)map.biomes[i]]++;
                Append((byte)map.biomes[i]);
                Append(map.elevation[i]);
                Append(map.moisture[i]);
                Append(map.canopy[i]);
                Append(map.openness[i]);
            }
            map.Fingerprint=hash;
            return map;
        }
    }
}
