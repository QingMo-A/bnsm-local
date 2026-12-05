using System;
using System.Linq;
using DTO;
using UnityEngine;

internal sealed partial class LocalStoryMap
{
    private Transform bountyButton, bountyLayer, bountyCard;
    private UITexture bountyShade;
    private BoxCollider bountyBackdrop;
    private LocalBountyInfo bountyInfo;
    private bool bountyPending;
    private int bountyPicker, bountyPickerPage, selectedMaterial;
    private const int BountyPageSize = 5;

    internal void OpenBountyBoard()
    {
        if (bountyLayer != null || bountyPending || GonnaHide) return;
        if (MonoSingleton<MainClient>.Instance.Player.NameCard.commonInfo.level < 20)
        {
            NoticeDialog.DoModal("玩家达到 20 级后开放江湖悬赏簿。", null, true, false, "江湖悬赏簿", true);
            return;
        }
        CollapseDrawer();
        bountyInfo = null;
        bountyPicker = bountyPickerPage = selectedMaterial = 0;
        bountyLayer = Panel(layout, "BountyBoard", 0, 0, -148);
        bountyShade = RectWidget(bountyLayer, 0, 0, 1, 1, new Color(0, 0, 0, .54f), 0);
        var backdrop = InputSurface(bountyLayer, "BountyBackdrop", 0, 0, 1, 1, -1);
        backdrop.onClick = _ => CloseBountyBoard();
        bountyBackdrop = backdrop.GetComponent<BoxCollider>();
        RenderBountyBoard();
        RequestBounty(0, 0, 0);
    }

    private void CloseBountyBoard()
    {
        if (bountyLayer == null || bountyPending) return;
        bountyLayer.gameObject.SetActive(false);
        Destroy(bountyLayer.gameObject);
        bountyLayer = bountyCard = null;
    }

    private void ResizeBountyBoard()
    {
        if (bountyLayer == null || bountyCard == null) return;
        SetSurface(bountyShade, viewportBounds);
        SetCollider(bountyBackdrop, viewportBounds);
        bountyCard.localPosition = new Vector3(safeBounds.center.x, safeBounds.center.y, -8);
    }

    private void RequestBounty(int action, int family, int material)
    {
        if (bountyPending || bountyLayer == null) return;
        bountyPending = true;
        var request = new LocalRankCombatRequest
        {
            operation = LocalStoryChapter.BountyOperation, stamp = bountyInfo?.week ?? 0,
            bountyAction = (uint)action, bountyFamily = (uint)family, bountyMaterial = (uint)material
        };
        MonoSingleton<ClientUpdate>.Instance.DoLocalRank(request, reply =>
        {
            if (this == null) return;
            bountyPending = false;
            if (reply.bounty == null || reply.operation != LocalStoryChapter.BountyOperation)
            {
                NoticeDialog.DoModal("请更新本地服务端，再打开江湖悬赏簿。", null, true, false, "江湖悬赏簿", true);
                return;
            }
            if (reply.bountyEarned.Count > 0)
            {
                MonoSingleton<MainClient>.Instance.Player.SetChangedItem(reply.bountyEarned, true, true, false);
                MonoSingleton<MainController>.Instance.OnPlayerInfoChange();
            }
            if (bountyInfo?.focusFamily != reply.bounty.focusFamily ||
                !reply.bounty.materials.Any(row => row.item == selectedMaterial))
                selectedMaterial = 0;
            bountyInfo = reply.bounty;
            bountyPicker = 0;
            RenderBountyBoard();
        }, (code, value, extra) =>
        {
            if (this == null) return;
            bountyPending = false;
            NoticeDialog.DoModal(code, value, extra);
        });
    }

