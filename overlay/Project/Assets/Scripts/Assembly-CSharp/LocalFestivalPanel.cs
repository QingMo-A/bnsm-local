using System;
using System.Linq;
using BscTable;
using DTO;
using UnityEngine;

internal sealed class LocalFestivalPanel : MonoBehaviour
{
    private static readonly Color Ink = new Color32(54, 34, 18, 255);
    private static readonly Color GoldInk = new Color32(116, 67, 12, 255);
    private static readonly Color RareInk = new Color32(150, 55, 14, 255);
    private static readonly Color Tile = new Color32(177, 131, 48, 100);
    private static readonly Color PanelPaper = new Color32(255, 241, 196, 228);
    private static readonly Color DarkGold = new Color32(92, 55, 22, 255);
    private static readonly Color LightGold = new Color32(255, 235, 175, 255);
    private LocalShopWidgets ui;
    private LocalFestivalInfo info;
    private bool pending;
    private int tab;
    private string status;
    private BscEventMissionPopup owner;

    internal static LocalFestivalPanel Create(Transform body, BscEventMissionPopup owner)
    {
        var node = NGUITools.AddChild(body.gameObject);
        node.name = "LocalFestival";
        node.transform.localPosition = new Vector3(179, -37, -45);
        node.transform.localScale = new Vector3(.80f, .80f, 1);
        var view = node.AddComponent<LocalFestivalPanel>();
        view.owner = owner;
        return view;
    }

    internal void Show()
    {
        gameObject.SetActive(true);
        Render();
        Request(0);
    }

    private void Request(uint action, int choice = 0)
    {
        if (pending || owner.GonnaHide || !isActiveAndEnabled) return;
        pending = true;
        MonoSingleton<ClientUpdate>.Instance.DoLocalRank(new LocalRankCombatRequest
        {
            operation = LocalFestivalInfo.Operation, festivalAction = action, festivalChoice = choice,
            festivalRevision = info?.revision ?? 0, stamp = info?.rotatesAt ?? 0
        }, reply =>
        {
            if (reply.operation != LocalFestivalInfo.Operation || reply.festival == null)
            {
                if (this == null) return;
                pending = false;
                status = "请同步更新游戏和服务端后重新打开。";
                if (isActiveAndEnabled && !owner.GonnaHide) Render();
                return;
            }
            var player = MonoSingleton<MainClient>.Instance.Player;
            if (reply.coins != null) player.SetGameMoney(reply.coins);
            if (reply.festivalItems.Count > 0) player.SetChangedItem(reply.festivalItems, true, true, false);
            if (reply.festivalCards.Count > 0) player.SetAddCard(reply.festivalCards);
            if (this == null) return;
            pending = false;
            if (action == 5)
                status = "获得 " + PrizeName(reply.festival.chestContents.FirstOrDefault(item => item.slot == choice));
            else if (action == 7) status = "已招募 " + CardName(choice);
            else status = null;
            info = reply.festival;
            if (isActiveAndEnabled && !owner.GonnaHide) Render();
        }, (code, value, extra) =>
        {
            if (this == null) return;
            pending = false;
            if (!isActiveAndEnabled || owner.GonnaHide) return;
            NoticeDialog.DoModal(code, value, extra);
            if (action != 0) Request(0);
            else { status = "活动暂不可用。"; Render(); }
        });
    }

    private void Render()
    {
        if (ui != null) { ui.Root.gameObject.SetActive(false); Destroy(ui.Root.gameObject); }
        ui = new LocalShopWidgets(transform, "FestivalView", -10);
        if (info == null)
        {
            Text(0, 0, status ?? "正在读取秘市…", 22, Ink);
            return;
        }
        ui.Sprite(0, 191, 870, 48, "UI_Common_White", DarkGold);
        Text(-414, 191, "秘市代币 " + info.tokens.ToString("N0"), 24, LightGold, UIWidget.Pivot.Left);
        Text(414, 191, "定向招募 " + info.recruitProgress + " / " + LocalFestivalInfo.RecruitRounds, 21, LightGold, UIWidget.Pivot.Right);
        Tab(-292, 0, "三匣寻珍");
        Tab(0, 1, "本期奖品");
        Tab(292, 2, "获取代币");
        if (tab == 0) DrawChests();
        else if (tab == 1) DrawPrizes();
        else if (tab == 2) DrawTasks();
    }

    private void Tab(int x, int index, string caption)
    {
        var button = ui.CategoryTab(x, 138, 278, caption, () => { if (!pending) { tab = index; Render(); } });
        ui.SelectTab(button, tab == index);
    }

