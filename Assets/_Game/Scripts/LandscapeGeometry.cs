using FantasyRTS.Simulation;
using System.Collections.Generic;
using UnityEngine;


public sealed class LandscapeGeometry : System.IDisposable
{
    readonly BattlefieldLandscape land;
    readonly int w,h,unit;
    readonly List<(Mesh mesh,Material mat,Bounds bounds,bool wet)> surfaces=new List<(Mesh,Material,Bounds,bool)>();
    readonly List<Object> owned=new List<Object>();
    readonly LandscapeAssets assets=LandscapeAssets.Load();
    readonly Material ground,water,timber;
    static readonly Color32[] palette={
        new Color32(138,158,76,255),new Color32(42,84,55,255),new Color32(222,175,71,255),
        new Color32(133,128,105,255),new Color32(49,67,61,255),new Color32(77,103,78,255),
        new Color32(60,91,76,255)};

    public LandscapeGeometry(BattlefieldLandscape data)
    {
        land=data;
        w=data.map.width;
        h=data.map.depth;
        unit=data.map.settings.sampleMetres;
        ground=Surface(0);
        water=Surface(1);
        timber=Surface(2);
        ground.SetTexture("_Grass",assets.grass);
        ground.SetTexture("_Path",assets.path);
        ground.SetTexture("_Stone",assets.stone);
        WoodlandShadows();
    }

