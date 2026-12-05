"""Run required native release gates sequentially (the player is single-instance)."""
from pathlib import Path
import hashlib, json, subprocess, sys, time
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('C:/BnsmModernBuildCache/LoginBranding')
game=ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest'
with (game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll').open('rb') as stream:
    expected=hashlib.file_digest(stream,'sha256').hexdigest()
deadline=time.monotonic()+240
while True:
    ready=json.loads((ROOT/'Verification/server-connection-latest.json').read_text())
    if ready.get('passed') and ready.get('clientAssemblySha256')==expected: break
    if time.monotonic()>deadline: raise RuntimeError('Current login/connection probe did not pass')
    time.sleep(1)
phases=[
 ('tools',[sys.executable,'Verification/verify_local_tools.py']),
 ('pages',[sys.executable,'Verification/verify_windows_full_native.py']),
 ('wardrobe',[sys.executable,'Verification/verify_helper_costume_native.py']),
 ('launcher',[sys.executable,'Verification/verify_windows_launcher_latest.py']),
 ('birch',[sys.executable,'Verification/launch_chapter53_preview.py','--public','--verify','--build',str(game)]),
 ('maknae',[sys.executable,'Verification/launch_chapter53_preview.py','--public','--verify','--maknae','--mobile-layout','--build',str(game)])]
for name,command in phases:
    print('Starting '+name,flush=True)
    with (OUT/('native-final-'+name+'.log')).open('wb') as log:
        result=subprocess.run(command,cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,timeout=1000)
    print(name+': '+str(result.returncode),flush=True)
    if result.returncode: raise SystemExit(result.returncode)
print('All current native gates passed',flush=True)
