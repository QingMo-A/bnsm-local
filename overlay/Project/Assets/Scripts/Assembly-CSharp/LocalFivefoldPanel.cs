using System.Linq;
using BscTable;
using UnityEngine;

// Uses the native activity page's framed body, scaling and close control.
internal sealed class LocalFivefoldPanel : MonoBehaviour
{
    private static readonly Color Ink = new Color32(54, 34, 18, 255);
    private static readonly Color Gold = new Color32(116, 67, 12, 255);
    private static readonly Color Paper = new Color32(255, 241, 196, 228);
    private static int selectedStage = LocalStoryChapter.QingMoChallenge;
    private LocalShopWidgets ui;
    private BscEventMissionPopup owner;
    private LocalFivefoldInfo info;
    private bool pending;

    internal static void SelectStage(int stage) { if (LocalFivefoldTrials.Find(stage) != null) selectedStage = stage; }

    internal static LocalFivefoldPanel Create(Transform body, BscEventMissionPopup owner)
    {
        var node = NGUITools.AddChild(body.gameObject);
        node.name = "LocalFivefoldTrials";
        node.transform.localPosition = new Vector3(179, -37, -45);
        node.transform.localScale = new Vector3(.8f, .8f, 1);
        var panel = node.AddComponent<LocalFivefoldPanel>();
        panel.owner = owner;
        return panel;
    }

    internal void Show()
    {
        gameObject.SetActive(true);
        pending = true;
        Render();
        LocalStoryMenu.Refresh(() => {
            if (this == null) return;
            pending = false;
            info = LocalStoryMenu.FivefoldInfo;
            if (isActiveAndEnabled && !owner.GonnaHide) Render();
        }, () => { if (this != null) { pending = false; if (isActiveAndEnabled) Render(); } });
    }

    private void Render()
    {
        if (ui != null) { ui.Root.gameObject.SetActive(false); Destroy(ui.Root.gameObject); }
        ui = new LocalShopWidgets(transform, "FivefoldView", -10);
        var trial = LocalFivefoldTrials.Find(selectedStage) ?? LocalFivefoldTrials.All[0];
        bool hard = selectedStage == trial.HardStage;
        var normalTab = ui.CategoryTab(-342, 191, 144, "常规", () => { selectedStage = trial.Stage; Render(); });
        var hardTab = ui.CategoryTab(-190, 191, 144, "绝境", () => { selectedStage = trial.HardStage; Render(); });
        normalTab.gameObject.name = "TrialNormal";
        hardTab.gameObject.name = "TrialHard";
        ui.SelectTab(normalTab, !hard);
        ui.SelectTab(hardTab, hard);
        Text(418, 191, info == null ? "正在读取进度…" : "本周已胜 " + info.weeklyCleared.Count + " / 4",
            22, Gold, UIWidget.Pivot.Right);
        for (int i = 0; i < LocalFivefoldTrials.All.Length; i++)
        {
            var entry = LocalFivefoldTrials.All[i];
            string title = entry.Name + (hard && (LocalStoryMenu.Progress(entry.HardStage)?.stars ?? 0) > 0 ? " · 已胜" : "");
            var button = ui.CategoryTab(-330 + i * 220, 138, 211, title,
                () => { selectedStage = entry.Id(hard); Render(); });
            button.gameObject.name = "Trial_" + entry.Stage;
            ui.SelectTab(button, trial == entry);
        }
        Text(0, 87, hard ? trial.Title + " · 第二波终阵" : trial.Title, 26, Gold);
        var tables = Singleton<DataTable>.Instance;
        int rankLimit = Mathf.Min((int)tables.GetNumber(NUMBER_TYPE.MAX_CARD_RANK),
            tables.GetContentOpenLevel(CONTENT_OPEN_TYPE.CONTENTS_LIMITED_CARD_EVOLVE));
        var prefab = Resources.Load<GameObject>("prefabs/ui/item/BscCommonThumbnail");
        int[] slots = { 3, 1, 0, 2, 4 };
        for (int slot = 0; slot < 5; slot++)
        {
            int position = slots[slot];
            int family = hard ? trial.FinalFamilies[position] : trial.Family;
            var fighter = tables.GetCardData(family, false);
            while (fighter != null && fighter.RankUpCardId != 0 && fighter.Rank < rankLimit && fighter.Rank < fighter.MaxRank)
            {
                var next = tables.GetCardData(fighter.RankUpCardId, false);
                if (next == null || next.EvolveFirstAncestor != family || next.Rank <= fighter.Rank || next.Rank > rankLimit) break;
                fighter = next;
            }
            int x = (slot - 2) * 164;
            ui.Sprite(x, -9, 152, 123, "UI_Common_White", Paper);
            if (prefab != null && fighter != null)
            {
                var node = NGUITools.AddChild(ui.Root.Find("Art").gameObject, prefab);
                node.transform.localPosition = new Vector3(x, 1, -2);
                node.transform.localScale *= .64f;
                node.GetComponent<BscCommonThumbnail>().SetInfo(REWARD_TYPE.REWARD_TYPE_CARD, fighter.Id, 0, false, BscCommonThumbnail.TYPE.NORMAL);
                foreach (var collider in node.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            }
            Text(x, -50, hard ? (position < 3 ? "前" : "后") + (position + 1) + " · Lv.99" : "Lv.99 · 满养成", 17, Gold);
        }
        var hint = ui.Label(0, -95, hard ? "首波五同名守擂，接着迎战终阵。\n" + trial.FinalHint : trial.Hint, 19, Ink, UIWidget.Pivot.Center);
        hint.lineWidth = 840; hint.maxLineCount = 2; hint.shrinkToFit = true;
        string item = tables.GetItemData(LocalFivefoldTrials.FirstItem, false)?.GetName() ?? "突破材料";
        Text(0, -137, "首胜：" + LocalFivefoldTrials.FirstGold.ToString("N0") + " 金币 · " + item + " × " +
            LocalFivefoldTrials.FirstItemCount + (info?.firstClaimed.Contains(trial.Stage) == true ? "（已领取）" : ""), 18, Gold);
        Text(0, -165, (hard ? "两档共享周奖：" : "周奖：") + "10 秘市代币" + (info?.weeklyCleared.Contains(trial.Stage) == true ? "（已领取）" : "") +
            " · 四擂全胜再得 20" + (info?.completionClaimed == true ? "（已领取）" : ""), 18, Ink);
        var enter = ui.PrimaryButton(0, -210, 300, pending ? "正在同步…" : info == null ? "刷新进度" : "前往挑战 · 0 体力", () => {
            if (pending) return;
            if (info == null) { Show(); return; }
            owner.DoHide();
            LocalStoryMenu.Preview(LocalStoryChapter.Find(trial.Id(hard)));
        });
        enter.gameObject.name = "EnterTrial";
        ui.SetEnabled(enter, !pending);
    }

    private void Text(int x, int y, string text, int size, Color tint, UIWidget.Pivot pivot = UIWidget.Pivot.Center) =>
        ui.Label(x, y, text, size, tint, pivot);
}
