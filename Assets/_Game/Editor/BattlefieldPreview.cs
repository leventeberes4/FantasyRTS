using System;
using System.IO;
using FantasyRTS.Simulation;
using UnityEditor;
using UnityEngine;

public sealed class BattlefieldPreview : EditorWindow
{
    const string DefaultPath="Assets/_Game/Data/FrontierPreview.asset";
    enum Layer { Biomes, Elevation, Moisture, Canopy, Approaches }
    static readonly string[] Labels={"Meadow","Forest","Farmland","Ridge","Mystical forest","Marsh","Water"};
    static readonly Color32[] Palette={
        new Color32(145,166,90,255),new Color32(31,83,60,255),new Color32(219,176,81,255),
        new Color32(161,151,134,255),new Color32(135,91,168,255),new Color32(73,134,124,255),new Color32(41,87,135,255)};
    [SerializeField] BattlefieldProfile profile;
    [SerializeField] Layer layer;
    [SerializeField] int seed;
    [SerializeField] bool initialized;
    Vector2 scroll;
    BattlefieldMasks map;
    Texture2D texture;
    string status;
    bool stale;

    [MenuItem("Frontier/Battlefield preview")]
    static void Open()
    {
        var window=GetWindow<BattlefieldPreview>("Battlefield");
        window.minSize=new Vector2(740,545);
        window.Show();
    }

    void OnEnable()
    {
        wantsMouseMove=true;
        if (!profile)
        {
            profile=AssetDatabase.LoadAssetAtPath<BattlefieldProfile>(DefaultPath);
            if (!profile)
            {
                profile=CreateInstance<BattlefieldProfile>();
                AssetDatabase.CreateAsset(profile,DefaultPath);
            }
        }
        if (!initialized) { seed=profile.settings.seed; initialized=true; }
        Undo.undoRedoPerformed+=Dirty;
        Generate();
    }

    void Dirty() { stale=true; Repaint(); }
    void OnDisable()
    {
        Undo.undoRedoPerformed-=Dirty;
        if (texture) DestroyImmediate(texture);
    }

    void Generate()
    {
        if (!profile) return;
        var settings=profile.settings.Copy();
        settings.seed=seed;
        status=settings.Validate();
        if (status!=null) { stale=true; return; }
        var watch=System.Diagnostics.Stopwatch.StartNew();
        map=BattlefieldGenerator.Generate(settings);
        watch.Stop();
        status=$"{watch.ElapsedMilliseconds} ms   /   {map.Fingerprint:X8}   /   v{BattlefieldGenerator.Version}";
        stale=false;
        Paint();
    }

    static Color Ramp(Color a,Color b,Color c,float f) =>
        f<.5f ? Color.Lerp(a,b,f*2) : Color.Lerp(b,c,f*2-1);

