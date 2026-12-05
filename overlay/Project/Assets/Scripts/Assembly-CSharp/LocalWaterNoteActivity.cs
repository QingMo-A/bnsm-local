#if BNSM_SERVER
extern alias game;
#endif
using System;
using System.IO;
using ProtoBuf;

// Restored daily packages use the original item IDs, atlas and native package UI.
internal static class LocalWaterNoteActivity
{
    internal const int EventId = 900016;
    internal const int NoteItemId = 700000003;
    internal const string Title = "水之纸条礼包（每日）";
    internal const string PeriodLabel = "长期开放 · 每日04:00刷新限购（北京时间）";
    internal const string StartDate = "2020-01-01 00:00:00";
    internal const string EndDate = "2099-01-01 00:00:00";

    internal static ulong DayIndex(ulong now)
    {
        // UTC+8 04:00 is UTC 20:00 on the previous calendar day.
        return now / 86400 + (now % 86400 + 4 * 3600) / 86400;
    }

    internal static BscTable.PromotionData Definition()
    {
        var result = new BscTable.PromotionData {
            Id = EventId, PromotionType = BscTable.PROMOTION_TYPE.PROMOTION_TYPE_SPECIAL_PACKAGE,
            PromotionStyle = BscTable.PROMOTION_STYLE.PROMOTION_STYLE_PACKAGE,
            PromotionNameAlias = Title, SubTitleAlias = Title, DescAlias = PeriodLabel,
            OpenPcLevel = 1, DailyReset = true, ViewPriority = 3,
            PrePromotionDate = StartDate, StartDate = StartDate, EndDate = EndDate
        };
        result.PromotionInfoList.Add(Package(1, 600, 1498, 30,
            new[] { 260000254, 260000244, 260000249, 260000239 }, new[] { 900, 240, 900, 240 }));
        result.PromotionInfoList.Add(Package(2, 3280, 5000, 99,
            new[] { NoteItemId, 270000003, 270000004, 210002001 }, new[] { 1, 5, 5, 10000 }));
        return result;
    }

    private static BscTable.PromotionInfo Package(int id, int price, int original, int limit, int[] items, int[] counts)
    {
        var result = new BscTable.PromotionInfo {
            DataId = id, RewardNameAlias = "高级商品", MoneyType = BscTable.MONEY_TYPE.MONEY_TYPE_CASH,
            SellPrice = price, OriginalPrice = original, MaxBuyCount = limit,
            DiscountRatio = Math.Round(100d * (original - price) / original),
            Grade = BscTable.ITEM_GRADE.ITEM_GRADE_SUPERRARE
        };
        result.ItemId.AddRange(items); result.Quantity.AddRange(counts);
        foreach (int item in items) result.ItemIdType.Add(BscTable.REWARD_TYPE.REWARD_TYPE_ITEM);
        return result;
    }

    internal static BscTable.ItemData Item(BscTable.ItemData source)
    {
        if (source == null || source.Id != NoteItemId) throw new InvalidDataException("Missing original water-note item");
        BscTable.ItemData copy;
        using (var stream = new MemoryStream()) {
            Serializer.Serialize(stream, source); stream.Position = 0;
            copy = Serializer.Deserialize<BscTable.ItemData>(stream);
        }
        copy.NameAlias = "水之纸条";
        copy.TextIconAlias = "水之纸条";
        copy.DescAlias = "在「SS卡牌幸运抽奖」中每次消耗1张；四星整卡概率25%，奖杯概率75%。可通过「水之纸条礼包（每日）」获得。";
        return copy;
    }
}
