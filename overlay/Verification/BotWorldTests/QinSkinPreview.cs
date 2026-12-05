using System.Text.Json;

internal static class QinSkinPreview
{
    internal static async Task CheckRelease(string root)
    {
        string save = Path.GetFullPath(Path.Combine(root, "../Verification", $"qin-skin-test-{Guid.NewGuid():N}"));
        await using var runtime = new LocalRuntime(root, save, 0, 0, 0, false);
        var skin = runtime.Catalog.Skins.Single(entry => entry.Id == LocalQinSkin.Id);
        var reference = runtime.Catalog.Skins.Single(entry => entry.Id == LocalQinSkin.ReferenceSkinId);
        if (!skin.Sell || skin.SellPrice != reference.SellPrice || skin.SkinItemId != skin.Id ||
            runtime.Catalog.ItemsById[skin.SkinItemId].ItemType != BscTable.ITEM_TYPE.ITEM_TYPE_CARD_SKIN)
            throw new InvalidDataException("Release skin does not match the original shop contract.");
        if (new FullShopCatalog(runtime.Catalog).Goods.Values.Any(good => good.ProductId == skin.SkinItemId))
            throw new InvalidDataException("The new skin is exclusive to the skin shop.");

        CompetitiveRegression.Prepare(runtime);
        var player = runtime.Store.All().Single();
        ulong other = (ulong)player.CardIds.FindIndex(id =>
            runtime.Catalog.RequireCard(id).EvolveFirstAncestor != skin.AncestorCardId) + 1;
        player.CardIds.Add((uint)skin.AncestorCardId);
        ulong qin = (ulong)player.CardIds.Count;
        const uint startingDiamonds = 20000;
        player.CashPoint = startingDiamonds;
        player.VipExp = checked((uint)runtime.Catalog.Vip.First(row => row.VipLv >= skin.OpenVipLevel).LvUpNeedVipExp);
        runtime.Store.Save();

        using var peer = new Peer(root);
        await peer.Login(runtime, player.Account);
        var purchase = new GsBuyCardSkinRequest { cardSkinId = (uint)skin.Id };
        await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST, purchase);
        await peer.Request<GsBuyCardSkinOk>(GameServerCommand.GS_BUY_CARD_SKIN_REQUEST, purchase);
        await peer.Request<FailPacket>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,
            new GsChangeCardSkinRequest { cardSeq = other, cardSkinId = (uint)skin.Id }, success: false);
        await peer.Request<GsChangeCardSkinOk>(GameServerCommand.GS_CHANGE_CARD_SKIN_REQUEST,
            new GsChangeCardSkinRequest { cardSeq = qin, cardSkinId = (uint)skin.Id });

        var persisted = new PlayerStore(save, runtime.Catalog).Find(player.Uid);
        if (other == 0 || persisted == null || persisted.CashPoint != startingDiamonds - skin.SellPrice ||
            persisted.Inventory.GetValueOrDefault((uint)skin.SkinItemId) != 1 ||
            persisted.CardStates[qin].Skin != skin.Id || persisted.CardStates.GetValueOrDefault(other)?.Skin is > 0)
            throw new InvalidDataException("Release skin purchase or equip was not persisted correctly.");
        Console.WriteLine("QIN_SKIN_RELEASE_PASSED");
    }

    internal static async Task Run(string root, string folder)
    {
        var previewRoot = Path.GetFullPath(Path.Combine(root, "../Verification/qin-skin-preview"));
        if (!string.Equals(previewRoot, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Qin skin preview requires its isolated save directory.");

        await using var runtime = new LocalRuntime(root, Path.Combine(previewRoot, "saves"), 0, 0, 0, false);
        if (runtime.Store.All().Count == 0)
        {
            CompetitiveRegression.Prepare(runtime);
            var player = runtime.Store.All().Single();
            uint cardId = (uint)runtime.Catalog.Cards.Where(card => card.EvolveFirstAncestor == LocalQinSkin.AncestorId)
                .Where(card => card.Rank <= 8).MaxBy(card => card.Rank)!.Id;
            if (!player.CardIds.Contains(cardId)) player.CardIds.Add(cardId);
            runtime.Store.Save();
        }
        File.WriteAllText(Path.Combine(previewRoot, "endpoints.json"), JsonSerializer.Serialize(new { directoryPort = runtime.DirectoryPort }));
        await Task.Delay(Timeout.InfiniteTimeSpan);
    }
}