    void Paint()
    {
        if (map==null) return;
        if (texture) DestroyImmediate(texture);
        texture=new Texture2D(map.width,map.depth,TextureFormat.RGBA32,false)
            {hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
        var pixels=new Color32[map.biomes.Length];
        for (int i=0;i<pixels.Length;i++)
        {
            float h=map.elevation[i]/255f,w=map.moisture[i]/255f,c=map.canopy[i]/255f;
            Color color;
            switch (layer)
            {
                case Layer.Elevation: color=Ramp(new Color(.07f,.13f,.19f),new Color(.5f,.51f,.35f),Color.white,h); break;
                case Layer.Moisture: color=Ramp(new Color(.84f,.67f,.38f),new Color(.37f,.59f,.5f),new Color(.08f,.23f,.51f),w); break;
                case Layer.Canopy: color=Color.Lerp(new Color(.92f,.86f,.57f),new Color(.01f,.19f,.14f),c); break;
                case Layer.Approaches: color=Color.Lerp(new Color(.09f,.14f,.18f),new Color(.99f,.79f,.39f),map.openness[i]/255f); break;
                default:
                    color=Palette[(int)map.biomes[i]];
                    int west=i%map.width==0 ? i : i-1;
                    int north=i+map.width<pixels.Length ? i+map.width : i;
                    float slope=(map.elevation[west]+map.elevation[north]-2*map.elevation[i])*.006f;
                    color*=Mathf.Clamp(.95f+.2f*h-.12f*c-slope,.7f,1.22f);
                    break;
            }
            color.a=1;
            pixels[i]=color;
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        Repaint();
    }

    void OnGUI()
    {
        if (Event.current.type==EventType.MouseMove) Repaint();
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        EditorGUILayout.LabelField("FRONTIER    /    TERRAIN STUDY",EditorStyles.boldLabel,GUILayout.Width(216));
        var selected=(BattlefieldProfile)EditorGUILayout.ObjectField(profile,typeof(BattlefieldProfile),false);
        if (selected && selected!=profile) { profile=selected; seed=profile.settings.seed; Generate(); }
        if (GUILayout.Button("Export PNG",EditorStyles.toolbarButton,GUILayout.Width(92)) && texture)
        {
            string path=EditorUtility.SaveFilePanel("Export preview","",$"Frontier-{map.settings.seed}-{layer}","png");
            if (path.Length>0) File.WriteAllBytes(path,texture.EncodeToPNG());
        }
        EditorGUILayout.EndHorizontal();
        if (!profile) return;
        float panel=273;
        GUILayout.BeginArea(new Rect(10,31,panel-18,position.height-40));
        scroll=EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("Preview seed",EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("<",GUILayout.Width(28))) { seed=unchecked(seed-1); Generate(); }
        EditorGUI.BeginChangeCheck();
        seed=EditorGUILayout.IntField(seed);
        if (EditorGUI.EndChangeCheck()) stale=true;
        if (GUILayout.Button(">",GUILayout.Width(28))) { seed=unchecked(seed+1); Generate(); }
        EditorGUILayout.EndHorizontal();
        if (GUILayout.Button("Regenerate",GUILayout.Height(27))) Generate();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Use profile seed")) { seed=profile.settings.seed; Generate(); }
        if (GUILayout.Button("Save seed"))
        {
            Undo.RecordObject(profile,"Save preview seed");
            profile.settings.seed=seed;
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            Generate();
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(8);
        var so=new SerializedObject(profile);
        var settings=so.FindProperty("settings");
        float old=EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth=148;
        EditorGUILayout.LabelField("Profile dimensions (m)",EditorStyles.boldLabel);
        foreach (var key in new[]{"layout","waterMode","widthMetres","depthMetres","sampleMetres","navigationMetres","chunkMetres","regionMetres","edgeWarpMetres"})
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(key),new GUIContent(ObjectNames.NicifyVariableName(key.Replace("Metres",""))));
        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Coverage targets (%)",EditorStyles.boldLabel);
        foreach (var key in new[]{"forest","farmland","ridge","enchanted","marsh","water"})
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(key+"Percent"),new GUIContent(ObjectNames.NicifyVariableName(key)));
        EditorGUILayout.PropertyField(so.FindProperty("landscape"),true);
        EditorGUIUtility.labelWidth=old;
        if (so.ApplyModifiedProperties()) stale=true;
        if (GUILayout.Button("Open 3D landscape"))
        {
            if (stale) Generate();
            if (!stale) LandscapePreview.Open(map,profile.landscape);
        }
        EditorGUILayout.Space(8);
        if (stale) EditorGUILayout.HelpBox(profile.settings.Validate() ?? "Regenerate to apply changes. The previous map is still displayed.",MessageType.Warning);
        if (map!=null)
        {
            EditorGUILayout.LabelField("Generated coverage",EditorStyles.boldLabel);
            for (int i=0;i<Labels.Length;i++)
            {
                Rect r=EditorGUILayout.GetControlRect(false,17);
                EditorGUI.DrawRect(new Rect(r.x,r.y+3,11,11),Palette[i]);
                GUI.Label(new Rect(r.x+18,r.y,r.width-70,17),Labels[i]);
                GUI.Label(new Rect(r.xMax-49,r.y,49,17),$"{100.0*map.counts[i]/map.biomes.Length:F1}%");
            }
        }
        EditorGUILayout.EndScrollView();
        GUILayout.EndArea();
        if (!texture) return;
        float width=position.width-panel-12;
        var next=(Layer)GUI.Toolbar(new Rect(panel,33,width,25),(int)layer,Enum.GetNames(typeof(Layer)));
        if (next!=layer) { layer=next; Paint(); }
        var area=new Rect(panel,72,width,position.height-136);
        float zoom=Mathf.Min(area.width/map.width,area.height/map.depth);
        var rect=new Rect(0,0,map.width*zoom,map.depth*zoom);
        rect.center=area.center;
        EditorGUI.DrawRect(area,new Color(.048f,.071f,.086f));
        GUI.DrawTexture(rect,texture);
        var s=map.settings;
        string info=$"Seed {s.seed}    /    {map.layout} · {map.waterMode}    /    {s.widthMetres} × {s.depthMetres} m    /    {map.width} × {map.depth} samples";
        if (rect.Contains(Event.current.mousePosition))
        {
            int x=Mathf.Clamp((int)((Event.current.mousePosition.x-rect.x)/zoom),0,map.width-1);
            int z=Mathf.Clamp(map.depth-1-(int)((Event.current.mousePosition.y-rect.y)/zoom),0,map.depth-1);
            int k=z*map.width+x;
            info=$"{Labels[(int)map.biomes[k]]}    X {x*s.sampleMetres}   Z {z*s.sampleMetres}    Height {map.elevation[k]}   Wet {map.moisture[k]}   Canopy {map.canopy[k]}";
        }
        GUI.Label(new Rect(panel,area.yMax+5,width,21),info,EditorStyles.boldLabel);
        GUI.Label(new Rect(panel,area.yMax+27,width,20),status+"     /     Preview only",EditorStyles.miniLabel);
    }
}
