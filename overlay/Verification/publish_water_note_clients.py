"""Publish the verified integrated APK and zero-AI dedicated server without saves."""
from pathlib import Path
import datetime,hashlib,json,re,shutil,subprocess,zipfile

ROOT=Path(__file__).resolve().parents[1]
HOST=ROOT/'Builds/.staging/WaterNoteFestivalDedicated'
def sha(path):
    with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def read(path):return json.loads(path.read_text('utf-8-sig'))
def write(path,value):
    pending=path.with_suffix(path.suffix+'.publishing.tmp');pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf-8');pending.replace(path)
def signer(path):
    output=subprocess.check_output(['C:/Android/build-tools/36.0.0/apksigner.bat','verify','--print-certs',str(path)],text=True)
    return re.search(r'Signer #1 certificate SHA-256 digest: ([a-f0-9]+)',output)[1]

inspection=read(ROOT/'Verification/android-integrated-phone/apk-inspection.json')
candidate=Path(inspection['apk']);android=ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk'
manager=ROOT/'Builds/Android-SaveManager/BnsmSaveManager.apk'
assert inspection['passed'] and inspection['waterNoteFestivalCompiled'] and inspection['versionCode']>=89
assert sha(candidate)==inspection['sha256'] and signer(candidate)==signer(android)==signer(manager)
native=read(ROOT/'Verification/water-note-native-latest.json')
assert native['passed'] and native['persistedFestivalVerified'] and native['errors']==0
dedicated=read(ROOT/'Builds/evidence/dedicated-windows-latest.json');admin=read(ROOT/'Builds/evidence/dedicated-admin-latest.json')
assert dedicated['passed'] and admin['passed'] and dedicated['startsWithZeroResidents']
assert dedicated['serverCoreSha256']==admin['serverCoreSha256']==sha(HOST/'Server/Bnsm.ServerCore.dll')
assert dedicated['clientAssemblySha256']==admin['clientAssemblySha256']==native['clientAssemblySha256']
for target in ('desktop','embedded'):
    proof=read(ROOT/('Verification/water-note-festival-'+target+'-latest.json'))
    assert proof['passed'] and len(proof['checks'])>=40
    assert proof['coreSha256']==(native['serverCoreSha256'] if target=='desktop' else inspection['embeddedCoreSha256'])
archive=ROOT/'Builds/BnsmDedicatedServer-Windows-x64.zip';pending=archive.with_suffix('.zip.partial')
with zipfile.ZipFile(pending,'w',zipfile.ZIP_DEFLATED,compresslevel=3) as package:
    for path in sorted(HOST.rglob('*')):
        if path.is_file():
            assert path.name not in ('players.json','bot-world.json','admin-key.txt')
            package.write(path,'BnsmDedicatedServer-Windows-x64/'+path.relative_to(HOST).as_posix())
with zipfile.ZipFile(pending) as package:assert package.testzip() is None
pending.replace(archive)
pending=android.with_suffix('.apk.partial');shutil.copyfile(candidate,pending);assert sha(pending)==inspection['sha256'];pending.replace(android)
now=datetime.datetime.now(datetime.timezone.utc).isoformat()
inspection.update(apk=str(android),checkedUtc=now);write(android.parent/'latest.json',inspection)
manager_meta=read(manager.parent/'latest.json');manager_meta.update(gameSha256=inspection['sha256'],embeddedCoreSha256=inspection['embeddedCoreSha256']);write(manager.parent/'latest.json',manager_meta)
index=read(ROOT/'Builds/latest-artifacts.json')
index['integratedTrial']={key:inspection[key] for key in ('apk','sha256','bytes','package','embeddedCoreSha256')}
index['integratedTrial'].update(releaseChannel='independent-full-game-trial',version='1.101.0',versionCode=inspection['versionCode'])
index['saveManager'].update(gameSha256=inspection['sha256'])
meta=index['windowsDedicated'];meta.update(archive=str(archive),bytes=archive.stat().st_size,sha256=sha(archive),
    serverCoreSha256=dedicated['serverCoreSha256'],activityConfigSha256=sha(HOST/'LocalServer/data/activities.json'),defaultBots=0,clientContentRevision=11,
    windowsClient=index['windows']['client'],windowsClientAssemblySha256=dedicated['clientAssemblySha256'],
    androidClient=str(android),androidClientVersionCode=inspection['versionCode'],androidClientSha256=inspection['sha256'],androidDeviceVerified=False,publishedUtc=now)
meta.pop('windowsRuntimePatch',None);index['updatedUtc']=now;write(ROOT/'Builds/latest-artifacts.json',index)
write(ROOT/'Verification/water-note-clients-publication.json',dict(passed=True,version='1.101.0',android=index['integratedTrial'],dedicated=meta,native=native))
print('Verified Android integrated APK and dedicated zero-AI server published.')
