using FantasyRTS.Simulation;
using UnityEditor;
using UnityEngine;

public sealed partial class LandscapePreview
{
    BattlefieldFire fire;
    BattlefieldNavigation nav;
    Texture2D burn;
    bool paused;
    float fireTime;
    double lastUpdate;
    int steps;

    void InitFire()
    {
        paused=false;
        steps=0;
        fireTime=0;
        EditorApplication.update+=AnimateFire;
    }

    void DisposeFire()
    {
        EditorApplication.update-=AnimateFire;
        if(burn) DestroyImmediate(burn);
        fire=null;
        nav=null;
    }

    void UploadFire()
    {
        if(!burn)
        {
            burn=new Texture2D(fire.width,fire.depth,TextureFormat.RGBA32,false,true)
                {hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            burn.SetPixels32(new Color32[fire.age.Length]);
            var scale=new Vector4(1f/land.map.settings.widthMetres,1f/land.map.settings.depthMetres,0,0);
            geometry.SetBurn(burn,scale);
            foliage.SetBurn(burn,scale);
        }
        foreach(int i in fire.Changes)
        {
            byte age=fire.age[i];
            burn.SetPixel(i%fire.width,i/fire.width,age==BattlefieldFire.Ash ?
                Color.green : new Color(age/(float)BattlefieldFire.BurnSteps,0,0));
        }
        burn.Apply(false);
        nav?.ApplyFire(fire);
        dirty=true;
        Repaint();
    }

    public bool Ignite(float x,float z)
    {
        fire??=new BattlefieldFire(land);
        if(!fire.Ignite(x,z)) return false;
        lastUpdate=EditorApplication.timeSinceStartup;
        UploadFire();
        return true;
    }

    void IgniteAtCursor(Rect rect,Vector2 mouse)
    {
        var ray=view.camera.ViewportPointToRay(new Vector3((mouse.x-rect.x)/rect.width,1-(mouse.y-rect.y)/rect.height,0));
        var s=land.map.settings;
        // Walk down the orthographic ray through the height field, including
        // ridge occlusion, without attaching colliders to preview chunks.
        for(float y=210;y>=0;y-=.25f)
        {
            var p=ray.GetPoint((y-ray.origin.y)/ray.direction.y);
            if(p.x<0 || p.z<0 || p.x>=s.widthMetres || p.z>=s.depthMetres) continue;
            int i=land.Sample(new System.Numerics.Vector2(p.x,p.z)/s.sampleMetres);
            if(y>Mathf.Max(0,land.height[i]*.01f)) continue;
            if(!Ignite(p.x,p.z)) ShowNotification(new GUIContent("Choose unburned woodland or farmland"));
            return;
        }
    }

    public void StepFire()
    {
        if(fire==null || fire.Active.Count==0) return;
        fire.Step();
        steps++;
        fireTime=steps*.5f;
        UploadFire();
    }

    void AnimateFire()
    {
        if(paused || fire==null || fire.Active.Count==0) return;
        double now=EditorApplication.timeSinceStartup;
        if(now-lastUpdate<.066) return;
        float target=fireTime+(float)System.Math.Min(.5,now-lastUpdate);
        lastUpdate=now;
        if(target>=(steps+1)*.5f) StepFire();
        fireTime=target;
        dirty=true;
        Repaint();
    }

    public void ResetFire()
    {
        if(fire==null || !burn) return;
        fire.Reset();
        nav?.ApplyFire(fire,true);
        steps=0;
        fireTime=0;
        if(burn)
        {
            burn.SetPixels32(new Color32[fire.age.Length]);
            burn.Apply(false);
        }
        dirty=true;
        Repaint();
    }

    void FireToolbar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        GUILayout.Label($"Shift-click to ignite    ·    {fire?.Active.Count??0} burning    ·    {fire?.Burned??0} ash");
        if(GUILayout.Button(paused ? "Resume" : "Pause",EditorStyles.toolbarButton))
        {
            paused=!paused;
            lastUpdate=EditorApplication.timeSinceStartup;
        }
        if(GUILayout.Button("Step 0.5 s",EditorStyles.toolbarButton)) { paused=true; StepFire(); }
        if(GUILayout.Button("Reset fire",EditorStyles.toolbarButton)) ResetFire();
        EditorGUILayout.EndHorizontal();
    }
}