    private void DrawChests()
    {
        int opened = (int)info.openedThisRound;
        int cost = opened == 0 ? 0 : opened == 1 ? LocalFestivalInfo.SecondCost : LocalFestivalInfo.ThirdCost;
        bool rareUnopened = info.rarePresent && !info.chestContents.Any(prize => prize.rare);
        Text(0, 89, !info.roundActive ? "每轮 " + LocalFestivalInfo.StartCost + " 代币 · 首匣任选" :
            opened == 3 ? "本轮宝匣已全部开启" :
            rareUnopened ? "稀有货物出现！" : opened == 0 ? "请选择一个宝匣" : "已开 " + opened + " / 3 · 可继续开匣",
            23, rareUnopened ? RareInk : GoldInk);
        var art = Resources.Load<Texture2D>("LocalFestival/ClosedChest");
        for (int slot = 0; slot < 3; slot++)
        {
            int choice = slot;
            int x = (slot - 1) * 280;
            var prize = info.chestContents.FirstOrDefault(item => item.slot == slot);
            ui.Sprite(x, -34, 254, 202, "UI_Common_White", prize?.rare == true ? new Color32(242, 186, 73, 226) : PanelPaper);
            ui.Sprite(x, 48, 254, 37, "UI_Common_White", DarkGold).depth = 1;
            Text(x, 48, slot == 0 ? "左匣" : slot == 1 ? "中匣" : "右匣", 19, LightGold);
            if (prize == null && art != null) AddChestArt(x, -24, art);
            else if (prize != null)
            {
                RewardIcon(x, -7, .47f, PrizeType(prize), prize.itemId, prize.amount);
                var name = ui.Label(x, -51, PrizeName(prize), 17, prize.rare ? RareInk : Ink, UIWidget.Pivot.Center);
                name.lineWidth = 232;
                name.maxLineCount = 1;
                name.shrinkToFit = true;
            }
            else Text(x, -29, "封匣", 22, Ink);
            var button = ui.Button(x, -100, 199, prize != null ? "已开启" : !info.roundActive ? "待开局" :
                cost == 0 ? "开启此匣" : "开启 · " + cost + " 代币", () => Request(5, choice));
            ui.SetEnabled(button, info.roundActive && prize == null && info.tokens >= cost);
        }
        Text(0, -156, status ?? ("追加开匣 · 第二匣 " + LocalFestivalInfo.SecondCost +
            " 代币 · 第三匣 " + LocalFestivalInfo.ThirdCost + " 代币"), 19, Ink);
        if (!info.roundActive)
            ui.SetEnabled(ui.PrimaryButton(0, -206, 265, "开启一轮 · " + LocalFestivalInfo.StartCost + " 代币", () => Request(4)), info.tokens >= LocalFestivalInfo.StartCost);
        else if (opened > 0)
        {
            ui.Button(-144, -206, 246, "结束本轮", () => EndRound(false));
            ui.SetEnabled(ui.PrimaryButton(144, -206, 246, "下一轮 · " + LocalFestivalInfo.StartCost + " 代币", () => EndRound(true)),
                info.tokens >= LocalFestivalInfo.StartCost);
        }
    }

    private void EndRound(bool next)
    {
        if (info.openedThisRound == 3) { Request(next ? 8u : 6u); return; }
        NoticeDialog.DoModal("剩余宝匣会随本轮结束。已开启的奖品已经发放。",
            next ? "开始下一轮" : "结束本轮", () => Request(next ? 8u : 6u),
            "返回", null, true, null, "结束本轮寻珍", true);
    }

    private void AddChestArt(int x, int y, Texture2D art)
    {
        var node = NGUITools.AddChild(ui.Root.Find("Art").gameObject);
        node.name = "ClosedChest";
        node.transform.localPosition = new Vector3(x, y, -1);
        node.transform.localScale = new Vector3(142, 142, 1);
        var texture = node.AddComponent<UITexture>();
        texture.shader = Shader.Find("Unlit/Transparent Colored");
        texture.mainTexture = art;
        texture.depth = 1;
    }

    private void DrawPrizes()
    {
        ui.Sprite(-222, -42, 424, 268, "UI_Common_White", PanelPaper);
        ui.Sprite(222, -42, 424, 268, "UI_Common_White", PanelPaper);
        Text(-416, 74, "本期匣中货物", 22, GoldInk, UIWidget.Pivot.Left);
        Text(27, 74, "本期定向招募", 22, GoldInk, UIWidget.Pivot.Left);
        var prizes = info.prizeList.OrderByDescending(prize => prize.rare).ToArray();
        for (int i = 0; i < prizes.Length; i++)
        {
            var prize = prizes[i];
            int y = 40 - i * 31;
            if (prize.rare) ui.Sprite(-222, y, 395, 29, "UI_Common_White", Tile).depth = 1;
            RewardIcon(-395, y, .25f, PrizeType(prize), prize.itemId);
            var name = ui.Label(-371, y, PrizeName(prize), 17, prize.rare ? RareInk : Ink, UIWidget.Pivot.Left);
            name.lineWidth = 310;
            name.maxLineCount = 1;
            name.shrinkToFit = true;
        }
        for (int i = 0; i < info.recruitCards.Count; i++)
        {
            int card = info.recruitCards[i];
            int family = Singleton<DataTable>.Instance.GetCardData(card, false)?.EvolveFirstAncestor ?? card;
            bool owned = MonoSingleton<MainClient>.Instance.Player.cards.Any(item => item?.cardData?.EvolveFirstAncestor == family);
            string name = CardName(card);
            int y = 21 - i * 78;
            ui.Sprite(222, y, 391, 65, "UI_Common_White", Tile).depth = 1;
            RewardIcon(65, y, .47f, REWARD_TYPE.REWARD_TYPE_CARD, card);
            var caption = ui.Label(101, y, name, 18, Ink, UIWidget.Pivot.Left);
            caption.lineWidth = 177;
            caption.maxLineCount = 2;
            caption.shrinkToFit = true;
            ui.SetEnabled(ui.Button(346, y, 124, owned ? "已拥有" : info.recruitedThisPeriod ? "已兑换" : "招募",
                () => NoticeDialog.DoModal("确定招募「" + name + "」？本期可兑换一次。",
                    "招募", () => Request(7, card), "返回", null, true, null, "定向招募", true)),
                !owned && !info.recruitedThisPeriod && info.recruitProgress >= LocalFestivalInfo.RecruitRounds);
        }
        Text(0, -191, "首匣累计招募进度 · 代币与进度可带入下期", 18, Ink);
        Text(0, -219, "稀有货物 " + LocalFestivalInfo.RareChancePercent +
            "% · 连续 " + (LocalFestivalInfo.RareGuaranteeRounds - 1) + " 轮未出则下一轮必有", 17, GoldInk);
    }

