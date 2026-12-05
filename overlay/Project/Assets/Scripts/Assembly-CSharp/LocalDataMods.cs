#if BNSM_SERVER
extern alias game;
using game::BscTable;
using System.Text.Json;
#else
using BscTable;
using UnityEngine;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ProtoBuf;

// Shared by the Mono/IL2CPP client and both server hosts. Packages contain data
// only. Reflection is restricted to protobuf members of these five table types.
internal static class LocalDataMods
{
    internal const string Requirement = "qingmo.data-mods";
    internal const int ApiVersion = 2, MaximumRulesBytes = 8 * 1024 * 1024;
    internal const long MaximumImageBytes = 64L * 1024 * 1024;
    private static string runtimeRoot;
    private static readonly Dictionary<(Type, string), MemberInfo> Members = new Dictionary<(Type, string), MemberInfo>();
    private static readonly Regex Segment = new Regex("\\A([A-Za-z][A-Za-z0-9_]*)(?:\\[([0-9]{1,3})\\])?\\z", RegexOptions.CultureInvariant);
    internal static string Root => runtimeRoot ?? Environment.GetEnvironmentVariable("BNSM_MOD_ROOT") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BnsmLocalGame");
    internal static void UseRoot(string root) { if (!string.IsNullOrEmpty(root)) runtimeRoot = Path.GetFullPath(root); }
    internal static string InstalledPath(string root, FileEntry file) => Path.Combine(root, "mod-data", file.Sha256);

