using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    [Serializable]
    public sealed class LandscapeSettings
    {
        public int reliefMetres=36, roadWidthMetres=6, plotMetres=32;
        public bool tributaries=true;
        public LandscapeSettings Copy() => (LandscapeSettings)MemberwiseClone();
    }

    public readonly struct LandscapeCrossing
    {
        // Sample coordinates, including the first dry sample on either bank.
        public readonly Vector2 start,end;
        public readonly bool ford;
        public LandscapeCrossing(Vector2 start,Vector2 end,bool ford)
        {
            this.start=start;
            this.end=end;
            this.ford=ford;
        }
    }

    // Visual relief in centimetres, with sea level at zero. This output never
    // writes to NavigationWorld, the simulation's occupancy or the input masks.
    public sealed class BattlefieldLandscape
    {
        public readonly BattlefieldMasks map;
        public readonly LandscapeSettings settings;
        public readonly short[] height;
        public readonly bool[] water;
        public readonly byte[] road, bank, ridge;
        public readonly byte[] trail;
        public readonly byte[] woodland;
        public byte RoadCoverage(int i)=>Math.Max(road[i],trail[i]);
        public readonly ushort[] parcels;
        public readonly List<LandscapeCrossing> crossings=new List<LandscapeCrossing>();
        public readonly List<Vector2[]> roads=new List<Vector2[]>();
        readonly int w,h,unit,seed;
        int Index(int x,int z) => Math.Clamp(z,0,h-1)*w+Math.Clamp(x,0,w-1);
        int Noise(int x,int z,int size,int channel) =>
            BattlefieldGenerator.Noise(seed,x*unit,z*unit,size,channel);

        public BattlefieldLandscape(BattlefieldMasks masks,LandscapeSettings options)
        {
            map=masks ?? throw new ArgumentNullException(nameof(masks));
            settings=options.Copy();
            if (settings.reliefMetres<1 || settings.reliefMetres>96 || settings.roadWidthMetres<3 ||
                settings.roadWidthMetres>14 || settings.plotMetres<12 || settings.plotMetres>96)
                throw new ArgumentOutOfRangeException(nameof(options));
            w=map.width; h=map.depth; unit=map.settings.sampleMetres; seed=map.settings.seed;
            int n=w*h;
            water=new bool[n];
            height=new short[n];
            road=new byte[n];
            trail=new byte[n];
            parcels=new ushort[n];
            for (int i=0;i<n;i++) water[i]=map.biomes[i]==Biome.Water;
            if (settings.tributaries && map.waterMode==WaterMode.River) Streams();
            bank=Distance(i=>water[i]);
            ridge=Distance(i=>map.biomes[i]!=Biome.Ridge);
            var depth=Distance(i=>!water[i]);
            Relief(depth);
            Routes();
            Finish();
            GradePasses();
            woodland=WoodlandCover();
        }

        // Visual cover only. A gap in the crowns does not change navigation,
        // fire, or the biome used for mine and deployment validation.
        byte[] WoodlandCover()
        {
            bool TreeBiome(int i)=>map.biomes[i]==Biome.Forest || map.biomes[i]==Biome.Enchanted;
            var inside=Distance(i=>!TreeBiome(i) || water[i]);
            var outside=Distance(i=>TreeBiome(i) && !water[i]);
            for(int i=0;i<inside.Length;i++)
            {
                if(inside[i]==0)
                {
                    inside[i]=(byte)(map.biomes[i]==Biome.Meadow ? Math.Max(0,128-outside[i]*4) : 0);
                    continue;
                }
                int x=i%w,z=i/w;
                int cover=Math.Min(255,128+inside[i]*4);
                int glade=Noise(x,z,24,104)+Noise(x,z,9,105)/5;
                if(inside[i]>24 && glade>970)
                    cover=Math.Max(0,cover-Math.Min((inside[i]-24)*12,(glade-970)*5));
                inside[i]=(byte)cover;
            }
            return inside;
        }

        // Two chamfer sweeps. Distances are quarter metres, capped at 63.75 m.
        byte[] Distance(Func<int,bool> source)
        {
            var a=new byte[w*h];
            for (int i=0;i<a.Length;i++) a[i]=source(i) ? (byte)0 : byte.MaxValue;
            for (int dir=1;dir>=-1;dir-=2)
            for (int z=dir>0 ? 0 : h-1;z>=0 && z<h;z+=dir)
            for (int x=dir>0 ? 0 : w-1;x>=0 && x<w;x+=dir)
            {
                int i=z*w+x;
                int value=a[i];
                if (x-dir>=0 && x-dir<w) value=Math.Min(value,a[i-dir]+4*unit);
                if (z-dir>=0 && z-dir<h)
                {
                    int prev=i-dir*w;
                    value=Math.Min(value,a[prev]+4*unit);
                    if (x>0) value=Math.Min(value,a[prev-1]+6*unit);
                    if (x<w-1) value=Math.Min(value,a[prev+1]+6*unit);
                }
                a[i]=(byte)value;
            }
            return a;
        }

        void Streams()
        {
            for (int side=0;side<2;side++)
            {
                int z0=h*(side==0 ? 2 : 5)/7;
                int mouth=-1;
                for (int x=0;x<w;x++)
                {
                    if (water[z0*w+x] && (mouth<0 || Math.Abs(x-w/2)<Math.Abs(mouth-w/2))) mouth=x;
                }
                if (mouth<0) continue;
                int dir=side==0 ? -1 : 1;
                int spring=side==0 ? w/6 : w*5/6;
                int length=(spring-mouth)*dir;
                if (length<8) continue;
                int last=z0;
                for (int t=0;t<=length;t++)
                {
                    int x=mouth+t*dir;
                    int swing=(Noise(x,z0,56,30)-Noise(mouth,z0,56,30))*Math.Min(45,h*unit/8)/1024;
                    int z=Math.Clamp(z0+swing/unit,1,h-2);
                    int radius=Math.Max(1,2/unit);
                    if (t>length-9/unit) radius=Math.Max(radius,Math.Min(9/unit,length-t+1));
                    for (int dz=Math.Min(z,last)-radius;dz<=Math.Max(z,last)+radius;dz++)
                    for (int dx=-radius;dx<=radius;dx++)
                        if (dx*dx+(dz-z)*(dz-z)<=radius*radius || (dx==0 && Math.Abs(dz-z)<=Math.Abs(z-last)))
                            water[Index(x+dx,dz)]=true;
                    last=z;
                }
            }
        }

        void Relief(byte[] depth)
        {
            for (int z=0;z<h;z++)
            for (int x=0;x<w;x++)
            {
                int i=z*w+x;
                if (water[i]) { height[i]=(short)-Math.Min(350,12+depth[i]*11); continue; }
                int fine=Noise(x,z,11,31)-512;
                int fold=Math.Abs(Noise(x,z,27,32)-512);
                int baseHeight=120+map.elevation[i]*3+fine/15;
                if (map.biomes[i]==Biome.Marsh) baseHeight=70+map.elevation[i]/2;
                int crest=Math.Min(1024,ridge[i]*14);
                int relief=0;
                if(crest>0)
                {
                    // Offset the rock shelf along each ridge. A steep shoulder
                    // gives way to slanted ribs separated by narrow gullies.
                    int shelf=Math.Clamp((ridge[i]-20+fine/48)*64,0,1024);
                    int tilt=Noise(x,z,54,88)-512;
                    int across=x+z/2+tilt/(42*unit);
                    int along=z-x/2;
                    int fracture=Math.Abs(Noise(across,along/3,10,89)-512);
                    int rib=Math.Min(1024,fracture*4);
                    int profile=(crest*5+shelf*3)/8;
                    int stone=630+fold/2+rib/3+fine/6;
                    relief=settings.reliefMetres*profile*stone/10486;
                }
                int bankHeight=30+Math.Min(120,bank[i]*5);
                int fade=Math.Min(128,bank[i]*2);
                height[i]=(short)Math.Max(15,(baseHeight*fade+bankHeight*(128-fade))/128+relief*fade/128);
                if (map.biomes[i]==Biome.Farmland) parcels[i]=Parcel(x,z);
            }
        }

        // Warped, jittered Voronoi polygons give neighbouring fields different
        // orientations and shared headlands, without rows of square mesh tiles.
        ushort Parcel(int x,int z)
        {
            int scale=settings.plotMetres;
            int u=x*unit+(Noise(x,z,45,33)-512)/58+128;
            int v=z*unit+(Noise(x,z,52,34)-512)/53+128;
            int best=int.MaxValue,id=0;
            for (int j=v/scale-1;j<=v/scale+1;j++)
            for (int i=u/scale-1;i<=u/scale+1;i++)
            {
                int a=BattlefieldGenerator.Noise(seed,i,j,1,35);
                int b=BattlefieldGenerator.Noise(seed,i,j,1,36);
                int dx=u-i*scale-scale*(a+170)/1364;
                int dz=v-j*scale-scale*(b+170)/1364;
                int score=dx*dx+dz*dz;
                if (score<best) { best=score; id=1+i+256*j; }
            }
            return (ushort)id;
        }

        void Routes()
        {
            int left=w/8,right=w-left;
            var lanes=map.roadAnchors;
            for (int lane=0;lane<lanes.Length;lane++)
                Route(left,right,lanes[lane],false,40+lane,lane==0);
            foreach (int side in new[]{left,right})
                for(int i=1;i<lanes.Length;i++)
                    Route(lanes[i-1],lanes[i],side,true,44+side+3*(i-1),false);
        }

        // Fit a low-cost curve in each approach corridor. Nodes pay for
        // climbing, cutting across wetlands, and changing direction in water.
        void Route(int first,int last,int axis,bool vertical,int channel,bool preferFord)
        {
            int length=last-first;
            int step=Math.Max(1,6/unit);
            int spread=Math.Min(78/unit,(vertical ? w : h)/8);
            int range=spread*2+1;
            var previous=new int[range];
            var next=new int[range];
            int segments=Math.Max(1,length/step);
            var parent=new int[(segments+1)*range];
            int At(int d,int v) => vertical ? Index(axis+v,first+d) : Index(first+d,axis+v);
            for (int j=0;j<range;j++) previous[j]=j==spread ? 0 : 100000000;
            for (int k=1;k<=segments;k++)
            {
                int d=k*length/segments;
                int target=(Noise(d,0,66,channel)-512)*spread/600;
                for (int j=0;j<range;j++)
                {
                    int offset=j-spread;
                    int i=At(d,offset);
                    int best=int.MaxValue,back=0;
                    int prior=(k-1)*length/segments;
                    for (int b=Math.Max(0,j-step);b<=Math.Min(range-1,j+step);b++)
                    {
                        int diff=(b-j)*unit;
                        int cost=previous[b]+diff*diff*(bank[i]<20 ? 20 : 2);
                        int before=At(prior,b-spread);
                        if(!water[i] && !water[before])
                        {
                            int rise=Math.Abs(height[i]-height[before]);
                            cost+=Math.Max(0,rise-22*(d-prior)*unit);
                        }
                        if (cost<best) { best=cost; back=b; }
                    }
                    parent[k*range+j]=back;
                    next[j]=best+Math.Abs(target-offset)*unit+Math.Max(0,height[i]-660)/4+ridge[i]*6+
                        (water[i] ? 95 : map.biomes[i]==Biome.Marsh ? 38 : map.canopy[i]/8);
                }
                var swap=previous; previous=next; next=swap;
            }
            int cursor=spread;
            var control=new float[segments+1];
            for (int k=segments;k>0;k--)
            {
                control[k]=cursor-spread;
                cursor=parent[k*range+cursor];
            }
            var points=new Vector2[length+1];
            for (int d=0;d<=length;d++)
            {
                float t=(float)d*segments/length;
                int k=Math.Min(segments-1,(int)t);
                float y=control[k]+(control[k+1]-control[k])*(t-k);
                points[d]=vertical ? new Vector2(axis+y,first+d) : new Vector2(first+d,axis+y);
            }
            for (int pass=0;pass<4;pass++)
            {
                var old=(Vector2[])points.Clone();
                int reach=Math.Max(1,4/unit);
                for (int d=1;d<length;d++)
                    points[d]=(old[Math.Max(0,d-reach)]+old[d]*2+old[Math.Min(length,d+reach)])/4;
            }

            // Straighten each span between actual banks before painting the road.
            for (int d=1;d<length;d++)
            {
                if (!Wet(points[d])) continue;
                int a=d-1;
                while (d<length && Wet(points[d])) d++;
                if (Wet(points[a]) || Wet(points[d])) continue;
                int b=d;
                bool ford=preferFord && (b-a)*unit<=42;
                for (int j=a+1;j<b;j++) points[j]=Vector2.Lerp(points[a],points[b],(float)(j-a)/(b-a));
                crossings.Add(new LandscapeCrossing(points[a],points[b],ford));
                preferFord=false;
            }
            roads.Add(points);
            foreach (var point in points) PaintRoad(point);
        }

        public int Sample(Vector2 p) => Index((int)(p.X+.5f),(int)(p.Y+.5f));
        bool Wet(Vector2 p) => water[Sample(p)];

        void PaintRoad(Vector2 point)
        {
            int radius=(settings.roadWidthMetres+4)/(2*unit)+1;
            for (int z=(int)point.Y-radius;z<=(int)point.Y+radius;z++)
            for (int x=(int)point.X-radius;x<=(int)point.X+radius;x++)
            {
                int i=Index(x,z);
                int value=255-(int)(Vector2.Distance(point,new Vector2(x,z))*unit*400/settings.roadWidthMetres);
                if (value>road[i]) road[i]=(byte)value;
            }
        }

        // Compute a shared grade ceiling for all roads, including junctions.
        // Limit rise to 22 cm per axial metre and feather cuts at the verge.
        void GradePasses()
        {
            var cap=new int[height.Length];
            for(int i=0;i<cap.Length;i++)
                cap[i]=road[i]>=48 && !water[i] ? height[i] : 1000000;
            int rise=22*unit;
            for(int dir=1;dir>=-1;dir-=2)
            for(int j=0;j<cap.Length;j++)
            {
                int i=dir==1 ? j : cap.Length-1-j;
                int x=i%w-dir,prev=i-dir*w;
                if(x>=0 && x<w) cap[i]=Math.Min(cap[i],cap[i-dir]+rise);
                if(prev>=0 && prev<cap.Length) cap[i]=Math.Min(cap[i],cap[prev]+rise);
            }
            for(int i=0;i<cap.Length;i++)
                if(road[i]>0 && !water[i] && height[i]>cap[i])
                    height[i]-=(short)((height[i]-cap[i])*Math.Min(48,(int)road[i])/48);
        }

        void Finish()
        {
            foreach (var crossing in crossings)
                if (crossing.ford)
                {
                    int steps=(int)Vector2.Distance(crossing.start,crossing.end)+1;
                    for (int j=0;j<=steps;j++)
                    {
                        var p=Vector2.Lerp(crossing.start,crossing.end,(float)j/steps);
                        int radius=settings.roadWidthMetres/(2*unit);
                        for (int dz=-radius;dz<=radius;dz++)
                        for (int dx=-radius;dx<=radius;dx++)
                        {
                            int i=Sample(p+new Vector2(dx,dz));
                            if (water[i]) height[i]=-12;
                        }
                    }
                }
            // Smooth wetland boundaries and grade passes without filling channels.
            for (int pass=0;pass<3;pass++)
            {
                var source=(short[])height.Clone();
                for (int z=1;z<h-1;z++)
                for (int x=1;x<w-1;x++)
                {
                    int i=z*w+x;
                    if (water[i]) continue;
                    int sum=source[i]*2+source[i-1]+source[i+1]+source[i-w]+source[i+w];
                    int target=Math.Max(12,sum/6);
                    if (road[i]>0) target-=Math.Max(0,target-600)*road[i]/800;
                    height[i]=(short)target;
                }
            }
        }
    }
}
