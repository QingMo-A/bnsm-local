from pathlib import Path
import argparse,datetime,hashlib,json,subprocess,time

ROOT=Path(__file__).resolve().parents[1]

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--cap',action='store_true');parser.add_argument('--client',type=Path);args=parser.parse_args()
    folder=ROOT/'Verification/social-repair'/('native-'+('cap-' if args.cap else '')+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'));folder.mkdir(parents=True)
    game=args.client.resolve(strict=True).parent if args.client else ROOT/'Builds/.staging/HongTowerRepair/WindowsBuild';fixture=client=None
    try:
        with (folder/'fixture.log').open('wb') as log:
            fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--social-repair-fixture',str(folder)]+(['--cap'] if args.cap else []),cwd=ROOT,stdout=log,stderr=log,creationflags=subprocess.CREATE_NO_WINDOW)
            deadline=time.monotonic()+60
            while not (folder/'endpoints.json').exists():
                if fixture.poll() is not None or time.monotonic()>deadline:raise RuntimeError('Fixture failed: '+str(folder))
                time.sleep(.2)
            endpoints=json.loads((folder/'endpoints.json').read_text('utf-8-sig'))
            client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-social-actions-test','-bnsm-social-repair-output='+str(folder),'-bnsm-test-directory-port='+str(endpoints['directoryPort']),'-screen-fullscreen','0','-screen-width','1920','-screen-height','1080','-logFile',str(folder/'client.log')]+(['-bnsm-social-cap'] if args.cap else []),cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
            client.wait(timeout=300)
            result=json.loads((folder/'social-actions-native.json').read_text('utf-8-sig'))
        players=json.loads((folder/'saves/players.json').read_text('utf-8-sig'));player=next(p for p in players if p['Uid']==endpoints['uid'])
        friends=player['Friends'];checks=result['checks']
        checks['savedSendReceipts']=len(friends['SentToday'])==5
        checks['savedReceiveReceipts']=len(friends['ReceivedToday'])==(1 if args.cap else 5)
        checks['savedRefundBalance']=friends['RefundCount']==(6 if args.cap else 0)
        checks['savedFactionResult']=player['Faction']['Battles']==(0 if args.cap else 1) and player['Faction']['Used']==(0 if args.cap else 1)
        checks['savedGuildRanking']=player['FoundedGuilds'][0]['Battle']['RewardedWeek'] is not None and not player['FoundedGuilds'][0]['Battle']['RankingRewards'] and not any(m['Kind']==25 for m in player['Mailbox']['Pending'])
        checks['savedBattleIdle']=player['ActiveStage'] is None and player['ActiveBattleStamp']==0
        def sha(path):
            with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
        result.update(folder=str(folder),nativeExitCode=client.returncode,clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'))
        result['sourceSha256']={name:sha(ROOT/name) for name in ['ServerBuildSource/LocalServer/FactionFeatures.cs','ServerBuildSource/LocalServer/GuildRankRewards.cs','ServerBuildSource/LocalServer/GuildBattleFeatures.cs','ServerBuildSource/LocalServer/GuildBotFeatures.cs','ServerBuildSource/LocalServer/GuildFeatures.cs','ServerBuildSource/LocalServer/GuildState.cs','ServerBuildSource/LocalServer/MailFeatures.cs','Project/Assets/Scripts/Assembly-CSharp/LocalFriendQuickActions.cs','Project/Assets/Scripts/Assembly-CSharp/BscCommunityFriendDialog.cs','Project/Assets/Scripts/Assembly-CSharp/LocalClientSocialRepairProbe.cs','Project/Assets/Scripts/Assembly-CSharp/LocalContentHandshake.cs']}
        result['passed']=result['passed'] and client.returncode==0 and all(checks.values())
        (folder/'report.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf-8')
        print(json.dumps(dict(passed=result['passed'],checks=len(checks),errors=result['errors'],failures=[k for k,v in checks.items() if not v],folder=str(folder))))
        assert result['passed']
    finally:
        for process in (client,fixture):
            if process is not None and process.poll() is None:process.terminate();process.wait(timeout=10)

if __name__=='__main__':main()
