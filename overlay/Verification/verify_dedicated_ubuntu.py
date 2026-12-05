"""Exercise the actual Linux ELF host, its shell tools and the released Windows client.

Run ubuntu_vm.py run and upload the Unix-mode archive first. Uses only an isolated
test workspace inside that guest; never opens an existing player's private data.
"""
import hashlib
import json
import os
from pathlib import Path
import shlex
import socket
import subprocess
import time
import urllib.error
import urllib.request
import uuid

from ubuntu_vm import ROOT, WORK, HIDDEN, ssh, ssh_args

STAGE = ROOT / 'Builds/.staging/UbuntuServer-x64'
EVIDENCE = ROOT / 'Verification/ubuntu-native'
GUEST = '/home/bnsmtest/Server Test'
QUOTE = shlex.quote(GUEST)
HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def remote(command, *, timeout=120, input=None, check=True):
    result = ssh(command, capture_output=True, input=input, timeout=timeout)
    if check:
        assert result.returncode == 0, (command, result.stdout[-2000:], result.stderr[-2000:])
    return result


def shell(*args, check=True):
    result = remote('cd ' + QUOTE + ' && ' + shlex.join(args), check=check)
    return result, json.loads(result.stdout.decode('utf-8-sig')) if result.returncode == 0 else None


def wait(test, description, seconds=120):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        found = test()
        if found:
            return found
        time.sleep(.5)
    raise TimeoutError(description)


