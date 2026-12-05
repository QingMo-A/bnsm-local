using System.Text.Json;

internal static class RechargeActivityRegression
{
    internal static async Task Fixture(string root,string folder)
    {
        folder=Path.GetFullPath(folder);if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated fixture required");
        Directory.CreateDirectory(folder);await using var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false);
        CompetitiveRegression.Prepare(runtime);runtime.Store.All().Single().CashPoint=1000000;runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new{directoryPort=runtime.DirectoryPort}));
        await Task.Delay(TimeSpan.FromMinutes(15));
    }

    internal static async Task Run(string root)
    {
        var checks=new List<string>();void Check(bool value,string name){if(!value)throw new InvalidDataException(name);checks.Add(name);}
        string folder="I:/BnsmModernWork/Verification/recharge-activity/protocol-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);
        ulong period=LocalWaterNoteFestival.Period(ProtocolRouter.Now);uint persisted=0;
        await using(var server=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false))
        {
            var c=server.Catalog;var def=LocalRechargeActivity.Definition(period);
            Check(def.PromotionInfoList.Select(x=>x.Value).SequenceEqual(new[]{60,300,600,980,3280,6480,12960,32400,60000}),"All nine supplied thresholds exactly match the reward table");
            Check(def.PromotionInfoList.All(r=>r.ItemId.Count==3&&r.Quantity.Count==3&&r.ItemIdType.Count==3),"Every tier contains exactly three configured rewards");
            Check(c.RequireCard(LocalRechargeActivity.SunPan).Rank==4&&BuildExampleExporter.Labels(root)(c.RequireCard(LocalRechargeActivity.SunPan).NameAlias)=="黑风炫舞 孙蟠","3280 tier resolves to the original four-star Sun Pan");
            var names=BuildExampleExporter.Labels(root);
            Check(new[]{109080216,109080275,109080313}.All(id=>names(c.ItemsById[id].NameAlias).StartsWith("神·黑风")&&names(c.ItemsById[id].NameAlias).EndsWith("+11")),"All three dedicated equipment rewards are original god-grade +11 items");
            Check(def.PromotionInfoList.SelectMany(r=>r.ItemId.Where((id,i)=>r.ItemIdType[i]==BscTable.REWARD_TYPE.REWARD_TYPE_ITEM)).All(c.ItemsById.ContainsKey),"Every fragment, ticket, bag, engraving and gem exists in the original catalog");
            var p=server.Store.GetOrCreate("recharge-main");p.CashPoint=1000000;p.Ranking.ChargedTotal=900000;
            using var peer=new Peer(root);await peer.Login(server,p.Account,handshake:true);
            string State(LocalPlayer x)=>JsonSerializer.Serialize(new{x.CashPoint,x.Gold,x.Inventory,x.CardIds,x.EquipmentItems,x.Activities.Recharge,x.ActivityReceipts,x.CommerceReceipts,x.PendingCharge});
            async Task<GsGetPromotionUserInfoOk> Info()=>await peer.Request<GsGetPromotionUserInfoOk>(GameServerCommand.GS_GET_PROMOTION_USER_INFO_REQUEST,new GsGetPromotionUserInfoRequest());
            GsReceivePromotionRewardRequest Claim(int id)=>new(){eventId=LocalRechargeActivity.EventId,dataId=(uint)id,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_CHARGE};
            var info=await Info();Check(info.promotionInfo.Where(x=>x.eventId==LocalRechargeActivity.EventId).Count()==9&&info.promotionInfo.Where(x=>x.eventId==LocalRechargeActivity.EventId).All(x=>x.value==0),"Old lifetime recharge and granted wallet balance cannot manufacture event credit");
            string snapshot=State(p);await Info();Check(State(p)==snapshot,"Read-only progress queries do not mutate the recharge ledger");
            var defs=await peer.Request<GsGetDebugPromotionInfoOk>(GameServerCommand.GS_GET_DEBUG_PROMOTION_DATA_REQUEST,new GsGetDebugPromotionInfoRequest());
            Check(defs.promotionDataList.Count(x=>x.Id==LocalRechargeActivity.EventId)==1&&LocalRuntime.SerializeReplyParts(defs).All(b=>b.Length+WireCodec.HeaderSize<=WireCodec.MaxPacketSize),"New activity remains unique and fits native multipart packet limits");
            var order=new GsBuyCashProductRequest{cashProductId=1};await peer.Request<GsBuyCashProductOk>(GameServerCommand.GS_BUY_CASH_PRODUCT_REQUEST,order);
            Check(p.Activities.Recharge.Charged==0,"Creating an unpaid local order grants no recharge credit");
            uint wallet=p.CashPoint;var delivery=new GsCashProductDeliveryRequest();await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,delivery);
            Check(p.CashPoint==wallet+60&&p.Activities.Recharge.Charged==60,"Successful native delivery credits exactly sixty base diamonds atomically");
            snapshot=State(p);await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,delivery,retry:true);Check(State(p)==snapshot,"Retried delivery cannot credit the event twice");
            await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,new GsCashProductDeliveryRequest());Check(p.Activities.Recharge.Charged==60,"Polling an empty delivery queue cannot create recharge progress");
            var product=c.BuyCashProducts.Single(x=>x.Id==1);int originalBonus=product.RewardCash;product.RewardCash=40;
            await peer.Request<GsBuyCashProductOk>(GameServerCommand.GS_BUY_CASH_PRODUCT_REQUEST,new GsBuyCashProductRequest{cashProductId=1});wallet=p.CashPoint;
            await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,new GsCashProductDeliveryRequest());product.RewardCash=originalBonus;
            Check(p.CashPoint==wallet+100&&p.Activities.Recharge.Charged==120,"A simulated bonus affects wallet credit but never counts as base recharge");
            await peer.Request<GsBuyCashProductOk>(GameServerCommand.GS_BUY_CASH_PRODUCT_REQUEST,new GsBuyCashProductRequest{cashProductId=1});wallet=p.CashPoint;p.CashPoint=uint.MaxValue;snapshot=State(p);
            await peer.Request<FailPacket>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,new GsCashProductDeliveryRequest(),success:false);Check(State(p)==snapshot,"Capacity-rejected delivery retains its pending order without credit");
            p.CashPoint=wallet;await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,new GsCashProductDeliveryRequest());
            uint credit=p.Activities.Recharge.Charged;
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,new GsBuyPromotionPackageRequest{eventId=LocalWaterNoteActivity.EventId,dataId=1,buyCount=1,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_SPECIAL_PACKAGE});
            Check(p.Activities.Recharge.Charged==credit,"Spending diamonds on an activity package cannot count as recharge");
            foreach(var row in def.PromotionInfoList)
            {
                var target=server.Store.GetOrCreate("tier-"+row.DataId);target.Activities.Recharge=new(){Period=period,Charged=(uint)row.Value-1};
                using var user=new Peer(root);await user.Login(server,target.Account,handshake:true);
                var claim=Claim(row.DataId);snapshot=State(target);
                await user.Request<FailPacket>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,claim,success:false);Check(State(target)==snapshot,"Tier "+row.DataId+": one diamond short rejects without mutation");
                target.Activities.Recharge.Charged=(uint)row.Value;
                var wrong=Claim(row.DataId);wrong.promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_SPEND;snapshot=State(target);
                await user.Request<FailPacket>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,wrong,success:false);Check(State(target)==snapshot,"Tier "+row.DataId+": forged spend promotion type rejects atomically");
                var items=new Dictionary<uint,int>(target.Inventory);int cardCount=target.CardIds.Count;
                await user.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,claim);
                bool exact=true;
                for(int i=0;i<3;i++) {
                    int id=row.ItemId[i],amount=row.Quantity[i];
                    exact &= row.ItemIdType[i]==BscTable.REWARD_TYPE.REWARD_TYPE_CARD ? target.CardIds.Count==cardCount+1&&target.CardIds.Contains((uint)id)
                        : c.ItemsById[id].ItemType==BscTable.ITEM_TYPE.ITEM_TYPE_EQUIPMENT ? target.EquipmentItems.Count(e=>e.ItemId==id)==amount
                        : target.Inventory.GetValueOrDefault((uint)id)==items.GetValueOrDefault((uint)id)+amount;
                }
                Check(exact&&target.Activities.Recharge.Claims.Contains((uint)row.DataId),"Tier "+row.DataId+": all three rewards and the claim marker commit exactly");
                snapshot=State(target);await user.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,claim,retry:true);Check(State(target)==snapshot,"Tier "+row.DataId+": packet retry grants no duplicate rewards");
                await user.Request<FailPacket>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(row.DataId),success:false);Check(State(target)==snapshot,"Tier "+row.DataId+": fresh repeated claim remains rejected");
            }
            p.Activities.Recharge=new(){Period=period,Charged=60};p.Inventory[205081242]=int.MaxValue;snapshot=State(p);
            await peer.Request<FailPacket>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(1),success:false);Check(State(p)==snapshot,"Inventory overflow rejects before any partial reward or claim marker");p.Inventory.Remove(205081242);
            p.Activities.Recharge=new(){Period=period-1,Charged=60000,Claims=[1,2,3]};snapshot=State(p);info=await Info();
            Check(info.promotionInfo.Where(x=>x.eventId==LocalRechargeActivity.EventId).All(x=>x.value==0)&&State(p)==snapshot,"A new monthly period reads zero without mutating old receipts");
            await peer.Request<GsBuyCashProductOk>(GameServerCommand.GS_BUY_CASH_PRODUCT_REQUEST,new GsBuyCashProductRequest{cashProductId=1});await peer.Request<GsCashProductDeliveryOk>(GameServerCommand.GS_CASH_PRODUCT_DELIVERY_REQUEST,new GsCashProductDeliveryRequest());
            Check(p.Activities.Recharge.Period==period&&p.Activities.Recharge.Charged==60&&p.Activities.Recharge.Claims.Count==0,"First actual delivery starts a fresh monthly ledger");
            p.Activities.Recharge.Period=period+1;p.Activities.Recharge.Claims.Add(1);snapshot=State(p);info=await Info();
            Check(info.promotionInfo.Where(x=>x.eventId==LocalRechargeActivity.EventId).All(x=>x.value==60)&&State(p)==snapshot,"Clock rollback cannot reopen a previous period or clear claimed gifts");
            persisted=p.Activities.Recharge.Charged;server.Store.Save();
        }
        await using(var restart=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false))Check(restart.Store.All().Single(p=>p.Account=="recharge-main").Activities.Recharge.Charged==persisted&&restart.Store.All().Single(p=>p.Account=="tier-9").Activities.Recharge.Claims.Contains(9),"Restart preserves exact progress and highest-tier claim receipts");
