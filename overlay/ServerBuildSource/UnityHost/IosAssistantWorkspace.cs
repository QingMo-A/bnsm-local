using System.IO.Compression;
using System.Text.Json;
using Bnsm.Server;

namespace Bnsm.UnityHost;

// Only the game writes its private workspace. The assistant submits one bounded
// request at a time through the provisioned App Group.
public sealed class IosAssistantWorkspace(string sharedRoot, string gameRoot)
{
    private readonly ManagedSaveWorkspace saves = new(Path.Combine(gameRoot, "Saves"));
    private string ModPath => Path.Combine(gameRoot, "mods.json");
    private bool HasSaves => File.Exists(Path.Combine(saves.Root, "workspace.json"));
    private string PathFor(string name) => Path.Combine(sharedRoot, name);

    public void Process()
    {
        Directory.CreateDirectory(sharedRoot);
        string request = PathFor("request.json"), processing = PathFor("processing.json");
        if (File.Exists(processing))
            Complete(processing, false, "上次处理被中断。请先刷新确认结果，再重新提交。");
        if (File.Exists(request))
        {
            File.Move(request, processing);
            bool success = false;
            string message;
            try
            {
                using var document = ParseFile(processing, 4096);
                message = Execute(document.RootElement);
                success = true;
            }
            catch (Exception error) { message = "操作失败：" + error.Message; }
            Complete(processing, success, message);
        }
        Publish();
    }

    public void Publish()
    {
        if (!Directory.Exists(sharedRoot)) return;
        object? profiles = null;
        if (HasSaves)
        {
            var listing = saves.Execute("list");
            profiles = new
            {
                activeProfileId = listing.GetProperty("activeProfileId").GetString(),
                profiles = listing.GetProperty("profiles").EnumerateArray().Select(profile => new
                {
                    Id = profile.GetProperty("Id").GetString(),
                    Name = profile.GetProperty("Name").GetString()
                }).ToArray()
            };
        }
        var mods = ReadMods();
        Write("snapshot.json", new { version = 1, profiles, mods = mods.Mods });
    }

