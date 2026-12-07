using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

public static class MenuGalleryBuild
{
    public static void BuildPreviewAndGame()
    {
        Build();
        QuoridorQA.Build();
    }
    public static void Build()
    {
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = "Builds/MenuGallery/MenuGallery.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Menu gallery build failed");
    }
}