#if BNSM_EMBEDDED_TESTS
        const string buildTarget="embedded";
#else
        const string buildTarget="desktop";
#endif
        File.WriteAllText("I:/BnsmModernWork/Verification/recharge-activity/protocol-"+buildTarget+"-latest.json",JsonSerializer.Serialize(new{passed=true,checks,folder,target=buildTarget,productionSaveUsed=false,coreSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(typeof(LocalRuntime).Assembly.Location))).ToLowerInvariant()},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("RECHARGE_ACTIVITY_OK "+checks.Count);
    }
    internal static void Audit(string root)
    {
        var catalog=new GameCatalog(root);var text=BuildExampleExporter.Labels(root);
        string[] names=["九星","洪莲","醉客","剑仙","洪门 金燕","寰蛇劫","口嫌体正","黑风炫舞","黑风杖","黑风项链","黑风耳环","小福袋","高级寻宝","万能卡牌碎片","黄绿刻印石","八角","三角三元气功"];
        var items=catalog.Items.Select(i=>new{i.Id,name=text(i.NameAlias),i.Step,i.Level,i.Rank,type=i.ItemType.ToString()}).Where(i=>names.Any(n=>i.name.Contains(n))).ToArray();
        var cards=catalog.UsableHeroes.Where(c=>c.Rank==4).Select(c=>new{c.Id,name=text(c.NameAlias),c.PieceId,c.Rank,c.CardSmall,c.CardBig,talent=c.Talent.ToString()}).Where(c=>names.Any(n=>c.name.Contains(n))).ToArray();
        string folder="I:/BnsmModernWork/Verification/recharge-activity";Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"catalog-audit.json"),JsonSerializer.Serialize(new{items,cards,products=catalog.BuyCashProducts.Where(p=>p.CNY>0).Select(p=>new{p.Id,p.Value,p.RewardCash,p.CNY})},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Audited {items.Length} reward variants and {cards.Length} four-star heroes");
    }
}
