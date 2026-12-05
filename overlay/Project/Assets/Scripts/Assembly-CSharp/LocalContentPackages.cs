using System;
using System.Collections.Generic;
using System.IO;
#if BNSM_SERVER
using System.Text.Json;
#else
using UnityEngine;
#endif

internal static class LocalContentPackages
{
    internal const string HongId = "qingmo.hong";
    internal const string LocalToolsId = "qingmo.local-tools";
    internal const string AdventureMaterialsId = "qingmo.adventure-material-drops";
    internal const string BaseId = "qingmo.base";
    private const int SchemaVersion = 1;
    internal const int MaximumSelectionBytes = 64 * 1024;
    internal const string DesktopSelectionVariable = "BNSM_CONTENT_SELECTION";
    private static Profile runtimeSelection;
    private static string runtimeSelectionSource;
    private static readonly Lazy<CardStoryPack> BuiltInHong = new Lazy<CardStoryPack>(LoadHong);
    private static readonly Lazy<Selection> Active = new Lazy<Selection>(() => Resolve(CurrentSelection()));

    private sealed class Selection
    {
        internal int HongDamage;
        internal bool LocalTools;
        internal bool AdventureMaterials;
        internal readonly LocalDataMods.Index Data = new LocalDataMods.Index();
    }

    [Serializable]
    internal sealed class CardStoryPack
    {
        public string Id = "";
        public int Version, CardId, FirstSkillDamageCoefficient;
        public LocalStoryChapter[] Stages = Array.Empty<LocalStoryChapter>();
    }

    [Serializable]
    internal sealed class Profile
    {
        public int Version;
        public Mod[] Mods = Array.Empty<Mod>();
    }

    [Serializable]
    internal sealed class Mod
    {
        public string Id = "", Requires = "";
        public int Version, RequiresVersion;
        public bool Disabled;
        public CardPatch[] Patches = Array.Empty<CardPatch>();
        public LocalDataMods.Package Data;
    }

    [Serializable]
    internal sealed class CardPatch
    {
        public int CardId, FirstSkillDamagePercent;
    }

    internal static LocalStoryChapter[] HongStages => BuiltInHong.Value.Stages;
    internal static int HongFirstSkillDamage => Active.Value.HongDamage;
    internal static bool LocalToolsEnabled => Active.Value.LocalTools;
    internal static int AdventureMaterialQuantityMultiplier => Active.Value.AdventureMaterials ? 150 : 1;
    internal static LocalDataMods.Index Data => Active.Value.Data;

    private static CardStoryPack LoadHong()
    {
        var pack = Read<CardStoryPack>("Hong");
        if (pack == null || pack.Id != HongId || pack.Version < 1 || pack.CardId != LocalHongCard.FirstCardId ||
            pack.FirstSkillDamageCoefficient < 1 || pack.FirstSkillDamageCoefficient > 1000 ||
            pack.Stages == null || pack.Stages.Length == 0)
            throw new InvalidDataException("Invalid built-in Hong content package");
        return pack;
    }

    internal static void UseRuntimeSelection(string json)
    {
        if (json == null || json == runtimeSelectionSource) return;
        var profile = ParseSelection(json);
        ValidateSelection(profile);
        if (Active.IsValueCreated) throw new InvalidOperationException("Content selection must be set before gameplay starts");
        runtimeSelection = profile;
        runtimeSelectionSource = json;
    }

    internal static Profile ParseSelection(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumSelectionBytes)
            throw new InvalidDataException("模组配置文件过大。");
#if BNSM_SERVER
        using var document = JsonDocument.Parse(json);
        ValidateFields(document.RootElement, "Version", "Mods");
        var mods = document.RootElement.GetProperty("Mods");
        if (mods.ValueKind != JsonValueKind.Array || mods.GetArrayLength() > 32)
            throw new InvalidDataException("模组列表格式无效。");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mod in mods.EnumerateArray())
        {
            ValidateFields(mod, "Id", "Version", "Requires", "RequiresVersion", "Patches", "?Disabled", "?Data");
            if (mod.TryGetProperty("Data", out var data) && data.ValueKind != JsonValueKind.Null)
                LocalDataMods.StrictPackage(data);
            string id = mod.GetProperty("Id").GetString();
            if (!LocalContentHandshake.IsModId(id) || id == BaseId || id == HongId || !ids.Add(id))
                throw new InvalidDataException("模组 ID 无效、保留或重复：" + id);
            var patches = mod.GetProperty("Patches");
            if (patches.ValueKind != JsonValueKind.Array || patches.GetArrayLength() > 32)
                throw new InvalidDataException("模组补丁列表无效：" + id);
            foreach (var patch in patches.EnumerateArray())
                ValidateFields(patch, "CardId", "FirstSkillDamagePercent");
        }
        return JsonSerializer.Deserialize<Profile>(json, new JsonSerializerOptions { IncludeFields = true });
#else
        var profile = JsonUtility.FromJson<Profile>(json);
        // Unity's inline serialization manufactures a Package even when Data is
        // absent or JSON null. Preserve those two cases exactly as the server
        // parser does; an explicitly supplied object still undergoes validation.
        var source = LitJson.JsonMapper.ToObject(json);
        var mods = source["Mods"];
        if (profile?.Mods != null && mods != null && mods.IsArray && mods.Count == profile.Mods.Length)
            for (int i = 0; i < profile.Mods.Length; i++)
                if (profile.Mods[i] != null && mods[i] != null && mods[i].IsObject &&
                    (!((System.Collections.IDictionary)mods[i]).Contains("Data") || mods[i]["Data"] == null))
                    profile.Mods[i].Data = null;
        return profile;
