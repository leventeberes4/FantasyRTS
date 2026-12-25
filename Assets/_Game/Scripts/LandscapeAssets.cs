using UnityEngine;
using FantasyRTS.Simulation;
using System.Collections.Generic;

public sealed class LandscapeAssets : ScriptableObject
{
    [System.Serializable]
    public struct PlantModel
    {
        public Flora role;
        public Mesh mesh;
    }
    public PlantModel[] catalog;

    public Dictionary<Flora,List<Mesh>> Classify()
    {
        var groups=new Dictionary<Flora,List<Mesh>>();
        foreach(var entry in catalog ?? System.Array.Empty<PlantModel>())
        {
            var mesh=entry.mesh;
            int parts=BattlefieldVegetation.Tree(entry.role) || entry.role==Flora.Reeds || entry.role==Flora.Glow ||
                entry.role==Flora.Mushroom || entry.role==Flora.Flowers ? 2 : 1;
            if(!mesh || mesh.bounds.size.y<=0 || mesh.subMeshCount!=parts || entry.role==Flora.Mist)
                throw new System.InvalidOperationException($"Invalid {entry.role} mesh '{mesh}'. Run Frontier/Refresh landscape assets.");
            if(!groups.TryGetValue(entry.role,out var list)) groups.Add(entry.role,list=new List<Mesh>());
            if(list.Contains(mesh)) throw new System.InvalidOperationException($"Duplicate {entry.role} mesh {mesh.name}");
            list.Add(mesh);
        }
        foreach(Flora role in System.Enum.GetValues(typeof(Flora)))
            if(role!=Flora.Mist && !groups.ContainsKey(role))
                throw new System.InvalidOperationException($"Missing {role}. Run Frontier/Refresh landscape assets.");
        return groups;
    }
    public Texture2D grass,path,stone;
    public Shader ground,foliage;
    public static LandscapeAssets Load()=>Resources.Load<LandscapeAssets>("LandscapeAssets");
#if UNITY_EDITOR
    [UnityEditor.MenuItem("Frontier/Refresh landscape assets")]
    public static void Refresh()
    {
        const string file="Assets/Resources/LandscapeAssets.asset";
        var data=UnityEditor.AssetDatabase.LoadAssetAtPath<LandscapeAssets>(file);
        if(!data) data=CreateInstance<LandscapeAssets>();
        const string root="Assets/_Game/Art/Forest/Library/Frontier_";
        var models=new List<PlantModel>();
        void Add(Flora role,params string[] names)
        {
            foreach(string name in names)
            {
                string path=root+name+".fbx";
                var asset=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var filter=asset ? asset.GetComponentInChildren<MeshFilter>() : null;
                if(!filter || !filter.sharedMesh) throw new System.InvalidOperationException("Missing foliage mesh at "+path);
                models.Add(new PlantModel{role=role,mesh=filter.sharedMesh});
            }
        }
        Add(Flora.Spruce,"Spruce_A","Spruce_B");
        Add(Flora.Pine,"Pine_A","Pine_B");
        Add(Flora.Oak,"Oak_A","Oak_B","Birch");
        Add(Flora.Ancient,"Ancient");
        Add(Flora.Snag,"Snag","Swamp");
        Add(Flora.Reeds,"Reeds","Cattail");
        Add(Flora.Glow,"Glow");
        Add(Flora.Shrub,"Shrub_A","Shrub_B");
        Add(Flora.Fern,"Fern");
        Add(Flora.Flowers,"Flowers");
        Add(Flora.Grass,"Grass");
        Add(Flora.Mushroom,"Mushroom");
        Add(Flora.Moonwood,"Moonwood");
        Add(Flora.Spire,"Spire_A","Spire_B");
        var previous=data.catalog;
        data.catalog=models.ToArray();
        try { data.Classify(); }
        catch { data.catalog=previous; throw; }
        Texture2D Texture(string path)=>UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Cartoon_Texture_Pack/"+path);
        data.grass=Texture("GRASS/GRASS_Dense/GRASS_Dense_Tint_01/Textures/Grass_Dense_Tint_01_Base_Basecolor_A.png");
        data.path=Texture("DIRT/Dirt_Path/Textures/Dirt_Path_Basecolor.png");
        data.stone=Texture("ROCKS/ROCKS_Cliff/Textures/Rocks_Cliff_A_Basecolor_A.png");
        data.ground=Shader.Find("Hidden/Frontier/Landscape");
        data.foliage=Shader.Find("Hidden/Frontier/Flora");
        // Keep the instanced shader variant when the player strips unused variants.
        const string materialPath="Assets/Resources/FrontierInstancedFlora.mat";
        if(!UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(materialPath))
            UnityEditor.AssetDatabase.CreateAsset(new Material(data.foliage){enableInstancing=true},materialPath);
        if(!UnityEditor.AssetDatabase.Contains(data)) UnityEditor.AssetDatabase.CreateAsset(data,file);
        UnityEditor.EditorUtility.SetDirty(data);
        UnityEditor.AssetDatabase.SaveAssetIfDirty(data);
    }
#endif
}
