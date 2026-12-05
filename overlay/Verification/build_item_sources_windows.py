"""Recompile the optional item-source UI over the last complete resource build."""
from pathlib import Path
import shutil,subprocess
ROOT=Path(__file__).resolve().parents[1]
stage=ROOT/'Builds/.staging/Windows'
for relative in ('UnityRebuilt/WindowsBuild-Latest','LocalServer/WindowsLatest','LocalServer/data'):
    source=ROOT/'WindowsPreview'/relative;target=stage/relative
    assert not target.exists(),str(target)
    assert not any(p.name in ('players.json','bot-world.json') for p in source.rglob('*') if p.is_file())
    shutil.copytree(source,target)
import sys
sys.path.insert(0,str(ROOT))
import publish_windows_release as release
for name in release.FILES:shutil.copyfile(ROOT/'WindowsPreview'/name,stage/name)
subprocess.run(['I:/BnsmTools/Unity6.3/6000.3.27f1/Editor/Unity.exe','-batchmode','-quit','-projectPath',str(ROOT/'Project'),'-buildTarget','Win64','-executeMethod','LocalCompactBuild.Windows','-bnsm-release','-bnsm-compact','-bnsm-scripts-only',f'-bnsm-build-output={stage}/UnityRebuilt/WindowsBuild-Latest','-logFile',str(ROOT/'Verification/item-sources-windows-build.log')],cwd=ROOT,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
print('Native item-source client build: PASS',flush=True)
