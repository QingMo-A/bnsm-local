"""Publish the validated native skin, paired clients/host and old-overlay recovery."""
from pathlib import Path
import datetime,hashlib,json,re,shutil,subprocess,zipfile
ROOT=Path(__file__).resolve().parents[1]
HOST=ROOT/'Builds/.staging/CosmeticSkinDedicated'
def read(path):return json.loads((ROOT/path).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def write(path,value):
    path=ROOT/path;pending=path.with_suffix(path.suffix+'.publishing.tmp')
    pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf-8');pending.replace(path)
native=read('Verification/cosmetic-skin-native-latest.json');suite=read('Verification/cosmetic-skin-release-checks.json')
windows=read('Verification/windows-full-release.json');inspection=read('Verification/android-integrated-phone/apk-inspection.json')
dedicated=read('Builds/evidence/dedicated-windows-latest.json');admin=read('Builds/evidence/dedicated-admin-latest.json')
assert native['passed'] and native['errors']==0 and native['persistedPurchaseAndOriginal'] and all(native['checks'].values())
assert suite['passed'] and len(suite['checks'])==11 and all(c['exitCode']==0 for c in suite['checks'])
assert windows['passed'] and windows['clientAssemblySha256']==native['clientAssemblySha256']
assert inspection['passed'] and inspection['versionCode']==91 and inspection['cosmeticSkinCompiled']
assert sha(inspection['apk'])==inspection['sha256']
assert "versionName='1.103.0'" in (ROOT/'Verification/android-integrated-phone/badging.txt').read_text('utf-8')
assert not read('Project/Assets/Resources/LocalContent/Profile.json').get('Mods')
assert dedicated['passed'] and admin['passed'] and dedicated['startsWithZeroResidents']
assert dedicated['serverCoreSha256']==admin['serverCoreSha256']==sha(HOST/'Server/Bnsm.ServerCore.dll')
assert dedicated['clientAssemblySha256']==admin['clientAssemblySha256']==native['clientAssemblySha256']
java='I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/java.exe'
def certificate(path):
    text=subprocess.check_output([java,'-jar','C:/Android/build-tools/36.0.0/lib/apksigner.jar','verify','--print-certs',str(path)],text=True)
    return re.search(r'Signer #1 certificate SHA-256 digest: ([a-f0-9]+)',text)[1]
assert certificate(inspection['apk'])==certificate(ROOT/'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk')==certificate(ROOT/'Builds/Android-SaveManager/BnsmSaveManager.apk')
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
index['windows'].update(version='1.103.0',cosmeticSkins=True)
index['integratedTrial'].update(version='1.103.0',versionCode=91,cosmeticSkinCompiled=True,deviceVerified=False)
index['windowsDedicated'].update(archive=str(archive),bytes=archive.stat().st_size,sha256=sha(archive),serverCoreSha256=dedicated['serverCoreSha256'],clientContentRevision=12,publishedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
    windowsClient=index['windows']['client'],windowsClientAssemblySha256=native['clientAssemblySha256'],androidClient=android['apk'],androidClientVersionCode=91,androidClientSha256=android['sha256'],defaultBots=0)
index['windowsDedicated'].pop('windowsRuntimePatch',None)
deferred=dict(version='1.103.0',feature='native purchasable SS Pizidao maid illustration skin',userDeferred=True,nativeCompiled=False,reason='iOS native compilation deferred; GitHub runner billing block')
ios=read('Builds/iOS-Integrated/latest.json');deferred['xcodeExported']=ios.get('version')=='1.103.0'
index['ios']['clientUpdateDeferred']=deferred;ios['clientUpdateDeferred']=deferred
write('Builds/latest-artifacts.json',index);write('Builds/iOS-Integrated/latest.json',ios)
old=read('Builds/Mods/pizidao-maid-latest.json')
recovery=ROOT/'Builds/Mods/痞子盗-恢复原皮-v2.zip'
with zipfile.ZipFile(recovery) as package:
    manifest=json.loads(package.read('manifest.json'));rules=json.loads(package.read('rules.json'))
    assert manifest['Id']=='qingmo.pizidao-maid' and manifest['Version']==2 and not rules['Rows'] and not rules['Portraits']
if old.get('version')==1:
    retired=Path(old['package']).resolve();base=(ROOT/'Builds/Mods').resolve()
    assert retired.is_relative_to(base) and retired.parent==base and retired!=recovery.resolve()
    if retired.exists():
        assert sha(retired)==old['sha256'];retired.unlink()
write('Builds/Mods/pizidao-maid-latest.json',dict(passed=True,id=manifest['Id'],version=2,package=str(recovery),bytes=recovery.stat().st_size,sha256=sha(recovery),
    purpose='Remove retired v1 portrait replacement; the actual purchasable skin is in game 1.103.0+',nativeSkinId=1900060002,priceDiamonds=2400,originalModelRetained=True,publicProfileChanged=False))
artifacts={}
for name,path,want in [('windows',index['windows']['archive'],index['windows']['archiveSha256']),('android',android['apk'],android['sha256']),('dedicated',archive,sha(archive)),('recovery',recovery,sha(recovery))]:
    assert sha(path)==want;artifacts[name]=dict(path=str(path),sha256=want,bytes=Path(path).stat().st_size)
report=dict(passed=True,version='1.103.0',rulesRevision=12,artifacts=artifacts,nativeChecks=len(native['checks']),nativeErrors=0,nativeEvidence=native['evidence'],
    clientAssemblySha256=native['clientAssemblySha256'],sourceArtSha256=native['sourceArtSha256'],skinId=1900060002,ancestor=50301,priceDiamonds=2400,
    originalAppearancePreserved=True,originalModelRetained=True,windowsSuite=suite,androidVersionCode=91,mobileDeviceVerified=False,iosDeferred=deferred,
    utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
write('Verification/cosmetic-skin-release-latest.json',report)
print('Native purchasable SS clown maid skin 1.103.0 published; original portrait preserved.',flush=True)
