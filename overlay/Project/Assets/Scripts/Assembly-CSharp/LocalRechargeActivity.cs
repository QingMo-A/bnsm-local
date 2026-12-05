using System;
using System.Globalization;

// Shared native promotion definition. Amounts are base diamonds delivered by local simulated orders.
internal static class LocalRechargeActivity
{
    internal const int EventId = 900021;
    internal const int SunPan = 70164;
    internal static BscTable.PromotionData Definition(ulong period)
    {
        string Date(ulong time) { return DateTimeOffset.FromUnixTimeSeconds((long)time).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        var page = new BscTable.PromotionData {
            Id=EventId, PromotionNameAlias="累计充值得好礼", SubTitleAlias="累计充值得好礼",
            DescAlias="本地模拟充值到账后，累计基础钻石领取分档好礼。赠送钻石与管理员发放不计入；每月1日北京时间04:00开启新一期，每档每期可领一次。",
            PopupDescAlias="累计到账基础钻石，领取孙蟠整卡、专属装备与宝石。无需真实支付；每月1日04:00重置（北京时间）。",
            PromotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_CHARGE,
            PromotionStyle=BscTable.PROMOTION_STYLE.PROMOTION_STYLE_BANNER_MISSION_1, CashMission=true,
            OpenPcLevel=1, ViewPriority=8, PrePromotionDate=Date(period), StartDate=Date(period), EndDate=Date(LocalWaterNoteFestival.PeriodEnd(period)),
            BannerTexture="EventMission_BannerMission.jpg"
        };
        int[][] rows={
            new[]{60,205081242,20,205081234,20,205070673,1},
            new[]{300,205081242,30,205081234,30,205070673,2},
            new[]{600,205081250,30,205081187,30,208002016,1},
            new[]{980,205081255,30,205081217,30,220001004,4},
            new[]{3280,SunPan,1,109080216,1,205070673,15},
            new[]{6480,205081323,100,109080275,1,205070673,20},
            new[]{12960,205081323,120,109080313,1,205070673,25},
            new[]{32400,205081323,180,270010005,10,121101008,1},
            new[]{60000,121001008,1,121401003,1,121201008,1}
        };
        foreach(var row in rows)
        {
            var reward=new BscTable.PromotionInfo {DataId=page.PromotionInfoList.Count+1,Value=row[0],NeedCount=row[0],RewardNameAlias="累计充值{0}钻石\n进度：{1}/{2}"};
            for(int i=1;i<row.Length;i+=2) {
                reward.ItemId.Add(row[i]); reward.Quantity.Add(row[i+1]);
                reward.ItemIdType.Add(row[i]==SunPan?BscTable.REWARD_TYPE.REWARD_TYPE_CARD:BscTable.REWARD_TYPE.REWARD_TYPE_ITEM);
            }
            page.PromotionInfoList.Add(reward);
        }
        return page;
    }
}
