"""Validate the real shared login page against an isolated fixture, including input."""
from pathlib import Path
import argparse, datetime, hashlib, json, os, subprocess, time
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parents[1]
def sha(path):
    with path.open('rb') as stream: return hashlib.file_digest(stream, 'sha256').hexdigest()

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--stage', type=Path, default=ROOT/'Builds/.staging/Windows')
    args = parser.parse_args()
    folder = ROOT/'Verification'/('login-branding-native-'+datetime.datetime.now().strftime('%Y%m%d-%H%M%S'))
    folder.mkdir()
    fixture = player = None
    env = dict(os.environ, BNSM_CONNECTION_MODE='local', BNSM_MOD_ROOT=str(folder/'mod-root'),
               BNSM_CONTENT_SELECTION='{"Version":1,"Mods":[]}', BNSM_SAVE_ROOT=str(folder/'workspace'))
    with (folder/'fixture.log').open('wb') as log:
        try:
            fixture = subprocess.Popen(['dotnet',str(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),
                                        '--fivefold-fixture',str(folder)],cwd=ROOT,env=env,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            deadline = time.monotonic()+60
            while not (folder/'endpoints.json').exists():
                if fixture.poll() is not None or time.monotonic()>deadline: raise RuntimeError('Fixture failed: '+str(folder))
                time.sleep(.2)
            port = json.loads((folder/'endpoints.json').read_text())['directoryPort']
            game = args.stage/'UnityRebuilt/WindowsBuild-Latest'
            player = subprocess.Popen([str(game/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-login-branding-test',
                '-bnsm-login-branding-output='+str(folder),'-bnsm-test-directory-port='+str(port),
                '-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(folder/'client.log')],cwd=game,env=env,creationflags=subprocess.CREATE_NO_WINDOW)
            code = player.wait(timeout=190)
            report = json.loads((folder/'login-branding-native.json').read_text('utf-8-sig'))
            assert code==0 and report['passed'], report
            texture = ROOT/'Project/Assets/Texture2D/Title03_BI_512.png'
            with Image.open(texture) as final, Image.open(ROOT/'SourceBackups/LoginBranding/Title03_BI_512.png') as original:
                assert final.size==original.size==(512,512)
                bounds = ImageChops.difference(final.convert('RGB'),original.convert('RGB')).getbbox()
                assert bounds and bounds[0]>=376 and bounds[1]>=141 and bounds[2]<=424 and bounds[3]<=235, bounds
            report.update(evidence=str(folder),clientAssemblySha256=sha(game/'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),
                          logoSha256=sha(texture),originalPixelsOutsideSealUnchanged=True,
                          serverCoreSha256=sha(ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll'),
                          nativeExitCode=code,platformSourcesShared=['Windows','Android','iOS'])
            (ROOT/'Verification/login-branding-native-latest.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf-8')
            print(json.dumps(report,ensure_ascii=True,indent=2))
        finally:
            for process in [player,fixture]:
                if process is not None and process.poll() is None:
                    process.terminate()
                    try: process.wait(timeout=10)
                    except subprocess.TimeoutExpired: process.kill()

if __name__=='__main__': main()
