"""Publish the validated client UI update; retain servers, mods and private saves."""
from pathlib import Path
import datetime, hashlib, json, re, subprocess
ROOT=Path(__file__).resolve().parents[1]
def read(path):return json.loads((ROOT/path).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def write(path,value):
    path=ROOT/path
    temporary=path.with_suffix(path.suffix+'.publishing.tmp')
    temporary.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf-8');temporary.replace(path)
native=read('Verification/equipment-overview-native-latest.json')
suite=read('Verification/equipment-overview-release-checks.json')
windows=read('Verification/windows-full-release.json')
inspection=read('Verification/android-integrated-phone/apk-inspection.json')
assert native['passed'] and native['serverReadOnly'] and native['errors']==0 and all(native['checks'].values())
assert suite['passed'] and len(suite['checks'])==8 and all(c['exitCode']==0 for c in suite['checks'])
assert windows['passed'] and windows['clientAssemblySha256']==native['clientAssemblySha256']
assert inspection['passed'] and inspection['versionCode']==90 and inspection['equipmentOverviewCompiled']
assert sha(inspection['apk'])==inspection['sha256']
assert "versionName='1.102.0'" in (ROOT/'Verification/android-integrated-phone/badging.txt').read_text('utf-8')
profile=read('Project/Assets/Resources/LocalContent/Profile.json')
assert not profile.get('Mods')
java='I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/java.exe'
def certificate(path):
    text=subprocess.check_output([java,'-jar','C:/Android/build-tools/36.0.0/lib/apksigner.jar','verify','--print-certs',str(path)],text=True)
    return re.search(r'Signer #1 certificate SHA-256 digest: ([a-f0-9]+)',text)[1]
candidate=Path(inspection['apk'])
assert certificate(candidate)==certificate(ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk')==certificate(ROOT/'Builds/Android-SaveManager/BnsmSaveManager.apk')
subprocess.run(['python','Verification/publish_embedded_trial.py','--package-only'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
index=read('Builds/latest-artifacts.json')
android=read('Builds/Android-Integrated/latest.json')
index['windows'].update(version='1.102.0',equipmentOverview=True)
index['integratedTrial'].update(version='1.102.0',versionCode=90,equipmentOverviewCompiled=True,deviceVerified=False)
deferred=dict(version='1.102.0',feature='equipment and gem slot overview',userDeferred=True,xcodeExported=False,nativeCompiled=False,reason='iOS delivery deferred by user; previous GitHub runner billing block remains unresolved')
index['ios']['clientUpdateDeferred']=deferred
write('Builds/latest-artifacts.json',index)
ios=read('Builds/iOS-Integrated/latest.json');ios['clientUpdateDeferred']=deferred;write('Builds/iOS-Integrated/latest.json',ios)
artifacts={}
for name,path,want in [('windows',index['windows']['archive'],index['windows']['archiveSha256']),('android',android['apk'],android['sha256'])]:
    assert sha(path)==want
    artifacts[name]=dict(path=path,sha256=want,bytes=Path(path).stat().st_size)
report=dict(passed=True,version='1.102.0',artifacts=artifacts,nativeChecks=len(native['checks']),nativeErrors=0,
    nativeEvidence=native['evidence'],clientAssemblySha256=native['clientAssemblySha256'],readOnly=True,
    windowsSuite=suite,androidVersionCode=90,androidCoreUnchanged=android['embeddedCoreSha256']=='02e1399874cb7a4bb34a1c14b80889830f5a309ef993b99f6ad7d609b19aa39d',
    serverRulesRevision=11,mobileDeviceVerified=False,iosDeferred=deferred,
    utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
assert report['androidCoreUnchanged']
write('Verification/equipment-overview-release-latest.json',report)
print('Equipment overview 1.102.0 Windows and Android published; iOS remains deferred.',flush=True)
