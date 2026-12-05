using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckRechargeActivity()
    {
        foreach(var arg in Environment.GetCommandLineArgs())if(arg.StartsWith("-bnsm-recharge-output="))folder=Path.GetFullPath(arg.Substring("-bnsm-recharge-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,90);
        yield return RepairDismissNotices();Dialog.CloseAllSpace();LocalDevPanel.Close();
        var player=MonoSingleton<MainClient>.Instance.Player;
        uint before=player.gameInfo.coinInfo.cashPoint;
        LocalCommerce.Purchase(LocalCommerce.Goods().First(g=>g.ID==1));
        yield return WaitForNativePreview(()=>!LocalCommerce.Busy,35);
        checks["actualNativeRechargeDelivered"]=!LocalCommerce.Busy&&player.gameInfo.coinInfo.cashPoint==before+60;
        bool loaded=false;
        MonoSingleton<ClientUpdate>.Instance.DoGetPromotionUserInfo(()=>loaded=true,(e,a,b)=>loaded=true);
        yield return WaitForNativePreview(()=>loaded,20);
        checks["authoritativeRechargeProgress"]=player.GetPromotionInfo(LocalRechargeActivity.EventId,1)?.value==60;
        BscEventMissionPopup.DoModal();yield return new WaitForSecondsRealtime(1.2f);
        var page=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
        page.SendMessage("OnClickedMenu",LocalRechargeActivity.EventId,SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.6f);
        var banner=page.GetComponentsInChildren<BscEventBodyBannerMission>().First(b=>b.gameObject.activeInHierarchy);
        checks["nativeLanding"]=page.coLableTitle.text=="累计充值得好礼";
        checks["liveCounter"]=banner.GetComponentsInChildren<UILabel>().Any(l=>l.name=="FestivalBalance"&&l.text.Contains("60"));
        ScreenCapture.CaptureScreenshot(Path.Combine(folder,"recharge-landing.png"));yield return new WaitForSecondsRealtime(.2f);
        checks["clickedNativeEntry"]=SkinClick(banner.coButtonJoin.transform);yield return new WaitForSecondsRealtime(.7f);
        var popup=UnityEngine.Object.FindObjectOfType<BscEventMissionSubPopup>();
        checks["detailArtworkPresent"]=popup.coTexture&&popup.coTexture.gameObject.activeInHierarchy&&popup.coTexture.mainTexture&&popup.coTexture.mainTexture.width>8;
        if(popup.coTexture&&popup.coTexture.mainTexture){var art=UiEntryRect(popup.coTexture);checks["artDoesNotCoverRewardRows"]=art.xMin>=0&&art.xMax<UiEntryRect(popup.coLabelTitle).center.x-120;}
        ScreenCapture.CaptureScreenshot(Path.Combine(folder,"recharge-detail.png"));yield return new WaitForSecondsRealtime(.2f);
        checks["nineNativeRewardTiers"]=popup!=null&&LocalRechargeActivity.Definition(LocalWaterNoteFestival.Period((ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds())).PromotionInfoList.Count==9;
        var rows=popup.GetComponentsInChildren<BscEventMissionSubPopupListItem>().Where(r=>r.gameObject.activeInHierarchy).ToArray();
        var available=rows.FirstOrDefault(r=>r.goButtonReceive.activeInHierarchy);
        int pieces=player.GetItem(205081242)?.itemCount??0;
        checks["nativeFirstTierClaim"]=available!=null&&SkinClick(available.goButtonReceive.transform);
        yield return new WaitForSecondsRealtime(4);
        checks["receivedExactFirstTierPieces"]=(player.GetItem(205081242)?.itemCount??0)==pieces+20;
        checks["claimPersistedInNativeInfo"]=player.GetPromotionRewardInfo(LocalRechargeActivity.EventId,1)?.status==1;
        yield return RepairDismissNotices();
        foreach(var reward in UnityEngine.Object.FindObjectsOfType<BscCommonRewardPopup>())reward.DoHide();
        yield return new WaitForSecondsRealtime(.5f);
        var charge=popup.GetComponentsInChildren<BscEventMissionSubPopupListItem>().FirstOrDefault(r=>r.goButtonCharging.activeInHierarchy);
        checks["nextTierOffersSimulatedRecharge"]=charge!=null&&charge.coLabelButtonCharging.text=="模拟充值"&&WaterNoteButtonHit(charge.goButtonCharging.transform);
        if(charge){checks["clickedRechargeShortcut"]=SkinClick(charge.goButtonCharging.transform);yield return new WaitForSecondsRealtime(.7f);checks["nativeShopOpened"]=UnityEngine.Object.FindObjectOfType<BscShopMiniCashDialog>()!=null;}
        Dialog.CloseAllSpace();yield return new WaitForSecondsRealtime(.5f);
        BscEventMissionPopup.DoModal();yield return new WaitForSecondsRealtime(1);
        page=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();page.SendMessage("OnClickedMenu",LocalRechargeActivity.EventId,SendMessageOptions.RequireReceiver);
        yield return new WaitForSecondsRealtime(.5f);
        banner=page.GetComponentsInChildren<BscEventBodyBannerMission>().First(b=>b.gameObject.activeInHierarchy);
        SkinClick(banner.coButtonJoin.transform);yield return new WaitForSecondsRealtime(.6f);
        popup=UnityEngine.Object.FindObjectOfType<BscEventMissionSubPopup>();
        popup.coListView.SetScroll(popup.coListView.MaximumScrollBounds,true);yield return new WaitForSecondsRealtime(.4f);
        ScreenCapture.CaptureScreenshot(Path.Combine(folder,"recharge-final-tiers.png"));yield return new WaitForSecondsRealtime(.2f);
        checks["finalTierVisible"]=popup.GetComponentsInChildren<BscEventMissionSubPopupListItem>().Any(r=>r.coLabelMissionName.text.Contains("60000"));
        File.WriteAllText(Path.Combine(folder,"recharge-native.json"),LitJson.JsonMapper.ToJson(new{passed=errors==0&&checks.Values.All(v=>v),checks,errors,productionSaveUsed=false,mobileDeviceVerified=false}));Application.Quit();
    }
}
