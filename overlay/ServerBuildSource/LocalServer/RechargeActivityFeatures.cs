internal sealed class LocalRechargeActivityState
{
    public ulong Period {get;set;}
    public uint Charged {get;set;}
    public HashSet<uint> Claims {get;set;}=[];
}

internal sealed partial class ProtocolRouter
{
    private static ulong RechargePeriod(LocalPlayer p)=>Math.Max(LocalWaterNoteFestival.Period(Now),p.Activities.Recharge.Period);
    private static uint RechargeProgress(LocalPlayer p)=>p.Activities.Recharge.Period==RechargePeriod(p)?p.Activities.Recharge.Charged:0;
    private static void BeginRechargePeriod(LocalPlayer p)
    {
        var state=p.Activities.Recharge;ulong period=RechargePeriod(p);
        if(state.Period==period)return;
        state.Period=period;state.Charged=0;state.Claims.Clear();
    }
    private void ObserveDeliveredRecharge(LocalPlayer p,uint productId)
    {
        var product=catalog.BuyCashProducts.FirstOrDefault(x=>x.Id==productId&&x.BuyType==BscTable.BUY_CASH_DATA_TYPE.BUY_CASH&&x.CNY>0&&x.Value>0);
        if(product==null)return;
        BeginRechargePeriod(p);
        p.Activities.Recharge.Charged=(uint)Math.Min(uint.MaxValue,(ulong)p.Activities.Recharge.Charged+(uint)product.Value);
    }
    private static void AddRechargeActivityInfo(LocalPlayer p,GsGetPromotionUserInfoOk result)
    {
        ulong period=RechargePeriod(p);uint count=RechargeProgress(p);
        var page=LocalRechargeActivity.Definition(period);
        foreach(var row in page.PromotionInfoList) {
            result.promotionInfo.Add(new(){eventId=LocalRechargeActivity.EventId,dataId=(uint)row.DataId,promotionType=page.PromotionType,value=count,startTime=period,endTime=LocalWaterNoteFestival.PeriodEnd(period)});
            bool claimed=p.Activities.Recharge.Period==period&&p.Activities.Recharge.Claims.Contains((uint)row.DataId);
            if(claimed||count>=row.Value)result.promotionRewardInfo.Add(new(){eventId=LocalRechargeActivity.EventId,dataId=(uint)row.DataId,promotionType=page.PromotionType,status=claimed?1u:0u});
        }
    }
    private Reply? HandleRechargeActivity(string name,object? request,LocalPlayer p,SessionKeyInfo session,byte[] payload,Func<object?,Reply> ok,Func<string,ServerErrorCode,Reply> fail)
    {
        if(request is not GsReceivePromotionRewardRequest claim||claim.eventId!=LocalRechargeActivity.EventId)return null;
        return FeatureReceipt(p,p.ActivityReceipts,name,session,payload,()=>{
            var page=LocalRechargeActivity.Definition(RechargePeriod(p));
            var row=page.PromotionInfoList.FirstOrDefault(x=>x.DataId==claim.dataId);
            if(row==null||claim.promotionType!=page.PromotionType)return fail("活动奖励无效，请刷新后重试。",ServerErrorCode.ERROR_INVALID_ID);
            if(RechargeProgress(p)<row.Value||p.Activities.Recharge.Period==RechargePeriod(p)&&p.Activities.Recharge.Claims.Contains(claim.dataId))
                return fail("累计到账钻石尚未达到该档位，或本期奖励已经领取。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
            var grant=new ShopGrant();
            for(int i=0;i<row.ItemId.Count;i++)if(!AddShopReward(p,grant,row.ItemIdType[i],row.ItemId[i],row.Quantity[i]))return fail("活动奖励配置不可用。",ServerErrorCode.ERROR_INVALID_ID);
            if(!CanPayAndGrant(p,grant,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0))return fail("库存已满，请整理后领取。",ServerErrorCode.ERROR_OVER_MAX_COUNT);
            var result=new GsReceivePromotionRewardOk{earnedCoinInfo=GrantCoins(grant)};
            BeginRechargePeriod(p);
            ApplyShopGrant(p,grant,BscTable.MONEY_TYPE.MONEY_TYPE_GOLD,0,result.earnedItemList,result.earnedCardList);
            p.Activities.Recharge.Claims.Add(claim.dataId);result.coinInfo=Coins(p);return ok(result);
        },fail);
    }
}
