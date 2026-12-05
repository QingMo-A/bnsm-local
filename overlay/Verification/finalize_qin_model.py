"""Keep a small, validated model deliverable and its actual native preview evidence."""
import hashlib
import datetime
import json
import os
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1]


def sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def main():
    native = json.loads((ROOT / 'Verification/qin-model-native-latest.json').read_text())
    geometry = json.loads((ROOT / 'Verification/qin-model/geometry-validation.json').read_text())
    gltf = json.loads((ROOT / 'Verification/qin-model/gltf-validation.json').read_text())
    mesh_report = json.loads((ROOT / 'Verification/qin-model/mesh-report.json').read_text())
    assert native['passed'] and len(native['checks']) >= 25 and all(native['checks'].values())
    assert geometry['passed'] and gltf['issues']['numErrors'] == 0
    for relative, digest in native['sources'].items():
        assert sha(ROOT / relative) == digest
    for relative, digest in native['originalSources'].items():
        assert sha(ROOT / relative) == digest
    assert native['modelStatistics']['vertices'] == mesh_report['refinedVertices']
    assert native['modelStatistics']['triangles'] == mesh_report['refinedTriangles']
    registry_path = ROOT / 'Builds/latest-artifacts.json'
    registry = json.loads(registry_path.read_text('utf-8-sig'))
    protected = dict(windows=dict(path=registry['windows']['archive'],sha256=registry['windows']['archiveSha256']),
                     android=dict(path=registry['integratedTrial']['apk'],sha256=registry['integratedTrial']['sha256']),
                     ubuntu=dict(path=registry['ubuntuDedicated']['archive'],sha256=registry['ubuntuDedicated']['sha256']))
    for artifact in protected.values():
        assert sha(artifact['path']) == artifact['sha256']
    source = ROOT / 'Builds/.staging/QinModelPreview/QinYijue-Refined.glb'
    magic,version,length = struct.unpack('<III',source.read_bytes()[:12])
    assert magic == 0x46546c67 and version == 2 and length == source.stat().st_size
    target = ROOT / 'Builds/Models/QinYijue-Refined.glb'
    target.parent.mkdir(exist_ok=True)
    os.replace(source,target)
    item = dict(path=str(target),sha256=sha(target),bytes=target.stat().st_size,
                ancestor=20101,model='3DCH2101',revision=2,vertices=mesh_report['refinedVertices'],triangles=mesh_report['refinedTriangles'],bones=38,
                nativeChecks=len(native['checks']),geometryChecks=len(geometry['checks']),
                mobileDeviceVerified=False,officialClientPackagesReplaced=False,
                preview=str(ROOT/'Verification/qin-model-native/qin-refined-model.png'))
    registry['qinModelPreview'] = item
    registry['updatedUtc'] = datetime.datetime.now(datetime.timezone.utc).isoformat()
    temporary = registry_path.with_suffix('.json.tmp')
    temporary.write_text(json.dumps(registry,ensure_ascii=False,indent=2),'utf-8')
    os.replace(temporary,registry_path)
    report = dict(passed=True,model=item,artifacts={**protected,'model':dict(path=str(target),sha256=item['sha256'])},
                  sources=native['sources'],
                  nativeEvidence=str(ROOT/'Verification/qin-model-native-latest.json'),
                  gltfValidatorErrors=0,originalAssetsPreserved=True)
    (ROOT/'Verification/qin-model-release-latest.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf-8')
    print(json.dumps(item,ensure_ascii=False,indent=2))


if __name__ == '__main__':
    main()
