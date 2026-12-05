"""Verify the refined mesh through the actual game card/gesture preview."""
import hashlib
import json
from pathlib import Path
import subprocess
import time

ROOT = Path(__file__).resolve().parents[1]
GAME = ROOT / 'Builds/.staging/QinModelPreview/WindowsBuild'
AREA = ROOT / 'Verification/qin-model-native'
AREA.mkdir(exist_ok=True)


def main():
    fixture = client = None
    assert (GAME / 'BnsmLocal.exe').is_file(), 'Build the native preview before verification'
    for name in ('endpoints.json', 'qin-model-native.json'):
        (AREA / name).unlink(missing_ok=True)
    with (AREA / 'fixture.log').open('wb') as output:
        try:
            fixture = subprocess.Popen(['dotnet', str(ROOT / 'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.LocalServer.dll'),
                                        '--qin-model-fixture', str(AREA)], cwd=ROOT, stdout=output, stderr=output,
                                       creationflags=subprocess.CREATE_NO_WINDOW)
            deadline = time.monotonic() + 45
            while not (AREA / 'endpoints.json').exists():
                if fixture.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Qin model fixture did not start')
                time.sleep(.2)
            port = json.loads((AREA / 'endpoints.json').read_text())['directoryPort']
            client = subprocess.Popen([str(GAME / 'BnsmLocal.exe'), '-bnsm-probe', '-bnsm-autoconnect', '-bnsm-qin-model-test',
                                       '-bnsm-qin-output=' + str(AREA), '-bnsm-test-directory-port=' + str(port),
                                       '-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '720',
                                       '-logFile', str(AREA / 'client.log')], cwd=GAME, creationflags=subprocess.CREATE_NO_WINDOW)
            deadline = time.monotonic() + 150
            while not (AREA / 'qin-model-native.json').exists():
                if client.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError('Native model probe did not complete; see ' + str(AREA))
                time.sleep(.3)
            result = json.loads((AREA / 'qin-model-native.json').read_text('utf-8-sig'))
            assert client.wait(timeout=15) == 0
            def sha(path):
                with Path(path).open('rb') as stream:
                    return hashlib.file_digest(stream, 'sha256').hexdigest()
            model = json.loads((AREA / 'geometry.json').read_text('utf-8-sig'))['meshes'][0]
            statistics = dict(vertices=len(model['vertices'])//3, triangles=sum(len(p['triangles'])//3 for p in model['parts']),
                              bones=len(model['bones']),exportPrimitives=len(model['parts']))
            authored = json.loads((ROOT / 'Verification/qin-model/mesh-report.json').read_text())
            assert statistics['vertices'] == authored['refinedVertices'] and statistics['triangles'] == authored['refinedTriangles']
            originals = json.loads((ROOT / 'Verification/qin-model/original-inputs.json').read_text())['files']
            assert all(sha(ROOT / p)==h for p,h in originals.items())
            result.update(clientAssemblySha256=sha(GAME / 'BnsmLocal_Data/Managed/Assembly-CSharp.dll'),
                          resourceHashes={p.name:sha(p) for p in (GAME / 'BnsmLocal_Data').iterdir() if p.is_file() and (p.name.startswith('resources.') or p.name=='data.unity3d')},
                          sources={str(p.relative_to(ROOT)): sha(p) for p in (ROOT / 'Project/Assets/Resources/LocalModels/QinYijue').rglob('*') if p.is_file()},
                          verificationDirectory=str(AREA), officialPackagesReplaced=False)
            result.update(modelStatistics=statistics, originalSources=originals)
            (ROOT / 'Verification/qin-model-native-latest.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), 'utf-8')
            print(json.dumps(dict(passed=result['passed'], checks=len(result['checks']), errors=result['errors'], failures=[k for k,v in result['checks'].items() if not v])))
            assert result['passed']
        finally:
            for process in (client, fixture):
                if process is not None and process.poll() is None:
                    process.terminate()
                    process.wait(10)


if __name__ == '__main__':
    main()
