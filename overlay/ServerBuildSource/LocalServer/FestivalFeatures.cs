using System.Security.Cryptography;
using F = LocalFestivalInfo;

internal sealed class LocalFestivalState
{
    public ulong Revision { get; set; }
    public uint Tokens { get; set; }
    public uint RecruitProgress { get; set; }
    public ulong RecruitedPeriod { get; set; }
    public ulong PurchaseWeek { get; set; }
    public uint Purchased { get; set; }
    public uint SinceRareRound { get; set; }
    public LocalFestivalRound? Round { get; set; }
    public Dictionary<string, LocalMutationReceipt> Receipts { get; set; } = [];
}

internal sealed class LocalFestivalRound
{
    public LocalFestivalPrize[] Prizes { get; set; } = [];
    public int OpenedMask { get; set; }
}

internal sealed partial class ProtocolRouter
{
    private const string FestivalDailyKey = "festival/adventure";
    private const string FestivalWeeklyKey = "festival/resource";
    private const string FestivalAdventure = "MCT_CLEAR_PVE";
    private const string FestivalResources = "MCT_CLEAR_RESOURCE_DUNGEON";
    private const int FestivalDailyGoal = 2, FestivalWeeklyGoal = 3;
    private static readonly int[] FestivalForgeMaterials = [260000039, 260000091, 260000143, 260000195];

    private static bool FestivalDailyReady(LocalPlayer p) =>
        !p.Activities.DailyClaims.Contains(FestivalDailyKey) && p.Activities.Daily.GetValueOrDefault(FestivalAdventure) >= FestivalDailyGoal;

    private static bool FestivalWeeklyReady(LocalPlayer p) =>
        !p.Activities.WeeklyClaims.Contains(FestivalWeeklyKey) && p.Activities.Weekly.GetValueOrDefault(FestivalResources) >= FestivalWeeklyGoal;

    private static (ulong Start, ulong End) FestivalPeriod(ulong now)
    {
        const ulong offset = 8 * 3600, day = 86400;
        ulong startDay = ((now + offset) / day + 3) / 14 * 14 - 3;
        return (startDay * day - offset, (startDay + 14) * day - offset);
    }

    private BscTable.CardData[]? festivalHeroes;
    private (BscTable.CardData[] Heroes, LocalFestivalPrize[] Prizes) FestivalPool(ulong start)
    {
        festivalHeroes ??= catalog.InitialHeroes.Where(card =>
            card.Talent == BscTable.CARD_TALENT.CARD_TALENT_SS &&
            !LocalStoryChapter.IsMaknaeFamily(card.EvolveFirstAncestor) && card.EvolveFirstAncestor != LocalHongCard.FirstCardId &&
            card.EvolveFirstAncestor != LocalStoryChapter.WeaponOwnerId &&
            catalog.Pieces.Any(piece => piece.ItemId == card.PieceId && piece.NextId == card.Id && piece.Complete > 0) &&
            catalog.ItemsById.ContainsKey(card.PieceId)).OrderBy(card => card.Id).ToArray();
        int rotation = (int)(start / (14 * 86400));
        var heroes = Enumerable.Range(0, Math.Min(3, festivalHeroes.Length))
            .Select(i => festivalHeroes[(rotation * 3 + i) % festivalHeroes.Length]).ToArray();
        LocalFestivalPrize[] ordinary =
        [
            new() { amount = 80000 },
            new() { itemId = 210002001, amount = 1600 },
            new() { itemId = 220001002, amount = 3 },
            new() { itemId = FestivalForgeMaterials[rotation % FestivalForgeMaterials.Length], amount = 4 }
        ];
        var prizes = ordinary.Concat(heroes.Select(card => new LocalFestivalPrize
        {
            itemId = card.PieceId, amount = 2, rare = true
        })).ToArray();
        return (heroes, prizes);
    }

