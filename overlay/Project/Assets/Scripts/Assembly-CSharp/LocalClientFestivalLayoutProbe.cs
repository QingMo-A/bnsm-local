using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public partial class LocalClientProbe
{
    private object FestivalWidgets(Component root)
    {
        return root.GetComponentsInChildren<UIWidget>().Where(w=>w.gameObject.activeInHierarchy).Select(w=>{
            var rect=UiEntryRect(w); var label=w as UILabel;
            return new {path=UiContractPath(w.transform),type=w.GetType().Name,position=w.transform.localPosition.ToString(),scale=w.transform.localScale.ToString(),
                rect=new{x=(double)rect.x,y=(double)rect.y,width=(double)rect.width,height=(double)rect.height},text=label==null?"":label.text,
                processed=label==null?"":label.processedText,lineWidth=label==null?0:label.lineWidth,
                texture=w is UITexture?((UITexture)w).mainTexture?.name:""};
        }).ToArray();
    }

    private IEnumerator CheckFestivalLayout()
    {
        foreach(var arg in Environment.GetCommandLineArgs())if(arg.StartsWith("-bnsm-festival-layout-output="))folder=Path.GetFullPath(arg.Substring("-bnsm-festival-layout-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();var observations=new List<object>();
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,90);
        yield return RepairDismissNotices();LocalDevPanel.Close();Dialog.CloseAllSpace();
        bool shortRun=Environment.GetCommandLineArgs().Contains("-bnsm-festival-layout-short");
        int[,] samples={{1280,720,100},{1920,1080,85},{1920,1080,70},{1024,768,85},{2560,1080,70},{2340,1080,85}};
        for(int sample=0;sample<(shortRun?1:samples.GetLength(0));sample++)
        {
            Screen.SetResolution(samples[sample,0],samples[sample,1],false);LocalUiScale.Instance.Select(samples[sample,2]);
            yield return new WaitForSecondsRealtime(.5f);
            BscEventMissionPopup.DoModal();yield return new WaitForSecondsRealtime(1.1f);
            var page=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();checks["nativeActivityPage"+sample]=page!=null;
            if(!page)continue;
            LocalUiScale.Instance.Select(70);yield return new WaitForSecondsRealtime(.2f);
            LocalUiScale.Instance.Select(samples[sample,2]);yield return new WaitForSecondsRealtime(.2f);
            foreach(int id in new[]{LocalWaterNoteFestival.SpendEvent,LocalWaterNoteFestival.SnowEvent,LocalWaterNoteFestival.TrophyEvent,LocalRechargeActivity.EventId})
            {
                string key=sample+"-"+id;
                page.SendMessage("OnClickedMenu",id,SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.55f);
                var banner=page.GetComponentsInChildren<BscEventBodyBannerMission>().FirstOrDefault(b=>b.gameObject.activeInHierarchy);
                checks["nativeBanner"+key]=banner!=null;if(!banner)continue;
                checks["bannerArtwork"+key]=banner.coBanner&&banner.coBanner.gameObject.activeInHierarchy&&banner.coBanner.mainTexture;
                checks["joinButtonHit"+key]=WaterNoteButtonHit(banner.coButtonJoin.transform);
                if(banner.coBanner&&banner.coBanner.mainTexture)
                {
                    Rect art=UiEntryRect(banner.coBanner),head=UiEntryRect(banner.coLabelHead),copy=UiEntryRect(banner.coLabelSub),title=UiEntryRect(page.coLableTitle);
                    checks["artAlignedWithContent"+key]=Mathf.Abs(art.center.x-title.center.x)<20;
                    checks["artKeepsAspect"+key]=Mathf.Abs(art.width/art.height-2)<.02f;
                    checks["headlineInsideArtwork"+key]=head.xMin>=art.xMin+10&&head.xMax<=art.xMax-10&&head.yMin>=art.yMin&&head.yMax<=art.yMax;
                    checks["copyInsideArtwork"+key]=copy.xMin>=art.xMin+10&&copy.xMax<=art.xMax-10&&copy.yMin>=art.yMin&&copy.yMax<=art.yMax;
                    checks["headlineCopySeparated"+key]=head.yMin>=copy.yMax+5;
                    checks["fullCopyVisible"+key]=string.Concat(banner.coLabelSub.processedText.Where(c=>!char.IsWhiteSpace(c)))==string.Concat(banner.coLabelSub.text.Where(c=>!char.IsWhiteSpace(c)));
                    checks["fullHeadlineVisible"+key]=!banner.coLabelHead.processedText.Contains("\n");
                    checks["artBelowDateHeader"+key]=art.yMax<UiEntryRect(page.coLabelPeriod).yMin-5;
                    checks["singlePresentation"+key]=banner.GetComponents<LocalFestivalBannerLayout>().Length==1&&banner.GetComponentsInChildren<UILabel>().Count(l=>l.name=="FestivalBalance")==1;
                    var captions=banner.GetComponentsInChildren<UILabel>().Where(l=>l.name=="FestivalBalance"||l.name=="FestivalRefresh").ToArray();
                    checks["footerInsideContent"+key]=captions.Length==2&&captions.All(l=>{var r=UiEntryRect(l);return r.xMin>=art.xMin&&r.xMax<=art.xMax&&r.yMin>=12&&r.yMax<art.yMin-5;});
                    var surface=banner.coButtonJoin.GetComponentsInChildren<UISprite>().FirstOrDefault(s=>s.gameObject.activeInHierarchy);
                    checks["copyAndButtonSeparated"+key]=surface&&copy.yMin>=UiEntryRect(surface).yMax+5;
                }
                observations.Add(new{key,state="landing",widgets=FestivalWidgets(banner),pageWidgets=FestivalWidgets(page)});
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,"landing-"+key+".png"));yield return new WaitForSecondsRealtime(.2f);
                if(SkinClick(banner.coButtonJoin.transform))
                {
                    yield return new WaitForSecondsRealtime(.6f);
                    var collect=UnityEngine.Object.FindObjectOfType<BscEventMissionCollectPopup>();
                    var spend=UnityEngine.Object.FindObjectOfType<BscEventMissionSubPopup>();
                    checks["nativeDestination"+key]=id==LocalWaterNoteFestival.SpendEvent||id==LocalRechargeActivity.EventId?spend!=null:collect!=null;
                    if(spend&&id==LocalRechargeActivity.EventId)
                    {
                        checks["detailArtworkPresent"+key]=spend.coTexture&&spend.coTexture.gameObject.activeInHierarchy&&spend.coTexture.mainTexture&&spend.coTexture.mainTexture.width>8;
                        var first=spend.GetComponentsInChildren<BscEventMissionSubPopupListItem>().FirstOrDefault(r=>r.gameObject.activeInHierarchy);
                        checks["detailArtworkStaysInLeftColumn"+key]=first&&UiEntryRect(spend.coTexture).xMax<UiEntryRect(first.coLabelMissionName).xMin-5;
                        var desc=UiEntryRect(spend.coLabelDesc);
                        checks["detailFooterInsideWindow"+key]=desc.xMin>=0&&desc.xMax<=Screen.width&&desc.yMin>=0;
                        observations.Add(new{key,state="recharge-details",widgets=FestivalWidgets(spend)});
                    }
                    if(collect)observations.Add(new{key,state="exchange",widgets=FestivalWidgets(collect)});
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder,"rewards-"+key+".png"));yield return new WaitForSecondsRealtime(.2f);
                    if(collect)collect.DoHide();if(spend)spend.DoHide();yield return new WaitForSecondsRealtime(.4f);
                }
            }
            page.DoHide();yield return new WaitForSecondsRealtime(.3f);
        }
        LocalUiScale.Instance.ForgetDiagnosticPreference();
        File.WriteAllText(Path.Combine(folder,"festival-layout-native.json"),LitJson.JsonMapper.ToJson(new{passed=errors==0&&checks.Values.All(v=>v),errors,checks,observations,productionSaveUsed=false,mobileDeviceVerified=false}));
        Application.Quit();
    }
}
