using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class MovementBenchmarkBuild
{
    [MenuItem("Tools/Benchmarks/Build PERF-001")]
    public static void Build() => BuildPlayer("PERF-001", new[] { "PERF_001" });

    [MenuItem("Tools/Benchmarks/Build OPT-001")]
    public static void BuildInvestigation() => BuildPlayer("OPT-001", new[] { "PERF_001", "OPT_001" });

    [MenuItem("Tools/Benchmarks/Build OPT-002")]
    public static void BuildReusableStorageBenchmark() => BuildPlayer("OPT-002", new[] { "PERF_001", "OPT_001" });

    [MenuItem("Tools/Benchmarks/Build OPT-003")]
    public static void BuildHeapBenchmark() => BuildPlayer("OPT-003", new[] { "PERF_001", "OPT_001", "OPT_003" });

    [MenuItem("Tools/Benchmarks/Build OPT-004")]
    public static void BuildBudgetBenchmark() => BuildPlayer("OPT-004", new[] { "PERF_001", "OPT_001", "OPT_004" });

    [MenuItem("Tools/Benchmarks/Build NAV-004C")]
    public static void BuildHierarchicalRouteBenchmark() => BuildPlayer("NAV-004C", new[] { "NAV_004C" });

    private static void BuildPlayer(string name, string[] defines)
    {
        string output = $"Builds/{name}/MovementBenchmark.exe";
        System.IO.Directory.CreateDirectory($"Builds/{name}");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/_Game/Scenes/Development.unity" },
            locationPathName = output,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development,
            extraScriptingDefines = defines
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.Exception(name + " build failed: " + report.summary.result);
        Debug.Log(name + " built " + output);
    }
}
