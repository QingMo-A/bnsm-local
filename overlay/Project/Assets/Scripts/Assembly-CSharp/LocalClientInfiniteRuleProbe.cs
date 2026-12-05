using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public partial class LocalClientProbe
{
    private UIButtonMessage InfiniteRuleButton(Dialog dialog,string callback)
    {
        if(dialog==null)return null;
        var buttons=dialog.GetComponentsInChildren<UIButtonMessage>(true)
            .Where(b=>b.functionName==callback&&b.target==dialog.gameObject).ToArray();
        return buttons.FirstOrDefault(InfiniteRuleHit)??buttons.FirstOrDefault();
    }
    private bool InfiniteRuleHit(UIButtonMessage button)
    {
        if(!button||!button.isActiveAndEnabled)return false;
        Physics.SyncTransforms();
        foreach(var box in button.GetComponentsInChildren<BoxCollider>())
        {
            if(!box.enabled)continue;
            var camera=NGUITools.FindCameraForLayer(box.gameObject.layer);var hit=new RaycastHit();
            if(camera&&UICamera.Raycast(camera.WorldToScreenPoint(box.transform.TransformPoint(box.center)),ref hit)&&hit.collider==box)return true;
        }
        return false;
    }
    private IEnumerator CheckInfiniteRuleExit()
    {
        foreach(string arg in Environment.GetCommandLineArgs())if(arg.StartsWith("-bnsm-infinite-rules-output="))folder=Path.GetFullPath(arg.Substring("-bnsm-infinite-rules-output=".Length));
        Directory.CreateDirectory(folder);var checks=new Dictionary<string,bool>();var observations=new List<object>();
        yield return WaitForNativePreview(()=>MainController.GetGameSceneController()?.myTownObj?.activeInHierarchy==true,90);
        yield return RepairDismissNotices();Dialog.CloseAllSpace();LocalDevPanel.Close();yield return new WaitForSecondsRealtime(.5f);
        int[,] samples={{1920,1080,100},{1920,1080,85},{1920,1080,70},{1024,768,85},{2560,1080,70},{2340,1080,85}};
        for(int i=0;i<samples.GetLength(0);i++)
        {
            Screen.SetResolution(samples[i,0],samples[i,1],false);LocalUiScale.Instance.Select(samples[i,2]);
            yield return new WaitForSecondsRealtime(.5f);
            for(int order=0;order<3;order++)
            {
                string key=i+"-"+order;
                CompetitionDialog.DoModal(CompetitionDialog.BattleType.ArenaBattle,true);yield return new WaitForSecondsRealtime(.35f);
                var menu=UnityEngine.Object.FindObjectOfType<CompetitionDialog>();
                if(menu)menu.SendMessage("OnClickInfiniteArena",SendMessageOptions.RequireReceiver);
                yield return new WaitForSecondsRealtime(.8f);yield return RepairDismissNotices();
                var lobby=UnityEngine.Object.FindObjectOfType<InfiniteArenaDialog>();
                checks["lobby"+key]=lobby!=null;
                if(!lobby)continue;
                var leave=InfiniteRuleButton(lobby,"OnClose");var rule=InfiniteRuleButton(lobby,"OnClickViewRule");
                checks["nativeControlsHittable"+key]=InfiniteRuleHit(leave)&&InfiniteRuleHit(rule);
                int rulesOpened=0;Dialog.DialogDelegate record=d=>{if(d is ArenaRuleDialog)rulesOpened++;};Dialog.onShowDialog+=record;
                if(order==0)
                {
                    // Two native callbacks already queued by input in the same frame.
                    if(leave)leave.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    checks["closingRejectsRule"+key]=rulesOpened==0;
                }
                else
                {
                    if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    checks["doubleRuleSinglePopup"+key]=rulesOpened==1;
                    var popup=UnityEngine.Object.FindObjectOfType<ArenaRuleDialog>();
                    checks["rulesOpen"+key]=popup!=null;
                    if(order==1)
                    {
                        if(leave)leave.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    }
                    else
                    {
                        yield return new WaitForSecondsRealtime(.5f);
                        var close=InfiniteRuleButton(popup,"OnClose");
                        checks["nativeRuleCloseHittable"+key]=InfiniteRuleHit(close);
                        if(close&&InfiniteRuleHit(close))close.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                        yield return new WaitForSecondsRealtime(.4f);
                        checks["normalClosePreservesLobby"+key]=lobby&&lobby.gameObject.activeInHierarchy&&!lobby.GonnaHide;
                        if(rule)rule.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                        yield return new WaitForSecondsRealtime(.3f);
                        popup=UnityEngine.Object.FindObjectOfType<ArenaRuleDialog>();
                        close=InfiniteRuleButton(popup,"OnClose");checks["reopenedRuleCloseHittable"+key]=InfiniteRuleHit(close);
                        if(close&&InfiniteRuleHit(close))close.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                        if(leave)leave.gameObject.SendMessage("OnClick",SendMessageOptions.RequireReceiver);
                    }
                }
                Dialog.onShowDialog-=record;
                yield return new WaitForSecondsRealtime(.7f);
                var remaining=Resources.FindObjectsOfTypeAll<ArenaRuleDialog>().Where(d=>d.gameObject.scene.IsValid()&&d.gameObject.activeInHierarchy&&!d.GonnaHide).ToArray();
                checks["noOrphanRules"+key]=remaining.Length==0;
                observations.Add(new{sample=i,order,rulesOpened,remainingRules=remaining.Length,space=GameObject.FindGameObjectWithTag("PageRoot").GetComponent<DialogManager>().CurActiveSpaceID});
                foreach(var popup in remaining)popup.DoHide();
                if(menu)menu.DoHide();Dialog.CloseAllSpace();yield return new WaitForSecondsRealtime(.4f);
            }
        }
        LocalUiScale.Instance.ForgetDiagnosticPreference();bool passed=errors==0&&checks.Values.All(v=>v);
        File.WriteAllText(Path.Combine(folder,"infinite-rule-native.json"),LitJson.JsonMapper.ToJson(new{passed,errors,checks,observations,productionSaveUsed=false,mobileDeviceVerified=false}));
        Application.Quit();
    }
}
