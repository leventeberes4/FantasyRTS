using FantasyRTS.Simulation;
using System.Collections.Generic;
using UnityEngine;

using UnityEngine.Rendering;

public sealed class LandscapeFoliage : System.IDisposable
{
    static readonly string[] Colors={"46572D","617238","8D9A39","865C99","704D38","B19B58","6BD9F4","B5DACD","778135",
        "698638","AD78CB","939746","B57842","895392","50528D"};
    public const float DetailHeight=85f, DetailSize=130f;
    readonly List<Object> owned=new List<Object>();
    readonly List<Batch>[] groups=new List<Batch>[Colors.Length];
    readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
    readonly Dictionary<(Mesh,int),List<Batch>> details=new Dictionary<(Mesh,int),List<Batch>>();
    readonly Mesh evergreen,broadleaf,magicWide,magicTall,quad;
    readonly LandscapeAssets assets=LandscapeAssets.Load();
    readonly Material bark,halo,flame,stem,stalk,birch;

    sealed class Batch
    {
        public readonly List<Matrix4x4> near=new List<Matrix4x4>();
        public readonly List<Matrix4x4> far=new List<Matrix4x4>();
        public readonly List<Bounds> plants=new List<Bounds>();
        public Bounds bounds;
        public Mesh model,proxy;
        public Material tint;
        public Flora kind;
    }

