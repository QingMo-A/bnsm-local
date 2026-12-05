"""Open the four PvE trials using a separate persistent preview account."""
from pathlib import Path
from contextlib import contextmanager
import json,msvcrt,os,subprocess,time

ROOT=Path(__file__).resolve().parents[1]
WORK=ROOT/'Verification/fivefold-preview-player'
GAME=ROOT/'Builds/.staging/FivefoldTrials/UnityRebuilt/WindowsBuild-Latest'
FIXTURE=ROOT/'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'

@contextmanager
def lease():
    with (WORK/'preview.lock').open('a+b') as lock:
        lock.seek(0)
        try:msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        except OSError as error:raise SystemExit('Fivefold preview is already running.') from error
        yield

def main():
    if not (GAME/'BnsmLocal.exe').is_file() or not FIXTURE.is_file():raise SystemExit('Fivefold preview build is missing.')
    WORK.mkdir(parents=True,exist_ok=True)
    with lease(),(WORK/'fixture.log').open('w',encoding='utf8') as log:
        fixture=client=None
        try:
            endpoint=WORK/'endpoints.json'
            if endpoint.exists():endpoint.unlink()
            env=os.environ.copy()
            for key in list(env):
                if key.startswith('BNSM_MOD_'):env.pop(key)
            (WORK/'mod-root').mkdir(exist_ok=True)
            env.update(BNSM_CONTENT_SELECTION='{"Version":1,"Mods":[]}',BNSM_MOD_ROOT=str(WORK/'mod-root'),BNSM_CONNECTION_MODE='local')
            fixture=subprocess.Popen(['dotnet',str(FIXTURE),'--fivefold-preview',str(WORK)],env=env,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
            until=time.monotonic()+60
            while not endpoint.exists():
                if fixture.poll() is not None or time.monotonic()>until:raise RuntimeError('Preview server failed. See '+str(WORK/'fixture.log'))
                time.sleep(.2)
            port=json.loads(endpoint.read_text('utf8'))['directoryPort']
            print('Open Activities -> Fivefold Trials. This preview uses a separate level-99 account.',flush=True)
            client=subprocess.Popen([str(GAME/'BnsmLocal.exe'),'-bnsm-probe','-bnsm-autoconnect',f'-bnsm-test-directory-port={port}','-screen-fullscreen','0','-screen-width','1280','-screen-height','720','-logFile',str(WORK/'client.log')],cwd=GAME,env=env)
            client.wait()
        finally:
            for process in [client,fixture]:
                if process is not None and process.poll() is None:
                    process.terminate()
                    try:process.wait(timeout=8)
                    except subprocess.TimeoutExpired:process.kill()

if __name__=='__main__':main()
