using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class FrontierLibraryBuilder
{
    const string Prefabs="Assets/polyperfect/Poly Universal Pack/Prefabs";
    const string Asset="Assets/Resources/FrontierLibrary.asset";
    static readonly string[] Names=@"Man_Soldier_Fullplate_Fantasy_A Man_Soldier_Houndskull_B Man_Blacksmith_A
        Man_Soldier_Ranger_Fantasy_A Man_Alchemist_A Man_Alchemist_C Woman_Soldier_Fullplate_Fantasy
        Sword_Long_Fantasy Shield_Kite_A Axe_Throwing Bow_Long_Fantasy Staff_Epic Staff_Basic
        Building_House_A_Fantasy Building_House_B_Fantasy Building_House_E_Fantasy Building_Apothecary_Fantasy
        House_Village_A_Fantasy Tower_Fantasy House_Tower_Big_Fantasy Statue_Angel_Standing_Bowl_Fantasy
        Cart_Wooden_Small_Fantasy Scaffolding_A_Fantasy Chest_Wooden_Round_Big_Fantasy
        Tree_Oak_Mature_A Tree_Beech_Mature_B Tree_Pine_Mature_C Tree_Spruce_Mature_B Tree_Pine_Dead_A
        Tree_Oak_Dead_A Tree_Oak_Stump_A Bush_Shrub_A Bush_Blackberry_Mature_A
        Rock_A Rock_C Rock_F Ground_Stones_A Wheat_Mature_Square_1x1m_A Gravestone_Old_Cross Fx_Fire
        PT_Modular_Fence_Wood_01".Split((char[])null,StringSplitOptions.RemoveEmptyEntries);

    [MenuItem("Frontier/Refresh art references")]
    public static void Refresh()
    {
        var assets=AssetDatabase.GetAllAssetPaths().Where(x=>x.StartsWith(Prefabs+"/") ||
            x.StartsWith("Assets/Blink/") || x.StartsWith("Assets/Feel/") ||
            x.StartsWith("Assets/Kevin Iglesias/") || x.StartsWith("Assets/Polytope Studio/"))
            .ToLookup(Path.GetFileName,StringComparer.OrdinalIgnoreCase);
        T Load<T>(string file) where T:UnityEngine.Object
        {
            var path=assets[file].FirstOrDefault();
            if (path==null) throw new FileNotFoundException(file);
            var result=AssetDatabase.LoadAssetAtPath<T>(path);
            if (!result) throw new InvalidDataException(path);
            return result;
        }
        var library=AssetDatabase.LoadAssetAtPath<FrontierLibrary>(Asset);
        if (!library) library=ScriptableObject.CreateInstance<FrontierLibrary>();
        library.models=Names.Select(k=>Load<GameObject>(k+".prefab")).ToArray();
        library.motion=new[]{"HumanM@CombatIdle1H01","HumanM@Run01_Forward","HumanM@Attack1H01_R"}
            .Select(k=>Load<AnimationClip>(k+".fbx")).ToArray();
        library.audioClips=new[]{"ImpactMetal1","FeelBarbariansAttack1","BowRelease1","FeelDuckWoosh",
            "Fireplace1","Wood1","FeelBarbarianThunder","FeelBarbariansAmbient","FeelBarbarianHit"}
            .Select(k=>Load<AudioClip>(k+".wav")).ToArray();
        library.lit=Shader.Find("Universal Render Pipeline/Lit");
        library.particles=Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (!AssetDatabase.Contains(library)) AssetDatabase.CreateAsset(library,Asset);
        EditorUtility.SetDirty(library);
        AssetDatabase.SaveAssets();
        Debug.Log("Frontier library ready with "+library.models.Length+" prefabs.");
    }
}
