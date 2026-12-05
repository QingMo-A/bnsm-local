"""Convert the authored Unity mesh/skin export into a portable, rigged GLB."""
import json
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'Verification/qin-model-native/geometry.json'
TARGET = ROOT / 'Builds/.staging/QinModelPreview/QinYijue-Refined.glb'


def main():
    source = json.loads(SOURCE.read_text('utf-8-sig'))
    data = bytearray()
    gltf = dict(asset=dict(version='2.0', generator='QingMo Qin model authoring'), scene=0,
                scenes=[dict(nodes=[0])], nodes=[], meshes=[], skins=[], materials=[], textures=[],
                images=[], samplers=[dict(magFilter=9729, minFilter=9987, wrapS=33071, wrapT=33071)],
                bufferViews=[], accessors=[], extensionsUsed=['KHR_materials_unlit'], animations=[])

    def view(raw, target=None):
        data.extend(b'\0' * (-len(data) % 4))
        item = dict(buffer=0, byteOffset=len(data), byteLength=len(raw))
        if target:
            item['target'] = target
        index = len(gltf['bufferViews'])
        gltf['bufferViews'].append(item)
        data.extend(raw)
        return index

    def accessor(values, width, kind, target=None, bounds=False):
        code = {5126:'f', 5123:'H', 5125:'I'}[kind]
        raw = struct.pack('<' + code * len(values), *values)
        item = dict(bufferView=view(raw, target), componentType=kind, count=len(values)//width,
                    type={1:'SCALAR', 2:'VEC2', 3:'VEC3', 4:'VEC4', 16:'MAT4'}[width])
        if bounds:
            item['min'] = [min(values[c::width]) for c in range(width)]
            item['max'] = [max(values[c::width]) for c in range(width)]
        index = len(gltf['accessors']); gltf['accessors'].append(item)
        return index

    def reflect(values, width=3):
        return [(-v if i%width == 0 else v) for i,v in enumerate(values)]

    for node in source['nodes']:
        rotation = node['rotation']
        item = dict(name=node['name'], translation=reflect(node['position']),
                    rotation=[rotation[0], -rotation[1], -rotation[2], rotation[3]], scale=node['scale'])
        gltf['nodes'].append(item)
    for i,node in enumerate(source['nodes']):
        if node['parent'] >= 0:
            gltf['nodes'][node['parent']].setdefault('children', []).append(i)
    # The recovered authoring rig uses centimetres.
    gltf['nodes'][0]['scale'] = [v * .01 for v in gltf['nodes'][0]['scale']]

    texture_ids = {}
    for mesh in source['meshes']:
        normals = []
        for i in range(0, len(mesh['normals']), 3):
            n = mesh['normals'][i:i+3]
            magnitude = math.sqrt(sum(v*v for v in n))
            normals.extend([v/magnitude for v in n] if magnitude > 1e-12 else [0,1,0])
        attrs = dict(POSITION=accessor(reflect(mesh['vertices']), 3, 5126, 34962, True),
                     NORMAL=accessor(reflect(normals), 3, 5126, 34962),
                     TEXCOORD_0=accessor([v if i%2 == 0 else 1-v for i,v in enumerate(mesh['uv'])], 2, 5126, 34962))
        if mesh.get('colors'):
            attrs['COLOR_0'] = accessor(mesh['colors'], 4, 5126, 34962)
        if mesh['bones']:
            attrs['JOINTS_0'] = accessor(mesh['joints'], 4, 5123, 34962)
            attrs['WEIGHTS_0'] = accessor(mesh['weights'], 4, 5126, 34962)
        primitives = []
        for sub in mesh['parts']:
            name = sub['texture'] + '.png'
            candidates = [ROOT / 'Project/Assets/Resources/LocalModels/QinYijue' / name,
                          ROOT / 'Project/Assets/Texture2D' / name]
            texture = str(next(p for p in candidates if p.is_file()).resolve())
            if texture not in texture_ids:
                raw = Path(texture).read_bytes()
                image_id = len(gltf['images'])
                gltf['images'].append(dict(bufferView=view(raw), mimeType='image/png', name=Path(texture).name))
                texture_ids[texture] = len(gltf['textures'])
                gltf['textures'].append(dict(sampler=0, source=image_id))
            material = len(gltf['materials'])
            gltf['materials'].append(dict(name=sub['name'], doubleSided=True, alphaMode='BLEND' if sub['transparent'] else 'MASK',
                pbrMetallicRoughness=dict(baseColorTexture=dict(index=texture_ids[texture]), metallicFactor=0, roughnessFactor=1),
                extensions={'KHR_materials_unlit':{}}))
            triangles = sub['triangles']
            reversed_triangles = [triangles[i + c] for i in range(0,len(triangles),3) for c in (0,2,1)]
            primitives.append(dict(attributes=attrs, indices=accessor(reversed_triangles,1,5123,34963), material=material))
        node = gltf['nodes'][mesh['node']]
        node['mesh'] = len(gltf['meshes']); gltf['meshes'].append(dict(name=mesh['name'], primitives=primitives))
        if mesh['bones']:
            # Unity bind poses are flattened by columns, as required by glTF.
            binds = [v * (-1 if ((i%16)//4 == 0) != (i%4 == 0) else 1) for i,v in enumerate(mesh['bindposes'])]
            node['skin'] = len(gltf['skins'])
            gltf['skins'].append(dict(name=mesh['name']+' rig', joints=mesh['bones'], inverseBindMatrices=accessor(binds,16,5126)))
            # Skin matrices already include the mesh's authored bind-space transform.
            # Put this node at scene root with identity TRS, as glTF renderers require.
            parent = source['nodes'][mesh['node']]['parent']
            if parent >= 0:
                gltf['nodes'][parent]['children'].remove(mesh['node'])
                if not gltf['nodes'][parent]['children']:
                    del gltf['nodes'][parent]['children']
            node.update(translation=[0,0,0], rotation=[0,0,0,1], scale=[1,1,1])
            gltf['scenes'][0]['nodes'].append(mesh['node'])

    for motion in source.get('motions', []):
        animation = dict(name=motion['name'], channels=[], samplers=[])
        times = accessor(motion['times'],1,5126,bounds=True)
        for track in motion['tracks']:
            for path, key, width in [('translation','positions',3),('rotation','rotations',4)]:
                values = track[key]
                if width == 3:
                    values = reflect(values)
                else:
                    values = [(-v if i%4 in (1,2) else v) for i,v in enumerate(values)]
                sampler = len(animation['samplers'])
                animation['samplers'].append(dict(input=times, output=accessor(values,width,5126), interpolation='LINEAR'))
                animation['channels'].append(dict(sampler=sampler, target=dict(node=track['node'],path=path)))
        gltf['animations'].append(animation)

    if not gltf['animations']:
        del gltf['animations']
    gltf['buffers'] = [dict(byteLength=len(data))]
    encoded = json.dumps(gltf,ensure_ascii=False,separators=(',',':')).encode()
    encoded += b' ' * (-len(encoded)%4)
    data.extend(b'\0' * (-len(data)%4))
    result = struct.pack('<III',0x46546c67,2,12+8+len(encoded)+8+len(data))
    result += struct.pack('<I4s',len(encoded),b'JSON')+encoded
    result += struct.pack('<I4s',len(data),b'BIN\0')+data
    TARGET.parent.mkdir(exist_ok=True)
    TARGET.write_bytes(result)
    assert all(math.isfinite(v) for m in source['meshes'] for v in m['vertices'])
    print('Rigged GLB:',str(TARGET),len(result),'bytes;',len(gltf.get('animations', [])),'motions')


if __name__ == '__main__':
    main()
