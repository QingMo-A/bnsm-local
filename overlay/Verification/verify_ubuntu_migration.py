"""Migrate a stopped, isolated Windows QA workspace and preserve its identities."""
import io
import json
from pathlib import Path
import shlex
import subprocess
import tarfile

from ubuntu_vm import ROOT, HIDDEN, ssh_args
from verify_dedicated_ubuntu import GUEST, QUOTE, HTTP, remote, wait


def main():
    baseline = json.loads((ROOT / 'Builds/evidence/dedicated-admin-latest.json').read_text())
    assert baseline['passed']
    area = Path(baseline['evidence']).resolve()
    assert area.is_relative_to((ROOT / 'Verification').resolve()) and area.name.startswith('dedicated-admin-')
    workspace = area / 'Server Test/ServerData'
    active = json.loads((workspace / 'workspace.json').read_text())['ActiveProfileId']
    before_path = next(workspace.rglob('players.json'))
    before = json.loads(before_path.read_text('utf-8-sig'))
    target = '/home/bnsmtest/WindowsMigrated'
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode='w:gz') as output:
        for file in workspace.rglob('*'):
            if file.is_file():
                assert not file.is_symlink()
                info = tarfile.TarInfo('WindowsMigrated/' + file.relative_to(workspace).as_posix())
                content = file.read_bytes()
                info.size, info.mode = len(content), 0o600
                output.addfile(info, io.BytesIO(content))
    remote('tar -xz -C "$HOME"', input=buffer.getvalue())
    config = json.loads(remote('cat ' + shlex.quote(GUEST + '/server.json')).stdout)
    port = config['adminPort']
    argv = ssh_args()[:-1] + ['-N', '-o', 'ExitOnForwardFailure=yes', '-L', f'127.0.0.1:{port}:127.0.0.1:{port}', ssh_args()[-1]]
    tunnel = subprocess.Popen(argv, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=HIDDEN)

    def health():
        try:
            with HTTP.open(f'http://127.0.0.1:{port}/health', timeout=10) as response:
                return json.load(response)
        except OSError:
            return None

    def console(*words):
        command = 'cd ' + QUOTE + ' && env BNSM_SAVE_ROOT=' + shlex.quote(target) + ' ' + shlex.join(['./server-console.sh', *words])
        return json.loads(remote(command).stdout.decode('utf-8-sig'))

    try:
        launch = "import os,subprocess; log=open('migration.log','ab'); p=subprocess.Popen(['./start-server.sh'],env=dict(os.environ,BNSM_SAVE_ROOT=" + repr(target) + "),stdin=subprocess.DEVNULL,stdout=log,stderr=log,start_new_session=True); print(p.pid)"
        remote('cd ' + QUOTE + ' && python3 -c ' + shlex.quote(launch))
        first = wait(health, 'Windows workspace did not open under Ubuntu', 150)
        assert first['saveProfile']['id'] == active
        assert len(console('players')['players']) == len(before)
        uid = str(before[0]['Uid'])
        current = console('player', uid)['player']
        assert current['level'] == before[0]['Level'] and current['gold'] == before[0]['Gold'] and current['account'] == before[0]['Account']
        assert console('audit', uid)['history']
        assert console('restart')['ok']
        assert health()['saveProfile']['id'] == active
        assert console('save')['ok']
        saved = json.loads(remote('cat ' + shlex.quote(first['saveProfile']['directory'] + '/players.json')).stdout.decode('utf-8-sig'))
        original = before[0]
        migrated = next(p for p in saved if p['Uid'] == original['Uid'])
        for key in ('Uid', 'Account', 'Level', 'Exp', 'Gold', 'CashPoint', 'Inventory', 'EquipmentItems', 'AdminCommands'):
            assert migrated[key] == original[key], key
        assert console('stop')['ok']
        wait(lambda: health() is None, 'Migrated host did not stop', 60)
        proof_path = ROOT / 'Builds/evidence/dedicated-ubuntu-latest.json'
        proof = json.loads(proof_path.read_text())
        proof.update(windowsWorkspaceMigration=True, migratedProfileIdPreserved=True,
                     migratedInventoryAndEquipmentPreserved=True, migratedAdminReceiptsPreserved=True)
        proof_path.write_text(json.dumps(proof, indent=2), 'utf-8')
        (ROOT / 'Verification/ubuntu-native/migration-host.log').write_bytes(remote('cat ' + shlex.quote(GUEST + '/migration.log')).stdout)
        print('PASS Stopped Windows workspace -> Ubuntu, same profile/UID/items/equipment/receipts, restart and save.', flush=True)
    finally:
        try:
            if health():
                console('stop')
        finally:
            tunnel.terminate()
            tunnel.wait(10)


if __name__ == '__main__':
    main()
