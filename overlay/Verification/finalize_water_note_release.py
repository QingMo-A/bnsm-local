"""Bind the completed cross-platform festival release to verified artifacts."""
from pathlib import Path
import argparse,datetime,hashlib,json
ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser();parser.add_argument('--defer-ios',action='store_true');args=parser.parse_args()
def read(name):return json.loads((ROOT/name).read_text('utf-8-sig'))
def sha(path):
    with Path(path).open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
index=read('Builds/latest-artifacts.json');native=read('Verification/water-note-native-latest.json')
android=read('Builds/Android-Integrated/latest.json')
ios=read('Builds/iOS-Integrated/latest.json') if args.defer_ios else read('Verification/water-note-festival-ios-publication.json')
assert native['passed'] and native['errors']==0 and native['persistedFestivalVerified']
assert android['passed'] and android['waterNoteFestivalCompiled'] and android['versionCode']==89
if args.defer_ios:
    assert ios['unityExported'] and ios['il2cppGenerated'] and ios['waterNoteFestivalCompiled'] and not ios['nativeCompiled']
    assert ios['embeddedCoreSha256']==android['embeddedCoreSha256']
    annotations=read('Verification/water-note-festival-ios-ci-annotations.json')
    assert any('payments have failed' in a['message'] or 'spending limit' in a['message'] for a in annotations)
else:
    assert ios['passed'] and ios['nativeBuild']['nativeCompiled'] and not ios['nativeBuild']['signed']
    assert ios['nativeBuild']['embeddedCoreSha256']==android['embeddedCoreSha256']
assert native['clientAssemblySha256']==index['windows']['clientAssemblySha256']==index['windowsDedicated']['windowsClientAssemblySha256']
assert native['serverCoreSha256']==index['windows']['serverCoreSha256']
assert index['windowsDedicated']['defaultBots']==0 and index['windowsDedicated']['clientContentRevision']==11
artifacts={}
for name,path,want in [
    ('windows',index['windows']['archive'],index['windows']['archiveSha256']),
    ('android',android['apk'],android['sha256']),
    ('iosXcode' if args.defer_ios else 'ios',ios['package'] if args.defer_ios else ios['nativeBuild']['ipa'],ios['sha256'] if args.defer_ios else ios['nativeBuild']['sha256']),
    ('dedicated',index['windowsDedicated']['archive'],index['windowsDedicated']['sha256'])]:
    assert sha(path)==want,name
    artifacts[name]=dict(path=path,sha256=want,bytes=Path(path).stat().st_size)
checks={}
for target in ('desktop','embedded'):
    daily=read('Verification/water-note-protocol-'+target+'-latest.json')
    festival=read('Verification/water-note-festival-'+target+'-latest.json')
    assert daily['passed'] and festival['passed'] and len(daily['checks'])>=28 and len(festival['checks'])>=40
    assert daily['coreSha256']==festival['coreSha256']==(native['serverCoreSha256'] if target=='desktop' else android['embeddedCoreSha256'])
    checks[target]=dict(daily=len(daily['checks']),festival=len(festival['checks']),coreSha256=festival['coreSha256'])
report=dict(passed=True,version='1.101.0',rulesRevision=11,artifacts=artifacts,checks=checks,
    nativeChecks=len(native['checks']),nativeErrors=0,evidence=native['evidence'],
    dailyReset='Beijing 04:00',poolRotation='Monday Beijing 04:00',monthlyReset='1st day Beijing 04:00',
    baseSpendingTiers=13,snowflakeTrades=20,trophyTrades=14,vipBonusTableVerified=False,
    iosRunId=46132612120 if args.defer_ios else ios['nativeBuild']['runId'],iosDeferred=args.defer_ios,iosNativeCompiled=not args.defer_ios,iosSigned=False,mobileDeviceVerified=False,
    utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
(ROOT/'Verification/water-note-release-latest.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf-8')
if args.defer_ios:
    previous=read('Verification/water-note-ios-publication.json')['nativeBuild']
    previous.update(version='1.100.0',matchesCurrentExport=False)
    pending=dict(version='1.101.0',runId=46132612120,status='billing-blocked',userDeferred=True,
        url='https://github.com/QingMo-A/bnsm-local-ios-build/actions/runs/46132612120',reason=annotations[0]['message'])
    for value,path in [(ios,ROOT/'Builds/iOS-Integrated/latest.json'),(index['ios'],ROOT/'Builds/latest-artifacts.json')]:
        value['lastSuccessfulNativeBuild']=previous;value['nativeBuildPending']=pending
        output=ios if path.name=='latest.json' else index
        path.write_text(json.dumps(output,ensure_ascii=False,indent=2),'utf-8')
    (ROOT/'Verification/water-note-festival-ios-blocked.json').write_text(json.dumps(pending,ensure_ascii=False,indent=2),'utf-8')
print('Verified 1.101.0 Windows/Android/server packages; iOS native compilation deferred by user.' if args.defer_ios else 'Cross-platform water-note festival 1.101.0 artifacts verified.')
