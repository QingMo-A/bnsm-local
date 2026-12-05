extern alias game;
using System.Globalization;
using System.Text.Json;
using ProtoBuf;

internal sealed class DedicatedPlayerCommands(LocalRuntime runtime, string contentRoot)
{
    private const int HistoryLimit = 128;
    private BscTable.LocalTextDataTable? itemText;

    internal object Run(Guid requestId, string[] args)
    {
        try
        {
            return args[0] switch
            {
                "status" when args.Length == 1 => new
                {
                    ok = true, status = "ready", processId = Environment.ProcessId,
                    players = runtime.Store.All().Count, residents = runtime.Router.Bots.All().Count,
                    connections = runtime.ActiveGameConnections, directoryPort = runtime.DirectoryPort
                },
                "save" when args.Length == 1 => Save(),
                "players" => ListPlayers(string.Join(" ", args.Skip(1))),
                "items" when args.Length > 1 => ListItems(string.Join(" ", args.Skip(1))),
                "player" when args.Length == 2 => new { ok = true, player = PlayerInfo(Find(args[1])) },
                "audit" when args.Length == 2 => new
                {
                    ok = true, history = Find(args[1]).AdminCommands.Values.TakeLast(20).Reverse().ToArray()
                },
                "give" or "level" or "currency" => Change(requestId, args),
                "invite" when args.Length <= 2 => ConfigureCredential(args.Length == 2 ? Find(args[1]) : null, issue: true),
                "revoke" when args.Length == 2 => ConfigureCredential(Find(args[1]), issue: false),
                _ => Failure("指令或参数无效。输入 help 查看用法。")
            };
        }
        catch (ArgumentException error) { return Failure(error.Message); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Dedicated admin save or catalog failure: " + error.Message);
            return Failure("服务端文件操作失败，请查看开服窗口或日志。");
        }
    }

    internal static object Failure(string message) => new { ok = false, message };

