"""Bind the current release without treating an Xcode export as an installable IPA."""
from pathlib import Path
import datetime,hashlib,json

ROOT=Path(__file__).resolve().parents[1]
def read(path):return json.loads((ROOT/path).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def write(path,value):
    target=ROOT/path;pending=target.with_suffix(target.suffix+'.publishing.tmp')
    pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf8');pending.replace(target)

publication=read('Verification/social-release-publication.json')
native=read('Verification/social-release-native-latest.json')
assert publication['passed'] and publication['version']=='1.105.0' and publication['rulesRevision']==15
assert native['passed'] and all(c['passed'] and not c['productionSaveUsed'] and c['errors']==0 for c in native['cases'].values())
index=read('Builds/latest-artifacts.json');android=read('Builds/Android-Integrated/latest.json')
ios=read('Builds/iOS-Integrated/latest.json');ubuntu=read('Verification/ubuntu-release-latest.json')
assert index['windows']['version']==android['version']==ios['version']==ubuntu['version']=='1.105.0'
assert android['versionCode']==93 and android['socialRepairCompiled'] and android['embeddedCoreSha256']==ios['embeddedCoreSha256']
assert ios['socialRepairCompiled'] and ios['unityExported'] and ios['il2cppGenerated'] and not ios['nativeCompiled'] and not ios['signed']
assert ubuntu['passed'] and index['ubuntuDedicated']['clientContentRevision']==15
assert index['windowsDedicated']['clientContentRevision']==15 and index['windowsDedicated']['defaultBots']==index['ubuntuDedicated']['defaultBots']==0
assert index['windows']['clientAssemblySha256']==publication['clientAssemblySha256']==native['clientAssemblySha256']
assert not read('Project/Assets/Resources/LocalContent/Profile.json')['Mods']
assert (ROOT/'Project/Assets/Resources/LocalModels/QinYijue').is_dir() and not (ROOT/'Project/Assets/BuildExcluded/QinYijue').exists()
artifacts=dict(publication['artifacts'])
artifacts['ubuntu']=dict(path=index['ubuntuDedicated']['archive'],sha256=index['ubuntuDedicated']['sha256'])
artifacts['iosXcode']=dict(path=ios['package'],sha256=ios['sha256'])
for entry in artifacts.values():
    assert sha(entry['path'])==entry['sha256']
    entry['bytes']=Path(entry['path']).stat().st_size
previous=read('Verification/water-note-ios-publication.json')['nativeBuild']
previous.update(version='1.100.0',matchesCurrentExport=False)
pending=dict(version='1.105.0',userDeferred=True,status='deferred',nativeCompiled=False,
             reason='Native iOS compilation deferred by user after the prior GitHub runner billing block; current Xcode export is ready.')
ios.update(lastSuccessfulNativeBuild=previous,nativeBuildPending=pending)
index['ios'].update(version='1.105.0',embeddedCoreSha256=ios['embeddedCoreSha256'],socialRepairCompiled=True,
                    lastSuccessfulNativeBuild=previous,nativeBuildPending=pending)
write('Builds/iOS-Integrated/latest.json',ios);write('Builds/latest-artifacts.json',index)
report=dict(publication,passed=True,artifacts=artifacts,
            nativeChecks={k:len(v['checks']) for k,v in native['cases'].items()},
            nativeEvidence={k:v.get('evidence',v.get('folder')) for k,v in native['cases'].items()},
            iosNativeCompiled=False,iosSigned=False,iosDeferred=True,mobileDeviceVerified=False,
            publicModsEnabled=False,reviewModelShipped=False,sourceReviewAssetsRetained=True,
            verificationNotes=native.get('previousFailedAttempts',[]),
            linuxTestFixture=dict(softwareEmulation=True,bootTimerWorkaround='no_timer_check',hostOsModified=False),
            utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
write('Verification/social-release-latest.json',report)
print('1.105.0 release hashes and native evidence verified; iOS delivery is an Xcode project.',flush=True)
