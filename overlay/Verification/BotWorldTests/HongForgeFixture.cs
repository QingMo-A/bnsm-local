using System.Text.Json;

internal static class HongForgeFixture
{
    internal static async Task Run(string root, string folder)
    {
        string verification = Path.GetFullPath(Path.Combine(root, "../Verification"));
        folder = Path.GetFullPath(folder);
        if (!folder.StartsWith(verification + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Isolated verification directory required");
        Directory.CreateDirectory(folder);
        await using var runtime = new LocalRuntime(root, Path.Combine(folder, "saves"), 0, 0, 0, false);
        CompetitiveRegression.Prepare(runtime);
        var player = runtime.Store.All().Single();
        var catalog = runtime.Catalog;
        player.Level = 35;
        player.Exp = ProgressionRules.PlayerFloor(catalog, 35);
        player.StoryClears.Add(LocalStoryChapter.LegacyHongForgeStage);
        player.CardIds.Add(LocalHongCard.FirstCardId);
        ulong hong = (ulong)player.CardIds.Count;
        player.EquipmentItems.Clear();
        foreach (var card in player.CardStates.Values)
        {
            card.WeaponSequence = 0;
            card.AccessorySequences = [0, 0];
        }
        ulong AddEquipment(int id)
        {
            ulong sequence = player.NextEquipmentSequence++;
            player.EquipmentItems.Add(new LocalOwnedEquipment { ItemId = (uint)id, Sequence = sequence, RegisteredAt = ProtocolRouter.Now });
            var row = catalog.ItemsById[id];
            for (int i = 0; i < row.Material1Id.Count; i++)
            {
                uint material = (uint)row.Material1Id[i];
                player.Inventory[material] = player.Inventory.GetValueOrDefault(material) + row.Material1Value[i];
            }
            return sequence;
        }
        var blanks = LocalHongEquipment.Blanks.Select(AddEquipment).ToArray();
        var worn = AddEquipment(1900044200);
        player.CardStates[hong] = new LocalCardState { Level = 1, WeaponSequence = worn };
        uint filler = (uint)catalog.Items.First(item => item.ItemType == BscTable.ITEM_TYPE.ITEM_TYPE_EQUIPMENT && !LocalHongEquipment.IsItem(item.Id)).Id;
        while (player.EquipmentItems.Count < 202)
            player.EquipmentItems.Add(new LocalOwnedEquipment { ItemId = filler, Sequence = player.NextEquipmentSequence++, RegisteredAt = ProtocolRouter.Now });
        runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder, "endpoints.json"), JsonSerializer.Serialize(new
        {
            directoryPort = runtime.DirectoryPort, blanks, worn, hong, initialGold = player.Gold
        }));
        await Task.Delay(TimeSpan.FromMinutes(10));
    }
}
