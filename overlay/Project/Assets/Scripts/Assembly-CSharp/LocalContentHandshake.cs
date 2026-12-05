using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ProtoBuf;

internal static class LocalContentHandshake
{
    internal const uint Protocol = 1;
    // Bump when gameplay rules shared by a client and host change outside the content manifests.
    internal const int RulesRevision = 22;
    internal const string Missing = "外部服务器需要新版模组校验。请同时更新游戏和服务端。";

    [ProtoContract]
    internal sealed class Request
    {
        [ProtoMember(1)] public uint checkVersion;
        [ProtoMember(2)] public uint ModProtocol;
        [ProtoMember(3)] public string BaseHash;
        [ProtoMember(4)] public List<Entry> Mods = new List<Entry>();
    }

    [ProtoContract]
    internal sealed class Entry
    {
        [ProtoMember(1)] public string Id;
        [ProtoMember(2)] public int Version;
        [ProtoMember(3)] public string Hash;
    }

    [ProtoContract]
    internal sealed class Accepted
    {
        [ProtoMember(1)] public uint currentVersion;
        [ProtoMember(2)] public uint ModProtocol;
        [ProtoMember(3)] public string SelectionHash;
    }

    internal static bool IsModId(string id) => id != null && id.Length <= 80 &&
        System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[a-z][a-z0-9-]*(?:\.[a-z0-9][a-z0-9-]*)+\z");

    private static string Digest(string value)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    internal static Request Create(LocalContentPackages.Profile profile, string hong, string stories)
    {
        var request = new Request
        {
            checkVersion = 37,
            ModProtocol = Protocol,
            BaseHash = Digest(Number(RulesRevision) + "\n" + Digest(NormalizeManifest(hong)) + "\n" + Digest(NormalizeManifest(stories)))
        };
        foreach (var mod in profile.Mods.Where(mod => !mod.Disabled).OrderBy(mod => mod.Id, StringComparer.Ordinal))
        {
            var values = new List<string> { mod.Id, Number(mod.Version), mod.Requires, Number(mod.RequiresVersion) };
            foreach (var patch in mod.Patches)
            {
                values.Add(Number(patch.CardId));
                values.Add(Number(patch.FirstSkillDamagePercent));
            }
            if (mod.Data != null)
            {
                void File(LocalDataMods.FileEntry file)
                {
                    values.Add(file.Path); values.Add(file.Sha256);
                    values.Add(file.Bytes.ToString(CultureInfo.InvariantCulture));
                    values.Add(Number(file.Width)); values.Add(Number(file.Height));
                }
                values.Add("data-mods-1");
                File(mod.Data.Rules);
                foreach (var file in mod.Data.Assets.OrderBy(file => file.Path, StringComparer.Ordinal)) File(file);
            }
            request.Mods.Add(new Entry { Id = mod.Id, Version = mod.Version, Hash = Digest(string.Join("\n", values)) });
        }
        return request;
    }

    private static string NormalizeManifest(string value) => value.TrimStart('\uFEFF').Replace("\r\n", "\n");

    internal static string SelectionHash(Request report) =>
        Digest(report.BaseHash + "\n" + string.Join("\n", report.Mods.Select(mod => mod.Id + "\t" + Number(mod.Version) + "\t" + mod.Hash)));

    internal static string Mismatch(Request player, Request server)
    {
        if (player == null || player.ModProtocol == 0) return Missing;
        if (player.ModProtocol != Protocol || player.checkVersion != server.checkVersion)
            return "联机协议版本不一致，请更新客户端和服务端。";
        if (!IsHash(player.BaseHash) || player.Mods == null || player.Mods.Count > 32)
            return "客户端模组清单无效，请在战灵助手中检查配置。";
        var supplied = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var mod in player.Mods)
        {
            if (mod == null || !IsModId(mod.Id) || mod.Version < 1 || !IsHash(mod.Hash) || supplied.ContainsKey(mod.Id))
                return "客户端模组清单无效，请在战灵助手中检查配置。";
            supplied.Add(mod.Id, mod);
        }
        if (player.BaseHash != server.BaseHash)
            return "基础玩法内容版本不一致，请使用服务端配套的客户端。";
        var changes = new List<string>();
        foreach (var expected in server.Mods)
        {
            if (!supplied.TryGetValue(expected.Id, out var actual))
                changes.Add($"缺少：{expected.Id} v{expected.Version}");
            else
            {
                if (actual.Version != expected.Version) changes.Add($"版本不同：{expected.Id}（本机 v{actual.Version}，服务端 v{expected.Version}）");
                else if (actual.Hash != expected.Hash) changes.Add($"内容不同：{expected.Id} v{expected.Version}");
                supplied.Remove(expected.Id);
            }
        }
        foreach (var extra in supplied.Values.OrderBy(mod => mod.Id, StringComparer.Ordinal))
            changes.Add($"多启用：{extra.Id} v{extra.Version}");
        if (changes.Count == 0) return null;
        return "模组配置与服务器不一致。请在战灵助手调整后重新启动游戏。\n" +
            string.Join("\n", changes.Take(6)) + (changes.Count > 6 ? $"\n另有 {changes.Count-6} 项差异。" : "");
    }

    private static bool IsHash(string value) => value != null && value.Length == 64 &&
        value.All(character => character >= '0' && character <= '9' || character >= 'a' && character <= 'f');
}
