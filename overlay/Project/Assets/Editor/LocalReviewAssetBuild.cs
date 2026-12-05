using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Keep the model review sample available in the workspace without shipping it.
public static class LocalReviewAssetBuild
{
    private const string Source="Assets/Resources/LocalModels/QinYijue";
    private const string Holding="Assets/BuildExcluded/QinYijue";
    internal static void WithoutModelSamples(Action build)
    {
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"-bnsm-release")<0){build();return;}
        if(Directory.Exists(Holding)&&!Directory.Exists(Source))Move(Holding,Source);
        if(Directory.Exists(Holding))throw new InvalidOperationException("Review asset holding folder is occupied");
        bool moved=Directory.Exists(Source);
        if(moved)
        {
            if(!AssetDatabase.IsValidFolder("Assets/BuildExcluded"))AssetDatabase.CreateFolder("Assets","BuildExcluded");
            Move(Source,Holding);
        }
        try
        {
            build();
            var report=BuildReport.GetLatestReport();
            if(report!=null&&report.packedAssets.SelectMany(p=>p.contents).Any(a=>a.sourceAssetPath.Contains("/QinYijue/")))
                throw new InvalidDataException("Model review assets entered a public build");
        }
        finally{if(moved)Move(Holding,Source);}
    }
    private static void Move(string from,string to)
    {
        string error=AssetDatabase.MoveAsset(from,to);if(!string.IsNullOrEmpty(error))throw new IOException(error);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    }
}
