"""Download, verify and atomically publish this private macOS build's unsigned IPA."""
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, HTTPRedirectHandler, build_opener, urlopen
from urllib.parse import urlparse
import argparse, datetime, hashlib, http.client, json, plistlib, shutil, subprocess, threading, time, zipfile
ROOT=Path(__file__).resolve().parents[1]
REPO='QingMo-A/bnsm-local-ios-build'
TAG='ios-build-login-branding-20261126'
NAME='BnsmLocal-iOS-unsigned.ipa'
parser=argparse.ArgumentParser();parser.add_argument('--run-id',type=int,required=True)
parser.add_argument('--tag',default=TAG);parser.add_argument('--version',default='1.99.0')
parser.add_argument('--verification-label',default='login-branding');args=parser.parse_args()
assert args.verification_label.replace('-','').isalnum()
TAG=args.tag
work=Path('C:/BnsmModernBuildCache/LoginBranding')/('iOSDownload-'+str(args.run_id));work.mkdir(exist_ok=True)
def sha(path):
    with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
def read(path):return json.loads(path.read_text('utf-8-sig'))
def write(path,value):
    pending=path.with_suffix(path.suffix+'.publishing.tmp');pending.write_text(json.dumps(value,ensure_ascii=False,indent=2),'utf-8');pending.replace(path)
read_json=lambda command:json.loads(subprocess.check_output(command,text=True,encoding='utf-8'))
status=read_json(['gh','run','view',str(args.run_id),'--repo',REPO,'--json','conclusion'])
assert status['conclusion']=='success'
subprocess.run(['gh','release','download',TAG,'--repo',REPO,'--pattern','package-report.json','--dir',str(work),'--clobber'],check=True)
proof=read(work/'package-report.json')
export=read(ROOT/'Builds/iOS-Integrated/latest.json')
assert proof['runId']==args.run_id and proof['nativeCompiled'] and not proof['signed']
assert proof['inputSha256']==export['sha256']
assert proof['embeddedCoreSha256']==export['embeddedCoreSha256']
release=read_json(['gh','release','view',TAG,'--repo',REPO,'--json','assets'])
asset=next(item for item in release['assets'] if item['name']==NAME)
class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self,req,fp,code,msg,headers,newurl):return None
token=subprocess.check_output(['gh','auth','token'],text=True).strip()
request=Request(asset['apiUrl'],headers={'Authorization':'Bearer '+token,'Accept':'application/octet-stream','User-Agent':'bnsm-build-download'})
try:
    with build_opener(NoRedirect()).open(request,timeout=20) as response:raise RuntimeError('Expected release asset redirect')
except HTTPError as error:
    if error.code!=302:raise
    url=error.headers['Location']
assert urlparse(url).scheme=='https' and urlparse(url).hostname in ('release-assets.githubusercontent.com','objects.githubusercontent.com')
total=proof['bytes'];step=4*1024*1024
pending=work/(NAME+'.part');state=work/'download-state.json'
completed=set()
if pending.exists() and pending.stat().st_size==total and state.exists() and read(state)['sha256']==proof['sha256']:
    completed=set(read(state)['completed'])
else:
    with pending.open('wb') as stream:stream.truncate(total)
lock=threading.Lock()
def transfer(start):
    cursor=start;end=min(total,start+step);failures=0
    with pending.open('r+b',buffering=0) as output:
        while cursor<end:
            before=cursor
            try:
                request=Request(url,headers={'Range':f'bytes={cursor}-{end-1}','Cache-Control':'no-cache'})
                with urlopen(request,timeout=25) as response:
                    if response.status!=206 or response.headers.get('Content-Range')!=f'bytes {cursor}-{end-1}/{total}':raise OSError('Wrong release asset range')
                    output.seek(cursor)
                    while cursor<end:
                        data=response.read1(min(256*1024,end-cursor))
                        if not data:break
                        output.write(data);cursor+=len(data)
            except (OSError,http.client.HTTPException):pass
            failures=failures+1 if before==cursor else 0
            if failures>=12:raise RuntimeError('Release asset range stalled')
            if failures:time.sleep(min(failures,2))
    with lock:
        completed.add(start)
        write(state,dict(sha256=proof['sha256'],completed=sorted(completed)))
starts=list(range(0,total,step));missing=[start for start in starts if start not in completed]
print('Downloading IPA: '+str(len(missing))+' remaining ranges',flush=True)
with ThreadPoolExecutor(max_workers=8) as pool:
    for count,future in enumerate(as_completed([pool.submit(transfer,start) for start in missing]),1):
        future.result()
        if count%16==0 or count==len(missing):print('Downloaded '+str(len(completed))+'/'+str(len(starts))+' ranges',flush=True)
assert sha(pending)==proof['sha256']
with zipfile.ZipFile(pending) as package:
    assert package.testzip() is None
    names=package.namelist()
    info_name=next(n for n in names if n.startswith('Payload/') and n.count('/')==2 and n.endswith('.app/Info.plist'))
    info=plistlib.loads(package.read(info_name))
    assert info['CFBundleShortVersionString']==args.version and info['CFBundleIdentifier']==export['bundleId']
    metadata=package.read(next(n for n in names if n.endswith('/global-metadata.dat')))
    assert b'ApplyLoginCredit' in metadata and any('QingMo复活'.encode(enc) in metadata for enc in ('utf-8','utf-16le'))
    if args.verification_label.startswith('water-note'):
        assert b'LocalWaterNoteActivity' in metadata and b'BuyWaterNotePackage' in metadata and export['waterNoteCompiled']
        if 'festival' in args.verification_label:
            assert b'LocalWaterNoteFestival' in metadata and b'LocalWaterNoteDrawRequest' in metadata and export['waterNoteFestivalCompiled']
    content=next(n for n in names if n.endswith('/embedded-server.zip'))
    with package.open(content) as stream:assert hashlib.file_digest(stream,'sha256').hexdigest()==proof['embeddedContentSha256']
destination=ROOT/'Builds/iOS-Integrated'/NAME
delivery=destination.with_suffix('.ipa.partial');shutil.copyfile(pending,delivery)
assert sha(delivery)==proof['sha256'];delivery.replace(destination)
proof.update(ipa=str(destination),deviceVerified=False,loginBrandingCompiled=True,loginLogoSha256=export['loginLogoSha256'],
             nativeBuildUrl='https://github.com/'+REPO+'/actions/runs/'+str(args.run_id))
write(destination.parent/'package-report.json',proof)
export['nativeBuild']=proof;write(destination.parent/'latest.json',export)
index=read(ROOT/'Builds/latest-artifacts.json');index['ios']['nativeBuild']=proof
index['updatedUtc']=datetime.datetime.now(datetime.timezone.utc).isoformat();write(ROOT/'Builds/latest-artifacts.json',index)
write(ROOT/('Verification/'+args.verification_label+'-ios-publication.json'),dict(passed=True,exportSha256=export['sha256'],nativeBuild=proof))
print('Verified unsigned ARM64 IPA published: '+proof['sha256'],flush=True)
