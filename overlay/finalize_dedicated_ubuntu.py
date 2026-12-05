"""Publish only a natively verified Ubuntu dedicated package; preserve other targets."""
import datetime
import hashlib
import json
import os
from pathlib import Path
import sys
import tarfile

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / 'Verification'))
from ubuntu_package import archive


def sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def main():
    stage = ROOT / 'Builds/.staging/UbuntuServer-x64'
    manifest_path = ROOT / 'Builds/latest-artifacts.json'
    registry = json.loads(manifest_path.read_text('utf-8-sig'))
    proof_path = ROOT / 'Builds/evidence/dedicated-ubuntu-latest.json'
    proof = json.loads(proof_path.read_text('utf-8'))
    assert proof['passed'] and proof['nativeLinuxExecution'] and proof['nativeWindowsLogin']
    assert proof['systemdServiceTested'] and proof['nativeWindowsTlsLogin'] and proof['windowsWorkspaceMigration']
    release = json.loads((stage / 'release.json').read_text('utf-8'))
    assert release['rid'] == 'linux-x64' and release['rulesRevision'] == registry['windowsDedicated']['clientContentRevision']
    assert release['defaultBots'] == 0 and not release['pvpBots']
    for field, relative in [('serverCoreSha256', 'Server/Bnsm.ServerCore.dll'),
                            ('hostAssemblySha256', 'Server/Bnsm.LocalServer.dll'),
                            ('controlSha256', 'server-control.py')]:
        assert sha(stage / relative) == proof[field], 'Native proof became stale: ' + relative
    assert (stage / 'Server/Bnsm.LocalServer').read_bytes()[:4] == b'\x7fELF'
    for relative, digest in proof['runtimeFiles'].items():
        assert sha(stage / 'Server' / relative) == digest, 'Linux runtime changed after verification: ' + relative
    assert set(proof['runtimeFiles']) == {p.relative_to(stage / 'Server').as_posix() for p in (stage / 'Server').rglob('*') if p.is_file()}
    for source in (ROOT / 'ServerBuildSource/WindowsHost/Ubuntu').iterdir():
        if source.is_file():
            assert (stage / source.name).read_bytes() == source.read_bytes().replace(b'\r\n', b'\n'), source
    for relative, digest in release['content'].items():
        assert sha(stage / 'LocalServer/data' / relative) == digest, relative
    assert proof['clientAssemblySha256'] == sha(Path(registry['windows']['client']).parent / 'BnsmLocal_Data/Managed/Assembly-CSharp.dll')
    protected = dict(
        windows=dict(path=registry['windows']['archive'], sha256=registry['windows']['archiveSha256']),
        android=dict(path=registry['integratedTrial']['apk'], sha256=registry['integratedTrial']['sha256']),
        windowsDedicated=dict(path=registry['windowsDedicated']['archive'], sha256=registry['windowsDedicated']['sha256']))
    for artifact in protected.values():
        assert sha(artifact['path']) == artifact['sha256']
    destination = ROOT / 'Builds/BnsmDedicatedServer-Ubuntu-x64.tar.gz'
    pending = destination.with_suffix('.gz.partial')
    prefix = 'BnsmDedicatedServer-Ubuntu-x64'
    archive(stage, pending, prefix)
    expected = {prefix + '/' + p.relative_to(stage).as_posix(): p for p in stage.rglob('*') if p.is_file()}
    with tarfile.open(pending, 'r:gz') as package:
        assert set(package.getnames()) == set(expected)
        for entry in package:
            assert entry.isfile() and not entry.issym()
            executable = expected[entry.name].suffix in ('.sh', '.py', '.so') or entry.name.endswith('/Server/Bnsm.LocalServer')
            assert entry.mode == (0o755 if executable else 0o644), entry.name
            with package.extractfile(entry) as stream:
                assert hashlib.file_digest(stream, 'sha256').hexdigest() == sha(expected[entry.name]), entry.name
    digest = sha(pending)
    os.replace(pending, destination)
    item = dict(archive=str(destination), sha256=digest, bytes=destination.stat().st_size,
                target='Ubuntu', rid='linux-x64', version=release['clientVersion'], clientContentRevision=release['rulesRevision'],
                serverCoreSha256=proof['serverCoreSha256'], hostAssemblySha256=proof['hostAssemblySha256'],
                selfContained=True, defaultBots=0, pvpBots=False, testedOs='Ubuntu 24.04 LTS x86_64',
                nativeWindowsLogin=True, nativeAndroidDeviceTested=False, proof=str(proof_path))
    registry['ubuntuDedicated'] = item
    registry['updatedUtc'] = datetime.datetime.now(datetime.timezone.utc).isoformat()
    temporary = manifest_path.with_suffix('.json.tmp')
    temporary.write_text(json.dumps(registry, ensure_ascii=False, indent=2), 'utf-8')
    os.replace(temporary, manifest_path)
    report = dict(passed=True, version=release['clientVersion'], ubuntu=item, artifacts={**protected, 'ubuntu': dict(path=str(destination), sha256=digest)},
                  nativeEvidence=str(proof_path), originalCatalogsPreserved=True, publicClientsRebuilt=False)
    (ROOT / 'Verification/ubuntu-release-latest.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), 'utf-8')
    print(json.dumps(item, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
