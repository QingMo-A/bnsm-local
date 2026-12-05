"""Build the integrated game in its own bounded generated-output directory."""
import pathlib, subprocess, time
ROOT=pathlib.Path(__file__).resolve().parents[1]
windows=ROOT/'Verification/equipment-overview-windows-build.log'
until=time.monotonic()+900
while 'Application will terminate with return code' not in windows.read_text('utf-8-sig',errors='replace'):
    if time.monotonic()>until: raise RuntimeError('Windows build timed out')
    time.sleep(2)
assert 'return code 0' in windows.read_text('utf-8-sig',errors='replace')
unity=pathlib.Path('I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe')
cache=pathlib.Path('C:/BnsmModernBuildCache/EquipmentOverviewAndroid')
command=[str(unity),'-batchmode','-quit','-projectPath',str(ROOT/'Project'),'-buildTarget','Android','-executeMethod','LocalCompactBuild.Android','-bnsm-release','-bnsm-compact','-bnsm-export-android','-bnsm-android-package=local.bnsm.integratedtest',f'-bnsm-build-output={cache}','-logFile',str(ROOT/'Verification/equipment-overview-android-build.log')]
subprocess.run(command,cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
print('Android Unity export: PASS',flush=True)
subprocess.run(['python','build_ssd_gradle.py','--project',str(cache/'GradleExport'),'--label','equipment-overview-android-gradle'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