    Material Surface(string hex,int layer)
    {
        string key=hex+layer;
        if(materials.TryGetValue(key,out var existing)) return existing;
        var mat=new Material(assets.foliage){enableInstancing=true,hideFlags=HideFlags.HideAndDontSave};
        ColorUtility.TryParseHtmlString("#"+hex,out var color);
        mat.SetColor("_Tint",QualitySettings.activeColorSpace==ColorSpace.Linear ? color.linear : color);
        mat.SetFloat("_Layer",layer);
        if(layer>=2)
        {
            mat.SetFloat("_Src",(float)BlendMode.SrcAlpha);
            mat.SetFloat("_Dst",(float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_Write",0);
            mat.renderQueue=3000;
        }
        owned.Add(mat);
        materials.Add(key,mat);
        return mat;
    }

    // Unit-height faceted crowns for the strategic camera.
    Mesh Crown(bool wide,bool magic=false)
    {
        var points=new List<Vector3>();
        var triangles=new List<int>();
        // A handful of offset lobes preserve the crown breaks at map scale.
        void Lobe(Vector3 center,float radius,float height,int sides,float phase)
        {
            Vector3 Rim(int i)
            {
                float a=(i%sides)*Mathf.PI*2/sides+phase;
                float r=radius*(.91f+.09f*Mathf.Cos(3*a));
                return center+new Vector3(Mathf.Cos(a)*r,.16f*height*Mathf.Sin(2*a),Mathf.Sin(a)*r);
            }
            for(int i=0;i<sides;i++)
            {
                int v=points.Count;
                points.Add(Rim(i+1));
                points.Add(Rim(i));
                points.Add(center+Vector3.up*height);
                points.Add(center-Vector3.up*height*.52f);
                triangles.AddRange(new[]{v,v+1,v+2,v+1,v,v+3});
            }
        }
        if(wide)
        {
            for(int j=0;j<4;j++)
            {
                float a=j*2.4f;
                Lobe(new Vector3(.27f*Mathf.Cos(a),.52f+.065f*j,.27f*Mathf.Sin(a)),
                    .34f,magic ? .17f : .23f,5,a);
            }
            Lobe(new Vector3(.025f,.79f,-.04f),.31f,.21f,6,.22f);
        }
        else
        {
            for(int j=0;j<4;j++)
            {
                float a=j*2.4f;
                Lobe(new Vector3(.033f*Mathf.Cos(a),.225f+.18f*j,.033f*Mathf.Sin(a)),
                    .206f-.032f*j,magic ? .235f : .33f-.03f*j,6,a);
            }
        }
        var mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave};
        mesh.SetVertices(points);
        mesh.SetTriangles(triangles,0);
        mesh.RecalculateNormals();
        owned.Add(mesh);
        return mesh;
    }

    public LandscapeFoliage(BattlefieldLandscape land,Texture2D sight=null)
    {
        bark=Surface("553829",0);
        bark.SetFloat("_Wood",1);
        birch=Surface("B0A894",0);
        birch.SetFloat("_Wood",1);
        stem=Surface("687638",0);
        foreach(var wood in new[]{bark,birch}) wood.SetFloat("_Flex",.032f);
        stem.SetFloat("_Flex",.16f);
        stalk=Surface("AF9A77",0);
        halo=Surface("53C8ED",3);
        flame=Surface("FFFFFF",4);
        evergreen=Crown(false);
        broadleaf=Crown(true);
        magicWide=Crown(true,true);
        magicTall=Crown(false,true);
        quad=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var catalog=assets.Classify();
        catalog.Add(Flora.Mist,new List<Mesh>{quad});
        var batches=new Dictionary<(int,int,int,int),Batch>();
        int unit=land.map.settings.sampleMetres;
        foreach(var p in BattlefieldVegetation.Generate(land))
        {
            int k=(int)p.kind;
            float x=p.x/unit,z=p.z/unit;
            bool magic=BattlefieldVegetation.MagicalTree(p.kind);
            int cx=(int)p.x/48,cz=(int)p.z/48;
            // Pick by position, independent of the yaw and enchanted tint.
            uint hash=unchecked((uint)((int)(p.x*100)*73856093 ^ (int)(p.z*100)*19349663 ^ land.map.settings.seed));
            var models=catalog[p.kind];
            int choice=(int)(hash%(uint)models.Count);
            var key=(cx,cz,k,choice);
            if(!batches.TryGetValue(key,out var batch))
            {
                Mesh proxy=magic ? (p.kind==Flora.Spire ? magicTall : magicWide)
                    : k<2 ? evergreen : p.kind==Flora.Oak ? broadleaf : null;
                batch=new Batch{
                    kind=p.kind,model=models[choice],proxy=proxy,
                    tint=Surface(Colors[k],k==7 ? 2 : k==6 ? 1 : 0)};
                batches.Add(key,batch);
                if(batch.proxy) batch.tint.SetFloat("_Flex",.032f);
                else if(p.kind==Flora.Reeds || p.kind==Flora.Flowers || p.kind==Flora.Grass ||
                        p.kind==Flora.Fern || p.kind==Flora.Shrub)
                    batch.tint.SetFloat("_Flex",.16f);
                if(batch.proxy) batch.tint.SetFloat("_CanopyHeight",k==0 ? 12 : k==1 ? 10 :
                    p.kind==Flora.Ancient ? 14 : p.kind==Flora.Spire ? 11 : 7);
                if(magic)
                {
                    batch.tint.SetFloat("_Enchanted",p.kind==Flora.Spire ? 1 : 2);
                }
                var detailKey=(batch.model,k);
                if(!details.TryGetValue(detailKey,out var detail)) details.Add(detailKey,detail=new List<Batch>());
                detail.Add(batch);
                (groups[k]??=new List<Batch>()).Add(batch);
            }
            float H(int u,int v)=>land.height[Mathf.Min(land.map.depth-1,v)*land.map.width+Mathf.Min(land.map.width-1,u)]*.01f;
            int a=(int)x,b=(int)z;
            float y=Mathf.Lerp(Mathf.Lerp(H(a,b),H(a+1,b),x-a),Mathf.Lerp(H(a,b+1),H(a+1,b+1),x-a),z-b);
            Vector3 at=new Vector3(p.x,y+(k==7 ? 1.4f : -Mathf.Min(.12f,p.height*.07f)),p.z);
            var rot=Quaternion.Euler(0,p.angle,0);
            if(sight)
            {
                at=new Vector3(p.z-100,at.y,100-p.x);
                rot=Quaternion.Euler(0,p.angle+90,0);
            }
            var bounds=batch.model.bounds;
            float scale=p.height/bounds.size.y;
            // Enclose the rotated detail mesh and its strategic crown. Mist
            // and glow billboards can rotate out of the model's local plane.
            float radius=new Vector2(Mathf.Abs(bounds.center.x)+bounds.extents.x,
                Mathf.Abs(bounds.center.z)+bounds.extents.z).magnitude*scale;
            if(batch.proxy) radius=Mathf.Max(radius,p.height*.62f);
            radius+=p.height*(batch.proxy ? .04f : .19f);
            var envelope=new Bounds(at+Vector3.up*(p.height*.5f),new Vector3(radius*2,p.height,radius*2));
            if(k==6 || k==7) envelope=new Bounds(at,Vector3.one*(k==6 ? 6*p.height : 2*p.height));
            batch.plants.Add(envelope);
            if(batch.near.Count==0) batch.bounds=envelope;
            else batch.bounds.Encapsulate(envelope);
            batch.near.Add(Matrix4x4.TRS(at-Vector3.up*bounds.min.y*scale,rot,Vector3.one*scale));
            if(k==7) batch.near[batch.near.Count-1]=Matrix4x4.TRS(at,rot,Vector3.one*p.height);
            if(batch.proxy || k==6) batch.far.Add(Matrix4x4.TRS(at+(k==6 ? Vector3.up*1.6f : Vector3.zero),rot,Vector3.one*p.height*(k==6 ? 3 : 1)));
        }
        if(sight) foreach(var mat in materials.Values)
        {
            mat.SetFloat("_Live",1);
            mat.SetTexture("_Sight",sight);
        }
    }

    readonly Matrix4x4[] scratch=new Matrix4x4[1023];
    public int DrawCalls { get; private set; }
    public int Instances { get; private set; }
    public long Triangles { get; private set; }
    public void Draw(CommandBuffer commands,Plane[] planes,bool far,float previewTime=0)
    {
        if(commands!=null)
            foreach(var mat in materials.Values) mat.SetFloat("_PreviewTime",previewTime);
        DrawCalls=0;
        Instances=0;
        Triangles=0;
        foreach(var group in details.Values)
        {
            var b=group[0];
            if(far && b.kind!=Flora.Snag && b.kind!=Flora.Mist) continue;
            DrawVisible(commands,planes,group,b.model,b.tint,false,!far);
        }
        // All near variants of a role share the same strategic crown.
        if(far) foreach(var group in groups)
        {
            if(group==null) continue;
            var b=group[0];
            if(b.proxy) DrawVisible(commands,planes,group,b.proxy,b.tint,true);
        }
        var glows=groups[(int)Flora.Glow];
        if(glows!=null) DrawVisible(commands,planes,glows,quad,halo,true);
    }

    void DrawVisible(CommandBuffer commands,Plane[] planes,List<Batch> group,Mesh mesh,Material mat,bool simplified,bool detail=false)
    {
        int count=0;
        int parts=mesh.subMeshCount;
        var role=group[0].kind;
        Material first=mat;
        if(parts==2)
        {
            if(role==Flora.Reeds || role==Flora.Flowers) first=stem;
            else if(role==Flora.Glow || role==Flora.Mushroom) first=stalk;
            else first=role==Flora.Oak && mesh.name.Contains("Birch") ? birch : bark;
        }
        void Flush()
        {
            for(int sub=0;sub<parts;sub++)
            {
                Triangles+=(long)count*mesh.GetIndexCount(sub)/3;
                var material=sub==0 ? first : mat;
                if(commands!=null) commands.DrawMeshInstanced(mesh,sub,material,0,scratch,count);
                else Graphics.RenderMeshInstanced(new RenderParams(material){
                    shadowCastingMode=ShadowCastingMode.Off,lightProbeUsage=LightProbeUsage.Off
                },mesh,sub,scratch,count);
            }
            DrawCalls+=parts;
            Instances+=count;
            count=0;
        }
        foreach(var b in group)
        {
            if(!GeometryUtility.TestPlanesAABB(planes,b.bounds)) continue;
            var data=simplified ? b.far : b.near;
            if(detail)
            {
                for(int i=0;i<data.Count;i++)
                {
                    if(!GeometryUtility.TestPlanesAABB(planes,b.plants[i])) continue;
                    if(count==scratch.Length) Flush();
                    scratch[count++]=data[i];
                }
                continue;
            }
            if(count+data.Count>scratch.Length) Flush();
            data.CopyTo(scratch,count);
            count+=data.Count;
        }
        if(count>0) Flush();
    }

    public void SetBurn(Texture2D mask,Vector4 scale)
    {
        foreach(var mat in materials.Values)
        {
            mat.SetTexture("_Burn",mask);
            mat.SetVector("_BurnScale",scale);
        }
    }

    public void DrawFire(CommandBuffer commands,BattlefieldFire fire,BattlefieldLandscape terrain,float time,
        IReadOnlyList<int> visible=null)
    {
        flame.SetFloat("_FireTime",time);
        int count=0;
        void Flush()
        {
            if(commands!=null) commands.DrawMeshInstanced(quad,0,flame,0,scratch,count);
            else Graphics.RenderMeshInstanced(new RenderParams(flame){shadowCastingMode=ShadowCastingMode.Off},quad,0,scratch,count);
        }
        var cells=visible??fire.Active;
        for(int n=0;n<cells.Count;n++)
        {
            int i=visible==null ? cells[n] : cells[n]>>8;
            int age=visible==null ? fire.age[i] : cells[n]&255;
            if(age==BattlefieldFire.Ash) continue;
            uint hash=unchecked((uint)(i+terrain.map.settings.seed)*2654435761u);
            hash^=hash>>16;
            float x=(i%fire.width+.05f+.9f*(hash&255)/255f)*fire.metres;
            float z=(i/fire.width+.05f+.9f*((hash>>8)&255)/255f)*fire.metres;
            int sample=terrain.Sample(new System.Numerics.Vector2(x,z)/terrain.map.settings.sampleMetres);
            float scale=Mathf.Max(6,fire.metres*2)*(1.16f-.034f*age)*(.65f+.7f*(hash>>24)/255f);
            var p=new Vector3(x,terrain.height[sample]*.01f+scale*.42f,z);
            if(visible!=null) p=new Vector3(z-100,p.y,100-x);
            scratch[count++]=Matrix4x4.TRS(p,Quaternion.identity,Vector3.one*scale);
            if(count<scratch.Length) continue;
            Flush();
            count=0;
        }
        if(count>0) Flush();
    }

    public void Dispose()
    {
        foreach(var obj in owned) if(Application.isPlaying) Object.Destroy(obj); else Object.DestroyImmediate(obj);
    }
}