def main():
    EVIDENCE.mkdir(exist_ok=True)
    os_release = remote('cat /etc/os-release; uname -m').stdout.decode()
    assert 'Ubuntu' in os_release and '24.04' in os_release and 'x86_64' in os_release
    sockets = [socket.socket() for _ in range(4)]
    for s in sockets:
        s.bind(('127.0.0.1', 0))
    ports = [s.getsockname()[1] for s in sockets]
    for s in sockets:
        s.close()
    config = dict(address='127.0.0.1', listenAddress='127.0.0.1',
                  directoryPort=ports[0], loginPort=ports[1], gamePort=ports[2], adminPort=ports[3])
    remote('cat > ' + shlex.quote(GUEST + '/server.json'), input=json.dumps(config).encode())
    assert shell('python3', 'server-control.py', 'check')[1]['ok']
    remote('cd ' + QUOTE + ' && bash -n ./*.sh')
    remote('cd ' + QUOTE + ' && python3 -m py_compile server-control.py')
    remote('cd ' + QUOTE + ' && sudo systemd-analyze verify ./bnsm.service.example', check=False)
    forwarding = ssh_args()[:-1] + ['-N', '-o', 'ExitOnForwardFailure=yes']
    for port in ports:
        forwarding += ['-L', f'127.0.0.1:{port}:127.0.0.1:{port}']
    forwarding += [ssh_args()[-1]]
    tunnel_log = (EVIDENCE / 'tunnel.log').open('wb')
    tunnel = subprocess.Popen(forwarding, stdout=tunnel_log, stderr=tunnel_log, creationflags=HIDDEN)
    key = None

    def http(path, body=None, authenticated=True):
        headers = {'Content-Type': 'application/json; charset=utf-8'}
        if key and authenticated:
            headers['X-Bnsm-Admin'] = key
        request = urllib.request.Request(f'http://127.0.0.1:{ports[3]}' + path,
                                         None if body is None else json.dumps(body).encode(), headers)
        with HTTP.open(request, timeout=20) as response:
            return json.load(response)

    def health():
        try:
            value = http('/health', authenticated=False)
            return value if value.get('status') == 'ready' else None
        except OSError:
            return None

    def post(*words, request_id=None, expected=0):
        return http('/admin/command', dict(id=request_id or str(uuid.uuid4()), arguments=words, expectedProcess=expected))

    def start():
        launch = "import subprocess; log=open('host.log','ab'); p=subprocess.Popen(['./start-server.sh'],stdin=subprocess.DEVNULL,stdout=log,stderr=log,start_new_session=True); print(p.pid)"
        remote('cd ' + QUOTE + ' && python3 -c ' + shlex.quote(launch), timeout=15)
        return wait(health, 'Ubuntu host did not become ready', seconds=150)

    def players():
        return post('players')['players']

    def read_saved():
        # Use the canonical active profile path returned by the actual host.
        return json.loads(remote('cat ' + shlex.quote(profile + '/players.json')).stdout.decode('utf-8-sig'))

    registry = json.loads((ROOT / 'Builds/latest-artifacts.json').read_text('utf-8-sig'))
    client_path = Path(registry['windows']['client'])
    profile = ''
    try:
        original = start()
        assert original['dedicated'] and original['bots'] == 0, original
        profile = original['saveProfile']['directory']
        key = remote('cat ' + shlex.quote(GUEST + '/ServerData/admin-key.txt')).stdout.decode().strip()
        assert remote('stat -c %a ' + shlex.quote(GUEST + '/ServerData/admin-key.txt')).stdout.strip() == b'600'
        for path, expected in (('/admin/bots', 401), ('/debug/bots', 404)):
            try:
                http(path, authenticated=False)
            except urllib.error.HTTPError as error:
                assert error.code == expected
            else:
                raise AssertionError('Unprotected endpoint: ' + path)
        duplicate = remote('cd ' + QUOTE + ' && timeout 5 ./start-server.sh', check=False)
        (EVIDENCE/'duplicate-instance.json').write_text(json.dumps(dict(exitCode=duplicate.returncode,
            stdout=duplicate.stdout.decode('utf-8','replace'),stderr=duplicate.stderr.decode('utf-8','replace')),ensure_ascii=False,indent=2),'utf-8')
        assert duplicate.returncode == 2 and '已有启动器'.encode() in duplicate.stderr, (duplicate.returncode,duplicate.stderr)
        print('PASS Ubuntu startup, zero AI, admin permissions, duplicate-instance lock.', flush=True)

        environment = dict(os.environ, BNSM_CONNECTION_MODE='external', BNSM_CONNECTION_HOST='127.0.0.1', BNSM_CONNECTION_PORT=str(ports[0]))
        environment.pop('BNSM_CONTENT_SELECTION', None)
        log = EVIDENCE / 'client.log'
        client = subprocess.Popen([str(client_path), '-batchmode', '-nographics', '-bnsm-probe', '-bnsm-autoconnect', '-logFile', str(log)],
                                  cwd=client_path.parent, env=environment, creationflags=HIDDEN)
        try:
            def entered():
                if log.exists() and 'scene=Game;' in log.read_text('utf-8-sig', errors='replace'):
                    return next((p for p in players() if p['account'].startswith('bnsm-')), None)
            before = wait(entered, 'Released Windows player failed Ubuntu login', seconds=150)
        finally:
            if client.poll() is None:
                client.terminate()
                client.wait(15)
        uid, account = str(before['uid']), before['account']
        saved_before = next(p for p in read_saved() if str(p['Uid']) == uid)
        print('PASS Released Windows client entered Game through Ubuntu host.', flush=True)
        assert shell('./server-console.sh', 'players')[1]['players']
        assert any(i['id'] == 205081296 for i in shell('./server-console.sh', 'items', '极魔')[1]['items'])
        assert not post('give', 'missing-account', '205081296', '1')['ok']
        assert not post('give', uid, '2147483647', '1')['ok']
        assert not post('currency', uid, 'gold', '-2147483647')['ok']
        for words in [('give', uid, '205081296', '10'), ('give', account, '109074038', '2'), ('level', uid, '60'), ('currency', uid, 'gold', '+50000'), ('save',)]:
            assert shell('./server-console.sh', *words)[1]['ok']
        receipt = str(uuid.uuid4())
        assert not post('give', uid, '205081296', '3', request_id=receipt)['replayed']
        assert post('give', account, '205081296', '3', request_id=receipt)['replayed']
        assert not post('give', uid, '205081296', '999', request_id=receipt)['ok']
        restarted = shell('./server-console.sh', 'restart')[1]
        current = wait(health, 'Restart did not become ready')
        assert current['processId'] != original['processId'] and current['bots'] == 0
        assert not post('stop', expected=original['processId'])['ok']
        assert post('give', uid, '205081296', '3', request_id=receipt)['replayed']
        saved = next(p for p in read_saved() if str(p['Uid']) == uid)
        assert saved['Level'] == 60 and saved['Gold'] == saved_before['Gold'] + 50000
        assert saved['Inventory']['205081296'] == saved_before['Inventory'].get('205081296', 0) + 13
        equipment = [x['Sequence'] for x in saved['EquipmentItems'] if x['ItemId'] == 109074038]
        assert len(equipment) == len(set(equipment)) == 2
        print('PASS Grants, levels, durable idempotency, equipment IDs and supervised restart.', flush=True)

        residents = shell('./manage-ai.sh', 'add', '--count', '2', '--strength', 'regular')[1]
        bots = shell('./manage-ai.sh', 'list')[1]
        assert bots['count'] == 2 and not bots['settings']['automaticPopulation'] and not bots['factionPvpReady']
        bot_uid = str(bots['bots'][0]['uid'])
        assert shell('./manage-ai.sh', 'configure', '--uid', bot_uid, '--strength', 'expert', '--style', 'control')[1]['ok']
        shell('./server-console.sh', 'restart')
        assert {b['uid'] for b in shell('./manage-ai.sh', 'list')[1]['bots']} == {b['uid'] for b in bots['bots']}
        assert shell('./server-console.sh', 'stop')[1]['ok']
        wait(lambda: health() is None, 'Stop did not release ports')
        print('PASS Manual AI only, persistent roster and graceful stop.', flush=True)

        # Test SIGTERM forwarding like systemctl stop, without inventing a save schema.
        start()
        remote('pkill -TERM -f ' + shlex.quote('^python3 ' + GUEST + '/server-control.py run$'), check=False)
        wait(lambda: health() is None, 'SIGTERM did not shut down the host', seconds=60)
        time.sleep(2)
        assert health() is None
        start()
        assert post('player', uid)['player']['gold'] == saved['Gold']
        shell('./server-console.sh', 'stop')
        wait(lambda: health() is None, 'Stop failed')
        print('PASS SIGTERM shutdown and same account after cold restart.', flush=True)

        # Import the real shipped declarative module under Linux's case-sensitive paths.
        module = ROOT / 'Builds/Mods/大佬商店+调试台.zip'
        remote('cat > ' + shlex.quote(GUEST + '/tools.zip'), input=module.read_bytes())
        imported = remote('cd ' + QUOTE + ' && ./mod-manager.sh import tools.zip')
        (EVIDENCE / 'mod-import.log').write_bytes(imported.stdout + imported.stderr)
        enabled = remote('cd ' + QUOTE + ' && ./mod-manager.sh enable qingmo.local-tools')
        assert enabled.returncode == 0
        mod_health = start()
        assert 'qingmo.local-tools' in json.dumps(mod_health)
        live_change = remote('cd ' + QUOTE + ' && ./mod-manager.sh disable qingmo.local-tools', check=False)
        assert live_change.returncode != 0
        shell('./server-console.sh', 'stop')
        wait(lambda: health() is None, 'Mod host stop failed')
        remote('cd ' + QUOTE + ' && ./mod-manager.sh disable qingmo.local-tools')
        print('PASS Native Linux mod import/enable and running-workspace lease.', flush=True)

        (EVIDENCE / 'host.log').write_bytes(remote('cat ' + shlex.quote(GUEST + '/host.log')).stdout)
        runtime_code = "import hashlib,json,pathlib; root=pathlib.Path('Server'); print(json.dumps({p.relative_to(root).as_posix():hashlib.file_digest(p.open('rb'),'sha256').hexdigest() for p in root.rglob('*') if p.is_file()}))"
        runtime_files = json.loads(remote('cd ' + QUOTE + ' && python3 -c ' + shlex.quote(runtime_code)).stdout)
        for relative, digest in runtime_files.items():
            assert hashlib.sha256((STAGE / 'Server' / relative).read_bytes()).hexdigest() == digest
        proof = dict(passed=True, os=os_release.strip(), architecture='x64', nativeLinuxExecution=True,
                     nativeWindowsLogin=True, startsWithZeroResidents=True, adminAuthentication=True,
                     adminKeyMode='0600', duplicateInstanceDenied=True, grantsPersist=True, levelsPersist=True,
                     replayIsIdempotent=True, supervisedRestart=True, gracefulStop=True, sigtermCheckpoint=True,
                     manualResidentsPersist=True, automaticPopulation=False, pvpBots=False, linuxModImport=True,
                     liveModChangesDenied=True, verificationDirectory=str(EVIDENCE),
                     runtimeFiles=runtime_files,
                     serverCoreSha256=hashlib.sha256((STAGE / 'Server/Bnsm.ServerCore.dll').read_bytes()).hexdigest(),
                     hostAssemblySha256=hashlib.sha256((STAGE / 'Server/Bnsm.LocalServer.dll').read_bytes()).hexdigest(),
                     controlSha256=hashlib.sha256((STAGE / 'server-control.py').read_bytes()).hexdigest(),
                     clientAssemblySha256=hashlib.sha256((client_path.parent / 'BnsmLocal_Data/Managed/Assembly-CSharp.dll').read_bytes()).hexdigest())
        (ROOT / 'Builds/evidence/dedicated-ubuntu-latest.json').write_text(json.dumps(proof, indent=2), 'utf-8')
        print(json.dumps(proof), flush=True)
    finally:
        if key and health():
            try:
                shell('./server-console.sh', 'stop')
            except Exception:
                pass
        tunnel.terminate()
        tunnel.wait(10)
        tunnel_log.close()


if __name__ == '__main__':
    main()
