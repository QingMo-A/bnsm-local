"""Complete the inactive Windows stage without copying any player workspace."""
from pathlib import Path
import shutil, sys
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT))
import publish_windows_release as release

stage = ROOT/'Builds/.staging/LoginBranding'
assert (stage/'UnityRebuilt/WindowsBuild-Latest/build-result.json').is_file()
assert (stage/'LocalServer/WindowsLatest/Bnsm.LocalServer.exe').is_file()
for name in release.FILES:
    shutil.copyfile(ROOT/'WindowsPreview'/name,stage/name)
shutil.copytree(ROOT/'WindowsPreview/LocalServer/data',stage/'LocalServer/data',dirs_exist_ok=True)
# Ship the exact authoritative core exercised by the desktop/native fixtures.
shutil.copyfile(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll',stage/'LocalServer/WindowsLatest/Bnsm.ServerCore.dll')
assert not any(p.name in ['players.json','bot-world.json'] for p in stage.rglob('*') if p.is_file())
print('Inactive Windows stage assembled; no private saves copied.')
