internal sealed record LocalAdminReceipt(string Command, long Before, long After, ulong Time);

internal sealed record PlayerAdminChange(long Before, long After, Action Apply, Action Undo);

internal sealed partial class ProtocolRouter
{
    internal PlayerAdminChange PrepareAdminItemGrant(LocalPlayer player, int itemId, int count)
    {
        var plan = new ShopGrant();
        const BscTable.MONEY_TYPE money = BscTable.MONEY_TYPE.MONEY_TYPE_GOLD;
        if (!AddShopReward(player, plan, BscTable.REWARD_TYPE.REWARD_TYPE_ITEM, itemId, count))
            throw new ArgumentException("物品 ID 不存在，或数量不是正整数。");
        if (!CanPayAndGrant(player, plan, money, 0))
            throw new ArgumentException("这次发放会超过背包容量或数量上限。");

        bool isEquipment = catalog.ItemsById[itemId].ItemType == BscTable.ITEM_TYPE.ITEM_TYPE_EQUIPMENT;
        uint id = (uint)itemId;
        bool hadItem = player.Inventory.TryGetValue(id, out int previousQuantity);
        int previousEquipmentCount = player.EquipmentItems.Count;
        ulong previousSequence = player.NextEquipmentSequence;
        int before = isEquipment ? player.EquipmentItems.Count(item => item.ItemId == id) : previousQuantity;
        return new PlayerAdminChange(before, (long)before + count,
            () => ApplyShopGrant(player, plan, money, 0, [], []),
            () =>
            {
                if (isEquipment)
                {
                    player.EquipmentItems.RemoveRange(previousEquipmentCount, player.EquipmentItems.Count - previousEquipmentCount);
                    player.NextEquipmentSequence = previousSequence;
                }
                else if (hadItem) player.Inventory[id] = previousQuantity;
                else player.Inventory.Remove(id);
            });
    }
}
