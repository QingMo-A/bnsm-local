using System.Security.Cryptography;
using W = LocalWaterNoteFestival;

internal sealed partial class ProtocolRouter
{
    private static ulong WaterNotePeriod(LocalPlayer p) => Math.Max(W.Period(Now),p.Activities.WaterNote.Period);
    private static ulong WaterNotePoolPeriod(LocalPlayer p) => Math.Max(W.PoolPeriod(Now),p.Activities.WaterNote.DrawPeriod);
    private static bool WaterNoteCurrent(LocalPlayer p) => p.Activities.WaterNote.Period == WaterNotePeriod(p);
    private static void BeginWaterNotePeriod(LocalPlayer p)
    {
        var state=p.Activities.WaterNote; ulong period=WaterNotePeriod(p);
        if(state.Period==period)return;
        state.Period=period;state.Spent=0;state.SpendClaims.Clear();state.Exchanges.Clear();
    }
    private void ObserveWaterNoteSpend(LocalPlayer p,uint before)
    {
        if(p.CashPoint>=before)return;
        BeginWaterNotePeriod(p);
        var state=p.Activities.WaterNote;
        state.Spent=Math.Min(uint.MaxValue,state.Spent+(ulong)(before-p.CashPoint));store.Save();
    }
    private static uint WaterNoteExchanged(LocalPlayer p,int eventId,int id) =>
        WaterNoteCurrent(p)?p.Activities.WaterNote.Exchanges.GetValueOrDefault(eventId+"/"+id):0;
    private static void AddWaterNoteFestivalInfo(LocalPlayer p,GsGetPromotionUserInfoOk result)
    {
        var state=p.Activities.WaterNote;ulong period=WaterNotePeriod(p);
        var draw=new PKPromotionGachaInfo {eventId=W.DrawEvent,totalGachaCount=state.Draws};
        ulong poolStart=WaterNotePoolPeriod(p);
        if(state.DrawPeriod==poolStart)draw.rewardedGachaList.AddRange(state.OpenBoxes.OrderBy(x=>x));result.promotionGachaInfoList.Add(draw);
        result.promotionInfo.Add(new(){eventId=W.DrawEvent,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASHCHARGE_GACHA,startTime=poolStart,endTime=poolStart+604800});
        foreach(var page in W.Definitions(period,poolStart).Where(x=>x.Id!=W.DrawEvent))foreach(var row in page.PromotionInfoList) {
            bool spend=page.Id==W.SpendEvent;
            uint count=spend?(uint)(WaterNoteCurrent(p)?state.Spent:0):WaterNoteExchanged(p,page.Id,row.DataId);
            result.promotionInfo.Add(new(){eventId=(uint)page.Id,dataId=(uint)row.DataId,promotionType=page.PromotionType,value=count,startTime=period,endTime=W.PeriodEnd(period)});
            bool claimed=spend ? WaterNoteCurrent(p)&&state.SpendClaims.Contains((uint)row.DataId) : count>=row.MaxBuyCount;
            if(claimed || spend&&count>=row.Value)
                result.promotionRewardInfo.Add(new(){eventId=(uint)page.Id,dataId=(uint)row.DataId,promotionType=page.PromotionType,status=claimed?1u:0u});
        }
    }
    internal static int WaterNoteRewardIndex(int roll)
    {
        if(roll<0||roll>=1200)throw new ArgumentOutOfRangeException(nameof(roll));
        // Exactly 100/1200 each whole card, 900/1200 trophy.
        return roll<300?roll/100:-1;
    }
    private Reply? HandleWaterNoteFestival(string name,object? request,LocalPlayer p,SessionKeyInfo session,byte[] payload,Func<object?,Reply> ok,Func<string,ServerErrorCode,Reply> fail)
    {
        if(request is LocalWaterNoteDrawRequest draw && draw.eventId==W.DrawEvent)
            return FeatureReceipt(p,p.ActivityReceipts,name,session,payload,()=>{
                var state=p.Activities.WaterNote;
                ulong poolStart=WaterNotePoolPeriod(p);
                if(draw.poolStart!=poolStart)return fail("奖池已轮换，请刷新活动后再开启。",ServerErrorCode.ERROR_INVALID_ID);
                if(draw.promotionType!=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASHCHARGE_GACHA||draw.gachaIndex is <1 or >3)
                    return fail("请选择有效的活动宝箱。",ServerErrorCode.ERROR_INVALID_ID);
                if(state.DrawPeriod==poolStart&&state.OpenBoxes.Count<3&&state.OpenBoxes.Contains(draw.gachaIndex))
                    return fail("这个宝箱已经开启，请选择其他宝箱。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
                if(state.Draws==uint.MaxValue)return fail("活动次数已达上限。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
                if(p.Inventory.GetValueOrDefault((uint)LocalWaterNoteActivity.NoteItemId)<1)
                    return fail("水之纸条不足，请前往每日礼包获取。",ServerErrorCode.ERROR_NOT_ENOUGH_ITEM_COUNT);
                // Validate every possible result before sampling. A full bag must
                // never let a player reject/reroll the random outcome for free.
                var heroes=W.HeroesFor(poolStart);
                foreach(int hero in heroes) {
                    var candidate=new ShopGrant();
                    if(!AddShopReward(p,candidate,BscTable.REWARD_TYPE.REWARD_TYPE_CARD,hero,1)||!CanPayAndGrant(p,candidate,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0))
                        return fail("请先整理卡牌和碎片库存后再开启。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
                }
                var cup=new ShopGrant();
                if(!AddShopReward(p,cup,BscTable.REWARD_TYPE.REWARD_TYPE_ITEM,W.Trophy,1)||!CanPayAndGrant(p,cup,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0))
                    return fail("奖杯数量已达上限。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
                int selected=WaterNoteRewardIndex(RandomNumberGenerator.GetInt32(1200));
                var grant=new ShopGrant();
                if(!AddShopReward(p,grant,selected<0?BscTable.REWARD_TYPE.REWARD_TYPE_ITEM:BscTable.REWARD_TYPE.REWARD_TYPE_CARD,selected<0?W.Trophy:heroes[selected],1))
                    throw new InvalidDataException("Validated water-note reward changed");
                var result=new GsPromotionCashChargeGachaOk {earnedCoinInfo=GrantCoins(grant)};
                p.Inventory[LocalWaterNoteActivity.NoteItemId]--;
                if(p.Inventory[LocalWaterNoteActivity.NoteItemId]==0)p.Inventory.Remove(LocalWaterNoteActivity.NoteItemId);
                ApplyShopGrant(p,grant,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0,result.deltaItemInfoList,result.earnedCardList);
                result.deltaItemInfoList.Add(ItemInfo(LocalWaterNoteActivity.NoteItemId,-1));
                if(state.DrawPeriod!=poolStart||state.OpenBoxes.Count==3)state.OpenBoxes.Clear();
                state.DrawPeriod=poolStart;
                state.OpenBoxes.Add(draw.gachaIndex);state.Draws++;result.currentCoinInfo=Coins(p);return ok(result);
            },fail);
        if(request is not GsReceivePromotionRewardRequest claim || !W.Contains((int)claim.eventId))return null;
        return FeatureReceipt(p,p.ActivityReceipts,name,session,payload,()=>{
            var page=W.Definitions(WaterNotePeriod(p),WaterNotePoolPeriod(p)).Single(x=>x.Id==claim.eventId);
            var row=page.PromotionInfoList.SingleOrDefault(x=>x.DataId==claim.dataId);
            if(row==null || claim.eventId==W.DrawEvent || claim.promotionType!=page.PromotionType)
                return fail("活动奖励无效，请刷新活动页面。",ServerErrorCode.ERROR_INVALID_ID);
            bool spend=claim.eventId==W.SpendEvent;
            if(spend && (!WaterNoteCurrent(p)||p.Activities.WaterNote.Spent<(ulong)row.Value||p.Activities.WaterNote.SpendClaims.Contains(claim.dataId)))
                return fail("尚未达到消费档位，或该奖励已经领取。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
            uint used=WaterNoteExchanged(p,page.Id,row.DataId);
            if(!spend && (used>=row.MaxBuyCount || row.CollectItemId.Where((id,i)=>p.Inventory.GetValueOrDefault((uint)id)<row.CollectNeedQuantity[i]).Any()))
                return fail("兑换道具不足，或本期兑换次数已用完。",ServerErrorCode.ERROR_NOT_ENOUGH_ITEM_COUNT);
            var grant=new ShopGrant();
            for(int i=0;i<row.ItemId.Count;i++)if(!AddShopReward(p,grant,row.ItemIdType[i],row.ItemId[i],row.Quantity[i]))
                return fail("活动奖励配置不可用。",ServerErrorCode.ERROR_INVALID_ID);
            if(!CanPayAndGrant(p,grant,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0))
                return fail("库存已满，请整理后领取。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
            var result=new GsReceivePromotionRewardOk {earnedCoinInfo=GrantCoins(grant)};
            BeginWaterNotePeriod(p);
            if(spend)p.Activities.WaterNote.SpendClaims.Add(claim.dataId);
            else {
                for(int i=0;i<row.CollectItemId.Count;i++) {
                    uint id=(uint)row.CollectItemId[i];int cost=row.CollectNeedQuantity[i];
                    p.Inventory[id]-=cost;if(p.Inventory[id]==0)p.Inventory.Remove(id);result.deltaItemList.Add(ItemInfo(id,-cost));
                }
                p.Activities.WaterNote.Exchanges[page.Id+"/"+row.DataId]=used+1;
            }
            ApplyShopGrant(p,grant,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0,result.earnedItemList,result.earnedCardList);
            result.coinInfo=Coins(p);return ok(result);
        },fail);
    }
}
