extern alias game;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using ProtoBuf;

internal static class DataModRegression
{
    internal static void Schema(string output)
    {
        var tables = new Dictionary<string, Dictionary<string, string>>();
        var enums = new Dictionary<string, Dictionary<string, long>>();
        void EnumType(Type type) => enums[type.Name] = Enum.GetNames(type).ToDictionary(name => name,
            name => Convert.ToInt64(Enum.Parse(type, name), CultureInfo.InvariantCulture));
        foreach (var entry in new[] { ("Card", typeof(game::BscTable.CardData)), ("Skill", typeof(game::BscTable.SkillData)),
            ("Effect", typeof(game::BscTable.SkillEffectData)), ("Enchant", typeof(game::BscTable.SkillEnchantData)), ("Transcendence", typeof(game::BscTable.TranscendenceData)) })
        {
            var fields = new Dictionary<string, string>();
            void Walk(Type type, string prefix)
            {
                foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance).Where(member => member.GetCustomAttribute<ProtoMemberAttribute>() != null))
                {
                    Type value = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
                    string path = prefix + member.Name;
                    if (value.IsGenericType && value.GetGenericTypeDefinition() == typeof(List<>))
                    {
                        Type element = value.GetGenericArguments()[0];
                        if (element.IsEnum) EnumType(element);
                        if (!element.IsPrimitive && !element.IsEnum && element != typeof(string)) { Walk(element, path + "[]."); continue; }
                        fields[path] = "List:" + element.Name;
                    }
                    else { fields[path] = value.Name; if (value.IsEnum) EnumType(value); }
                }
            }
            Walk(entry.Item2, "");
            tables[entry.Item1] = fields;
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { Schema = 1, Tables = tables, Enums = enums }, new JsonSerializerOptions { WriteIndented = true }));
    }

    internal static void Run(string folder)
    {
        string storage = Path.Combine(Path.GetTempPath(), "workspace-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        var options = new JsonSerializerOptions { IncludeFields = true };
        string text = File.ReadAllText(Path.Combine(folder, "manifest.json"));
        var manifest = JsonSerializer.Deserialize<LocalContentPackages.Mod>(text, options)!;
        LocalDataMods.ValidatePackage(manifest);
        foreach (var file in LocalDataMods.Files(manifest))
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(folder, file.Path));
            LocalDataMods.VerifyFile(file, bytes);
            string target = LocalDataMods.InstalledPath(storage, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, bytes);
        }
        LocalDataMods.UseRoot(storage);
        var profile = new LocalContentPackages.Profile { Version = 1, Mods = [manifest] };
        LocalContentPackages.UseRuntimeSelection(JsonSerializer.Serialize(profile, options));
        var catalog = new GameCatalog(Path.Combine(Directory.GetCurrentDirectory(), "WindowsPreview"));
        var document = LocalDataMods.ParseDocument(File.ReadAllText(Path.Combine(folder, manifest.Data.Rules.Path)));
        int checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); checks++; }
        foreach (var row in document.Rows)
        {
            object actual = row.Table switch
            {
                "Card" => catalog.RequireCard(row.Id), "Skill" => catalog.Skills[row.Id], "Effect" => catalog.SkillEffects[row.Id],
                "Enchant" => catalog.SkillEnchants[row.Id], "Transcendence" => catalog.Transcendence.Single(item => item.CardId == row.Id),
                _ => throw new InvalidDataException(row.Table)
            };
            var fields = DataModFields.Fields(actual).Select(field => JsonSerializer.SerializeToElement(field)).ToDictionary(field => field.GetProperty("Path").GetString()!);
            foreach (var expected in row.Fields)
            {
                Check(fields.TryGetValue(expected.Path, out var value), row.Table + "/" + row.Id + "/" + expected.Path);
                if (expected.Values != null) Check(value.GetProperty("Values").EnumerateArray().Select(item => item.GetString()).SequenceEqual(expected.Values), expected.Path);
                else Check(value.GetProperty("Value").GetString() == expected.Value, row.Table + "/" + row.Id + "/" + expected.Path);
            }
        }
        var builder = new LocalBotBuilder(catalog);
        for (int seed = 0; seed < 16; seed++)
            Check(builder.Build((uint)(910000 + seed), "数据模组测试", "legend", "burst", seed, ProtocolRouter.Now).Profile.CardIds
                .All(id => !LocalModCardRules.ExcludeCompetitive((int)id)), "Bot policies " + seed);
        var original = LocalContentPackages.VersionReport();
        var changed = JsonSerializer.Deserialize<LocalContentPackages.Profile>(JsonSerializer.Serialize(profile, options), options)!;
        changed.Mods[0].Data.Rules.Sha256 = new string('a', 64);
        var other = LocalContentHandshake.Create(changed, "{}", "{}");
        var sameBase = LocalContentHandshake.Create(profile, "{}", "{}");
        Check(LocalContentHandshake.Mismatch(other, sameBase)?.Contains("内容不同") == true, "Rules hash participates in same-version handshake");
        void Reject(Action action, string label)
        {
            bool rejected = false;
            try { action(); } catch (Exception error) when (error is InvalidDataException || error is JsonException) { rejected = true; }
            Check(rejected, label);
        }
        Reject(() => LocalDataMods.ParseDocument("{\"Schema\":1,\"Rows\":[],\"Rows\":[]}"), "Duplicate rules properties");
        Reject(() => LocalDataMods.ParseDocument("{\"Schema\":1,\"Rows\":[{\"Table\":\"Card\",\"Id\":10131,\"Fields\":[{\"Path\":\"Unknown\",\"Value\":\"1\"}]}]}"), "Unknown protobuf member");
        Reject(() => LocalDataMods.ParseDocument("{\"Schema\":1,\"Rows\":[{\"Table\":\"Effect\",\"Id\":1,\"Fields\":[{\"Path\":\"Duration\",\"Value\":\"NaN\"}]}]}"), "Nonfinite values");
        Reject(() => LocalDataMods.ParseDocument("{\"Schema\":1,\"Rows\":[{\"Table\":\"Skill\",\"Id\":1,\"Fields\":[{\"Path\":\"SkillEffectId[999]\",\"Value\":\"1\"}]}]}"), "Unbounded list index");
        var broken = JsonSerializer.Deserialize<LocalContentPackages.Mod>(text, options)!;
        broken.Data.Rules.Path = "../rules.json";
        Reject(() => LocalDataMods.ValidatePackage(broken), "Path traversal");
        Reject(() => LocalDataMods.Add(LocalDataMods.Active, manifest, storage), "Conflicting package row");
        Console.WriteLine(JsonSerializer.Serialize(new { passed = true, checks, rows = document.Rows.Length, storage, ruleHash = manifest.Data.Rules.Sha256 }));
    }
}
