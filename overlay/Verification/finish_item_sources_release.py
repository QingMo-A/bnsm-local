"""Publish only after the native routes, baseline pages and paired APK pass."""
from pathlib import Path
import subprocess,time,json,hashlib
ROOT=Path(__file__).resolve().parents[1]
deadline=time.monotonic()+1800
def wait_report(path):
    while not (ROOT/path).exists() or not json.loads((ROOT/path).read_text('utf8')).get('passed'):
        if time.monotonic()>deadline:raise RuntimeError('Required verification not ready: '+path)
        time.sleep(2)
def run(label,args):
    with (ROOT/('Verification/item-sources-'+label+'.log')).open('wb') as log:
        result=subprocess.run(args,cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    print(label,result.returncode,flush=True)
    if result.returncode:raise SystemExit(result.returncode)
wait_report('Verification/item-sources-release-checks.json')
run('dedicated-native',['python','Verification/verify_dedicated_windows.py','Builds/.staging/ItemSourcesDedicated','--player','Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe'])
run('dedicated-admin',['python','Verification/verify_dedicated_admin.py','Builds/.staging/ItemSourcesDedicated','--player','Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe'])
# The cosmetic regression prints its result; bind that actual completed run to
# its verified binary before applying the existing packaging gates.
for project,target,core in [('BotWorldTests','desktop','Bnsm.ServerCore.dll'),('EmbeddedServerTests','embedded','Bnsm.EmbeddedServer.dll')]:
    log=ROOT/'Verification'/('item-sources-'+project+'-cosmetic-skin-test.log')
    cosmetic=json.loads([line for line in log.read_text('utf8',errors='replace').splitlines() if line.startswith('{')][-1])
    protocol=json.loads((ROOT/'Verification'/('item-sources-protocol-'+project+'-latest.json')).read_text('utf8'))
    digest=hashlib.sha256((ROOT/'Verification'/project/'bin/Release/net10.0'/core).read_bytes()).hexdigest()
    assert protocol['passed'] and protocol['coreSha256']==digest and any(c['flag']=='--cosmetic-skin-test' and c['exitCode']==0 for c in protocol['checks'])
    assert cosmetic['passed'] and cosmetic['checks']>=14 and not cosmetic['productionSaveUsed']
    cosmetic.update(coreSha256=digest,logSha256=hashlib.sha256(log.read_bytes()).hexdigest())
    (ROOT/'Verification'/('cosmetic-skin-protocol-'+target+'-latest.json')).write_text(json.dumps(cosmetic,indent=2),'utf8')
while not (ROOT/'Verification/item-sources-android-gradle.json').exists() or not json.loads((ROOT/'Verification/item-sources-android-gradle.json').read_text('utf8')).get('success'):
    if time.monotonic()>deadline:raise RuntimeError('Android packaging did not pass')
    time.sleep(2)
run('android-inspection',['python','Verification/verify_embedded_apk.py','--apk',str(ROOT/'Builds/.staging/ItemSourcesAndroid/GradleExport/launcher/build/outputs/apk/release/launcher-release.apk'),'--require-item-sources','--require-cosmetic-skins','--require-equipment-overview','--require-water-note','--require-branding','--require-content-handshake'])
run('windows-publication',['python','publish_windows_release.py','--require-item-sources','--require-cosmetic-skins','--require-skin-shop','--require-equipment-overview','--require-viewport','--require-native-cards','--require-document','--require-water-note','--require-water-note-festival','--require-content-handshake','--require-server-connection'])
run('client-publication',['python','Verification/publish_item_sources_clients.py'])
run('artifact-cleanup',['python','artifact_retention.py','--apply'])
print('Item sources 1.104.0 release COMPLETE',flush=True)
