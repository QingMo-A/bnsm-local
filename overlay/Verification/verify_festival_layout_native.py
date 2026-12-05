"""Capture and exercise the three native snow/trophy promotion pages using isolated saves."""
from pathlib import Path
import argparse,hashlib,json,subprocess,time
ROOT=Path(__file__).resolve().parents[1]
def sha(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def main():
    p=argparse.ArgumentParser();p.add_argument('--label',required=True);p.add_argument('--short',action='store_true');p.add_argument('--allow-failure',action='store_true');a=p.parse_args()
    folder=ROOT/'Verification/festival-layout'/a.label;folder.mkdir(parents=True,exist_ok=True)
    assert not (folder/'festival-layout-native.json').exists(),'Use a fresh label'
    game=ROOT/'Builds/.staging/InfiniteRules/WindowsBuild';fixture=client=None
    try:
        with (folder/'fixture.log').open('wb') as log:
            fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--water-note-fixture',str(folder)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            until=time.monotonic()+60
            while not (folder/'endpoints.json').exists():
                assert fixture.poll() is None and time.monotonic()<until,'Fixture failed'
                time.sleep(.2)
            before=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))
            port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
            client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-festival-layout-test','-bnsm-festival-layout-output='+str(folder),'-bnsm-test-directory-port='+str(port),'-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')]+(['-bnsm-festival-layout-short'] if a.short else []),cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
            client.wait(timeout=300)
        result=json.loads((folder/'festival-layout-native.json').read_text('utf-8-sig'))
        after=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))
        fields=['CashPoint','Gold','Inventory','CardIds','EquipmentItems']
        result['readOnlyNavigation']=all(before[0][k]==after[0][k] for k in fields)
        result.update(clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'),nativeExitCode=client.returncode)
        result['sourceSha256']={f:sha(ROOT/f) for f in ['Project/Assets/Scripts/Assembly-CSharp/BscEventBodyBannerMission.cs','Project/Assets/Scripts/Assembly-CSharp/LocalFestivalBannerLayout.cs','Project/Assets/Scripts/Assembly-CSharp/LocalClientFestivalLayoutProbe.cs']}
        result['artworkSha256']={f:sha(ROOT/f) for f in ['Project/Assets/Resources/ui/textures/UI_EventMission_BannerMission.png','Project/Assets/Resources/ui/textures/UI_EventMission_BannerMission2.png','Project/Assets/Resources/ui/textures/UI_EventMission_BannerMission3.png']}
        result['passed']=result['passed'] and result['readOnlyNavigation'] and client.returncode==0
        (folder/'report.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
        print(json.dumps(dict(passed=result['passed'],errors=result['errors'],checks=len(result['checks']),failures=[k for k,v in result['checks'].items() if not v],evidence=str(folder)),ensure_ascii=False))
        if not a.allow_failure:assert result['passed']
    finally:
        for child in (client,fixture):
            if child and child.poll() is None:child.terminate();child.wait(timeout=10)
if __name__=='__main__':main()
