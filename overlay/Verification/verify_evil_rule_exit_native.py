"""Reproduce native idle-mode exit/rules overlap without touching player saves."""
from pathlib import Path
import argparse,hashlib,json,subprocess,time
ROOT=Path(__file__).resolve().parents[1]
def sha(path):
    with Path(path).open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def main():
    p=argparse.ArgumentParser();p.add_argument('--label',default='fixed');p.add_argument('--short',action='store_true');p.add_argument('--allow-failure',action='store_true');a=p.parse_args()
    folder=ROOT/'WindowsPreview/verification/evil-rule-exit'/a.label;folder.mkdir(parents=True,exist_ok=True)
    assert not (folder/'evil-rule-native.json').exists(),'Use a fresh label'
    host=ROOT/'WindowsPreview/LocalServer/WindowsLatest/Bnsm.LocalServer.exe';game=ROOT/'Builds/.staging/InfiniteRules/WindowsBuild'
    fixture=client=None
    try:
        with (folder/'fixture.log').open('wb') as log:
            fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--evil-war-player-fixture',str(folder)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            deadline=time.monotonic()+60
            while not (folder/'endpoints.json').exists():
                assert fixture.poll() is None and time.monotonic()<deadline,'Fixture failed'
                time.sleep(.2)
            port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
            client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-evil-rules-test','-bnsm-evil-rules-output='+str(folder),'-bnsm-test-directory-port='+str(port),'-screen-fullscreen','0','-screen-width','1920','-screen-height','1080','-logFile',str(folder/'client.log')]+(['-bnsm-evil-rules-short'] if a.short else []),cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
            client.wait(timeout=360)
        r=json.loads((folder/'evil-rule-native.json').read_text('utf-8-sig'));r.update(evidence=str(folder),clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'),nativeExitCode=client.returncode)
        saved=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
        r['noUnrelatedBattleAdmission']=saved['ActiveStage'] is None and saved['Competitive']['ActiveMode']==0
        r['passed']=r['passed'] and client.returncode==0 and r['noUnrelatedBattleAdmission']
        r['sourceSha256']={name:sha(ROOT/name) for name in ['Project/Assets/Scripts/Assembly-CSharp/UiBattleMenu_EvilWar.cs','Project/Assets/Scripts/Assembly-CSharp/UiBattleEvilWarRuleDialog.cs','Project/Assets/Scripts/Assembly-CSharp/UiBattleEvilWarGuideDialog.cs','Project/Assets/Scripts/Assembly-CSharp/LocalEvilWarPopupLifetime.cs','Project/Assets/Scripts/Assembly-CSharp/LocalClientEvilRuleProbe.cs','Project/Assets/Scripts/Assembly-CSharp/BscBattle/BattleStage_EvilWar.cs']}
        (folder/'report.json').write_text(json.dumps(r,ensure_ascii=False,indent=2),'utf8')
        print(json.dumps(dict(passed=r['passed'],errors=r['errors'],checks=len(r['checks']),failures=[k for k,v in r['checks'].items() if not v],evidence=str(folder)),ensure_ascii=False),flush=True)
        if not a.allow_failure:assert r['passed']
    finally:
        for child in (client,fixture):
            if child and child.poll() is None:child.terminate();child.wait(timeout=10)
if __name__=='__main__':main()