    // Bake overlapping soft shadows once. Each texel keeps the dominant
    // caster offset so clearing a tree or burning it also fades its shadow.
    void WoodlandShadows()
    {
        var s=land.map.settings;
        int density=Mathf.Max(s.widthMetres,s.depthMetres)<=512 ? 2 : 1;
        int width=s.widthMetres*density,depth=s.depthMetres*density;
        var pixels=new Color32[width*depth];
        foreach(var plant in BattlefieldVegetation.Generate(land))
        {
            bool tree=BattlefieldVegetation.Tree(plant.kind);
            if(!tree && plant.kind!=Flora.Snag && plant.kind!=Flora.Shrub) continue;
            float size=plant.height*density;
            float u=plant.x*density,v=plant.z*density;
            bool spreading=tree && BattlefieldVegetation.CrownRadius(plant.kind)>.4f;
            int layers=tree ? 5 : 1;
            for(int j=0;j<layers;j++)
            {
                float t=j*.19f;
                float r=Mathf.Max(1.6f,size*(j==0 ? .19f : spreading ? .44f-.10f*t : .28f-.15f*t));
                float cx=u+.89f*size*t-.5f,cz=v-.55f*size*t-.5f;
                float inv=1/(r*r);
                int xmax=Mathf.Min(width-1,(int)(cx+r)),zmax=Mathf.Min(depth-1,(int)(cz+r));
                for(int z=Mathf.Max(0,(int)(cz-r));z<=zmax;z++)
                for(int x=Mathf.Max(0,(int)(cx-r));x<=xmax;x++)
                {
                    float dx=x-cx,dz=z-cz;
                    float falloff=1-(dx*dx+dz*dz)*inv;
                    int index=z*width+x;
                    int amount=(int)(Mathf.Min(1,falloff*1.65f)*(j==0 ? 230 : 190));
                    if(amount<=pixels[index].r) continue;
                    pixels[index]=new Color32((byte)amount,(byte)(128+(u-x-.5f)*5/density),
                        (byte)(128+(v-z-.5f)*5/density),255);
                }
            }
        }
        var shade=new Texture2D(width,depth,TextureFormat.RGBA32,false,true)
            {name="Woodland shade",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
        owned.Add(shade);
        shade.SetPixels32(pixels);
        shade.Apply(false,true);
        ground.SetTexture("_TreeShade",shade);
        ground.SetVector("_ShadeScale",new Vector4(1f/s.widthMetres,1f/s.depthMetres,0,0));
    }

    Material Surface(int mode)
    {
        var mat=new Material(assets.ground){hideFlags=HideFlags.HideAndDontSave};
        mat.SetFloat("_Mode",mode);
        owned.Add(mat);
        return mat;
    }

    public void SetBurn(Texture2D mask,Vector4 scale)
    {
        ground.SetTexture("_Burn",mask);
        ground.SetVector("_BurnScale",scale);
    }

    public void ShowNavigation(Texture2D data)
    {
        var s=land.map.settings;
        foreach(var mat in new[]{ground,water,timber})
        {
            mat.SetTexture("_Navigation",data);
            mat.SetVector("_MapScale",data ? new Vector4(1f/s.widthMetres,1f/s.depthMetres,0,0) : Vector4.zero);
        }
    }

    public void Build()
    {
        // Group whole source chunks into render tiles without exceeding
        // 129 x 129 vertices or changing the terrain's sampling resolution.
        int chunk=land.map.settings.chunkMetres/unit;
        int step=chunk*(128/chunk);
        var buffer=new TileBuffer(step);
        for(int z=0;z<h;z+=step)
        for(int x=0;x<w;x+=step)
            Chunk(x,z,Mathf.Min(step,w-x),Mathf.Min(step,h-z),buffer);
        foreach(var span in land.crossings)
            if(!span.ford) Bridge(span);
    }

    void Submit(Mesh mesh,Material mat)
    {
        owned.Add(mesh);
        mesh.hideFlags=HideFlags.HideAndDontSave;
        surfaces.Add((mesh,mat,mesh.bounds,mesh.subMeshCount==2));
    }

    public int DrawCalls { get; private set; }
    public void Attach(Transform parent,Texture2D fog)
    {
        foreach(var mat in new[]{ground,water,timber})
        {
            mat.SetFloat("_Live",1);
            mat.SetTexture("_Sight",fog);
        }
        foreach(var s in surfaces)
        {
            var tile=new GameObject("Battlefield tile",typeof(MeshFilter),typeof(MeshRenderer));
            tile.transform.SetParent(parent,false);
            tile.transform.localPosition=new Vector3(-100,0,100);
            tile.transform.localRotation=Quaternion.Euler(0,90,0);
            tile.GetComponent<MeshFilter>().sharedMesh=s.mesh;
            tile.GetComponent<MeshRenderer>().sharedMaterials=s.wet ? new[]{s.mat,water} : new[]{s.mat};
        }
    }
    public void Draw(UnityEngine.Rendering.CommandBuffer commands,Plane[] planes)
    {
        DrawCalls=0;
        foreach(var s in surfaces)
            if(GeometryUtility.TestPlanesAABB(planes,s.bounds))
            {
                commands.DrawMesh(s.mesh,Matrix4x4.identity,s.mat,0,0);
                if(s.wet) commands.DrawMesh(s.mesh,Matrix4x4.identity,water,1,0);
                DrawCalls+=s.wet ? 2 : 1;
            }
    }

    int Index(int x,int z)=>Mathf.Clamp(z,0,h-1)*w+Mathf.Clamp(x,0,w-1);
    float Y(int x,int z)=>land.height[Index(x,z)]*.01f;

    sealed class TileBuffer
    {
        public readonly Vector3[] positions,normals;
        public readonly Color32[] colors;
        public readonly List<Vector2> uv;
        public readonly List<int> dry,wet=new List<int>();
        public TileBuffer(int step)
        {
            int count=(step+1)*(step+1);
            positions=new Vector3[count];
            normals=new Vector3[count];
            colors=new Color32[count];
            uv=new List<Vector2>(count);
            dry=new List<int>(step*step*6);
        }
    }

    void Chunk(int x0,int z0,int width,int depth,TileBuffer buffer)
    {
        int stride=width+1,count=stride*(depth+1);
        var pos=buffer.positions;
        var normals=buffer.normals;
        var colors=buffer.colors;
        var uv=buffer.uv;
        var dry=buffer.dry;
        var wet=buffer.wet;
        uv.Clear();
        dry.Clear();
        wet.Clear();
        for(int z=z0;z<=z0+depth;z++)
        for(int x=x0;x<=x0+width;x++)
        {
            int v=uv.Count,i=Index(x,z);
            pos[v]=new Vector3(x*unit,Y(x,z),z*unit);
            normals[v]=new Vector3(Y(x-1,z)-Y(x+1,z),2*unit,Y(x,z-1)-Y(x,z+1)).normalized;
            Color color=palette[(int)land.map.biomes[i]];
            if(land.map.biomes[i]==Biome.Forest)
                color=Color.Lerp(new Color(.35f,.37f,.18f),new Color(.14f,.17f,.095f),land.map.canopy[i]/255f);
            if(land.map.biomes[i]==Biome.Enchanted)
                color=Color.Lerp(new Color(.32f,.34f,.18f),color,land.map.canopy[i]/255f);
            if(land.map.biomes[i]==Biome.Meadow || land.map.biomes[i]==Biome.Forest ||
                land.map.biomes[i]==Biome.Enchanted)
            {
                if(land.map.biomes[i]==Biome.Meadow) color=new Color(.21f,.25f,.13f);
                color=Color.Lerp(palette[0],color,Mathf.SmoothStep(0,1,land.woodland[i]/255f));
            }
            if(land.ridge[i]>0 && !land.water[i])
            {
                float crest=Mathf.SmoothStep(0,1,land.ridge[i]/72f);
                color=Color.Lerp(new Color(.35f,.34f,.29f),new Color(.78f,.69f,.54f),crest);
            }
            int plot=land.parcels[i];
            Vector2 row=Vector2.zero;
            if(plot!=0)
            {
                float angle=plot*2.39f;
                row=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                color=Color.Lerp(color,palette[0],(plot*37%13)*.045f);
                if(plot!=land.parcels[Index(x-1,z)] || plot!=land.parcels[Index(x,z-1)]) color*=.67f;
            }
            colors[v]=color*(1.07f-land.map.moisture[i]*.0008f);
            // Road coverage already fits exactly in one byte. Water depth
            // comes from the same vertex height before flattening the surface.
            colors[v].a=land.RoadCoverage(i);
            uv.Add(row);
            if(x==x0+width || z==z0+depth) continue;
            Quad(dry,v,stride);
            if(land.water[i] || land.water[Index(x+1,z)] || land.water[Index(x,z+1)] || land.water[Index(x+1,z+1)])
                Quad(wet,v,stride);
        }
        var mesh=new Mesh();
        mesh.SetVertices(pos,0,count);
        mesh.SetNormals(normals,0,count);
        mesh.SetColors(colors,0,count);
        mesh.SetUVs(0,uv);
        mesh.subMeshCount=wet.Count>0 ? 2 : 1;
        mesh.SetTriangles(dry,0);
        if(wet.Count>0) mesh.SetTriangles(wet,1);
        Submit(mesh,ground);
    }

    static void Quad(List<int> t,int v,int s)
    {
        t.Add(v); t.Add(v+s); t.Add(v+1);
        t.Add(v+1); t.Add(v+s); t.Add(v+s+1);
    }

    void Bridge(LandscapeCrossing span)
    {
        Vector3 Bank(System.Numerics.Vector2 p)=>new Vector3(p.X*unit,land.height[land.Sample(p)]*.01f,p.Y*unit);
        var a=Bank(span.start);
        var b=Bank(span.end);
        var rotation=Quaternion.LookRotation(b-a);
        float length=(b-a).magnitude;
        float width=land.settings.roadWidthMetres;
        var vertices=new List<Vector3>();
        var colors=new List<Color32>();
        var triangles=new List<int>();
        void Box(Vector3 center,Vector3 size,Color32 tint)
        {
            // Duplicate vertices on each face for flat shading.
            for(int axis=0;axis<3;axis++)
            for(int sign=-1;sign<=1;sign+=2)
            {
                int first=vertices.Count;
                for(int j=0;j<4;j++)
                {
                    Vector3 corner=Vector3.zero;
                    corner[axis]=sign;
                    corner[(axis+1)%3]=(j<2 ? -1 : 1)*sign;
                    corner[(axis+2)%3]=(j%2==0 ? -1 : 1);
                    vertices.Add(a+rotation*(center+Vector3.Scale(corner,size)*.5f));
                    colors.Add(tint);
                }
                Quad(triangles,first,2);
            }
        }
        int boards=Mathf.CeilToInt((length+2)/.55f);
        float pitch=(length+2)/boards;
        for(int i=0;i<boards;i++)
            Box(new Vector3(0,.1f,(i+.5f)*pitch-1),new Vector3(width,.35f,pitch*.98f),
                new Color32((byte)(149+i%3*9),103,62,255));
        var dark=new Color32(86,57,38,255);
        for(int side=-1;side<=1;side+=2)
        {
            float x=side*width*.48f;
            Box(new Vector3(x,1.3f,length/2),new Vector3(.23f,.22f,length),dark);
            int steps=Mathf.CeilToInt(length/3);
            for(int i=0;i<=steps;i++)
                Box(new Vector3(x,-1.85f,length*i/steps),new Vector3(.34f,6.7f,.34f),dark);
        }
        var mesh=new Mesh();
        if(vertices.Count>65535) mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles,0);
        mesh.RecalculateNormals();
        Submit(mesh,timber);
    }

    public void Dispose()
    {
        foreach(var obj in owned) if(Application.isPlaying) Object.Destroy(obj); else Object.DestroyImmediate(obj);
        owned.Clear();
    }
}

