using System.Text.Json;

internal static class ContentModWorkspace
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private static string StatePath(string root) => Path.Combine(root, "mods.json");

    internal static string? ReadSelection(string root) => LocalContentPackages.ReadConfiguration(StatePath(root));

    internal static string RuntimeSelection()
    {
        var profile = LocalContentPackages.CurrentSelection();
        LocalContentPackages.ValidateSelection(profile);
        return JsonSerializer.Serialize(new LocalContentPackages.Profile
        {
            Version = profile.Version,
            Mods = profile.Mods.Where(mod => !mod.Disabled).ToArray()
        }, Json);
    }

    internal static object Execute(string root, string action, string? id, string? archive)
    {
        string? content = ReadSelection(root);
        var profile = content == null ? new LocalContentPackages.Profile { Version = 1 } :
            LocalContentPackages.ParseSelection(content);
        if (profile == null || profile.Version != 1 || profile.Mods == null ||
            profile.Mods.Length > 32 || profile.Mods.Any(mod => mod == null || string.IsNullOrEmpty(mod.Id)) ||
            profile.Mods.Select(mod => mod.Id).Distinct(StringComparer.Ordinal).Count() != profile.Mods.Length)
            throw new InvalidDataException("模组列表格式无效。");
        var mods = profile.Mods.ToList();
        if (action == "list") return new { mods = mods.Select(mod => new {
            id = mod.Id, name = mod.Id == LocalContentPackages.LocalToolsId ? "调试工具与大佬商店" :
                mod.Id == LocalContentPackages.AdventureMaterialsId ? "冒险材料掉落 ×150" : mod.Id,
            version = mod.Version, enabled = !mod.Disabled
        }) };
        if (action == "import")
        {
            var incoming = LocalModArchive.Read(archive ?? throw new ArgumentException("需要模组文件路径。"));
            var mod = incoming.Mod;
            var installed = mods.Find(item => item.Id == mod.Id);
            if (installed != null && installed.Version >= mod.Version)
                throw new InvalidDataException("已安装该模组。");
            if (installed == null && mods.Count >= 32) throw new InvalidDataException("最多可安装 32 个模组。");
            if (installed != null) mods.Remove(installed);
            incoming.InstallArtwork(root);
            mod.Disabled = installed?.Disabled ?? true;
            mods.Add(mod);
        }
        else
        {
            var mod = mods.Find(item => item.Id == id) ?? throw new InvalidDataException("模组已移除，请刷新列表。");
            switch (action)
            {
                case "enable": mod.Disabled = false; break;
                case "disable": mod.Disabled = true; break;
                case "remove": mods.Remove(mod); break;
                default: throw new ArgumentException("未知模组操作。");
            }
        }
        profile.Mods = mods.OrderBy(mod => mod.Id, StringComparer.Ordinal).ToArray();
        if (action == "enable" || action == "import")
        {
            LocalContentPackages.ValidateSelection(profile, root);
            LocalModArchive.RequireArtwork(root, profile.Mods);
        }
        string path = StatePath(root), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(stream, profile, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return new { saved = true };
    }
}
