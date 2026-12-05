"""Validate and pack API-v1 data mods. No game or server compilation is involved."""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import re
import struct
import tempfile
from zipfile import ZipFile, ZIP_DEFLATED

API = json.loads(Path(__file__).with_name('data-mod-api-v1.json').read_text('utf-8'))
REQUIREMENT = 'qingmo.data-mods'
MAX_RULES = 8 * 1024 * 1024
MAX_IMAGE = 64 * 1024 * 1024
IDENTITY = {'Card': 'Id', 'Skill': 'Id', 'Effect': 'Id', 'Enchant': 'SkillEnchantGroupID', 'Transcendence': 'CardId'}
FLAGS = {'Card': {'HideRelations', 'ExcludeCompetitive', 'RefillSpiritOnRevive', 'NoUniversalFragments', 'UseNativeGrowth'},
         'Skill': {'IncludeChilledCaster', 'NativeBeliefTooltip'}, 'Effect': {'DispelGuard', 'OpeningImmunity'}}


def unique(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError('Duplicate JSON property')
    return result


def parse(raw):
    return json.loads(raw.decode('utf-8-sig') if isinstance(raw, bytes) else raw, object_pairs_hook=unique,
                      parse_constant=lambda value: (_ for _ in ()).throw(ValueError('Nonfinite JSON number')))


def fields(value, required, optional=()):
    if not isinstance(value, dict) or not set(required) <= value.keys() or value.keys() - set(required) - set(optional):
        raise ValueError('Missing, duplicate or unknown fields')


def integer(value, minimum=0, maximum=2**31 - 1):
    if type(value) is not int or not minimum <= value <= maximum:
        raise ValueError('Invalid integer')


def manifest(mod):
    fields(mod, ('Id', 'Version', 'Requires', 'RequiresVersion', 'Patches', 'Data'), ('Disabled',))
    if not isinstance(mod['Id'], str) or len(mod['Id']) > 80 or not re.fullmatch(r'[a-z][a-z0-9-]*(?:\.[a-z0-9][a-z0-9-]*)+', mod['Id']) or mod['Id'] in ('qingmo.base', 'qingmo.hong'):
        raise ValueError('Invalid mod ID')
    integer(mod['Version'], 1)
    if mod['Requires'] != REQUIREMENT or mod['RequiresVersion'] not in (1, 2) or mod['Patches'] != []:
        raise ValueError('Unsupported data-mod API')
    fields(mod['Data'], ('Rules', 'Assets'))
    if not isinstance(mod['Data']['Assets'], list) or len(mod['Data']['Assets']) > 64:
        raise ValueError('Invalid asset list')
    names = {'manifest.json'}
    for image, file in [(False, mod['Data']['Rules']), *((True, file) for file in mod['Data']['Assets'])]:
        fields(file, ('Path', 'Sha256', 'Bytes'), ('Width', 'Height'))
        name = file['Path']
        if not isinstance(name, str) or not re.fullmatch(r'[a-zA-Z0-9][a-zA-Z0-9_./-]{0,159}', name) or any(part in ('', '.', '..') for part in name.split('/')) or name.lower() in names:
            raise ValueError('Unsafe, duplicate or reserved archive path')
        names.add(name.lower())
        if not isinstance(file['Sha256'], str) or not re.fullmatch('[0-9a-f]{64}', file['Sha256']):
            raise ValueError('Invalid SHA-256')
        integer(file['Bytes'], 1, MAX_IMAGE if image else MAX_RULES)
        width, height = file.get('Width', 0), file.get('Height', 0)
        if image:
            integer(width, 1, 8192); integer(height, 1, 8192)
            if not name.endswith('.png') or width * height > 32 * 1024 * 1024:
                raise ValueError('Invalid PNG dimensions')
        elif not name.endswith('.json') or width != 0 or height != 0:
            raise ValueError('Invalid rules descriptor')


def scalar(value, kind):
    if not isinstance(value, str) or len(value) > 8192:
        raise ValueError('Rule values must be strings')
    if kind == 'String':
        return
    if kind == 'Boolean':
        if value.lower() not in ('true', 'false'):
            raise ValueError('Invalid Boolean')
    elif kind in ('Int32', 'UInt32', 'Int64', 'UInt64'):
        limits = {'Int32': (-2**31, 2**31-1), 'UInt32': (0, 2**32-1), 'Int64': (-2**63, 2**63-1), 'UInt64': (0, 2**64-1)}
        if not re.fullmatch(r'[+-]?[0-9]+', value) or not limits[kind][0] <= int(value) <= limits[kind][1]:
            raise ValueError('Integer overflow')
    elif kind in ('Single', 'Double'):
        number = float(value)
        if not math.isfinite(number) or abs(number) > (3.402823466e38 if kind == 'Single' else 1.7976931348623157e308):
            raise ValueError('Nonfinite or overflowing number')
    elif kind in API['Enums']:
        if value not in API['Enums'][kind] and value not in {'0', *(str(number) for number in API['Enums'][kind].values())}:
            raise ValueError('Unknown enum value')
    else:
        raise ValueError('Unsupported field type')


def document(data, api_version=2):
    fields(data, ('Schema', 'Rows'), ('Policies', 'Portraits', 'Skins'))
    if data['Schema'] != 1 or not isinstance(data['Rows'], list) or len(data['Rows']) > 4096:
        raise ValueError('Unsupported rules schema')
    keys = set(); total = 0
    for row in data['Rows']:
        fields(row, ('Table', 'Id', 'Fields'), ('TemplateId',))
        table = row['Table']; integer(row['Id'], 1); integer(row.get('TemplateId', 0))
        key = table, row['Id']
        if table not in API['Tables'] or key in keys or not isinstance(row['Fields'], list) or len(row['Fields']) > 2048:
            raise ValueError('Unknown or duplicate table row')
        keys.add(key); paths = set(); total += len(row['Fields'])
        if total > 60000:
            raise ValueError('Too many rule fields')
        for field in row['Fields']:
            fields(field, ('Path',), ('Value', 'Values'))
            path = field['Path']
            if not isinstance(path, str) or len(path) > 180 or path in paths or path == IDENTITY[table] or not re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*(?:\[[0-9]{1,3}\])?(?:\.[A-Za-z][A-Za-z0-9_]*(?:\[[0-9]{1,3}\])?){0,4}', path):
                raise ValueError('Unsafe or duplicate field path')
            paths.add(path)
            if any(int(index) > 255 for index in re.findall(r'\[([0-9]+)\]', path)):
                raise ValueError('Unbounded list index')
            normalized = re.sub(r'\[[0-9]+\]', '[]', path)
            kind = API['Tables'][table].get(normalized)
            if kind is None and normalized.endswith('[]'):
                kind = API['Tables'][table].get(normalized[:-2])
                if kind and kind.startswith('List:'):
                    kind = kind[5:]
            if not kind or ('Value' in field) == ('Values' in field):
                raise ValueError('Unknown field or missing value')
            if kind.startswith('List:'):
                if not isinstance(field.get('Values'), list) or len(field['Values']) > 256:
                    raise ValueError('Invalid list value')
                for value in field['Values']: scalar(value, kind[5:])
            else:
                scalar(field.get('Value'), kind)
    keys.clear()
    policies = data.get('Policies', [])
    if not isinstance(policies, list) or len(policies) > 4096:
        raise ValueError('Invalid policy list')
    for policy in policies:
        fields(policy, ('Table', 'Id'), ('Flags', 'VoiceCardId', 'Background'))
        integer(policy['Id'], 1); integer(policy.get('VoiceCardId', 0))
        key = policy['Table'], policy['Id']; flags = policy.get('Flags', [])
        if policy['Table'] not in FLAGS or key in keys or not isinstance(flags, list) or len(flags) != len(set(flags)) or set(flags) - FLAGS[policy['Table']]:
            raise ValueError('Invalid, duplicate or unsupported policy')
        keys.add(key)
        if policy.get('VoiceCardId', 0) and policy['Table'] != 'Card':
            raise ValueError('Voice source requires a card')
        bg = policy.get('Background', '')
        if bg and (policy['Table'] != 'Skill' or len(bg) > 80 or not re.fullmatch(r'SKILLBG_[A-Z0-9_]+', bg)):
            raise ValueError('Invalid skill background')
    portraits = data.get('Portraits', [])
    if not isinstance(portraits, list) or len(portraits) > 128:
        raise ValueError('Invalid portrait list')
    keys.clear()
    for art in portraits:
        if not isinstance(art['Cards'], list) or not 1 <= len(art['Cards']) <= 64:
            raise ValueError('Invalid portrait targets')
        for card in art['Cards']:
            integer(card, 1)
            if card in keys: raise ValueError('Conflicting portrait')
            keys.add(card)
    skins = data.get('Skins', [])
    if not isinstance(skins, list) or len(skins) > 32 or (skins and api_version < 2):
        raise ValueError('Skins require data-mod API 2')
    skin_ids = set()
    for skin in skins:
        fields(skin, ('Id', 'Ancestor', 'Price', 'Health', 'MoveResist', 'Name', 'Credit', 'Art'), ('Model',))
        integer(skin['Id'], 1900061000, 1900099999)
        integer(skin['Ancestor'], 1)
        integer(skin['Price'], 1, 1000000)
        integer(skin['Health'], 0, 100000)
        integer(skin['MoveResist'], 0, 100)
        if skin['Id'] in skin_ids or not isinstance(skin['Name'], str) or not skin['Name'].strip() or len(skin['Name']) > 48 or not isinstance(skin['Credit'], str) or len(skin['Credit']) > 64:
            raise ValueError('Invalid or duplicate skin')
        skin_ids.add(skin['Id'])
        if 'Model' in skin:
            model = skin['Model']
            fields(model, ('Mesh', 'Groups', 'Colors'), ('Atlas',))
            if not isinstance(model['Colors'], list) or not 1 <= len(model['Colors']) <= 8 or any(not isinstance(c, str) or not re.fullmatch('[0-9a-fA-F]{6}', c) for c in model['Colors']):
                raise ValueError('Invalid outfit palette')
            if not re.fullmatch('[A-Za-z0-9_]{1,64}', model['Mesh']) or not re.fullmatch(rf'[0-{len(model["Colors"])}-]{{1,16000}}', model['Groups']):
                raise ValueError('Invalid outfit groups')
    for art, base in [(art, True) for art in portraits] + [(skin['Art'], False) for skin in skins]:
        required = ('Image', 'Frame', 'Selected', 'Detail', 'Attack', 'Viewer', 'Avatar')
        fields(art, required + (('Cards',) if base else ()), ('ViewerImage', 'ThumbnailImage', 'FitDetail'))
        for mode in ('Frame', 'Selected', 'Detail', 'Attack', 'Viewer', 'Avatar'):
            rect = art[mode]
            if not isinstance(rect, list) or len(rect) != 4 or any(type(x) not in (int, float) or not math.isfinite(x) for x in rect) or rect[0] < 0 or rect[1] < 0 or rect[2] <= 0 or rect[3] <= 0:
                raise ValueError('Invalid portrait rectangle')
            if mode != 'Avatar' and (rect[0] + rect[2] > 1.00001 or rect[1] + rect[3] > 1.00001):
                raise ValueError('Portrait crop exceeds image')


def verify_file(file, raw):
    if len(raw) != file['Bytes'] or hashlib.sha256(raw).hexdigest() != file['Sha256']:
        raise ValueError('File length/hash mismatch: ' + file['Path'])
    if file.get('Width', 0):
        if len(raw) < 33 or raw[:16] != b'\x89PNG\r\n\x1a\n\0\0\0\rIHDR' or struct.unpack('>II', raw[16:24]) != (file['Width'], file['Height']):
            raise ValueError('PNG header/dimensions mismatch')


def archive(mod, read, names):
    manifest(mod)
    files = [mod['Data']['Rules'], *mod['Data']['Assets']]
    if sorted(names) != sorted(['manifest.json', *(file['Path'] for file in files)]):
        raise ValueError('Archive entries differ from manifest')
    for file in files:
        raw = read(file['Path']); verify_file(file, raw)
        if file is mod['Data']['Rules']:
            rules = parse(raw); document(rules, mod['RequiresVersion'])
            assets = {asset['Path']: asset for asset in mod['Data']['Assets']}
            for portrait in [*rules.get('Portraits', []), *(skin['Art'] for skin in rules.get('Skins', []))]:
                for image in (portrait['Image'], portrait.get('ViewerImage') or portrait['Image'], portrait.get('ThumbnailImage') or portrait['Image']):
                    if image not in assets: raise ValueError('Portrait asset not declared')
                thumb = assets[portrait.get('ThumbnailImage') or portrait['Image']]
                x, y, width, height = portrait['Avatar']
                if x + width > thumb['Width'] or y + height > thumb['Height']: raise ValueError('Avatar crop exceeds image')
            for skin in rules.get('Skins', []):
                model_atlas = skin.get('Model', {}).get('Atlas')
                if model_atlas:
                    atlas = assets.get(model_atlas)
                    if atlas is None or atlas['Width'] > 2048 or atlas['Height'] > 2048 or atlas['Width'] % 2:
                        raise ValueError('Invalid or undeclared model atlas')


def pack(source, output):
    source = source.resolve(); path = source / 'manifest.json'
    mod = parse(path.read_bytes())
    # Validate paths before resolving or reading anything named by the package.
    manifest(mod)
    for file in [mod['Data']['Rules'], *mod['Data']['Assets']]:
        target = (source / file['Path']).resolve()
        if not target.is_relative_to(source): raise ValueError('Asset outside package source')
        raw = target.read_bytes()
        file.update(Bytes=len(raw), Sha256=hashlib.sha256(raw).hexdigest())
        if file in mod['Data']['Assets']:
            if len(raw) < 33 or raw[:16] != b'\x89PNG\r\n\x1a\n\0\0\0\rIHDR':
                raise ValueError('Invalid PNG header: ' + file['Path'])
            file['Width'], file['Height'] = struct.unpack('>II', raw[16:24])
    archive(mod, lambda name: (source / name).read_bytes(), ['manifest.json', mod['Data']['Rules']['Path'], *(file['Path'] for file in mod['Data']['Assets'])])
    encoded = json.dumps(mod, ensure_ascii=False, indent=2) + '\n'
    if len(encoded.encode('utf-8')) > 65536: raise ValueError('Manifest metadata exceeds 64 KiB')
    path.write_text(encoded, 'utf-8')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=output.parent, suffix='.pending', delete=False) as temporary:
        pending = Path(temporary.name)
    try:
        with ZipFile(pending, 'w', compression=ZIP_DEFLATED) as zip:
            zip.writestr('manifest.json', encoded)
            for file in [mod['Data']['Rules'], *mod['Data']['Assets']]: zip.write(source / file['Path'], file['Path'])
        os.replace(pending, output)
    finally: pending.unlink(missing_ok=True)
    print(json.dumps({'package': str(output), 'version': mod['Version'], 'bytes': output.stat().st_size,
                      'sha256': hashlib.sha256(output.read_bytes()).hexdigest()}, ensure_ascii=False))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    pack(args.source, args.output)
