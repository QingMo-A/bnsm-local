"""Bind the original illustration and native skin evidence to the tested binaries."""
import datetime
import hashlib
import json
from pathlib import Path
import shutil
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'Verification/extreme-jin-skin'
GAME = ROOT / 'Builds/.staging/ExtremeJinSkin/WindowsBuild'

def sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()

def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))

def protocol(platform):
    rows = [json.loads(line) for line in (ROOT / f'Verification/extreme-jin-{platform}-protocol.log').read_text(encoding='utf-8-sig').splitlines()
            if line.startswith('{') and '"saveRoot"' in line]
    assert len(rows) == 2 and {r['skinId'] for r in rows} == {1900060002, 1900060003}
    assert all(r['passed'] and r['checks'] >= 17 and not r['productionSaveUsed'] for r in rows)
    return rows

native = read(ROOT / 'Verification/extreme-jin-skin-native-latest.json')
maid = read(ROOT / 'Verification/cosmetic-skin-native-latest.json')
assembly = sha(GAME / 'BnsmLocal_Data/Managed/Assembly-CSharp.dll')
for proof in (native, maid):
    assert proof['passed'] and proof['errors'] == 0 and proof['persistedPurchaseAndOriginal']
    assert all(proof['checks'].values()) and proof['clientAssemblySha256'] == assembly
    assert proof['serverCoreSha256'] == sha(ROOT / 'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll')
    for name, digest in proof['resourceHashes'].items():
        assert sha(GAME / name) == digest
for name in ('nativeDeckOpened', 'actualCombatUsesWornPortrait', 'combatRgbaShader', 'combatDeathUsesRgbaGray', 'combatAliveRestoresRgba', 'combatReturnKeepsOwnedSkin'):
    assert native['checks'][name]

art = ROOT / 'SourceArt/CosmeticSkins/LocalExtremeJinEmberDragon.png'
image = Image.open(art)
assert image.mode == 'RGBA' and image.size == (1024, 1536)
histogram = image.getchannel('A').histogram()
assert histogram[0] > image.width * image.height * .25 and sum(histogram[240:]) > image.width * image.height * .5
assert native['sourceArtSha256'] == sha(art)
handshake = read(ROOT / 'Verification/content-handshake-latest.json')
assert handshake['passed'] and handshake['windows']['checks'] >= 30 and handshake['android']['checks'] >= 30
assert handshake['windows']['coreSha256'] == sha(ROOT / 'Verification/BotWorldTests/bin/Release/net10.0/Bnsm.ServerCore.dll')
assert handshake['android']['coreSha256'] == sha(ROOT / 'Verification/EmbeddedServerTests/bin/Release/net10.0/Bnsm.EmbeddedServer.dll')

canonical = {
    'Builds/BnsmLocal-Windows-x64.zip': '8527129e9c643981f564ac88dc6ce6d391b38acfda1ac6ed8293aa0a6ad52f67',
    'Builds/Android-Integrated/BnsmLocal-integrated-arm64.apk': '503df090457029ae494656c4792b2f25c8f8fccfa516aa4eec49c29a0e08f9db',
}
assert all(sha(ROOT / name) == digest for name, digest in canonical.items())
source_files = [
    'Project/Assets/Scripts/Assembly-CSharp/LocalCosmeticSkins.cs',
    'Project/Assets/Scripts/Assembly-CSharp/LocalContentHandshake.cs',
    'Project/Assets/Scripts/Assembly-CSharp/BscCardInfoCardSkin.cs',
    'Project/Assets/Scripts/Assembly-CSharp/UiActCard.cs',
    'Project/Assets/Editor/LocalCosmeticSkinBuild.cs',
    'SourceArt/CosmeticSkins/LocalExtremeJinEmberDragon.png',
    'SourceArt/CosmeticSkins/extreme-jin-ember-dragon-source.json',
]
evidence = Path(native['evidence'])
for scene in ('shop-1280', 'worn-1280', 'viewer-1280', 'deck', 'combat'):
    shutil.copy2(evidence / f'LocalExtremeJinEmberDragon-{scene}.png', OUT / f'{scene}.png')
report = dict(passed=True, skinId=1900060003, ancestor=30161, name='玄烬龙君 千甄拳', priceDiamonds=2400,
              rulesRevision=17, desktopProtocol=protocol('desktop'), embeddedProtocol=protocol('embedded'),
              native=native, priorMaidNative=maid, handshake=handshake,
              sources={name: sha(ROOT / name) for name in source_files}, clientAssemblySha256=assembly,
              canonicalArtifacts=canonical, canonicalArtifactsUpdated=False,
              mobileDeviceVerified=False, productionSaveUsed=False, originalMinimiRetained=True,
              generatedWith='built-in image_gen', utc=datetime.datetime.now(datetime.timezone.utc).isoformat())
(OUT / 'latest.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps(dict(passed=True, nativeChecks=len(native['checks']), priorMaidChecks=len(maid['checks']),
                      protocolChecks=sum(r['checks'] for r in report['desktopProtocol'] + report['embeddedProtocol']),
                      canonicalArtifactsUpdated=False), ensure_ascii=False))
