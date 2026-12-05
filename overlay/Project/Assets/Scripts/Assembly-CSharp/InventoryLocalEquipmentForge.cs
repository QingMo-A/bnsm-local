using System;
using System.Collections.Generic;
using BscTable;
using DTO;

public partial class Inventory
{
    internal enum ForgeBlock { None, Recipe, Instance, PlayerLevel, CardLevel, WrongCard, Materials, Gold }

    internal sealed class EquipmentForgePreview
    {
        internal LocalEquipmentForge.Recipe Recipe;
        internal InventoryUserItem BaseItem;
        internal ForgeBlock Block;
        internal int RequiredLevel;
        internal long Gold;
        internal bool NeedsComposition;
        internal bool EnoughGold;

        internal string ButtonText
        {
            get
            {
                switch (Block)
                {
                    case ForgeBlock.Recipe: return "配方不可用";
                    case ForgeBlock.Instance: return "请重选装备";
                    case ForgeBlock.PlayerLevel:
                    case ForgeBlock.CardLevel: return "等级不足";
                    case ForgeBlock.WrongCard: return "卡牌不符";
                    case ForgeBlock.Materials: return "材料不足";
                    case ForgeBlock.Gold: return "金币不足";
                    default: return null;
                }
            }
        }

        internal string Message
        {
            get
            {
                switch (Block)
                {
                    case ForgeBlock.Recipe: return "这条装备配方不可用。";
                    case ForgeBlock.Instance: return "装备的穿戴或锻造状态已变化，请重新选中这件装备。";
                    case ForgeBlock.PlayerLevel: return RequiredLevel == int.MaxValue ? "当前版本尚未开放该功能。" : $"玩家达到 {RequiredLevel} 级后可进行此操作。";
                    case ForgeBlock.CardLevel: return $"穿戴卡牌需达到 {RequiredLevel} 级。也可以卸下装备，在背包里锻造。";
                    case ForgeBlock.WrongCard: return "锻造后的装备无法由这张卡牌穿戴。";
                    case ForgeBlock.Materials: return "现有材料及可合成的下级材料不足。";
                    case ForgeBlock.Gold: return $"金币不足，本次共需 {Gold:N0} 金币。";
                    default: return "";
                }
            }
        }
    }

    internal EquipmentForgePreview PreviewEquipmentForge(uint targetId, uint sourceId, ulong cardSeq, uint slot, bool awake, InventoryUserItem selected = null)
    {
        var table = Singleton<DataTable>.Instance;
        var player = MonoSingleton<MainClient>.Instance.Player;
        var source = table.GetItemData((int)sourceId, false);
        var target = table.GetItemData((int)targetId, false);
        var preview = new EquipmentForgePreview
        {
            Recipe = LocalEquipmentForge.Build(source, target, awake, id => table.GetItemData(id, false),
                type => table.GetItemCardProcessData(type)?.ProcessDataList),
            Block = ForgeBlock.Recipe
        };
        if (preview.Recipe == null) return preview;

        var recipe = preview.Recipe;
        bool free = LocalDebugRules.FreeCraft(targetId, awake);
        preview.Gold = free ? 0 : recipe.Gold;
        preview.EnoughGold = player.gameInfo.coinInfo.gold >= preview.Gold;
        ulong selectedSequence = selected?.GetItemSequence() ?? 0;
        var owned = cardSeq != 0 ? GetEquipedItem(cardSeq, slot)
            : selectedSequence != 0 ? GetInventoryUserItem(selectedSequence)
            : GetInventoryUserItems(sourceId)?.Find(item => !item.GetAttached());
        if (owned == null || owned.GetItemID() != sourceId || owned.GetItemSequence() == 0 ||
            (selectedSequence != 0 && owned.GetItemSequence() != selectedSequence) ||
            (cardSeq == 0 && owned.GetAttached()))
        {
            preview.Block = ForgeBlock.Instance;
            return preview;
        }
        preview.BaseItem = owned;

        int level = table.GetContentOpenLevel(recipe.Gate);
        if (player.NameCard.commonInfo.level < level)
        {
            preview.Block = ForgeBlock.PlayerLevel;
            preview.RequiredLevel = level;
            return preview;
        }
        if (cardSeq != 0)
        {
            var card = player.GetCard(cardSeq);
            var wearer = LocalEquipmentForge.CheckWearer(target, card?.cardData, card == null ? 0u : (uint)card.cardLevel);
            if (wearer != LocalEquipmentForge.WearerCheck.Allowed)
            {
                preview.Block = wearer == LocalEquipmentForge.WearerCheck.CardLevel ? ForgeBlock.CardLevel : ForgeBlock.WrongCard;
                preview.RequiredLevel = target.Level;
                return preview;
            }
        }
        if (!free)
        {
            if (!LocalPlanMaterials(recipe.MaterialIds, recipe.Quantities, recipe.Gold, 0, 0,
                out long total, out _, out var made))
            {
                preview.Block = ForgeBlock.Materials;
                return preview;
            }
            preview.Gold = total;
            preview.NeedsComposition = made.Count != 0;
            preview.EnoughGold = player.gameInfo.coinInfo.gold >= total;
        }
        preview.Block = preview.EnoughGold ? ForgeBlock.None : ForgeBlock.Gold;
        return preview;
    }

    private bool HandleLocalEquipmentForge(uint targetId, uint sourceId, ulong cardSeq, uint slot, bool awake, InventoryUserItem selected)
    {
        if (!LocalMode.Enabled || Singleton<DataTable>.Instance.GetItemData((int)sourceId, false)?.ItemType != ITEM_TYPE.ITEM_TYPE_EQUIPMENT)
            return false;
        var preview = PreviewEquipmentForge(targetId, sourceId, cardSeq, slot, awake, selected);
        if (preview.Block != ForgeBlock.None)
        {
            ToastPopup.DoModal(preview.Message, (Action)null);
            return true;
        }

        void Execute()
        {
            var current = PreviewEquipmentForge(targetId, sourceId, cardSeq, slot, awake, preview.BaseItem);
            if (current.Block != ForgeBlock.None)
            {
                ToastPopup.DoModal(current.Message, (Action)null);
                return;
            }
            if (awake) EquipmentAwakeRequest(cardSeq, targetId, current.BaseItem);
            else EquipmentCraftRequest(cardSeq, targetId, current.BaseItem);
        }

        if (preview.NeedsComposition && LocalConfirmMaterials(preview.Recipe.MaterialIds, preview.Recipe.Quantities,
            preview.Recipe.Gold, 0, 0, Execute)) return true;
        Execute();
        return true;
    }
}
