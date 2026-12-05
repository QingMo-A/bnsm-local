using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BscTable;

// Read-only catalogue. Level/ownership gates belong to equipping, not discovery.
internal static class LocalEquipmentOverview
{
    internal static string SlotName(int slot) => slot == 0 ? "武器" : slot == 1 ? "项链" : slot == 2 ? "耳环" : "宝石";

    internal static bool Supports(ItemData item, CardData card, int slot)
    {
        if (item == null || card == null || slot < 0 || slot > 5) return false;
        if (slot >= 3) return item.ItemType == ITEM_TYPE.ITEM_TYPE_GEM;
        var part = slot == 0 ? ITEM_SUB_TYPE.ITEM_SUB_TYPE_WEAPON : slot == 1 ? ITEM_SUB_TYPE.ITEM_SUB_TYPE_NECKLACE : ITEM_SUB_TYPE.ITEM_SUB_TYPE_EARRING;
        return item.ItemType == ITEM_TYPE.ITEM_TYPE_EQUIPMENT && item.ItemSubType == part &&
            LocalEquipmentForge.CheckWearer(item, card, 0, false) == LocalEquipmentForge.WearerCheck.Allowed;
    }

    internal static List<ItemData> Read(CardData card, int slot, bool allVersions, out int versions)
    {
        var table = Singleton<DataTable>.Instance;
        var rows = new List<ItemData>();
        var offsets = table.GetItemDataOffsetList().List;
        for (int i = 0; i < offsets.Count; i += DataOffset.FIELD_COUNT)
        {
            var item = table.GetItemData(offsets[i], false);
            if (Supports(item, card, slot)) rows.Add(item);
        }
        // Registered story equipment is additive and need not have a legacy offset.
        foreach (var item in LocalCardRegistry.Equipment(id => table.GetItemData(id, true)))
            if (Supports(item, card, slot)) rows.Add(item);
        return Select(rows, allVersions, out versions, item => item.GetName());
    }

    internal static List<ItemData> Select(IEnumerable<ItemData> rows, bool allVersions, out int versions, Func<ItemData, string> name = null)
    {
        var items = new Dictionary<int, ItemData>();
        foreach (var row in rows) if (row != null && row.Id > 0) items[row.Id] = row;
        versions = items.Count;
        var parent = new Dictionary<int, int>();
        foreach (int id in items.Keys) parent[id] = id;
        foreach (var item in items.Values)
        {
            Join(item, item.EvolveFirstAncestor, items, parent);
            Join(item, item.Next1Id, items, parent);
            Join(item, item.AwakningNextId, items, parent);
            foreach (int next in item.NextId) Join(item, next, items, parent);
        }
        // Also group variants whose ancestor itself is absent from this catalogue.
        var roots = new Dictionary<string, int>();
        foreach (var item in items.Values)
        {
            if (item.EvolveFirstAncestor <= 0) continue;
            string key = item.ItemType + "/" + item.ItemSubType + "/" + item.Class + "/" + item.EvolveFirstAncestor;
            if (roots.TryGetValue(key, out int first)) Union(item.Id, first, parent);
            else roots[key] = item.Id;
        }
        var selected = new Dictionary<string, ItemData>();
        foreach (var item in items.Values)
        {
            // A forging route can cross differently named weapons (e.g. 神 / 究极).
            // Those remain separate discoveries; collapse only levels of the same named equipment.
            string variant = item.ItemType == ITEM_TYPE.ITEM_TYPE_EQUIPMENT && name != null ? BaseName(name(item)) : string.Empty;
            string group = allVersions ? item.Id.ToString() : Root(item.Id, parent) + "/" + variant;
            if (!selected.TryGetValue(group, out var current) || CompareVersion(item, current) < 0) selected[group] = item;
        }
        var result = new List<ItemData>(selected.Values);
        result.Sort((a, b) =>
        {
            int kind = a.ItemSubType.CompareTo(b.ItemSubType);
            if (kind != 0) return kind;
            int family = Root(a.Id, parent).CompareTo(Root(b.Id, parent));
            return family != 0 ? family : CompareVersion(a, b);
        });
        return result;
    }

    private static string BaseName(string name)
    {
        name = Regex.Replace(name ?? string.Empty, @"\[(?:[0-9a-fA-F]{6,8}|-)\]", string.Empty);
        return Regex.Replace(name, @"\s*[+＋]\s*\d+\s*$", string.Empty).Trim();
    }

    private static int CompareVersion(ItemData a, ItemData b)
    {
        int level = a.Level.CompareTo(b.Level); if (level != 0) return level;
        int type = a.EquipmentType.CompareTo(b.EquipmentType); if (type != 0) return type;
        int step = a.Step.CompareTo(b.Step); if (step != 0) return step;
        int rank = a.Rank.CompareTo(b.Rank); return rank != 0 ? rank : a.Id.CompareTo(b.Id);
    }
    private static int Root(int id, Dictionary<int, int> parent)
    {
        int root = id;
        while (parent[root] != root) root = parent[root];
        while (parent[id] != id) { int next = parent[id]; parent[id] = root; id = next; }
        return root;
    }
    private static void Union(int a, int b, Dictionary<int, int> parent)
    {
        a = Root(a, parent); b = Root(b, parent);
        if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
    }
    private static void Join(ItemData item, int id, Dictionary<int, ItemData> items, Dictionary<int, int> parent)
    {
        if (items.TryGetValue(id, out var other) && item.ItemType == other.ItemType && item.ItemSubType == other.ItemSubType && item.Class == other.Class)
            Union(item.Id, id, parent);
    }
}
