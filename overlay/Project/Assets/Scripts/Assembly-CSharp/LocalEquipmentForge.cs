#if BNSM_SERVER
extern alias game;
using game::BscTable;
#else
using BscTable;
#endif
using System;
using System.Collections.Generic;

/// <summary>Equipment rules shared by the inventory preview and authoritative mutation.</summary>
internal static class LocalEquipmentForge
{
    internal enum WearerCheck { Allowed, WrongCard, CardLevel }

    internal sealed class Recipe
    {
        internal readonly CONTENT_OPEN_TYPE Gate;
        internal readonly int Gold;
        internal readonly List<int> MaterialIds;
        internal readonly List<int> Quantities;

        internal Recipe(CONTENT_OPEN_TYPE gate, int gold, List<int> ids, List<int> quantities)
        {
            Gate = gate;
            Gold = gold;
            MaterialIds = ids;
            Quantities = quantities;
        }
    }

    internal static bool IsRoute(ItemData source, ItemData target, bool awake) =>
        source != null && target != null && source.ItemType == ITEM_TYPE.ITEM_TYPE_EQUIPMENT &&
        target.ItemType == ITEM_TYPE.ITEM_TYPE_EQUIPMENT &&
        (awake ? source.AwakningNextId : source.Next1Id) == target.Id;

    internal static ProcessData SelectProcess(ItemData source, ItemData target, bool awake,
        Func<ITEM_CARD_PROCESS_TYPE, List<ProcessData>> getProcess, out CONTENT_OPEN_TYPE gate)
    {
        gate = CONTENT_OPEN_TYPE.CONTENTS_OPEN_ITEM_CRAFT_EQUIPMENT;
        if (!IsRoute(source, target, awake)) return null;
        ITEM_CARD_PROCESS_TYPE type;
        if (awake)
        {
            switch (target.EquipmentType)
            {
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_EXTREME:
                    type = ITEM_CARD_PROCESS_TYPE.PROCESS_EQUIPMENT_AWAKNING1;
                    break;
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_MORE_EXTREME:
                    type = ITEM_CARD_PROCESS_TYPE.PROCESS_EQUIPMENT_AWAKNING2;
                    break;
                default: return null;
            }
            switch (source.EquipmentType)
            {
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_NORMAL:
                    gate = CONTENT_OPEN_TYPE.CONTENTS_OPEN_EQUIPMENT_AWAKE_EXTREME;
                    break;
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_EXTREME:
                    gate = CONTENT_OPEN_TYPE.CONTENTS_OPEN_EQUIPMENT_AWAKE_MORE_EXTREME;
                    break;
                default:
                    gate = CONTENT_OPEN_TYPE.CONTENTS_OPEN_EQUIPMENT_CHANGE;
                    break;
            }
        }
        else
        {
            switch (target.EquipmentType)
            {
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_NORMAL: type = ITEM_CARD_PROCESS_TYPE.PROCESS_EQUIPMENT_CRAFT_NORMAL; break;
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_EXTREME: type = ITEM_CARD_PROCESS_TYPE.PROCESS_EQUIPMENT_CRAFT_EXTREME; break;
                case EQUIPMENT_TYPE.EQUIPMENT_TYPE_MORE_EXTREME: type = ITEM_CARD_PROCESS_TYPE.PROCESS_EQUIPMENT_CRAFT_MORE_EXTREME; break;
                default: return null;
            }
        }
        var rows = getProcess(type);
        if (rows == null || target.Step <= 0 || target.Step > rows.Count) return null;
        var process = rows[target.Step - 1];
        return process.Probability == 100 && process.CostGold >= 0 ? process : null;
    }

    internal static Recipe Build(ItemData source, ItemData target, bool awake,
        Func<int, ItemData> getItem, Func<ITEM_CARD_PROCESS_TYPE, List<ProcessData>> getProcess)
    {
        var process = SelectProcess(source, target, awake, getProcess, out var gate);
        if (process == null) return null;
        var ids = awake ? source.AwakningMaterialId : source.Material1Id;
        var counts = awake ? source.AwakningMaterialValue : source.Material1Value;
        if (ids.Count == 0 || ids.Count != counts.Count) return null;
        var materials = new List<int>();
        var quantities = new List<int>();
        for (int i = 0; i < ids.Count; i++)
        {
            int id = ids[i], count = counts[i];
            var material = id > 0 ? getItem(id) : null;
            if (count <= 0 || material == null ||
                (material.ItemType != ITEM_TYPE.ITEM_TYPE_INGREDIENT && material.ItemType != ITEM_TYPE.ITEM_TYPE_PIECE)) return null;
            int existing = materials.IndexOf(id);
            if (existing < 0)
            {
                materials.Add(id);
                quantities.Add(count);
            }
            else
            {
                if (count > int.MaxValue - quantities[existing]) return null;
                quantities[existing] += count;
            }
        }
        return new Recipe(gate, target.Rank == 0 ? 0 : process.CostGold, materials, quantities);
    }

    internal static WearerCheck CheckWearer(ItemData item, CardData card, uint level, bool checkLevel = true, bool checkClass = true)
    {
        if (card == null) return WearerCheck.WrongCard;
        if (checkClass && !MatchesCard(item, card)) return WearerCheck.WrongCard;
        return checkLevel && item.Level > level ? WearerCheck.CardLevel : WearerCheck.Allowed;
    }

    private static bool MatchesCard(ItemData item, CardData card)
    {
        if (item.Class != CARD_CLASS.CLASS_ALL && item.Class != card.Class) return false;
        if (item.CardId != 0) return card.EvolveFirstAncestor == item.CardId;
        if (item.CardCharacterType != CARD_CHARACTER_TYPE.CARD_CHARACTER_TYPE_NONE) return item.CardCharacterType == card.CardCharacterType;
        if (item.CardFaction != CARD_FACTION.FACTION_ALL && item.CardFaction != CARD_FACTION.FACTION_NONE)
            return card.Faction == CARD_FACTION.FACTION_ALL || card.Faction == CARD_FACTION.FACTION_NONE || item.CardFaction == card.Faction;
        return item.CardGroupType == CARD_GROUP.GROUP_ALL || item.CardGroupType == CARD_GROUP.GROUP_NONE ||
            card.Group == CARD_GROUP.GROUP_ALL || card.Group == CARD_GROUP.GROUP_NONE || item.CardGroupType == card.Group;
    }
}
