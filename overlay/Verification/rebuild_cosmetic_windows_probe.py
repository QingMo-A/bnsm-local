"""Refresh only diagnostic code after the first Android export releases Unity."""
import pathlib,subprocess,time
ROOT=pathlib.Path(__file__).resolve().parents[1]
android=ROOT/'Verification/cosmetic-skin-android-build.log';until=time.monotonic()+1500
while not android.exists() or 'Application will terminate with return code' not in android.read_text('utf-8-sig',errors='replace'):
    if time.monotonic()>until:raise RuntimeError('Android export did not finish')
    time.sleep(2)
assert 'return code 0' in android.read_text('utf-8-sig',errors='replace')
subprocess.run(['I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe','-batchmode','-quit','-projectPath',str(ROOT/'Project'),'-buildTarget','Win64','-executeMethod','LocalCompactBuild.Windows','-bnsm-release','-bnsm-compact','-bnsm-scripts-only',f'-bnsm-build-output={ROOT}/Builds/.staging/Windows/UnityRebuilt/WindowsBuild-Latest','-logFile',str(ROOT/'Verification/cosmetic-skin-windows-build.log')],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
subprocess.run(['python','-u','Verification/verify_cosmetic_skin_release.py'],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
