using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckItemSourceRoutes(Dictionary<string, bool> checks, bool enabled)
    {
        Dialog.CloseAllSpace();
        var player = MonoSingleton<MainClient>.Instance.Player;
        uint gold = player.gameInfo.coinInfo.gold, cash = player.gameInfo.coinInfo.cashPoint;
        string inventory = string.Join(";", player.items.Select(i => i.itemSeq + ":" + i.itemID + ":" + i.itemCount + ":" + i.cardSeq));
        var table = Singleton<DataTable>.Instance;
        var offsets = table.GetItemDataOffsetList().List;
        var items = new List<ItemData>();
        for (int i = 0; i < offsets.Count; i += DataOffset.FIELD_COUNT)
        {
            var row = table.GetItemData(offsets[i], false);
            if (row != null && LocalShopCatalog.FindPurchasableItem(row.Id) != null) items.Add(row);
        }
        foreach (var kind in new[] { ITEM_TYPE.ITEM_TYPE_EQUIPMENT, ITEM_TYPE.ITEM_TYPE_GEM, ITEM_TYPE.ITEM_TYPE_PIECE, ITEM_TYPE.ITEM_TYPE_INGREDIENT, ITEM_TYPE.ITEM_TYPE_EXP, ITEM_TYPE.ITEM_TYPE_EMPOWERSTONE })
        {
            var item = items.FirstOrDefault(i => i.ItemType == kind);
            checks["catalogueSample" + kind] = item != null;
            if (item == null) continue;
            string sources = string.Join(";", item.Source.Select(s => (int)s.type + ":" + s.linkId + ":" + string.Join(",", s.difficult)));
            BscQuestShortcutDialog.DoModal(item, null, LINK_TYPE.LINK_NONE);
            yield return new WaitForSecondsRealtime(.25f);
            var popup = UnityEngine.Object.FindObjectOfType<BscQuestShortcutDialog>();
            var manager = popup._listManager;
            checks["sourceModGate" + kind] = manager._listLink.Count(l => l.localShopItemId == item.Id) == (enabled ? 1 : 0);
            manager.UpdateInfo(item); manager.UpdateInfo(item); manager.OnVisibleOn(); manager.ResetListLink(); manager.UpdateItems();
            checks["pooledNoDuplicates" + kind] = manager._listLink.Count(l => l.localShopItemId > 0) == (enabled ? 1 : 0);
            checks["immutableSources" + kind] = sources == string.Join(";", item.Source.Select(s => (int)s.type + ":" + s.linkId + ":" + string.Join(",", s.difficult)));
            manager.UpdateInfo(new ItemData { Id = int.MaxValue, ItemType = kind, ShortCutAuto = false });
            checks["unknownDoesNotInherit" + kind] = manager._listLink.All(l => l.localShopItemId == 0);
            manager.UpdateInfo((CardData)null);
            checks["nullDoesNotInherit" + kind] = manager._listLink.Count == 0;
            popup.DoHide();
        }
        checks["storyPreviewExcluded"] = LocalItemSourceRoutes.ForItem(LocalStoryChapter.MaknaeFragmentId) == null;
        checks["unknownSkuExcluded"] = LocalItemSourceRoutes.ForItem(int.MaxValue) == null;

        var card = player.cards.First(c => c != null);
        var equipment = LocalEquipmentOverview.Read(card.cardData, 0, false, out _).First(i => LocalShopCatalog.FindPurchasableItem(i.Id) != null);
        foreach (var sample in new[] { new Vector3(1280, 720, 100), new Vector3(1280, 720, 70), new Vector3(1024, 768, 85), new Vector3(2340, 1080, 100) })
        {
            if (!enabled && sample.x != 1280) continue;
            Screen.SetResolution((int)sample.x, (int)sample.y, false); LocalUiScale.Instance?.Select((int)sample.z);
            yield return new WaitForSecondsRealtime(.5f);
            Dialog.CloseAllSpace();
            BscBookDialog.DoModalOverview(card, 0);
            yield return new WaitForSecondsRealtime(.5f);
            var book = UnityEngine.Object.FindObjectOfType<BscBookDialog>();
            book.SendMessage("OnBookSelected", (uint)equipment.Id, SendMessageOptions.RequireReceiver);
            book.SendMessage("OnWhereGet", SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.5f);
            var popup = UnityEngine.Object.FindObjectOfType<BscQuestShortcutDialog>();
            string suffix = (int)sample.x + "-" + (int)sample.z;
            checks["overviewSource" + suffix] = popup != null && popup._dataID == equipment.Id && popup._listManager._listLink.Any(l => l.localShopItemId == equipment.Id) == enabled;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "source-overview-" + suffix + ".png"));
            yield return new WaitForEndOfFrame();
            if (!enabled) { popup.DoHide(); continue; }
            var row = popup.GetComponentsInChildren<BscQuestShortcutItem>().FirstOrDefault(r => r._objEnable.activeInHierarchy && r._lbItemText.text.Contains("大佬商店"));
            var collider = row?._objEnable.GetComponentInChildren<Collider>();
            checks["sourceClickable" + suffix] = collider != null && SkinClick(collider.transform);
            yield return new WaitForSecondsRealtime(1.1f);
            var shop = UnityEngine.Object.FindObjectOfType<BscShopGoldDialog>();
            var offer = LocalShopCatalog.FindPurchasableItem(equipment.Id);
            checks["exactSku" + suffix] = shop != null && shop.IsBossShop && LocalShopCatalog.FocusedGoodsId == offer.GoodsId && LocalShopCatalog.FilteredCount == 1 && shop.NativePage == 0;
            checks["serverReturnedExactSku" + suffix] = player.dicShopSetData.ContainsKey(91) && player.dicShopSetData[91].goodsList.Count == 1 && player.dicShopSetData[91].goodsList[0].packageId == offer.GoodsId;
            checks["targetSearchLabel" + suffix] = shop != null && shop.GetComponent<LocalShopNativeUI>().SearchInput.text == LocalShopCatalog.SearchText;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "source-shop-" + suffix + ".png"));
            yield return new WaitForEndOfFrame();
            if (shop != null) shop.GetComponent<LocalShopNativeUI>().ClearSearch();
            yield return new WaitForSecondsRealtime(.25f);
            checks["clearRestoresCatalogue" + suffix] = LocalShopCatalog.FocusedGoodsId == 0 && LocalShopCatalog.FilteredCount > 1;
        }
        Dialog.CloseAllSpace();
        ItemCraftDialog.DoModal(ItemCraftDialog.DIALOG_TYPE.EQUIPMENT_CRAFT, (uint)equipment.Id, null, 0u);
        yield return new WaitForSecondsRealtime(.4f);
        var craft = UnityEngine.Object.FindObjectOfType<ItemCraftDialog>();
        craft.ChangeRightContainer(ItemCraftRightContainer.TYPE.ACCQUSITION, (uint)equipment.Id, new List<ulong> { (uint)equipment.Id });
        yield return new WaitForSecondsRealtime(.4f);
        var nested = craft.GetComponentInChildren<ItemAccquisitionContainer>();
        checks["craftNestedSources"] = nested != null && nested._listManager._listLink.Any(l => l.localShopItemId == equipment.Id) == enabled;
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "source-craft.png"));
        yield return new WaitForEndOfFrame();
        Dialog.CloseAllSpace();
        if (!enabled)
        {
            checks["disabledFocusRejected"] = !LocalShopCatalog.FocusItem(equipment.Id);
            BscShopGoldDialog.DoModalBoss(equipment.Id);
            checks["disabledDirectRouteRejected"] = UnityEngine.Object.FindObjectOfType<BscShopGoldDialog>() == null;
        }
        checks["routesDoNotSpend"] = gold == player.gameInfo.coinInfo.gold && cash == player.gameInfo.coinInfo.cashPoint;
        checks["routesDoNotChangeInventory"] = inventory == string.Join(";", player.items.Select(i => i.itemSeq + ":" + i.itemID + ":" + i.itemCount + ":" + i.cardSeq));
    }
}
