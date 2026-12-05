"""Disposable, user-mode Ubuntu VM for native dedicated-host verification on Windows.

No installer, Windows feature changes, administrator rights or host network listeners
outside loopback. Download provenance is recorded beside the ephemeral VM image.
"""
import argparse
import functools
import http.server
import json
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import threading
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'Builds/.staging/UbuntuValidation'
QEMU = Path('I:/BnsmTools/QemuPortable')
STATE = WORK / 'vm-state.json'
HIDDEN = getattr(subprocess, 'CREATE_NO_WINDOW', 0)


def free_port():
    with socket.socket() as listener:
        listener.bind(('127.0.0.1', 0))
        return listener.getsockname()[1]


def ssh_args():
    state = json.loads(STATE.read_text())
    return ['ssh', '-F', str(WORK / 'ssh-config'), '-i', str(WORK / 'vm-key'),
            '-p', str(state['sshPort']), '-o', 'IdentitiesOnly=yes',
            '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=accept-new',
            '-o', 'UserKnownHostsFile=' + str(WORK / 'known-hosts'),
            '-o', 'ConnectTimeout=3', 'bnsmtest@127.0.0.1']


def ssh(command, **kwargs):
    return subprocess.run(ssh_args() + [command], creationflags=HIDDEN, **kwargs)


def run():
    WORK.mkdir(parents=True, exist_ok=True)
    stop = WORK / 'stop-vm'
    if stop.exists():
        stop.unlink()
    key = WORK / 'vm-key'
    if not key.exists():
        subprocess.run(['ssh-keygen', '-q', '-t', 'ed25519', '-N', '', '-f', str(key)], check=True,
                       creationflags=HIDDEN)
    (WORK / 'ssh-config').write_text('', encoding='utf-8')
    seed = WORK / 'seed'
    seed.mkdir(exist_ok=True)
    public = key.with_suffix('.pub').read_text().strip()
    (seed / 'user-data').write_text('''#cloud-config
users:
  - name: bnsmtest
    sudo: ALL=(ALL) NOPASSWD:ALL
    groups: [adm, sudo]
    shell: /bin/bash
    lock_passwd: true
    ssh_authorized_keys:
      - ''' + public + '\nssh_pwauth: false\npackage_update: false\n', encoding='utf-8')
    metadata=seed/'meta-data'
    if not metadata.exists():
        metadata.write_text('instance-id: bnsm-' + uuid.uuid4().hex + '\nlocal-hostname: bnsm-ubuntu-test\n', encoding='utf-8')
    (seed / 'vendor-data').write_text('#cloud-config\n{}\n', encoding='utf-8')
    handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=str(seed))
    web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), handler)
    threading.Thread(target=web.serve_forever, daemon=True).start()
    overlay = WORK / 'guest.qcow2'
    if not overlay.exists():
        subprocess.run([str(QEMU / 'qemu-img.exe'), 'create', '-f', 'qcow2', '-F', 'qcow2',
                        '-b', str(WORK / 'ubuntu-ranged.img'), str(overlay)], check=True,
                       creationflags=HIDDEN)
        subprocess.run([str(QEMU / 'qemu-img.exe'), 'resize', str(overlay), '8G'], check=True,
                       creationflags=HIDDEN)
    nvram = WORK / 'vars.fd'
    if not nvram.exists():
        shutil.copy2(QEMU / 'share/edk2-i386-vars.fd', nvram)
    ssh_port = free_port()
    # The slow bootstrap can configure the disposable guest's no_timer_check
    # option (kernel.org x86_64 boot-options), then return to ordinary MTTCG.
    # No boot option or OS setting is applied to the real Windows host.
    fast_clock=(WORK/'timer-check-workaround-ready').exists()
    clock_args=['-accel','tcg,thread=multi'] if fast_clock else [
        '-accel','tcg,thread=single','-icount','shift=auto,align=off,sleep=on','-rtc','base=utc,clock=vm']
    args = [str(QEMU / 'qemu-system-x86_64.exe'), '-L', str(QEMU / 'share'),
            '-machine', 'q35', *clock_args,
            '-cpu', 'max', '-smp', '2', '-m', '2048',
            '-drive', 'if=pflash,format=raw,readonly=on,file=' + str(QEMU / 'share/edk2-x86_64-code.fd'),
            '-drive', 'if=pflash,format=raw,file=' + str(nvram),
            '-drive', 'if=virtio,format=qcow2,file=' + str(overlay),
            '-netdev', 'user,id=net0,hostfwd=tcp:127.0.0.1:' + str(ssh_port) + '-:22',
            '-device', 'virtio-net-pci,netdev=net0', '-device', 'virtio-rng-pci',
            '-smbios', 'type=1,serial=ds=nocloud;s=http://10.0.2.2:' + str(web.server_port) + '/',
            '-display', 'none', '-monitor', 'none', '-serial', 'file:' + str(WORK / 'serial.log')]
    with (WORK / 'qemu.log').open('w') as log:
        vm = subprocess.Popen(args, stdout=log, stderr=log, creationflags=HIDDEN)
        STATE.write_text(json.dumps(dict(pid=vm.pid, sshPort=ssh_port, ready=False), indent=2))
        print('Ubuntu VM started, PID ' + str(vm.pid), flush=True)
        try:
            deadline = time.monotonic() + 900
            while time.monotonic() < deadline:
                if vm.poll() is not None:
                    raise RuntimeError('QEMU exited: ' + (WORK / 'qemu.log').read_text())
                try:
                    result = ssh('cat /etc/os-release; uname -m', capture_output=True, text=True, timeout=30)
                except subprocess.TimeoutExpired:
                    # sshd may accept a connection before first-boot key and
                    # user provisioning has finished under software emulation.
                    continue
                if result.returncode == 0:
                    STATE.write_text(json.dumps(dict(pid=vm.pid, sshPort=ssh_port, ready=True), indent=2))
                    print('Ubuntu SSH ready:\n' + result.stdout, flush=True)
                    break
                time.sleep(3)
            else:
                raise TimeoutError('Ubuntu SSH boot timed out; see serial.log')
            while vm.poll() is None and not stop.exists():
                time.sleep(1)
        finally:
            if vm.poll() is None:
                try:
                    ssh('sudo poweroff', timeout=10, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                    vm.wait(timeout=30)
                except (subprocess.TimeoutExpired, OSError):
                    vm.terminate()
                    vm.wait(timeout=15)
            web.shutdown()
            STATE.write_text(json.dumps(dict(pid=vm.pid, sshPort=ssh_port, ready=False, stopped=True), indent=2))
            print('Disposable Ubuntu VM stopped.', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('mode', choices=('run', 'ssh', 'stop'))
    parser.add_argument('command', nargs='?', default='true')
    args = parser.parse_args()
    if args.mode == 'run':
        run()
    elif args.mode == 'stop':
        (WORK / 'stop-vm').write_text('stop')
    else:
        result = ssh(args.command, capture_output=True)
        sys.stdout.buffer.write(result.stdout)
        sys.stderr.buffer.write(result.stderr)
        sys.exit(result.returncode)
