using System.Collections.Generic;
using FantasyRTS.Simulation;
using UnityEngine;
using static UnityEngine.PrimitiveType;

public sealed partial class FrontierView
{
    readonly FrontierLibrary library;
    readonly FrontierEffects effects;
    readonly Dictionary<Material,Material> converted=new Dictionary<Material,Material>();
    readonly Material[] ghosts=new Material[3];
    readonly List<Transform> plans=new List<Transform>();
    Transform preview;
    Kind previewKind;
    int previewColor=-1;
    string planKey="";

    // Copy built-in palette materials to URP without modifying imported packs.
    Material Convert(Material source)
    {
        if (!source) return Paint(Stone);
        if (converted.TryGetValue(source,out var value)) return value;
        var m=new Material(shader) {enableInstancing=true};
        m.SetFloat("_Smoothness",.13f);
        if (source.HasProperty("_BaseMap")) m.mainTexture=source.GetTexture("_BaseMap");
        else if (source.HasProperty("_MainTex")) m.mainTexture=source.GetTexture("_MainTex");
        if (source.HasProperty("_BaseColor")) m.color=source.GetColor("_BaseColor");
        else if (source.HasProperty("_Color")) m.color=source.GetColor("_Color");
        if (source.IsKeywordEnabled("_ALPHATEST_ON"))
        {
            m.SetFloat("_AlphaClip",1);
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue=2450;
        }
        converted.Add(source,m);
        return m;
    }

    Transform Place(Transform parent,string name,Vector3 position,float size,float yaw=0,bool width=false)
    {
        var item=Object.Instantiate(library.Model(name),parent,false);
        var t=item.transform;
        t.localPosition=Vector3.zero;
        t.localRotation=Quaternion.Euler(0,yaw,0);
        foreach (var c in item.GetComponentsInChildren<Collider>()) c.enabled=false;
        foreach (var l in item.GetComponentsInChildren<Light>()) l.enabled=false;
        foreach (var p in item.GetComponentsInChildren<ParticleSystem>()) p.gameObject.SetActive(false);
        foreach (var rb in item.GetComponentsInChildren<Rigidbody>()) rb.isKinematic=true;
        var bounds=new Bounds();
        bool first=true;
        foreach (var r in item.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            var materials=r.sharedMaterials;
            for (int i=0;i<materials.Length;i++) materials[i]=Convert(materials[i]);
            r.sharedMaterials=materials;
            if (first) { bounds=r.bounds; first=false; }
            else bounds.Encapsulate(r.bounds);
        }
        float extent=width ? Mathf.Max(bounds.size.x,bounds.size.z) : bounds.size.y;
        if (first || extent<.001f) { t.localPosition=position; return t; }
        var center=bounds.center;
        center.y=bounds.min.y;
        Vector3 offset=parent.InverseTransformPoint(center);
        float scale=size/extent;
        t.localScale*=scale;
        t.localPosition=position-offset*scale;
        return t;
    }

    Transform Ring(Transform parent,float radius,Color color)
    {
        var ring=Child(parent,"Selection");
        var line=ring.gameObject.AddComponent<LineRenderer>();
        line.sharedMaterial=Paint(color);
        line.useWorldSpace=false;
        line.loop=true;
        line.positionCount=48;
        line.widthMultiplier=.13f;
        for (int i=0;i<48;i++) line.SetPosition(i,Quaternion.Euler(0,i*7.5f,0)*Vector3.forward*radius);
        ring.localPosition=Vector3.up*.16f;
        return ring;
    }

    static readonly string[] Soldiers={
        null,"Man_Soldier_Fullplate_Fantasy_A","Man_Soldier_Houndskull_B","Man_Blacksmith_A",
        "Man_Soldier_Ranger_Fantasy_A","Man_Alchemist_A","Man_Alchemist_C",null,"Woman_Soldier_Fullplate_Fantasy"};
    static readonly string[] Weapons={
        null,"Sword_Long_Fantasy","Sword_Long_Fantasy","Axe_Throwing","Bow_Long_Fantasy",
        "Staff_Epic","Staff_Basic",null,"Sword_Long_Fantasy"};

