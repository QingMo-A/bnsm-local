using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class LocalQinSkinBuild
{
    private const string Folder = "Assets/Resources/" + LocalQinSkin.ResourceRoot;

    internal static void WithPortraits(Action build)
    {
        string privateArt = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../SourceBackups/QinSkinPrivatePreview/LocalQinSkin"));
        string fullComposite = LocalQinSkin.AssetName + "Full.png";
        string fullResource = LocalQinSkin.AssetName + ".png";
        string cutout = LocalQinSkin.CutoutName + ".png";
        if (!File.Exists(Path.Combine(privateArt, fullComposite)) && !File.Exists(Path.Combine(privateArt, cutout)))
        {
            build();
            return;
        }

        foreach (string file in new[] { fullComposite, cutout })
            if (!File.Exists(Path.Combine(privateArt, file)))
                throw new FileNotFoundException("Missing local portrait. Prepare it with Tools/Make-QinSkinLayers.ps1.", file);
        if (Directory.Exists(Folder)) throw new InvalidOperationException("The generated portrait folder already exists.");

        Directory.CreateDirectory(Folder);
        try
        {
            File.Copy(Path.Combine(privateArt, fullComposite), Folder + fullResource);
            File.Copy(Path.Combine(privateArt, cutout), Folder + cutout);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ImportTexture(fullResource, false);
            var art = ImportTexture(cutout, true);
            PrepareAtlas(art);
            build();
        }
        finally
        {
            // Stage locally supplied artwork for Unity without adding it to the source repository.
            AssetDatabase.DeleteAsset(Folder.TrimEnd('/'));
        }
    }

    private static Texture2D ImportTexture(string file, bool hasAlpha)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(Folder + file);
        importer.mipmapEnabled = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.maxTextureSize = 2048;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.alphaIsTransparency = hasAlpha;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(importer.assetPath);
    }

    private static void PrepareAtlas(Texture2D art)
    {
        var material = PrepareMaterial("portrait-material", "Unlit/Transparent Colored", art);
        PrepareMaterial("portrait-gray", "DTO-DISCOLOR/Grayscale", art);

        var root = new GameObject(LocalQinSkin.AtlasName);
        try
        {
            var atlas = root.AddComponent<UIAtlas>();
            atlas.spriteMaterial = material;
            // Frame the face and collar in the square thumbnail, with room for the rank badge on the right.
            var face = new Rect(344, 434, 356, 356);
            atlas.spriteList = new List<UIAtlas.Sprite>
            {
                new UIAtlas.Sprite { name = LocalQinSkin.AssetName, outer = face, inner = face }
            };
            PrefabUtility.SaveAsPrefabAsset(root, Folder + "portrait-atlas.prefab");
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
        AssetDatabase.SaveAssets();
    }

    private static Material PrepareMaterial(string name, string shaderName, Texture2D texture)
    {
        string path = Folder + name + ".mat";
        var shader = Shader.Find(shaderName);
        if (shader == null) throw new InvalidOperationException("Missing card portrait shader: " + shaderName);
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.mainTexture = texture;
        EditorUtility.SetDirty(material);
        return material;
    }
}
