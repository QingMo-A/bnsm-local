using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BscTable;
using UnityEngine;

internal static class LocalModPortraits
{
    private static readonly Dictionary<string, Texture2D> Images = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<string, UIAtlas> Atlases = new Dictionary<string, UIAtlas>();
    private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
    private static readonly Dictionary<string, GameObject> Models = new Dictionary<string, GameObject>();
    private static GameObject modelStorage;
    private static Rect Rect(float[] values) => new Rect(values[0], values[1], values[2], values[3]);

    internal static void ApplyToCard(CardData card)
    {
        if (card == null) return;
        var portrait = LocalDataMods.PortraitFor(card.Id);
        if (portrait == null) return;
        card.CardSmall = card.CardMini = card.CardBattle = portrait.Key;
        card.CardBig = portrait.Key + "View";
        card.CardMiniAtlas = card.CardBattleAtlas = portrait.Key + "Atlas";
    }
    private static Texture2D Image(LocalDataMods.InstalledPortrait portrait, string role)
    {
        string key = portrait.Key + role;
        if (Images.TryGetValue(key, out var image)) return image;
        var source = role == "View" ? portrait.Viewer : role == "Thumb" ? portrait.Thumbnail : portrait.Image;
        byte[] bytes = LocalDataMods.ReadVerified(LocalDataMods.Root, source);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!texture.LoadImage(bytes, true)) { UnityEngine.Object.Destroy(texture); throw new InvalidDataException("模组 PNG 无法解码：" + source.Path); }
        texture.name = key;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Images.Add(key, texture);
        return texture;
    }
    private static Material Material(LocalDataMods.InstalledPortrait portrait, bool gray)
    {
        string key = portrait.Key + (gray ? "Gray" : "Normal");
        if (Materials.TryGetValue(key, out var material)) return material;
        var shader = Shader.Find(gray ? "DTO-DISCOLOR/Grayscale" : "Unlit/Transparent Colored");
        material = new Material(shader) { mainTexture = Image(portrait, "Thumb"), hideFlags = HideFlags.HideAndDontSave };
        Materials.Add(key, material);
        return material;
    }
    internal static UnityEngine.Object Load(string path, Type requested)
    {
        string name = Path.GetFileName(path.Replace('\\', '/'));
        if (!name.StartsWith("LocalModPortrait", StringComparison.Ordinal)) return null;
        var skinModel = LocalDataMods.Active.Skins.Values.FirstOrDefault(item => item.Rule.Model != null && name == item.ModelKey);
        if (skinModel != null) return LoadModel(skinModel, requested);
        var portrait = LocalDataMods.Active.Portraits.Values.Concat(LocalDataMods.Active.Skins.Values.Select(skin => skin.Art))
            .FirstOrDefault(item => name == item.Key || name == item.Key + "View" ||
            name == item.Key + "Atlas" || name == item.Key + "Atlas_Gray");
        if (portrait == null) return null;
        if (name == portrait.Key || name == portrait.Key + "View")
        {
            var texture = Image(portrait, name.EndsWith("View", StringComparison.Ordinal) ? "View" : "Face");
            return requested == typeof(UnityEngine.Object) || requested.IsInstanceOfType(texture) ? texture : null;
        }
        bool gray = name.EndsWith("_Gray", StringComparison.Ordinal);
        if (requested == typeof(Material) || path.IndexOf("/materials/", StringComparison.OrdinalIgnoreCase) >= 0 || gray) return Material(portrait, gray);
        if (!Atlases.TryGetValue(portrait.Key, out var atlas))
        {
            var owner = new GameObject(portrait.Key + "Atlas") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(owner);
            atlas = owner.AddComponent<UIAtlas>();
            atlas.etc1Alpha = false;
            atlas.coordinates = UIAtlas.Coordinates.Pixels;
            atlas.spriteMaterial = Material(portrait, false);
            var avatar = Rect(portrait.Definition.Avatar);
            atlas.spriteList = new List<UIAtlas.Sprite> { new UIAtlas.Sprite { name = portrait.Key, outer = avatar, inner = avatar } };
            Atlases.Add(portrait.Key, atlas);
        }
        return requested == typeof(GameObject) ? (UnityEngine.Object)atlas.gameObject : atlas;
    }
    private static UnityEngine.Object LoadModel(LocalDataMods.InstalledSkin skin, Type requested)
    {
        if (!Models.TryGetValue(skin.ModelKey, out var model))
        {
            var rule = skin.Rule.Model;
            var card = Singleton<DataTable>.Instance.GetCardData(skin.Rule.Ancestor, true);
            var original = Resources.Load<GameObject>(Global.minimiPrefabPath + card.Minimi);
            var source = original == null ? null : original.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(renderer => renderer.sharedMesh != null && renderer.sharedMesh.name == rule.Mesh);
            if (source == null || source.sharedMesh.subMeshCount != 1 || source.sharedMaterial == null)
                throw new InvalidDataException("皮肤模型不匹配角色骨架：" + skin.Rule.Name);
            var triangles = source.sharedMesh.triangles;
            if (triangles.Length != rule.Groups.Length * 3)
                throw new InvalidDataException("皮肤模型不匹配角色网格：" + skin.Rule.Name);
            var subMeshes = Enumerable.Range(0, rule.Colors.Length + 1).Select(_ => new List<int>()).ToArray();
            for (int i = 0; i < rule.Groups.Length; i++)
            {
                if (rule.Groups[i] == '-') continue;
                var indices = subMeshes[rule.Groups[i] - '0'];
                for (int j = 0; j < 3; j++) indices.Add(triangles[3 * i + j]);
            }
            if (modelStorage == null)
            {
                modelStorage = new GameObject("Local Skin Model Templates");
                modelStorage.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(modelStorage);
            }
            model = UnityEngine.Object.Instantiate(original, modelStorage.transform, false);
            model.name = skin.ModelKey;
            var body = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(renderer => renderer.sharedMesh == source.sharedMesh);
            var mesh = UnityEngine.Object.Instantiate(source.sharedMesh);
            mesh.name = skin.ModelKey;
            if (skin.ModelAtlas != null)
                MapOutfitAtlas(mesh, subMeshes[subMeshes.Length - 1]);
            mesh.subMeshCount = subMeshes.Length;
            var materials = new Material[subMeshes.Length];
            materials[0] = source.sharedMaterial;
            for (int i = 0; i < subMeshes.Length; i++)
            {
                mesh.SetTriangles(subMeshes[i], i, false);
                if (i == 0) continue;
                var tile = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                if (i == subMeshes.Length - 1 && skin.ModelAtlas != null)
                {
                    if (!tile.LoadImage(LocalDataMods.ReadVerified(LocalDataMods.Root, skin.ModelAtlas), true))
                        throw new InvalidDataException("模型贴图 PNG 无法解码。");
                    tile.wrapMode = TextureWrapMode.Clamp;
                }
                else
                {
                    ColorUtility.TryParseHtmlString("#" + rule.Colors[i - 1], out var color);
                    tile.SetPixel(0, 0, color);
                    tile.Apply(false, true);
                }
                materials[i] = new Material(source.sharedMaterial) { mainTexture = tile };
            }
            body.sharedMesh = mesh;
            body.sharedMaterials = materials;
            Models.Add(skin.ModelKey, model);
        }
        if (requested == typeof(GameObject) || requested == typeof(UnityEngine.Object)) return model;
        return typeof(Component).IsAssignableFrom(requested) ? model.GetComponent(requested) : null;
    }

    private static void MapOutfitAtlas(Mesh mesh, List<int> triangles)
    {
        var bounds = mesh.bounds;
        var vertices = mesh.vertices.ToList();
        var normals = mesh.normals.ToList();
        var weights = mesh.boneWeights.ToList();
        var bindposes = mesh.bindposes;
        var uv = mesh.uv.ToList();
        var mapped = new Dictionary<(int, bool), int>();
        for (int i = 0; i < triangles.Count; i += 3)
        {
            bool front = normals[triangles[i]].y + normals[triangles[i + 1]].y + normals[triangles[i + 2]].y < 0;
            for (int k = i; k < i + 3; k++)
            {
                int index = triangles[k];
                if (!mapped.TryGetValue((index, front), out int copy))
                {
                    mapped[(index, front)] = copy = vertices.Count;
                    Vector3 p = vertices[index];
                    vertices.Add(p);
                    normals.Add(normals[index]);
                    weights.Add(weights[index]);
                    float u = Mathf.InverseLerp(bounds.min.x, bounds.max.x, p.x);
                    float v = Mathf.InverseLerp(bounds.min.z, bounds.max.z, p.z);
                    uv.Add(new Vector2((front ? 0f : .5f) + .5f * Mathf.Lerp(.002f, .998f, u), v));
                }
                triangles[k] = copy;
            }
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv);
        mesh.boneWeights = weights.ToArray();
        mesh.bindposes = bindposes;
        mesh.bounds = bounds;
    }

    internal static LocalDataMods.InstalledPortrait Find(CardData card, int skinId)
    {
        if (card == null) return null;
        if (skinId == 0) return LocalDataMods.PortraitFor(card.Id);
        var skin = LocalDataMods.SkinFor(skinId);
        return skin?.Rule.Ancestor == card.EvolveFirstAncestor ? skin.Art : null;
    }

    internal static bool Apply(UITexture widget, CardData card, int skinId, Rect area, bool fullBody, bool selected, bool detail, bool attack)
    {
        var portrait = Find(card, skinId);
        if (portrait == null) return false;
        var rule = portrait.Definition;
        var texture = Image(portrait, fullBody ? "View" : "Face");
        Rect crop = Rect(fullBody ? rule.Viewer : selected ? rule.Selected : attack ? rule.Attack : detail ? rule.Detail : rule.Frame);
        widget.dynamicMainTextureName = portrait.Key + (fullBody ? "View" : "");
        widget.mainTexture = texture;
        widget.uvRect = crop;
        float aspect = texture.width * crop.width / (texture.height * crop.height);
        if (selected || fullBody || attack || detail && rule.FitDetail)
        {
            widget.FitPortrait(area, aspect, selected ? 1f : 0f);
            widget.SetPortraitFade(selected, followCard: selected);
        }
        else widget.CoverPortrait(area, crop, aspect, detail);
        return true;
    }
    internal static CardLayout Layout(CardData card, int skinId)
    {
        var portrait = Find(card, skinId);
        if (portrait == null) return null;
        Rect crop = Rect(portrait.Definition.Frame);
        return new CardLayout { CardName = portrait.Key, CropOffset_X = crop.x, CropOffset_Y = crop.y,
            CropTilling_X = crop.width, CropTilling_Y = crop.height, ListOffset_X = crop.x, ListOffset_Y = crop.y,
            ListTilling_X = crop.width, ListTilling_Y = crop.height, NonCropPos_X = 0, NonCropPos_Y = 0 };
    }
}
