#if BNSM_SERVER
extern alias game;
#endif
using System;
using System.Collections.Generic;
using ProtoBuf;
#if !BNSM_SERVER
using USER_PACKET;
#endif

[ProtoContract]
public sealed class LocalWaterNoteDrawRequest
{
    [ProtoMember(1,IsRequired=true)] public SessionKeyInfo keyInfo;
    [ProtoMember(2)] public uint eventId;
    [ProtoMember(3)] public BscTable.PROMOTION_TYPE promotionType;
    [ProtoMember(4)] public uint gachaIndex;
    [ProtoMember(5)] public ulong poolStart;
}

// Original native promotion pages; identities remain the original catalog IDs.
internal static class LocalWaterNoteFestival
{
    internal const int DrawEvent = 900017, SpendEvent = 900018, SnowEvent = 900019, TrophyEvent = 900020;
    internal const int Trophy = 700000014, Snow = 700000011;
    internal static readonly int[] Heroes = { 60144, 20604, 40074 };
    internal static readonly int[] Pieces = { 205081324, 205081318, 205081302 };
    private static readonly int[][] Pools = {
        Heroes, new[]{20114,50144,10094}, new[]{20084,10034,60094}, new[]{50114,40104,20184}
    };
    internal static readonly int[] ExchangePieces = {205081324,205081318,205081302,205081250,205081270,205081278,205081236,205081188,205081279,205081247,205081251,205081292};
    internal const string DrawGuide = "每次消耗1张水之纸条。四星整卡总概率25%（本期三张卡等概率），奖杯×1概率75%。已有角色转为对应碎片，数量沿用寻宝规则。三个箱子各可开一次，全部开启后自动进入下一轮。";
    internal static bool IsExchange(int id) { return id == SnowEvent || id == TrophyEvent; }
    internal static bool Contains(int id) { return id >= DrawEvent && id <= TrophyEvent; }
    internal static ulong PoolPeriod(ulong now)
    {
        var local=DateTimeOffset.FromUnixTimeSeconds((long)now).ToOffset(TimeSpan.FromHours(8)).AddHours(-4);
        var monday=local.Date.AddDays(-((int)local.DayOfWeek+6)%7).AddHours(4);
        return (ulong)new DateTimeOffset(monday,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    }
    internal static int[] HeroesFor(ulong poolStart)
    {
        long anchor=new DateTimeOffset(2026,11,23,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        long week=((long)poolStart-anchor)/604800;
        return (int[])Pools[(int)((week%Pools.Length+Pools.Length)%Pools.Length)].Clone();
    }
    internal static ulong DefinitionStart(BscTable.PromotionData row)
    {
        var start=DateTime.ParseExact(row.StartDate,"yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        return (ulong)new DateTimeOffset(start,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    }

    internal static ulong Period(ulong now)
    {
        var local = DateTimeOffset.FromUnixTimeSeconds((long)now).ToOffset(TimeSpan.FromHours(8));
        var start = new DateTimeOffset(local.Year, local.Month, 1, 4, 0, 0, local.Offset);
        if (local < start) start = start.AddMonths(-1);
        return (ulong)start.ToUnixTimeSeconds();
    }
    internal static ulong PeriodEnd(ulong start)
    { return (ulong)DateTimeOffset.FromUnixTimeSeconds((long)start).ToOffset(TimeSpan.FromHours(8)).AddMonths(1).ToUnixTimeSeconds(); }
    private static string Date(ulong time)
    { return DateTimeOffset.FromUnixTimeSeconds((long)time).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture); }
    private static BscTable.PromotionData Page(int id, string title, BscTable.PROMOTION_TYPE type, BscTable.PROMOTION_STYLE style, ulong period)
    {
        return new BscTable.PromotionData { Id=id, PromotionNameAlias=title, SubTitleAlias=title, PromotionType=type, PromotionStyle=style,
            OpenPcLevel=1, PrePromotionDate=Date(period), StartDate=Date(period), EndDate=Date(PeriodEnd(period)),
            ViewPriority=id-DrawEvent+4, IconTexture="HUDICONS_MARKET", BannerTexture="EventMission_BannerMission.jpg" };
    }
    private static void Reward(BscTable.PromotionInfo row, int id, int count)
    {
        row.ItemIdType.Add(id==0 ? BscTable.REWARD_TYPE.REWARD_TYPE_GOLD : BscTable.REWARD_TYPE.REWARD_TYPE_ITEM);
        row.ItemId.Add(id); row.Quantity.Add(count);
    }
    private static void Exchange(BscTable.PromotionData page, int currency, int cost, int item, int amount, int limit)
    {
        var row=new BscTable.PromotionInfo { DataId=page.PromotionInfoList.Count+1, MaxBuyCount=limit,
            RewardNameAlias="活动兑换", MissionName="活动兑换" };
        row.CollectItemId.Add(currency); row.CollectItemIdType.Add(BscTable.REWARD_TYPE.REWARD_TYPE_ITEM);
        row.CollectNeedQuantity.Add(cost); Reward(row,item,amount); page.PromotionInfoList.Add(row);
    }
    internal static BscTable.PromotionData[] Definitions(ulong period,ulong poolStart)
    {
        var draw=Page(DrawEvent,"SS卡牌幸运抽奖",BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASHCHARGE_GACHA,BscTable.PROMOTION_STYLE.PROMOTION_STYLE_CASH_GACHA,period);
        draw.PrePromotionDate=draw.StartDate=Date(poolStart);draw.EndDate=Date(poolStart+604800);
        draw.DescAlias=draw.PopupDescAlias=DrawGuide+" 每周一北京时间04:00轮换，纸条和奖杯跨期保留。";
        draw.GachaItemId=LocalWaterNoteActivity.NoteItemId; draw.GachaItemIdType=BscTable.REWARD_TYPE.REWARD_TYPE_ITEM;
        draw.GachaItemNeedQuantity=1; draw.GachaItemNeedCash=int.MaxValue; draw.GachaBoxType=BscTable.GACHA_BOX_TYPE.BOXTYPE_TREASUREBOX;
        for(int i=0;i<3;i++) {
            var row=new BscTable.PromotionInfo {DataId=i+1};
            row.ItemId.AddRange(HeroesFor(poolStart)); row.ItemId.Add(Trophy); row.Quantity.AddRange(new[]{1,1,1,1});
            row.ItemIdType.AddRange(new[]{BscTable.REWARD_TYPE.REWARD_TYPE_CARD,BscTable.REWARD_TYPE.REWARD_TYPE_CARD,BscTable.REWARD_TYPE.REWARD_TYPE_CARD,BscTable.REWARD_TYPE.REWARD_TYPE_ITEM});
            draw.PromotionInfoList.Add(row);
        }
        var spend=Page(SpendEvent,"累计消费得不融雪花",BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_SPEND,BscTable.PROMOTION_STYLE.PROMOTION_STYLE_BANNER_MISSION_1,period);
        spend.CashMission=true;
        spend.DescAlias=spend.PopupDescAlias="本月实际消费钻石领取奖励；每月1日北京时间04:00开启新一期。历史消费不补算；每档每期领取一次。";
        int[][] rewards={
            new[]{1000,205081250,15,205081270,15,0,150000},
            new[]{3000,205081250,45,205081270,45,0,250000},
            new[]{6000,205081236,55,205081290,55,208002016,1},
            new[]{9000,205081188,40,205081247,40,LocalWaterNoteActivity.NoteItemId,1},
            new[]{13000,205081188,55,205081247,55,220001004,22},
            new[]{18000,280011003,2,280011004,2,280011005,2},
            new[]{24000,Snow,40,205070656,1,LocalWaterNoteActivity.NoteItemId,2},
            new[]{36000,Snow,45,205070656,1,270000003,185},
            new[]{48000,Snow,50,280011001,3,0,500000},
            new[]{56000,Snow,55,280011002,3,0,750000},
            new[]{64000,Snow,60,205070657,2,0,900000},
            new[]{72000,Snow,75,205060335,1,0,1100000},
            new[]{85000,Snow,100,205060457,1,0,3000000}
        };
        foreach(var a in rewards) {
            var row=new BscTable.PromotionInfo {DataId=spend.PromotionInfoList.Count+1,Value=a[0],NeedCount=a[0],RewardNameAlias="消费{0}钻石，领取好礼！\n({1}/{2})"};
            for(int i=1;i<a.Length;i+=2) Reward(row,a[i],a[i+1]); spend.PromotionInfoList.Add(row);
        }
        var snow=Page(SnowEvent,"不融雪花兑换",BscTable.PROMOTION_TYPE.PROMOTION_TYPE_COLLECT,BscTable.PROMOTION_STYLE.PROMOTION_STYLE_BANNER_MISSION_1,period);
        snow.DescAlias=snow.PopupDescAlias="使用不融雪花兑换角色碎片、神级专武和双色刻印石。每月1日04:00刷新兑换次数，道具跨期保留。";
        Exchange(snow,Snow,1,0,300000,10); Exchange(snow,Snow,1,270000003,30,5); Exchange(snow,Snow,1,270000004,30,5);
        Exchange(snow,Snow,50,Pieces[0],20,10); Exchange(snow,Snow,50,Pieces[1],20,10); Exchange(snow,Snow,30,Pieces[2],20,10);
        int[] gear={109080352,109080449,109080411,109079536,109079595,109079633,109074144,109074599,109074563};
        int[] costs={400,120,120,400,120,120,330,50,50};
        for(int i=0;i<gear.Length;i++) Exchange(snow,Snow,costs[i],gear[i],1,1);
        foreach(int item in new[]{270010005,270010003,270010004,270010002,270010001}) Exchange(snow,Snow,5,item,1,10);
        var trophy=Page(TrophyEvent,"奖杯兑换",BscTable.PROMOTION_TYPE.PROMOTION_TYPE_COLLECT,BscTable.PROMOTION_STYLE.PROMOTION_STYLE_BANNER_MISSION_1,period);
        trophy.DescAlias=trophy.PopupDescAlias="抽奖获得的奖杯可以兑换定向碎片和养成物资。每月1日04:00刷新次数，奖杯跨期保留。";
        for(int i=0;i<ExchangePieces.Length;i++) Exchange(trophy,Trophy,i%3==2?8:5,ExchangePieces[i],20,10);
        Exchange(trophy,Trophy,1,0,300000,10); Exchange(trophy,Trophy,1,270000003,30,5);
        return new[]{draw,spend,snow,trophy};
    }
}