    private static F FestivalInfo(LocalPlayer player, ulong start, ulong end, BscTable.CardData[] heroes, LocalFestivalPrize[] prizes)
    {
        var activities = player.Activities;
        var state = activities.Festival;
        var round = state.Round;
        var visible = round?.Prizes.Where(prize => (round.OpenedMask & (1 << prize.slot)) != 0).ToList() ?? [];
        return new F
        {
            revision = state.Revision, tokens = state.Tokens, rotatesAt = end,
            roundActive = round != null, rarePresent = round?.Prizes.Any(prize => prize.rare) == true,
            openedThisRound = (uint)visible.Count, chestContents = visible, prizeList = prizes.ToList(),
            recruitCards = heroes.Select(hero => hero.Id).ToList(), recruitProgress = state.RecruitProgress,
            recruitedThisPeriod = state.RecruitedPeriod == start, boughtThisWeek = state.PurchaseWeek == activities.Week ? state.Purchased : 0,
            dailyProgress = Math.Min(FestivalDailyGoal, activities.Daily.GetValueOrDefault(FestivalAdventure)),
            weeklyProgress = Math.Min(FestivalWeeklyGoal, activities.Weekly.GetValueOrDefault(FestivalResources)),
            dailyClaimed = activities.DailyClaims.Contains(FestivalDailyKey), weeklyClaimed = activities.WeeklyClaims.Contains(FestivalWeeklyKey),
            sinceRareRound = state.SinceRareRound
        };
    }