    private void DrawTasks()
    {
        TaskRow(43, "今日通关冒险 2 次", info.dailyProgress + " / 2", "领 " + LocalFestivalInfo.DailyTokens + " 代币", 2, info.dailyClaimed, info.dailyProgress >= 2);
        TaskRow(-28, "本周通关势力战 3 次", info.weeklyProgress + " / 3", "领 " + LocalFestivalInfo.WeeklyTokens + " 代币", 3, info.weeklyClaimed, info.weeklyProgress >= 3);
        Text(-417, -105, "钻石兑换  ·  本周 " + (info.boughtThisWeek * LocalFestivalInfo.TokensPerPackUnit) + " / " + LocalFestivalInfo.WeeklyTokenBuyLimit, 22, GoldInk, UIWidget.Pivot.Left);
        int[] amounts = { 3, 6, 15 };
        for (int i = 0; i < amounts.Length; i++)
        {
            int units = amounts[i];
            int amount = units * LocalFestivalInfo.TokensPerPackUnit;
            int diamonds = units * LocalFestivalInfo.DiamondPricePerPackUnit;
            var button = ui.Button((i - 1) * 283, -176, 246, amount + " 代币 · " + diamonds + " 钻", () =>
                NoticeDialog.DoModal("用 " + diamonds + " 钻石兑换 " + amount + " 枚秘市代币？",
                    "兑换", () => Request(1, units), "返回", null, true, null, "兑换代币", true));
            ui.SetEnabled(button, info.boughtThisWeek + units <= LocalFestivalInfo.WeeklyBuyUnitsLimit);
        }
    }

    private void TaskRow(int y, string title, string progress, string claim, uint action, bool claimed, bool ready)
    {
        ui.Sprite(0, y, 858, 61, "UI_Common_White", Tile);
        Text(-405, y, title, 22, Ink, UIWidget.Pivot.Left);
        Text(132, y, progress, 21, GoldInk, UIWidget.Pivot.Right);
        ui.SetEnabled(ui.Button(314, y, 205, claimed ? "已领取" : claim, () => Request(action)), ready && !claimed);
    }

    private void Text(int x, int y, string label, int size, Color tint, UIWidget.Pivot pivot = UIWidget.Pivot.Center) =>
        ui.Label(x, y, label, size, tint, pivot);

    private static REWARD_TYPE PrizeType(LocalFestivalPrize prize) =>
        prize.itemId == 0 ? REWARD_TYPE.REWARD_TYPE_GOLD : REWARD_TYPE.REWARD_TYPE_ITEM;

    private void RewardIcon(int x, int y, float scale, REWARD_TYPE type, int id, int amount = 0)
    {
        var prefab = Resources.Load<GameObject>("prefabs/ui/item/BscCommonThumbnail");
        if (prefab == null) return;
        var widget = NGUITools.AddChild(ui.Root.Find("Art").gameObject, prefab);
        widget.transform.localPosition = new Vector3(x, y, -2);
        widget.transform.localScale *= scale;
        widget.GetComponent<BscCommonThumbnail>().SetInfo(type, id, amount, false, BscCommonThumbnail.TYPE.NORMAL);
        foreach (var collider in widget.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
    }

    private static string CardName(int id) => Singleton<DataTable>.Instance.GetCardData(id, false)?.GetName() ?? id.ToString();

    private static string PrizeName(LocalFestivalPrize prize)
    {
        if (prize == null) return "奖品已入账";
        if (prize.itemId == 0) return prize.amount.ToString("N0") + " 金币";
        var item = Singleton<DataTable>.Instance.GetItemData(prize.itemId, false);
        return (item?.GetName() ?? prize.itemId.ToString()) + " × " + prize.amount;
    }
}
