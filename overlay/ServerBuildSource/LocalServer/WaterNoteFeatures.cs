internal sealed class LocalWaterNoteState
{
    public ulong Day { get; set; }
    public Dictionary<uint, uint> Purchases { get; set; } = [];
    public ulong Period { get; set; }
    public ulong Spent { get; set; }
    public HashSet<uint> SpendClaims { get; set; } = [];
    public Dictionary<string,uint> Exchanges { get; set; } = [];
    public uint Draws { get; set; }
    public ulong DrawPeriod { get; set; }
    public HashSet<uint> OpenBoxes { get; set; } = [];
}

internal sealed partial class ProtocolRouter
{
    private static uint WaterNoteBought(LocalPlayer p, uint id, ulong now) =>
        LocalWaterNoteActivity.DayIndex(now) > p.Activities.WaterNote.Day ? 0 : p.Activities.WaterNote.Purchases.GetValueOrDefault(id);

    private static void AddWaterNoteInfo(LocalPlayer p, GsGetPromotionUserInfoOk result, ulong now)
    {
        ulong day = Math.Max(LocalWaterNoteActivity.DayIndex(now), p.Activities.WaterNote.Day);
        foreach (var package in LocalWaterNoteActivity.Definition().PromotionInfoList)
            result.promotionInfo.Add(new PKPromotionInfo {
                eventId = LocalWaterNoteActivity.EventId, dataId = (uint)package.DataId,
                promotionType = BscTable.PROMOTION_TYPE.PROMOTION_TYPE_SPECIAL_PACKAGE,
                value = WaterNoteBought(p, (uint)package.DataId, now),
                startTime = day * 86400 - 4 * 3600, endTime = (day + 1) * 86400 - 4 * 3600
            });
    }

    private Reply BuyWaterNotePackage(LocalPlayer p, GsBuyPromotionPackageRequest buy, SessionKeyInfo key, byte[] payload,
        Func<object?, Reply> ok, Func<string, ServerErrorCode, Reply> fail)
    {
        return FeatureReceipt(p, p.ActivityReceipts, "GS_BUY_PROMOTION_PACKAGE_REQUEST", key, payload, () => {
            var definition = LocalWaterNoteActivity.Definition();
            var package = definition.PromotionInfoList.SingleOrDefault(row => row.DataId == buy.dataId);
            if (buy.eventId != definition.Id || buy.promotionType != definition.PromotionType || package == null ||
                buy.buyCount == 0 || buy.buyCount > package.MaxBuyCount)
                return fail("请选择有效的水之纸条礼包和购买数量。", ServerErrorCode.ERROR_INVALID_ID);
            ulong now = Now;
            uint used = WaterNoteBought(p, buy.dataId, now);
            if ((ulong)used + buy.buyCount > (ulong)package.MaxBuyCount)
                return fail("该礼包今日购买次数已用完，请在北京时间04:00后再来。", ServerErrorCode.ERROR_OVER_MAX_COUNT);
            ulong cost = (ulong)package.SellPrice * buy.buyCount;
            if (p.CashPoint < cost) return fail("钻石不足，暂时无法购买该礼包。", ServerErrorCode.ERROR_NOT_ENOUGH_CASH_POINT);
            var grant = new ShopGrant();
            for (int i = 0; i < package.ItemId.Count; i++) {
                ulong quantity = (ulong)package.Quantity[i] * buy.buyCount;
                if (quantity > int.MaxValue || !AddShopReward(p, grant, package.ItemIdType[i], package.ItemId[i], (int)quantity))
                    return fail("礼包物品配置无效。", ServerErrorCode.ERROR_INVALID_ID);
            }
            if (!CanPayAndGrant(p, grant, package.MoneyType, cost))
                return fail("物品数量已达上限，请整理后再购买。", ServerErrorCode.ERROR_OVER_MAX_COUNT);
            var result = new GsBuyPromotionPackageOk { earnedCoinInfo = GrantCoins(grant) };
            ApplyShopGrant(p, grant, package.MoneyType, cost, result.earnedItemList, result.earnedCardList);
            var state = p.Activities.WaterNote;
            ulong day = LocalWaterNoteActivity.DayIndex(now);
            if (day > state.Day) { state.Day = day; state.Purchases.Clear(); }
            state.Purchases[buy.dataId] = used + buy.buyCount;
            result.coinInfo = Coins(p);
            return ok(result);
        }, fail);
    }
}
