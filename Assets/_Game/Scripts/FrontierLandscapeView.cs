using FantasyRTS.Simulation;
using UnityEngine;

public sealed partial class FrontierView
{
    LandscapeGeometry liveGeometry;
    LandscapeFoliage liveFoliage;
    Texture2D burnMask;
    readonly Plane[] livePlanes=new Plane[6];
    readonly Color32[] burnPixels=new Color32[10000];
    int lastBurnTick=-1;

    void InitGenerated()
    {
        Fog=new Texture2D(100,100,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
        var land=terrain.landscape;
        liveGeometry=new LandscapeGeometry(land);
        liveGeometry.Build();
        liveGeometry.Attach(root,Fog);
        liveFoliage=new LandscapeFoliage(land,Fog);
        burnMask=new Texture2D(100,100,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
        burnMask.SetPixels32(burnPixels);
        burnMask.Apply(false);
        var scale=new Vector4(.005f,.005f,0,0);
        liveGeometry.SetBurn(burnMask,scale);
        liveFoliage.SetBurn(burnMask,scale);
    }

    void RenderGenerated(BattleState state)
    {
        var camera=Camera.main;
        if(!camera) return;
        GeometryUtility.CalculateFrustumPlanes(camera,livePlanes);
        if(lastBurnTick!=state.tick)
        {
            lastBurnTick=state.tick;
            bool changed=false;
            foreach(int packed in state.burnCells)
            {
                int i=packed>>8,age=packed&255;
                var pixel=age==BattlefieldFire.Ash ? new Color32(0,255,0,255) :
                    new Color32((byte)(age*255/BattlefieldFire.BurnSteps),0,0,255);
                if(burnPixels[i].r==pixel.r && burnPixels[i].g==pixel.g) continue;
                burnPixels[i]=pixel;
                changed=true;
            }
            if(changed)
            {
                burnMask.SetPixels32(burnPixels);
                burnMask.Apply(false);
            }
        }
        liveFoliage.Draw(null,livePlanes,camera.transform.position.y>LandscapeFoliage.DetailHeight);
        if(state.burnCells.Count>0)
            liveFoliage.DrawFire(null,terrain.fire,terrain.landscape,Time.time,state.burnCells);
    }
}
