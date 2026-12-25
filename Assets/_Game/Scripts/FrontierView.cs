using System.Collections.Generic;
using FantasyRTS.Simulation;
using UnityEngine;
using static UnityEngine.PrimitiveType;

public sealed partial class FrontierView
{
    static readonly Color Gold = new Color(1,.63f,.08f);
    static readonly Color Stone = new Color(.41f,.44f,.5f);
    static readonly Color Wood = new Color(.34f,.18f,.09f);
    static readonly Color Mana = new Color(.78f,.24f,1);
    public static Color Team(int p) => p==1 ? new Color(.07f,.56f,1) : new Color(.98f,.15f,.08f);
    public Vector3 Position(ArmyPiece a) => new Vector3(a.x,terrain.Elevation(a.x,a.z)+(a.Air && a.hp>0 ? 16 : 0),a.z);
    readonly Dictionary<Color,Material> materials = new Dictionary<Color,Material>();
    readonly Dictionary<int,Model> models = new Dictionary<int,Model>();
    readonly List<int> expired = new List<int>();
    readonly List<Transform> shots = new List<Transform>();
    readonly Mesh cone, surface;
    readonly Texture2D meadow;
    public Texture2D Fog {get;private set;}
    Material fogMaterial;
    readonly Color32[] veil=new Color32[10000];

