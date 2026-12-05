import argparse,datetime,hashlib,json,pathlib,subprocess,time

ROOT=pathlib.Path('I:/BnsmModernWork')
parser=argparse.ArgumentParser()
parser.add_argument('--stage',type=pathlib.Path,default=ROOT/'Builds/.staging/FivefoldTrials')
args=parser.parse_args()
stage=args.stage.resolve()
folder=ROOT/'Verification'/('fivefold-native-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir()
fixture=client=None
log=(folder/'fixture.log').open('w',encoding='utf8')
try:
    fixture=subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--fivefold-fixture',str(folder)],stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    deadline=time.monotonic()+60
    while not (folder/'endpoints.json').exists():
        if fixture.poll() is not None or time.monotonic()>deadline:raise RuntimeError('Fixture failed: '+str(folder))
        time.sleep(.2)
    port=json.loads((folder/'endpoints.json').read_text())['directoryPort']
    game=stage/'UnityRebuilt/WindowsBuild-Latest'
    client=subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect','-bnsm-fivefold-test',f'-bnsm-fivefold-output={folder}',f'-bnsm-test-directory-port={port}','-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')],cwd=game,creationflags=subprocess.CREATE_NO_WINDOW)
    deadline=time.monotonic()+360
    result_file=folder/'fivefold-native.json'
    while not result_file.exists():
        if client.poll() is not None or time.monotonic()>deadline:raise RuntimeError('Native probe failed: '+str(folder))
        time.sleep(.4)
    result=json.loads(result_file.read_text('utf-8-sig'));client.wait(timeout=20)
    def sha(p):
        with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
    result.update(evidence=str(folder),clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'))
    saved=json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
    result['retreatLeavesNoBattle']=saved.get('ActiveStage') is None and saved.get('ActiveBattleStamp',0)==0
    result['retreatGivesNoRewards']=not saved['Activities']['Fivefold']['Wins'] and not any(key.startswith('fivefold/') for key in saved['Activities']['PermanentClaims'])
    result['passed']=result['passed'] and result['retreatLeavesNoBattle'] and result['retreatGivesNoRewards'] and client.returncode==0
    (ROOT/'Verification/fivefold-native-latest.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
    print(json.dumps(result,ensure_ascii=True,indent=2))
    raise SystemExit(0 if result['passed'] else 1)
finally:
    for process in [client,fixture]:
        if process is not None and process.poll() is None:
            process.terminate()
            try:process.wait(timeout=8)
            except subprocess.TimeoutExpired:process.kill()
    log.close()