    void Soldier(Model model,ArmyPiece a,Color dye)
    {
        bool hero=a.kind==Kind.Hero;
        bool orc=a.kind==Kind.Orc;
        float height=hero ? 3.65f : orc ? 3.1f : 2.45f;
        var body=Place(model.art,Soldiers[(int)a.kind],Vector3.zero,height);
        if (orc)
        {
            body.localScale=Vector3.Scale(body.localScale,new Vector3(1.32f,1,1.22f));
            foreach (var r in body.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var props=new MaterialPropertyBlock();
                props.SetColor("_BaseColor",new Color(.44f,.98f,.38f));
                r.SetPropertyBlock(props);
            }
        }
        var animator=body.GetComponentInChildren<Animator>();
        if (animator && animator.isHuman)
        {
            model.motion=body.gameObject.AddComponent<FrontierMotion>();
            model.motion.Setup(animator,library.motion);
        }
        Transform Bone(string name) => System.Array.Find(body.GetComponentsInChildren<Transform>(),b=>b.name==name);
        var hand=Bone("RightHand");
        if (hand)
        {
            var weapon=Place(root,Weapons[(int)a.kind],Vector3.zero,height*.76f);
            weapon.SetParent(hand,true);
            weapon.localRotation=Quaternion.Euler(0,0,90);
            weapon.localPosition=-(weapon.localRotation*Vector3.up)*(.18f*height/hand.lossyScale.x);
        }
        var head=Bone("Head");
        if (head)
        {
            var crest=Child(model.art,"Crest");
            crest.localPosition=Vector3.up*height;
            Part(crest,Cylinder,dye,0,0,0,height*.22f,.095f,height*.22f);
            if (hero)
            {
                for (int i=0;i<6;i++)
                    Peak(crest,Gold,Mathf.Sin(i*Mathf.PI/3)*.33f,0,Mathf.Cos(i*Mathf.PI/3)*.33f,.125f,.38f);
            }
            if (orc) foreach (int side in new[]{-1,1})
                Peak(crest,Color.white,side*.37f,-.1f,0,.13f,.54f).Rotate(0,0,-38*side);
            crest.SetParent(head,true);
        }
    }

    static readonly string[] Buildings={
        "Building_House_A_Fantasy","Tower_Fantasy","House_Tower_Big_Fantasy","Scaffolding_A_Fantasy",
        "Statue_Angel_Standing_Bowl_Fantasy","Building_House_B_Fantasy","House_Village_A_Fantasy","Building_Apothecary_Fantasy"};

    void Building(Transform parent,Kind k,Color dye)
    {
        Part(parent,Cylinder,Stone,0,.08f,0,5.4f,.12f,5.4f);
        Place(parent,Buildings[(int)k-(int)Kind.Barracks],Vector3.up*.15f,k==Kind.Shrine ? 4.1f : 5.3f,180,true);
        if (k==Kind.Mine) Place(parent,"Cart_Wooden_Small_Fantasy",new Vector3(1.4f,.1f,-1.7f),1.6f,30,true);
        if (k==Kind.Treasury) Place(parent,"Chest_Wooden_Round_Big_Fantasy",new Vector3(1,.1f,-2),1.6f,0,true);
        if (k==Kind.Reservoir || k==Kind.Shrine || k==Kind.Converter)
            Part(parent,Sphere,Mana,-1.65f,1.45f,-2,.84f,.84f,.84f);
        Part(parent,Cylinder,Wood,2,2,-2,.13f,2,.13f);
        Part(parent,Cube,dye,2.56f,3.54f,-2,1.1f,.75f,.08f);
        Peak(parent,Gold,2,4,-2,.14f,.38f);
    }

    void Ghost(Transform t,int index)
    {
        if (!ghosts[index])
        {
            Color tint=index==0 ? new Color(.2f,1,.4f,.61f) :
                index==1 ? new Color(1,.11f,.06f,.7f) : new Color(.18f,.76f,1,.43f);
            var m=new Material(shader) {color=tint};
            m.SetFloat("_Surface",1);
            m.SetFloat("_SrcBlend",5);
            m.SetFloat("_DstBlend",10);
            m.SetFloat("_ZWrite",0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue=3000;
            ghosts[index]=m;
        }
        foreach (var r in t.GetComponentsInChildren<Renderer>())
        {
            r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            var slots=r.sharedMaterials;
            for (int j=0;j<slots.Length;j++) slots[j]=ghosts[index];
            r.sharedMaterials=slots;
        }
    }

    public void HidePreview()
    {
        if (preview) preview.gameObject.SetActive(false);
    }

    public void Preview(Kind kind,Vector3 point,bool valid)
    {
        if (!preview || previewKind!=kind)
        {
            if (preview) Object.Destroy(preview.gameObject);
            preview=Child(root,"Placement");
            Building(preview,kind,Gold);
            Ring(preview,3,Gold);
            previewKind=kind;
            previewColor=-1;
        }
        preview.gameObject.SetActive(true);
        preview.position=point;
        int color=valid ? 0 : 1;
        if (color!=previewColor) { Ghost(preview,color); previewColor=color; }
    }

    void Plans(ArmyPiece hero)
    {
        string key=hero==null ? "" : string.Join("|",hero.builds.ConvertAll(p=>$"{p.kind}/{p.x}/{p.z}/{p.siteId}"));
        if (key==planKey) return;
        planKey=key;
        foreach (var t in plans) Object.Destroy(t.gameObject);
        plans.Clear();
        if (hero==null) return;
        foreach (var p in hero.builds)
        {
            if (p.siteId!=0) continue;
            var t=Child(root,"Reserved site");
            Building(t,p.kind,Gold);
            Ghost(t,2);
            t.position=new Vector3(p.x,terrain.Elevation(p.x,p.z),p.z);
            plans.Add(t);
        }
    }
}
