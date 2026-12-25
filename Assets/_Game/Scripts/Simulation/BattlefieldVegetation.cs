using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    public enum Flora { Spruce, Pine, Oak, Ancient, Snag, Reeds, Glow, Mist, Shrub, Fern, Flowers, Grass, Mushroom, Moonwood, Spire }

    public readonly struct Plant
    {
        public readonly Flora kind;
        public readonly float x,z,height;
        public readonly int angle;
        public Plant(Flora kind,float x,float z,float height,int angle)
        {
            this.kind=kind;
            this.x=x;
            this.z=z;
            this.height=height;
            this.angle=angle;
        }
    }

    // One independently jittered candidate per cell. Hashing coordinates keeps
    // individual transforms stable when unrelated vegetation is filtered out.
    public static class BattlefieldVegetation
    {
        public static bool MagicalTree(Flora kind)=>kind==Flora.Moonwood || kind==Flora.Spire || kind==Flora.Ancient;
        public static bool Tree(Flora kind)=>kind<=Flora.Oak || MagicalTree(kind);
        public static float CrownRadius(Flora kind)=>kind==Flora.Oak || kind==Flora.Ancient || kind==Flora.Moonwood ? .62f : .235f;
        static uint Mix(uint n)
        {
            unchecked
            {
                n=(n^(n>>16))*0x7feb352d;
                n=(n^(n>>15))*0x846ca68b;
                return n^(n>>16);
            }
        }

        public static IEnumerable<Plant> Generate(BattlefieldLandscape land)
        {
            var map=land.map;
            var s=map.settings;
            int unit=s.sampleMetres;
            for(int z=0;z<s.depthMetres;z+=3)
            for(int x=0;x<s.widthMetres;x+=3)
            {
                uint key=Mix(unchecked((uint)s.seed+Mix((uint)(z*4096+x))));
                float px=x+.25f+(key&255)*.0098f;
                float pz=z+.25f+((key>>8)&255)*.0098f;
                if(px>=s.widthMetres || pz>=s.depthMetres) continue;
                int u=Math.Min(map.width-1,(int)(px/unit+.5f));
                int v=Math.Min(map.depth-1,(int)(pz/unit+.5f));
                int i=v*map.width+u;
                if(land.water[i] || land.RoadCoverage(i)>0) continue;
                var biome=map.biomes[i];
                int cover=land.woodland[i];
                // Offset undergrowth from the existing tree candidates. No
                // random state is shared with the canopy or gameplay masks.
                uint detail=Mix(key+11);
                if(cover>0 && (detail&255)<100)
                {
                    float sx=px+((detail&256)==0 ? -1.14f : 1.14f);
                    float sz=pz+((detail&512)==0 ? -.88f : .88f);
                    if(sx>=0 && sz>=0 && sx<s.widthMetres && sz<s.depthMetres)
                    {
                        int j=land.Sample(new System.Numerics.Vector2(sx/unit,sz/unit));
                        int shade=land.woodland[j];
                        if(shade>0 && !land.water[j] && land.bank[j]>=6 && land.RoadCoverage(j)==0)
                        {
                            int bed=BattlefieldGenerator.Noise(s.seed,x,z,11,115);
                            Flora detailKind=shade>165 ? (bed>725 ? Flora.Mushroom : Flora.Fern)
                                : (bed>566 ? Flora.Flowers : Flora.Grass);
                            float size=detailKind==Flora.Mushroom ? .46f : detailKind==Flora.Fern ? .95f :
                                detailKind==Flora.Flowers ? .82f : .55f;
                            yield return new Plant(detailKind,sx,sz,size*(.78f+(detail>>24)*.0018f),(int)(detail%360));
                        }
                    }
                }
                int roll=(int)(key>>24);
                bool woods=biome==Biome.Forest || biome==Biome.Enchanted;
                int density=woods ? BattlefieldGenerator.Noise(s.seed,x,z,23,101) : 0;
                int threshold=117+map.canopy[i]/3+density/12-(255-cover)/5;
                if(cover>0 && cover<240 && land.bank[i]>=9 && (!woods || roll>threshold))
                {
                    int patch=BattlefieldGenerator.Noise(s.seed,x,z,12,106);
                    uint shrub=Mix(key+3);
                    int chance=(128-Math.Abs(128-cover))*Math.Max(0,patch-310)/420;
                    if((shrub&255)<chance)
                    {
                        bool clear=true;
                        for(int dz=-1;dz<=1;dz++)
                        for(int dx=-1;dx<=1;dx++)
                            if(u+dx>=0 && u+dx<map.width && v+dz>=0 && v+dz<map.depth &&
                                land.RoadCoverage(i+dz*map.width+dx)>0) clear=false;
                        if(clear) yield return new Plant(Flora.Shrub,px,pz,.65f+cover*.003f,(int)(shrub%360));
                    }
                }
                int angle=(int)(Mix(key)%360);
                float scale=.72f+((key>>16)&255)*.0022f;
                Flora kind;
                float height;
                if(biome==Biome.Marsh)
                {
                    if(roll<12) yield return new Plant(Flora.Mist,px,pz,16*scale,angle);
                    if(roll<24 && land.bank[i]>9) { kind=Flora.Snag; height=6; }
                    else if(roll<(land.bank[i]<30 ? 210 : 88)) { kind=Flora.Reeds; height=1.8f; }
                    else continue;
                }
                else if(woods)
                {
                    if(land.bank[i]<9 || cover==0) continue;
                    // Coherent stands share maturity and dominant species.
                    // Independent channels keep thin patches from tracing species boundaries.
                    if(roll>threshold) continue;
                    bool magic=biome==Biome.Enchanted;
                    int species=(int)(Mix(key+1)%100);
                    int grove=BattlefieldGenerator.Noise(s.seed,x,z,34,102);
                    int age=BattlefieldGenerator.Noise(s.seed,x,z,29,103);
                    int broadleaf=Math.Clamp(41+(grove-512)/8+(map.moisture[i]-128)/8,12,78);
                    int special=(int)(Mix(key+2)%100);
                    if(magic && special<20) { kind=Flora.Glow; height=2.2f; }
                    else if(magic && special<26) { kind=Flora.Ancient; height=14; }
                    else if(species<broadleaf) { kind=magic ? Flora.Moonwood : Flora.Oak; height=7; }
                    else if(species<broadleaf+(100-broadleaf)/3) { kind=magic ? Flora.Spire : Flora.Pine; height=10; }
                    else { kind=magic ? Flora.Spire : Flora.Spruce; height=12; }
                    if(kind!=Flora.Glow)
                        scale=(.86f+age*.00038f)*(.83f+((key>>16)&255)*.00138f)*(.79f+cover*.00085f);
                    float crown=kind==Flora.Glow ? 0 : height*scale*CrownRadius(kind);
                    int radius=(int)Math.Ceiling(Math.Max(crown,kind==Flora.Ancient ? 10 : kind==Flora.Oak || kind==Flora.Moonwood ? 4 : 2)/unit);
                    bool clear=true;
                    for(int dz=-radius;dz<=radius && clear;dz++)
                    for(int dx=-radius;dx<=radius;dx++)
                    {
                        if(dx*dx+dz*dz>radius*radius || u+dx<0 || v+dz<0 || u+dx>=map.width || v+dz>=map.depth) continue;
                        if(land.RoadCoverage(i+dz*map.width+dx)>0) { clear=false; break; }
                    }
                    if(!clear) continue;
                }
                else continue;
                yield return new Plant(kind,px,pz,height*scale,angle);
            }
        }
    }
}
