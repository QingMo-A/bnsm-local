using System.Text.Json;
using W = LocalWaterNoteFestival;

internal static class WaterNoteFestivalRegression
{
    internal static async Task Run(string root)
    {
        var checks=new List<string>();
        void Check(bool valid,string label) { if(!valid)throw new InvalidDataException(label);checks.Add(label);Console.WriteLine("PASS "+label); }
        string folder="I:/BnsmModernWork/Verification/water-note-festival-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);
        var bucket=Enumerable.Range(0,1200).GroupBy(ProtocolRouter.WaterNoteRewardIndex).ToDictionary(g=>g.Key,g=>g.Count());
        Check(bucket[-1]==900&&Enumerable.Range(0,3).All(i=>bucket[i]==100),"Exhaustive random mapping is exactly 25% whole cards and 75% trophy, equal three heroes");
        ulong monday=(ulong)new DateTimeOffset(2026,11,23,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        Check(W.PoolPeriod(monday-1)+604800==W.PoolPeriod(monday)&&W.PoolPeriod(monday+604799)==monday,"Weekly pool changes precisely Monday Beijing 04:00");
        Check(W.HeroesFor(monday).SequenceEqual(new[]{60144,20604,40074})&&!W.HeroesFor(monday).Intersect(W.HeroesFor(monday+604800)).Any()&&W.HeroesFor(monday).SequenceEqual(W.HeroesFor(monday+4*604800)),"Four deterministic weekly pools retain the supplied launch trio and cycle without overlap");
        ulong month=(ulong)new DateTimeOffset(2026,12,1,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        Check(W.Period(month-1)<month&&W.Period(month)==month&&W.PeriodEnd(month)==(ulong)new DateTimeOffset(2027,1,1,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds(),"Monthly milestones and exchange quotas use the exact Beijing 04:00 calendar boundary");
        uint draws=0;ulong spent=0;
        await using(var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false)) {
            var p=runtime.Store.GetOrCreate("water-festival");p.CashPoint=10000000;
            using var peer=new Peer(root);await peer.Login(runtime,p.Account,handshake:true);
            string State()=>JsonSerializer.Serialize(new{p.Gold,p.CashPoint,p.Inventory,p.CardIds,p.EquipmentItems,p.Activities.WaterNote,p.ActivityReceipts});
            async Task Bad<T>(GameServerCommand command,T request,string label,bool retry=false) {
                string before=State();await peer.Request<FailPacket>(command,request!,success:false,retry:retry);Check(State()==before,label+" is atomic");
            }
            async Task<GsGetPromotionUserInfoOk> Info()=>await peer.Request<GsGetPromotionUserInfoOk>(GameServerCommand.GS_GET_PROMOTION_USER_INFO_REQUEST,new GsGetPromotionUserInfoRequest());
            GsReceivePromotionRewardRequest Claim(int e,int id)=>new(){eventId=(uint)e,dataId=(uint)id,promotionType=e==W.SpendEvent?BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_SPEND:BscTable.PROMOTION_TYPE.PROMOTION_TYPE_COLLECT};
            GsBuyPromotionPackageRequest Buy(uint count)=>new(){eventId=LocalWaterNoteActivity.EventId,dataId=2,buyCount=count,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_SPECIAL_PACKAGE};
            LocalWaterNoteDrawRequest Draw(uint box,ulong? pool=null)=>new(){eventId=W.DrawEvent,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASHCHARGE_GACHA,gachaIndex=box,poolStart=pool??Math.Max(W.PoolPeriod(ProtocolRouter.Now),p.Activities.WaterNote.DrawPeriod)};
            var defs=await peer.Request<GsGetDebugPromotionInfoOk>(GameServerCommand.GS_GET_DEBUG_PROMOTION_DATA_REQUEST,new GsGetDebugPromotionInfoRequest());
            Check(defs.promotionDataList.Where(x=>W.Contains(x.Id)).Count()==4&&defs.promotionDataList.Select(x=>x.Id).Distinct().Count()==defs.promotionDataList.Count,"All four original native event pages have unique stable identities");
            Check(defs.promotionDataList.Single(x=>x.Id==W.DrawEvent).PromotionStyle==BscTable.PROMOTION_STYLE.PROMOTION_STYLE_CASH_GACHA,"Lottery reuses the original three-chest native page");
            foreach(ulong start in Enumerable.Range(0,4).Select(i=>monday+(ulong)i*604800)) {
                var cards=W.HeroesFor(start).Select(id=>runtime.Catalog.Cards.Single(x=>x.Id==id)).ToArray();
                Check(cards.All(c=>c.Rank==4)&&cards.Take(2).All(c=>c.Talent==BscTable.CARD_TALENT.CARD_TALENT_S)&&cards[2].Talent==BscTable.CARD_TALENT.CARD_TALENT_SS,"Weekly pool uses two original S and one SS at four stars: "+start);
            }
            var pages=W.Definitions(W.Period(ProtocolRouter.Now),W.PoolPeriod(ProtocolRouter.Now));
            Check(pages.Single(x=>x.Id==W.SpendEvent).PromotionInfoList.Count==13&&pages.Single(x=>x.Id==W.SnowEvent).PromotionInfoList.Count==20,"All thirteen supplied spending tiers and twenty snowflake trades are restored");
            Check(pages.Where(x=>x.Id!=W.DrawEvent).SelectMany(x=>x.PromotionInfoList).All(r=>r.ItemId.Where((id,i)=>r.ItemIdType[i]==BscTable.REWARD_TYPE.REWARD_TYPE_ITEM).All(runtime.Catalog.ItemsById.ContainsKey)),"Every exchange and milestone reward resolves to an existing original item");
            Check(LocalRuntime.SerializeReplyParts(defs).All(b=>b.Length+WireCodec.HeaderSize<=WireCodec.MaxPacketSize)&&LocalRuntime.SerializeReplyParts(await Info()).All(b=>b.Length+WireCodec.HeaderSize<=WireCodec.MaxPacketSize),"Expanded activity definitions and progress fit the original 8-KiB wire limit");
            string snapshot=State();await Info();Check(State()==snapshot,"Read-only event info never creates spend or resets receipts");
            await Bad(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SpendEvent,1),"Unmet spending milestone");
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1),"Missing water note");
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(6));
            Check(p.Activities.WaterNote.Spent==19680&&p.Inventory[700000003]==6,"Actual daily-package diamond debit advances cumulative spending in the same commit");
            snapshot=State();await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(6),retry:true);Check(State()==snapshot,"Retried purchase neither spends nor advances consumption twice");
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(0),"Forged box index");
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1,0),"Missing or stale rotation token");
            var ownedBefore=p.CardIds;
            p.CardIds=Enumerable.Repeat(10094u,300).ToList();
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1),"Full card bag rejects before random sampling or note debit");
            p.CardIds=ownedBefore;
            int cupsBefore=p.Inventory.GetValueOrDefault((uint)W.Trophy);p.Inventory[W.Trophy]=int.MaxValue;
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1),"Trophy overflow rejects before random sampling");
            if(cupsBefore==0)p.Inventory.Remove(W.Trophy);else p.Inventory[W.Trophy]=cupsBefore;
            int notes=p.Inventory[700000003];await peer.Request<GsPromotionCashChargeGachaOk>(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(2));
            Check(p.Inventory[700000003]==notes-1&&p.Activities.WaterNote.OpenBoxes.SetEquals(new uint[]{2})&&p.Activities.WaterNote.Draws==1,"A chosen chest spends one note and records exactly one opened slot");
            snapshot=State();var receipt=peer.LastPayload.ToArray();await peer.Request<GsPromotionCashChargeGachaOk>(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(2),retry:true);Check(snapshot==State()&&receipt.SequenceEqual(peer.LastPayload),"Draw retry replays identical rewards without a second RNG sample");
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1),"Changed payload under successful draw sequence",true);
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(2),"Already opened chest");
            foreach(uint box in new uint[]{1,3})await peer.Request<GsPromotionCashChargeGachaOk>(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(box));
            await peer.Request<GsPromotionCashChargeGachaOk>(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(3));
            Check(p.Activities.WaterNote.OpenBoxes.SetEquals(new uint[]{3})&&p.Activities.WaterNote.Draws==4,"All three boxes complete a round; the next chosen box starts a new round");
            var cardsNow=W.HeroesFor(W.PoolPeriod(ProtocolRouter.Now));
            foreach(int id in cardsNow)if(!p.CardIds.Contains((uint)id))p.CardIds.Add((uint)id);
            int cardCount=p.CardIds.Count; p.Inventory[700000003]=500;
            bool sawCup=false,sawCard=false;
            for(int i=0;i<90;i++) {
                uint box=(uint)(i%3+1);if(p.Activities.WaterNote.OpenBoxes.Count<3&&p.Activities.WaterNote.OpenBoxes.Contains(box))box=Enumerable.Range(1,3).Select(x=>(uint)x).First(x=>!p.Activities.WaterNote.OpenBoxes.Contains(x));
                var reward=await peer.Request<GsPromotionCashChargeGachaOk>(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(box));
                var positive=reward.deltaItemInfoList.Where(x=>x.itemCount>0).Single();
                if(positive.itemID==W.Trophy){sawCup=true;Check(positive.itemCount==1,"Non-card roll grants exactly one original trophy");}
                else {sawCard=true;var card=runtime.Catalog.Cards.Single(c=>cardsNow.Contains(c.Id)&&c.PieceId==positive.itemID);Check(positive.itemCount==GachaRules.Load(root).PieceCount(card.Talent),"Owned four-star reward converts only into the matching native fragment quantity");}
                Check(reward.earnedCardList.Count==0&&reward.deltaItemInfoList.Any(x=>x.itemID==700000003&&x.itemCount==-1),"Native draw reply separates consumed note from positive reward");
                if(sawCup&&sawCard&&i>=5)break;
            }
            Check(sawCup&&sawCard&&p.CardIds.Count==cardCount,"Real protocol exercises both outcomes without adding duplicate hero slots");
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(26));
            Check(p.Activities.WaterNote.Spent==104960,"Batch purchase counts its exact diamond cost without counting paper-note draws");
            foreach(int id in Enumerable.Range(1,13))await peer.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SpendEvent,id));
            Check(p.Inventory[W.Snow]==425&&p.Activities.WaterNote.SpendClaims.Count==13,"All reached base tiers grant exactly 425 snowflakes and their configured supplies");
            await Bad(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SpendEvent,13),"Repeated monthly milestone");
            await peer.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SnowEvent,7));
            Check(p.Inventory[W.Snow]==25&&p.EquipmentItems.Any(x=>x.ItemId==109080352),"400 snowflakes grant the exact original divine Wutian spear +11 as owned equipment");
            snapshot=State();await peer.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SnowEvent,7),retry:true);Check(snapshot==State(),"Equipment exchange retry does not duplicate the unique equipment grant");
            await Bad(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SnowEvent,7),"Exhausted one-per-period weapon exchange");
            uint gold=p.Gold;for(int i=0;i<10;i++)await peer.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SnowEvent,1));
            Check(p.Gold==gold+3000000&&p.Inventory[W.Snow]==15,"Repeatable snowflake trade consumes exactly one currency and respects its ten-use limit");
            await Bad(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.SnowEvent,1),"Eleventh limited exchange");
            p.Inventory[W.Trophy]=20;int old=p.Inventory.GetValueOrDefault((uint)W.ExchangePieces[0]);
            await peer.Request<GsReceivePromotionRewardOk>(GameServerCommand.GS_RECEIVE_PROMOTION_REWARD_REQUEST,Claim(W.TrophyEvent,1));
            Check(p.Inventory[W.Trophy]==15&&p.Inventory[(uint)W.ExchangePieces[0]]==old+20,"Trophies exchange into the named hero fragments using a separate currency ledger");
            p.Activities.WaterNote.DrawPeriod=W.PoolPeriod(ProtocolRouter.Now)+604800;
            await Bad(GameServerCommand.GS_PROMOTION_CASH_CHARGE_GACHA_REQUEST,Draw(1,W.PoolPeriod(ProtocolRouter.Now)),"Old UI or clock rollback cannot draw the preceding pool");
            p.Activities.WaterNote.DrawPeriod=W.PoolPeriod(ProtocolRouter.Now);
            var state=p.Activities.WaterNote;state.Period=W.Period(ProtocolRouter.Now)-1;state.Spent=999999;
            var info=await Info();Check(info.promotionInfo.Where(x=>x.eventId==W.SpendEvent).All(x=>x.value==0)&&state.Spent==999999,"Next period reads zero progress without mutating the old committed ledger");
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(1));
            Check(state.Spent==3280&&state.SpendClaims.Count==0&&state.Exchanges.Count==0&&p.Inventory[W.Snow]==15,"First real debit starts fresh monthly progress and limits while retaining event currencies");
            draws=state.Draws;spent=state.Spent;runtime.Store.Save();
        }
        await using(var restarted=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false)) {
            var p=restarted.Store.All().Single();Check(p.Activities.WaterNote.Draws==draws&&p.Activities.WaterNote.Spent==spent&&p.Inventory[W.Snow]==15,"Server restart preserves draws, exact spend and all carried event currencies");
        }
#if BNSM_EMBEDDED_TESTS
        const string target="embedded";
#else
        const string target="desktop";
#endif
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(typeof(LocalRuntime).Assembly.Location))).ToLowerInvariant();
        File.WriteAllText("I:/BnsmModernWork/Verification/water-note-festival-"+target+"-latest.json",JsonSerializer.Serialize(new{passed=true,checks,target,coreSha256=hash,folder,productionSaveUsed=false},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("WATER_NOTE_FESTIVAL_OK "+checks.Count);
    }
}
