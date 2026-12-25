using FantasyRTS.Simulation;
using MoreMountains.Feedbacks;
using UnityEngine;

public sealed class FrontierEffects
{
    readonly Transform root;
    readonly FrontierLibrary library;
    readonly Material particles;
    readonly Texture2D glow;
    readonly AudioSource[] voices=new AudioSource[18];
    readonly Camera camera;
    float nextFlap,nextImpact;

    public FrontierEffects(FrontierLibrary art,Transform parent)
    {
        root=parent;
        library=art;
        camera=Camera.main;
        glow=new Texture2D(32,32,TextureFormat.RGBA32,false);
        for (int y=0;y<32;y++)
        for (int x=0;x<32;x++)
        {
            float alpha=Mathf.Clamp01(1-new Vector2(x-15.5f,y-15.5f).magnitude/16);
            glow.SetPixel(x,y,new Color(1,1,1,alpha*alpha));
        }
        glow.Apply();
        particles=new Material(art.particles) {mainTexture=glow,renderQueue=3000};
        particles.SetFloat("_Surface",1);
        particles.SetFloat("_SrcBlend",5);
        particles.SetFloat("_DstBlend",10);
        particles.SetFloat("_ZWrite",0);
        particles.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        for (int i=0;i<voices.Length;i++) voices[i]=Source(root);
        var ambience=Source(root);
        ambience.clip=art.Sound("FeelBarbariansAmbient");
        ambience.volume=.075f;
        ambience.spatialBlend=0;
        ambience.loop=true;
        ambience.Play();
    }

    static AudioSource Source(Transform parent)
    {
        var t=new GameObject("Frontier sound").transform;
        t.SetParent(parent,false);
        var source=t.gameObject.AddComponent<AudioSource>();
        source.playOnAwake=false;
        source.spatialBlend=.82f;
        source.rolloffMode=AudioRolloffMode.Linear;
        source.minDistance=24;
        source.maxDistance=125;
        source.dopplerLevel=0;
        return source;
    }

    void Play(string key,Vector3 position,float volume,float pitch=1)
    {
        if ((camera.transform.position-position).sqrMagnitude>18000) return;
        foreach (var voice in voices)
        {
            if (voice.isPlaying) continue;
            voice.transform.position=position;
            voice.pitch=pitch*Random.Range(.92f,1.08f);
            voice.volume=volume;
            voice.clip=library.Sound(key);
            voice.Play();
            return;
        }
    }

    public static MMF_Player Pulse(Transform target)
    {
        var player=target.gameObject.AddComponent<MMF_Player>();
        player.AddFeedback(new MMF_Scale {AnimateScaleTarget=target,AnimateScaleDuration=.19f,
            RemapCurveZero=1,RemapCurveOne=1.075f});
        player.Initialization();
        return player;
    }

    ParticleSystem Plume(Transform parent,Vector3 position,Color color,float size,float lifetime,float speed,int count,bool looping=false)
    {
        var obj=new GameObject("Motes");
        obj.transform.SetParent(parent,false);
        obj.transform.position=position;
        var ps=obj.AddComponent<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main=ps.main;
        main.loop=looping;
        main.duration=1;
        main.startSize=new ParticleSystem.MinMaxCurve(size*.42f,size);
        main.startSpeed=speed;
        main.startLifetime=new ParticleSystem.MinMaxCurve(lifetime*.52f,lifetime);
        main.startColor=color;
        main.simulationSpace=ParticleSystemSimulationSpace.World;
        main.gravityModifier=looping ? -.18f : .45f;
        var shape=ps.shape;
        shape.shapeType=ParticleSystemShapeType.Sphere;
        shape.radius=looping ? 1.24f : .29f;
        var fade=ps.colorOverLifetime;
        fade.enabled=true;
        var gradient=new Gradient();
        gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
            new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(0,1)});
        fade.color=gradient;
        var emission=ps.emission;
        emission.enabled=looping;
        if (looping)
        {
            emission.rateOverTime=count;
            var wind=ps.velocityOverLifetime;
            wind.enabled=true;
            wind.space=ParticleSystemSimulationSpace.World;
            wind.x=1.85f;
            wind.y=1.6f;
        }
        ps.GetComponent<ParticleSystemRenderer>().sharedMaterial=particles;
        ps.Play();
        if (!looping)
        {
            ps.Emit(count);
            Object.Destroy(obj,lifetime+.15f);
        }
        return ps;
    }

    public GameObject Fire(Vector3 center,float radius)
    {
        var t=new GameObject("Brush fire").transform;
        t.SetParent(root,false);
        t.position=center;
        for (int i=0;i<8;i++)
        {
            var point=center+new Vector3(Mathf.Sin(i*2.4f),0,Mathf.Cos(i*2.4f))*radius*Mathf.Sqrt(i/8f);
            var fx=Object.Instantiate(library.Model("Fx_Fire"),point,Quaternion.identity,t);
            fx.transform.localScale*=2f;
            foreach (var r in fx.GetComponentsInChildren<ParticleSystemRenderer>()) r.sharedMaterial=particles;
            Plume(t,point+Vector3.up*.6f,new Color(1,.27f,.045f),4,1.2f,.9f,22,true);
            Plume(t,point+Vector3.up*2,new Color(.16f,.14f,.12f,.83f),6,3,.85f,7,true);
            Plume(t,point,new Color(1,.74f,.2f),.41f,2,2,10,true);
        }
        var light=t.gameObject.AddComponent<Light>();
        light.color=new Color(1,.32f,.06f);
        light.range=radius*2.4f;
        light.intensity=8;
        t.position+=Vector3.up*.18f;
        var loop=Source(t);
        loop.loop=true;
        loop.clip=library.Sound("Fireplace1");
        loop.volume=.48f;
        loop.Play();
        return t.gameObject;
    }

    public void Wings(Vector3 point)
    {
        var v=camera.WorldToViewportPoint(point);
        if (Time.time<nextFlap || v.z<0 || v.x<0 || v.x>1 || v.y<0 || v.y>1) return;
        nextFlap=Time.time+.26f;
        Play("FeelDuckWoosh",point,.2f,.68f);
        Plume(root,point,new Color(.82f,.91f,1,.48f),1.2f,.65f,3,14);
    }

    public void Hit(Vector3 point)
    {
        Plume(root,point,new Color(1,.77f,.28f),.69f,.5f,6,26);
        if (Time.time<nextImpact) return;
        nextImpact=Time.time+.09f;
        Play("ImpactMetal1",point,.32f);
    }

    public void Built(Vector3 point)
    {
        Play("Wood1",point,.48f);
        Plume(root,point+Vector3.up,new Color(.8f,.67f,.42f),2.6f,1,4,36);
    }

    public void Strike(Vector3 from,Vector3 to,Kind unit)
    {
        bool magical=unit==Kind.Dragon || unit==Kind.Mage || unit==Kind.Reaver;
        if (magical)
        {
            Play("FeelBarbarianThunder",to,.19f,1.4f);
            Plume(root,to,unit==Kind.Dragon ? new Color(1,.26f,.03f) : new Color(.8f,.41f,1),2,.72f,4,42);
        }
        else Play(unit==Kind.Archer ? "BowRelease1" : "FeelBarbariansAttack1",from,.23f);
    }

    public void Dispose()
    {
        Object.Destroy(glow);
        Object.Destroy(particles);
    }
}
