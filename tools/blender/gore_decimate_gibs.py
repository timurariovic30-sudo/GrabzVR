r"""Упрощение мелких ошмётков Tripo для Quest (Blender 5.x, портативный: C:/Users/goykh/Tools/Blender/...).

  blender -b --factory-startup -P tools/blender/gore_decimate_gibs.py -- <папка_вывода> <модель.glb>:<треугольников> ...

Пример:
  ... -- Assets/Art/Gore/Models/Gibs Assets/Art/Gore/Models/Gore_Gib_Finger.glb:600 Assets/Art/Gore/Models/Gore_Gib_Hand.glb:1500

Каждая модель: импорт → Decimate (Collapse, треугольники, UV сохраняются) до заданного числа треугольников →
экспорт GLB с текстурой в <папка_вывода>/<имя>_LP.glb. Исходники не меняются.
"""
import bpy, sys, os

argv = sys.argv[sys.argv.index('--') + 1:]
out_dir = argv[0]
jobs = argv[1:]
os.makedirs(out_dir, exist_ok=True)


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


for job in jobs:
    path, target = job.rsplit(':', 1)
    target = int(target)
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete()
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    for obj in meshes:
        before = tri_count(obj)
        if before > target:
            bpy.context.view_layer.objects.active = obj
            mod = obj.modifiers.new('Decimate', 'DECIMATE')
            mod.decimate_type = 'COLLAPSE'
            mod.ratio = max(0.01, target / before)
            mod.use_collapse_triangulate = True
            bpy.ops.object.modifier_apply(modifier=mod.name)
        print(f'{os.path.basename(path)}: {before} -> {tri_count(obj)} треугольников')
    name = os.path.splitext(os.path.basename(path))[0] + '_LP.glb'
    for o in bpy.context.scene.objects:
        o.select_set(o.type == 'MESH')
    bpy.ops.export_scene.gltf(filepath=os.path.join(out_dir, name), export_format='GLB', use_selection=True,
                              export_animations=False, export_yup=True)
    print('exported', name)
