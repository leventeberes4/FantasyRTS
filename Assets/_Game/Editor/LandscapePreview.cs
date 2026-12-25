using FantasyRTS.Simulation;
using UnityEditor;
using UnityEngine;
using System.IO;

public sealed partial class LandscapePreview : EditorWindow
{
    PreviewRenderUtility view;
    LandscapeGeometry geometry;
    LandscapeFoliage foliage;
    bool showFlora=true;
    Texture2D navigation;
    string report;
    bool overlay;
    BattlefieldLandscape land;
    Vector3 focus;
    float pitch,yaw,size;
    int crossing;
    RenderTexture frame;
    readonly Plane[] planes=new Plane[6];
    UnityEngine.Rendering.CommandBuffer commands;
    bool dirty;

    public static void Open(BattlefieldMasks map,LandscapeSettings options)
    {
        BattlefieldLandscape data;
        try { data=new BattlefieldLandscape(map,options); }
        catch(System.ArgumentOutOfRangeException)
        {
            EditorUtility.DisplayDialog("Landscape settings","Use relief 1–96 m, road width 3–14 m and plots 12–96 m.","OK");
            return;
        }
        var window=GetWindow<LandscapePreview>("Landscape");
        window.OnDisable();
        window.land=data;
        window.nav=new BattlefieldNavigation(data);
        window.nav.ConnectMines();
        window.view=new PreviewRenderUtility();
        window.commands=new UnityEngine.Rendering.CommandBuffer{name="Landscape preview"};
        window.geometry=new LandscapeGeometry(data);
        window.geometry.Build();
        window.foliage=new LandscapeFoliage(data);
        window.InitFire();
        window.crossing=-1;
        window.FrameAll();
        window.Show();
    }

    void OnDisable()
    {
        DisposeFire();
        commands?.Dispose();
        commands=null;
        if(view!=null) view.Cleanup();
        view=null;
        geometry?.Dispose();
        geometry=null;
        foliage?.Dispose();
        foliage=null;
        if(frame) DestroyImmediate(frame);
        land=null;
        if(navigation) DestroyImmediate(navigation);
        overlay=false;
    }

