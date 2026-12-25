using System.Collections.Generic;
using FantasyRTS.Simulation;
using UnityEngine;

public sealed partial class FrontierView
{
    readonly FrontierMap terrain;
    readonly Dictionary<int,Transform> stands=new Dictionary<int,Transform>();
    readonly Dictionary<int,GameObject> flames=new Dictionary<int,GameObject>();
    readonly HashSet<int> ashes=new HashSet<int>();
    readonly Dictionary<string,Transform> specimens=new Dictionary<string,Transform>();
    readonly List<Transform> windbreaks=new List<Transform>();
    static readonly string[] Trees={"Tree_Beech_Mature_B","Tree_Oak_Mature_A","Tree_Spruce_Mature_B","Tree_Pine_Mature_C"};
    const int Resolution=1536;
    const int Patch=Resolution/13;

    void Borders()
    {
        var rng=new System.Random(934);
        float Noise()=>(float)rng.NextDouble();
        for (int i=-100;i<=100;i+=3)
        {
            float h=.8f+Mathf.PerlinNoise(i*.067f+15,3)*3.2f;
            foreach (int side in new[]{-1,1})
            {
                Plant(root,"Rock_C",new Vector3(side*(102+Noise()*3),-1.6f,i),h,Noise()*360);
                Plant(root,"Rock_F",new Vector3(i,-1.6f,side*(102+Noise()*3)),h,Noise()*360);
            }
        }
        // Hedgerows follow the same curving parcel borders as the texture.
        for (int lane=1;lane<=3;lane++)
        for (float z=-98;z<98;z+=1.3f)
        {
            float x=26*lane-.14f*z-2*Mathf.Sin(z*.073f);
            if (Mathf.Abs(z)<12 || Mathf.PerlinNoise(z*.09f+15,lane*1.1f)<.46f) continue;
            if (terrain.sites.Exists(s=>Vector2.Distance(new Vector2(x,z),new Vector2(s.pos.X,s.pos.Z))<s.radius*1.5f)) continue;
            float height=.43f+Noise()*.56f;
            foreach (int side in new[]{-1,1})
                Plant(root,"Bush_Blackberry_Mature_A",new Vector3(side*x,0,z),height,Noise()*360);
        }
    }

