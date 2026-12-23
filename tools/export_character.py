# Turns a rigged Blender model into assets/characters/<key>/model.bin, the format src/UI/ExtraCharacterSkin.cs reads.
# See "Adding a character" in CONTRIBUTING.md for how the model must be set up. Run from the repository folder:
#   blender -b -Y MyModel.blend -P tools/export_character.py -- <key>
import os
import struct
import sys

import bpy

# Every bone the model needs, and its parent. The names are the game's own.
PARENTS = {'C_Hips': None, 'C_Spine_0': 'C_Hips', 'C_Spine_1': 'C_Spine_0', 'C_Neck': 'C_Spine_1', 'C_Head': 'C_Neck'}
for s in 'LR':
    PARENTS.update({f'{s}_Clavicle': 'C_Spine_1', f'{s}_Arm': f'{s}_Clavicle', f'{s}_Elbow': f'{s}_Arm', f'{s}_Hand': f'{s}_Elbow',
                    f'{s}_Leg': 'C_Hips', f'{s}_Knee': f'{s}_Leg', f'{s}_Foot': f'{s}_Knee'})


def check(ok, message):
    if not ok:
        sys.exit('ERROR: ' + message)


def unity(v):  # Blender is Z up and faces -Y, Unity is Y up and faces +Z
    return -v[0], v[2], -v[1]


def text(s):
    b = s.encode('ascii')
    check(len(b) < 128, f'"{s}" is too long a name')
    return bytes([len(b)]) + b


def untransformed(o):
    return all(abs(o.matrix_world[r][c] - (r == c)) < 1e-4 for r in range(4) for c in range(4))


check('--' in sys.argv and len(sys.argv) > sys.argv.index('--') + 1, 'say which character: -- <key>')
key = sys.argv[sys.argv.index('--') + 1]
folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets', 'characters', key)
check(os.path.isdir(folder), f'make the folder assets/characters/{key} first, with its textures')

rigs = [o for o in bpy.data.objects if o.type == 'ARMATURE' and set(o.data.bones.keys()) == set(PARENTS)]
check(len(rigs) == 1, f'needs exactly one armature with exactly these bones: {", ".join(PARENTS)}')
rig = rigs[0]
check(untransformed(rig), f'{rig.name}: apply its location, rotation and scale')
for b in rig.data.bones:
    check((b.parent.name if b.parent else None) == PARENTS[b.name], f'{b.name} must be a child of {PARENTS[b.name]}')

bones = []


def add(bone, parent):  # a parent always comes before its children
    i = len(bones)
    bones.append((bone.name, parent, unity(bone.head_local)))
    for child in bone.children:
        add(child, i)


add(rig.data.bones['C_Hips'], -1)
index = {name: i for i, (name, _, _) in enumerate(bones)}
out = struct.pack('<i', len(bones))
for name, parent, head in bones:
    out += text(name) + struct.pack('<i3f', parent, *head)

meshes = [o for o in bpy.data.objects if o.type == 'MESH' and any(m.type == 'ARMATURE' and m.object == rig for m in o.modifiers)]
check(meshes, f'no mesh has an Armature modifier that points to {rig.name}')
out += struct.pack('<i', len(meshes))
for o in meshes:
    mesh = o.data
    check(untransformed(o), f'{o.name}: apply its location, rotation and scale')
    check(len(o.modifiers) == 1, f'{o.name}: apply every modifier except the Armature one')
    check(mesh.uv_layers.active, f'{o.name} has no UV map')
    mesh.calc_loop_triangles()
    uvs, normals = mesh.uv_layers.active.data, mesh.corner_normals

    weights = []  # per vertex: the 4 strongest bones, adding up to 1
    for v in mesh.vertices:
        g = [(x.weight, o.vertex_groups[x.group].name) for x in v.groups if x.weight > 1e-4]
        g = sorted(((w, index[n]) for w, n in g if n in index), reverse=True)[:4]
        total = sum(w for w, _ in g)
        check(total > 0, f'{o.name}: vertex {v.index} follows no bone')
        g = [(w / total, b) for w, b in g]
        weights.append(g + [(0, 0)] * (4 - len(g)))

    seen, vertices, triangles = {}, [], {}
    for t in mesh.loop_triangles:
        corners = []
        for l in t.loops:
            vi, n, uv = mesh.loops[l].vertex_index, normals[l].vector, uvs[l].uv
            k = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(uv.x, 5), round(uv.y, 5))
            if k not in seen:
                seen[k] = len(vertices)
                g = weights[vi]
                vertices.append(struct.pack('<8f4i4f', *unity(mesh.vertices[vi].co), *unity(n), uv.x, uv.y, *(b for _, b in g), *(w for w, _ in g)))
            corners.append(seen[k])
        triangles.setdefault(t.material_index, []).extend((corners[0], corners[2], corners[1]))  # unity() mirrors, so turn them around
    check(len(vertices) <= 65535, f'{o.name}: {len(vertices)} vertices once split at seams, the most is 65535')

    out += text(o.name) + struct.pack('<i', len(vertices)) + b''.join(vertices) + struct.pack('<i', len(triangles))
    for slot, corners in sorted(triangles.items()):
        check(slot < len(mesh.materials) and mesh.materials[slot], f'{o.name}: some faces have no material')
        texture = mesh.materials[slot].name.split('.')[0].lower() + '.png'
        check(os.path.isfile(os.path.join(folder, texture)), f'assets/characters/{key}/{texture} is missing')
        out += text(texture) + struct.pack(f'<i{len(corners)}i', len(corners), *corners)
    print(f'{o.name}: {len(vertices)} vertices, {len(mesh.loop_triangles)} triangles')

with open(os.path.join(folder, 'model.bin'), 'wb') as f:
    f.write(out)
print(f'Wrote assets/characters/{key}/model.bin, {len(out)} bytes')
if not os.path.isfile(os.path.join(folder, 'face.png')):
    print('Still to do: face.png')
