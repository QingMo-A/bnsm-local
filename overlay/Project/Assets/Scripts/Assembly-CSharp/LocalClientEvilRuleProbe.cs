using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BscBattle;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckEvilRuleExit()
    {
        foreach(string a in Environment.GetCommandLineArgs())if(a.StartsWith("-bnsm-evil-rules-output="))folder=Path.GetFullPath(a.Substring("-bnsm-evil-rules-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();var observations=new List<object>();
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,90);
        yield return RepairDismissNotices();Dialog.CloseAllSpace();LocalDevPanel.Close();yield return new WaitForSecondsRealtime(.4f);
        bool shortRun=Environment.GetCommandLineArgs().Contains("-bnsm-evil-rules-short");
        int[,] samples={{1920,1080,100},{1920,1080,85},{1920,1080,70},{1024,768,85},{2560,1080,70},{2340,1080,85}};
        for(int sample=0;sample<(shortRun?1:samples.GetLength(0));sample++)
        {
            Screen.SetResolution(samples[sample,0],samples[sample,1],false);LocalUiScale.Instance.Select(samples[sample,2]);yield return new WaitForSecondsRealtime(.4f);
            for(int order=0;order<3;order++)
            {
                string key=sample+"-"+order;
                MainController.GetGameSceneController().OnEvilWar();BattleStage_EvilWar battle=null;float deadline=Time.realtimeSinceStartup+60;
                while(Time.realtimeSinceStartup<deadline)
                {
                    battle=UnityEngine.Object.FindObjectOfType<BattleStage_EvilWar>();
                    foreach(var guide in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarGuideDialog>())guide.SendMessage("OnClose",SendMessageOptions.RequireReceiver);
                    if(battle&&battle.UiManager!=null&&battle.UiManager.IsLoaded&&battle.CurrentBattleWave!=null)break;
                    yield return new WaitForSecondsRealtime(.2f);
                }
                var menu=battle&&battle.UiManager!=null?battle.UiManager.Menu as UiBattleMenu_EvilWar:null;
                checks["nativeIdleBattle"+key]=menu!=null;
                if(!menu)continue;
                deadline=Time.realtimeSinceStartup+45;
                while(Time.realtimeSinceStartup<deadline)
                {
                    foreach(var guide in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarGuideDialog>())guide.SendMessage("OnClose",SendMessageOptions.RequireReceiver);
                    if(menu.ruleBtn && menu.ruleBtn.gameObject.activeInHierarchy && InfiniteRuleHit(menu.ruleBtn) &&
                        !(bool)typeof(UiBattleMenu).GetField("menuLock",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu))break;
                    yield return new WaitForSecondsRealtime(.2f);
                }
                battle.OnPauseButton();yield return new WaitForSecondsRealtime(.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,"battle-ready-"+key+".png"));
                var controls=menu.GetComponentsInChildren<UIButtonMessage>(true);
                var exit=controls.Where(b=>b.functionName=="OnPauseClick").OrderByDescending(InfiniteRuleHit).FirstOrDefault();
                var rule=controls.Where(b=>b.functionName=="OnRuleClick").OrderByDescending(InfiniteRuleHit).FirstOrDefault();
                checks["nativeButtonsHit"+key]=InfiniteRuleHit(exit)&&InfiniteRuleHit(rule);
                observations.Add(new{key,controls=controls.Where(b=>b.functionName=="OnPauseClick"||b.functionName=="OnRuleClick").Select(b=>new{b.functionName,path=UiContractPath(b.transform),active=b.isActiveAndEnabled,hit=InfiniteRuleHit(b)}).ToArray()});
                var update=MonoSingleton<ClientUpdate>.Instance;var gate=new EvilWarQueueGate();
                typeof(ClientUpdate).GetMethod("AddJob",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(update,new object[]{gate});
                yield return null;
                int opened=0;Dialog.DialogDelegate observe=d=>{if(d is UiBattleEvilWarRuleDialog)opened++;};Dialog.onShowDialog+=observe;
                if(order>0&&rule)
                {
                    rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    checks["doubleRuleSinglePopup"+key]=opened==1;
                }
                if(order==2)
                {
                    yield return new WaitForSecondsRealtime(.3f);
                    var popup=UnityEngine.Object.FindObjectOfType<UiBattleEvilWarRuleDialog>();
                    var more=InfiniteRuleButton(popup,"OnGuideClick");
                    checks["nativeGuideButtonHit"+key]=InfiniteRuleHit(more);
                    if(more)more.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    yield return new WaitForSecondsRealtime(.3f);
                    var guide=UnityEngine.Object.FindObjectOfType<UiBattleEvilWarGuideDialog>();
                    var guideClose=InfiniteRuleButton(guide,"OnClose");
                    checks["nativeGuideCloseHit"+key]=InfiniteRuleHit(guideClose);
                    if(guideClose)guideClose.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    yield return new WaitForSecondsRealtime(.25f);
                    checks["childCloseKeepsBattlePaused"+key]=(bool)typeof(BattleStage).GetField("menuPause",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(battle);
                    var close=InfiniteRuleButton(popup,"OnClose");
                    checks["nativeRuleCloseHit"+key]=InfiniteRuleHit(close);
                    if(close){close.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);close.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);}
                    checks["normalRuleCloseResumesBattle"+key]=!(bool)typeof(BattleStage).GetField("menuPause",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(battle);
                    yield return new WaitForSecondsRealtime(.25f);
                    checks["normalCloseRestoresButtons"+key]=InfiniteRuleHit(exit)&&InfiniteRuleHit(rule);
                    if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    yield return new WaitForSecondsRealtime(.25f);
                    popup=UnityEngine.Object.FindObjectOfType<UiBattleEvilWarRuleDialog>();
                    checks["rulesReopenAfterClose"+key]=popup&&InfiniteRuleHit(InfiniteRuleButton(popup,"OnClose"));
                    more=InfiniteRuleButton(popup,"OnGuideClick");
                    if(more)more.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                }
                if(exit)exit.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                if(exit)exit.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                checks["exitQueued"+key]=update.IsQueue(typeof(ClientJobEvilWarExitRequest));
                checks["exitRejectsLateRule"+key]=opened==(order==0?0:order==1?1:2);
                gate.Release();Dialog.onShowDialog-=observe;
                deadline=Time.realtimeSinceStartup+35;
                while(battle&&Time.realtimeSinceStartup<deadline)yield return new WaitForSecondsRealtime(.1f);
                checks["nativeExitCompletes"+key]=battle==null;
                yield return new WaitForSecondsRealtime(.5f);
                var rules=UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarRuleDialog>();
                checks["noOrphanRules"+key]=rules.Length==0;
                checks["noOrphanGuides"+key]=!UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarGuideDialog>().Any(d=>!d.GonnaHide);
                observations.Add(new{sample,order,opened,orphanRules=rules.Length});
                // Exercise the reported stuck close even if the old code leaves a popup behind.
                foreach(var popup in rules)popup.SendMessage("OnClose",SendMessageOptions.RequireReceiver);
                yield return new WaitForSecondsRealtime(.3f);
                checks["noRuleBlocksTown"+key]=!UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarRuleDialog>().Any(d=>!d.GonnaHide);
                Dialog.CloseAllSpace();yield return new WaitForSecondsRealtime(.5f);
            }
            // The public nullable-callback path must also remain safely dismissible.
            UiBattleEvilWarRuleDialog.DoModal(null);yield return new WaitForSecondsRealtime(.3f);
            var independent=UnityEngine.Object.FindObjectOfType<UiBattleEvilWarRuleDialog>();
            var independentClose=InfiniteRuleButton(independent,"OnClose");
            checks["nullCallbackCloseHittable"+sample]=InfiniteRuleHit(independentClose);
            if(independentClose){independentClose.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);independentClose.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);}
            yield return new WaitForSecondsRealtime(.3f);
            checks["nullCallbackCloses"+sample]=!UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarRuleDialog>().Any(d=>!d.GonnaHide);
        }
        LocalUiScale.Instance.ForgetDiagnosticPreference();bool passed=errors==0&&checks.Values.All(v=>v);
        File.WriteAllText(Path.Combine(folder,"evil-rule-native.json"),LitJson.JsonMapper.ToJson(new{passed,errors,checks,observations,productionSaveUsed=false,mobileDeviceVerified=false}));
        Application.Quit();
    }
}