    private Reply HandleFestival(LocalPlayer player, LocalRankCombatRequest request, SessionKeyInfo key, byte[] payload,
        Func<object?, Reply> ok, Func<string, ServerErrorCode, Reply> fail)
    {
        Reply Bad(string message) => fail(message, ServerErrorCode.ERROR_INVALID_ID);
        if (player.Level < F.UnlockLevel) return fail("达到20级后开放江湖秘市。", ServerErrorCode.ERROR_INVALID_USER_LEVEL);
        if (request.festivalAction > 8) return Bad("无效的活动操作。");
        var (start, end) = FestivalPeriod(Now);
        var (heroes, prizes) = FestivalPool(start);
        if (heroes.Length == 0) return Bad("本期秘市尚未配置。");
        var state = player.Activities.Festival;
        var reply = new LocalRankCombatReply { operation = F.Operation };
        Reply Current()
        {
            reply.festival = FestivalInfo(player, start, end, heroes, prizes);
            reply.coins = Coins(player);
            return ok(reply);
        }
        if (request.festivalAction == 0) return Current();
        return FeatureReceipt(player, state.Receipts, "GS_GET_RANK_BATTLE_RECORD_REQUEST", key, payload, () =>
        {
            if (player.ActiveStage != null || player.ActiveBattleStamp != 0)
                return fail("请先结束当前战斗。", ServerErrorCode.ERROR_INVALID_USER_BATTLE_STATUS);
            if (request.festivalRevision != state.Revision || request.stamp != end) return Bad("秘市状态已更新，请重新查看。");
            var round = state.Round;
            int choice = request.festivalChoice;
            int opened = round?.Prizes.Count(prize => (round.OpenedMask & (1 << prize.slot)) != 0) ?? 0;
            switch (request.festivalAction)
            {
                case 1:
                    if (choice is not (3 or 6 or 15)) return Bad("请选择对应的代币数量。");
                    uint purchased = state.PurchaseWeek == player.Activities.Week ? state.Purchased : 0;
                    if (purchased + choice > F.WeeklyBuyUnitsLimit) return Bad("本周兑换次数已达上限。");
                    uint tokens = (uint)(choice * F.TokensPerPackUnit);
                    uint cost = (uint)(choice * F.DiamondPricePerPackUnit);
                    if (player.CashPoint < cost) return fail("钻石不足。", ServerErrorCode.ERROR_NOT_ENOUGH_CASH_POINT);
                    if (uint.MaxValue - state.Tokens < tokens) return Bad("代币已达上限。");
                    player.CashPoint -= cost;
                    AddActivityProgress(player, "FESTIVAL_DIAMONDS_SPENT", cost);
                    state.Tokens += tokens;
                    state.PurchaseWeek = player.Activities.Week;
                    state.Purchased = purchased + (uint)choice;
                    break;
                case 2:
                    if (!FestivalDailyReady(player)) return Bad("今日任务尚未达成或已领取。");
                    if (state.Tokens > uint.MaxValue - F.DailyTokens) return Bad("代币已达上限。");
                    player.Activities.DailyClaims.Add(FestivalDailyKey);
                    state.Tokens += F.DailyTokens;
                    break;
                case 3:
                    if (!FestivalWeeklyReady(player)) return Bad("本周任务尚未达成或已领取。");
                    if (state.Tokens > uint.MaxValue - F.WeeklyTokens) return Bad("代币已达上限。");
                    player.Activities.WeeklyClaims.Add(FestivalWeeklyKey);
                    state.Tokens += F.WeeklyTokens;
                    break;
                case 4:
                case 8:
                    if (request.festivalAction == 4 ? round != null : opened == 0)
                        return Bad("请先任选一个宝匣，或刷新当前活动。");
                    if (state.Tokens < F.StartCost) return Bad("代币不足。");
                    state.Round = RollFestivalRound(prizes, state.SinceRareRound);
                    state.SinceRareRound = state.Round.Prizes.Any(prize => prize.rare) ? 0 : state.SinceRareRound + 1;
                    state.Tokens -= F.StartCost;
                    break;
                case 5:
                    if (round == null || choice is < 0 or > 2 || (round.OpenedMask & (1 << choice)) != 0)
                        return Bad("这个宝匣无法开启。");
                    int openCost = opened == 0 ? 0 : opened == 1 ? F.SecondCost : F.ThirdCost;
                    if (state.Tokens < openCost) return Bad("代币不足。");
                    var prize = round.Prizes[choice];
                    var grant = new ShopGrant();
                    if (prize.itemId == 0) grant.Gold = (uint)prize.amount;
                    else if (!AddShopReward(player, grant, BscTable.REWARD_TYPE.REWARD_TYPE_ITEM, prize.itemId, prize.amount))
                        return Bad("奖品配置无效。");
                    if (!CanPayAndGrant(player, grant, BscTable.MONEY_TYPE.MONEY_TYPE_GOLD, 0)) return Bad("奖励超过库存上限。");
                    ApplyShopGrant(player, grant, BscTable.MONEY_TYPE.MONEY_TYPE_GOLD, 0, reply.festivalItems, reply.festivalCards);
                    round.OpenedMask |= 1 << choice;
                    state.Tokens -= (uint)openCost;
                    if (opened == 0) state.RecruitProgress = Math.Min(F.RecruitRounds, state.RecruitProgress + 1);
                    break;
                case 6:
                    if (round == null || opened == 0) return Bad("请先任选一个宝匣。");
                    state.Round = null;
                    break;
                case 7:
                    var recruit = heroes.FirstOrDefault(card => card.Id == choice);
                    if (recruit == null || state.RecruitProgress < F.RecruitRounds || state.RecruitedPeriod == start)
                        return Bad("招募条件尚未达成或本期已兑换。");
                    if (HasStoryHero(player, recruit.EvolveFirstAncestor)) return Bad("已拥有这位角色，请选择另一张。");
                    var recruitment = new ShopGrant();
                    recruitment.Cards.Add((uint)recruit.Id);
                    if (!CanPayAndGrant(player, recruitment, BscTable.MONEY_TYPE.MONEY_TYPE_GOLD, 0)) return Bad("卡牌背包已满。");
                    ApplyShopGrant(player, recruitment, BscTable.MONEY_TYPE.MONEY_TYPE_GOLD, 0, reply.festivalItems, reply.festivalCards);
                    state.RecruitProgress -= F.RecruitRounds;
                    state.RecruitedPeriod = start;
                    break;
            }
            state.Revision++;
            return Current();
        }, fail);
    }

    private static LocalFestivalRound RollFestivalRound(LocalFestivalPrize[] prizes, uint sinceRareRound)
    {
        var regular = prizes.Where(prize => !prize.rare).ToList();
        var rare = prizes.Where(prize => prize.rare).ToArray();
        int rareSlot = rare.Length != 0 && (sinceRareRound >= F.RareGuaranteeRounds - 1 ||
            RandomNumberGenerator.GetInt32(100) < F.RareChancePercent) ? RandomNumberGenerator.GetInt32(3) : -1;
        return new LocalFestivalRound
        {
            Prizes = Enumerable.Range(0, 3).Select(slot =>
            {
                bool rareChest = slot == rareSlot;
                int index = RandomNumberGenerator.GetInt32(rareChest ? rare.Length : regular.Count);
                var prize = rareChest ? rare[index] : regular[index];
                if (!rareChest) regular.RemoveAt(index);
                return new LocalFestivalPrize { slot = slot, itemId = prize.itemId, amount = prize.amount, rare = prize.rare };
            }).ToArray()
        };
    }
}
