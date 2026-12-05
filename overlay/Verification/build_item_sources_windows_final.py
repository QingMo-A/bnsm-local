"""Refresh player data/version after Android finishes using the shared editor."""
from pathlib import Path
import subprocess,time,hashlib
ROOT=Path(__file__).resolve().parents[1]
log=ROOT/'Verification/item-sources-android-build.log';deadline=time.monotonic()+1200
while not log.exists() or 'Application will terminate with return code' not in log.read_text('utf8',errors='replace'):
    if time.monotonic()>deadline:raise RuntimeError('Android export did not finish')
    time.sleep(2)
assert 'return code 0' in log.read_text('utf8',errors='replace')
assembly=ROOT/'Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest/BnsmLocal_Data/Managed/Assembly-CSharp.dll'
before=hashlib.sha256(assembly.read_bytes()).hexdigest()
subprocess.run(['I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe','-batchmode','-quit','-projectPath',str(ROOT/'Project'),'-buildTarget','Win64','-executeMethod','LocalCompactBuild.Windows','-bnsm-release','-bnsm-compact',f'-bnsm-build-output={ROOT}/Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest','-logFile',str(ROOT/'Verification/item-sources-windows-final-build.log')],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
assert hashlib.sha256(assembly.read_bytes()).hexdigest()==before,'Rebind native proof if the player assembly changed'
subprocess.run(['python','-u','Verification/run_item_sources_release_checks.py'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
print('Final player and native regression suite PASS',flush=True)
