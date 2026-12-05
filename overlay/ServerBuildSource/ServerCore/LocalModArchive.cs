using System.IO.Compression;
using System.Text;
using System.Text.Json;

internal sealed class LocalModArchive(LocalContentPackages.Mod mod, string? dataArchive = null)
{
    internal LocalContentPackages.Mod Mod => mod;


    internal static LocalModArchive Read(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length == 0) throw new InvalidDataException("所选模组 ZIP 为空。");
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        var entry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("模组 ZIP 缺少根目录的 manifest.json。");
        if (zip.Entries.Count is < 1 or > 66 || zip.Entries.Select(item => item.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
            throw new InvalidDataException("模组 ZIP 包含重复或过多文件。");
        string text = new UTF8Encoding(false, true).GetString(ReadEntry(entry, LocalContentPackages.MaximumSelectionBytes)).TrimStart('\uFEFF');
        using var manifest = JsonDocument.Parse(text);
        if (manifest.RootElement.TryGetProperty("Disabled", out _)) throw new InvalidDataException("ZIP 清单不应指定启用状态。");
        var mod = LocalContentPackages.ParseSelection("{\"Version\":1,\"Mods\":[" + text + "]}").Mods.Single();
        if (LocalDataMods.IsData(mod))
        {
            LocalDataMods.ValidatePackage(mod);
            var expectedFiles = LocalDataMods.Files(mod).ToArray();
            if (zip.Entries.Count != expectedFiles.Length + 1) throw new InvalidDataException("模组文件与清单不一致。");
            foreach (var file in expectedFiles)
            {
                var item = zip.GetEntry(file.Path) ?? throw new InvalidDataException("模组缺少文件：" + file.Path);
                if (file == mod.Data.Rules)
                {
                    byte[] bytes = ReadEntry(item, checked((int)file.Bytes));
                    LocalDataMods.VerifyFile(file, bytes);
                    LocalDataMods.ParseDocument(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
                }
                else
                {
                    using var image = item.Open();
                    LocalDataMods.VerifyStream(file, image);
                }
            }
            return new LocalModArchive(mod, path);
        }
        LocalContentPackages.ValidateSelection(new LocalContentPackages.Profile { Version = 1, Mods = [mod] });
        if (zip.Entries.Count != 1)
            throw new InvalidDataException("这种模组只支持 manifest.json。");
        return new LocalModArchive(mod);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length < 1 || entry.Length > limit) throw new InvalidDataException("模组文件过大或为空。");
        using var input = entry.Open();
        using var output = new MemoryStream((int)entry.Length);
        byte[] buffer = new byte[32768];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("模组文件超过大小上限。");
            output.Write(buffer, 0, count);
        }
        if (output.Length != entry.Length) throw new InvalidDataException("模组文件长度不匹配。");
        return output.ToArray();
    }

    internal void InstallArtwork(string root)
    {
        if (dataArchive != null)
        {
            using var source = File.OpenRead(dataArchive);
            using var zip = new ZipArchive(source, ZipArchiveMode.Read);
            foreach (var file in LocalDataMods.Files(mod))
            {
                string target = LocalDataMods.InstalledPath(root, file), pending = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                try
                {
                    var entry = zip.GetEntry(file.Path) ?? throw new InvalidDataException("模组文件在导入期间改变。");
                    using (var input = entry.Open())
                    using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        LocalDataMods.VerifyStream(file, input, output);
                        output.Flush(flushToDisk: true);
                    }
                    File.Move(pending, target, overwrite: true);
                }
                finally { if (File.Exists(pending)) File.Delete(pending); }
            }
            return;
        }
    }

    internal static void RequireArtwork(string root, IEnumerable<LocalContentPackages.Mod> mods)
    {
        var data = new LocalDataMods.Index();
        foreach (var mod in mods.Where(mod => !mod.Disabled && LocalDataMods.IsData(mod))) LocalDataMods.Add(data, mod, root);
    }
}
