using System.Text.Json;

internal static class WaterNoteRegression
{
    internal static async Task Fixture(string root,string folder)
    {
        folder=Path.GetFullPath(folder);
        if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated verification required");
        Directory.CreateDirectory(folder);
        await using var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false);
        CompetitiveRegression.Prepare(runtime);
        var player=runtime.Store.All().Single(); player.CashPoint=1000000;
        player.Inventory[LocalWaterNoteFestival.Snow]=500;
        player.Inventory[LocalWaterNoteFestival.Trophy]=100;
        uint equipment=player.EquipmentItems.First().ItemId;
        while(player.EquipmentItems.Count<201)player.EquipmentItems.Add(new(){ItemId=equipment,Sequence=player.NextEquipmentSequence++});
        foreach(int id in new[]{260000254,260000239,260000249,260000244,700000003,270000003,270000004,210002001})player.Inventory.Remove((uint)id);
        runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new{directoryPort=runtime.DirectoryPort}));
        await Task.Delay(TimeSpan.FromMinutes(45));
    }

    internal static async Task Run(string root)
    {
        string folder="I:/BnsmModernWork/Verification/water-note-protocol-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(folder);string saves=Path.Combine(folder,"saves");
        var checks=new List<string>();
        void Check(bool valid,string label){if(!valid)throw new InvalidDataException(label);checks.Add(label);Console.WriteLine("PASS "+label);}
        var boundary=(ulong)new DateTimeOffset(2026,11,28,4,0,0,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        Check(LocalWaterNoteActivity.DayIndex(boundary-1)+1==LocalWaterNoteActivity.DayIndex(boundary)&&LocalWaterNoteActivity.DayIndex(boundary)==LocalWaterNoteActivity.DayIndex(boundary+86399),"Quota day changes exactly at Beijing 04:00");
        uint persistedCash=0;
        await using(var runtime=new LocalRuntime(root,saves,0,0,0,false)) {
            var p=runtime.Store.GetOrCreate("water-test");p.CashPoint=1000000;
            ProtocolRouter.RefreshActivityDay(p.Activities,ProtocolRouter.Now);
            using var peer=new Peer(root);await peer.Login(runtime,"water-test",handshake:true);
            GsBuyPromotionPackageRequest Buy(uint id,uint count=1)=>new(){eventId=LocalWaterNoteActivity.EventId,dataId=id,buyCount=count,promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_SPECIAL_PACKAGE};
            async Task<GsGetPromotionUserInfoOk> Info()=>await peer.Request<GsGetPromotionUserInfoOk>(GameServerCommand.GS_GET_PROMOTION_USER_INFO_REQUEST,new GsGetPromotionUserInfoRequest());
            string State()=>JsonSerializer.Serialize(new{p.CashPoint,p.Inventory,p.Activities.WaterNote,p.ActivityReceipts});
            async Task Bad(GsBuyPromotionPackageRequest request,string label,bool retry=false) {
                string before=State();await peer.Request<FailPacket>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,request,retry:retry,success:false);
                Check(State()==before,label+" leaves balance, inventory, stock and receipts unchanged");
            }
            var defs=await peer.Request<GsGetDebugPromotionInfoOk>(GameServerCommand.GS_GET_DEBUG_PROMOTION_DATA_REQUEST,new GsGetDebugPromotionInfoRequest());
            var definition=defs.promotionDataList.Single(x=>x.Id==LocalWaterNoteActivity.EventId);
            Check(definition.DailyReset&&definition.PromotionStyle==BscTable.PROMOTION_STYLE.PROMOTION_STYLE_PACKAGE&&definition.PromotionInfoList.Count==2,"Restored event uses two original native package columns");
            Check(definition.PromotionInfoList[0].ItemId.SequenceEqual(new[]{260000254,260000244,260000249,260000239})&&definition.PromotionInfoList[0].Quantity.SequenceEqual(new[]{900,240,900,240})&&definition.PromotionInfoList[0].SellPrice==600&&definition.PromotionInfoList[0].MaxBuyCount==30,"600-diamond pack matches all four screenshot materials and quantities");
            Check(definition.PromotionInfoList[1].ItemId.SequenceEqual(new[]{700000003,270000003,270000004,210002001})&&definition.PromotionInfoList[1].Quantity.SequenceEqual(new[]{1,5,5,10000})&&definition.PromotionInfoList[1].SellPrice==3280&&definition.PromotionInfoList[1].MaxBuyCount==99,"3280-diamond pack matches the water note, seals and card experience");
            Check(LocalRuntime.SerializeReplyParts(defs).All(b=>b.Length+WireCodec.HeaderSize<=WireCodec.MaxPacketSize),"Activity definitions respect the original 8-KiB transport ceiling");
            string before=State();var info=await Info();Check(State()==before&&info.promotionInfo.Count(x=>x.eventId==LocalWaterNoteActivity.EventId&&x.value==0)==2,"Quota refresh is read-only and populates both buy buttons");
            var invalid=Buy(1);invalid.eventId++;await Bad(invalid,"Forged event");
            invalid=Buy(1);invalid.promotionType=BscTable.PROMOTION_TYPE.PROMOTION_TYPE_CASH_PRODUCT_PACKAGE;await Bad(invalid,"Forged purchase type");
            await Bad(Buy(999),"Unknown tier");await Bad(Buy(1,0),"Zero count");await Bad(Buy(2,uint.MaxValue),"Overflow count");
            p.CashPoint=599;await Bad(Buy(1),"Insufficient diamonds");p.CashPoint=1000000;
            p.Inventory[260000254]=int.MaxValue;await Bad(Buy(1),"Overflowing inventory");p.Inventory.Remove(260000254);
            uint existingEquipment=(uint)runtime.Catalog.Items.First(item=>item.ItemType==BscTable.ITEM_TYPE.ITEM_TYPE_EQUIPMENT).Id;
            while(p.EquipmentItems.Count<201)p.EquipmentItems.Add(new(){ItemId=existingEquipment,Sequence=p.NextEquipmentSequence++});
            var result=await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(1,2));
            Check(p.CashPoint==998800&&result.coinInfo.cashPoint==998800&&result.earnedItemList.Count==4&&p.Inventory[260000254]==1800&&p.Inventory[260000239]==480&&p.Inventory[260000249]==1800&&p.Inventory[260000244]==480,"Batch purchase commits exact server price, four deltas and quota together");
            Check(p.EquipmentItems.Count==201&&result.earnedCardList.Count==0,"Material-only packages remain purchasable with a legacy over-limit gear inventory");
            before=State();byte[] receipt=peer.LastPayload.ToArray();await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(1,2),retry:true);
            Check(State()==before&&receipt.SequenceEqual(peer.LastPayload),"Same-sequence retry returns one durable purchase receipt");
            await Bad(Buy(1,3),"Reused sequence with different payload",retry:true);
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(1,28));
            Check(p.Activities.WaterNote.Purchases[1]==30,"First tier reaches its independent daily limit");await Bad(Buy(1),"Exhausted first tier");
            uint cash=p.CashPoint;
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(2,3));
            Check(p.CashPoint==cash-9840&&p.Inventory[700000003]==3&&p.Inventory[270000003]==15&&p.Inventory[270000004]==15&&p.Inventory[210002001]==30000&&p.Activities.WaterNote.Purchases[2]==3,"Second tier remains independent and grants real original item IDs");
            p.Activities.WaterNote.Day--;info=await Info();
            Check(info.promotionInfo.Where(x=>x.eventId==LocalWaterNoteActivity.EventId).All(x=>x.value==0)&&p.Activities.WaterNote.Purchases[1]==30,"Next quota day displays fresh limits without mutating on a read");
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(2));
            Check(p.Activities.WaterNote.Purchases.Count==1&&p.Activities.WaterNote.Purchases[2]==1,"First purchase after reset atomically starts a fresh day");
            p.Activities.WaterNote.Day++;info=await Info();Check(info.promotionInfo.Single(x=>x.eventId==LocalWaterNoteActivity.EventId&&x.dataId==2).value==1,"Clock rollback cannot reopen an already recorded quota day");
            var item=runtime.Catalog.ItemsById[700000003];Check(item.NameAlias=="水之纸条"&&item.TextIconAlias=="水之纸条"&&item.Icon=="Item_Text_Blue"&&item.Atlas=="Icon_Item_101","Restored item retains its original ID and atlas with readable name and icon text");
            using(var original=File.OpenRead(Path.Combine(root,"LocalServer/data/tables/EventItemDataTable.pb"))) {
                var raw=ProtoBuf.Serializer.Deserialize<BscTable.ItemDataTable>(original).List.Single(x=>x.Id==700000003);
                Check(raw.NameAlias!="水之纸条"&&raw.TextIconAlias!="水之纸条","Item recovery leaves original source table bytes and cached source row intact");
            }
            p.Activities.WaterNote.Purchases[2]=98;cash=p.CashPoint;
            await peer.Request<GsBuyPromotionPackageOk>(GameServerCommand.GS_BUY_PROMOTION_PACKAGE_REQUEST,Buy(2));
            Check(p.CashPoint==cash-3280&&p.Activities.WaterNote.Purchases[2]==99,"99th second-tier purchase is allowed exactly once");await Bad(Buy(2),"100th second-tier purchase");
            persistedCash=p.CashPoint;runtime.Store.Save();
        }
        await using(var restarted=new LocalRuntime(root,saves,0,0,0,false)) {
            var p=restarted.Store.All().Single();Check(p.CashPoint==persistedCash&&p.Activities.WaterNote.Purchases[2]==99&&p.Inventory[700000003]==5,"Restart preserves diamonds, water notes and exhausted quota");
        }
#if BNSM_EMBEDDED_TESTS
        const string target="embedded";
#else
        const string target="desktop";
#endif
        string core=typeof(LocalRuntime).Assembly.Location;
        var report=new{passed=true,checks,folder,productionSaveUsed=false,target,coreSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(core))).ToLowerInvariant()};
        File.WriteAllText("I:/BnsmModernWork/Verification/water-note-protocol-"+target+"-latest.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("WATER_NOTE_PROTOCOL_OK "+checks.Count);
    }
}