#endif
    }

    internal static string ReadConfiguration(string path, bool required = false)
    {
        try
        {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (source.Length > MaximumSelectionBytes) throw new InvalidDataException("模组配置文件过大。");
            byte[] bytes = new byte[MaximumSelectionBytes+1];
            int count = 0;
            while (count < bytes.Length)
            {
                int next = source.Read(bytes, count, bytes.Length-count);
                if (next == 0) break;
                count += next;
            }
            if (count > MaximumSelectionBytes) throw new InvalidDataException("模组配置文件过大。");
            return new System.Text.UTF8Encoding(false, true).GetString(bytes, 0, count).TrimStart('\uFEFF');
        }
        catch (FileNotFoundException) when (!required) { return null; }
        catch (DirectoryNotFoundException) when (!required) { return null; }
    }

#if BNSM_SERVER
    private static void ValidateFields(JsonElement element, params string[] fields)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("模组配置格式无效。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name) || !Array.Exists(fields, field => field.TrimStart('?') == property.Name))
                throw new InvalidDataException("模组配置包含重复或不支持的字段：" + property.Name);
        }
        foreach (var field in fields)
            if (field[0] != '?' && !seen.Contains(field))
                throw new InvalidDataException("模组配置缺少字段：" + field);
    }
#endif

    internal static Profile CurrentSelection()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string selected = Environment.GetEnvironmentVariable(DesktopSelectionVariable);
        if (!string.IsNullOrEmpty(selected)) return ParseSelection(selected);
#endif
        return runtimeSelection ?? Read<Profile>("Profile");
    }

    internal static void ValidateSelection(Profile profile, string root = null) => Resolve(profile, root);

    internal static LocalContentHandshake.Request VersionReport()
    {
        var profile = CurrentSelection();
        ValidateSelection(profile);
        return LocalContentHandshake.Create(profile, ManifestText("LocalContent/Hong"), ManifestText("LocalStoryCatalog"));
    }

    private static string ManifestText(string path)
    {
#if BNSM_SERVER
        using var stream = typeof(LocalContentPackages).Assembly.GetManifestResourceStream(path + ".json")
            ?? throw new InvalidDataException("Missing content data: " + path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
#else
        var asset = Resources.Load<TextAsset>(path);
        if (asset == null) throw new InvalidDataException("Missing content data: " + path);
        return asset.text;
#endif
    }

    private static Selection Resolve(Profile profile, string root = null)
    {
        var pack = BuiltInHong.Value;
        if (profile == null || profile.Version != SchemaVersion || profile.Mods == null)
            throw new InvalidDataException("Unsupported local content profile");
        var modIds = new HashSet<string>(StringComparer.Ordinal) { pack.Id, BaseId };
        var patchedCards = new HashSet<int>();
        int multiplier = 100;
        var selection = new Selection();
        if (profile.Mods.Length > 32) throw new InvalidDataException("最多可安装 32 个模组。");
        foreach (var mod in profile.Mods)
        {
            if (mod != null && mod.Disabled) continue;
            if (mod == null || !LocalContentHandshake.IsModId(mod.Id) ||
                !modIds.Add(mod.Id) || mod.Version < 1 || mod.Patches == null)
                throw new InvalidDataException("模组版本不兼容或编号重复：" + mod?.Id);
            if (LocalDataMods.IsData(mod))
            {
                LocalDataMods.Add(selection.Data, mod, root ?? LocalDataMods.Root);
                continue;
            }
            if (mod.Data != null) throw new InvalidDataException("这种模组不支持 Data 字段：" + mod.Id);
            if (mod.Id == LocalToolsId)
            {
                if (mod.Version != 1 || mod.Requires != BaseId || mod.RequiresVersion != 1 || mod.Patches.Length != 0)
                    throw new InvalidDataException("调试工具与大佬商店模组版本不兼容。");
                selection.LocalTools = true;
                continue;
            }
            if (mod.Id == AdventureMaterialsId)
            {
                if (mod.Version != 1 || mod.Requires != BaseId || mod.RequiresVersion != 1 || mod.Patches.Length != 0)
                    throw new InvalidDataException("冒险材料掉落模组版本不兼容。");
                selection.AdventureMaterials = true;
                continue;
            }
            if (mod.Requires != pack.Id || mod.RequiresVersion != pack.Version || mod.Patches.Length == 0)
                throw new InvalidDataException("模组版本不兼容：" + mod.Id);
            foreach (var patch in mod.Patches)
            {
                if (patch == null || patch.CardId != pack.CardId || patch.FirstSkillDamagePercent < 50 ||
                    patch.FirstSkillDamagePercent > 200 || !patchedCards.Add(patch.CardId))
                    throw new InvalidDataException("模组目标无效或同时修改了同一技能：" + mod.Id);
                multiplier = patch.FirstSkillDamagePercent;
            }
        }
        if (patchedCards.Count > 0 && (selection.Data.Rows.Count > 0 || selection.Data.Policies.Count > 0 || selection.Data.Portraits.Count > 0))
            throw new InvalidDataException("旧版玩法模组与数据模组不能同时启用，请先停用旧版玩法模组。");
        selection.HongDamage = (pack.FirstSkillDamageCoefficient * multiplier + 50) / 100;
        return selection;
    }

    private static T Read<T>(string name) where T : class
    {
        string path = "LocalContent/" + name;
#if BNSM_SERVER
        using var stream = typeof(LocalContentPackages).Assembly.GetManifestResourceStream(path + ".json")
            ?? throw new InvalidDataException("Missing content data: " + path);
        return JsonSerializer.Deserialize<T>(stream, new JsonSerializerOptions { IncludeFields = true });
#else
        var asset = Resources.Load<TextAsset>(path);
        if (asset == null) throw new InvalidDataException("Missing content data: " + path);
        return JsonUtility.FromJson<T>(asset.text);
#endif
    }
}
