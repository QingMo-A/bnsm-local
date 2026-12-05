using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using live2d;

public static class LocalHelperWindwrapBuild
{
    const string Outfit = "Assets/Resources/helper/LocalWindwrap/";
    static string Evidence => Path.GetFullPath(Path.Combine(Application.dataPath, "../../Verification/helper-windwrap"));
    static string Art(string name) => Path.GetFullPath(Path.Combine(Application.dataPath, "../../SourceArt/HelperWindwrap", name));

    static Live2DModelSetting Native(char letter) => AssetDatabase
        .LoadAssetAtPath<GameObject>($"Assets/Resources/helper/1004{char.ToLowerInvariant(letter)}/1004{letter}_00.prefab")
        .GetComponent<Live2DModelSetting>();

    [Serializable] sealed class ModelMesh { public float[] uv, points; public int[] triangles; }
    [Serializable] sealed class ModelInfo { public float width, height; public List<ModelMesh> parts; }

    static ModelInfo ReadMeshes(Live2DModelSetting source)
    {
        var model = Live2DModelUnityCustom.loadModel(source.modelFile.bytes);
        model.update();
        var parts = new List<ModelMesh>();
        for (int i = 0; i < 512; i++)
        {
            object mesh;
            try { mesh = model.getDrawData(i); }
            catch (ArgumentOutOfRangeException) { break; }
            catch (IndexOutOfRangeException) { break; }
            if (mesh == null) break;
            var uvReader = Array.Find(mesh.GetType().GetMethods(), method => method.ReturnType == typeof(float[]) && method.GetParameters().Length == 0);
            var uv = (float[])uvReader.Invoke(mesh, null);
            parts.Add(new ModelMesh {uv = uv,
                points = model.getTransformedPoints(i), triangles = Array.ConvertAll(model.getIndexArray(i), value => (int)value)});
        }
        return new ModelInfo {width = model.getCanvasWidth(), height = model.getCanvasHeight(), parts = parts};
    }

    public static void Inspect()
    {
        Directory.CreateDirectory(Evidence);
        foreach (char letter in "ABC")
            File.WriteAllText(Path.Combine(Evidence, letter + "-mesh.json"), JsonUtility.ToJson(ReadMeshes(Native(letter))));
    }

    [MenuItem("Local/Helper trial/Bake Windwrap")]
    public static void Bake()
    {
        Directory.CreateDirectory(Outfit);
        Directory.CreateDirectory(Evidence);
        using (var concept = new TextureFile(Art("白练行风-服装设定.png")))
        {
            Bake('B', "molly", "MollyWindwrap", "白练行风-茉莉试装-收短下摆.png", 62, concept.Texture);
            Bake('A', "miko", "MikoWindwrap", "miko-fitting.png", 71, concept.Texture);
            Bake('C', "sophia", "SophiaWindwrap", "sophia-fitting.png", 77, concept.Texture);
        }
    }

