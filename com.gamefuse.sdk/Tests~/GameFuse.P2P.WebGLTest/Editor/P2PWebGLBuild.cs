using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class P2PWebGLBuild
{
    // Unity -batchmode -projectPath <project> -buildTarget WebGL -executeMethod P2PWebGLBuild.Build
    public static void Build()
    {
        const string scene = "Assets/P2PWebGL.unity";
        if (!System.IO.File.Exists(scene)) EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects), scene);
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled; // a plain file server can serve it
        PlayerSettings.runInBackground = true;
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { scene }, locationPathName = "Build/WebGL", target = BuildTarget.WebGL, options = BuildOptions.None });
        Debug.Log("[P2PWebGL] build result: " + report.summary.result + ", errors " + report.summary.totalErrors);
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }
}