    [Serializable] internal sealed class FileEntry
    {
        public string Path = "", Sha256 = "";
        public long Bytes;
        public int Width, Height;
    }
    [Serializable] internal sealed class Package
    {
        public FileEntry Rules;
        public FileEntry[] Assets = Array.Empty<FileEntry>();
    }
    [Serializable] internal sealed class Document
    {
        public int Schema;
        public Row[] Rows = Array.Empty<Row>();
        public Policy[] Policies = Array.Empty<Policy>();
        public Portrait[] Portraits = Array.Empty<Portrait>();
        public Skin[] Skins = Array.Empty<Skin>();
    }
    [Serializable] internal sealed class Row
    {
        public string Table = "";
        public int Id, TemplateId;
        public Field[] Fields = Array.Empty<Field>();
    }
    [Serializable] internal sealed class Field
    {
        public string Path = "", Value;
        public string[] Values;
    }
    [Serializable] internal sealed class Policy
    {
        public string Table = "", Background = "";
        public int Id, VoiceCardId;
        public string[] Flags = Array.Empty<string>();
    }
    [Serializable] internal sealed class Portrait
    {
        public int[] Cards = Array.Empty<int>();
        public string Image = "", ViewerImage = "", ThumbnailImage = "";
        public float[] Frame, Selected, Detail, Attack, Viewer, Avatar;
        public bool FitDetail;
    }
    internal sealed class InstalledPortrait
    {
        internal Portrait Definition;
        internal FileEntry Image, Viewer, Thumbnail;
        internal string Key;
    }
    [Serializable] internal sealed class Skin
    {
        public int Id, Ancestor, Price, Health, MoveResist;
        public string Name, Credit;
        public Portrait Art;
        public ModelStyle Model;
    }
    [Serializable] internal sealed class ModelStyle
    {
        public string Mesh, Groups, Atlas;
        public string[] Colors;
    }
    internal sealed class InstalledSkin
    {
        internal Skin Rule;
        internal InstalledPortrait Art;
        internal FileEntry ModelAtlas;
        internal string ModelKey => Art.Key + "Model";
        internal ItemData Item()
        {
            var item = new ItemData { Id = Rule.Id, IdAlias = Art.Key, NameAlias = Rule.Name, ItemType = ITEM_TYPE.ITEM_TYPE_CARD_SKIN };
            void Bonus(EQEFFECT_TYPE type, int value)
            {
                if (value == 0) return;
                item.AttributeValueIdType.Add(type);
                item.AttributeValueId.Add(value);
                item.AttributeUnit.Add(EQEFFECT_UNIT_TYPE.EQEFFECT_UNIT_DIFF);
            }
            Bonus(EQEFFECT_TYPE.EQEFFECT_HP, Rule.Health);
            Bonus(EQEFFECT_TYPE.EQEFFECT_IMMUNE_SWITCH, Rule.MoveResist);
            return item;
        }
        internal CardSkinData Row(CardData ancestor)
        {
            if (ancestor == null || ancestor.EvolveFirstAncestor != Rule.Ancestor || string.IsNullOrEmpty(ancestor.Minimi))
                throw Invalid("皮肤缺少对应的祖先卡牌或模型：" + Rule.Ancestor);
            return new CardSkinData { Id = Rule.Id, NameAlias = Rule.Name, IdAlias = Art.Key, SkinItemId = Rule.Id,
                SkinItemIdAlias = Art.Key, AncestorCardId = Rule.Ancestor, AncestorCardIdAlias = ancestor.IdAlias,
                Sell = true, New = true, OriginalPrice = Rule.Price, SellPrice = Rule.Price,
                CardMini = Art.Key, CardMiniAtlas = Art.Key + "Atlas", CardSmall = Art.Key, CardBig = Art.Key + "View",
                Illustrator = Rule.Credit, Minimi = Rule.Model == null ? ancestor.Minimi : ModelKey };
        }
    }
    internal sealed class Index
    {
        internal readonly Dictionary<string, Row> Rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        internal readonly Dictionary<string, Policy> Policies = new Dictionary<string, Policy>(StringComparer.Ordinal);
        internal readonly Dictionary<int, InstalledPortrait> Portraits = new Dictionary<int, InstalledPortrait>();
        internal readonly Dictionary<int, InstalledSkin> Skins = new Dictionary<int, InstalledSkin>();
    }
    private static string Key(string table, int id) => table + "/" + id.ToString(CultureInfo.InvariantCulture);
    internal static Index Active => LocalContentPackages.Data;
    internal static bool HasRow(string table, int id) => Active.Rows.ContainsKey(Key(table, id));
    internal static IEnumerable<int> RowIds(string table) => Active.Rows.Values.Where(row => row.Table == table).Select(row => row.Id);
    internal static Policy PolicyFor(string table, int id) => Active.Policies.TryGetValue(Key(table, id), out var policy) ? policy : null;
    internal static bool HasFlag(string table, int id, string flag) => PolicyFor(table, id)?.Flags.Contains(flag) == true;
    internal static InstalledPortrait PortraitFor(int id) => Active.Portraits.TryGetValue(id, out var portrait) ? portrait : null;
    internal static InstalledSkin SkinFor(int id) => id != 0 && Active.Skins.TryGetValue(id, out var skin) ? skin : null;