    static void Bake(char letter, string key, string prefab, string fitting, int partCount, Texture2D concept)
    {
        var source = Native(letter);
        var model = ReadMeshes(source);
        if (model.parts.Count != partCount || model.width != 800f || model.height != 1200f)
            throw new InvalidDataException("Windwrap garment coordinates do not match " + key);

        using (var color = new TextureFile(AssetDatabase.GetAssetPath(source.materials[0].mainTexture)))
        using (var alpha = new TextureFile(AssetDatabase.GetAssetPath(source.materials[0].GetTexture("_SubTex"))))
        using (var paint = new TextureFile(Art(fitting)))
        {
            var colors = color.Texture.GetPixels32();
            var masks = alpha.Texture.GetPixels32();
            int size = color.Texture.width;
            if (size != 1024 || color.Texture.height != size || alpha.Texture.width != size || alpha.Texture.height != size)
                throw new InvalidDataException("Unexpected Windwrap texture dimensions: " + key);

            void Paint(int[] parts, Func<int, float, float, Color, Color> sample)
            {
                int[] edgeNeighbors = {-1, 1, -size, size};
                foreach (int id in parts)
                {
                    var painted = new Dictionary<int, Color32>();
                    VisitTexels(model.parts[id], size, (index, point) =>
                    {
                        // These normalized coordinates match the orthographic fitting renders.
                        float x = .5f + (point.x / model.width - .5f) / 1.08f;
                        float y = .5f + (point.y - .5f * model.height) / model.width / 1.44f;
                        painted[index] = sample(id, x, y, colors[index]);
                    });
                    // Extend color under the original mask before runtime bilinear sampling.
                    foreach (var pixel in painted)
                    {
                        int index = pixel.Key;
                        if (masks[index].r == 0) continue;
                        colors[index] = pixel.Value;
                        foreach (int offset in edgeNeighbors)
                        {
                            int neighbor = index + offset;
                            if ((uint)neighbor < masks.Length && masks[neighbor].r == 0)
                                colors[neighbor] = pixel.Value;
                        }
                    }
                }
            }

            void Hide(int[] parts)
            {
                foreach (int id in parts)
                    VisitTexels(model.parts[id], size, (index, _) => masks[index] = new Color32(0, 0, 0, 255));
            }

            if (letter == 'B')
            {
                Paint(new[] {14, 11, 12, 15, 16, 17}, (id, x, y, original) => MollyBody(paint.Texture, concept, id, x, y, original));
                Paint(new[] {19, 20}, (_, x, y, original) => MollyCuff(paint.Texture, x, y, original));
                Hide(new[] {10, 13});
            }
            else if (letter == 'A')
            {
                Paint(new[] {19, 20, 21, 22, 24, 26}, (id, x, y, original) => MikoBody(paint.Texture, id, x, y, original));
                Paint(new[] {25, 27, 30}, (id, x, y, _) => MikoSleeve(paint.Texture, id, x, y));
                Hide(new[] {23, 28});
            }
            else
            {
                Paint(new[] {9, 10, 12, 16, 19, 24}, (id, x, y, original) => SophiaBody(paint.Texture, id, x, y, original));
                Hide(new[] {11, 13, 18, 20, 21, 25, 26});
            }

            color.Texture.SetPixels32(colors);
            alpha.Texture.SetPixels32(masks);
            color.Texture.Apply();
            alpha.Texture.Apply();
            SaveTexture(color.Texture, Outfit + key + "-atlas.png");
            SaveTexture(alpha.Texture, Outfit + key + "-atlas-alpha.png");
        }

        string materialPath = Outfit + key + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(source.materials[0]);
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Outfit + key + "-atlas.png");
        material.SetTexture("_SubTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Outfit + key + "-atlas-alpha.png"));
        EditorUtility.SetDirty(material);

        var instance = UnityEngine.Object.Instantiate(source.gameObject);
        try
        {
            instance.name = prefab;
            instance.transform.localPosition = Vector3.zero;
            var variant = instance.GetComponent<Live2DModelSetting>();
            variant.materials = new List<Material>{material};
            PrefabUtility.SaveAsPrefabAsset(instance, Outfit + prefab + ".prefab");
            AssetDatabase.SaveAssets();
            LocalHelperTrialBuild.Render(variant, Path.Combine(Evidence, key + "-front.png"), 0);
            LocalHelperTrialBuild.Render(variant, Path.Combine(Evidence, key + "-turn-left.png"), -25, 1.4f);
            LocalHelperTrialBuild.Render(variant, Path.Combine(Evidence, key + "-turn-right.png"), 25, 4.2f);
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }

    static Color Fabric(Texture2D art, float x, float y) => art.GetPixelBilinear(x, 1f-y);
    static float Ramp(float from, float to, float value) => Mathf.InverseLerp(from, to, value);

    static Color MollyBody(Texture2D art, Texture2D concept, int part, float x, float y, Color original)
    {
        if (part == 17)
        {
            // This arm UV is mirrored. Sample inside the shoulder and arm, away from the hair and wrap.
            Color highlight = Fabric(art, .627f, .483f);
            Color skin = Color.Lerp(highlight, original, Ramp(.463f,.545f,y) * .8f);
            return Color.Lerp(skin, MollyShoulder(art, x, y), 1f-Ramp(.411f,.463f,y));
        }
        if (y < .446f)
        {
            return MollyShoulder(art, x, y);
        }
        if (y >= .644f)
        {
            // Take the trousers and sash from the unobstructed design, behind the animated arms.
            float fabricX = .330f+(x-.5f)*.70f;
            float fabricY = .338f+(y-.644f)*1.02f;
            Color cloth = Fabric(concept, fabricX, fabricY);
            return y > .84f && Mathf.Min(cloth.r,cloth.g,cloth.b) > .38f
                ? Fabric(concept, fabricX-.038f, fabricY) : cloth;
        }
        return Fabric(art, Mathf.Clamp(x, .355f, .645f), y);
    }

    static Color MollyShoulder(Texture2D art, float x, float y)
    {
        // All three pieces use the same collarbone shading. The painted skin ends inside its silhouette.
        float halfWidth = Mathf.Lerp(.026f, .119f, Ramp(.388f,.431f,y));
        return Fabric(art, .50f+Mathf.Clamp((x-.50f)*.85f,-halfWidth,halfWidth), Mathf.Clamp(y,.372f,.443f));
    }

    static Color MollyCuff(Texture2D art, float x, float y, Color original)
    {
        if (y < .671f || y > .835f) return original;
        float t = Ramp(.671f, .835f, y);
        // Map the wraps along the forearm's taper. The ivory ends both finish above the hand mesh.
        float center = Mathf.Lerp(.595f, .558f, t);
        float across = Mathf.Clamp((x-center)/.036f, -1f, 1f);
        float sampleY = Mathf.Lerp(.666f, .830f, t);
        float sampleX = Mathf.Lerp(.597f, .555f, t)+across*.013f;
        return Color.Lerp(original, Fabric(art, sampleX, sampleY), Mathf.Min(Ramp(.671f,.675f,y),1f-Ramp(.831f,.835f,y)));
    }

    static Color MikoBody(Texture2D art, int part, float x, float y, Color original)
    {
        if (part == 20 && y < .376f) return original;
        float sampleY = y < .665f
            ? Mathf.Lerp(.29f, .49f, Ramp(.362f,.665f,y))
            : Mathf.Lerp(.49f, .845f, Ramp(.665f,1.07f,y));
        float extent = Mathf.Lerp(.035f, .101f, Ramp(.37f,.43f,y));
        if (y > .665f) extent = Mathf.Lerp(.101f,.136f,Ramp(.665f,.88f,y));
        Color torso = Fabric(art, .50f+Mathf.Clamp((x-.504f)*.83f,-extent,extent), sampleY);
        if (part != 19) return torso;
        float towardSleeve = Ramp(.117f,.161f,Mathf.Abs(x-.502f));
        return Color.Lerp(torso, MikoSleeve(art, x < .5f ? 27 : 25, x, y), towardSleeve);
    }

    static Color MikoSleeve(Texture2D art, int part, float x, float y)
    {
        bool right = part != 27;
        float t = Ramp(.438f, .898f, y);
        float center = Mathf.Lerp(.645f,.697f,t);
        float rightX = right ? x : 1f-x;
        float fabricCenter = Mathf.Lerp(.605f,.660f,t);
        float across = Mathf.Clamp((rightX-center)*.26f, -.013f, .013f);
        float sampleX = fabricCenter + across;
        float sampleY = Mathf.Lerp(.346f,.590f,t);
        Color sleeve = Fabric(art, right ? sampleX : 1f-sampleX, sampleY);
        if (y > .56f) return sleeve;
        Color shoulder = Fabric(art, .5f+(right ? 1f : -1f)*(.118f+across*.52f),
            Mathf.Lerp(.377f,.403f,Ramp(.382f,.56f,y)));
        return Color.Lerp(shoulder, sleeve, Mathf.SmoothStep(0f,1f,Ramp(.48f,.56f,y)));
    }

    static Color SophiaBody(Texture2D art, int part, float x, float y, Color original)
    {
        if (part == 12 && y < .390f && Mathf.Abs(x-.5f) < .046f) return original;
        if (part == 16 || part == 24)
        {
            // This UV is shared across mirrored legs. Both use the same indigo textile.
            return Fabric(art, .464f-Mathf.Clamp(Mathf.Abs(x-.5f)*.50f,0f,.099f),
                Mathf.Lerp(.83f,.99f,Ramp(.81f,1.12f,y)));
        }
        float sampleX = .50f+Mathf.Clamp((x-.50f)*.75f, -.170f, .170f);
        Color sample = Fabric(art, sampleX, Mathf.Clamp(y,.393f,.99f));
        // The outside of the upper shoulder stays on the skin side of the fitting boundary.
        if (y < .47f && sample.r < .46f)
            sample = Fabric(art, Mathf.Lerp(sampleX,.50f,.25f), Mathf.Max(.406f,y));
        return sample;
    }

    static void SaveTexture(Texture2D texture, string path)
    {
        File.WriteAllBytes(path, texture.EncodeToPNG());
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.mipmapEnabled = false;
        importer.maxTextureSize = 1024;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    static void VisitTexels(ModelMesh mesh, int size, Action<int,Vector2> write)
    {
        var vertices = mesh.triangles;
        Vector2 Read(float[] values, int index) => new Vector2(values[index*2],values[index*2+1]);
        float Cross(Vector2 a, Vector2 b) => a.x*b.y-a.y*b.x;
        for (int i = 0; i < vertices.Length; i += 3)
        {
            int ai = vertices[i], bi = vertices[i+1], ci = vertices[i+2];
            var a = Read(mesh.uv, ai)*size;
            var b = Read(mesh.uv, bi)*size;
            var c = Read(mesh.uv, ci)*size;
            float area = Cross(b-a,c-a);
            if (Mathf.Abs(area) < .0001f) continue;
            int left = Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.x,b.x,c.x)));
            int right = Mathf.Min(size-1,Mathf.CeilToInt(Mathf.Max(a.x,b.x,c.x)));
            int top = Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.y,b.y,c.y)));
            int bottom = Mathf.Min(size-1,Mathf.CeilToInt(Mathf.Max(a.y,b.y,c.y)));
            var pa = Read(mesh.points, ai);
            var pb = Read(mesh.points, bi);
            var pc = Read(mesh.points, ci);
            for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++)
            {
                var p = new Vector2(x+.5f,y+.5f);
                float wb = Cross(p-a,c-a)/area;
                float wc = Cross(b-a,p-a)/area;
                float wa = 1f-wb-wc;
                if (wa >= 0 && wb >= 0 && wc >= 0) write((size-1-y)*size+x,pa*wa+pb*wb+pc*wc);
            }
        }
    }

    sealed class TextureFile : IDisposable
    {
        internal readonly Texture2D Texture = new Texture2D(2,2,TextureFormat.RGBA32,false);
        internal TextureFile(string path)
        {
            if (!Texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException(path);
        }
        public void Dispose() { UnityEngine.Object.DestroyImmediate(Texture); }
    }
}
