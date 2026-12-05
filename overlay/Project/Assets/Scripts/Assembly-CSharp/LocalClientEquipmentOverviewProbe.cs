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
    private IEnumerator CheckEquipmentOverview()
    {
        string output = Environment.GetCommandLineArgs().First(a => a.StartsWith("-bnsm-overview-output="));
        Directory.CreateDirectory(folder = Path.GetFullPath(output.Substring("-bnsm-overview-output=".Length)));
        yield return WaitForNativePreview(() => MainController.GetGameSceneController()?.gameSceneType == GAME_SCENE_TYPE.GAME_SCENE_TOWN, 60);
        for (int i = 0; i < 12; i++)
        {
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            LocalGamePanel.Instance?.CloseNotice();
            yield return new WaitForSecondsRealtime(.15f);
        }
        Dialog.CloseAllSpace();
        var checks = new Dictionary<string, bool>();
        var player = MonoSingleton<MainClient>.Instance.Player;
        var cards = player.cards.Where(c => c != null).ToList();
        var card = cards.First();
        var inventoryBefore = string.Join(";", player.items.Select(x => x.itemID + ":" + x.itemCount + ":" + x.cardSeq));
        uint goldBefore = player.gameInfo.coinInfo.gold;
        uint cashBefore = player.gameInfo.coinInfo.cashPoint;
        // Boundary cases exercise malformed/cyclic routes and missing ancestors.
        var a = new ItemData { Id = 900001, ItemType = ITEM_TYPE.ITEM_TYPE_EQUIPMENT, ItemSubType = ITEM_SUB_TYPE.ITEM_SUB_TYPE_WEAPON, Class = card.cardData.Class, Level = 1, Step = 1, Rank = 0, Next1Id = 900002 };
        var b = new ItemData { Id = 900002, ItemType = a.ItemType, ItemSubType = a.ItemSubType, Class = a.Class, Level = 30, Step = 5, Rank = 11, Next1Id = a.Id };
        var other = new ItemData { Id = 900003, ItemType = a.ItemType, ItemSubType = a.ItemSubType, Class = a.Class, Level = 1, EvolveFirstAncestor = 899999 };
        var otherHigh = new ItemData { Id = 900004, ItemType = a.ItemType, ItemSubType = a.ItemSubType, Class = a.Class, Level = 50, EvolveFirstAncestor = 899999 };
        var collapsed = LocalEquipmentOverview.Select(new[] { b, a, a, otherHigh, other }, false, out int versions);
        checks["lowestVersionAndMissingAncestor"] = versions == 4 && collapsed.Count == 2 && collapsed.Contains(a) && collapsed.Contains(other);
        checks["cycleDoesNotLoseVersions"] = LocalEquipmentOverview.Select(new[] { b, a, otherHigh, other }, true, out _).Count == 4;
        checks["distinctNamedGearNotHiddenByRoute"] = LocalEquipmentOverview.Select(new[] { a, b }, false, out _, x => x.Id == a.Id ? "洪门斧" : "守护斧+11").Count == 2;
        checks["sameNamedRanksCollapsed"] = LocalEquipmentOverview.Select(new[] { a, b }, false, out _, x => x.Id == a.Id ? "洪门斧" : "洪门斧+11").Single() == a;
        checks["invalidContextEmpty"] = !LocalEquipmentOverview.Supports(a, null, 0) && !LocalEquipmentOverview.Supports(a, card.cardData, 6);
        checks["futureLevelVisible"] = LocalEquipmentOverview.Supports(b, card.cardData, 0);
        b.CardId = int.MaxValue;
        checks["foreignExclusiveExcluded"] = !LocalEquipmentOverview.Supports(b, card.cardData, 0);
        var rowsField = typeof(BscBookDialog).GetField("mDataList", BindingFlags.Instance | BindingFlags.NonPublic);
        foreach (var sample in new[] { new Vector3(1280, 720, 100), new Vector3(1280, 720, 85), new Vector3(1280, 720, 70), new Vector3(1024, 768, 100), new Vector3(2340, 1080, 100) })
        {
            Screen.SetResolution((int)sample.x, (int)sample.y, false);
            LocalUiScale.Instance?.Select((int)sample.z);
            yield return new WaitForSecondsRealtime(.6f);
            Dialog.CloseAllSpace();
            BscCardInfoDialog.DoModal(BscCardInfoDialog.Style.Equip, card.cardSeq, cards.Select(c => c.cardSeq).ToList(), null, null, false, false, true, true);
            yield return new WaitForSecondsRealtime(.7f);
            var equips = UnityEngine.Object.FindObjectOfType<BscCardInfoEquips>();
            string suffix = (int)sample.x + "-" + (int)sample.z;
            checks["nativeEquipPage" + suffix] = equips != null;
            if (equips == null) continue;
            for (int slot = 0; slot < 6; slot++)
            {
                if (sample.z != 100 && slot != 0) continue;
                equips.SendMessage("OnSelected", slot, SendMessageOptions.RequireReceiver);
                yield return new WaitForSecondsRealtime(.4f);
                var menu = equips.coButtons;
                var label = menu.coLabels.FirstOrDefault(l => l != null && l.gameObject.activeInHierarchy && l.text == "总览");
                string key = suffix + "-" + slot;
                checks["overviewButton" + key] = label != null;
                if (label == null) continue;
                if (slot == 0 && sample.z == 100)
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, "slot-menu-" + suffix + ".png"));
                    yield return new WaitForEndOfFrame();
                }
                var button = label.GetComponentInParent<UICommonButton>();
                var hit = button?.GetComponentInChildren<Collider>();
                checks["overviewClick" + key] = hit != null && SkinClick(hit.transform);
                yield return new WaitForSecondsRealtime(.8f);
                var book = UnityEngine.Object.FindObjectOfType<BscBookDialog>();
                checks["context" + key] = book != null && book.IsEquipmentOverview && book.OverviewTitle.Contains(LocalEquipmentOverview.SlotName(slot));
                if (book == null) continue;
                checks["summaryVisible" + key] = book.GetComponentsInChildren<UILabel>().Any(l => l.gameObject.activeInHierarchy && l.text.Contains("点击查看属性与出处"));
                var rows = ((List<BscBookListItem.Data>)rowsField.GetValue(book)).Where(r => r.mItemData != null).ToList();
                checks["filtered" + key] = rows.Count > 0 && rows.All(r => LocalEquipmentOverview.Supports(r.mItemData, card.cardData, slot) && r.mCatalogPreview);
                checks["defaultCollapsed" + key] = !book.AllOverviewVersions && rows.Count == book.OverviewItemCount;
                if (slot == 0 || slot == 3)
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, "overview-" + key + ".png"));
                    yield return new WaitForEndOfFrame();
                    int count = rows.Count;
                    book.ToggleOverviewVersions();
                    yield return new WaitForSecondsRealtime(.25f);
                    checks["expand" + key] = book.AllOverviewVersions && book.OverviewItemCount > count;
                    book.SendMessage("OnBookSelected", (uint)rows[0].mItemData.Id, SendMessageOptions.RequireReceiver);
                    book.SendMessage("OnStatus", SendMessageOptions.RequireReceiver);
                    yield return new WaitForSecondsRealtime(.3f);
                    var detail = UnityEngine.Object.FindObjectOfType<BscBookEquipInfoPopup>();
                    checks["nativeItemDetails" + key] = detail != null && !string.IsNullOrEmpty(detail.coLabelName.text);
                    if (detail != null) detail.DoHide();
                    yield return new WaitForSecondsRealtime(.2f);
                }
                book.DoHide();
                yield return new WaitForSecondsRealtime(.4f);
                checks["returnsToSameCard" + key] = equips != null && equips.gameObject.activeInHierarchy;
            }
        }
        Dialog.CloseAllSpace();
        BscBookDialog.DoModal();
        yield return new WaitForSecondsRealtime(.6f);
        var ordinary = UnityEngine.Object.FindObjectOfType<BscBookDialog>();
        checks["ordinaryBookRestored"] = ordinary != null && !ordinary.IsEquipmentOverview && ordinary.coSliderCollectCount.gameObject.activeInHierarchy;
        if (ordinary != null) ordinary.DoHide();
        checks["readOnlyCoinsAndInventory"] = player.gameInfo.coinInfo.gold == goldBefore && player.gameInfo.coinInfo.cashPoint == cashBefore && inventoryBefore == string.Join(";", player.items.Select(x => x.itemID + ":" + x.itemCount + ":" + x.cardSeq));
        var result = new Dictionary<string, object> { { "checks", checks }, { "errors", errors }, { "passed", errors == 0 && checks.Values.All(v => v) } };
        File.WriteAllText(Path.Combine(folder, "equipment-overview-native.json"), LitJson.JsonMapper.ToJson(result));
        Application.Quit();
    }
}
