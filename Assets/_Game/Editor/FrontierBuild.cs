using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class FrontierBuild
{
    [MenuItem("Frontier/Play solo")]
    public static void Solo()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !UnityEngine.Object.FindFirstObjectByType<FrontierGame>()) return;
        SessionState.SetBool("FrontierSolo",true);
        EditorApplication.EnterPlaymode();
    }

    [MenuItem("Frontier/Capture battlefield")]
    public static void Capture()
    {
        var camera=Camera.main;
        if (!Application.isPlaying || !camera) return;
        var previous=camera.targetTexture;
        var active=RenderTexture.active;
        var target=RenderTexture.GetTemporary(1280,720,24);
        var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
        try
        {
            camera.targetTexture=target;
            camera.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,1280,720),0,0);
            image.Apply();
            System.IO.File.WriteAllBytes("Temp/FrontierCamera.png",image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture=previous;
            RenderTexture.active=active;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(image);
        }
    }

    [MenuItem("Frontier/Build Windows player")]
    public static void Windows()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
        EditorApplication.delayCall += () =>
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes=new[]{"Assets/_Game/Scenes/Development.unity"},
                locationPathName="Builds/Frontier/FantasyRTS.exe",
                target=BuildTarget.StandaloneWindows64
            });
            if (report.summary.result!=BuildResult.Succeeded)
                throw new InvalidOperationException("Frontier build failed: "+report.summary.result);
            Debug.Log("Frontier Windows player built");
        };
    }
}
