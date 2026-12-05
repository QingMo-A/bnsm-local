"""Publish the mod-gated acquisition routes with the matching authoritative cores."""
from pathlib import Path
import datetime,hashlib,json,re,subprocess,zipfile
ROOT=Path(__file__).resolve().parents[1]
HOST=ROOT/'Builds/.staging/ItemSourcesDedicated'
def read(path):return json.loads((ROOT/path).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def write(path,value):
    path=ROOT/path;pending=path.with_suffix(path.suffix+'.publishing.tmp')
    pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf8');pending.replace(path)
native=read('Verification/item-sources-native-latest.json');suite=read('Verification/item-sources-release-checks.json')
windows=read('Verification/windows-full-release.json');apk=read('Verification/android-integrated-phone/apk-inspection.json')
dedicated=read('Builds/evidence/dedicated-windows-latest.json');admin=read('Builds/evidence/dedicated-admin-latest.json')
assert native['passed'] and all(case['passed'] and case['errors']==0 and all(case['checks'].values()) for case in native['cases'].values())
assert suite['passed'] and len(suite['checks'])==11 and all(c['exitCode']==0 for c in suite['checks'])
assert windows['passed'] and windows['clientAssemblySha256']==native['clientAssemblySha256']
assert apk['passed'] and apk['versionCode']==92 and apk['itemSourceRoutesCompiled'] and sha(apk['apk'])==apk['sha256']
assert "versionName='1.104.0'" in (ROOT/'Verification/android-integrated-phone/badging.txt').read_text('utf8')
assert not read('Project/Assets/Resources/LocalContent/Profile.json')['Mods']
assert dedicated['passed'] and admin['passed'] and dedicated['startsWithZeroResidents']
assert dedicated['serverCoreSha256']==admin['serverCoreSha256']==sha(HOST/'Server/Bnsm.ServerCore.dll')
assert dedicated['clientAssemblySha256']==admin['clientAssemblySha256']==native['clientAssemblySha256']
java='I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/java.exe'
def certificate(path):
    text=subprocess.check_output([java,'-jar','C:/Android/build-tools/36.0.0/lib/apksigner.jar','verify','--print-certs',str(path)],text=True)
    return re.search(r'Signer #1 certificate SHA-256 digest: ([a-f0-9]+)',text)[1]
assert certificate(apk['apk'])==certificate(ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk')==certificate(ROOT/'Builds/Android-SaveManager/BnsmSaveManager.apk')
subprocess.run(['python','Verification/publish_embedded_trial.py','--package-only'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
archive=ROOT/'Builds/BnsmDedicatedServer-Windows-x64.zip';pending=archive.with_suffix('.zip.partial')
with zipfile.ZipFile(pending,'w',zipfile.ZIP_DEFLATED,compresslevel=3) as package:
    for path in sorted(HOST.rglob('*')):
        if path.is_file():
            assert path.name not in ('players.json','bot-world.json','admin-key.txt')
            package.write(path,'BnsmDedicatedServer-Windows-x64/'+path.relative_to(HOST).as_posix())
with zipfile.ZipFile(pending) as package:assert package.testzip() is None
pending.replace(archive)
index=read('Builds/latest-artifacts.json');android=read('Builds/Android-Integrated/latest.json')
index['windows'].update(version='1.104.0',itemSourceRoutesModGated=True,cosmeticSkins=True)
index['integratedTrial'].update(version='1.104.0',versionCode=92,itemSourceRoutesModGated=True,deviceVerified=False)
index['windowsDedicated'].update(archive=str(archive),bytes=archive.stat().st_size,sha256=sha(archive),serverCoreSha256=dedicated['serverCoreSha256'],clientContentRevision=13,
    windowsClient=index['windows']['client'],windowsClientAssemblySha256=native['clientAssemblySha256'],androidClient=android['apk'],androidClientVersionCode=92,androidClientSha256=android['sha256'],
    defaultBots=0,publishedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
deferred=dict(version='1.104.0',feature='mod-gated item-source routes and boss-shop catalogue fix',userDeferred=True,xcodeExported=False,nativeCompiled=False,reason='iOS native update deferred by user; prior GitHub runner billing block')
ios=read('Builds/iOS-Integrated/latest.json');ios['clientUpdateDeferred']=deferred;index['ios']['clientUpdateDeferred']=deferred
write('Builds/latest-artifacts.json',index);write('Builds/iOS-Integrated/latest.json',ios)
mod=ROOT/'Builds/Mods/大佬商店+调试台.zip'
with zipfile.ZipFile(mod) as package:
    manifest=json.loads(package.read('manifest.json'))
    assert manifest['Id']=='qingmo.local-tools' and manifest['Version']==1 and manifest['Patches']==[]
write('Builds/Mods/local-tools-latest.json',dict(passed=True,id=manifest['Id'],version=1,package=str(mod),sha256=sha(mod),minimumClientForItemSourceRoutes='1.104.0',alreadyEnabledNeedsReimport=False,publicDefaultEnabled=False))
artifacts={}
for name,path,want in [('windows',index['windows']['archive'],index['windows']['archiveSha256']),('android',android['apk'],android['sha256']),('dedicated',archive,sha(archive)),('mod',mod,sha(mod))]:
    assert sha(path)==want;artifacts[name]=dict(path=str(path),sha256=want,bytes=Path(path).stat().st_size)
report=dict(passed=True,version='1.104.0',rulesRevision=13,artifacts=artifacts,clientAssemblySha256=native['clientAssemblySha256'],serverCoreSha256=native['serverCoreSha256'],
    nativeChecks={k:len(v['checks']) for k,v in native['cases'].items()},nativeEvidence=native['evidence'],modDefaultEnabled=False,cachedSourcesUnchanged=True,exactItemNavigation=True,
    mobileDeviceVerified=False,iosDeferred=deferred,utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
write('Verification/item-sources-release-latest.json',report)
print('Item-source routes 1.104.0 published; existing tools mod enables them, public profile unchanged.',flush=True)
