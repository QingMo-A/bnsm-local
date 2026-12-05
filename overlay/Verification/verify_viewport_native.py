import argparse,datetime,hashlib,json,pathlib,subprocess,time
root=pathlib.Path('I:/BnsmModernWork')
parser=argparse.ArgumentParser();parser.add_argument('label',nargs='?',default='native');parser.add_argument('--client',type=pathlib.Path);args=parser.parse_args()
client_path=(args.client or root/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe').resolve(strict=True)
folder=root/'Verification'/('viewport-'+args.label+'-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'));folder.mkdir()
log=open(folder/'fixture.log','w',encoding='utf-8')
fixture=subprocess.Popen(['dotnet',str(root/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),'--desktop-pages-fixture',str(folder)],stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
client=None
try:
    until=time.monotonic()+60
    while not (folder/'endpoints.json').exists():
        if fixture.poll() is not None or time.monotonic()>until:raise RuntimeError('Fixture failed '+str(folder))
        time.sleep(.2)
    endpoints=json.loads((folder/'endpoints.json').read_text())
    command=[str(client_path),'-bnsm-probe','-bnsm-autoconnect','-bnsm-viewport-test','-bnsm-test-directory-port='+str(endpoints['directoryPort']),'-bnsm-viewport-output='+str(folder),'-screen-fullscreen','0','-screen-width','1920','-screen-height','1080','-logFile',str(folder/'client.log')]
    client=subprocess.Popen(command,creationflags=subprocess.CREATE_NO_WINDOW);until=time.monotonic()+200
    while not (folder/'viewport-test.json').exists():
        if client.poll() is not None or time.monotonic()>until:raise RuntimeError('Player did not finish '+str(folder))
        time.sleep(.4)
    result=json.loads((folder/'viewport-test.json').read_text(encoding='utf-8-sig'));result['folder']=str(folder)
    client.wait(timeout=15);result['nativeExitCode']=client.returncode
    result['clientAssemblySha256']=hashlib.sha256((client_path.parent/'BnsmLocal_Data/Managed/Assembly-CSharp.dll').read_bytes()).hexdigest()
    report=folder/'viewport-report.json' if args.client else root/'Verification/viewport-latest.json'
    report.write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(json.dumps(result,indent=2));raise SystemExit(0 if result['passed'] and client.returncode==0 else 1)
finally:
    for process in [client,fixture]:
        if process is not None and process.poll() is None:
            process.terminate()
            try:process.wait(timeout=8)
            except subprocess.TimeoutExpired:process.kill()
    log.close()
