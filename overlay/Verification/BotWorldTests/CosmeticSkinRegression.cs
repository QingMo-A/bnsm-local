using System.Text.Json;

internal static class CosmeticSkinRegression
{
    internal static void Audit(string root,string? query)
    {
        var catalog=new GameCatalog(root);var names=BuildExampleExporter.Labels(root);
        Console.WriteLine(JsonSerializer.Serialize(catalog.Cards
            .Select(c=>new{c.Id,c.EvolveFirstAncestor,c.Rank,name=names(c.NameAlias),c.CardSmall,c.CardBig,c.Minimi})
            .Where(c=>query==null?c.EvolveFirstAncestor==LocalStoryChapter.WeaponOwnerId:c.name.Contains(query,StringComparison.Ordinal)),
            new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
    }
    internal static async Task Fixture(string root,string folder,int skinId)
    {
        folder=Path.GetFullPath(folder);
        if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated verification required");
        Directory.CreateDirectory(folder);
        await using var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false);
        CompetitiveRegression.Prepare(runtime);
        var player=runtime.Store.All().Single();player.CashPoint=1000000;
        var definition=LocalCosmeticSkins.Entries.Single(entry=>entry.Id==skinId);
        uint topRank=(uint)runtime.Catalog.Cards.Where(card=>card.EvolveFirstAncestor==definition.AncestorId).MaxBy(card=>card.Rank)!.Id;
        foreach(uint id in new uint[]{50308,51308,30161,30168,31168,topRank})if(!player.CardIds.Contains(id)) {
            player.CardIds.Add(id);player.CardStates[(ulong)player.CardIds.Count]=new(){Level=99,Enchant=10};
        }
        foreach(var skin in LocalCosmeticSkins.Entries)player.Inventory.Remove((uint)skin.Id);
        ulong selected=(ulong)player.CardIds.IndexOf(topRank)+1;
        player.Deck=player.Deck.Where(seq=>seq==0||runtime.Catalog.RequireCard(player.CardIds[(int)seq-1]).EvolveFirstAncestor!=definition.AncestorId)
            .Prepend(selected).Take(5).ToList();
        runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new{directoryPort=runtime.DirectoryPort}));
        await Task.Delay(TimeSpan.FromMinutes(45));
    }
    internal static async Task Run(string root)
    {
        foreach(var definition in LocalCosmeticSkins.Entries)await CheckSkin(root,definition);
    }
    private static async Task CheckSkin(string root,LocalCosmeticSkins.Definition definition)
    {
        string folder="I:/BnsmModernWork/Verification/cosmetic-skin-protocol-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(folder);string saves=Path.Combine(folder,"saves");
        var checks=new List<string>();
        void Check(bool valid,string label){if(!valid)throw new InvalidDataException(label);checks.Add(label);Console.WriteLine("PASS "+label);}
        ulong hero=0;uint paid=0;
        var alternateSkins = LocalCosmeticSkins.Entries.Where(skin => skin.Id != definition.Id && skin.AncestorId == definition.AncestorId).ToArray();
        await using(var runtime=new LocalRuntime(root,saves,0,0,0,false)) {
            var p=runtime.Store.GetOrCreate("cosmetic-test");p.CashPoint=10000;
            var family=runtime.Catalog.Cards.Where(c=>c.EvolveFirstAncestor==definition.AncestorId).ToArray();
            var normal=family.Where(c=>c.Rank<=8).MaxBy(c=>c.Rank)!;
            p.CardIds.Add((uint)normal.Id);hero=(ulong)p.CardIds.Count;
            p.CardIds.Add((uint)family.MaxBy(c=>c.Rank)!.Id);ulong awakened=(ulong)p.CardIds.Count;
            p.CardIds.Add((uint)definition.AncestorId);ulong baseRank=(ulong)p.CardIds.Count;
            p.CardIds.Add(50101);ulong other=(ulong)p.CardIds.Count;
            var skin=runtime.Catalog.Skins.Single(x=>x.Id==definition.Id);
            Check(skin.AncestorCardId==definition.AncestorId&&skin.SkinItemId==definition.Id&&skin.SellPrice==definition.Price&&skin.OpenVipLevel==0,"Independent native shop entry belongs to exact family at configured price");
            Check(skin.Minimi==normal.Minimi&&skin.CardSmall==definition.Asset&&skin.CardBig==definition.Asset,"Additive artwork retains original animated minimi model");
            Check(runtime.Catalog.Items.Single(i=>i.Id==definition.Id).ItemType==BscTable.ITEM_TYPE.ITEM_TYPE_CARD_SKIN,"Purchase grants a genuine skin inventory token");
            var original=normal;
            string expected=definition.AncestorId switch {
                50301=>"CardSm_DBS_0058_",30161=>"CardSm_NEW_0047_",20201=>"CardSm_NEW_0058_",
                _=>throw new InvalidOperationException("Unknown cosmetic test family: "+definition.AncestorId)
            };
            Check(family.All(c=>c.CardSmall.StartsWith(expected)),"Every unskinned rank retains its original character portrait");
            string art=original.CardSmall;
            string Snapshot() {using var stream=new MemoryStream();ProtoBuf.Serializer.Serialize(stream,original);return Convert.ToBase64String(stream.ToArray());}
            string stats=Snapshot();
            using var peer=new Peer(root);await peer.Login(runtime,p.Account,handshake:true);
            GsChangeCardSkinRequest Wear(ulong card,uint id)=>new(){cardSeq=card,cardSkinId=id};
            async Task Bad<T>(GameServerCommand command,T request,string label) {
                string before=JsonSerializer.Serialize(new{p.CashPoint,p.Inventory,p.CardStates});
                await peer.Request<FailPacket>(command,request!,success:false);
                Check(before==JsonSerializer.Serialize(new{p.CashPoint,p.Inventory,p.CardStates}),label);
            }
            await Bad(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(hero,(uint)definition.Id),"Unpurchased skin cannot be worn");
            p.CashPoint=0;
            await Bad(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST,new GsBuyCardSkinRequest{cardSkinId=(uint)definition.Id},"Insufficient currency leaves balance and ownership unchanged");
            p.CashPoint=10000;
            var bought=await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST,new GsBuyCardSkinRequest{cardSkinId=(uint)definition.Id});
            paid=p.CashPoint;
            Check(paid==10000-definition.Price&&bought.deltaItemList.Single().itemID==definition.Id&&p.Inventory[(uint)definition.Id]==1,"Purchase charges exact price once and stores ownership");
            await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST,new GsBuyCardSkinRequest{cardSkinId=(uint)definition.Id},retry:true);
            Check(p.CashPoint==paid&&p.Inventory[(uint)definition.Id]==1,"Exact purchase retry cannot duplicate or charge again");
            await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST,new GsBuyCardSkinRequest{cardSkinId=(uint)definition.Id});
            Check(p.CashPoint==paid&&p.Inventory[(uint)definition.Id]==1,"Fresh purchase request for owned costume remains idempotent");
            var worn=await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(hero,(uint)definition.Id));
            Check(worn.cardInfo.cardSkinId==definition.Id&&p.CardStates[hero].Skin==definition.Id,"Owned skin is selectable on SS card");
            await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(awakened,(uint)definition.Id));
            Check(p.CardStates[awakened].Skin==definition.Id,"Awakened ranks in the same SS family share the purchased skin");
            await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(baseRank,(uint)definition.Id));
            Check(p.CardStates[baseRank].Skin==definition.Id,"Low-rank version of the same character can wear owned skin");
            await Bad(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(other,(uint)definition.Id),"Unrelated character family is rejected");
            foreach(var wrong in LocalCosmeticSkins.Entries.Where(d=>d.Id!=definition.Id))
                await Bad(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(hero,(uint)wrong.Id),"An unowned costume cannot be worn, including a second skin of the same family");
            await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(hero,0));
            Check(p.CardStates[hero].Skin==0&&p.Inventory[(uint)definition.Id]==1&&p.CashPoint==paid,"Returning to original keeps ownership and costs nothing");
            Check(original.CardSmall==art&&Snapshot()==stats,"Skin never replaces base illustration or combat statistics");
            foreach (var alternate in alternateSkins)
            {
                uint alternateId = (uint)alternate.Id;
                await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST,
                    new GsBuyCardSkinRequest { cardSkinId = alternateId });
                Check(p.CashPoint == paid - alternate.Price && p.Inventory[alternateId] == 1 &&
                    p.Inventory[(uint)definition.Id] == 1 && p.CardStates[hero].Skin == 0,
                    "A second skin for the same card has its own price, ownership and selection");
                paid = p.CashPoint;
                await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST, Wear(hero, alternateId));
                Check(p.CardStates[hero].Skin == alternateId, "The second owned skin can be selected on the same card");
            }
            await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,Wear(hero,(uint)definition.Id));
        }
        await using(var runtime=new LocalRuntime(root,saves,0,0,0,false)) {
            var p=runtime.Store.All().Single();
            Check(p.Inventory[(uint)definition.Id]==1&&p.CardStates[hero].Skin==definition.Id&&p.CashPoint==paid,"Restart preserves purchased ownership, selected costume and exact balance");
            if (alternateSkins.Length > 0)
                Check(alternateSkins.All(skin => p.Inventory.GetValueOrDefault((uint)skin.Id) == 1), "Restart preserves all purchased skins for the same card family");
        }
        var report=new{passed=true,skinId=definition.Id,ancestor=definition.AncestorId,price=definition.Price,checks=checks.Count,saveRoot=saves,productionSaveUsed=false};
        File.WriteAllText(Path.Combine(folder,"report.json"),JsonSerializer.Serialize(report));
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
