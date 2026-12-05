"""Actual native slot menu -> context catalogue -> details -> same card, isolated save."""
import datetime, hashlib, json, pathlib, subprocess, time
ROOT = pathlib.Path(__file__).resolve().parents[1]
folder = ROOT/'Verification'/('equipment-overview-native-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir()
fixture = client = None
log = (folder/'fixture.log').open('wb')
try:
    fixture = subprocess.Popen(['dotnet', str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'), '--water-note-fixture', str(folder)], cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
    until = time.monotonic()+60
    while not (folder/'endpoints.json').exists():
        if fixture.poll() is not None or time.monotonic()>until: raise RuntimeError('Fixture failed: '+str(folder))
        time.sleep(.2)
    original = (folder/'saves/players.json').read_bytes()
    port = json.loads((folder/'endpoints.json').read_text())['directoryPort']
    game = ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest'
    client = subprocess.Popen([str(game/'BnsmLocal.exe'), '-bnsm-probe', '-bnsm-autoconnect', '-bnsm-equipment-overview-test', f'-bnsm-overview-output={folder}', f'-bnsm-test-directory-port={port}', '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720', '-logFile', str(folder/'client.log')], cwd=game, creationflags=subprocess.CREATE_NO_WINDOW)
    until = time.monotonic()+240
    while not (folder/'equipment-overview-native.json').exists():
        if client.poll() is not None or time.monotonic()>until: raise RuntimeError('Native probe failed: '+str(folder))
        time.sleep(.3)
    result = json.loads((folder/'equipment-overview-native.json').read_text('utf-8-sig'))
    client.wait(timeout=15)
    before, after = json.loads(original)[0], json.loads((folder/'saves/players.json').read_text('utf-8-sig'))[0]
    result['serverReadOnly'] = all(before.get(key)==after.get(key) for key in ['Gold', 'CashPoint', 'Inventory', 'EquipmentItems', 'CardStates'])
    result['passed'] = result['passed'] and result['serverReadOnly'] and client.returncode==0
    with (game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll').open('rb') as assembly:
        digest = hashlib.file_digest(assembly, 'sha256').hexdigest()
    result.update(evidence=str(folder), clientAssemblySha256=digest, mobileDeviceVerified=False)
    (ROOT/'Verification/equipment-overview-native-latest.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), 'utf-8')
    print(json.dumps(dict(passed=result['passed'], checks=len(result['checks']), failures=[k for k,v in result['checks'].items() if not v], errors=result['errors'], evidence=str(folder)), ensure_ascii=True), flush=True)
    raise SystemExit(0 if result['passed'] else 1)
finally:
    for process in (client, fixture):
        if process is not None and process.poll() is None:
            process.terminate()
            try: process.wait(timeout=8)
            except subprocess.TimeoutExpired: process.kill()
    log.close()
