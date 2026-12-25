using FantasyRTS.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using System.Diagnostics;
using System.Text;

public static class FoliageBenchmark
{
    [MenuItem("Frontier/Benchmark foliage")]
    public static void Run() => UnityEngine.Debug.Log(Measure());

    public static string Measure()
    {
        var report=new StringBuilder("Side (m),view,instances,triangles,draws,median (ms),p95 (ms)\n");
        foreach(int side in new[]{256,512,1024})
        {
            var settings=new BattlefieldSettings{seed=1744,widthMetres=side,depthMetres=side,
                forestPercent=39,farmlandPercent=6,ridgePercent=8};
            var terrain=new BattlefieldLandscape(BattlefieldGenerator.Generate(settings),new LandscapeSettings());
            using var flora=new LandscapeFoliage(terrain);
            using var commands=new CommandBuffer();
            var center=new Vector3(side*.5f,0,side*.5f);
            foreach(bool far in new[]{false,true})
            {
                float half=far ? side : 36;
                var planes=new[]{
                    new Plane(Vector3.right,center-Vector3.right*half*1.6f),
                    new Plane(Vector3.left,center+Vector3.right*half*1.6f),
                    new Plane(Vector3.forward,center-Vector3.forward*half),
                    new Plane(Vector3.back,center+Vector3.forward*half),
                    new Plane(Vector3.up,Vector3.down*100),
                    new Plane(Vector3.down,Vector3.up*200)};
                var times=new double[100];
                var watch=new Stopwatch();
                for(int i=-5;i<times.Length;i++)
                {
                    commands.Clear();
                    watch.Restart();
                    flora.Draw(commands,planes,far);
                    watch.Stop();
                    if(i>=0) times[i]=watch.Elapsed.TotalMilliseconds;
                }
                System.Array.Sort(times);
                report.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5:F4},{6:F4}\n",side,far?"overview":"detail",
                    flora.Instances,flora.Triangles,flora.DrawCalls,times[49],times[94]);
            }
        }
        return report.ToString();
    }
}