    private LocalPlayer Find(string target)
    {
        var player = uint.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out uint uid)
            ? runtime.Store.Find(uid)
            : runtime.Store.All().FirstOrDefault(candidate => candidate.Account == target);
        return player ?? throw new ArgumentException("找不到已登录过的玩家。请使用准确的 UID 或完整账号。");
    }

    private static object PlayerInfo(LocalPlayer player) => new
    {
        uid = player.Uid, nickname = player.Nickname, account = player.Account, level = player.Level,
        exp = player.Exp, gold = player.Gold, cash = player.CashPoint
    };

    private object ListPlayers(string query) => new
    {
        ok = true,
        players = runtime.Store.All().Where(player => query.Length == 0 ||
            player.Uid.ToString(CultureInfo.InvariantCulture) == query ||
            player.Nickname.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            player.Account.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(player => player.Uid).Take(100).Select(PlayerInfo).ToArray()
    };

    private object ListItems(string query)
    {
        const int limit = 50;
        itemText ??= LoadItemText();
        bool byId = int.TryParse(query, NumberStyles.None, CultureInfo.InvariantCulture, out int itemId);
        var matches = runtime.Catalog.ItemsById.Values.Where(item => !byId || item.Id == itemId)
            .Select(item => new
            {
                id = item.Id, name = itemText.GetItem(item.NameAlias)?.Text ?? item.NameAlias,
                alias = item.NameAlias, type = item.ItemType.ToString()
            }).Where(item => byId || item.name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.alias.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                item.alias.Equals(query, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .ThenBy(item => item.name.Length).ThenBy(item => item.id).Take(limit + 1).ToArray();
        return new { ok = true, items = matches.Take(limit).ToArray(), truncated = matches.Length > limit };
    }

    private BscTable.LocalTextDataTable LoadItemText()
    {
        string folder = Path.Combine(contentRoot, "LocalServer/data/tables");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        int localizedId = game::CUtil.GenerateHashKey("TextLocalDataTable_zh_CN");
        string file = manifest.RootElement.EnumerateArray().Single(row => row.GetProperty("id").GetInt32() == localizedId)
            .GetProperty("name").GetString()!;
        using var input = File.OpenRead(Path.Combine(folder, file + ".pb"));
        var texts = Serializer.Deserialize<BscTable.LocalTextDataTable>(input);
        texts.MakeMap();
        return texts;
    }

    private object Save()
    {
        runtime.Store.Checkpoint();
        return new { ok = true, message = "玩家存档已同步到磁盘。" };
    }

    private object ConfigureCredential(LocalPlayer? player, bool issue)
    {
        if (!runtime.Router.RequiresExternalCredential)
            return Failure("请先为独立服务端配置 TLS 证书。");
        string? credential = issue ? System.Security.Cryptography.RandomNumberGenerator.GetHexString(64) : null;
        string? hash = credential == null ? null : ProtocolRouter.HashExternalCredential(credential);
        if (player == null)
            player = runtime.Store.GetOrCreate("bnsm-" + Guid.NewGuid().ToString("N"), hash);
        else
        {
            string? previous = player.ExternalCredentialHash;
            player.ExternalCredentialHash = hash;
            try { runtime.Store.Save(); }
            catch { player.ExternalCredentialHash = previous; throw; }
            runtime.Router.RevokeExternalSession(player.Uid);
        }
        return new { ok = true, uid = player.Uid, account = player.Account, credential,
            message = issue ? "连接凭据仅在本次显示，请私下交给玩家。" : "连接凭据和会话已撤销。" };
    }

    private object Change(Guid requestId, string[] args)
    {
        if (requestId == Guid.Empty || args.Length < 2) return Failure("请指定玩家和有效的指令参数。");
        var player = Find(args[1]);
        string command = string.Join(" ", new[] { args[0], player.Uid.ToString(CultureInfo.InvariantCulture) }.Concat(args.Skip(2)));
        var history = player.AdminCommands;
        if (history.TryGetValue(requestId, out var existing))
            return existing.Command == command
                ? new { ok = true, uid = player.Uid, receipt = existing, replayed = true }
                : Failure("同一请求编号已经用于另一条指令。");

        var change = args[0] switch
        {
            "give" when args.Length == 4 => runtime.Router.PrepareAdminItemGrant(player, Positive(args[2]), Positive(args[3])),
            "level" when args.Length == 3 => PrepareLevel(player, (uint)Positive(args[2])),
            "currency" when args.Length == 4 => PrepareCurrency(player, args[2], args[3]),
            _ => throw new ArgumentException("指令参数无效。输入 help 查看用法。")
        };
        var receipt = new LocalAdminReceipt(command, change.Before, change.After, ProtocolRouter.Now);
        var evicted = history.Count >= HistoryLimit ? history.First() : default;
        var revisions = (player.AccountRevision, player.InventoryRevision);
        try
        {
            change.Apply();
            if (args[0] == "give") player.InventoryRevision = checked(player.InventoryRevision + 1);
            else player.AccountRevision = checked(player.AccountRevision + 1);
            if (evicted.Key != Guid.Empty) history.Remove(evicted.Key);
            history.Add(requestId, receipt);
            runtime.Store.Save();
        }
        catch
        {
            change.Undo();
            (player.AccountRevision, player.InventoryRevision) = revisions;
            history.Remove(requestId);
            if (evicted.Key != Guid.Empty) history.TryAdd(evicted.Key, evicted.Value);
            throw;
        }
        return new { ok = true, uid = player.Uid, receipt, replayed = false };
    }

    private static int Positive(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
            ? parsed : throw new ArgumentException("物品 ID、数量或等级必须是正整数。");

    private PlayerAdminChange PrepareLevel(LocalPlayer player, uint level)
    {
        uint cap = ProgressionRules.PlayerMax(runtime.Catalog);
        if (level < player.Level || level > cap)
            throw new ArgumentException($"目标等级须在当前 {player.Level} 级至 {cap} 级之间。");
        if (player.ActiveStage != null || player.ActiveBattleStamp != 0 || player.Competitive.ActiveMode != 0)
            throw new ArgumentException("玩家正在战斗，请在战斗结束后升等级。");
        if (player.TrainingSlots.Values.Any(slot => slot.CardSequence != 0))
            throw new ArgumentException("请先结束或领取修炼，再升级。");

        var old = (player.Level, player.Exp, player.Stamina, player.SkillPoint);
        return new PlayerAdminChange(old.Level, level,
            () => ProgressionRules.SetPlayerLevel(runtime.Catalog, player, level, clampResources: false),
            () => (player.Level, player.Exp, player.Stamina, player.SkillPoint) = old);
    }

    private static PlayerAdminChange PrepareCurrency(LocalPlayer player, string currency, string amount)
    {
        bool gold = currency == "gold";
        if (!gold && currency != "cash" ||
            !int.TryParse(amount, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int delta) || delta == 0)
            throw new ArgumentException("货币用 gold 或 cash 指定，数量用非零有符号整数。");
        uint before = gold ? player.Gold : player.CashPoint;
        long after = (long)before + delta;
        if (after is < 0 or > int.MaxValue) throw new ArgumentException("余额不能为负，也不能超过客户端显示上限。");
        void Set(uint value)
        {
            if (gold) player.Gold = value;
            else player.CashPoint = value;
        }
        return new PlayerAdminChange(before, after, () => Set((uint)after), () => Set(before));
    }
}
