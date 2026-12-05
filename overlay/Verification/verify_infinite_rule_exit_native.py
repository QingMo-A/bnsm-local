"""Exercise same-frame infinite-arena leave/rules input using isolated saves."""
from pathlib import Path
import argparse,hashlib,json,os,subprocess,time
ROOT=Path(__file__).resolve().parents[1]

def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--label',default='fixed');parser.add_argument('--allow-failure',action='store_true');args=parser.parse_args()
    folder=ROOT/'Verification/infinite-rules'/args.label;folder.mkdir(parents=True,exist_ok=True)
    assert not (folder/'infinite-rule-native.json').exists(),'Use a new label for every run'
    client_path=ROOT/'Builds/.staging/InfiniteRules/WindowsBuild/BnsmLocal.exe'
    fixture=client=None
    try:
        with (folder/'fixture.log').open('wb') as log:
            fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--competitive-fixture',str(folder)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            deadline=time.monotonic()+60
            while not (folder/'endpoints.json').exists():
                assert fixture.poll() is None and time.monotonic()<deadline,'Fixture failed'
                time.sleep(.2)
            port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
            client=subprocess.Popen([str(client_path),'-bnsm-probe','-bnsm-autoconnect','-bnsm-infinite-rules-test','-bnsm-infinite-rules-output='+str(folder),'-bnsm-test-directory-port='+str(port),'-screen-fullscreen','0','-screen-width','1920','-screen-height','1080','-logFile',str(folder/'client.log')],cwd=client_path.parent,creationflags=subprocess.CREATE_NO_WINDOW)
            client.wait(timeout=240)
        result=json.loads((folder/'infinite-rule-native.json').read_text('utf-8-sig'))
        result.update(evidence=str(folder),nativeExitCode=client.returncode,clientAssemblySha256=sha(client_path.parent/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),
                      serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'))
        saved=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
        result['noBattleAdmission']=saved['ActiveStage'] is None and saved['Competitive']['ActiveMode']==0 and all(r['Used']==r['Battles']==r['Wins']==0 for r in saved['Competitive']['Records'].values())
        result['passed']=result['passed'] and client.returncode==0 and result['noBattleAdmission']
        result['sourceSha256']={name:sha(ROOT/name) for name in ['Project/Assets/Scripts/Assembly-CSharp/InfiniteArenaDialog.cs','Project/Assets/Scripts/Assembly-CSharp/ArenaRuleDialog.cs','Project/Assets/Scripts/Assembly-CSharp/LocalClientInfiniteRuleProbe.cs']}
        (folder/'report.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
        print(json.dumps(dict(passed=result['passed'],errors=result['errors'],checks=len(result['checks']),failures=[k for k,v in result['checks'].items() if not v],evidence=str(folder)),ensure_ascii=False),flush=True)
        if not args.allow_failure:assert result['passed']
    finally:
        for process in (client,fixture):
            if process and process.poll() is None:
                process.terminate();process.wait(timeout=10)

if __name__=='__main__':main()
