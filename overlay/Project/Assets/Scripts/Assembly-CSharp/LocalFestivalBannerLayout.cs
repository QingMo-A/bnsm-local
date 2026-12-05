using System.Collections.Generic;
using BscTable;
using DTO;
using UnityEngine;

// The restored monthly promotions share native banner/button assets and one bounded composition.
public sealed class LocalFestivalBannerLayout : MonoBehaviour
{
    private BscEventBodyBannerMission body;
    private Transform canvas;
    private readonly List<WidgetState> originals = new List<WidgetState>();
    private bool originalTableEnabled;
    private UILabel balance, footer;
    private PromotionData currentData;
    private long lastAmount = long.MinValue;
    private float nextRefresh;

    internal static bool Supports(int id)
    {
        return LocalMode.Enabled && (id == LocalRechargeActivity.EventId || id == LocalWaterNoteFestival.SpendEvent || LocalWaterNoteFestival.IsExchange(id));
    }

    internal static bool Prepare(BscEventBodyBannerMission owner, PromotionData data)
    {
        var layout = owner.GetComponent<LocalFestivalBannerLayout>();
        if (layout) layout.Restore();
        if (!Supports(data.Id)) return false;
        if (!layout)
        {
            layout = owner.gameObject.AddComponent<LocalFestivalBannerLayout>();
            layout.body = owner;
            layout.canvas = owner.coBanner.transform.parent;
            layout.Capture(owner.coBanner);
            layout.Capture(owner.coLabelHead);
            layout.Capture(owner.coLabelSub);
            if (owner.coButtonJoin) layout.Capture(owner.coButtonJoin.transform);
            if (owner.coTableInfo) layout.originalTableEnabled = owner.coTableInfo.enabled;
            layout.balance = layout.Caption("FestivalBalance");
            layout.footer = layout.Caption("FestivalRefresh");
        }
        return true;
    }

    internal static Texture Artwork(int id)
    {
        string suffix = id == LocalRechargeActivity.EventId || id == LocalWaterNoteFestival.SpendEvent ? "" : id == LocalWaterNoteFestival.SnowEvent ? "2" : "3";
        return Resources.Load<Texture2D>("ui/textures/UI_EventMission_BannerMission" + suffix);
    }

    private void Capture(Component value) { if (value) Capture(value.transform); }
    private void Capture(Transform value) { if (value) originals.Add(new WidgetState(value)); }

    private void Restore()
    {
        currentData = null; lastAmount = long.MinValue;
        foreach (var state in originals) state.Restore();
        if (body && body.coTableInfo) body.coTableInfo.enabled = originalTableEnabled;
        if (balance) balance.gameObject.SetActive(false);
        if (footer) footer.gameObject.SetActive(false);
    }

    private UILabel Caption(string name)
    {
        var go = new GameObject(name); go.layer = gameObject.layer; go.transform.SetParent(canvas, false);
        go.transform.localPosition = new Vector3(0, 0, -45);
        var label = go.AddComponent<UILabel>(); label.font = body.coLabelSub.font; label.depth = body.coLabelSub.depth + 2;
        return label;
    }

    private void Text(UILabel label, string value, float x, float y, int size, int width, Color color, bool outline)
    {
        if (!label) return;
        label.gameObject.SetActive(true); label.shrinkToFit = false; label.pivot = UIWidget.Pivot.TopLeft;
        label.transform.localScale = new Vector3(size, size, 1);
        label.lineWidth = width; label.maxLineCount = 0; label.wrapByChar = true; label.supportEncoding = false;
        label.gradientIndex = 0; label.color = color; label.effectStyle = outline ? UILabel.Effect.Outline : UILabel.Effect.None;
        label.effectColor = new Color(.17f, .09f, .04f, .9f); label.text = value;
        LocalPageGeometry.At(canvas, label.transform, x, y); label.MarkAsChanged();
    }