    private void RenderBountyBoard()
    {
        if (bountyLayer == null) return;
        if (bountyCard != null)
        {
            bountyCard.gameObject.SetActive(false);
            Destroy(bountyCard.gameObject);
        }
        bountyCard = Panel(bountyLayer, "BountyCard", 0, 0, -8);
        InputSurface(bountyCard, "PaperHit", 0, 0, 816, 490, 0);
        RectWidget(bountyCard, 0, 0, 816, 490, new Color32(225, 217, 192, 255), 1);
        RectWidget(bountyCard, 0, 205, 810, 72, new Color32(28, 44, 52, 255), 2);
        Label(bountyCard, "BountyTitle", 0, 216, 28, "江湖悬赏簿 · 炉火又明", Paper);
        Button(bountyCard, "CloseBounty", 369, 212, 60, 45, "关闭", CloseBountyBoard);
        ResizeBountyBoard();
        if (bountyInfo == null)
        {
            Label(bountyCard, "Loading", 0, 0, 20, "正在读取悬赏进度…", Ink);
            return;
        }

        var reset = DateTimeOffset.FromUnixTimeSeconds((long)bountyInfo.resetsAt).ToOffset(TimeSpan.FromHours(8));
        Label(bountyCard, "BountyWeek", 0, 184, 15,
            "本周 " + bountyInfo.clearedTrials.Count + " / 4  ·  " + reset.ToString("MM-dd") + "  00:00 刷新（北京时间）", Gold);
        if (bountyPicker != 0) { RenderBountyPicker(); return; }

        Label(bountyCard, "TrialTitle", -203, 141, 24, "破境试锋", Ink);
        Label(bountyCard, "TrialInfo", -203, 116, 15, "任选自有卡组或借用卡组 · 每关每周记一次", Ink);
        var trials = LocalStoryChapter.All.Where(stage => stage.Trial).OrderBy(stage => stage.Id).ToArray();
        for (int index = 0; index < trials.Length; index++)
        {
            var trial = trials[index];
            float y = 73 - index * 64;
            bool cleared = bountyInfo.clearedTrials.Contains(trial.Id);
            RectWidget(bountyCard, -200, y, 380, 55, new Color32(34, 50, 57, 238), 2);
            Label(bountyCard, "Trial" + trial.Id, -300, y, 19, trial.Title + (cleared ? "  已完成" : ""), cleared ? Gold : Paper);
            Button(bountyCard, "Owned" + trial.Id, -172, y, 101, 45, "自有卡组", () => OpenBountyTrial(trial, false));
            Button(bountyCard, "Loan" + trial.Id, -60, y, 101, 45, "借用卡组", () => OpenBountyTrial(trial, true), true);
        }

        RectWidget(bountyCard, -1, 0, 2, 316, new Color32(133, 121, 93, 150), 2);
        Label(bountyCard, "Rewards", 202, 141, 24, "定向悬赏", Ink);
        string family = bountyInfo.focusFamily == 0 ? "选择已拥有的 SS 角色" : BountyCardName(bountyInfo.focusFamily);
        Button(bountyCard, "BountyFamily", 202, 99, 352, 46,
            bountyInfo.boundFamily == 0 ? family + "  ›" : family + " · 本周已选",
            () => { if (bountyInfo.boundFamily == 0) ShowBountyPicker(1); });
        string stock = bountyInfo.focusFamily == 0 ? "本周领取首档时锁定角色" :
            "持有 " + bountyInfo.fragmentStock + " 碎片" + (bountyInfo.breakthroughCost > 0 ? " · 每次突破需 " + bountyInfo.breakthroughCost : "");
        Label(bountyCard, "FragmentStock", 202, 62, 17, stock, Ink, 350);
        var material = bountyInfo.materials.FirstOrDefault(row => row.item == selectedMaterial);
        Button(bountyCard, "BountyMaterial", 202, 25, 352, 44,
            material == null ? (bountyInfo.focusFamily == 0 ? "选择角色后查看锻材" :
                bountyInfo.materials.Count == 0 ? "此角色暂无专武配方" : "选择专武锻材  ›") :
                BountyItemName(material.item) + "  " + material.owned + "/" + material.needed + "  ›",
            () => { if (bountyInfo.materials.Count > 0) ShowBountyPicker(2); });

        DrawClaim(1, "两关 · 20 碎片", bountyInfo.claimedTwo, bountyInfo.clearedTrials.Count >= 2, -25);
        DrawClaim(2, "四关 · 30 碎片 + 锻材", bountyInfo.claimedFour, bountyInfo.clearedTrials.Count >= 4, -76);
        if (bountyInfo.canClaimStarter || bountyInfo.starterClaimed)
            DrawClaim(3, "一次性 · 50 碎片", bountyInfo.starterClaimed,
                bountyInfo.focusFamily == 0 || bountyInfo.breakthroughCost > 0, -127);
        else
            Label(bountyCard, "StarterRule", 202, -127, 15, "开放超越并赢一场后可领 50 碎片", Ink);

        Button(bountyCard, "BountyStory", -203, -204, 352, 48, "江湖名帖  ·  极魔篇", () => VisitBountyStory(LocalStoryChapter.ExtremeFirstStage));
        Button(bountyCard, "BountyForge", 202, -204, 352, 48, "夜守铸炉  ·  旧炉余火", () => VisitBountyStory(8684));
    }