    // World-space texture, with mirrored crop parcels, headlands and wheel tracks.
    static Texture2D Meadow(FrontierMap map)
    {
        int n=Resolution;
        var texture=new Texture2D(n,n,TextureFormat.RGB24,true);
        var pixels=new Color32[n*n];
        var rng=new System.Random(87);
        Color deep=new Color(.18f,.31f,.16f),light=new Color(.55f,.65f,.29f);
        Color[] crops={new Color(.7f,.63f,.31f),new Color(.41f,.56f,.2f),new Color(.37f,.48f,.19f),
            new Color(.59f,.54f,.28f),new Color(.55f,.62f,.26f)};
        for (int j=0;j<n;j++)
        for (int i=0;i<n/2;i++)
        {
            float x=100-(i+.5f)*200/n,z=(j+.5f)*200/n-100;
            float m=Mathf.PerlinNoise(x*.047f,z*.047f+15)*.64f+
                Mathf.PerlinNoise(x*.27f,z*.27f+47)*.22f+(float)rng.NextDouble()*.14f;
            float u=x+.14f*z+2*Mathf.Sin(z*.073f);
            float v=z-.12f*x+1.6f*Mathf.Sin(x*.096f);
            int a=Mathf.FloorToInt(u/26),b=Mathf.FloorToInt(v/19);
            float verge=Mathf.Min(Mathf.Abs(u-26*Mathf.Round(u/26)),Mathf.Abs(v-19*Mathf.Round(v/19)));
            var c=crops[Mathf.Abs(a*7+b*13)%crops.Length];
            float stripe=Mathf.Sin(((a+b)%2==0 ? u : v)*4.3f);
            c*=.77f+.39f*m+.045f*stripe;
            c=Color.Lerp(Color.Lerp(deep,light,m*.75f),c,Mathf.SmoothStep(0,1,verge*.9f));
            float road=Mathf.Abs(z-2.6f*Mathf.Sin(x*.088f));
            float lane=Mathf.Abs(x-46-4*Mathf.Sin(z*.11f));
            float path=Mathf.Min(road,lane*1.6f);
            float track=1-Mathf.SmoothStep(0,1,Mathf.Abs(path-.84f)*1.75f);
            c=Color.Lerp(c,new Color(.72f,.59f,.38f)*(.75f+.45f*m),
                Mathf.Clamp01(1.7f-path+m*.45f)*(.42f+track*.46f));
            pixels[j*n+i]=pixels[j*n+n-1-i]=c;
        }
        foreach (var s in map.sites)
        {
            int cx=Pixel(s.pos.X),cz=Pixel(s.pos.Z);
            for (int j=Mathf.Max(0,cz-Patch);j<=Mathf.Min(n-1,cz+Patch);j++)
            for (int i=Mathf.Max(0,cx-Patch);i<=Mathf.Min(n-1,cx+Patch);i++)
            {
                float x=(i+.5f)*200/n-100,z=(j+.5f)*200/n-100;
                float r=Vector2.Distance(new Vector2(x,z),new Vector2(s.pos.X,s.pos.Z))/s.radius;
                float noise=Mathf.PerlinNoise(Mathf.Abs(x)*.45f,z*.45f+80);
                float blend=Mathf.Clamp01(1.41f-r+noise*.43f);
                var color=s.kind==Landmark.Mountain || s.kind==Landmark.Vein ? new Color(.43f,.39f,.29f) : deep;
                if (s.kind==Landmark.Field)
                {
                    if (!FrontierMap.Covers(s,x,z)) continue;
                    blend=.93f;
                    color=new Color(.79f,.64f,.28f)*(.83f+.08f*Mathf.Sin(z*7)+noise*.25f);
                }
                pixels[j*n+i]=Color.Lerp(pixels[j*n+i],color*(.68f+noise*.54f),blend);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    static int Pixel(float x)=>Mathf.FloorToInt((x+100)*Resolution/200f);

    Transform Plant(Transform stand,string name,Vector3 position,float h,float angle)
    {
        if (!specimens.TryGetValue(name,out var original))
        {
            original=Place(root,name,Vector3.zero,1);
            original.gameObject.SetActive(false);
            specimens.Add(name,original);
        }
        var copy=Object.Instantiate(original,stand,false);
        var rotation=Quaternion.Euler(0,angle,0);
        copy.localPosition=position+rotation*(original.localPosition*h);
        copy.localRotation=rotation;
        copy.localScale*=h;
        copy.gameObject.SetActive(true);
        return copy;
    }

    void Landscape(int index,Site s)
    {
        var t=Child(root,s.kind.ToString());
        stands[index]=t;
        t.position=new Vector3(s.pos.X,terrain.Elevation(s.pos.X,s.pos.Z),s.pos.Z);
        float r=s.radius;
        var rng=new System.Random((int)(Mathf.Abs(s.pos.X)*137+s.pos.Z));
        float Rand()=>(float)rng.NextDouble();
        float sign=Mathf.Sign(s.pos.X);
        Vector3 Scatter(float extent)=>new Vector3((Rand()*2-1)*extent*sign,0,(Rand()*2-1)*extent);
        if (s.kind==Landmark.Forest)
        {
            int species=rng.Next(4);
            for (int i=0;i<r*r*2.35f;i++)
            {
                var point=Scatter(r*1.62f);
                Vector3 p=t.position+point;
                if (!FrontierMap.Covers(s,p.x,p.z)) continue;
                bool shrub=Rand()<.22f;
                float h=shrub ? .75f+Rand() : 3.8f+Rand()*3.6f;
                var tree=Plant(t,shrub ? "Bush_Shrub_A" : Trees[Rand()<.62f ? species : rng.Next(4)],point,h,Rand()*360);
                if (!shrub && i%4==0) windbreaks.Add(tree);
            }
        }
        else if (s.kind==Landmark.Mountain)
        {
            for (int i=0;i<14;i++)
            {
                var p=i==0 ? Vector3.zero : Scatter(r*.75f);
                float h=Mathf.Max(1.2f,r*1.45f-p.magnitude*1.23f);
                var rock=Plant(t,i%2==0 ? "Rock_C" : "Rock_F",p,h,Rand()*360);
                rock.localScale=Vector3.Scale(rock.localScale,new Vector3(.69f,1,.69f));
            }
        }
        else if (s.kind==Landmark.Field)
        {
            // Reserve a few rows of geometry for parallax, with furrows baked into the ground.
            for (int i=-3;i<=3;i++)
            for (int j=-2;j<=2;j++)
            {
                var wheat=Plant(t,"Wheat_Mature_Square_1x1m_A",new Vector3(i*r*.36f,0,j*r*.36f),.68f,0);
                wheat.localScale=Vector3.Scale(wheat.localScale,new Vector3(3.2f,1,2.4f));
                if (i%2==0) windbreaks.Add(wheat);
            }
            Place(t,"PT_Modular_Fence_Wood_01",new Vector3(0,0,r),r,0,true);
        }
        else
        {
            Place(t,"Ground_Stones_A",Vector3.zero,5.2f,0,true);
            for (int i=0;i<9;i++)
            {
                var ore=Plant(t,"Rock_A",Scatter(1.34f),.75f+Rand()*1.25f,Rand()*360);
                foreach (var renderer in ore.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial=Paint(Gold);
            }
        }
    }

    void LandscapeUpdate(BattleState state)
    {
        for (int i=0;i<windbreaks.Count;i++)
        {
            var t=windbreaks[i];
            if (!t || !t.gameObject.activeInHierarchy) continue;
            float wave=Time.time*1.8f+t.position.x*.22f+t.position.z*.14f;
            t.localRotation=Quaternion.Euler(0,t.localEulerAngles.y,1.8f*Mathf.Sin(wave));
        }
        foreach (var f in state.fires)
        {
            if (ashes.Contains(f.site)) continue;
            var s=f.Area(terrain);
            var center=new Vector3(s.pos.X,0,s.pos.Z);
            stands.TryGetValue(f.site,out var stand);
            if (!f.Ash(state.tick))
            {
                if (!flames.ContainsKey(f.site)) flames.Add(f.site,effects.Fire(center,s.radius));
                if (stand && state.tick-f.start>80)
                {
                    int removed=(state.tick-f.start-80)*stand.childCount/80;
                    for (int i=0;i<removed;i++) stand.GetChild(i).gameObject.SetActive(false);
                }
                continue;
            }
            ashes.Add(f.site);
            if (flames.TryGetValue(f.site,out var fire)) Object.Destroy(fire);
            if (stand) stand.gameObject.SetActive(false);
            if (s.kind==Landmark.Forest)
                for (int j=0;j<12;j++)
                    Plant(root,j%4==0 ? "Tree_Oak_Dead_A" : "Tree_Oak_Stump_A",
                        center+new Vector3(Mathf.Sin(j*32)*s.radius*.78f,0,Mathf.Cos(j*5)*s.radius*.62f),
                        j%4==0 ? 2.7f : .45f,j*47);
            int cx=Pixel(s.pos.X),cz=Pixel(s.pos.Z);
            for (int z=Mathf.Max(0,cz-Patch);z<Mathf.Min(Resolution,cz+Patch);z++)
            for (int x=Mathf.Max(0,cx-Patch);x<Mathf.Min(Resolution,cx+Patch);x++)
                if (FrontierMap.Covers(s,(x+.5f)*200/Resolution-100,(z+.5f)*200/Resolution-100))
                    meadow.SetPixel(x,z,new Color(.21f,.17f,.13f)*(.7f+Mathf.PerlinNoise(x*.14f,z*.14f)));
            meadow.Apply();
        }
    }
}
