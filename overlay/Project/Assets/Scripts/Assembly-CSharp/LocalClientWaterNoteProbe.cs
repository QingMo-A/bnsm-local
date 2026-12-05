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
    private static bool WaterNoteButtonHit(Transform node)
    {
        foreach(var box in node.GetComponentsInChildren<BoxCollider>()) {
            if(!box.enabled||!box.gameObject.activeInHierarchy)continue;
            var camera=NGUITools.FindCameraForLayer(box.gameObject.layer);var hit=new RaycastHit();
            if(UICamera.Raycast(camera.WorldToScreenPoint(box.transform.TransformPoint(box.center)),ref hit)&&hit.collider==box)return true;
        }
        return false;
    }
    private IEnumerator CheckWaterNote()
    {
        foreach (string arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-bnsm-water-note-output=")) folder=Path.GetFullPath(arg.Substring("-bnsm-water-note-output=".Length));
        Directory.CreateDirectory(folder);
        var checks=new Dictionary<string,bool>();
        float until=Time.realtimeSinceStartup+90;
        while(MainController.GetGameSceneController()?.gameSceneType!=GAME_SCENE_TYPE.GAME_SCENE_TOWN&&Time.realtimeSinceStartup<until)
            yield return new WaitForSecondsRealtime(.2f);
        yield return new WaitForSecondsRealtime(3);
        for(int i=0;i<6;i++){
            foreach(var n in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) n.DoHide();
            foreach(var n in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) n.On1();
            yield return new WaitForSecondsRealtime(.15f);
        }
        var samples=new[]{new Vector2Int(1280,720),new Vector2Int(2340,1080),new Vector2Int(1024,768)};
        var player=MonoSingleton<MainClient>.Instance.Player;
        foreach(var size in samples){
            Dialog.CloseAllSpace(); Screen.SetResolution(size.x,size.y,false);
            yield return new WaitForSecondsRealtime(.8f);
            BscEventMissionPopup.DoModal(); yield return new WaitForSecondsRealtime(1.5f);
            var events=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            checks["nativeEvent"+size.x]=events!=null;
            if(events==null)continue;
            events.SendMessage("OnClickedMenu",LocalWaterNoteActivity.EventId,SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.7f);
            var rows=events.GetComponentsInChildren<BscEventMssionBodyList_Package>().Where(r=>r.gameObject.activeInHierarchy).ToArray();
            checks["twoPackages"+size.x]=rows.Length==2;
            checks["nativeTitle"+size.x]=events.coLableTitle.text==LocalWaterNoteActivity.Title;
            checks["resetNotice"+size.x]=events.coLabelPeriod.text==LocalWaterNoteActivity.PeriodLabel&&!events.coLabelRemainTime.gameObject.activeInHierarchy;
            foreach(var row in rows){
                var data=(BscTable.PromotionInfo)typeof(BscEventMssionBodyList_Package).GetField("mInfo",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(row);
                checks["price"+size.x+"_"+data.DataId]=row.coLabelCostAfter.text==data.SellPrice.ToString("#,##0");
                checks["buyHit"+size.x+"_"+data.DataId]=WaterNoteButtonHit(row.coButtonBuy.transform);
                checks["fourItems"+size.x+"_"+data.DataId]=row.coItems.Count(item=>item.gameObject.activeInHierarchy)==4;
            }
            ScreenCapture.CaptureScreenshot(Path.Combine(folder,"water-note-"+size.x+".png"));
            yield return new WaitForSecondsRealtime(.3f);
            if(size.x==1280&&rows.Length==2){
                foreach(int tier in new[]{1,2}){
                    var row=events.GetComponentsInChildren<BscEventMssionBodyList_Package>().First(r=>r.gameObject.activeInHierarchy&&((BscTable.PromotionInfo)typeof(BscEventMssionBodyList_Package).GetField("mInfo",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(r)).DataId==tier);
                    uint cash=player.gameInfo.coinInfo.cashPoint;
                    checks["clickBuy"+tier]=SkinClick(row.coButtonBuy.transform);
                    yield return new WaitForSecondsRealtime(.6f);
                    var confirm=UnityEngine.Object.FindObjectOfType<BscEventPackageBuyPopup>();
                    checks["confirmation"+tier]=confirm!=null;
                    if(confirm!=null){
                        confirm.SendMessage("OnBuyClick",SendMessageOptions.RequireReceiver);
                        yield return new WaitForSecondsRealtime(3.5f);
                        checks["paidExact"+tier]=player.gameInfo.coinInfo.cashPoint==cash-(tier==1?600u:3280u);
                        checks["quotaRefresh"+tier]=player.GetPromotionInfo(LocalWaterNoteActivity.EventId,tier)?.value==1;
                    }
                }
                checks["waterNoteGranted"]=player.GetItem((uint)LocalWaterNoteActivity.NoteItemId)?.itemCount==1;
                checks["waterNoteName"]=Singleton<DataTable>.Instance.GetItemData(LocalWaterNoteActivity.NoteItemId,false).NameAlias=="水之纸条";
                checks["waterNoteIconLabel"]=Singleton<DataTable>.Instance.GetItemData(LocalWaterNoteActivity.NoteItemId,false).TextIconAlias=="水之纸条";
            }
            events.SendMessage("OnClickedMenu",LocalWaterNoteFestival.DrawEvent,SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.7f);
            var draw=events.GetComponentsInChildren<BscEventBodyCashChargeGacha>().FirstOrDefault(x=>x.gameObject.activeInHierarchy);
            checks["nativeThreeChests"+size.x]=draw!=null&&draw.coBoxes.Count==3&&draw.coBoxes.All(x=>x.gameObject.activeInHierarchy);
            if(draw!=null) {
                checks["drawProbability"+size.x]=draw.coLabelGuide_1.text.Contains("25%")&&draw.coLabelGuide_1.text.Contains("75%");
                checks["nextPoolPreview"+size.x]=draw.coLabelGuide_2.text.StartsWith("下期：");
                checks["visibleNextPool"+size.x]=draw.GetComponentsInChildren<UILabel>().Any(label=>label.gameObject.activeInHierarchy&&label.text.StartsWith("下期："));
                checks["translatedDraw"+size.x]=!draw.GetComponentsInChildren<UILabel>().Any(label=>label.gameObject.activeInHierarchy&&(label.text.Contains("TEXT_")||label.text.Contains("Label.Event")));
                checks["chestHit"+size.x]=WaterNoteButtonHit(draw.coBoxes[1].transform);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,"water-note-draw-"+size.x+".png"));
                yield return new WaitForSecondsRealtime(.3f);
                if(size.x==1280) {
                    checks["clickedChest"]=SkinClick(draw.coBoxes[1].transform);
                    yield return new WaitForSecondsRealtime(3);
                    checks["drawSpentOneNote"]=(player.GetItem((uint)LocalWaterNoteActivity.NoteItemId)?.itemCount??0)==0;
                }
            }
            Dialog.CloseAllSpace();BscEventMissionPopup.DoModal();yield return new WaitForSecondsRealtime(1.2f);
            events=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            events.SendMessage("OnClickedMenu",LocalWaterNoteFestival.SpendEvent,SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.5f);
            var spendBanner=events.GetComponentsInChildren<BscEventBodyBannerMission>().FirstOrDefault(x=>x.gameObject.activeInHierarchy);
            checks["nativeSpendBanner"+size.x]=spendBanner!=null;
            if(spendBanner!=null) {
                spendBanner.SendMessage("OnClick",SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.5f);
                var spending=UnityEngine.Object.FindObjectOfType<BscEventMissionSubPopup>();
                checks["nativeSpendRewards"+size.x]=spending!=null;
                if(spending!=null) {
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder,"water-note-spend-"+size.x+".png"));yield return new WaitForSecondsRealtime(.3f);
                    if(size.x==1280) {
                        uint before=player.gameInfo.coinInfo.gold;
                        var reached=spending.GetComponentsInChildren<BscEventMissionSubPopupListItem>().FirstOrDefault(x=>x.goButtonReceive!=null&&x.goButtonReceive.activeInHierarchy);
                        checks["clickedMilestone"]=reached!=null&&SkinClick(reached.goButtonReceive.transform);
                        yield return new WaitForSecondsRealtime(3);
                        checks["milestoneGold"]=player.gameInfo.coinInfo.gold==before+150000;
                    }
                }
            }
            Dialog.CloseAllSpace();BscEventMissionPopup.DoModal();yield return new WaitForSecondsRealtime(1.2f);
            events=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            events.SendMessage("OnClickedMenu",LocalWaterNoteFestival.SnowEvent,SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.5f);
            var banner=events.GetComponentsInChildren<BscEventBodyBannerMission>().FirstOrDefault(x=>x.gameObject.activeInHierarchy);
            checks["nativeSnowBanner"+size.x]=banner!=null;
            if(banner!=null) {
                banner.SendMessage("OnClick",SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.5f);
                var exchange=UnityEngine.Object.FindObjectOfType<BscEventMissionCollectPopup>();
                checks["nativeExchange"+size.x]=exchange!=null;
                if(exchange!=null) {
                    var trade=exchange.GetComponentsInChildren<BscEventMissionCollectPopupListItem>().FirstOrDefault(x=>x.gameObject.activeInHierarchy);
                    checks["exchangeQuota"+size.x]=trade!=null&&trade.coLabelTitle.text.Contains("本期剩余");
                    checks["translatedExchange"+size.x]=!exchange.GetComponentsInChildren<UILabel>().Any(label=>label.gameObject.activeInHierarchy&&(label.text.Contains("TEXT_")||label.text.Contains("Label.Event")));
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder,"water-note-exchange-"+size.x+".png"));yield return new WaitForSecondsRealtime(.3f);
                    if(size.x==1280) {
                        int before=player.GetItem((uint)LocalWaterNoteFestival.Snow).itemCount;
                        checks["clickedExchange"]=SkinClick(trade.goButtonReceive.transform);
                        yield return new WaitForSecondsRealtime(.4f);
                        foreach(var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
                        yield return new WaitForSecondsRealtime(3);
                        checks["exchangedSnowflake"]=player.GetItem((uint)LocalWaterNoteFestival.Snow).itemCount==before-1;
                        exchange.DoHide();yield return new WaitForSecondsRealtime(.5f);
                        var summary=events.GetComponentsInChildren<UILabel>().FirstOrDefault(l=>l.name=="FestivalBalance");
                        checks["landingBalanceUpdatesAfterExchange"]=summary!=null&&summary.text.Contains((before-1).ToString("#,##0"));
                    }
                }
            }
        }
        bool passed=errors==0&&checks.Values.All(value=>value);
        File.WriteAllText(Path.Combine(folder,"water-note-native.json"),LitJson.JsonMapper.ToJson(new{passed,checks,errors,productionSaveUsed=false}));
        Application.Quit();
    }
}