    public void UpdateFog(FrontierSight sight,BattleState visible)
    {
        if(!Fog)
        {
            Fog=new Texture2D(100,100,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            fogMaterial=new Material(shader){mainTexture=Fog,renderQueue=3000};
            fogMaterial.SetFloat("_Surface",1);
            fogMaterial.SetFloat("_ZWrite",0);
            fogMaterial.SetFloat("_SrcBlend",(float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            fogMaterial.SetFloat("_DstBlend",(float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            fogMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            var plane=Child(root,"Fog of war");
            plane.localScale=new Vector3(200,1,200);
            plane.localPosition=Vector3.down*.43f;
            plane.gameObject.AddComponent<MeshFilter>().sharedMesh=surface;
            var renderer=plane.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=fogMaterial;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        for(int i=0;i<veil.Length;i++)
            veil[i]=new Color32(9,19,36,sight.cells[i]==2 ? (byte)0 : sight.cells[i]==1 ? (byte)112 : (byte)206);
        // The red channel cuts back crowns near visible units and structures.
        // The minimap uses alpha alone for the fog boundary.
        foreach(var a in visible.pieces)
        {
            if(a.hp<=0 || a.Air) continue;
            int cx=(int)((a.x+100)*.5f),cz=(int)((a.z+100)*.5f);
            int r=a.Building ? 3 : 2;
            for(int z=Mathf.Max(0,cz-r);z<=Mathf.Min(99,cz+r);z++)
            for(int x=Mathf.Max(0,cx-r);x<=Mathf.Min(99,cx+r);x++)
                if((x-cx)*(x-cx)+(z-cz)*(z-cz)<=r*r && veil[z*100+x].a==0)
                    veil[z*100+x].r=255;
        }
        Fog.SetPixels32(veil);
        Fog.Apply();
        foreach(var pair in flames)
            if(pair.Value)
            {
                var p=pair.Value.transform.position;
                pair.Value.SetActive(sight.Visible(p.x,p.z));
            }
    }
    readonly Transform root;
    readonly Shader shader;

    sealed class Model
    {
        public Transform body, left, right, ring, art;
        public FrontierMotion motion;
        public MoreMountains.Feedbacks.MMF_Player impact;
        public int work,hp;
        public float flap;
        public int shot;
        public bool dead;
    }

    Material Paint(Color c)
    {
        if (materials.TryGetValue(c,out var m)) return m;
        m = new Material(shader) {color=c,enableInstancing=true};
        m.SetFloat("_Smoothness",.13f);
        materials.Add(c,m);
        return m;
    }

    static Transform Child(Transform parent,string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent,false);
        return t;
    }

    Transform Part(Transform parent,PrimitiveType type,Color c,float x,float y,float z,float w,float h,float d)
    {
        var part = GameObject.CreatePrimitive(type);
        var collider = part.GetComponent<Collider>();
        collider.enabled=false;
        Object.Destroy(collider);
        var t=part.transform;
        t.SetParent(parent,false);
        t.localPosition=new Vector3(x,y,z);
        t.localScale=new Vector3(w,h,d);
        part.GetComponent<Renderer>().sharedMaterial=Paint(c);
        return t;
    }

    Transform Peak(Transform parent,Color c,float x,float y,float z,float r,float h)
    {
        var t = Child(parent,"Peak");
        t.localPosition=new Vector3(x,y,z);
        t.localScale=new Vector3(r,h,r);
        t.gameObject.AddComponent<MeshFilter>().sharedMesh=cone;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterial=Paint(c);
        return t;
    }

    public FrontierView(Transform parent,FrontierMap map)
    {
        root=Child(parent,"Generated frontier");
        root.position=Vector3.zero;
        var ground=GameObject.Find("Ground").GetComponent<Renderer>();
        library=Resources.Load<FrontierLibrary>("FrontierLibrary");
        if (!library) throw new System.InvalidOperationException("Run Frontier > Refresh art references");
        shader=library.lit;
        terrain=map;
        if(map.landscape!=null)
        {
            ground.enabled=false;
            InitGenerated();
        }
        else
        {
        meadow=Meadow(map);
        ground.sharedMaterial=Paint(Color.white*.99f);
        ground.sharedMaterial.mainTexture=meadow;
        // The development collider is a cube. Give its upper face explicit
        // world-aligned UVs so every scorch mark follows the simulation.
        surface=new Mesh {name="Frontier ground"};
        surface.vertices=new[]{new Vector3(-.5f,.5f,-.5f),new Vector3(-.5f,.5f,.5f),
            new Vector3(.5f,.5f,.5f),new Vector3(.5f,.5f,-.5f)};
        surface.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
        surface.triangles=new[]{0,1,2,0,2,3};
        surface.RecalculateNormals();
        ground.GetComponent<MeshFilter>().sharedMesh=surface;
        }
        effects=new FrontierEffects(library,root);
        var vertices=new Vector3[24];
        int[] triangles=new int[24];
        for (int i=0;i<8;i++)
        {
            vertices[3*i]=Quaternion.Euler(0,45*i,0)*Vector3.forward;
            vertices[3*i+1]=Quaternion.Euler(0,45*(i+1),0)*Vector3.forward;
            vertices[3*i+2]=Vector3.up;
        }
        for (int i=0;i<24;i++) triangles[i]=i;
        cone=new Mesh {vertices=vertices,triangles=triangles};
        cone.RecalculateNormals();
        Part(root,Cube,new Color(.11f,.34f,.45f),0,-1.55f,0,800,.3f,800);
        if(map.landscape==null)
        {
            Part(root,Cube,new Color(.71f,.62f,.42f),0,-.96f,0,203,.6f,203);
            Borders();
        }
        for (int i=0;i<map.sites.Count;i++) Landscape(i,map.sites[i]);
    }

    Model Create(ArmyPiece a)
    {
        var t=Child(root,a.kind+" "+a.id);
        var model=new Model {body=t,dead=a.hp<=0,work=a.work,hp=a.hp};
        t.position=Position(a);
        float diameter=a.Building ? 6 : 2.45f;
        model.ring=Ring(t,diameter*.5f,new Color(.51f,1,.6f));
        model.art=Child(t,"Visual");
        var art=model.art;
        Color dye=Team(a.owner);
        if (model.dead)
        {
            Place(art,"Gravestone_Old_Cross",Vector3.zero,1.4f);
        }
        else if (a.Building)
        {
            Building(art,a.kind,dye);
            model.impact=FrontierEffects.Pulse(art);
        }
        else
        {
            bool dragon=a.kind==Kind.Dragon;
            var pedestal=Ring(t,dragon ? 1.65f : .89f,dye);
            pedestal.localPosition=Vector3.up*.12f;
            if (dragon)
            {
                Part(art,Sphere,dye,0,1,0,2,1.6f,4);
                Part(art,Sphere,dye,0,1.65f,1.8f,1.15f,1.1f,1.7f);
                Peak(art,dye,0,1,-1,.7f,3.4f).Rotate(-82,0,0);
                for (int i=0;i<6;i++) Peak(art,Gold,0,1.56f,1-i*.46f,.23f,.8f);
                foreach (int j in new[]{-1,1})
                {
                    Peak(art,Gold,.38f*j,2,1.6f,.2f,.85f);
                    Part(art,Sphere,Gold,.46f*j,1.87f,2.1f,.19f,.17f,.21f);
                    Part(art,Capsule,dye,.7f*j,.56f,-.5f,.56f,.56f,.54f);
                }
            }
            else Soldier(model,a,dye);
            model.impact=FrontierEffects.Pulse(art);
            if (a.Air)
            {
                model.left=Child(art,"Left wing");
                model.right=Child(art,"Right wing");
                foreach (int j in new[]{-1,1})
                {
                    var wing=j<0 ? model.left : model.right;
                    wing.localPosition=Vector3.up*1.45f;
                    for (int i=0;i<4;i++)
                        Part(wing,Cube,dragon ? dye : Color.white,j*(.9f+i*.65f),0,-i*.18f,.92f,.16f,2.6f-i*.52f);
                }
            }
        }
        return model;
    }

    public void Render(BattleState state,HashSet<int> selection,int player)
    {
        if(terrain.landscape!=null) RenderGenerated(state);
        else LandscapeUpdate(state);
        Plans(state.Find(player));
        expired.Clear();
        foreach (var pair in models)
        {
            var unit=state.Find(pair.Key);
            if (unit==null || pair.Value.dead!=(unit.hp<=0))
            {
                Object.Destroy(pair.Value.body.gameObject);
                expired.Add(pair.Key);
            }
        }
        foreach (int id in expired) models.Remove(id);
        foreach (var a in state.pieces)
        {
            if (a.Building && a.hp<=0) continue;
            if (!models.TryGetValue(a.id,out var model)) models[a.id]=model=Create(a);
            var t=model.body;
            Vector3 dest=Position(a);
            if (model.left)
            {
                float wave=Mathf.Sin(Time.time*5+a.id);
                if (wave<-.75f && model.flap>=-.75f) effects.Wings(dest);
                model.flap=wave;
                dest.y+=wave*.35f;
                model.left.localRotation=Quaternion.Euler(0,0,25*wave);
                model.right.localRotation=Quaternion.Euler(0,0,-25*wave);
            }
            Vector3 direction=dest-t.position;
            direction.y=0;
            if (direction.sqrMagnitude>.001f) t.forward=direction;
            t.position=Vector3.Lerp(t.position,dest,1-Mathf.Exp(-16*Time.deltaTime));
            model.ring.gameObject.SetActive(selection.Contains(a.id));
            if (a.Building) t.localScale=new Vector3(1,1-.8f*a.work/60f,1);
            if (model.hp>a.hp && a.hp>0 && model.impact)
            {
                model.impact.PlayFeedbacks();
                effects.Hit(dest+Vector3.up*1.35f);
            }
            if (model.work>0 && a.work==0 && a.Building)
            {
                model.impact.PlayFeedbacks();
                effects.Built(dest);
            }
            model.work=a.work;
            model.hp=a.hp;
            model.motion?.Animate(direction.sqrMagnitude>.018f,a.shot!=0 && state.tick-a.shot<13);
            if (a.shot==model.shot || a.hp<=0) continue;
            model.shot=a.shot;
            var target=state.Find(a.victim);
            if (target==null) continue;
            Vector3 aim=Position(target)-dest;
            aim.y=0;
            if (aim.sqrMagnitude>.001f) t.forward=aim;
            effects.Strike(dest+Vector3.up*1.5f,Position(target)+Vector3.up,a.kind);
            if (a.kind==Kind.Human || a.kind==Kind.Orc || a.Air==target.Air &&
                (a.kind==Kind.Hero || a.kind==Kind.Valkyrie)) continue;
            var color=a.kind==Kind.Mage || a.kind==Kind.Reaver ? Mana : a.kind==Kind.Dragon ? Gold : Color.white;
            var bolt=Part(root,Sphere,color,0,0,0,.36f,.36f,.9f);
            bolt.position=dest+Vector3.up*1.65f;
            bolt.LookAt(Position(target)+Vector3.up);
            shots.Add(bolt);
            Object.Destroy(bolt.gameObject,Vector3.Distance(bolt.position,Position(target)+Vector3.up)/36+.01f);
        }
        for (int i=shots.Count-1;i>=0;i--)
            if (shots[i]) shots[i].Translate(Vector3.forward*36*Time.deltaTime);
            else shots.RemoveAt(i);
    }

    public void Dispose()
    {
        effects.Dispose();
        liveGeometry?.Dispose();
        liveFoliage?.Dispose();
        if(burnMask) Object.Destroy(burnMask);
        foreach (var m in converted.Values) Object.Destroy(m);
        foreach (var m in ghosts) if (m) Object.Destroy(m);
        Object.Destroy(meadow);
        if(Fog) Object.Destroy(Fog);
        if(fogMaterial) Object.Destroy(fogMaterial);
        Object.Destroy(surface);
        Object.Destroy(cone);
        foreach (var m in materials.Values) Object.Destroy(m);
    }
}
