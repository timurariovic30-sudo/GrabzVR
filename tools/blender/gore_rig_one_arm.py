r"""Риг для статичной «однорукой» гориллы (Tripo) со скелетом целой гориллы (Tripo auto-rig).

Запуск (Blender 5.x, портативный лежит в C:/Users/goykh/Tools/Blender/...):
  blender -b --factory-startup -P tools/blender/gore_rig_one_arm.py -- \
      Assets/Art/Gore/Models/Gore_FullGorilla.glb Assets/Art/Gore/Models/Gore_OneArmGorilla.glb \
      Assets/Art/Gore/Models/Gore_OneArmGorilla_Rigged.glb [папка_для_превью]

1. Импорт обеих моделей (обе в Т-позе, размер нормирован Tripo).
2. Совмещение однорукой с целой: равномерный масштаб + сдвиг; старт по росту и центру головы,
   уточнение «обрезанным» ICP по целой горилле БЕЗ правой руки.
3. Перенос весов кожи с целой гориллы (правая рука удалена — мясной срез следует за ключицей и торсом)
   модификатором Data Transfer (nearest face interpolated); не больше 4 костей на вершину, нормализация.
4. Привязка к арматуре целой гориллы и экспорт GLB: арматура + однорукий меш (те же имена костей).
5. По желанию — превью: поза привязки и тестовая поза (левая рука поднята и согнута, голова повёрнута).
"""
import bpy, sys, os, math
import numpy as np
from mathutils import Vector, Matrix, kdtree

argv = sys.argv[sys.argv.index('--') + 1:]
full_glb, one_glb, out_glb = argv[0], argv[1], argv[2]
preview_dir = argv[3] if len(argv) > 3 else None

RIGHT_ARM_KEYS = ('R_Upperarm', 'R_Forearm', 'R_Hand', 'R_Elbow', 'R_Thumb', 'R_Index', 'R_Mid', 'R_Ring', 'R_Pinky')


def clear():
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete()


def import_glb(path):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    return [o for o in bpy.context.scene.objects if o not in before]


def world_verts(obj):
    mw = obj.matrix_world
    return np.array([tuple(mw @ v.co) for v in obj.data.vertices], dtype=np.float64)


clear()
full_objs = import_glb(full_glb)
arm = next(o for o in full_objs if o.type == 'ARMATURE')
full = next(o for o in full_objs if o.type == 'MESH')
one_objs = import_glb(one_glb)
one = next(o for o in one_objs if o.type == 'MESH')
for o in one_objs:
    if o is not one and o.type != 'MESH':
        bpy.data.objects.remove(o, do_unlink=True)

# --- right-arm mask of the full gorilla
F = world_verts(full)
gidx = {g.index: g.name for g in full.vertex_groups}
right_w = np.zeros(len(F))
for v in full.data.vertices:
    for ge in v.groups:
        if any(gidx[ge.group].startswith(k) for k in RIGHT_ARM_KEYS):
            right_w[v.index] += ge.weight
keep = right_w < 0.25
Fk = F[keep]
print(f'full verts {len(F)}, kept (no right arm) {len(Fk)}')

# --- initial alignment from height + head centroid (z up in Blender)
O = world_verts(one)
hF = F[:, 2].max() - F[:, 2].min()
hO = O[:, 2].max() - O[:, 2].min()
s = hF / hO
headF = F[F[:, 2] > F[:, 2].max() - 0.12 * hF].mean(axis=0)
headO = O[O[:, 2] > O[:, 2].max() - 0.12 * hO].mean(axis=0)
t = np.array([headF[0] - s * headO[0], headF[1] - s * headO[1], F[:, 2].min() - s * O[:, 2].min()])
print(f'initial s={s:.4f} t={t}')

kd = kdtree.KDTree(len(Fk))
for i, p in enumerate(Fk):
    kd.insert(Vector(p), i)
kd.balance()

for it in range(40):
    Ot = O * s + t
    idx = np.empty(len(Ot), dtype=np.int64)
    dist = np.empty(len(Ot))
    for i, p in enumerate(Ot):
        co, j, d = kd.find(Vector(p))
        idx[i] = j
        dist[i] = d
    # trimmed: ignore 20% worst pairs (shape differences, meat cut)
    thr = np.quantile(dist, 0.8)
    m = dist <= thr
    A = O[m]
    B = Fk[idx[m]]
    mA = A.mean(axis=0)
    mB = B.mean(axis=0)
    Ac = A - mA
    Bc = B - mB
    s_new = (Ac * Bc).sum() / (Ac * Ac).sum()
    t_new = mB - s_new * mA
    delta = abs(s_new - s) + np.linalg.norm(t_new - t)
    s, t = s_new, t_new
    if it % 5 == 0 or delta < 1e-7:
        print(f'icp {it}: s={s:.5f} t={np.round(t, 5)} meanDist={dist[m].mean():.5f} p80={thr:.5f}')
    if delta < 1e-7:
        break

# apply alignment to the one-arm mesh data (bake transform into vertices)
M = Matrix.Translation(Vector(t)) @ Matrix.Diagonal((s, s, s, 1.0))
one.data.transform(one.matrix_world)
one.matrix_world = Matrix.Identity(4)
one.data.transform(M)
one.data.update()

