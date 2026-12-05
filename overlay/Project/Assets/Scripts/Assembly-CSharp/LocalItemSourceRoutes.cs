using System.Collections.Generic;
using BscTable;

/// <summary>Optional acquisition links, derived from the actual purchasable catalogue.</summary>
internal static class LocalItemSourceRoutes
{
    internal static bool Enabled => LocalMode.Enabled && LocalContentPackages.LocalToolsEnabled;

    internal static BscQuestShortcutDialog.LINK_INFO ForItem(int itemId)
    {
        if (!Enabled || LocalShopCatalog.FindPurchasableItem(itemId) == null) return null;
        return new BscQuestShortcutDialog.LINK_INFO {
            linkType = LINK_TYPE.LINK_SHOP, linkId = 91, localShopItemId = itemId,
            isOpen = true, isActiveGoImpossible = false,
            strIconName = Global.hudIconsPath + "HUDicons_Gold", strDesc = "大佬商店 · 查看此物品"
        };
    }

    internal static void Append(List<BscQuestShortcutDialog.LINK_INFO> links, int itemId)
    {
        if (links.Exists(link => link.localShopItemId == itemId && itemId > 0)) return;
        var route = ForItem(itemId);
        if (route != null) links.Insert(0, route);
    }
}
