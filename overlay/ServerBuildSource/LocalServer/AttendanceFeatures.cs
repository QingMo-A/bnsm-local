using System.Text.Json;
using System.Globalization;
using ProtoBuf;

/// <summary>
/// 签到（月度 + 短期）与运营活动的全部服务端规则。
///
/// 月度签到：客户端自己读 <c>RewardLoginDataTable</c> 渲染格子，但**能否领取、领哪一格、
/// 今天还能不能领**完全由服务端下发的 <c>PKAttendanceInfo</c> 决定。三个状态的确切含义
/// （依据 <c>BscDailyEventPopup.OnEventClickItem</c> 与 <c>PlayerInfoEx.AttendanceRwardStatus</c>）：
///   NONE   —— 今天还没领普档，客户端允许领 <c>loginRewardList[totalAttendanceDay]</c>
///   NORMAL —— 今天已领普档，且该格 <c>VipLevel&gt;0</c> 并达到玩家 VIP，客户端允许**再领一次同一格**
///   VIP    —— 今天没有可领的了
///
/// 客户端的亮格提示与领奖接口使用同一套日期和可领取判断。
/// </summary>
internal sealed class AttendanceRules
{
    public sealed class RewardSpec
    {
        public string Type { get; set; } = "";
        public uint Id { get; set; }
        public int Count { get; set; }
    }

    public sealed class DaySpec
    {
        public List<RewardSpec> Rewards { get; set; } = [];
    }

    public sealed class OperationSpec
    {
        public uint Id { get; set; }
        public string Type { get; set; } = "";
        public int Value { get; set; }
        public string Start { get; set; } = "";
        public string End { get; set; } = "";
    }

    private sealed class ShortTermSpec
    {
        public string Title { get; set; } = "";
        public List<DaySpec> Days { get; set; } = [];
    }

    private sealed class OperationGroup
    {
        public List<OperationSpec> Items { get; set; } = [];
    }