# --- weight source: copy of the full mesh without the right arm
src = full.copy()
src.data = full.data.copy()
src.name = 'WeightSource'
bpy.context.scene.collection.objects.link(src)
src.parent = None
src.matrix_world = full.matrix_world.copy()
for mod in list(src.modifiers):
    src.modifiers.remove(mod)
import bmesh
bm = bmesh.new()
bm.from_mesh(src.data)
bm.verts.ensure_lookup_table()
deform = bm.verts.layers.deform.verify()
to_del = []
for v in bm.verts:
    w = 0.0
    for gi, gw in v[deform].items():
        if any(gidx[gi].startswith(k) for k in RIGHT_ARM_KEYS):
            w += gw
    if w >= 0.25:
        to_del.append(v)
bmesh.ops.delete(bm, geom=to_del, context='VERTS')
bm.to_mesh(src.data)
bm.free()
# bake src transform so both live in world space
src.data.transform(src.matrix_world)
src.matrix_world = Matrix.Identity(4)

# create matching vertex groups on target
for g in full.vertex_groups:
    if g.name not in one.vertex_groups:
        one.vertex_groups.new(name=g.name)

bpy.context.view_layer.objects.active = one
for o in bpy.context.scene.objects:
    o.select_set(False)
one.select_set(True)
dt = one.modifiers.new('WeightTransfer', 'DATA_TRANSFER')
dt.object = src
dt.use_vert_data = True
dt.data_types_verts = {'VGROUP_WEIGHTS'}
dt.vert_mapping = 'POLYINTERP_NEAREST'
dt.layers_vgroup_select_src = 'ALL'
dt.layers_vgroup_select_dst = 'NAME'
bpy.ops.object.modifier_apply(modifier=dt.name)

# limit to 4 influences + normalize
bpy.ops.object.vertex_group_limit_total(group_select_mode='ALL', limit=4)
bpy.ops.object.vertex_group_normalize_all(group_select_mode='ALL', lock_active=False)

# stats
gi1 = {g.index: g.name for g in one.vertex_groups}
cnt = {}
unweighted = 0
for v in one.data.vertices:
    tot = 0.0
    for ge in v.groups:
        if ge.weight > 0.01:
            cnt[gi1[ge.group]] = cnt.get(gi1[ge.group], 0) + 1
            tot += ge.weight
    if tot < 0.5:
        unweighted += 1
print('one-arm weights:', ', '.join(f'{k}={cnt[k]}' for k in sorted(cnt) if any(x in k for x in ('Upperarm', 'Forearm', 'Hand', 'Clavicle', 'Head', 'Pelvis', 'Spine', 'Neck'))))
print('unweighted verts:', unweighted)

bpy.data.objects.remove(src, do_unlink=True)

# --- parent to armature
one.parent = arm
one.matrix_parent_inverse = arm.matrix_world.inverted()
am = one.modifiers.new('Armature', 'ARMATURE')
am.object = arm
one.name = 'OneArmGorilla'

# remove the full mesh, keep armature + one-arm mesh
bpy.data.objects.remove(full, do_unlink=True)


def render(name, pose=None):
    if not preview_dir:
        return
    os.makedirs(preview_dir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'TEXTURE'
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    cam = bpy.data.objects.get('PCam')
    if cam is None:
        cd = bpy.data.cameras.new('PCam')
        cd.type = 'ORTHO'
        cam = bpy.data.objects.new('PCam', cd)
        scene.collection.objects.link(cam)
    scene.camera = cam
    V = world_verts(one)
    c = (V.min(axis=0) + V.max(axis=0)) / 2
    size = (V.max(axis=0) - V.min(axis=0)).max()
    cam.data.ortho_scale = size * 1.25
    cam.location = Vector(c) + Vector((0, -3, 0))
    cam.rotation_euler = (math.radians(90), 0, 0)
    scene.render.filepath = os.path.join(preview_dir, name + '.png')
    bpy.ops.render.render(write_still=True)


render('onearm_bind')
# test pose: raise/bend the remaining (left) arm and turn the head
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='POSE')
pb = arm.pose.bones
if 'L_Upperarm' in pb:
    pb['L_Upperarm'].rotation_mode = 'XYZ'
    pb['L_Upperarm'].rotation_euler = (0, 0, math.radians(-50))
if 'L_Forearm' in pb:
    pb['L_Forearm'].rotation_mode = 'XYZ'
    pb['L_Forearm'].rotation_euler = (math.radians(70), 0, 0)
if 'Head' in pb:
    pb['Head'].rotation_mode = 'XYZ'
    pb['Head'].rotation_euler = (0, 0, math.radians(30))
bpy.ops.object.mode_set(mode='OBJECT')
bpy.context.view_layer.update()
render('onearm_testpose')
# back to rest for export
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='POSE')
for b in arm.pose.bones:
    b.rotation_mode = 'QUATERNION'
    b.rotation_quaternion = (1, 0, 0, 0)
    b.rotation_euler = (0, 0, 0)
    b.location = (0, 0, 0)
    b.scale = (1, 1, 1)
bpy.ops.object.mode_set(mode='OBJECT')

# --- export
for o in bpy.context.scene.objects:
    o.select_set(o in (arm, one))
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.gltf(filepath=out_glb, export_format='GLB', use_selection=True, export_skins=True,
                          export_animations=False, export_yup=True, export_apply=False)
print('exported', out_glb, f'scale={s:.5f} translate={np.round(t, 5)}')
