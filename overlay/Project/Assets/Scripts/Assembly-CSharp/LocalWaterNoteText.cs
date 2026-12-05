// The original dynamic event text bundle is absent from the preserved catalogs.
// Supply only the native event aliases needed by the restored local pages.
internal static class LocalWaterNoteText
{
    internal static string Get(string alias)
    {
        if (!string.IsNullOrEmpty(alias) && alias.StartsWith("Label.Event.Collect.Tradeable",System.StringComparison.Ordinal)) return "兑换";
        switch(alias) {
            case "TEXT_LABEL1_PROMOTION_CASHCHARGE_GACHA": return "水之纸条";
            case "TEXT_LABEL2_PROMOTION_CASHCHARGE_GACHA": return "持有 {0} 张";
            case "TEXT_LABEL3_PROMOTION_CASH_GACHA": return "剩余 {0} 次";
            case "TEXT_DESC1_PROMOTION_CASHCHARGE_GACHA": return "每次消耗 {0} 张纸条";
            case "TEXT_DESC1_PROMOTION_CASHSPEND_GACHA": return "水之纸条可在每日礼包获得";
            case "TEXT_DESC2_PROMOTION_CASHCHARGE_GACHA": return "本期好礼 · 四星整卡与奖杯";
            case "TEXT_DESC3_PROMOTION_CASHCHARGE_GACHA": return "每次消耗1张水之纸条";
            case "TEXT_DESC4_PROMOTION_CASHCHARGE_GACHA": return "可领取 {0} 张纸条";
            case "TEXT_DESC5_PROMOTION_CASHCHARGE_GACHA": return "恭喜获得活动奖励！";
            case "TEXT_TOAST3_PROMOTION_CASHCHARGE_GACHA": return "水之纸条不足，请前往每日礼包获取。";
            case "TEXT_TOAST4_PROMOTION_CASHCHARGE_GACHA": return "此宝箱已开启，请选择其他宝箱。";
            case "TEXT_TOAST5_PROMOTION_CASHCHARGE_GACHA": return "三个宝箱全部开启，可以开始下一轮啦！";
            case "TEXT_TOAST6_PROMOTION_CASHCHARGE_GACHA": return "本期抽奖次数已用完。";
            case "TEXT_DESC3_PROMOTION_PIECE_COLLECT": return "准备好道具，就来兑换喜欢的奖励吧！";
            case "TEXT_DESC4_PROMOTION_PIECE_COLLECT": return "本期已兑换完，下一期再见！";
            case "Label.Event.Collect.Tradeable": return "兑换";
            case "Label.Event.Collect.Tradeable(加速)": return "兑换";
            case "Label.Event.Collect.TradeComplete": return "已兑完";
            case "Label.Event.Collect.NotTradeable": return "道具不足";
            case "Message.Event.Collect.Trade.Warning": return "确认消耗指定道具兑换这份奖励？";
        }
        return null;
    }
    internal static void Apply(UnityEngine.Component root)
    {
        foreach(var label in root.GetComponentsInChildren<UILabel>(true)) {
            string value=Get(label.text);
            if(value!=null&&!value.Contains("{"))label.text=value;
        }
    }
}
