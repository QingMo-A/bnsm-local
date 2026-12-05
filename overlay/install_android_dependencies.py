from pathlib import Path
import json,base64,xml.etree.ElementTree as ET,zipfile,shutil,concurrent.futures
from fetch_android_tools import fetch
root=Path(__file__).resolve().parent
android=Path('I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Data/PlaybackEngines/AndroidPlayer')
sdk=android/'SDK'
repo=ET.fromstring((root/'Verification/google-sdk-repository.xml').read_bytes())
wanted={'ndk;27.2.12479018':('android-ndk-r27c',android/'NDK'),'cmdline-tools;16.0':('cmdline-tools',sdk/'cmdline-tools/16.0'),'cmake;3.22.1':('cmake',sdk/'cmake/3.22.1')}
records=[]
def install(p):
 name=p.get('path');prefix,dest=wanted[name]
 a=next(a for a in p.findall('./archives/archive') if a.findtext('host-os')=='windows')
 complete=a.find('complete');url='https://dl.google.com/android/repository/'+complete.findtext('url');checksum=complete.find('checksum')
 item={'url':url,'downloadSize':{'value':int(complete.findtext('size'))},'integrity':checksum.get('type')+'-'+base64.b64encode(bytes.fromhex(checksum.text)).decode()}
 fetch(item,root/'Installers',8)
 archive=root/'Installers'/url.rsplit('/',1)[1]
 assert dest.resolve().is_relative_to(android.resolve())
 if (dest/'bin').exists() or (dest/'toolchains').exists():raise RuntimeError('Existing tool directory: '+str(dest))
 with zipfile.ZipFile(archive) as z:
  if z.testzip():raise RuntimeError('CRC failure')
  for member in z.infolist():
   parts=Path(member.filename).parts
   if not parts or parts[0]!=prefix:continue
   target=dest.joinpath(*parts[1:])
   if not target.resolve().is_relative_to(dest.resolve()):raise RuntimeError('Unsafe archive path')
   if member.is_dir():target.mkdir(parents=True,exist_ok=True)
   else:
    target.parent.mkdir(parents=True,exist_ok=True)
    with z.open(member) as a,target.open('wb') as b:shutil.copyfileobj(a,b)
 rec={'package':name,'source':url,'checksumType':checksum.get('type'),'checksum':checksum.text,'destination':str(dest)}
 print('INSTALLED '+name,flush=True);return rec
packages=[p for p in repo.findall('remotePackage') if p.get('path') in wanted]
assert len(packages)==3
with concurrent.futures.ThreadPoolExecutor(3) as pool:
 for record in pool.map(install,packages):records.append(record)
for path in ['build-tools/36.0.0','platform-tools','platforms/android-36']:
 source=Path('C:/Android')/path;target=sdk/path
 assert source.exists() and target.resolve().is_relative_to(sdk.resolve())
 if not target.exists():shutil.copytree(source,target)
report={'success':True,'packages':records,'sdkReusedFromExistingInstallation':['build-tools/36.0.0','platform-tools','platforms/android-36'],'jdkInstalled':(android/'OpenJDK/bin/java.exe').exists()}
(root/'Verification/android-dependencies.json').write_text(json.dumps(report,indent=2),encoding='utf8');print(json.dumps(report,indent=2),flush=True)