    internal void Arrange(PromotionData data)
    {
        if (body.coTableInfo) body.coTableInfo.enabled = false;
        LocalPageGeometry.Surface(canvas, body.coBanner.transform, new Rect(-365, -110, 730, 365));
        bool recharge = data.Id == LocalRechargeActivity.EventId;
        bool spend = data.Id == LocalWaterNoteFestival.SpendEvent || recharge;
        bool snow = data.Id == LocalWaterNoteFestival.SnowEvent;
        float left = spend ? -325 : 10;
        string headline = recharge ? "累计充值 · 领好礼" : spend ? "花钻石 · 送好礼" : snow ? "攒雪花 · 兑好礼" : "集奖杯 · 换好礼";
        string description = recharge ? "本地模拟充值，无需真实支付。\n四星孙蟠、专武与宝石等你领。" : spend ? "累计消费，解锁分档好礼。\n角色碎片、不融雪花等你领。"
            : snow ? "角色碎片、神级专武，\n还有双色刻印石等你兑换。"
            : "开箱积攒奖杯，定向兑换\n角色碎片与实用养成物资。";
        Text(body.coLabelHead, headline, left, 207, 34, 325, new Color(1, .88f, .48f), true);
        Text(body.coLabelSub, description, left, 159, 22, 325, Color.white, true);
        LocalPageGeometry.At(canvas, body.coButtonJoin.transform, spend ? -215 : 190, spend ? 48 : -48);
        string button = recharge ? "查看充值好礼" : spend ? "查看消费好礼" : "前往兑换";
        body.coButtonJoin.SetText(button);
        foreach (var label in body.coLabelButtons) if (label) label.text = button;

        currentData = data;
        Text(balance, "", -325, -145, 23, 650, new Color(.26f, .14f, .05f), false);
        RefreshBalance();
        Text(footer, spend ? "每月1日04:00开启新一期 · 每档每期可领一次（北京时间）"
            : "每月1日04:00刷新兑换次数 · 道具跨期保留（北京时间）", -325, -193, 19, 650, new Color(.40f, .27f, .13f), false);
    }

    private void LateUpdate()
    {
        if (currentData == null || Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .25f;
        RefreshBalance();
    }

    private void RefreshBalance()
    {
        var player = MonoSingleton<MainClient>.Instance.Player;
        bool recharge = currentData.Id == LocalRechargeActivity.EventId;
        bool spend = currentData.Id == LocalWaterNoteFestival.SpendEvent || recharge;
        bool snow = currentData.Id == LocalWaterNoteFestival.SnowEvent;
        long amount;
        if (spend)
        {
            var progress = player.GetPromotionInfo(currentData.Id, 1);
            amount = progress == null ? 0 : progress.value;
        }
        else
        {
            var item = player.GetItem((uint)(snow ? LocalWaterNoteFestival.Snow : LocalWaterNoteFestival.Trophy));
            amount = item == null ? 0 : item.itemCount;
        }
        if (amount == lastAmount) return;
        lastAmount = amount;
        balance.text = spend ? (recharge ? "本期累计到账：" : "本期已消费：") + amount.ToString("#,##0") + " 钻石  ·  " + currentData.PromotionInfoList.Count + " 档奖励"
            : "持有" + (snow ? "不融雪花" : "奖杯") + "：" + amount.ToString("#,##0") + "  ·  " + currentData.PromotionInfoList.Count + " 项兑换好礼";
    }

    private sealed class WidgetState
    {
        private readonly Transform target;
        private readonly Vector3 position, scale;
        private readonly UILabel label;
        private readonly UIWidget.Pivot pivot;
        private readonly Color color, effectColor;
        private readonly UILabel.Effect effect;
        private readonly int width, lines, gradient;
        private readonly bool shrink, wrap, encoding;
        internal WidgetState(Transform value)
        {
            target = value; position = value.localPosition; scale = value.localScale; label = value.GetComponent<UILabel>();
            if (!label) return;
            pivot = label.pivot; color = label.color; effectColor = label.effectColor; effect = label.effectStyle;
            width = label.lineWidth; lines = label.maxLineCount; gradient = label.gradientIndex;
            shrink = label.shrinkToFit; wrap = label.wrapByChar; encoding = label.supportEncoding;
        }
        internal void Restore()
        {
            if (!target) return;
            target.localPosition = position; target.localScale = scale;
            if (!label) return;
            label.shrinkToFit = shrink; label.pivot = pivot; label.color = color; label.effectStyle = effect; label.effectColor = effectColor;
            label.lineWidth = width; label.maxLineCount = lines; label.gradientIndex = gradient; label.wrapByChar = wrap; label.supportEncoding = encoding;
        }
    }
}
