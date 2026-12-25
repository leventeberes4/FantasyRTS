using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class SpruceReview
{
    const string Model="Assets/_Game/Art/Forest/Frontier_Spruce_A.fbx";
    const string Output="Builds/Biomes/SpruceReview.png";

    [MenuItem("Frontier/Review spruce")]
    public static void Render()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        var mesh=prefab.GetComponentInChildren<MeshFilter>().sharedMesh;
        if(mesh.subMeshCount!=2 || mesh.GetIndexCount(0)>=mesh.GetIndexCount(1) ||
            Mathf.Abs(mesh.bounds.size.y-13.2f)>.25f || Mathf.Abs(mesh.bounds.min.y)>.1f)
            throw new System.InvalidOperationException("Check bark, crown, scale and root pivot: "+mesh.bounds);
        var utility=new PreviewRenderUtility();
        var target=RenderTexture.GetTemporary(1440,960,24);
        var previous=RenderTexture.active;
        var image=new Texture2D(1440,960,TextureFormat.RGB24,false);
        var shader=LandscapeAssets.Load().foliage;
        var bark=new Material(shader){enableInstancing=true};
        var crown=new Material(shader){enableInstancing=true};
        try
        {
            bark.SetColor("_Tint",new Color32(85,56,41,255));
            crown.SetColor("_Tint",new Color32(54,101,67,255));
            if(QualitySettings.activeColorSpace==ColorSpace.Linear)
            {
                bark.SetColor("_Tint",bark.GetColor("_Tint").linear);
                crown.SetColor("_Tint",crown.GetColor("_Tint").linear);
            }
            var cam=utility.camera;
            cam.orthographic=true;
            cam.nearClipPlane=.1f;
            cam.farClipPlane=100f;
            cam.orthographicSize=8;
            cam.aspect=1.5f;
            cam.transform.position=new Vector3(0,6.45f,-30);
            cam.transform.rotation=Quaternion.identity;
            using var commands=new CommandBuffer();
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(true,true,new Color(.12f,.15f,.16f));
            commands.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
            var poses=new[]{
                Matrix4x4.TRS(Vector3.left*5,Quaternion.identity,Vector3.one),
                Matrix4x4.TRS(new Vector3(5,2.4f,0),Quaternion.Euler(-46,0,0)*Quaternion.Euler(0,74,0),Vector3.one)};
            for(int i=0;i<2;i++) commands.DrawMeshInstanced(mesh,i,i==0?bark:crown,0,poses,poses.Length);
            Graphics.ExecuteCommandBuffer(commands);
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,1440,960),0,0);
            image.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(Output));
            File.WriteAllBytes(Output,image.EncodeToPNG());
            Debug.Log($"Spruce preview {Output}, {mesh.bounds.size.y:F2} m, {(mesh.GetIndexCount(0)+mesh.GetIndexCount(1))/3} triangles");
        }
        finally
        {
            RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(target);
            utility.Cleanup();
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(bark);
            Object.DestroyImmediate(crown);
        }
    }
}
