"""Buy, select, wear and restore a native skin without global portrait replacement."""
import argparse, datetime, hashlib, json, pathlib, subprocess, time
ROOT=pathlib.Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
skins={1900060002:('LocalPizidaoNightMaid','cosmetic-skin-native-latest.json'),
       1900060003:('LocalExtremeJinEmberDragon','extreme-jin-skin-native-latest.json'),
       1900060004:('LocalAsuraTwinEdict','asura-skin-native-latest.json'),
       1900060005:('LocalPizidaoScarletRevel','pizidao-scarlet-native-latest.json')}
parser.add_argument('--skin-id',type=int,choices=skins,default=1900060002)
parser.add_argument('--game',type=pathlib.Path,default=ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest')
args=parser.parse_args()
folder=ROOT/'Verification'/('cosmetic-skin-native-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir();fixture=client=None
log=(folder/'fixture.log').open('wb')
try:
    fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--cosmetic-skin-fixture',str(folder),str(args.skin_id)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    until=time.monotonic()+60
    while not (folder/'endpoints.json').exists():
        if fixture.poll() is not None or time.monotonic()>until:raise RuntimeError('Fixture failed: '+str(folder))
        time.sleep(.2)
    port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
    game=args.game.resolve()
    client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-cosmetic-skin-test',f'-bnsm-cosmetic-skin-id={args.skin_id}',f'-bnsm-cosmetic-output={folder}',f'-bnsm-test-directory-port={port}','-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')],cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
    until=time.monotonic()+240
    while not (folder/'cosmetic-skin-native.json').exists():
        if client.poll() is not None or time.monotonic()>until:raise RuntimeError('Native probe failed: '+str(folder))
        time.sleep(.3)
    result=json.loads((folder/'cosmetic-skin-native.json').read_text('utf-8-sig'));client.wait(timeout=15)
    player=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
    result['persistedPurchaseAndOriginal']=player['CashPoint']==997600 and player['Inventory'].get(str(result['skinId']))==1 and player['CardStates'][str(result['cardSequence'])]['Skin']==0
    result['passed']=result['passed'] and result['persistedPurchaseAndOriginal'] and client.returncode==0
    with (game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll').open('rb') as stream:digest=hashlib.file_digest(stream,'sha256').hexdigest()
    with (ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll').open('rb') as stream:core=hashlib.file_digest(stream,'sha256').hexdigest()
    result.update(evidence=str(folder),clientAssemblySha256=digest,serverCoreSha256=core,mobileDeviceVerified=False,productionSaveUsed=False)
    def sha(path):
        with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
    asset,latest=skins[args.skin_id]
    result['sourceArtSha256']=sha(ROOT/'SourceArt/CosmeticSkins'/f'{asset}.png')
    result['resourceHashes']={str(path.relative_to(game)):sha(path) for path in (game/'BnsmLocal_Data').iterdir() if path.is_file() and (path.name.startswith('resources.') or path.name=='data.unity3d')}
    (folder/'report.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf-8')
    (ROOT/'Verification'/latest).write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf-8')
    print(json.dumps(dict(passed=result['passed'],checks=len(result['checks']),failures=[k for k,v in result['checks'].items() if not v],errors=result['errors'],evidence=str(folder))),flush=True)
    raise SystemExit(0 if result['passed'] else 1)
finally:
    for process in (client,fixture):
        if process is not None and process.poll() is None:
            process.terminate()
            try:process.wait(timeout=8)
            except subprocess.TimeoutExpired:process.kill()
    log.close()