    internal static bool IsData(LocalContentPackages.Mod mod) => mod != null && mod.Requires == Requirement;
    internal static bool IsHash(string text) => text != null && Regex.IsMatch(text, "\\A[a-f0-9]{64}\\z");
    private static InvalidDataException Invalid(string message) => new InvalidDataException("数据模组：" + message);
    internal static void ValidatePackage(LocalContentPackages.Mod mod)
    {
        if (mod.RequiresVersion < 1 || mod.RequiresVersion > ApiVersion || mod.Data == null || mod.Patches == null || mod.Patches.Length != 0 ||
            mod.Data.Rules == null || mod.Data.Assets == null || mod.Data.Assets.Length > 64)
            throw Invalid("要求的接口版本或文件清单无效：" + mod.Id);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json" };
        void File(FileEntry entry, bool image)
        {
            if (entry == null || entry.Path == null || !Regex.IsMatch(entry.Path, "\\A[a-zA-Z0-9][a-zA-Z0-9_./-]{0,159}\\z") ||
                entry.Path.Split('/').Any(part => part == "" || part == "." || part == "..") || !names.Add(entry.Path) ||
                !IsHash(entry.Sha256) || entry.Bytes < 1 || entry.Bytes > (image ? MaximumImageBytes : MaximumRulesBytes))
                throw Invalid("文件路径、长度或校验值无效。");
            if (image && (!entry.Path.EndsWith(".png", StringComparison.Ordinal) || entry.Width < 1 || entry.Height < 1 ||
                entry.Width > 8192 || entry.Height > 8192 || (long)entry.Width * entry.Height > 32 * 1024 * 1024))
                throw Invalid("图片必须为尺寸有效的 PNG。");
            if (!image && (!entry.Path.EndsWith(".json", StringComparison.Ordinal) || entry.Width != 0 || entry.Height != 0))
                throw Invalid("规则文件必须为 JSON。");
        }
        File(mod.Data.Rules, false);
        foreach (var entry in mod.Data.Assets) File(entry, true);
    }
    internal static IEnumerable<FileEntry> Files(LocalContentPackages.Mod mod) => new[] { mod.Data.Rules }.Concat(mod.Data.Assets);
    internal static byte[] ReadVerified(string root, FileEntry entry)
    {
        string path = InstalledPath(root, entry);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length != entry.Bytes) throw Invalid("文件长度不匹配：" + entry.Path);
        using var output = new MemoryStream((int)entry.Bytes);
        VerifyStream(entry, input, output);
        return output.ToArray();
    }
    internal static void VerifyInstalled(string root, FileEntry entry)
    {
        using var input = new FileStream(InstalledPath(root, entry), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length != entry.Bytes) throw Invalid("文件长度不匹配：" + entry.Path);
        VerifyStream(entry, input);
    }
    internal static void VerifyStream(FileEntry entry, Stream input, Stream output = null)
    {
        using var sha = SHA256.Create();
        byte[] buffer = new byte[32768];
        byte[] header = new byte[33];
        long length = 0;
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (length + count > entry.Bytes) throw Invalid("文件读取长度超出声明。");
            if (length < header.Length) Array.Copy(buffer, 0, header, (int)length, Math.Min(count, header.Length - (int)length));
            sha.TransformBlock(buffer, 0, count, buffer, 0);
            output?.Write(buffer, 0, count);
            length += count;
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
        if (length != entry.Bytes || actual != entry.Sha256) throw Invalid("文件校验失败：" + entry.Path);
        if (entry.Width > 0) { if (length < 33) throw Invalid("PNG 文件不完整。"); VerifyHeader(entry, header); }
    }
    internal static void VerifyFile(FileEntry entry, byte[] bytes)
    {
        using var sha = SHA256.Create();
        string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        if (bytes.LongLength != entry.Bytes || actual != entry.Sha256) throw Invalid("文件校验失败：" + entry.Path);
        if (entry.Width > 0) VerifyHeader(entry, bytes);
    }
    private static void VerifyHeader(FileEntry entry, byte[] bytes)
        {
            uint U32(int offset) => ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) | ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
            if (bytes.Length < 33 || U32(0) != 0x89504e47 || U32(4) != 0x0d0a1a0a || U32(8) != 13 ||
                U32(12) != 0x49484452 || U32(16) != entry.Width || U32(20) != entry.Height)
                throw Invalid("PNG 尺寸与清单不一致：" + entry.Path);
    }
    internal static Document ParseDocument(string text, int apiVersion = ApiVersion)
    {
        if (text == null || Encoding.UTF8.GetByteCount(text) > MaximumRulesBytes) throw Invalid("规则文件过大。");
#if BNSM_SERVER
        using var document = JsonDocument.Parse(text);
        StrictDocument(document.RootElement);
        var result = JsonSerializer.Deserialize<Document>(text, new JsonSerializerOptions { IncludeFields = true });
#else
        var result = JsonUtility.FromJson<Document>(text);
#endif
        if (result != null)
        {
            result.Policies = result.Policies ?? Array.Empty<Policy>();
            result.Portraits = result.Portraits ?? Array.Empty<Portrait>();
            result.Skins = result.Skins ?? Array.Empty<Skin>();
            foreach (var policy in result.Policies)
                if (policy != null) { policy.Flags = policy.Flags ?? Array.Empty<string>(); policy.Background = policy.Background ?? ""; }
        }
        if (apiVersion < 2 && result?.Skins.Length > 0) throw Invalid("皮肤要求数据模组接口 2。");
        ValidateDocument(result);
        return result;
    }
    internal static void Add(Index index, LocalContentPackages.Mod mod, string root)
    {
        ValidatePackage(mod);
        var document = ParseDocument(new UTF8Encoding(false, true).GetString(ReadVerified(root, mod.Data.Rules)).TrimStart('\uFEFF'), mod.RequiresVersion);
        foreach (var asset in mod.Data.Assets) VerifyInstalled(root, asset);
        foreach (var row in document.Rows)
            if (index.Rows.ContainsKey(Key(row.Table, row.Id))) throw Invalid("多个模组修改同一数据行：" + Key(row.Table, row.Id));
            else index.Rows.Add(Key(row.Table, row.Id), row);
        foreach (var policy in document.Policies)
            if (index.Policies.ContainsKey(Key(policy.Table, policy.Id))) throw Invalid("多个模组修改同一行为：" + Key(policy.Table, policy.Id));
            else index.Policies.Add(Key(policy.Table, policy.Id), policy);
        FileEntry File(string path) => mod.Data.Assets.SingleOrDefault(asset => asset.Path == path) ?? throw Invalid("引用的素材未声明：" + path);
        InstalledPortrait Install(Portrait portrait, string suffix)
        {
            var installed = new InstalledPortrait { Definition = portrait, Image = File(portrait.Image),
                Viewer = File(string.IsNullOrEmpty(portrait.ViewerImage) ? portrait.Image : portrait.ViewerImage),
                Thumbnail = File(string.IsNullOrEmpty(portrait.ThumbnailImage) ? portrait.Image : portrait.ThumbnailImage),
                Key = "LocalModPortrait" + mod.Data.Rules.Sha256.Substring(0, 20) + "_" + suffix };
            if (portrait.Avatar[0] + portrait.Avatar[2] > installed.Thumbnail.Width || portrait.Avatar[1] + portrait.Avatar[3] > installed.Thumbnail.Height)
                throw Invalid("头像裁切超出图片边界。");
            return installed;
        }
        foreach (var portrait in document.Portraits)
        {
            var installed = Install(portrait, portrait.Cards[0].ToString(CultureInfo.InvariantCulture));
            foreach (int card in portrait.Cards)
                if (index.Portraits.ContainsKey(card)) throw Invalid("多个模组修改同一卡牌立绘：" + card);
                else index.Portraits.Add(card, installed);
        }
        foreach (var skin in document.Skins)
        {
            if (index.Skins.ContainsKey(skin.Id)) throw Invalid("多个模组声明同一皮肤：" + skin.Id);
            var atlas = string.IsNullOrEmpty(skin.Model?.Atlas) ? null : File(skin.Model.Atlas);
            if (atlas != null && (atlas.Width > 2048 || atlas.Height > 2048 || atlas.Width % 2 != 0)) throw Invalid("模型贴图尺寸无效。");
            index.Skins.Add(skin.Id, new InstalledSkin { Rule = skin, Art = Install(skin.Art, "Skin" + skin.Id), ModelAtlas = atlas });
        }
    }
    private static Type TableType(string table) => table switch
    {
        "Card" => typeof(CardData), "Skill" => typeof(SkillData), "Effect" => typeof(SkillEffectData),
        "Enchant" => typeof(SkillEnchantData), "Transcendence" => typeof(TranscendenceData),
        _ => throw Invalid("不支持的数据表：" + table)
    };
    private static string Identity(string table) => table == "Enchant" ? "SkillEnchantGroupID" : table == "Transcendence" ? "CardId" : "Id";
    internal static void ValidateDocument(Document document)
    {
        if (document == null || document.Schema != 1 || document.Rows == null || document.Policies == null || document.Portraits == null ||
            document.Skins == null || document.Rows.Length > 4096 || document.Policies.Length > 4096 || document.Portraits.Length > 128 || document.Skins.Length > 32)
            throw Invalid("规则格式或接口版本无效。");
        var owners = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (var row in document.Rows)
        {
            if (row == null || row.Id < 1 || row.TemplateId < 0 || row.Fields == null || row.Fields.Length > 2048 ||
                !owners.Add(Key(row.Table, row.Id)) || (count += row.Fields.Length) > 60000) throw Invalid("重复或无效的数据行。");
            Type type = TableType(row.Table);
            object scratch = Activator.CreateInstance(type);
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in row.Fields)
            {
                if (field == null || field.Path == Identity(row.Table) || !paths.Add(field.Path)) throw Invalid("数据字段重复或修改了编号。");
                Set(scratch, field);
            }
        }
        owners.Clear();
        foreach (var policy in document.Policies)
        {
            if (policy == null || policy.Id < 1 || policy.VoiceCardId < 0 || policy.Flags == null || policy.Flags.Length > 16 ||
                policy.Flags.Distinct(StringComparer.Ordinal).Count() != policy.Flags.Length || !owners.Add(Key(policy.Table, policy.Id)))
                throw Invalid("行为设置重复或无效。");
            string[] allowed = policy.Table switch
            {
                "Card" => new[] { "HideRelations", "ExcludeCompetitive", "RefillSpiritOnRevive", "NoUniversalFragments", "UseNativeGrowth" },
                "Skill" => new[] { "IncludeChilledCaster", "NativeBeliefTooltip" },
                "Effect" => new[] { "DispelGuard", "OpeningImmunity" },
                _ => throw Invalid("不支持的行为数据表。")
            };
            if (policy.Flags.Any(flag => !allowed.Contains(flag)) || (policy.Table != "Card" && policy.VoiceCardId != 0) ||
                policy.Background == null || policy.Background.Length > 80 ||
                (policy.Background != "" && (policy.Table != "Skill" || !Regex.IsMatch(policy.Background, "\\ASKILLBG_[A-Z0-9_]+\\z"))))
                throw Invalid("不支持的行为或图标背景。");
        }
        owners.Clear();
        foreach (var skin in document.Skins)
        {
            if (skin == null || skin.Id < 1900061000 || skin.Id > 1900099999 || skin.Ancestor < 1 || skin.Price < 1 || skin.Price > 1000000 ||
                skin.Health < 0 || skin.Health > 100000 || skin.MoveResist < 0 || skin.MoveResist > 100 ||
                string.IsNullOrWhiteSpace(skin.Name) || skin.Name.Length > 48 || skin.Credit == null || skin.Credit.Length > 64 ||
                skin.Art == null || !owners.Add(skin.Id.ToString(CultureInfo.InvariantCulture))) throw Invalid("皮肤规则重复或无效。");
            var model = skin.Model;
            if (model != null && (model.Mesh == null || !Regex.IsMatch(model.Mesh, "\\A[A-Za-z0-9_]{1,64}\\z") ||
                model.Colors == null || model.Colors.Length < 1 || model.Colors.Length > 8 ||
                model.Colors.Any(color => color == null || !Regex.IsMatch(color, "\\A[0-9A-Fa-f]{6}\\z")) ||
                model.Groups == null || model.Groups.Length < 1 || model.Groups.Length > 16000 ||
                model.Groups.Any(group => group != '-' && (group < '0' || group > '0' + model.Colors.Length))))
                throw Invalid("皮肤模型分组无效。");
        }
        owners.Clear();
        foreach (var portrait in document.Portraits)
        {
            if (portrait == null || portrait.Cards == null || portrait.Cards.Length < 1 || portrait.Cards.Length > 64 ||
                portrait.Cards.Any(id => id < 1 || !owners.Add(id.ToString(CultureInfo.InvariantCulture)))) throw Invalid("立绘卡牌编号重复或无效。");
        }
        foreach (var portrait in document.Portraits.Concat(document.Skins.Select(skin => skin.Art)))
        {
            foreach (var rect in new[] { portrait.Frame, portrait.Selected, portrait.Detail, portrait.Attack, portrait.Viewer })
                if (rect == null || rect.Length != 4 || rect.Any(number => float.IsNaN(number) || float.IsInfinity(number)) ||
                    rect[0] < 0 || rect[1] < 0 || rect[2] <= 0 || rect[3] <= 0 || rect[0] + rect[2] > 1.00001f || rect[1] + rect[3] > 1.00001f)
                    throw Invalid("立绘 UV 裁切必须位于图片范围内。");
            if (portrait.Avatar == null || portrait.Avatar.Length != 4 || portrait.Avatar.Any(value => float.IsNaN(value) || float.IsInfinity(value)) ||
                portrait.Avatar[0] < 0 || portrait.Avatar[1] < 0 || portrait.Avatar[2] <= 0 || portrait.Avatar[3] <= 0)
                throw Invalid("头像裁切无效。");
        }
    }
    internal static T Apply<T>(string table, int id, Func<int, T> original) where T : class, new()
    {
        if (!Active.Rows.TryGetValue(Key(table, id), out var patch)) return original(id);
        T template = original(patch.TemplateId > 0 ? patch.TemplateId : id);
        if (patch.TemplateId > 0 && template == null) throw Invalid("模板不存在：" + Key(table, patch.TemplateId));
        T row = template == null ? new T() : LocalHongCard.Copy(template);
        foreach (var field in patch.Fields) Set(row, field);
        Set(row, new Field { Path = Identity(table), Value = id.ToString(CultureInfo.InvariantCulture) });
        ValidateRow(row);
        return row;
    }
    internal static void ApplyTable<T>(string table, IDictionary<int, T> rows) where T : class, new()
    {
        var originals = new Dictionary<int, T>(rows);
        foreach (int id in RowIds(table)) rows[id] = Apply(table, id, key => originals.TryGetValue(key, out var item) ? item : null);
    }
    internal static IEnumerable<T> ExtraRows<T>(string table, Func<int, T> original) where T : class, new() =>
        RowIds(table).Select(id => Apply(table, id, original)).ToArray();

    internal static void ValidateReferences(Func<string, int, object> lookup)
    {
        void Need(string table, int id)
        {
            if (id > 0 && lookup(table, id) == null) throw Invalid("引用的数据不存在：" + Key(table, id));
        }
        foreach (var patch in Active.Rows.Values)
        {
            object value = lookup(patch.Table, patch.Id);
            if (value == null) throw Invalid("数据行未注册：" + Key(patch.Table, patch.Id));
            if (value is CardData card)
            {
                foreach (int id in card.ActiveSkillId.Concat(card.PassiveSkillId)) Need("Skill", id);
                foreach (int id in card.SkillEnchantGroupId) Need("Enchant", id);
            }
            if (value is SkillData skill)
                foreach (int id in skill.SkillEffectId.Concat(skill.CasterSkillEffectId)) Need("Effect", id);
            if (value is SkillEffectData effect) Need("Skill", effect.EventSkillId);
            if (value is SkillEnchantData enchant)
                foreach (var tier in enchant.SkillEnchantInfoList) { Need("Skill", tier.PrevEnchantSkillId); Need("Skill", tier.NextEnchantSkillId); }
            if (value is TranscendenceData transcendence) Need("Card", transcendence.CardId);
        }
        foreach (var policy in Active.Policies.Values) { Need(policy.Table, policy.Id); Need("Card", policy.VoiceCardId); }
        foreach (int id in Active.Portraits.Keys) Need("Card", id);
    }

    private static object Get(object owner, MemberInfo member) => member is FieldInfo field ? field.GetValue(owner) : ((PropertyInfo)member).GetValue(owner, null);
    private static Type MemberType(MemberInfo member) => member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;
    private static MemberInfo Member(Type type, string name)
    {
        lock (Members)
        {
            if (Members.TryGetValue((type, name), out var cached)) return cached;
            var member = type.GetMember(name, BindingFlags.Public | BindingFlags.Instance)
                .SingleOrDefault(item => (item is FieldInfo || item is PropertyInfo) && Attribute.IsDefined(item, typeof(ProtoMemberAttribute)))
                ?? throw Invalid("不支持的数据字段：" + type.Name + "." + name);
            Members.Add((type, name), member);
            return member;
        }
    }
    private static void Put(object owner, MemberInfo member, object value)
    {
        if (member is FieldInfo field) { if (field.IsInitOnly) throw Invalid("只读字段只能修改列表内容。"); field.SetValue(owner, value); }
        else { var property = (PropertyInfo)member; if (!property.CanWrite) throw Invalid("只读属性。"); property.SetValue(owner, value, null); }
    }
    private static object Scalar(string text, Type type)
    {
        if (text == null || text.Length > 8192) throw Invalid("字段值无效或过长。");
        try
        {
            if (type == typeof(string)) return text;
            if (type == typeof(bool)) return bool.Parse(text);
            if (type.IsEnum)
            {
                object value = Enum.Parse(type, text, false);
                if (Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0 && !Enum.IsDefined(type, value)) throw Invalid("未知枚举值：" + text);
                return value;
            }
            object number = Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
            double finite = Convert.ToDouble(number, CultureInfo.InvariantCulture);
            if (double.IsNaN(finite) || double.IsInfinity(finite)) throw Invalid("数值必须有限。");
            return number;
        }
        catch (Exception error) when (error is FormatException || error is OverflowException || error is ArgumentException || error is InvalidCastException)
        { throw Invalid("字段值类型不正确：" + text); }
    }
    private static void Set(object row, Field field)
    {
        if (field.Path == null || field.Path.Length > 180 || (field.Value == null) == (field.Values == null)) throw Invalid("字段需要 Value 或 Values。");
        string[] parts = field.Path.Split('.');
        if (parts.Length > 5) throw Invalid("数据字段层级过深。");
        object owner = row;
        for (int i = 0; i < parts.Length; i++)
        {
            var match = Segment.Match(parts[i]);
            if (!match.Success) throw Invalid("字段路径无效：" + field.Path);
            var member = Member(owner.GetType(), match.Groups[1].Value);
            Type type = MemberType(member);
            bool last = i == parts.Length - 1;
            if (match.Groups[2].Success)
            {
                if (!type.IsGenericType || !typeof(IList).IsAssignableFrom(type)) throw Invalid("字段不是列表。");
                var list = (IList)Get(owner, member);
                int index = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                if (index > 255) throw Invalid("列表索引过大。");
                Type element = type.GetGenericArguments()[0];
                while (list.Count <= index) list.Add(element == typeof(string) ? "" : Activator.CreateInstance(element));
                if (last)
                {
                    if (field.Values != null) throw Invalid("列表元素只能接收单值。");
                    list[index] = Scalar(field.Value, element);
                }
                else owner = list[index];
            }
            else if (!last) throw Invalid("嵌套字段必须指定列表索引。");
            else if (field.Values != null)
            {
                if (!type.IsGenericType || !typeof(IList).IsAssignableFrom(type) || field.Values.Length > 256) throw Invalid("列表值无效。");
                var list = (IList)Get(owner, member);
                var values = field.Values.Select(value => Scalar(value, type.GetGenericArguments()[0])).ToArray();
                list.Clear(); foreach (var value in values) list.Add(value);
            }
            else Put(owner, member, Scalar(field.Value, type));
        }
    }
    private static void ValidateRow(object row)
    {
        if (row is CardData card && (card.MaxSp < 0 || card.InitSp < 0 || card.InitSp > card.MaxSp || card.MaxSp > 10000)) throw Invalid("卡牌内力配置无效。");
        if (row is SkillEffectData effect && (effect.EffectType.Count != effect.EffectValue.Count || effect.EffectType.Count != effect.EffectRandValue.Count ||
            effect.EffectType.Count != effect.EffectValueUnit.Count || effect.EffectType.Count != effect.LvUpValue.Count || effect.EventProb < 0 || effect.EventProb > 100 ||
            effect.HitPer < 0 || effect.HitPer > 100 || effect.Duration < 0 || effect.Duration > 3600)) throw Invalid("技能效果数组、概率或持续时间无效。");
        if (row is SkillData skill && skill.CasterSkillRange.Count != skill.CasterSkillEffectId.Count) throw Invalid("施法者效果与范围数量不同。");
    }
