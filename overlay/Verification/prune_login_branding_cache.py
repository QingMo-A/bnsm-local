"""Prune only this task's verified generated cache, retaining sources and evidence."""
from pathlib import Path
import argparse, hashlib, json, shutil, sys
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT))
from artifact_retention import build_cache_root,validate_target
parser=argparse.ArgumentParser();parser.add_argument('--apply',action='store_true');args=parser.parse_args()
def read(path):return json.loads(path.read_text('utf-8-sig'))
def sha(path):
    with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
clients=read(ROOT/'Verification/login-branding-clients-publication.json')
ios=read(ROOT/'Verification/login-branding-ios-publication.json')
assert clients['passed'] and ios['passed']
assert sha(Path(clients['windows']['archive']))==clients['windows']['archiveSha256']
assert sha(Path(clients['android']['apk']))==clients['android']['sha256']
assert sha(Path(clients['dedicated']['archive']))==clients['dedicated']['sha256']
assert sha(Path(ios['nativeBuild']['ipa']))==ios['nativeBuild']['sha256']
cache=build_cache_root();task=cache/'LoginBranding'
targets=[task/name for name in ('dotnet','Dedicated','DedicatedFinal','AndroidIncrementalCache')]
targets += list(task.glob('dedicated-build-*'))
targets += [task/('iOSDownload-'+str(ios['nativeBuild']['runId'])),cache/'iOS-GitHub/Xcode']
checked=[]
for target in targets:
    if target.exists():checked.append(validate_target(target,cache))
total=0
for target in checked:
    size=sum(path.stat().st_size for path in target.rglob('*') if path.is_file())
    total+=size;print(('DELETE ' if args.apply else 'PLAN ')+str(target)+' '+str(round(size/1024**3,2))+' GiB',flush=True)
    if args.apply:shutil.rmtree(validate_target(target,cache))
report=dict(applied=args.apply,bytesRemoved=total if args.apply else 0,targets=list(map(str,checked)),
            sourceFilesRemoved=False,playerSavesRemoved=False,canonicalArtifactsVerified=True,logsRetained=True)
(ROOT/'Verification/login-branding-cache-cleanup.json').write_text(json.dumps(report,indent=2),'utf-8')
