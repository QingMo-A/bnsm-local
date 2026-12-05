"""Export the shared optional routes without reusing unreadable Z: object files."""
from pathlib import Path
import subprocess,time
ROOT=Path(__file__).resolve().parents[1]
log=ROOT/'Verification/item-sources-windows-build.log'
deadline=time.monotonic()+900
while not log.exists() or 'Application will terminate with return code' not in log.read_text('utf8',errors='replace'):
    if time.monotonic()>deadline:raise RuntimeError('Windows build did not finish')
    time.sleep(2)
assert 'return code 0' in log.read_text('utf8',errors='replace')
subprocess.run(['python','prepare_embedded_android.py'],cwd=ROOT,stdout=(ROOT/'Verification/item-sources-embedded-prepare.log').open('wb'),stderr=subprocess.STDOUT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
stage=ROOT/'Builds/.staging/ItemSourcesAndroid'
subprocess.run(['I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe','-batchmode','-quit','-projectPath',str(ROOT/'Project'),'-buildTarget','Android','-executeMethod','LocalCompactBuild.Android','-bnsm-release','-bnsm-compact','-bnsm-export-android','-bnsm-android-package=local.bnsm.integratedtest',f'-bnsm-build-output={stage}','-logFile',str(ROOT/'Verification/item-sources-android-build.log')],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
print('Android source route export PASS',flush=True)
subprocess.run(['python','build_ssd_gradle.py','--project',str(stage/'GradleExport'),'--label','item-sources-android-gradle'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