    private void DrawClaim(int action, string title, bool claimed, bool ready, float y)
    {
        Label(bountyCard, "Reward" + action, 146, y, 17, title, Ink);
        if (action == 2 && bountyInfo.focusFamily != 0 && bountyInfo.materials.Count == 0)
            Label(bountyCard, "NoForgeRecipe", 148, y - 18, 12, "此角色暂无对应配方", Ink);
        Button(bountyCard, "Claim" + action, 326, y, 104, 44,
            claimed ? "已领取" : ready ? "领取" : "待达成", () =>
            {
                if (claimed || !ready) return;
                if (bountyInfo.focusFamily == 0) { ShowBountyPicker(1); return; }
                if (action == 2 && bountyInfo.materials.Count > 0 && selectedMaterial == 0) { ShowBountyPicker(2); return; }
                RequestBounty(action, bountyInfo.focusFamily, action == 2 ? selectedMaterial : 0);
            }, ready && !claimed);
    }

    private void ShowBountyPicker(int kind)
    {
        if (bountyPending) return;
        bountyPicker = kind;
        bountyPickerPage = 0;
        RenderBountyBoard();
    }

    private void RenderBountyPicker()
    {
        bool pickingFamily = bountyPicker == 1;
        Label(bountyCard, "PickerTitle", 0, 140, 22, pickingFamily ? "选择本周碎片角色" : "选择专武配方中的材料", Ink);
        int count = pickingFamily ? bountyInfo.families.Count : bountyInfo.materials.Count;
        int pages = Math.Max(1, (count + BountyPageSize - 1) / BountyPageSize);
        for (int row = 0; row < BountyPageSize && bountyPickerPage * BountyPageSize + row < count; row++)
        {
            int index = bountyPickerPage * BountyPageSize + row;
            var material = pickingFamily ? null : bountyInfo.materials[index];
            string title = pickingFamily ? BountyCardName(bountyInfo.families[index]) :
                BountyItemName(material.item) + "   " + material.owned + "/" + material.needed + "   ·   " + BountyItemName(material.equipment);
            Button(bountyCard, "BountyOption" + index, 0, 92 - row * 52, 650, 46, title, () =>
            {
                if (pickingFamily) RequestBounty(0, bountyInfo.families[index], 0);
                else
                {
                    selectedMaterial = material.item;
                    bountyPicker = 0;
                    RenderBountyBoard();
                }
            });
        }
        if (count == 0) Label(bountyCard, "NoOwnedSS", 0, 26, 19, "先通过角色故事招募一名 SS 角色。", Ink);
        if (bountyPickerPage > 0)
            Button(bountyCard, "PrevBountyPage", -125, -179, 92, 44, "上一页", () => { bountyPickerPage--; RenderBountyBoard(); });
        Label(bountyCard, "BountyPage", 0, -179, 17, (bountyPickerPage + 1) + " / " + pages, Ink);
        if (bountyPickerPage + 1 < pages)
            Button(bountyCard, "NextBountyPage", 125, -179, 92, 44, "下一页", () => { bountyPickerPage++; RenderBountyBoard(); });
        Button(bountyCard, "BackFromPicker", 312, -179, 118, 44, "返回悬赏", () => { bountyPicker = 0; RenderBountyBoard(); });
    }

    private void VisitBountyStory(int stage)
    {
        if (bountyPending) return;
        CloseBountyBoard();
        var chapter = LocalStoryChapter.Find(stage);
        var route = chapters.First(row => row.Stages.Contains(chapter));
        ShowChapter(route, 0);
    }

    private void OpenBountyTrial(LocalStoryChapter trial, bool loan)
    {
        if (bountyPending) return;
        if (!loan) { LocalStoryMenu.Preview(trial); return; }
        string names = string.Join("、", trial.TrialLoanCards.Select(BountyCardName));
        NoticeDialog.DoModal(trial.Goal + "\n\n借用阵容 Lv." + trial.TrialLoanLevel + "\n" + names,
            "开始试炼", () =>
            {
                if (this == null || GonnaHide || bountyPending) return;
                bountyPending = true;
                LocalStoryMenu.StartTrialLoan(trial, () => { if (this != null) bountyPending = false; });
            }, "返回", null, true, null, trial.Title, true);
    }

    private static string BountyCardName(int id) =>
        Singleton<DataTable>.Instance.GetCardData(id, false)?.GetName() ?? id.ToString();

    private static string BountyItemName(int id) =>
        Singleton<DataTable>.Instance.GetItemData(id, false)?.GetName() ?? id.ToString();
}
