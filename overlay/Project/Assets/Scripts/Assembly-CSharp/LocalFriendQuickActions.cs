using System;
using System.Collections.Generic;
using BscLocal;
using BscTable;
using DTO;
using USER_PACKET;
using UnityEngine;

// One bounded native request at a time. Each existing server receipt remains authoritative.
public sealed class LocalFriendQuickActions : MonoBehaviour
{
    private BscCommunityFriendDialog owner;
    private LocalShopWidgets widgets;
    private int generation,sent,received;
    private uint gained;
    private bool capacity;
    private List<PKFriendData> contacts;
    public bool Busy {get;private set;}
    public UIEventListener Button {get;private set;}
    public string LastSummary {get;private set;}
    private bool Active(int token)=>this!=null&&token==generation&&owner!=null&&owner.gameObject.activeInHierarchy&&!owner.GonnaHide&&owner.CurrentPage==BscCommunityFriendDialog.PAGE_FRIEND.MyFriend;
    public static void Attach(BscCommunityFriendDialog dialog)
    {
        if(!LocalMode.Enabled)return;
        var ui=dialog.GetComponent<LocalFriendQuickActions>()??dialog.gameObject.AddComponent<LocalFriendQuickActions>();
        ui.owner=dialog;ui.Cancel();
        if(ui.widgets==null){ui.widgets=new LocalShopWidgets(dialog.CountInfo.transform.parent,"LocalFriendQuickActions",-65);ui.Button=ui.widgets.Button(425,-272,230,"一键收送体力",ui.Begin);}
    }
    public void Cancel(){generation++;Busy=false;}
    private void OnDisable(){Cancel();}
    private void LateUpdate()
    {
        if(widgets==null)return;
        bool visible=owner!=null&&!owner.GonnaHide&&owner.CurrentPage==BscCommunityFriendDialog.PAGE_FRIEND.MyFriend;
        if(Busy&&!visible)Cancel();
        widgets.Root.gameObject.SetActive(visible);
        if(!visible)return;
        var footer=widgets.Root.InverseTransformPoint(owner.CountInfo.transform.position);
        // The native footer already owns the friend count on the left and
        // gift quota on the right. Keep the new action in their centre gap.
        float x=0,y=footer.y;
        Button.transform.localPosition=new Vector3(x,y,0);
        widgets.Caption(Button).transform.localPosition=new Vector3(x,y,0);
        Button.GetComponent<Collider>().enabled=!Busy;
        widgets.Caption(Button).text=Busy?"收送中…":"一键收送体力";
    }
    public void Begin()
    {
        if(Busy||!Active(generation))return;int token=++generation;
        Busy=true;sent=received=0;gained=0;capacity=false;
        var player=MonoSingleton<MainClient>.Instance.Player;
        MonoSingleton<ClientUpdate>.Instance.DoGetFriendList(3,MonoSingleton<MainClient>.Instance.Session.uid,false,
            (status,uid,list)=>{if(!Active(token))return;contacts=new List<PKFriendData>(list);ReceiveNext(token,0);},
            (code,a,b)=>Finish(token,true));
    }
    private void ReceiveNext(int token,int index)
    {
        if(!Active(token))return;
        var player=MonoSingleton<MainClient>.Instance.Player;
        uint amount=(uint)Singleton<DataTable>.Instance.GetNumber(NUMBER_TYPE.FRIEND_STAMINA);
        if((ulong)player.gameInfo.stamina+amount>999){capacity=true;SendNext(token,0);return;}
        while(index<contacts.Count)
        {
            var friend=contacts[index++];if(friend.haveDrinkReceive==0||player.RemainReceiveDrinkCount==0)continue;
            int next=index;
            MonoSingleton<ClientUpdate>.Instance.DoReceiveDrink(friend.uid,friend.account,
                (uid,reply)=>{if(!Active(token))return;received++;gained+=reply.addStamina;ReceiveNext(token,next);},
                (code,a,b)=>{if(!Active(token))return;if(code==ServerErrorCode.ERROR_OVER_MAX_STAMINA){capacity=true;SendNext(token,0);}else Finish(token,true);});
            return;
        }
        SendNext(token,0);
    }
    private void SendNext(int token,int index)
    {
        if(!Active(token))return;
        var player=MonoSingleton<MainClient>.Instance.Player;
        while(index<contacts.Count)
        {
            var friend=contacts[index++];if(friend.haveDrinkSend==0||player.RemainHaveDrinkCount==0)continue;
            int next=index;
            MonoSingleton<ClientUpdate>.Instance.DoBuyDrink(friend.uid,friend.account,
                (uid,reply)=>{if(!Active(token))return;sent++;SendNext(token,next);},
                (code,a,b)=>Finish(token,true));return;
        }
        uint refund=(uint)Singleton<DataTable>.Instance.GetNumber(NUMBER_TYPE.FRIEND_STAMINA_REFUND)*player.RemainPigSendMeat;
        if(refund==0){Finish(token,false);return;}
        if((ulong)player.gameInfo.stamina+refund>999){capacity=true;Finish(token,false);return;}
        MonoSingleton<ClientUpdate>.Instance.DoReceiveDrink(0,string.Empty,
            (uid,reply)=>{if(!Active(token))return;gained+=reply.addStamina;Finish(token,false);},
            (code,a,b)=>Finish(token,true));
    }
    private void Finish(int token,bool interrupted)
    {
        if(!Active(token))return;Busy=false;
        owner.RefreshQuickStamina();
        string text=$"已领取 {received} 份、赠送 {sent} 份体力，共获得 {gained} 点体力。";
        if(capacity)text+="体力已接近上限，未领取的礼物已保留。";
        if(interrupted)text+="部分操作未完成，已成功的操作已保存，可稍后重试。";
        LastSummary=text;ToastPopup.DoModal(text,(Action)null);
    }
}