    private sealed class Root
    {
        public ShortTermSpec ShortTerm { get; set; } = new();
        public OperationGroup Operations { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public IReadOnlyList<DaySpec> ShortTermDays { get; }
    public IReadOnlyList<OperationSpec> Operations { get; }
    private readonly Dictionary<int, BscTable.RewardLoginData> monthlyRows = [];

    public AttendanceRules(string root)
    {
        string path = Path.Combine(root, "LocalServer/data/attendance.json");
        Root config = File.Exists(path)
            ? JsonSerializer.Deserialize<Root>(File.ReadAllText(path), Json) ?? new Root()
            : new Root();
        ShortTermDays = config.ShortTerm.Days;
        Operations = config.Operations.Items;
        var table = ReadTable<BscTable.RewardLoginDataTable>(root, "RewardLoginDataTable");
        if (table != null)
            foreach (var row in table.List)
                if (DateTime.TryParseExact(row.OpenDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    monthlyRows.TryAdd(date.Year * 100 + date.Month, row);
    }

    private static T? ReadTable<T>(string root, string name) where T : class
    {
        string path = Path.Combine(root, "LocalServer/data/tables", name + ".pb");
        if (!File.Exists(path)) return null;
        using var input = File.OpenRead(path);
        return Serializer.Deserialize<T>(input);
    }

    /// <summary>UTC+8 的日序号，与 <c>RefreshTime</c> 里的日界一致。</summary>
    public static ulong DayIndex(ulong now) => (now + 8 * 3600) / 86400;

    internal static DateTime CalendarDate(ulong now) => DateTimeOffset.FromUnixTimeSeconds((long)now).UtcDateTime.AddHours(8).Date;

    internal bool ResourceAllOpen(ulong now)
    {
        // Match PlayerInfoEx.GetOperationValue: first matching operation, inclusive
        // absolute dates in server time (UTC+8). The client receives these same specs.
        var spec = Operations.FirstOrDefault(x => EffectiveOperation(x) && x.Type is "RESOURCE_STAGE_ALL_OPEN" or "EVENT_OPERATION_TYPE_RESOURCE_STAGE_ALL_OPEN");
        if (spec == null) return false;
        const string format = "yyyy-MM-dd HH:mm:ss";
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (!DateTime.TryParseExact(spec.Start, format, culture, System.Globalization.DateTimeStyles.None, out var start) ||
            !DateTime.TryParseExact(spec.End, format, culture, System.Globalization.DateTimeStyles.None, out var end)) return false;
        var serverTime = DateTimeOffset.FromUnixTimeSeconds((long)now).UtcDateTime.AddHours(8);
        return start <= serverTime && serverTime <= end;
    }

    // The recovery seed used an 80-year all-open placeholder. It is not a live
    // limited event. Keep real dated events without altering packaged catalogs.
    internal static bool EffectiveOperation(OperationSpec spec)
    {
        if (OperationName(spec.Type) is "NORMAL_BATTLE_ITEM_DROP" or "HARD_BATTLE_ITEM_DROP" or "LEGEND_BATTLE_ITEM_DROP")
            return spec.Value is >= 2 and <= 150 && TryOperationWindow(spec, out _, out _);
        if(spec.Type is not ("RESOURCE_STAGE_ALL_OPEN" or "EVENT_OPERATION_TYPE_RESOURCE_STAGE_ALL_OPEN"))return true;
        return TryOperationWindow(spec,out var a,out var b)&&(b-a).TotalDays<=366;
    }

    private static string OperationName(string type) => type.StartsWith("EVENT_OPERATION_TYPE_", StringComparison.Ordinal)
        ? type.Substring("EVENT_OPERATION_TYPE_".Length) : type;

    private static bool TryOperationWindow(OperationSpec spec, out DateTime start, out DateTime end)
    {
        const string format = "yyyy-MM-dd HH:mm:ss";
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var style = System.Globalization.DateTimeStyles.None;
        bool startValid = DateTime.TryParseExact(spec.Start, format, culture, style, out start);
        return DateTime.TryParseExact(spec.End, format, culture, style, out end) && startValid && end >= start;
    }

    internal int AdventureDropChanceMultiplier(BscTable.GAME_DIFFICULTY difficulty, bool dungeon, ulong now)
    {
        string type = dungeon ? "HARD_BATTLE_ITEM_DROP" : difficulty switch {
            BscTable.GAME_DIFFICULTY.DIFFICULTY_NORMAL => "NORMAL_BATTLE_ITEM_DROP",
            BscTable.GAME_DIFFICULTY.DIFFICULTY_HARD => "HARD_BATTLE_ITEM_DROP",
            BscTable.GAME_DIFFICULTY.DIFFICULTY_LEGEND => "LEGEND_BATTLE_ITEM_DROP",
            _ => ""
        };
        if (type.Length == 0) return 1;
        // Match the first published row and inclusive UTC+8 window used by the client.
        var spec = Operations.FirstOrDefault(x => OperationName(x.Type) == type && EffectiveOperation(x));
        if (spec == null || !TryOperationWindow(spec, out var start, out var end)) return 1;
        var time = DateTimeOffset.FromUnixTimeSeconds((long)now).UtcDateTime.AddHours(8);
        return start <= time && time <= end ? spec.Value : 1;
    }

    public BscTable.RewardLoginData? MonthlyRow(ulong now) => MonthlyRow(CalendarDate(now));

    private BscTable.RewardLoginData? MonthlyRow(DateTime date) => monthlyRows.GetValueOrDefault(date.Year * 100 + date.Month);

    internal readonly record struct MonthlyState(uint Days, AttendanceRewardStatus Status, BscTable.LoginRewardInfo? Reward);

    internal MonthlyState MonthlyProgress(LocalPlayer player, ulong now, uint vipGrade)
    {
        DateTime date = CalendarDate(now);
        ulong today = DayIndex(now);
        ulong monthStart = today - (ulong)(date.Day - 1);
        int monthLength = DateTime.DaysInMonth(date.Year, date.Month);
        var rewards = MonthlyRow(date)?.LoginRewardList;
        int rewardDays = 0;
        if (rewards != null)
            while (rewardDays < Math.Min(monthLength, rewards.Count) && IsMonthlyReward(rewards[rewardDays]))
                rewardDays++;

        ulong lastDay = player.AttendanceLastDay;
        // Legacy saves carried the count across months. Keep only progress that can
        // fit between the start of this month and the last recorded claim date.
        uint days = 0;
        if (lastDay >= monthStart && lastDay - monthStart < (ulong)monthLength)
            days = Math.Min(player.AttendanceDays, (uint)Math.Min(rewardDays, (int)(Math.Min(lastDay, today) - monthStart + 1)));

        if (lastDay < today && days < rewardDays && days < date.Day)
            return new(days, AttendanceRewardStatus.ATTENDANCE_REWARD_NONE, rewards![(int)days]);

        if (lastDay == today && days > 0 && days == player.AttendanceDays && player.AttendanceVipClaimedDay < today)
        {
            var reward = rewards![(int)days - 1];
            if (reward.VipLevel > 0 && reward.VipLevel <= vipGrade)
                return new(days, AttendanceRewardStatus.ATTENDANCE_REWARD_NORMAL, reward);
        }
        return new(days, AttendanceRewardStatus.ATTENDANCE_REWARD_VIP, null);
    }

    private static bool IsMonthlyReward(BscTable.LoginRewardInfo reward) => reward.ItemQuantity > 0 &&
        (reward.RewardIdType is BscTable.REWARD_TYPE.REWARD_TYPE_GOLD or BscTable.REWARD_TYPE.REWARD_TYPE_CASH or BscTable.REWARD_TYPE.REWARD_TYPE_STAMINA ||
         reward.RewardIdType == BscTable.REWARD_TYPE.REWARD_TYPE_ITEM && reward.RewardId > 0);

    public static BscTable.REWARD_TYPE RewardType(string name) => name?.ToUpperInvariant() switch
    {
        "GOLD" => BscTable.REWARD_TYPE.REWARD_TYPE_GOLD,
        "CASH" => BscTable.REWARD_TYPE.REWARD_TYPE_CASH,
        "STAMINA" => BscTable.REWARD_TYPE.REWARD_TYPE_STAMINA,
        "ITEM" => BscTable.REWARD_TYPE.REWARD_TYPE_ITEM,
        _ => BscTable.REWARD_TYPE.REWARD_NONE
    };
}

[ProtoContract]
internal sealed class LocalAttendanceOverviewReply
{
    [ProtoMember(1, IsRequired = true)] public uint totalShortTermAttendanceDay;
    [ProtoMember(2)] public ulong shortTermAttendanceEndTime;
    [ProtoMember(3)] public readonly List<PKShortTermAttendanceRewardItemInfo> rewardInfoList = [];
    [ProtoMember(4)] public PKAttendanceInfo? attendanceInfo;
}

internal sealed partial class ProtocolRouter
{
    private AttendanceRules? attendanceRules;
    private AttendanceRules Attendance => attendanceRules ??= new AttendanceRules(RootDirectory);

    private uint PlayerVipGrade(LocalPlayer p) => (uint)catalog.VipFor(p.VipExp).VipLv;

    private bool ShortTermAvailable(LocalPlayer p, ulong day) =>
        p.ShortTermDays < (uint)Attendance.ShortTermDays.Count && p.ShortTermLastDay < day;

    private PKAttendanceInfo AttendanceInfo(LocalPlayer p) => AttendanceInfo(p, Now);

    private PKAttendanceInfo AttendanceInfo(LocalPlayer p, ulong now)
    {
        var month = Attendance.MonthlyProgress(p, now, PlayerVipGrade(p));
        return new()
        {
            totalAttendanceDay = month.Days,
            latestRewardTime = p.AttendanceLastTime,
            attendanceRwardStatus = month.Status,
            totalShortTermAttendanceDay = p.ShortTermDays,
            currentShortTermAttendanceRewardFalg = ShortTermAvailable(p, AttendanceRules.DayIndex(now))
        };
    }

    private LocalAttendanceOverviewReply ShortTermInfo(LocalPlayer p)
    {
        ulong now = Now;
        var days = Attendance.ShortTermDays;
        var result = new LocalAttendanceOverviewReply
        {
            totalShortTermAttendanceDay = p.ShortTermDays,
            attendanceInfo = AttendanceInfo(p, now),
            // 客户端用这个时间算 isNewUser = endTime.Year > now.Year + 5，
            // 给一年后即可稳定落在"老玩家"分支。
            shortTermAttendanceEndTime = now + 365UL * 24 * 3600
        };
        for (int i = 0; i < days.Count; i++)
        {
            var first = days[i].Rewards.FirstOrDefault();
            result.rewardInfoList.Add(new PKShortTermAttendanceRewardItemInfo
            {
                rewardItemType = AttendanceRules.RewardType(first?.Type ?? ""),
                rewardItemData = first?.Id ?? 0,
                rewardItemCount = (uint)Math.Max(0, first?.Count ?? 0),
                // 客户端拿 accrueCount 与 TotalShortTermAttendanceDay 比对，必须等于格子序号+1
                accrueCount = (uint)(i + 1),
                rewardFlag = (uint)(i + 1) <= p.ShortTermDays
            });
        }
        return result;
    }

    private GsGetOperationEventDataOk OperationEvents()
    {
        var result = new GsGetOperationEventDataOk();
        foreach (var spec in Attendance.Operations)
        {
            if(!AttendanceRules.EffectiveOperation(spec))continue;
            // 配置里写短名（NORMAL_BATTLE_ITEM_DROP）或全名都能识别
            string enumName = spec.Type.StartsWith("EVENT_OPERATION_TYPE_", StringComparison.Ordinal)
                ? spec.Type
                : "EVENT_OPERATION_TYPE_" + spec.Type;
            if (!Enum.TryParse<BscTable.EVENT_OPERATION_TYPE>(enumName, out var type) ||
                type == BscTable.EVENT_OPERATION_TYPE.EVENT_OPERATION_TYPE_NONE) continue;
            result.operationDataList.Add(new BscTable.OperationData
            {
                Id = (int)spec.Id,
                OperationType = type,
                Value = spec.Value,
                StartDate = spec.Start,
                EndDate = spec.End,
                Relativity = false
            });
            result.totalCount++;
        }
        // currentCount 在原服是"已领取/已完成的活动数"。本地活动没有领取动作，等于开启数。
        result.currentCount = result.totalCount;
        return result;
    }

    /// <summary>把一条奖励记到玩家身上，并回填到领奖回包。</summary>
    private void ApplyReward(LocalPlayer p, BscTable.REWARD_TYPE type, uint id, int count, GsReceiveAttendanceRewardOk reply)
    {
        if (count <= 0) return;
        switch (type)
        {
            case BscTable.REWARD_TYPE.REWARD_TYPE_GOLD:
                p.Gold = (uint)Math.Min(uint.MaxValue, (ulong)p.Gold + (ulong)count);
                reply.earnedCoinInfo.gold += (uint)count;
                break;
            case BscTable.REWARD_TYPE.REWARD_TYPE_CASH:
                p.CashPoint = (uint)Math.Min(uint.MaxValue, (ulong)p.CashPoint + (ulong)count);
                reply.earnedCoinInfo.cashPoint += (uint)count;
                break;
            case BscTable.REWARD_TYPE.REWARD_TYPE_STAMINA:
                uint max = catalog.StaminaMax(p.Level);
                uint add = p.Stamina >= max ? 0 : Math.Min((uint)count, max - p.Stamina);
                p.Stamina += add;
                break;
            case BscTable.REWARD_TYPE.REWARD_TYPE_ITEM:
                long total = (long)p.Inventory.GetValueOrDefault(id) + count;
                if (total > int.MaxValue) total = int.MaxValue;
                p.Inventory[id] = (int)total;
                reply.earnedItemList.Add(ItemInfo(id, count));
                break;
            default:
                // CARD / RUNE / TITLE 等本地不投放的档位：跳过但不阻断领取，
                // 否则月度签到碰到一格不支持的奖励就整条链停住。
                break;
        }
    }

    private Reply? HandleAttendance(string name, object? request, LocalPlayer p, Func<object?, Reply> ok,
        Func<string, ServerErrorCode, Reply> fail)
    {
        switch (name)
        {
            case "GS_GET_SHORTTERM_ATTENDANCE_REWARD_INFO_REQUEST":
                return ok(ShortTermInfo(p));
            case "GS_GET_OPERATION_EVENT_DATA_REQUEST":
                return ok(OperationEvents());
            case "GS_RECEIVE_ATTENDANCE_REWARD_REQUEST":
                return ReceiveAttendance((GsReceiveAttendanceRewardRequest)request!, p, ok, fail);
            default:
                return null;
        }
    }

    private Reply ReceiveAttendance(GsReceiveAttendanceRewardRequest request, LocalPlayer p,
        Func<object?, Reply> ok, Func<string, ServerErrorCode, Reply> fail)
    {
        ulong now = Now;
        ulong today = AttendanceRules.DayIndex(now);
        if (request.attendanceType == AttendanceType.ATENDANDE_SHORT)
        {
            if (!ShortTermAvailable(p, today)) return fail("short-term attendance reward is not available today", ServerErrorCode.ERROR_OVER_MAX_COUNT);
            uint day = p.ShortTermDays + 1;
            var spec = Attendance.ShortTermDays[(int)p.ShortTermDays];
            var reply = new GsReceiveAttendanceRewardOk
            {
                attendanceType = AttendanceType.ATENDANDE_SHORT,
                earnedCoinInfo = new PKCoinInfo()
            };
            foreach (var reward in spec.Rewards)
                ApplyReward(p, AttendanceRules.RewardType(reward.Type), reward.Id, reward.Count, reply);
            p.ShortTermDays = day;
            p.ShortTermLastDay = today;
            p.AttendanceLastTime = now;
            reply.attendanceInfo = AttendanceInfo(p, now);
            reply.coinInfo = Coins(p);
            store.Save();
            return ok(reply);
        }

        if (request.attendanceType != AttendanceType.ATENDANDE_MONTH)
            return fail("unknown attendance type", ServerErrorCode.ERROR_INVALID_ID);

        var monthly = Attendance.MonthlyProgress(p, now, PlayerVipGrade(p));
        if (monthly.Reward is not { } row)
            return fail("monthly attendance reward is not available today", ServerErrorCode.ERROR_OVER_MAX_COUNT);
        var monthReply = new GsReceiveAttendanceRewardOk
        {
            attendanceType = AttendanceType.ATENDANDE_MONTH,
            earnedCoinInfo = new PKCoinInfo(),
            rewardItemType = row.RewardIdType,
            rewardItemData = (uint)Math.Max(0, row.RewardId),
            rewardItemCount = (uint)Math.Max(0, row.ItemQuantity)
        };
        ApplyReward(p, row.RewardIdType, (uint)Math.Max(0, row.RewardId), row.ItemQuantity, monthReply);

        if (monthly.Status == AttendanceRewardStatus.ATTENDANCE_REWARD_NORMAL)
        {
            // 第二档：同一条奖励再发一次，记下今天的 VIP 档已领
            p.AttendanceVipClaimedDay = today;
        }
        else
        {
            p.AttendanceDays = monthly.Days + 1;
            p.AttendanceLastDay = today;
        }
        p.AttendanceLastTime = now;
        monthReply.attendanceInfo = AttendanceInfo(p, now);
        monthReply.coinInfo = Coins(p);
        store.Save();
        return ok(monthReply);
    }
}
