using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Bsc;
using BscLocal;
using BscTable;
using DTO;
using USER_PACKET;
using UnityEngine;

public partial class LocalClientProbe
{
    private bool SocialClick(Component owner,string callback)
    {
        foreach(var b in owner.GetComponentsInChildren<UIButtonMessage>())if(b.functionName==callback&&RepairClick(b.gameObject))return true;
        foreach(var b in owner.GetComponentsInChildren<UIButtonMessageNamed>())if(b.functionName==callback&&RepairClick(b.gameObject))return true;
        return false;
    }
    private IEnumerator CheckSocialActions()
    {
        foreach(var arg in Environment.GetCommandLineArgs())if(arg.StartsWith("-bnsm-social-repair-output="))folder=Path.GetFullPath(arg.Substring("-bnsm-social-repair-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();bool capped=Array.IndexOf(Environment.GetCommandLineArgs(),"-bnsm-social-cap")>=0;
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,90);
        yield return RepairDismissNotices();Dialog.CloseAllSpace();yield return new WaitForSecondsRealtime(1);
        foreach(var input in UnityEngine.Object.FindObjectsOfType<UICamera>()){input.useMouse=false;input.useTouch=false;input.useKeyboard=false;input.useController=false;}
        var player=MonoSingleton<MainClient>.Instance.Player;
        BscCommunityFriendDialog.DoModal(null,null,null,null);yield return new WaitForSecondsRealtime(1.2f);
        var dialog=UnityEngine.Object.FindObjectOfType<BscCommunityFriendDialog>();var quick=dialog?dialog.GetComponent<LocalFriendQuickActions>():null;
        checks["nativeQuickActionsAttached"]=quick!=null;uint before=player.gameInfo.stamina;uint sendLeft=player.RemainHaveDrinkCount;
        uint expectedGain=capped?0u:4*(uint)Singleton<DataTable>.Instance.GetNumber(NUMBER_TYPE.FRIEND_STAMINA)+6*(uint)Singleton<DataTable>.Instance.GetNumber(NUMBER_TYPE.FRIEND_STAMINA_REFUND);
        if(quick)
        {
            checks["cancelStartActuallyHit"]=RepairClick(quick.Button.gameObject);dialog.DoHide();yield return new WaitForSecondsRealtime(1);
            BscCommunityFriendDialog.DoModal(null,null,null,null);yield return new WaitForSecondsRealtime(1.1f);dialog=UnityEngine.Object.FindObjectOfType<BscCommunityFriendDialog>();quick=dialog.GetComponent<LocalFriendQuickActions>();
            checks["closeCancelsQueuedMutations"]=!quick.Busy&&player.gameInfo.stamina==before&&player.RemainHaveDrinkCount==sendLeft;
            int[,] samples={{1920,1080,100},{1920,1080,85},{1920,1080,70},{1024,768,85},{2560,1080,70},{2340,1080,85}};
            for(int i=0;i<samples.GetLength(0);i++)
            {
                Screen.SetResolution(samples[i,0],samples[i,1],false);LocalUiScale.Instance.Select(samples[i,2]);yield return new WaitForSecondsRealtime(.5f);
                foreach(var toast in UnityEngine.Object.FindObjectsOfType<ToastPopup>())toast.DoHide();yield return new WaitForSecondsRealtime(.2f);
                var box=quick.Button.GetComponent<BoxCollider>();Rect rect=LayoutColliderRect(box);
                checks["quickButtonVisibleAndInBounds"+i]=box.gameObject.activeInHierarchy&&rect.xMin>=0&&rect.yMin>=0&&rect.xMax<=Screen.width&&rect.yMax<=Screen.height;
                checks["footerTextDoesNotOverlap"+i]=!rect.Overlaps(UiEntryRect(dialog.CountInfo))&&dialog.labelGiftStaminaInfo.Where(l=>l&&l.gameObject.activeInHierarchy).All(l=>!rect.Overlaps(UiEntryRect(l)));
                checks["quickButtonActuallyHit"+i]=RepairClick(quick.Button.gameObject);quick.Begin();
                checks["doubleClickSharesOneOperation"+i]=quick.Busy;
                yield return WaitForNativePreview(()=>!quick.Busy,20);yield return new WaitForSecondsRealtime(.25f);
                checks["batchCompletes"+i]=!quick.Busy&&!string.IsNullOrEmpty(quick.LastSummary);
                checks["authoritativeStamina"+i]=player.gameInfo.stamina==before+expectedGain;
                checks["dailySendLimitRetained"+i]=player.RemainHaveDrinkCount==sendLeft-4;
                checks["refundCollectedOrRetainedAtCapacity"+i]=player.RemainPigSendMeat==(capped?6u:0u);
                checks["receiptFlagsRefreshed"+i]=player.GetFriends(Community.FRIEND_TYPE.FRIEND).All(f=>f.haveDrinkSend==0&&(capped||f.haveDrinkReceive==0));
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,"quick-actions-"+i+".png"));yield return new WaitForEndOfFrame();
            }
            dialog.OnClickSearch();yield return new WaitForSecondsRealtime(.5f);
            checks["quickButtonOnlyInFriendsTab"]=!quick.Button.gameObject.activeInHierarchy;
            dialog.OnClickFriend();yield return new WaitForSecondsRealtime(.7f);checks["pooledButtonNotDuplicated"]=dialog.GetComponents<LocalFriendQuickActions>().Length==1;
            dialog.DoHide();yield return new WaitForSecondsRealtime(.6f);
        }
        // This mail was produced by the real guild-period settlement in the isolated host.
        uint cash=player.gameInfo.coinInfo.cashPoint;
        BscPresentBoxDialog.DoModal();yield return new WaitForSecondsRealtime(1);
        var mail=UnityEngine.Object.FindObjectOfType<BscPresentBoxDialog>();checks["nativeGuildRankMail"]=mail!=null&&player.Presents.Count>0;
        if(mail)mail.OnClickReceiveAll();yield return new WaitForSecondsRealtime(.8f);
        checks["nativeGuildRankClaim"]=player.gameInfo.coinInfo.cashPoint==cash+156;
        if(mail)mail.DoHide();yield return RepairDismissNotices();Dialog.CloseAllSpace();yield return new WaitForSecondsRealtime(.5f);
        if(!capped)
        {
            Screen.SetResolution(1920,1080,false);LocalUiScale.Instance.Select(85);yield return new WaitForSecondsRealtime(.5f);
            bool entrance=false;MonoSingleton<ClientUpdate>.Instance.DoGetPvpBattleEntranceInfoRequest(reply=>entrance=true,null);
            yield return WaitForNativePreview(()=>entrance,10);
            CompetitionDialog.DoModal(CompetitionDialog.BattleType.ConditionalCompetition,true);yield return new WaitForSecondsRealtime(.8f);
            var competition=UnityEngine.Object.FindObjectOfType<CompetitionDialog>();if(competition)competition.SendMessage("OnConditionalCompetitionClick",SendMessageOptions.RequireReceiver);
            yield return WaitForNativePreview(()=>UnityEngine.Object.FindObjectOfType<ConditionalCompetitionDialog>()!=null,15);yield return new WaitForSecondsRealtime(.5f);
            var lobby=UnityEngine.Object.FindObjectOfType<ConditionalCompetitionDialog>();checks["nativeFactionLobby"]=lobby!=null;
            // CompetitionDialog normally auto-saves suggested decks on entry.
            // Explicitly clear this isolated roster through its real native save
            // acknowledgement to exercise search BEFORE any selected cards exist.
            bool cleared=false;MonoSingleton<ClientUpdate>.Instance.DoUpdateCardDeckList(new List<PKUserDeckInfo>{new PKUserDeckInfo{deckID=player.GetFactionPvpDeckIndex()}},0,()=>cleared=true,null);
            yield return WaitForNativePreview(()=>cleared,10);checks["emptyFactionRosterAcknowledged"]=cleared&&player.GetDeck(player.GetFactionPvpDeckIndex()).cardSeqList.All(s=>s==0);
            checks["factionSearchActuallyHit"]=lobby&&SocialClick(lobby,"OnEnabledSearchBtnClick");
            yield return WaitForNativePreview(()=>UnityEngine.Object.FindObjectOfType<BscDeckDialog>()!=null,15);
            var deck=UnityEngine.Object.FindObjectOfType<BscDeckDialog>();checks["firstSearchOpensDeckEditor"]=deck!=null;
            if(deck)
            {
                var field=typeof(BscDeckDialog).GetField("mDeckCardSeqList",BindingFlags.Instance|BindingFlags.NonPublic);
                Func<List<ulong>> chosen=()=>new List<ulong>((List<ulong>)field.GetValue(deck));
                checks["noSavedRosterInvented"]=chosen().All(s=>s==0);
                int clicks=0;yield return new WaitForSecondsRealtime(.8f);
                foreach(var row in deck.GetComponentsInChildren<BscDeckMyCardListItem>())
                {
                    if(chosen().Count(s=>s!=0)>=5)break;
                    ulong seq=(ulong)typeof(BscDeckMyCardListItem).GetField("mCardSeq",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(row);
                    if(seq!=0&&!chosen().Contains(seq)&&RepairClick(row.gameObject)){clicks++;yield return new WaitForSecondsRealtime(.15f);}
                }
                checks["selectsRealFactionCards"]=clicks>0&&chosen().Any(s=>s!=0);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,"faction-first-roster.png"));yield return new WaitForEndOfFrame();
                deck.OnNext();
                float deadline=Time.realtimeSinceStartup+90;
                while(Time.realtimeSinceStartup<deadline&&UnityEngine.Object.FindObjectOfType<UiBattleResultWin>()==null&&UnityEngine.Object.FindObjectOfType<UiBattleResultLose>()==null)
                {TimeManager.SetBattleScale(6);yield return new WaitForSecondsRealtime(.2f);}
                TimeManager.SetBattleScale(1);
                checks["nativeFactionBattleResult"]=UnityEngine.Object.FindObjectOfType<UiBattleResultWin>()!=null||UnityEngine.Object.FindObjectOfType<UiBattleResultLose>()!=null;
                checks["nativeFactionSettlement"]=player.factionArenaBattlePlayInfo!=null&&player.factionArenaBattlePlayInfo.battleCount==1;
            }
        }
        LocalUiScale.Instance.ForgetDiagnosticPreference();bool passed=errors==0&&checks.Values.All(v=>v);
        File.WriteAllText(Path.Combine(folder,"social-actions-native.json"),LitJson.JsonMapper.ToJson(new{passed,errors,capped,checks,productionSaveUsed=false,mobileDeviceVerified=false}));Application.Quit();
    }
}
