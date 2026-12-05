using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ProbeBuild
{
    public static void Android()
    {
        PlayerSettings.companyName="BnsmResearch";PlayerSettings.productName="剑灵内置服研究原型";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,"local.bnsm.inprocessprobe");
        PlayerSettings.bundleVersion="0.1-research";PlayerSettings.Android.bundleVersionCode=1;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
        PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Android,ApiCompatibilityLevel.NET_Standard);
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android,ManagedStrippingLevel.Minimal);
        PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion=(AndroidSdkVersions)26;PlayerSettings.Android.targetSdkVersion=(AndroidSdkVersions)36;
        PlayerSettings.Android.applicationEntry=AndroidApplicationEntry.Activity;PlayerSettings.Android.forceInternetPermission=true;
        PlayerSettings.defaultInterfaceOrientation=UIOrientation.LandscapeLeft;PlayerSettings.runInBackground=true;
        EditorUserBuildSettings.exportAsGoogleAndroidProject=false;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var camera=new GameObject("Camera").AddComponent<Camera>();camera.backgroundColor=new Color(.06f,.09f,.12f);camera.clearFlags=CameraClearFlags.SolidColor;
        new GameObject("ProbeRoot").AddComponent<ProbeBootstrap>();
        Directory.CreateDirectory("Assets/Scenes");EditorSceneManager.SaveScene(scene,"Assets/Scenes/Probe.unity");AssetDatabase.SaveAssets();
        string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../probe.apk"));
        var report=BuildPipeline.BuildPlayer(new[]{"Assets/Scenes/Probe.unity"},output,BuildTarget.Android,BuildOptions.Development);
        File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../build-result.json")),"{\"success\":"+(report.summary.result==BuildResult.Succeeded?"true":"false")+",\"errors\":"+report.summary.totalErrors+"}");
        if(report.summary.result!=BuildResult.Succeeded)throw new System.Exception("In-process prototype build failed: "+report.summary.result);
        Debug.Log("INPROCESS_PROBE_BUILD_OK "+output);
    }
}
