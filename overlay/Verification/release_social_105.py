"""Publish the validated social-repair clients and the independent Windows host."""
from pathlib import Path
import datetime, hashlib, json, subprocess, sys, zipfile

ROOT=Path(__file__).resolve().parents[1]
STAGE=ROOT/'Builds/.staging/SocialDedicated105'
LOGS=ROOT/'Verification/social-release'
VERSION='1.105.0'

def read(name):return json.loads((ROOT/name).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def write(name,value):
    path=ROOT/name;pending=path.with_suffix(path.suffix+'.publishing.tmp')
    pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf8');pending.replace(path)
def run(name,args):
    with (LOGS/(name+'.log')).open('wb') as log:
        result=subprocess.run([sys.executable,*map(str,args)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    print(name,result.returncode,flush=True)
    assert result.returncode==0,LOGS/(name+'.log')

def main():
    native=read('Verification/social-release-native-latest.json')
    assert native['passed'] and set(native['cases'])=={'social','capacity','tower','mod'}
    checks=read('Verification/social-release/native-checks.json')
    assert checks['passed'] and all(c['exitCode']==0 for c in checks['checks'])
    assert read('Verification/social-release-android-gradle.json')['success']
    apk=ROOT/'Builds/.staging/SocialAndroid105/GradleExport/launcher/build/outputs/apk/release/launcher-release.apk'
    run('apk-inspection',['Verification/verify_embedded_apk.py','--apk',apk,'--require-social-repair','--require-item-sources','--require-cosmetic-skins','--require-equipment-overview','--require-water-note','--require-branding','--require-content-handshake'])
    android=read('Verification/android-integrated-phone/apk-inspection.json')
    assert android['versionCode']==93 and "versionName='1.105.0'" in (ROOT/'Verification/android-integrated-phone/badging.txt').read_text('utf8')
    run('android-publication',['Verification/publish_embedded_trial.py','--package-only'])
    player=ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal.exe'
    run('dedicated-native',['Verification/verify_dedicated_windows.py',STAGE,'--player',player])
    run('dedicated-admin',['Verification/verify_dedicated_admin.py',STAGE,'--player',player])
    run('windows-publication',['publish_windows_release.py','--require-social-repair','--require-item-sources','--require-cosmetic-skins','--require-skin-shop','--require-equipment-overview','--require-viewport','--require-native-cards','--require-document','--require-water-note','--require-water-note-festival','--require-content-handshake','--require-server-connection','--require-guild-bots','--require-guild-battle','--require-public-stories','--require-competitive','--require-battle-lifecycle','--use-integrated-android-pvp-proof'])
    dedicated=read('Builds/evidence/dedicated-windows-latest.json');admin=read('Builds/evidence/dedicated-admin-latest.json')
    assert dedicated['passed'] and admin['passed'] and dedicated['startsWithZeroResidents']
    assert dedicated['serverCoreSha256']==admin['serverCoreSha256']==sha(STAGE/'Server/Bnsm.ServerCore.dll')
    assert dedicated['clientAssemblySha256']==admin['clientAssemblySha256']==native['clientAssemblySha256']
    assert not read('Project/Assets/Resources/LocalContent/Profile.json')['Mods']
    archive=ROOT/'Builds/BnsmDedicatedServer-Windows-x64.zip';pending=archive.with_suffix('.zip.partial')
    with zipfile.ZipFile(pending,'w',zipfile.ZIP_DEFLATED,compresslevel=3) as package:
        for path in sorted(STAGE.rglob('*')):
            if path.is_file():
                assert path.name not in ('players.json','bot-world.json','admin-key.txt','workspace.json')
                package.write(path,'BnsmDedicatedServer-Windows-x64/'+path.relative_to(STAGE).as_posix())
    with zipfile.ZipFile(pending) as package:assert package.testzip() is None
    pending.replace(archive)
    index=read('Builds/latest-artifacts.json');android=read('Builds/Android-Integrated/latest.json')
    index['windows']['version']=VERSION
    index['integratedTrial'].update(version=VERSION,versionCode=93)
    android['version']=VERSION;write('Builds/Android-Integrated/latest.json',android)
    index['windowsDedicated'].update(version=VERSION,archive=str(archive),bytes=archive.stat().st_size,sha256=sha(archive),
        serverCoreSha256=dedicated['serverCoreSha256'],clientContentRevision=15,
        windowsClient=index['windows']['client'],windowsClientAssemblySha256=native['clientAssemblySha256'],
        androidClient=android['apk'],androidClientVersionCode=93,androidClientSha256=android['sha256'],
        defaultBots=0,pvpBots=False,publishedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
    write('Builds/latest-artifacts.json',index)
    artifacts={}
    for name,path,want in [('windows',index['windows']['archive'],index['windows']['archiveSha256']),
                           ('android',android['apk'],android['sha256']),('dedicated',archive,sha(archive))]:
        assert sha(path)==want
        artifacts[name]=dict(path=str(path),sha256=want,bytes=Path(path).stat().st_size)
    write('Verification/social-release-publication.json',dict(passed=True,version=VERSION,rulesRevision=15,artifacts=artifacts,
        clientAssemblySha256=native['clientAssemblySha256'],serverCoreSha256=native['serverCoreSha256'],
        mobileDeviceVerified=False,normalSaveUsed=False,defaultDedicatedBots=0))
    print('Windows, Android and independent Windows host published: '+VERSION,flush=True)

if __name__=='__main__':main()
