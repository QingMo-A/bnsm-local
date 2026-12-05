"""Validate Linux service lifecycle, native mod handshake and actual OpenSSL TLS."""
import hashlib
import json
import os
from pathlib import Path
import shlex
import socket
import ssl
import subprocess
import time

from verify_dedicated_ubuntu import EVIDENCE, GUEST, QUOTE, HTTP, remote, shell, wait
from verify_secure_native import create_test_certificate
from ubuntu_vm import ROOT, WORK, HIDDEN, ssh_args


def main():
    config = json.loads(remote('cat ' + shlex.quote(GUEST + '/server.json')).stdout)
    ports = [config[k] for k in ('directoryPort', 'loginPort', 'gamePort', 'adminPort')]
    forwarding = ssh_args()[:-1] + ['-N', '-o', 'ExitOnForwardFailure=yes']
    for port in ports:
        forwarding += ['-L', f'127.0.0.1:{port}:127.0.0.1:{port}']
    forwarding += [ssh_args()[-1]]
    with (EVIDENCE / 'deployment-tunnel.log').open('wb') as output:
        tunnel = subprocess.Popen(forwarding, stdout=output, stderr=output, creationflags=HIDDEN)
    client_path = Path(json.loads((ROOT / 'Builds/latest-artifacts.json').read_text('utf-8-sig'))['windows']['client'])

    def health():
        try:
            with HTTP.open(f'http://127.0.0.1:{ports[3]}/health', timeout=10) as response:
                value = json.load(response)
                return value if value.get('status') == 'ready' else None
        except OSError:
            return None

    def start():
        launch = "import subprocess; log=open('deployment.log','ab'); p=subprocess.Popen(['./start-server.sh'],stdin=subprocess.DEVNULL,stdout=log,stderr=log,start_new_session=True); print(p.pid)"
        remote('cd ' + QUOTE + ' && python3 -c ' + shlex.quote(launch))
        return wait(health, 'Ubuntu TLS/mod host did not start', 150)

    def stop():
        if health():
            shell('./server-console.sh', 'stop')
            wait(lambda: health() is None, 'Ubuntu host did not stop', 60)

    def client_probe(label, selection='', identity='', pin='', missing=''):
        env = dict(os.environ, BNSM_CONNECTION_MODE='external', BNSM_CONNECTION_HOST='127.0.0.1', BNSM_CONNECTION_PORT=str(ports[0]),
                   BNSM_CONNECTION_IDENTITY=identity, BNSM_CONNECTION_CERTIFICATE_PIN=pin)
        env.pop('BNSM_CONTENT_SELECTION', None)
        if selection:
            env['BNSM_CONTENT_SELECTION'] = selection
        log = EVIDENCE / (label + '.log')
        proc = subprocess.Popen([str(client_path), '-batchmode', '-nographics', '-bnsm-probe', '-bnsm-autoconnect', '-logFile', str(log)],
                                env=env, cwd=client_path.parent, creationflags=HIDDEN)
        try:
            def check():
                if not log.exists():
                    return False
                text = log.read_text('utf-8-sig', errors='replace')
                return ('缺少：' + missing in text and 'scene=Game;' not in text) if missing else 'scene=Game;' in text
            wait(check, 'Native client failed: ' + label, 120)
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(15)

    try:
        # Install a task-scoped example only in the disposable guest, then stop/remove it.
        template = (ROOT / 'ServerBuildSource/WindowsHost/Ubuntu/bnsm.service.example').read_text()
        template = template.replace('User=bnsm\n', 'User=bnsmtest\n').replace('Group=bnsm\n', 'Group=bnsmtest\n')
        template = template.replace('WorkingDirectory=/opt/bnsm', 'WorkingDirectory=' + GUEST)
        template = template.replace('/opt/bnsm/server-control.py', '"' + GUEST + '/server-control.py"')
        remote('sudo tee /etc/systemd/system/bnsm-test.service >/dev/null', input=template.encode())
        remote('sudo systemd-analyze verify /etc/systemd/system/bnsm-test.service')
        remote('sudo systemctl daemon-reload && sudo systemctl start bnsm-test')
        wait(health, 'systemd host did not become ready', 150)
        assert shell('./server-console.sh', 'status')[1]['ok']
        remote('sudo systemctl stop bnsm-test')
        wait(lambda: health() is None, 'systemd stop did not release endpoints', 60)
        state = remote('sudo systemctl show bnsm-test -p ActiveState -p ExecMainStatus').stdout.decode()
        assert 'ActiveState=inactive' in state and 'ExecMainStatus=0' in state, state
        remote('sudo rm /etc/systemd/system/bnsm-test.service && sudo systemctl daemon-reload')
        print('PASS Actual systemd service start, graceful stop and normal exit.', flush=True)

        shell('./mod-manager.sh', 'enable', 'qingmo.local-tools')
        enabled = start()
        initial_count = len(shell('./server-console.sh', 'players')[1]['players'])
        client_probe('mod-missing-client', missing='qingmo.local-tools')
        assert len(shell('./server-console.sh', 'players')[1]['players']) == initial_count
        client_probe('mod-matching-client', selection=enabled['contentSelection'])
        stop()
        shell('./mod-manager.sh', 'disable', 'qingmo.local-tools')
        print('PASS Native Windows login rejected missing mod and accepted matching mod.', flush=True)

        certificate, fingerprint = create_test_certificate(WORK)
        remote('cat > ' + shlex.quote(GUEST + '/tls-test.pfx'), input=certificate.read_bytes())
        config['tlsCertificate'] = 'tls-test.pfx'
        remote('cat > ' + shlex.quote(GUEST + '/server.json'), input=json.dumps(config).encode())
        secured = start()
        assert secured['secure'] and secured['certificateSha256'] == fingerprint
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        context.check_hostname = False
        context.verify_mode = ssl.CERT_NONE
        for port in ports[:3]:
            with socket.create_connection(('127.0.0.1', port), timeout=8) as raw:
                with context.wrap_socket(raw, server_hostname='127.0.0.1') as stream:
                    assert hashlib.sha256(stream.getpeercert(binary_form=True)).hexdigest().upper() == fingerprint
        uid = str(shell('./server-console.sh', 'players')[1]['players'][0]['uid'])
        enrollment = shell('./server-console.sh', 'invite', uid)[1]
        identity = enrollment['account'] + ':' + enrollment['credential']
        client_probe('tls-client', identity=identity, pin=fingerprint)
        shell('./server-console.sh', 'revoke', uid)
        stop()
        config.pop('tlsCertificate')
        remote('cat > ' + shlex.quote(GUEST + '/server.json'), input=json.dumps(config).encode())
        downgrade = remote('cd ' + QUOTE + ' && timeout 40 ./start-server.sh', timeout=50, check=False)
        assert downgrade.returncode != 0 and '已经启用安全连接'.encode() in downgrade.stdout + downgrade.stderr
        print('PASS Three actual TLS endpoints, native Windows credential login and downgrade protection.', flush=True)

        (EVIDENCE / 'deployment-host.log').write_bytes(remote('cat ' + shlex.quote(GUEST + '/deployment.log')).stdout)
        proof_path = ROOT / 'Builds/evidence/dedicated-ubuntu-latest.json'
        proof = json.loads(proof_path.read_text())
        proof.update(systemdServiceTested=True, missingModRejectedBeforeLogin=True, matchingModsEnteredGame=True,
                     nativeWindowsTlsLogin=True, tlsEndpointsVerified=3, secureDowngradeDenied=True)
        proof_path.write_text(json.dumps(proof, indent=2), 'utf-8')
    finally:
        try:
            stop()
            remote('sudo systemctl stop bnsm-test.service', check=False)
        finally:
            tunnel.terminate()
            tunnel.wait(10)


if __name__ == '__main__':
    main()