    private string Execute(JsonElement request)
    {
        if (request.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("请更新战灵助手。");
        string nonce = RequestId(request), action = request.GetProperty("action").GetString() ?? "";
        string? id = Value(request, "target"), name = Value(request, "name");
        switch (action)
        {
            case "new":
                if (HasSaves) saves.Execute("new", name: name);
                else saves.Execute("rename", name: name ?? "新的冒险");
                return "新存档已选中。";
            case "rename":
            case "switch":
                saves.Execute(action, id, name);
                return "存档设置已应用。";
            case "archive":
                var archived = saves.Execute("archive", id);
                PublishBackup(archived.GetProperty("backup").GetString()!, nonce);
                return "存档已归档，备份已保留。";
            case "backup":
                PublishBackup(saves.Execute("backup", id).GetProperty("path").GetString()!, nonce);
                return "已创建独立备份。";
            case "import":
                bool first = !HasSaves;
                string imported = ImportSave(PathFor(nonce + ".input"), name);
                if (first) saves.Execute("switch", imported);
                return "已导入为独立存档，已有存档和原备份均保留。";
            case "modImport":
            case "modEnable":
            case "modDisable":
            case "modRemove":
            case "modLoad":
                ManageMods(action, id, PathFor(nonce + ".input"));
                return "模组配置已应用。";
            default:
                throw new InvalidDataException("不支持的助手操作。");
        }
    }

    private string ImportSave(string input, string? name)
    {
        using var source = OpenBounded(input, 128 * 1024 * 1024);
        using var archive = new ZipArchive(source, ZipArchiveMode.Read);
        if (archive.GetEntry("archive.json") is not null)
        {
            return ImportedId(input, name);
        }
        var nested = archive.Entries.Where(entry => entry.FullName == "save.bnsm-save.zip").ToArray();
        if (nested.Length != 1 || nested[0].Length <= 0 || nested[0].Length > 64 * 1024 * 1024)
            throw new InvalidDataException("请使用存档 ZIP 或包含一份存档的存档与日志总包。");
        string temp = Path.Combine(gameRoot, Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var destination = File.Create(temp))
            using (var backup = nested[0].Open())
                CopyBounded(backup, destination, 64 * 1024 * 1024);
            return ImportedId(temp, name);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private string ImportedId(string archive, string? name) =>
        saves.Execute("import", name: name, file: archive).GetProperty("profile").GetProperty("Id").GetString()!;

    private void PublishBackup(string archive, string nonce)
    {
        string folder = PathFor("Backups");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(archive)) +
            "-" + nonce + ".bnsm-save.zip");
        string temporary = target + ".part";
        try
        {
            File.Copy(archive, temporary);
            File.Move(temporary, target);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private LocalContentPackages.Profile ReadMods()
    {
        string? text = LocalContentPackages.ReadConfiguration(ModPath);
        return text is null ? new LocalContentPackages.Profile { Version = 1 } : LocalContentPackages.ParseSelection(text);
    }

    private void ManageMods(string action, string? id, string input)
    {
        var profile = ReadMods();
        var mods = profile.Mods.ToList();
        if (action == "modImport")
        {
            var archive = LocalModArchive.Read(input);
            var imported = archive.Mod;
            var installed = mods.Find(mod => mod.Id == imported.Id);
            if (installed != null && installed.Version >= imported.Version)
                throw new InvalidDataException("此模组已安装。");
            if (installed != null) mods.Remove(installed);
            archive.InstallArtwork(gameRoot);
            imported.Disabled = installed?.Disabled ?? true;
            mods.Add(imported);
        }
        else if (action == "modLoad")
        {
            string text = LocalContentPackages.ReadConfiguration(input, true)!;
            var selection = LocalContentPackages.ParseSelection(text);
            if (selection.Mods.Any(mod => mod.Disabled)) throw new InvalidDataException("配置只能包含启用的模组。");
            LocalContentPackages.ValidateSelection(selection, gameRoot);
            foreach (var mod in mods) mod.Disabled = true;
            foreach (var mod in selection.Mods)
            {
                mods.RemoveAll(item => item.Id == mod.Id);
                mods.Add(mod);
            }
        }
        else
        {
            var mod = mods.SingleOrDefault(item => item.Id == id) ?? throw new InvalidDataException("找不到该模组。");
            if (action == "modRemove") mods.Remove(mod);
            else mod.Disabled = action == "modDisable";
        }
        profile.Mods = mods.OrderBy(mod => mod.Id, StringComparer.Ordinal).ToArray();
        LocalContentPackages.ValidateSelection(profile, gameRoot);
        LocalModArchive.RequireArtwork(gameRoot, profile.Mods);
        string json = JsonSerializer.Serialize(profile, Json);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > LocalContentPackages.MaximumSelectionBytes)
            throw new InvalidDataException("模组配置过大。");
        WriteFile(ModPath, json);
    }

    private void Complete(string file, bool success, string message)
    {
        string id = "";
        try
        {
            using var document = ParseFile(file, 4096);
            id = RequestId(document.RootElement);
        }
        catch (Exception error) when (error is IOException || error is JsonException ||
            error is ArgumentException || error is InvalidOperationException || error is KeyNotFoundException) { }
        string result = PathFor("result.json");
        bool alreadyReported = false;
        if (id.Length > 0 && File.Exists(result))
        {
            try
            {
                using var previous = ParseFile(result, 4096);
                alreadyReported = Value(previous.RootElement, "id") == id;
            }
            catch (Exception error) when (error is IOException || error is JsonException || error is InvalidOperationException) { }
        }
        if (!alreadyReported) Write("result.json", new { id, success, message });
        if (id.Length > 0) File.Delete(PathFor(id + ".input"));
        File.Delete(file);
    }

    private static string? Value(JsonElement request, string key) =>
        request.TryGetProperty(key, out var value) ? value.GetString() : null;
    private static string RequestId(JsonElement request)
    {
        string? id = Value(request, "id");
        if (id is null || !Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("助手请求编号无效。");
        return id;
    }

    private static JsonDocument ParseFile(string path, int limit)
    {
        using var source = OpenBounded(path, limit);
        return JsonDocument.Parse(source);
    }

    private static FileStream OpenBounded(string path, int limit)
    {
        var stream = File.OpenRead(path);
        if (stream.Length > 0 && stream.Length <= limit) return stream;
        stream.Dispose();
        throw new InvalidDataException("文件大小超出支持范围。");
    }

    private static void CopyBounded(Stream source, Stream destination, int limit)
    {
        byte[] buffer = new byte[65536];
        int total = 0, count;
        while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += count;
            if (total > limit) throw new InvalidDataException("文件解压大小超出支持范围。");
            destination.Write(buffer, 0, count);
        }
    }

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private void Write(string name, object value) => WriteFile(PathFor(name), JsonSerializer.Serialize(value, Json));
    private static void WriteFile(string destination, string value)
    {
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, value);
            Bnsm.UnityCompat.Api.Move(temp, destination, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