#if BNSM_SERVER
    internal static void StrictFields(JsonElement element, string[] required, params string[] optional)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Invalid("需要对象。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
            if (!seen.Add(property.Name) || (!required.Contains(property.Name) && !optional.Contains(property.Name))) throw Invalid("重复或未知字段：" + property.Name);
        if (required.Any(name => !seen.Contains(name))) throw Invalid("缺少必需字段。");
    }
    internal static void StrictPackage(JsonElement element)
    {
        StrictFields(element, new[] { "Rules", "Assets" });
        foreach (var file in element.GetProperty("Assets").EnumerateArray().Prepend(element.GetProperty("Rules")))
            StrictFields(file, new[] { "Path", "Sha256", "Bytes" }, "Width", "Height");
    }
    private static void StrictDocument(JsonElement element)
    {
        StrictFields(element, new[] { "Schema", "Rows" }, "Policies", "Portraits", "Skins");
        foreach (var row in element.GetProperty("Rows").EnumerateArray())
        {
            StrictFields(row, new[] { "Table", "Id", "Fields" }, "TemplateId");
            foreach (var field in row.GetProperty("Fields").EnumerateArray()) StrictFields(field, new[] { "Path" }, "Value", "Values");
        }
        if (element.TryGetProperty("Policies", out var policies))
            foreach (var policy in policies.EnumerateArray()) StrictFields(policy, new[] { "Table", "Id" }, "Flags", "VoiceCardId", "Background");
        if (element.TryGetProperty("Portraits", out var portraits))
            foreach (var portrait in portraits.EnumerateArray()) StrictFields(portrait,
                new[] { "Cards", "Image", "Frame", "Selected", "Detail", "Attack", "Viewer", "Avatar" }, "ViewerImage", "ThumbnailImage", "FitDetail");
        if (element.TryGetProperty("Skins", out var skins))
            foreach (var skin in skins.EnumerateArray())
            {
                StrictFields(skin, new[] { "Id", "Ancestor", "Price", "Health", "MoveResist", "Name", "Credit", "Art" }, "Model");
                StrictFields(skin.GetProperty("Art"), new[] { "Image", "Frame", "Selected", "Detail", "Attack", "Viewer", "Avatar" }, "ViewerImage", "ThumbnailImage", "FitDetail");
                if (skin.TryGetProperty("Model", out var model)) StrictFields(model, new[] { "Mesh", "Groups", "Colors" }, "Atlas");
            }
    }
#endif
}
