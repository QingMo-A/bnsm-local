"""Publish tested Windows/Android clients and their matching dedicated host."""
from pathlib import Path
import datetime, hashlib, json, re, shutil, subprocess, sys, zipfile
ROOT=Path(__file__).resolve().parents[1]
CACHE=Path('C:/BnsmModernBuildCache/LoginBranding')
STAGE=ROOT/'Builds/.staging/Windows'
HOST=CACHE/'DedicatedFinal'
GAME=STAGE/'UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe'
def sha(path):
    with path.open('rb') as source: return hashlib.file_digest(source,'sha256').hexdigest()
def read(path): return json.loads(path.read_text('utf-8-sig'))
def write(path,value):
    pending=path.with_suffix(path.suffix+'.publishing.tmp')
    pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf-8')
    pending.replace(path)
def run(label,command):
    with (CACHE/(label+'.log')).open('wb') as log:
        subprocess.run(list(map(str,command)),cwd=ROOT,check=True,stdout=log,stderr=subprocess.STDOUT)
def signer(path):
    text=subprocess.check_output(['C:/Android/build-tools/36.0.0/apksigner.bat','verify','--print-certs',str(path)],text=True)
    return re.search(r'Signer #1 certificate SHA-256 digest: ([a-f0-9]+)',text)[1]

assert 'All current native gates passed' in (CACHE/'native-final-gates.log').read_text()
inspection=read(ROOT/'Verification/android-integrated-phone/apk-inspection.json')
candidate=Path(inspection['apk'])
assert inspection['passed'] and inspection['loginBrandingCompiled'] and inspection['versionCode']>=87
assert sha(candidate)==inspection['sha256']
android=ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk'
manager=ROOT/'Builds/Android-SaveManager/BnsmSaveManager.apk'
assert signer(candidate)==signer(android)==signer(manager)
native=read(ROOT/'Builds/evidence/data-mod-native-latest.json')
assert native['passed'] and native['files']['UnityRebuilt/WindowsBuild-Latest/BnsmLocal_Data/Managed/Assembly-CSharp.dll']==sha(GAME.parent/'BnsmLocal_Data/Managed/Assembly-CSharp.dll')
dedicated=read(ROOT/'Builds/evidence/dedicated-windows-latest.json')
admin=read(ROOT/'Builds/evidence/dedicated-admin-latest.json')
assert dedicated['passed'] and admin['passed'] and dedicated['startsWithZeroResidents']
assert dedicated['serverCoreSha256']==admin['serverCoreSha256']==sha(HOST/'Server/Bnsm.ServerCore.dll')
assert dedicated['clientAssemblySha256']==admin['clientAssemblySha256']==sha(GAME.parent/'BnsmLocal_Data/Managed/Assembly-CSharp.dll')
run('windows-final-host',[sys.executable,'Verification/verify_windows_full_host.py'])
run('windows-publication',[sys.executable,'publish_windows_release.py','--require-login-branding','--require-public-stories',
                          '--require-server-connection','--require-content-handshake','--require-helper-costumes'])

pending=android.with_suffix('.apk.partial')
shutil.copyfile(candidate,pending)
assert sha(pending)==inspection['sha256']
pending.replace(android)
inspection.update(apk=str(android),checkedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
write(android.parent/'latest.json',inspection)
manager_meta=read(manager.parent/'latest.json')
manager_meta.update(gameSha256=inspection['sha256'],embeddedCoreSha256=inspection['embeddedCoreSha256'])
write(manager.parent/'latest.json',manager_meta)

archive=ROOT/'Builds/BnsmDedicatedServer-Windows-x64.zip'
pending=archive.with_suffix('.zip.partial')
with zipfile.ZipFile(pending,'w',zipfile.ZIP_DEFLATED,compresslevel=3) as package:
    for path in sorted(HOST.rglob('*')):
        if path.is_file():
            assert path.name not in ('players.json','bot-world.json','admin-key.txt')
            package.write(path,'BnsmDedicatedServer-Windows-x64/'+path.relative_to(HOST).as_posix())
with zipfile.ZipFile(pending) as package: assert package.testzip() is None
pending.replace(archive)
index=read(ROOT/'Builds/latest-artifacts.json')
index['integratedTrial']={key:inspection[key] for key in ('apk','sha256','bytes','package','embeddedCoreSha256')}
index['integratedTrial']['releaseChannel']='independent-full-game-trial'
index['saveManager'].update(gameSha256=inspection['sha256'])
dedicated_meta=index['windowsDedicated']
dedicated_meta.update(archive=str(archive),bytes=archive.stat().st_size,sha256=sha(archive),
    serverCoreSha256=dedicated['serverCoreSha256'],activityConfigSha256=sha(HOST/'LocalServer/data/activities.json'),
    defaultBots=0,clientContentRevision=9,windowsClient=index['windows']['client'],
    windowsClientAssemblySha256=dedicated['clientAssemblySha256'],androidClient=str(android),
    androidClientVersionCode=inspection['versionCode'],androidClientSha256=inspection['sha256'],
    androidDeviceVerified=False,publishedUtc=inspection['checkedUtc'])
dedicated_meta.pop('windowsRuntimePatch',None)
index['updatedUtc']=inspection['checkedUtc']
write(ROOT/'Builds/latest-artifacts.json',index)
write(ROOT/'Verification/login-branding-clients-publication.json',dict(passed=True,
    windows=index['windows'],android=index['integratedTrial'],dedicated=dedicated_meta,
    parserCompatibility=read(ROOT/'Verification/server-connection-latest.json'),
    logo=read(ROOT/'Verification/login-branding-native-latest.json')))
print('Windows, Android and matching zero-AI dedicated server published.',flush=True)
