using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Bsc;
using BscBattle;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private bool RepairClick(GameObject target)
    {
        if(!target)return false;Physics.SyncTransforms();
        foreach(var box in target.GetComponentsInChildren<BoxCollider>())
        {
            if(!box.enabled)continue;var camera=NGUITools.FindCameraForLayer(box.gameObject.layer);var hit=new RaycastHit();
            var point=camera?camera.WorldToScreenPoint(box.transform.TransformPoint(box.center)):Vector3.zero;
            if(camera&&UICamera.Raycast(point,ref hit)&&hit.collider==box)
            {box.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);return true;}
            Debug.Log("REPAIR_INPUT expected="+UiContractPath(box.transform)+" active="+box.gameObject.activeInHierarchy+" screen="+point+" actual="+(hit.collider?UiContractPath(hit.collider.transform):"none"));
        }
        return false;
    }
    private UIButtonMessageNamed RepairMenuButton(BscMainMenuUI menu)=>menu.GetComponentsInChildren<UIButtonMessageNamed>().FirstOrDefault(b=>b.functionName=="OnMainMenuControlBtnClick"&&b.isActiveAndEnabled);
    private bool RepairShortcutVisible(LocalTownEventLayout icon)=>icon.GetComponentsInChildren<UIWidget>(true).Any(w=>w.isActiveAndEnabled&&w.finalAlpha>.01f);
    private bool RepairShortcutHealthy(LocalTownEventLayout icon)
    {
        bool visible=RepairShortcutVisible(icon);
        bool hit=icon.GetComponentsInChildren<Collider>(true).Any(c=>c.enabled&&c.gameObject.activeInHierarchy);
        // The native town-return callback refreshes availability. Unavailable
        // attendance stays hidden; available entries must render AND accept input.
        return icon.gameObject.activeInHierarchy?visible&&hit&&LocalTownEventLayout.CanInteract(icon.gameObject):!visible&&!hit;
    }
    private IEnumerator RepairDismissNotices()
    {
        for(int i=0;i<12;i++)
        {
            foreach(var popup in UnityEngine.Object.FindObjectsOfType<NoticeDialog>())popup.On1();
            foreach(var popup in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>())popup.DoHide();
            LocalGamePanel.Instance?.CloseNotice();yield return new WaitForSecondsRealtime(.12f);
        }
    }
    private IEnumerator CheckHongAirAndTower()
    {
        foreach(string arg in Environment.GetCommandLineArgs())if(arg.StartsWith("-bnsm-repair-output="))folder=Path.GetFullPath(arg.Substring("-bnsm-repair-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();var observations=new List<object>();
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,80);
        yield return RepairDismissNotices();LocalDevPanel.Close();Dialog.CloseAllSpace();
        yield return new WaitForSecondsRealtime(.8f);
        var scene=MainController.GetGameSceneController();var menu=scene.mainMenuUILink.gameObject.GetComponent<BscMainMenuUI>();
        checks["initialTownChromeVisible"]=menu.gameObject.activeInHierarchy&&scene.shortcutGridRootLink.gameObject.activeInHierarchy;
        var shortcuts=Resources.FindObjectsOfTypeAll<LocalTownEventLayout>().Where(v=>v.gameObject.scene.IsValid()).ToArray();
        int[,] samples={{1920,1080,100},{1920,1080,85},{1920,1080,70},{1024,768,85},{2560,1080,70},{2340,1080,85}};
        for(int i=0;i<samples.GetLength(0);i++)
        {
            Screen.SetResolution(samples[i,0],samples[i,1],false);LocalUiScale.Instance.Select(samples[i,2]);yield return new WaitForSecondsRealtime(.5f);yield return RepairDismissNotices();
            BscChallengeTower.DoModal();yield return new WaitForSecondsRealtime(.8f);var tower=UnityEngine.Object.FindObjectOfType<BscChallengeTower>();
            checks["towerOpens"+i]=tower!=null;
            checks["coveredTownCannotReceiveInput"+i]=!menu.gameObject.activeInHierarchy&&!menu.GetComponentsInChildren<Collider>(true).Any(c=>c.enabled&&c.gameObject.activeInHierarchy)&&TownEventsVisible(false);
            // A nested PAGE and its pooled return used to capture an already-hidden HUD as its initial state.
            BscEnterStageDialog.DoModalNormal(GAME_DIFFICULTY.DIFFICULTY_NORMAL,Singleton<DataTable>.Instance.GetBattleStageLink(49,GAME_DIFFICULTY.DIFFICULTY_NORMAL),true,null,-1,false);
            yield return new WaitForSecondsRealtime(.55f);var cards=UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>();
            checks["nestedPageKeepsTownHidden"+i]=cards&&!menu.gameObject.activeInHierarchy;
            if(cards)cards.DoHide();yield return new WaitForSecondsRealtime(.5f);
            checks["towerResumesAfterNestedPage"+i]=tower&&tower.gameObject.activeInHierarchy&&!menu.gameObject.activeInHierarchy;
            if(i==2){LocalUiScale.Instance.Select(100);yield return new WaitForSecondsRealtime(.3f);LocalUiScale.Instance.Select(70);}
            var close=tower?tower.GetComponentsInChildren<UIButtonMessage>().FirstOrDefault(b=>b.functionName=="OnClose"):null;
            bool closedByButton=close&&RepairClick(close.gameObject);checks["towerBackButtonHit"+i]=closedByButton;
            if(!closedByButton&&tower)tower.SendMessage("OnClose",SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.8f);
            yield return RepairDismissNotices();
            checks["townMenuRestored"+i]=menu.gameObject.activeInHierarchy&&BscMainMenuUI.GetGNBActive();
            checks["townShortcutsRestored"+i]=scene.shortcutGridRootLink.gameObject.activeInHierarchy&&shortcuts.All(v=>v&&RepairShortcutHealthy(v));
            var plus=RepairMenuButton(menu);bool prior=(bool)typeof(BscMainMenuUI).GetField("menuOpen",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
            checks["plusActualRaycastAndClick"+i]=plus&&RepairClick(plus.gameObject);
            yield return new WaitForSecondsRealtime(.8f);
            bool opened=(bool)typeof(BscMainMenuUI).GetField("menuOpen",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(menu);
            checks["plusChangesMenuState"+i]=opened!=prior;
            if(opened)
            {
                var cardHit=menu.mycardSprite.GetComponentInParent<BoxCollider>();
                checks["cardMenuActuallyHit"+i]=cardHit&&RepairClick(cardHit.gameObject);
                yield return new WaitForSecondsRealtime(.8f);
                var cardPage=UnityEngine.Object.FindObjectOfType<BscMyCardDialog>();
                checks["cardMenuActuallyOpensPage"+i]=cardPage!=null;
                if(cardPage)cardPage.DoHide();else RepairClick(plus.gameObject);
                yield return new WaitForSecondsRealtime(.6f);
                yield return RepairDismissNotices();
                BscMainMenuUI.DoGNBCloseAnim();yield return new WaitForSecondsRealtime(.5f);
                checks["townRestoresAfterMenuPage"+i]=menu.gameObject.activeInHierarchy&&shortcuts.All(v=>v&&RepairShortcutHealthy(v));
            }
            var activity=shortcuts.First(v=>v.name=="ShortcutEventBanner");
            checks["activityActuallyHit"+i]=RepairClick(activity.gameObject);
            yield return new WaitForSecondsRealtime(.8f);
            var activityPage=UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            checks["activityActuallyOpensPage"+i]=activityPage!=null;
            if(activityPage)activityPage.DoHide();yield return new WaitForSecondsRealtime(.6f);
            observations.Add(new {sample=i,menuRoot=menu.gameObject.activeSelf,shortcutRoot=scene.shortcutGridRootLink.gameObject.activeSelf,gnb=BscMainMenuUI.GetGNBActive()});
            ScreenCapture.CaptureScreenshot(Path.Combine(folder,"tower-return-"+i+".png"));yield return new WaitForEndOfFrame();
        }
        Dialog.CloseAllSpace();
        yield return RepairDismissNotices();
        var tables=Singleton<DataTable>.Instance;
        var original=tables.GetSkillData(13367,false).GetSkillEffects().Single(e=>e.EffectType.Contains(SEFFECT_TYPE.SEFFECT_AIR));
        var air=tables.GetSkillEffectData(LocalHongCard.FirstEffectId+15,false);
        checks["airMatchesOriginalControlContract"]=air.Duration==3&&air.BuffPriority==original.BuffPriority&&air.LockEffect==original.LockEffect&&air.EffectValue.Single()==200;
        // An actually admitted battle supplies the original card stats, team manager, hit/immunity and result application.
        yield return AdventureField(GAME_DIFFICULTY.DIFFICULTY_NORMAL,4);
        MonoSingleton<MainController>.Instance.fieldSceneManager.OnToStage(49,GAME_DIFFICULTY.DIFFICULTY_NORMAL,false,-1);
        yield return new WaitForSecondsRealtime(1);yield return RepairDismissNotices();var preview=UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>();
        if(preview)preview.coEnterStageNormal.SendMessage("OnEnterDeck",SendMessageOptions.RequireReceiver);
        yield return new WaitForSecondsRealtime(1);yield return RepairDismissNotices();var deck=UnityEngine.Object.FindObjectOfType<BscDeckDialog>();if(deck)deck.OnNext();
        float battleDeadline=Time.realtimeSinceStartup+35;
        while(Time.realtimeSinceStartup<battleDeadline && UnityEngine.Object.FindObjectOfType<BattleStage>()?.GetCurrentState()!=BATTLE_STATE.ACT_BATTLE)
        {
            foreach(var popup in UnityEngine.Object.FindObjectsOfType<NoticeDialog>())popup.On1();
            yield return new WaitForSecondsRealtime(.15f);
        }
        var stage=UnityEngine.Object.FindObjectOfType<BattleStage>();checks["actualBattleAdmitted"]=stage!=null;
        if(stage)
        {
            stage.DoLogicPause();var players=stage.GetPlayerCardList();var enemies=stage.GetAllWaveEnemyCardWithSideDeckList();
            var hong=players.FirstOrDefault(c=>LocalHongCard.IsCard(c.CardData.Id));var target=enemies.FirstOrDefault(c=>!c.IsCardDeath());
            checks["admittedHongPresent"]=hong!=null&&target!=null;
            if(hong!=null&&target!=null)
            {
                var calc=new Skill(players,enemies);calc.SetBattleTime(stage.CurrentTotalWaveTime);
                var stun=tables.GetSkillEffectData(35,false);
                Buff Control(SkillEffectData effect)
                {
                    var buff=Buff.CreateEffectBuff(13875,effect,hong,1,stage.CurrentTotalWaveTime);
                    int index=effect.EffectType.FindIndex(BSC_DEFINE.IsCrowdControl);
                    buff.Add(Buff.CalcBuffRipple(13875,effect,effect.GetEffectRippleData(index,1),new SkillResultCardInfo(hong),new SkillResultCardInfo(target),1,stage.CurrentTotalWaveTime));
                    return buff;
                }
                bool queued=false;
                for(int attempt=0;attempt<5&&!queued;attempt++)
                {
                    target.Debuff.Clear();
                    var phases=calc.StartCalc(new SkillUseInfo(tables.GetSkillData(13875,false),1,true,false,1,SEFFECT_TYPE.SEFFECT_NONE),hong,new[]{target});
                    queued=phases.SelectMany(p=>p.m_addtionalAction).Any(a=>a.GetSkillId()==LocalHongCard.FirstSkillId+6);
                }
                checks["nativeStunQueuesHongAir"]=queued;
                for(int tier=0;tier<=5;tier++)
                {
                    int passive=LocalHongCard.FirstSkillId+2;
                    if(tier>0)passive=tables.GetSkillEnchantData(LocalHongCard.EnchantGroupId+2).SkillEnchantInfoList.Single(e=>e.EnchantLevel==tier).NextEnchantSkillId;
                    var trigger=tables.GetSkillData(passive,false).GetSkillEffects().Single(e=>e.EventType==SEFFECT_EVENT_TYPE.SEFFECT_EVENT_ENEMY_STUN);
                    var cast=tables.GetSkillData(trigger.EventSkillId,false);
                    target.Debuff.Clear();target.Debuff.Add(Control(stun));
                    checks["targetIsActuallyStunnedTier"+tier]=target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_STUN);
                    bool applied=false;
                    for(int attempt=0;attempt<5&&!applied;attempt++)
                    {
                        // Only the AIR phase: retain the real hit/immunity and shared control-slot resolution without killing this isolated target.
                        var phases=calc.StartCalc(new SkillUseInfo(cast,1,true,false,99,SEFFECT_TYPE.SEFFECT_STUN),hong,new[]{target});
                        stage.CurrentBattleWave.SetCommandResult(phases);applied=target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_AIR);
                    }
                    checks["stunConvertsToAirTier"+tier]=applied&&!target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_STUN);
                    var active=target.Debuff.FirstOrDefault(b=>b.m_specialStates.Contains(SEFFECT_TYPE.SEFFECT_AIR));
                    checks["threeSecondAirTier"+tier]=active!=null&&Mathf.Abs(active.m_duration-3)<.001f;
                    if(active!=null)
                    {
                        Buff stacked=null;SkillEffect.AddBuffToLimitSlot(target.Debuff,Control(stun),false,ref stacked);
                        checks["airCannotBeOverwrittenByStunTier"+tier]=target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_AIR);
                        target.CheckCoolTime(2.95f);target.RemoveEndBuffs();checks["airPersistsBeforeThreeSecondsTier"+tier]=target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_AIR);
                        target.CheckCoolTime(.1f);target.RemoveEndBuffs();checks["airExpiresAfterThreeSecondsTier"+tier]=!target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_AIR);
                    }
                }
                // Legacy priority-zero configuration is a negative control for the reported defect.
                target.Debuff.Clear();target.Debuff.Add(Control(stun));
                var broken=LocalHongCard.Copy(air);broken.BuffPriority=0;broken.LockEffect=false;Buff priorBuff=null;
                SkillEffect.AddBuffToLimitSlot(target.Debuff,Control(broken),false,ref priorBuff);
                checks["oldConfigurationReproducesFailure"]=target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_STUN)&&!target.GetAllSpecialState().Contains(SEFFECT_TYPE.SEFFECT_AIR);
            }
            stage.DoLogicResume();stage.OnPauseMenuExit();yield return new WaitForSecondsRealtime(5);
            checks["diagnosticBattleRetreatsWithoutSettlement"]=UnityEngine.Object.FindObjectOfType<BattleStage>()==null;
        }
        LocalUiScale.Instance.ForgetDiagnosticPreference();bool passed=errors==0&&checks.Values.All(v=>v);
        File.WriteAllText(Path.Combine(folder,"hong-tower-native.json"),LitJson.JsonMapper.ToJson(new {passed,errors,checks,observations,productionSaveUsed=false,mobileDeviceVerified=false}));
        Application.Quit();
    }
}
