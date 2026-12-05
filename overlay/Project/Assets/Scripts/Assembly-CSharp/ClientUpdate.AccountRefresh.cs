using DTO;
using UnityEngine;

public partial class ClientUpdate
{
    private string refreshSession;
    private ulong seenAccountRevision, seenInventoryRevision;
    private ulong pendingAccountRevision, pendingInventoryRevision;
    private float nextAccountPoll, nextAccountRetry;

    private void PumpAccountRefresh()
    {
        if (!LocalMode.Enabled || LocalMode.UsesLocalServer) return;
        var client = MonoSingleton<MainClient>.Instance;
        if (client.blockClientUpdate || !client.IsValidSessionInfo() || client.IsDelayedLoginTutorial ||
            client.Player.gameInfo == null || !MonoSingleton<Network>.Instance.GetGameSocket().Connected()) return;
        var scene = MainController.GetGameSceneController();
        if (scene == null || scene.mainMenuUILink.gameObject == null || !scene.mainMenuUILink.gameObject.activeInHierarchy ||
            (scene.battleStageGroupLink.gameObject != null && scene.battleStageGroupLink.gameObject.activeInHierarchy)) return;

        string session = client.SessionKey4Game.loginSessionKey;
        if (refreshSession != session)
        {
            refreshSession = session;
            seenAccountRevision = seenInventoryRevision = pendingAccountRevision = pendingInventoryRevision = 0;
            nextAccountPoll = nextAccountRetry = 0;
        }
        float now = Time.unscaledTime;
        if (now < nextAccountRetry) return;
        if (pendingAccountRevision > seenAccountRevision)
        {
            ulong revision = pendingAccountRevision;
            nextAccountRetry = now + 4;
            var refresh = new ClientJobGetUserGameInfo { AccountOnly = true, ShowNetworkStatus = false, WeakMsgSendOnlyIdle = true };
            refresh.Setup(() =>
            {
                seenAccountRevision = revision;
                nextAccountRetry = 0;
                scene.playerInfoUILink.gameObject?.GetComponent<BscPlayerInfoUI>()?.ReLoadInfo();
            }, null);
            AddJob(refresh);
        }
        else if (pendingInventoryRevision > seenInventoryRevision)
        {
            ulong revision = pendingInventoryRevision;
            nextAccountRetry = now + 4;
            var refresh = new ClientJobGetItemList { ShowNetworkStatus = false, WeakMsgSendOnlyIdle = true };
            refresh.Setup(() => { seenInventoryRevision = revision; nextAccountRetry = 0; }, null);
            AddJob(refresh);
        }
        else if (now >= nextAccountPoll)
        {
            nextAccountPoll = now + 8;
            DoCheckGameEntry(false, true, client.Player.LatestPresentSeq(), client.Player.lastPollingRequestTime, reply =>
            {
                pendingAccountRevision = reply.accountRevision;
                pendingInventoryRevision = reply.inventoryRevision;
            }, null);
        }
    }
}
