"""Exercise original activity/package UI and bind its real server purchases."""
import argparse, datetime, hashlib, json, pathlib, subprocess, time
ROOT=pathlib.Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
parser.add_argument('--stage',type=pathlib.Path,default=ROOT/'Builds/.staging/Windows')
parser.add_argument('--game-directory',type=pathlib.Path)
args=parser.parse_args()
folder=ROOT/'Verification'/('water-note-native-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir();fixture=client=None
def sha(path):
    with path.open('rb') as file:return hashlib.file_digest(file,'sha256').hexdigest()
log=(folder/'fixture.log').open('wb')
try:
    fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--water-note-fixture',str(folder)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    until=time.monotonic()+60
    while not (folder/'endpoints.json').exists():
        if fixture.poll() is not None or time.monotonic()>until:raise RuntimeError('Fixture failed: '+str(folder))
        time.sleep(.2)
    port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
    game=args.game_directory or args.stage/'UnityRebuilt/WindowsBuild-Latest'
    client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-water-note-test',f'-bnsm-water-note-output={folder}',f'-bnsm-test-directory-port={port}','-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')],cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
    until=time.monotonic()+160;result_file=folder/'water-note-native.json'
    while not result_file.exists():
        if client.poll() is not None or time.monotonic()>until:raise RuntimeError('Native probe failed: '+str(folder))
        time.sleep(.3)
    result=json.loads(result_file.read_text('utf-8-sig'));client.wait(timeout=15)
    saved=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
    result['persistedPurchaseVerified']=saved['CashPoint']==996120 and saved['Activities']['WaterNote']['Purchases']=={'1':1,'2':1}
    state=saved['Activities']['WaterNote']
    result['persistedFestivalVerified']=state['Spent']==3880 and 1 in state['SpendClaims'] and state['Draws']==1 and state['OpenBoxes']==[2] and saved['Inventory'].get('700000003',0)==0 and saved['Inventory'].get('700000011')==499 and state['Exchanges'].get('900019/1')==1
    result['passed']=result['passed'] and result['persistedPurchaseVerified'] and result['persistedFestivalVerified'] and client.returncode==0
    result.update(evidence=str(folder),clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'),mobileDeviceVerified=False)
    (ROOT/'Verification/water-note-native-latest.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf-8')
    print(json.dumps(result,ensure_ascii=True,indent=2),flush=True)
    raise SystemExit(0 if result['passed'] else 1)
finally:
    for process in (client,fixture):
        if process is not None and process.poll() is None:
            process.terminate()
            try:process.wait(timeout=8)
            except subprocess.TimeoutExpired:process.kill()
    log.close()
