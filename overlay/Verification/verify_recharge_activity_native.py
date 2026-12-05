"""Verify native simulated recharge, activity counter, exact first-tier claim and recharge shortcut."""
from pathlib import Path
import hashlib,json,subprocess,time
ROOT=Path(__file__).resolve().parents[1]
def sha(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
folder=ROOT/'Verification/recharge-activity'/('native-'+str(int(time.time())));folder.mkdir(parents=True)
game=ROOT/'Builds/.staging/InfiniteRules/WindowsBuild';fixture=client=None
try:
    with (folder/'fixture.log').open('wb') as log:
        fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--recharge-activity-fixture',str(folder)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
        until=time.monotonic()+60
        while not (folder/'endpoints.json').exists():
            assert fixture.poll() is None and time.monotonic()<until,'Fixture did not start'
            time.sleep(.2)
        port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
        client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-recharge-activity-test','-bnsm-recharge-output='+str(folder),'-bnsm-test-directory-port='+str(port),'-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')],cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
        client.wait(timeout=180)
    result=json.loads((folder/'recharge-native.json').read_text('utf-8-sig'))
    p=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
    result['persistedExactDeliveryAndClaim']=p['Activities']['Recharge']['Charged']==60 and p['Activities']['Recharge']['Claims']==[1] and p['Inventory'].get('205081242')==20 and p['Inventory'].get('205081234')==20 and p['Inventory'].get('205070673')==1
    result.update(folder=str(folder),clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),coreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'),nativeExitCode=client.returncode)
    result['passed']=result['passed'] and result['persistedExactDeliveryAndClaim'] and client.returncode==0
    (folder/'report.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
    (ROOT/'Verification/recharge-activity/native-latest.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
    print(json.dumps(dict(passed=result['passed'],errors=result['errors'],failures=[k for k,v in result['checks'].items() if not v],folder=str(folder)),ensure_ascii=False))
    assert result['passed']
finally:
    for child in (client,fixture):
        if child and child.poll() is None:child.terminate();child.wait(timeout=10)