    public void ToggleRoutes()
    {
        if(!navigation)
        {
            if(fire!=null) nav.ApplyFire(fire,true);
            int w=nav.grid.Width,h=nav.grid.Depth;
            var colors=new Color32[nav.costs.Length];
            Color32[] ramp={new Color32(33,31,49,255),new Color32(235,220,165,255),
                new Color32(102,160,119,255),new Color32(39,93,76,255),new Color32(66,106,144,255)};
            for(int i=0;i<colors.Length;i++) colors[i]=ramp[nav.costs[i]];
            void Mark(System.Numerics.Vector3 p,Color color)
            {
                nav.grid.TryWorldToCell(p,out int x,out int z);
                int radius=Mathf.Max(1,6/land.map.settings.navigationMetres);
                for(int j=-radius-1;j<=radius+1;j++)
                for(int k=-radius-1;k<=radius+1;k++)
                    if(nav.grid.Contains(x+k,z+j) && k*k+j*j<=(radius+1)*(radius+1))
                        colors[(z+j)*w+x+k]=k*k+j*j<=radius*radius ? color : Color.black;
            }
            Mark(nav.starts[0],Color.cyan);
            Mark(nav.starts[1],Color.red);
            foreach(var vein in nav.veins) Mark(vein.pos,Color.yellow);
            navigation=new Texture2D(w,h,TextureFormat.RGBA32,false,true)
                {hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            navigation.SetPixels32(colors);
            navigation.Apply(false,true);
            report=$"{(nav.connected ? "Connected" : "Disconnected")}   ·   {nav.veins.Count}/8 veins   ·   Max pair gap {nav.worstPairPercent}%   ·   {nav.unreachableCells} isolated cells";
        }
        overlay=!overlay;
        geometry.ShowNavigation(overlay ? navigation : null);
        dirty=true;
        Repaint();
    }

    public void FrameAll()
    {
        var s=land.map.settings;
        focus=new Vector3(s.widthMetres*.5f,0,s.depthMetres*.5f);
        pitch=56;
        yaw=0;
        size=0;
        dirty=true;
        Repaint();
    }

    public void NextCrossing()
    {
        if(land.crossings.Count==0) return;
        crossing=(crossing+1)%land.crossings.Count;
        var span=land.crossings[crossing];
        var p=(span.start+span.end)*(.5f*land.map.settings.sampleMetres);
        focus=new Vector3(p.X,0,p.Y);
        pitch=34;
        yaw=26;
        size=10+(span.end-span.start).Length()*land.map.settings.sampleMetres*.5f;
        dirty=true;
        Repaint();
    }

    public void FocusBiome(Biome biome)
    {
        int best=-1;
        var m=land.map;
        for(int i=0;i<m.biomes.Length;i++)
        {
            if(m.biomes[i]!=biome || land.water[i] || land.road[i]>0) continue;
            int x=i%m.width,z=i/m.width;
            int margin=Mathf.Min(Mathf.Min(x,m.width-x),Mathf.Min(z,m.depth-z))*m.settings.sampleMetres;
            int score=Mathf.Min(55,margin)*6+(biome==Biome.Marsh ? 255-land.bank[i] : m.canopy[i]);
            if(score<=best) continue;
            best=score;
            focus=new Vector3(x*m.settings.sampleMetres,land.height[i]*.01f+3,z*m.settings.sampleMetres);
        }
        if(best<0) { ShowNotification(new GUIContent("Biome absent")); return; }
        pitch=36;
        yaw=22;
        size=31;
        dirty=true;
        Repaint();
    }

    float Fit(float aspect)=>Mathf.Max(land.map.settings.widthMetres/aspect,
        land.map.settings.depthMetres*.84f)*.54f+5;

    bool animateWind;
    float windTime;
    double nextWindFrame;
    void Update()
    {
        double now=EditorApplication.timeSinceStartup;
        if(!animateWind || !showFlora || overlay || now<nextWindFrame) return;
        nextWindFrame=now+1.0/30;
        windTime=(float)now;
        dirty=true;
        Repaint();
    }

    void Render(int width,int height)
    {
        if(!frame || frame.width!=width || frame.height!=height)
        {
            if(frame) DestroyImmediate(frame);
            frame=new RenderTexture(width,height,24){hideFlags=HideFlags.HideAndDontSave};
            dirty=true;
        }
        if(!dirty) return;
        var cam=view.camera;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=new Color(.065f,.095f,.12f);
        cam.orthographic=true;
        cam.aspect=(float)width/height;
        cam.orthographicSize=size>0 ? size : Fit(cam.aspect);
        cam.nearClipPlane=.5f;
        cam.farClipPlane=8000;
        var rot=Quaternion.Euler(pitch,yaw,0);
        cam.transform.SetPositionAndRotation(focus-rot*Vector3.forward*4000,rot);
        if(!frame.IsCreated()) frame.Create();
        commands.Clear();
        commands.SetRenderTarget(frame);
        commands.ClearRenderTarget(true,true,cam.backgroundColor.linear);
        commands.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
        GeometryUtility.CalculateFrustumPlanes(cam,planes);
        geometry.Draw(commands,planes);
        if(showFlora && !overlay) foliage.Draw(commands,planes,cam.orthographicSize>LandscapeFoliage.DetailSize,windTime);
        if(!overlay && fire!=null && fire.Active.Count>0) foliage.DrawFire(commands,fire,land,fireTime);
        Graphics.ExecuteCommandBuffer(commands);
        dirty=false;
    }

    public void Export(string path)
    {
        Render(1600,1000);
        var prev=RenderTexture.active;
        var tex=new Texture2D(frame.width,frame.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=frame;
            tex.ReadPixels(new Rect(0,0,frame.width,frame.height),0,0);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllBytes(path,tex.EncodeToPNG());
        }
        finally { RenderTexture.active=prev; DestroyImmediate(tex); }
        Repaint();
    }

    void OnGUI()
    {
        if(land==null) { GUILayout.Label("Open 3D landscape from Frontier / Battlefield preview."); return; }
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        if(GUILayout.Button("Frame map",EditorStyles.toolbarButton)) FrameAll();
        if(GUILayout.Toggle(overlay,"Routes",EditorStyles.toolbarButton)!=overlay) ToggleRoutes();
        if(GUILayout.Button("Next crossing",EditorStyles.toolbarButton)) NextCrossing();
        if(GUILayout.Button("Enchanted",EditorStyles.toolbarButton)) FocusBiome(Biome.Enchanted);
        if(GUILayout.Button("Marsh",EditorStyles.toolbarButton)) FocusBiome(Biome.Marsh);
        if(GUILayout.Toggle(showFlora,"Vegetation",EditorStyles.toolbarButton)!=showFlora)
        {
            showFlora=!showFlora;
            dirty=true;
        }
        animateWind=GUILayout.Toggle(animateWind,"Wind",EditorStyles.toolbarButton);
        if(GUILayout.Button("Export PNG",EditorStyles.toolbarButton))
        {
            string path=EditorUtility.SaveFilePanel("Save landscape","","Landscape.png","png");
            if(path.Length>0) Export(path);
        }
        EditorGUILayout.EndHorizontal();
        FireToolbar();
        GUILayout.Label($"Draw calls    Terrain {geometry.DrawCalls}    Vegetation {(showFlora && !overlay ? foliage.DrawCalls : 0)}",EditorStyles.miniLabel);
        GUILayout.Label($"Seed {land.map.settings.seed}   ·   {land.crossings.Count} crossings   ·   Drag to pan, right-drag to orbit, scroll to zoom");
        if(overlay) GUILayout.Label(report);
        Rect rect=GUILayoutUtility.GetRect(1,10000,1,10000);
        var e=Event.current;
        if(e.type==EventType.MouseDown && e.shift && e.button==0 && rect.Contains(e.mousePosition))
        {
            IgniteAtCursor(rect,e.mousePosition);
            e.Use();
        }
        if(rect.Contains(e.mousePosition) && (e.type==EventType.ScrollWheel || e.type==EventType.MouseDrag))
        {
            if(size==0) size=Fit(rect.width/rect.height);
            if(e.type==EventType.ScrollWheel) size=Mathf.Clamp(size*Mathf.Exp(e.delta.y*.05f),4,3000);
            else if(e.button==1) { yaw+=e.delta.x*.4f; pitch=Mathf.Clamp(pitch+e.delta.y*.3f,12,89); }
            else focus+=Quaternion.Euler(0,yaw,0)*new Vector3(-e.delta.x,0,e.delta.y/Mathf.Sin(pitch*Mathf.Deg2Rad))*(2*size/rect.height);
            dirty=true;
            e.Use();
            Repaint();
        }
        if(e.type==EventType.Repaint)
        {
            Render(Mathf.Max(1,(int)rect.width),Mathf.Max(1,(int)rect.height));
            GUI.DrawTexture(rect,frame);
        }
    }
}
