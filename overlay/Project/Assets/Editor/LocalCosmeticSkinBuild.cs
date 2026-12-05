using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class LocalCosmeticSkinBuild
{
    internal static void WithPortraits(Action build)
    {
        var created = new List<string>();
        try
        {
            foreach (var entry in LocalCosmeticSkins.Entries)
            {
                string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceArt/CosmeticSkins/", entry.Asset + ".png"));
                if (!File.Exists(source)) throw new FileNotFoundException("Cosmetic illustration missing", source);
                string folder = "Assets/Resources/" + entry.ResourceRoot;
                if (Directory.Exists(folder)) throw new InvalidOperationException("Generated cosmetic folder already exists: " + folder);
                Directory.CreateDirectory(folder); created.Add(folder.TrimEnd('/'));
                string image = folder + entry.Asset + ".png";
                File.Copy(source, image);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(image);
                importer.mipmapEnabled = false; importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed; importer.maxTextureSize = 2048;
                importer.wrapMode = TextureWrapMode.Clamp; importer.alphaIsTransparency = true; importer.SaveAndReimport();
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(image);
                Material Make(string name, string shader)
                {
                    var material = new Material(Shader.Find(shader)) { mainTexture = texture };
                    AssetDatabase.CreateAsset(material, folder + name + ".mat"); return material;
                }
                var normal = Make("portrait-material", "Unlit/Transparent Colored");
                Make("portrait-gray", "DTO-DISCOLOR/Grayscale");
                var owner = new GameObject(entry.AtlasName);
                try
                {
                    var atlas = owner.AddComponent<UIAtlas>(); atlas.spriteMaterial = normal;
                    atlas.spriteList = new List<UIAtlas.Sprite> { new UIAtlas.Sprite { name = entry.Asset, outer = entry.Avatar, inner = entry.Avatar } };
                    PrefabUtility.SaveAsPrefabAsset(owner, folder + "portrait-atlas.prefab");
                }
                finally { UnityEngine.Object.DestroyImmediate(owner); }
            }
            AssetDatabase.SaveAssets();
            LocalQinSkinBuild.WithPortraits(build);
        }
        finally { foreach (string folder in created) AssetDatabase.DeleteAsset(folder); }
    }
}
