using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    [Serializable]
    private sealed class HongForgeSetup
    {
        public ulong[] blanks;
        public ulong worn;
        public ulong hong;
    }

    private IEnumerator CheckHongForge()
    {
        foreach (string arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-bnsm-hong-forge-output=", StringComparison.Ordinal))
                folder = Path.GetFullPath(arg.Substring("-bnsm-hong-forge-output=".Length));
        var setup = JsonUtility.FromJson<HongForgeSetup>(File.ReadAllText(Path.Combine(folder, "endpoints.json")));
        var checks = new Dictionary<string, bool>();
        float until = Time.realtimeSinceStartup + 100;
        while (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Game" && Time.realtimeSinceStartup < until)
            yield return new WaitForSecondsRealtime(.3f);
        yield return new WaitForSecondsRealtime(3);
        for (int i = 0; i < 12; i++)
        {
            foreach (var notice in FindObjectsOfType<NoticeDialog>()) notice.On1();
            foreach (var notice in FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            if (LocalGamePanel.Instance != null) LocalGamePanel.Instance.CloseNotice();
            yield return new WaitForSecondsRealtime(.15f);
        }
        Dialog.CloseAllSpace();
        var player = MonoSingleton<MainClient>.Instance.Player;
        var inventory = player.inventory;
        checks["fullBag"] = player.GetItemCount(ITEM_TYPE.ITEM_TYPE_EQUIPMENT, ITEM_SUB_TYPE.ITEM_SUB_TYPE_NONE) >= BSC_DEFINE.MAX_EQUIPMENT_ITEM_COUNT;
        ItemCraftDialog.DoModal(setup.hong, 0, null, null, false);
        yield return new WaitForSecondsRealtime(.7f);
        var blocked = FindObjectOfType<ItemCraftDialog>();
        var before = player.GetItem(setup.worn).itemID;
        var quote = blocked == null ? null : inventory.PreviewEquipmentForge(blocked.CraftResultItemId, before, setup.hong, 0, false);
        bool stocked = quote?.Recipe != null;
        if (stocked)
            for (int i = 0; i < quote.Recipe.MaterialIds.Count; i++)
                stocked &= player.GetItemCount((uint)quote.Recipe.MaterialIds[i]) >= quote.Recipe.Quantities[i];
        checks["wornMaterialsSufficient"] = stocked;
        checks["levelExplained"] = blocked != null && quote?.Block == Inventory.ForgeBlock.CardLevel &&
            ((ItemCraftContainer)blocked.rightContainer).craftBtnLb.text == "等级不足";
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "forge-card-level.png"));
        if (blocked != null) blocked.rightContainer.SendMessage("OnOK", SendMessageOptions.RequireReceiver);
        yield return new WaitForSecondsRealtime(.5f);
        checks["blockedDidNotConsume"] = player.GetItem(setup.worn).itemID == before;
        Dialog.CloseAllSpace();

        foreach (ulong serial in setup.blanks)
        {
            var source = player.GetItem(serial);
            uint target = (uint)source.itemData.Next1Id;
            var plan = inventory.PreviewEquipmentForge(target, source.itemID, 0, 0, false);
            uint gold = player.gameInfo.coinInfo.gold;
            var counts = plan.Recipe.MaterialIds.ConvertAll(id => player.GetItemCount((uint)id));
            BscBagDialog.DoModal("install");
            yield return new WaitForSecondsRealtime(.7f);
            var bag = FindObjectOfType<BscBagDialog>();
            if (bag != null) bag.OnHigherButtonClick(inventory.GetInventoryUserItem(serial));
            yield return new WaitForSecondsRealtime(.8f);
            var forge = FindObjectOfType<ItemCraftDialog>();
            var control = forge == null ? null : (ItemCraftContainer)forge.rightContainer;
            checks["button" + target] = plan.Block == Inventory.ForgeBlock.None && control != null &&
                forge.CraftResultItemId == target && control.craftBtnLb.color.b > .9f;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "forge-ready-" + target + ".png"));
            if (control != null) control.SendMessage("OnOK", SendMessageOptions.RequireReceiver);
            until = Time.realtimeSinceStartup + 10;
            while (player.GetItem(serial).itemID != target && Time.realtimeSinceStartup < until)
                yield return new WaitForSecondsRealtime(.1f);
            bool materialsConsumed = true;
            for (int i = 0; i < counts.Count; i++)
                materialsConsumed &= player.GetItemCount((uint)plan.Recipe.MaterialIds[i]) == counts[i] - (uint)plan.Recipe.Quantities[i];
            checks["forged" + target] = player.GetItem(serial).itemID == target &&
                player.gameInfo.coinInfo.gold == gold - (uint)plan.Gold && materialsConsumed;
            yield return new WaitForSecondsRealtime(.8f);
            Dialog.CloseAllSpace();
            yield return new WaitForSecondsRealtime(.4f);
        }
        bool passed = errors == 0;
        foreach (bool check in checks.Values) passed &= check;
        File.WriteAllText(Path.Combine(folder, "hong-forge.json"), LitJson.JsonMapper.ToJson(new { passed, errors, checks }));
        Application.Quit(passed ? 0 : 1);
    }
}
