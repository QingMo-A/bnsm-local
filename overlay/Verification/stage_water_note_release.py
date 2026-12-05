"""Assemble the current Windows stage without private profiles."""
from pathlib import Path
import shutil,sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT))
import publish_windows_release as release
stage=ROOT/'Builds/.staging/Windows'
assert (stage/'UnityRebuilt/WindowsBuild-Latest/build-result.json').is_file()
for name in release.FILES:shutil.copyfile(ROOT/'WindowsPreview'/name,stage/name)
shutil.copytree(ROOT/'WindowsPreview/LocalServer/data',stage/'LocalServer/data',dirs_exist_ok=True)
assert not any(path.name in ('players.json','bot-world.json') for path in stage.rglob('*') if path.is_file())
print('Water-note stage assembled; private profiles preserved.')
