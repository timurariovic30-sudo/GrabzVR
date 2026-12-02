# Сборка модели игрока Gorilla_V4 из исходника Tripo (Blender 5.x, без интерфейса):
#   blender -b --factory-startup -P build_gorilla_v4.py
# Необязательно: GV4_NPZ=<папка> — сохранить позы (привязка / «экшен») в .npz для контрольных рендеров.
#
# Что делает (форма тела, головы и лица — исходные из Tripo):
#  1) сшивает вершины (glb пришёл «рассыпанным» по швам), делит на части: тело, грудь, уши, глаза;
#  2) глаза: плотные колпачки (~3700 треугольников каждый) упрощаются до ~160, центр сферы глаза = шарнир взгляда;
#  3) рот: тонкая полоска граней на дне борозды губ удаляется — получается разрез от угла до угла;
#     за ним тёмная полость рта и язык (челюсть Jaw открывает рот);
#  4) кисти: тонкие 4 пальца + большой срезаются по запястью, вместо них — тёмно-серая кисть из ладони,
#     большого и двух толстых пальцев (по 3 фаланги, слегка согнуты к ладони);
#  5) скелет в именах Gorilla_Final (Hips → Spine → Chest → Neck → Head, Jaw, Left_Eye/Right_Eye,
#     Left_Shoulder → UpperArm → LowerArm → Hand, пальцы Thumb/Index/Middle × Proximal/Intermediate/Distal(+End),
#     Breath — дыхание груди); веса: тело — тепловые (Blender), лицо, кисти, глаза — по формулам;
#  6) текстура 1024: исходный атлас 512 без пересэмплинга + плашки кистей и рта. Шерсть в RGB — серая (яркость),
#     в альфе — маска шерсти: URP Lit красит её detail-картой (цвет шерсти игрока = 4×4 текстура).
#     Под глазами перерисованы закрытые веки (видны при моргании: глаз сплющивается);
#  7) меш делится на Body и Head (голова — слой LocalHead в Unity), экспорт ../Gorilla_V4.fbx и ../Textures/*.png.
import bpy, bmesh, math, os, sys, heapq, json
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "Gorilla_V4_Tripo.glb")
OUT_FBX = os.path.abspath(os.path.join(HERE, "..", "Gorilla_V4.fbx"))
TEX_DIR = os.path.abspath(os.path.join(HERE, "..", "Textures"))
NPZ = os.environ.get("GV4_NPZ")
os.makedirs(TEX_DIR, exist_ok=True)

def G(x, y, z): return Vector((x, -z, y))          # координаты glTF (x, y вверх, z вперёд) → Blender
def g(v): return Vector((v.x, v.z, -v.y))          # Blender → glTF
def smooth(e0, e1, x):
    t = min(1.0, max(0.0, (x - e0) / (e1 - e0))) if e1 != e0 else (1.0 if x >= e1 else 0.0)
    return t * t * (3 - 2 * t)
def np_smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t)

# ============================================================================ 1) импорт, сшивка, части
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=SRC)
src = next(o for o in bpy.data.objects if o.type == "MESH")
img_src = next(im for im in bpy.data.images if im.size[0] > 0)
bm = bmesh.new(); bm.from_mesh(src.data); bm.transform(src.matrix_world)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
bm.faces.ensure_lookup_table(); bm.verts.ensure_lookup_table(); bm.faces.index_update()
print(f"WELD verts {len(bm.verts)} faces {len(bm.faces)}")

def islands_of(b):
    seen, out = set(), []
    for f in b.faces:
        if f.index in seen: continue
        st, isl = [f], []; seen.add(f.index)
        while st:
            h = st.pop(); isl.append(h.index)
            for e in h.edges:
                for k in e.link_faces:
                    if k.index not in seen: seen.add(k.index); st.append(k)
        out.append(isl)
    return out

isl = islands_of(bm)
EYE_C = {+1: Vector((0.0419, 0.863, 0.0609)), -1: Vector((-0.0326, 0.8621, 0.0603))}  # центры сфер глаз (glTF)
parts = {"body": [], "chest": [], "ears": [], "eyeL": [], "eyeR": []}
for fs in isl:
    c = sum((g(bm.faces[i].calc_center_median()) for i in fs), Vector()) / len(fs)
    ys = [g(v.co).y for i in fs for v in bm.faces[i].verts]
    if len(fs) > 2000 and abs(c.x) < 0.07 and 0.83 < c.y < 0.9: parts["eyeL" if c.x > 0.004 else "eyeR"] += fs
    elif abs(c.x) > 0.08 and 0.8 < c.y < 0.92 and len(fs) < 200: parts["ears"] += fs
    elif abs(c.x) < 0.05 and 0.35 < c.y < 0.65 and c.z > 0.02 and max(ys) - min(ys) < 0.5: parts["chest"] += fs
    else: parts["body"] += fs
print("PARTS", {k: len(v) for k, v in parts.items()})
assert all(parts[k] for k in parts), "не нашли все части модели"

CX = 0.005                                         # середина лица по X (лицо Tripo чуть смещено)

def part_obj(name, fidx):
    keep = set(fidx)
    b2 = bm.copy(); b2.faces.ensure_lookup_table()
    bmesh.ops.delete(b2, geom=[f for f in b2.faces if f.index not in keep], context="FACES")
    bmesh.ops.delete(b2, geom=[v for v in b2.verts if not v.link_faces], context="VERTS")
    me = bpy.data.meshes.new(name); b2.to_mesh(me); b2.free()
    ob = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(ob); return ob

OB = {k: part_obj(k, v) for k, v in parts.items()}
bm.free()
bpy.data.objects.remove(src)

# ============================================================================ 2) текстура: атлас 1024
W0, H0 = img_src.size
px = np.empty(W0 * H0 * 4, np.float32); img_src.pixels.foreach_get(px); px = px.reshape(H0, W0, 4)[..., :3].copy()
def to_lin(c): return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def to_srgb(c): c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)

def raster_faces(ob, faces_pred, paint):
    """Для граней ob (по UV исходного атласа) вызывает paint(ix, iy, pos3d_glTF) на тексели внутри треугольника."""
    me = ob.data; uvl = me.uv_layers.active.data
    for poly in me.polygons:
        vs = [me.vertices[i].co for i in poly.vertices]
        if not faces_pred([g(v) for v in vs]): continue
        uvs = [uvl[li].uv for li in poly.loop_indices]
        for k in range(1, len(vs) - 1):
            tri = (0, k, k + 1)
            U = np.array([[uvs[t].x * W0, uvs[t].y * H0] for t in tri]); Pp = np.array([tuple(g(vs[t])) for t in tri])
            x0, x1 = int(max(0, np.floor(U[:, 0].min()))), int(min(W0 - 1, np.ceil(U[:, 0].max())))
            y0, y1 = int(max(0, np.floor(U[:, 1].min()))), int(min(H0 - 1, np.ceil(U[:, 1].max())))
            if x1 < x0 or y1 < y0: continue
            xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
            (ax, ay), (bx, by), (cx_, cy) = U
            den = (by - cy) * (ax - cx_) + (cx_ - bx) * (ay - cy)
            if abs(den) < 1e-9: continue
            w0 = ((by - cy) * (xs - cx_) + (cx_ - bx) * (ys - cy)) / den
            w1 = ((cy - ay) * (xs - cx_) + (ax - cx_) * (ys - cy)) / den
            w2 = 1 - w0 - w1
            m = (w0 >= -0.02) & (w1 >= -0.02) & (w2 >= -0.02)
            if not m.any(): continue
            pos = w0[m, None] * Pp[0] + w1[m, None] * Pp[1] + w2[m, None] * Pp[2]
            paint((xs[m] - 0.5).astype(int), (ys[m] - 0.5).astype(int), pos)

# --- закрытые веки под глазами (видны, когда глаз сплющивается при моргании)
EYE_AX = (0.0275, 0.0235)                          # полуоси глаза (ширина, высота) в glTF
rng = np.random.default_rng(7)
lid = np.array([0.43, 0.43, 0.45]); lash = np.array([0.13, 0.12, 0.13])
painted = [0]
def paint_lids(ix, iy, pos):
    for s, c in EYE_C.items():
        ex, ey = (pos[:, 0] - c.x) / EYE_AX[0], (pos[:, 1] - c.y) / EYE_AX[1]
        e = ex ** 2 + ey ** 2
        k = np.clip((1.08 - e) / 0.18, 0, 1)            # мягкий край
        if not (k > 0).any(): continue
        col = lid + rng.normal(0, 0.012, (len(ix), 1))
        col = col * (1 - 0.18 * np.clip(e, 0, 1))[:, None]   # к краю века темнее
        on_lash = np.abs(pos[:, 1] - (c.y - 0.002)) < 0.0019 + 0.0012 * (1 - np.clip(np.abs(ex), 0, 1))
        col[on_lash] = lash
        px[iy, ix] = px[iy, ix] * (1 - k[:, None]) + col * k[:, None]
        painted[0] += int((k > 0).sum())
raster_faces(OB["body"], lambda P: any(abs(p.x - EYE_C[1 if p.x > CX else -1].x) < 0.05 for p in P) and all(0.8 < p.y < 0.93 and p.z > 0.02 for p in P), paint_lids)
print(f"LIDS painted texels {painted[0]}")

# --- поля вокруг островов развёртки: фон атласа Tripo светло-лиловый (+ «звон» JPEG по краям), при фильтрации и
#     мипмапах он подмешивается к краям островов светлыми швами. Края островов размножаем наружу на 8 текселей.
cover = np.zeros((H0, W0), bool)
def mark(ix, iy, pos): cover[iy, ix] = True
for k in ("body", "chest", "ears", "eyeL", "eyeR"): raster_faces(OB[k], lambda P: True, mark)
# пустые тексели между островами получают цвет БЛИЖАЙШЕГО острова (волной от краёв, без усреднения островов);
# сами тексели островов не меняются
known = cover.copy()
for it in range(8):
    newly = np.zeros_like(known)
    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        take = (~known) & (~newly) & np.roll(known, (dy, dx), (0, 1))
        px[take] = np.roll(px, (dy, dx), (0, 1))[take]
        newly |= take
    known |= newly
print(f"PADDING: islands cover {cover.mean() * 100:.1f}% of the atlas, padded texels {int((known & ~cover).sum())}")

# --- маска шерсти: фиолетовый (синий заметно больше зелёного, насыщенность есть)
r, gg, b = px[..., 0], px[..., 1], px[..., 2]
mx, mn = px.max(-1), px.min(-1); chroma = mx - mn
hue_ok = np.clip((b - np.maximum(gg, r * 0.85)) / (chroma + 1e-4) * 2.0, 0, 1)
raw = np_smooth(0.05, 0.11, chroma) * hue_ok
# маска почти бинарная: граница шерсть/кожа шириной в тексель (иначе размытый JPEG-край даёт светлую кайму)
mask = np_smooth(0.4, 0.6, raw)
# глаза — никогда не шерсть (тёмная радужка с синевой иначе красится в цвет шерсти)
eyecov = np.zeros((H0, W0), bool)
def mark_eye(ix, iy, pos): eyecov[iy, ix] = True
for k in ("eyeL", "eyeR"): raster_faces(OB[k], lambda P: True, mark_eye)
mask[eyecov] = 0.0
# бока торса под мышками (тело, не грудная пластина) Tripo закрасил серым — при поднятых руках это выглядело как
# вывернутая внутренняя сторона плеча. Там всегда шерсть.
sidefur = np.zeros((H0, W0), bool)
def mark_side(ix, iy, pos):
    m = (np.abs(pos[:, 0]) > 0.11) & (np.abs(pos[:, 0]) < 0.26) & (pos[:, 1] > 0.30) & (pos[:, 1] < 0.70)
    sidefur[iy[m], ix[m]] = True
raster_faces(OB["body"], lambda P: True, mark_side)
sidefur &= ~eyecov
side_was_skin = sidefur & (mask < 0.5)              # их яркость — как у средней шерсти, а не как у светлой кожи
mask[sidefur] = 1.0
print(f"MASK: torso-side texels forced to fur {int(sidefur.sum())}")
lin = to_lin(px)
Y = lin @ np.array([0.2126, 0.7152, 0.0722])
fur = (mask > 0.99) & ~side_was_skin
Ymean = float(Y[fur].mean()); furMean = lin[fur].mean(0)
grey = 0.5 * np.clip(Y / Ymean, 0, 1.95)
grey[side_was_skin] = 0.45
# шерсть у самой кожи (2 текселя) чуть темнее: фильтрация смешивает основу и маску по отдельности, и светлая основа
# шерсти рядом с серой кожей давала светлую кайму; тёмная полоса выглядит как естественная тень на краю шерсти
#  (только внутри одного острова развёртки — швы между разными островами не трогаем)
lab = np.where(cover, np.arange(H0 * W0).reshape(H0, W0), H0 * W0)
for it in range(3000):
    prev_lab = lab
    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        lab = np.where(cover, np.minimum(lab, np.roll(lab, (dy, dx), (0, 1))), lab)
    if np.array_equal(prev_lab, lab): break
skin = (mask <= 0.01) & cover
band = np.zeros((H0, W0), bool)
for dy in range(-2, 3):
    for dx in range(-2, 3):
        if (dy, dx) == (0, 0) or abs(dy) + abs(dx) > 2: continue
        band |= np.roll(skin, (dy, dx), (0, 1)) & (np.roll(lab, (dy, dx), (0, 1)) == lab)
band &= (mask >= 0.99) & cover
grey[band] = np.minimum(grey[band], 0.3)
print(f"MASK: fur texels darkened at the skin border {int(band.sum())}")
# шерсть: серая яркость (×2·цвет шерсти в шейдере); кожа: как есть;
# граничные тексели: основа = исходный цвет / множитель шейдера при цвете по умолчанию — с ним граница как в оригинале
k = 1 - mask[..., None] + mask[..., None] * 2 * furMean[None, None, :]
edge_base = np.clip(lin / np.maximum(k, 1e-4), 0, 1)
base_lin = np.where(mask[..., None] >= 0.99, grey[..., None], np.where(mask[..., None] <= 0.01, lin, edge_base))
print(f"MASK: edge texels {int(((mask > 0.01) & (mask < 0.99)).sum())}")
print(f"FUR texels {fur.sum()} ({fur.mean() * 100:.1f}%), Ymean {Ymean:.4f}, mean fur sRGB {to_srgb(furMean).round(3)}")

A = np.zeros((1024, 1024, 4), np.float32)
A[..., :3] = 0.5; A[..., 3] = 0.0
A[512:1024, 0:512, :3] = to_srgb(base_lin); A[512:1024, 0:512, 3] = mask
# плашка кистей (верхний правый квадрант): тёмно-серая кожа с зерном
hy, hx = np.mgrid[0:512, 0:512]
big = np.sin(hx * 0.045) * np.sin(hy * 0.051 + 1.3) * 0.02
hand_col = np.array([0.30, 0.29, 0.31])[None, None, :] + big[..., None] + rng.normal(0, 0.018, (512, 512, 1))
A[512:1024, 512:1024, :3] = np.clip(hand_col, 0, 1)
# плашки рта (нижний левый квадрант): полость и язык
A[0:256, 0:256, :3] = np.array([0.11, 0.035, 0.045]) + rng.normal(0, 0.008, (256, 256, 1))
A[0:256, 256:512, :3] = np.array([0.72, 0.33, 0.38]) + rng.normal(0, 0.015, (256, 256, 1))
UV_HAND = (0.52, 0.52, 0.98, 0.98); UV_MOUTH = (0.125, 0.125); UV_TONGUE = (0.375, 0.125)
# глаза: у Tripo треугольники глаза разбросаны мелкими кусочками по всему атласу — после упрощения меша UV «едут».
# Поэтому вид глаза спереди запекается в свою плашку (нижний правый квадрант) лучами по исходному плотному глазу,
# а упрощённый глаз получает простую фронтальную развёртку на неё.
EYE_PATCH = {"eyeL": (520, 264, 240), "eyeR": (776, 264, 240)}        # x, y (снизу), размер в пикселях атласа 1024
EYE_PROJ = {}
def bake_eye(key):
    ob = OB[key]; me = ob.data; uvl = me.uv_layers.active.data
    vs = np.array([tuple(g(v.co)) for v in me.vertices])
    cx_, cy_ = (vs[:, 0].min() + vs[:, 0].max()) / 2, (vs[:, 1].min() + vs[:, 1].max()) / 2
    half = max(vs[:, 0].max() - vs[:, 0].min(), vs[:, 1].max() - vs[:, 1].min()) * 0.5 * 1.08
    EYE_PROJ[key] = (cx_, cy_, half)
    bm_e = bmesh.new(); bm_e.from_mesh(me); bmesh.ops.triangulate(bm_e, faces=bm_e.faces[:])
    bm_e.faces.ensure_lookup_table(); uvlay = bm_e.loops.layers.uv.active
    tree = BVHTree.FromBMesh(bm_e)
    x0, y0, n = EYE_PATCH[key]
    for j in range(n):
        for i in range(n):
            gx = cx_ - half + (i + 0.5) / n * 2 * half; gy = cy_ - half + (j + 0.5) / n * 2 * half
            hit = tree.ray_cast(G(gx, gy, 0.3), G(0, 0, -1))
            if hit[0] is None: continue
            f = bm_e.faces[hit[2]]; a, b2, c2 = [l.vert.co for l in f.loops]
            p = hit[0]
            v0, v1, v2 = b2 - a, c2 - a, p - a
            d00, d01, d11, d20, d21 = v0.dot(v0), v0.dot(v1), v1.dot(v1), v2.dot(v0), v2.dot(v1)
            den = d00 * d11 - d01 * d01
            if abs(den) < 1e-18: continue
            wb = (d11 * d20 - d01 * d21) / den; wc = (d00 * d21 - d01 * d20) / den; wa = 1 - wb - wc
            uv = wa * f.loops[0][uvlay].uv + wb * f.loops[1][uvlay].uv + wc * f.loops[2][uvlay].uv
            sx = min(W0 - 1, max(0, int(uv.x * W0))); sy = min(H0 - 1, max(0, int(uv.y * H0)))
            A[y0 + j, x0 + i, :3] = px_eye[sy, sx]; A[y0 + j, x0 + i, 3] = 1.0      # альфа 1 — временная метка «есть цвет»
    bm_e.free()
    # дыры (луч мимо) и фиолетовые крапинки (кусочки развёртки глаза у Tripo цепляют соседнюю шерсть) —
    # цветом соседей, затем альфа = 0 (глаз — не шерсть)
    reg = A[y0:y0 + n, x0:x0 + n]
    rc = reg[..., :3]; ch = rc.max(-1) - rc.min(-1)
    purple = (ch > 0.04) & (rc[..., 2] > np.maximum(rc[..., 1], rc[..., 0] * 0.85) + 0.015)
    reg[purple, 3] = 0.0
    print(f"EYE {key}: purple specks removed {int(purple.sum())}")
    known_e = reg[..., 3] > 0.5
    for it in range(n):
        if known_e.all(): break
        newly = np.zeros_like(known_e)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            take = (~known_e) & (~newly) & np.roll(known_e, (dy, dx), (0, 1))
            reg[take, :3] = np.roll(reg[..., :3], (dy, dx), (0, 1))[take]; newly |= take
        known_e |= newly
    reg[..., 3] = 0.0
def eye_uv(key):
    cx_, cy_, half = EYE_PROJ[key]; x0, y0, n = EYE_PATCH[key]
    me = OB[key].data; uvl = me.uv_layers.active.data
    for poly in me.polygons:
        for li, vi in zip(poly.loop_indices, poly.vertices):
            p = g(me.vertices[vi].co)
            u = (p.x - (cx_ - half)) / (2 * half); v = (p.y - (cy_ - half)) / (2 * half)
            uvl[li].uv = ((x0 + min(1, max(0, u)) * n) / 1024, (y0 + min(1, max(0, v)) * n) / 1024)
px_eye = px.copy()                                  # цвет глаз — исходный (до перекраски шерсти)
for k in ("eyeL", "eyeR"): bake_eye(k)
print("EYES baked into patches", {k: tuple(round(x, 4) for x in v) for k, v in EYE_PROJ.items()})
atlas = bpy.data.images.new("Gorilla_V4_BaseColor", 1024, 1024, alpha=True)
atlas.alpha_mode = "STRAIGHT"
atlas.pixels.foreach_set(np.clip(A, 0, 1).ravel())
atlas.filepath_raw = os.path.join(TEX_DIR, "Gorilla_V4_BaseColor.png"); atlas.file_format = "PNG"; atlas.save()
# цвет шерсти по умолчанию (detail-карта 4×4, sRGB) = средний цвет исходной шерсти
tint = bpy.data.images.new("Gorilla_V4_FurTint", 4, 4, alpha=True)
ts = to_srgb(furMean)
tint.pixels.foreach_set(np.tile(np.r_[ts, 1.0], 16).astype(np.float32))
tint.filepath_raw = os.path.join(TEX_DIR, "Gorilla_V4_FurTint.png"); tint.file_format = "PNG"; tint.save()
json.dump({"furColorSRGB": [float(x) for x in ts]}, open(os.path.join(TEX_DIR, "Gorilla_V4_FurTint.json"), "w"))
# превью-альбедо для контрольных рендеров: как в шейдере (base × lerp(1, 2·tint, mask))
if NPZ:
    os.makedirs(NPZ, exist_ok=True)
    bl = to_lin(A[..., :3]); m = A[..., 3:4]
    prev = to_srgb(bl * (1 - m + m * 2 * furMean[None, None, :]))
    np.save(os.path.join(NPZ, "albedo.npy"), (prev[::-1] * 255).astype(np.uint8))   # строки сверху вниз

def remap_uv(ob):
    for d in ob.data.uv_layers.active.data:
        d.uv = Vector((d.uv.x * 0.5, 0.5 + d.uv.y * 0.5))
for k in ("body", "chest", "ears", "eyeL", "eyeR"): remap_uv(OB[k])

# ============================================================================ 3) глаза: упрощение
for k in ("eyeL", "eyeR"):
    ob = OB[k]; n0 = len(ob.data.polygons)
    bpy.context.view_layer.objects.active = ob
    dm = ob.modifiers.new("d", "DECIMATE"); dm.ratio = 170 / n0; dm.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier="d")
    eye_uv(k)                                        # фронтальная развёртка на запечённую плашку глаза
    print(f"EYE {k}: {n0} -> {len(ob.data.polygons)} faces")

# ============================================================================ 4) рот: разрез по дну борозды губ
body = OB["body"]
bmb = bmesh.new(); bmb.from_mesh(body.data); bmb.verts.ensure_lookup_table(); bmb.faces.ensure_lookup_table()
def in_mouth(v):
    p = g(v.co); return abs(p.x - CX) < 0.07 and 0.74 < p.y < 0.80 and p.z > 0.06
R = [v for v in bmb.verts if in_mouth(v)]
# дно борозды: вершины в глубине (z < 0.1) у линии губ; разрез — цепочка рёбер по ним от угла до угла
groove = [v for v in R if g(v.co).z < 0.1 and abs(g(v.co).y - 0.7735) < 0.0045 and abs(g(v.co).x - CX) < 0.058]
gs = set(groove)
cL = min(groove, key=lambda v: g(v.co).x); cR = max(groove, key=lambda v: g(v.co).x)
dist = {v: math.inf for v in groove}; prev = {}
dist[cL] = 0; pq = [(0.0, cL.index, cL)]
while pq:
    d0, _, v = heapq.heappop(pq)
    if d0 > dist[v]: continue
    if v is cR: break
    for e in v.link_edges:
        w = e.other_vert(v)
        if w not in gs: continue
        nd = d0 + e.calc_length() * (1 + 30 * abs(g(w.co).y - g(v.co).y) / max(1e-6, e.calc_length()))
        if nd < dist[w]: dist[w] = nd; prev[w] = (v, e); heapq.heappush(pq, (nd, w.index, w))
path_edges, v = [], cR
while v in prev: pv, e = prev[v]; path_edges.append(e); v = pv
assert v is cL and path_edges, "разрез рта: нет цепочки рёбер по борозде"
path_pts = [g(cL.co)] + [g(e.verts[0].co) for e in path_edges] + [g(cR.co)]
print(f"MOUTH: groove verts {len(groove)}, slit edges {len(path_edges)}, corners x {g(cL.co).x:.4f} .. {g(cR.co).x:.4f}")
MOUTH_CORNERS = [g(cL.co).copy(), g(cR.co).copy()]
print("SLIT", [tuple(round(c, 4) for c in g(v.co)) for e in path_edges for v in e.verts])
print("GROOVE", sorted([tuple(round(c, 4) for c in g(v.co)) for v in groove]))
LIP_PTS = sorted({(round(p.x, 5), round(p.y, 5)) for e in path_edges for p in (g(e.verts[0].co), g(e.verts[1].co))})
LIP_X = np.array([p[0] for p in LIP_PTS]); LIP_Y = np.array([p[1] for p in LIP_PTS])
def lip_y(x): return float(np.interp(x, LIP_X, LIP_Y))
bmesh.ops.split_edges(bmb, edges=path_edges)
# нижняя губа: грани ниже линии разреза → их вершины пойдут в челюсть целиком (метка в атрибуте вершин —
# копии вершин разреза совпадают по координатам, различаем их только так)
low_layer = bmb.verts.layers.int.new("lowerlip")
def is_lower_face(f):
    c = g(f.calc_center_median()); return c.y < lip_y(c.x) - 0.0002
nlow = 0
for v in bmb.verts:
    if not in_mouth(v) or abs(g(v.co).x - CX) > 0.06 or not v.link_faces: continue
    # только вершины, у которых ВСЕ грани ниже разреза: уголки рта (общие для губ) остаются на месте
    if all(is_lower_face(f) for f in v.link_faces): v[low_layer] = 1; nlow += 1
print(f"MOUTH: lower-lip verts {nlow}")

# ============================================================================ 5) кисти: срез по запястью и новые
JOINTS = {   # glTF, левая сторона (+x); правая — зеркально
    "shoulder0": (0.045, 0.665, -0.045), "shoulder": (0.195, 0.640, -0.045),
    "elbow": (0.275, 0.360, -0.030), "wrist": (0.240, 0.190, 0.070),
}
def J(name, side): x, y, z = JOINTS[name]; return Vector((x * side, y, z))   # glTF
cut = {}
for side in (1, -1):
    E, Wr = J("elbow", side), J("wrist", side)
    ax = (Wr - E).normalized()
    cut[side] = ax
    def arm_side(p): return side * p.x > 0.12 and p.y < 0.33
    # ровный срез плоскостью запястья: режем только грани кисти/предплечья, потом удаляем всё за плоскостью
    geom = [f for f in bmb.faces if arm_side(g(f.calc_center_median())) and (g(f.calc_center_median()) - Wr).length < 0.2]
    gv = list({v for f in geom for v in f.verts}); ge = list({e for f in geom for e in f.edges})
    bmesh.ops.bisect_plane(bmb, geom=geom + ge + gv, plane_co=G(*Wr), plane_no=G(*ax), dist=1e-5)
    gone = [f for f in bmb.faces if (g(f.calc_center_median()) - Wr).dot(ax) > 0 and arm_side(g(f.calc_center_median()))]
    bmesh.ops.delete(bmb, geom=gone, context="FACES")
bmesh.ops.delete(bmb, geom=[v for v in bmb.verts if not v.link_faces], context="VERTS")
wrist = {}
for side in (1, -1):
    Wr = J("wrist", side); ax = cut[side]
    near = lambda p: side * p.x > 0.12 and abs((p - Wr).dot(ax)) < 0.004 and (p - Wr).length < 0.15
    ring = [g(v.co) for v in bmb.verts if v.is_boundary and near(g(v.co))]
    cen = sum(ring, Vector()) / len(ring)
    rad = sum(((p - cen) - ax * (p - cen).dot(ax)).length for p in ring) / len(ring)
    wrist[side] = (cen, rad)
    edges = [e for e in bmb.edges if e.is_boundary and all(near(g(v.co)) for v in e.verts)]
    # средний UV кромки среза (шерсть предплечья) — заглушке, иначе на манжете полосатый мусор из атласа
    uvl_b = bmb.loops.layers.uv.active
    ring_uv = [l[uvl_b].uv.copy() for e in edges for v in e.verts for l in v.link_loops]
    res = bmesh.ops.holes_fill(bmb, edges=edges, sides=0)
    if ring_uv:
        mu = sum(ring_uv, Vector((0, 0))) / len(ring_uv)
        # ближайший к среднему реальный UV кромки (среднее могло попасть между островами)
        mu = min(ring_uv, key=lambda u: (u - mu).length)
        for f in res["faces"]:
            for l in f.loops: l[uvl_b].uv = mu
    print(f"WRIST {'L' if side > 0 else 'R'}: center {tuple(round(x, 4) for x in cen)} r {rad:.4f}, ring {len(ring)} verts, caps {len(res['faces'])}")
bmesh.ops.triangulate(bmb, faces=[f for f in bmb.faces if len(f.verts) > 4])
bmb.to_mesh(body.data); bmb.free()

# --- новая кисть в осях: x — к большому пальцу, y — вдоль пальцев, z — тыльная сторона
FINGERS = [  # имя, основание, направление, фаланги, радиус
    ("Index", (0.021, 0.080, -0.002), (0.10, 1.0, -0.10), (0.034, 0.027, 0.020), 0.0165),
    ("Middle", (-0.021, 0.080, -0.002), (-0.06, 1.0, -0.10), (0.036, 0.029, 0.021), 0.0172),
    ("Thumb", (0.030, 0.024, -0.016), (0.80, 0.45, -0.40), (0.026, 0.023, 0.018), 0.0155),
]
CURL = math.radians(13)                              # сгиб каждой фаланги к ладони в позе привязки
hand_frames, finger_bones = {}, {}
def frame(side):
    cen, rad = wrist[side]; d = cut[side]
    medial = Vector((-side, 0, 0)); n = (medial - d * medial.dot(d)).normalized()       # к ладони
    t = Vector((0, 0, 1)); t = (t - d * t.dot(d) - n * t.dot(n)).normalized()          # к большому пальцу (вперёд)
    back = -n
    return cen, rad, t, d, back
for side in (1, -1):
    cen, rad, t, d, back = frame(side)
    def L(p, cen=cen, t=t, d=d, back=back): return cen + t * p[0] + d * p[1] + back * p[2]
    hand_frames[side] = (cen, rad, t, d, back)
    P = "Left_" if side > 0 else "Right_"
    for name, base, dirv, lens, rr in FINGERS:
        dv = (t * dirv[0] + d * dirv[1] + back * dirv[2]).normalized()
        palm_dir = (-back - dv * (-back).dot(dv)).normalized()
        axis = dv.cross(palm_dir).normalized()
        pts = [L(base)]
        cur = dv.copy()
        for i, ln in enumerate(lens):
            pts.append(pts[-1] + cur * ln)
            cur = (Matrix.Rotation(CURL, 3, axis) @ cur).normalized()
        pts.append(pts[-1] + cur * 0.012)
        for i, part in enumerate(("Proximal", "Intermediate", "Distal", "DistalEnd")):
            finger_bones[P + name + part] = (pts[i], pts[i + 1], rr * (1.0, 0.94, 0.88, 0.8)[i])

def add_ellipsoid(bmh, center, axes, seg=(16, 10)):
    r = bmesh.ops.create_uvsphere(bmh, u_segments=seg[0], v_segments=seg[1], radius=1.0)
    M = Matrix.Translation(center) @ Matrix((axes[0], axes[1], axes[2])).transposed().to_4x4()
    bmesh.ops.transform(bmh, matrix=M, verts=r["verts"])
def add_capsule(bmh, a, b, r0, r1, seg=12):
    dv = b - a
    r = bmesh.ops.create_cone(bmh, cap_ends=True, segments=seg, radius1=r0, radius2=r1, depth=dv.length)
    rot = Vector((0, 0, 1)).rotation_difference(dv.normalized()).to_matrix().to_4x4()
    bmesh.ops.transform(bmh, matrix=Matrix.Translation((a + b) / 2) @ rot, verts=r["verts"])
    add_ellipsoid(bmh, a, (Vector((r0, 0, 0)), Vector((0, r0, 0)), Vector((0, 0, r0))), (10, 6))
    add_ellipsoid(bmh, b, (Vector((r1, 0, 0)), Vector((0, r1, 0)), Vector((0, 0, r1))), (10, 6))

hand_objs = {}
for side in (1, -1):
    cen, rad, t, d, back = hand_frames[side]
    P = "Left_" if side > 0 else "Right_"
    bmh = bmesh.new()
    def B(p): return G(*p)                                     # glTF → Blender
    def L(p): return cen + t * p[0] + d * p[1] + back * p[2]
    # запястье: из среза предплечья к ладони (чуть тоньше руки — край меха нависает, как манжета)
    add_capsule(bmh, B(L((0, -0.028, 0))), B(L((0, 0.030, -0.002))), rad * 1.0, 0.031)   # закрывает кромку среза
    # ладонь
    add_ellipsoid(bmh, B(L((0.002, 0.048, -0.003))), (B(t) * 0.037, B(d) * 0.046, B(back) * 0.022))
    # пальцы: фаланги-капсулы
    for name, *_ in FINGERS:
        for part in ("Proximal", "Intermediate", "Distal"):
            h, tl, rr = finger_bones[P + name + part]
            r1 = finger_bones[P + name + {"Proximal": "Intermediate", "Intermediate": "Distal", "Distal": "DistalEnd"}[part]][2]
            add_capsule(bmh, B(h), B(tl), rr, r1)
    me = bpy.data.meshes.new(P + "Hand"); bmh.to_mesh(me); bmh.free()
    ob = bpy.data.objects.new(P + "NewHand", me); bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    rm = ob.modifiers.new("r", "REMESH"); rm.mode = "VOXEL"; rm.voxel_size = 0.0032; bpy.ops.object.modifier_apply(modifier="r")
    sm = ob.modifiers.new("s", "LAPLACIANSMOOTH"); sm.lambda_factor = 0.5; sm.iterations = 4; sm.use_volume_preserve = True; bpy.ops.object.modifier_apply(modifier="s")
    n0 = len(ob.data.polygons)
    dm = ob.modifiers.new("d", "DECIMATE"); dm.ratio = 420 / max(1, n0); dm.use_collapse_triangulate = True; bpy.ops.object.modifier_apply(modifier="d")
    # UV: плоская проекция в плашку кожи кистей
    uvl = ob.data.uv_layers.new(name="UVMap")
    u0, v0, u1, v1 = UV_HAND
    for poly in ob.data.polygons:
        for li, vi in zip(poly.loop_indices, poly.vertices):
            p = g(ob.data.vertices[vi].co) - cen
            a, bq = (p.dot(t) + 0.06) / 0.12, (p.dot(d) + 0.04) / 0.24
            uvl.data[li].uv = (u0 + (u1 - u0) * min(1, max(0, a)), v0 + (v1 - v0) * min(1, max(0, bq)))
    hand_objs[side] = ob
    print(f"HAND {P}: remesh {n0} -> {len(ob.data.polygons)} faces")

# ============================================================================ 6) полость рта и язык
def uv_point(ob, uv):
    l = ob.data.uv_layers.new(name="UVMap")
    for d in l.data: d.uv = uv
def make_ellipsoid_obj(name, c, radii, seg):
    bmx = bmesh.new()
    add_ellipsoid(bmx, G(*c), (Vector((radii[0], 0, 0)), Vector((0, radii[2], 0)), Vector((0, 0, radii[1]))), seg)
    me = bpy.data.meshes.new(name); bmx.to_mesh(me); bmx.free()
    ob = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(ob); return ob
dg = bpy.context.evaluated_depsgraph_get()
tree_body = BVHTree.FromObject(body, dg)
def inside(p):
    # чётность пересечений луча вбок (через щёку; разрез рта луч не задевает)
    n, o, dvec = 0, p.copy(), Vector((1, 0, 0))
    for _ in range(20):
        hit = tree_body.ray_cast(o, dvec)
        if hit[0] is None: break
        n += 1; o = hit[0] + dvec * 1e-5
    return n % 2 == 1
def outside_count(ob): return sum(0 if inside(v.co) else 1 for v in ob.data.vertices)
# полость и язык (размеры проверены разрезом головы: внутри морды, видны в открытом рту)
bag = make_ellipsoid_obj("MouthBag", (CX, 0.7715, 0.056), (0.029, 0.013, 0.020), (14, 8))
tongue = make_ellipsoid_obj("Tongue", (CX, 0.7625, 0.062), (0.018, 0.0045, 0.014), (12, 6))
for ob in (bag, tongue):
    print(f"{ob.name}: outside verts {outside_count(ob)} of {len(ob.data.vertices)}")
uv_point(bag, UV_MOUTH); uv_point(tongue, UV_TONGUE)

# ============================================================================ 7) скелет
arm_data = bpy.data.armatures.new("Armature")
arm = bpy.data.objects.new("Armature", arm_data); bpy.context.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode="EDIT")
EB = {}
def bone(name, head, tail, parent=None, up=None):
    eb = arm_data.edit_bones.new(name); eb.head = head; eb.tail = tail
    if parent: eb.parent = EB[parent]; eb.use_connect = False
    if up is not None: eb.align_roll(up)
    EB[name] = eb; return eb
UP = Vector((0, 0, 1)); FWD = Vector((0, -1, 0))
bone("Hips", G(0, 0.30, -0.035), G(0, 0.40, -0.035), None, FWD)
bone("Spine", G(0, 0.40, -0.035), G(0, 0.52, -0.035), "Hips", FWD)
bone("Chest", G(0, 0.52, -0.035), G(0, 0.68, -0.040), "Spine", FWD)
bone("Breath", G(0, 0.50, -0.030), G(0, 0.50, 0.050), "Chest", UP)
bone("Neck", G(0, 0.68, -0.040), G(0, 0.775, -0.030), "Chest", FWD)
bone("Head", G(0, 0.775, -0.030), G(0, 0.95, -0.020), "Neck", FWD)
bone("Jaw", G(CX, 0.815, -0.010), G(CX, 0.735, 0.100), "Head", UP)
for s, nm in ((1, "Left_Eye"), (-1, "Right_Eye")):
    c = EYE_C[s]; bone(nm, G(c.x, c.y, c.z), G(c.x, c.y, c.z + 0.03), "Head", UP)
for side, P in ((1, "Left_"), (-1, "Right_")):
    cen, rad, t, d, back = hand_frames[side]
    bone(P + "Shoulder", G(*J("shoulder0", side)), G(*J("shoulder", side)), "Chest", UP)
    bone(P + "UpperArm", G(*J("shoulder", side)), G(*J("elbow", side)), P + "Shoulder", FWD)
    bone(P + "LowerArm", G(*J("elbow", side)), G(*cen), P + "UpperArm", FWD)
    bone(P + "Hand", G(*cen), G(*(cen + d * 0.08)), P + "LowerArm", G(*back) - G(0, 0, 0))
    for name, *_ in FINGERS:
        prev = P + "Hand"
        for part in ("Proximal", "Intermediate", "Distal", "DistalEnd"):
            h, tl, rr = finger_bones[P + name + part]
            bone(P + name + part, G(*h), G(*tl), prev, G(*back)); prev = P + name + part
bpy.ops.object.mode_set(mode="OBJECT")
BONES = [b.name for b in arm_data.bones]
def bw(name): return g(arm.matrix_world @ arm_data.bones[name].head_local)     # glTF
def bt(name): return g(arm.matrix_world @ arm_data.bones[name].tail_local)

# ============================================================================ 8) веса
BODY_BONES = {"Hips", "Spine", "Chest", "Neck", "Head", "Left_Shoulder", "Left_UpperArm", "Left_LowerArm", "Left_Hand",
              "Right_Shoulder", "Right_UpperArm", "Right_LowerArm", "Right_Hand"}
for b in arm_data.bones: b.use_deform = b.name in BODY_BONES
bpy.ops.object.select_all(action="DESELECT"); body.select_set(True); arm.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.parent_set(type="ARMATURE_AUTO")
for b in arm_data.bones: b.use_deform = True
body.modifiers.clear(); body.parent = None; body.matrix_world = Matrix.Identity(4)

def get_W(ob):
    Wm = np.zeros((len(ob.data.vertices), len(BONES)))
    gi = {ob.vertex_groups[n].index: k for k, n in enumerate(BONES) if n in ob.vertex_groups}
    for v in ob.data.vertices:
        for gr in v.groups:
            if gr.group in gi: Wm[v.index, gi[gr.group]] = gr.weight
    return Wm
def set_W(ob, Wm):
    for gname in [x.name for x in ob.vertex_groups]: ob.vertex_groups.remove(ob.vertex_groups[gname])
    Wm = Wm / np.maximum(Wm.sum(1, keepdims=True), 1e-9)
    for k, n in enumerate(BONES):
        grp = ob.vertex_groups.new(name=n)
        nz = np.nonzero(Wm[:, k] > 1e-4)[0]
        for i in nz: grp.add([int(i)], float(Wm[i, k]), "REPLACE")
BI = {n: k for k, n in enumerate(BONES)}
def onehot(ob, name):
    Wm = np.zeros((len(ob.data.vertices), len(BONES))); Wm[:, BI[name]] = 1; set_W(ob, Wm)

Wb = get_W(body)
unw = int((Wb.sum(1) < 1e-6).sum())
print(f"AUTO WEIGHTS: unweighted body verts {unw} of {len(Wb)}")
Pg = np.array([tuple(g(v.co)) for v in body.data.vertices])
if unw:
    # тепловые веса не нашлись — расстояние до ближайших костей тела
    def segd(p, n):
        h, t = np.array(tuple(bw(n))), np.array(tuple(bt(n))); ab = t - h
        k = np.clip(((p - h) @ ab) / max(1e-12, ab @ ab), 0, 1); return np.linalg.norm(p - (h + np.outer(k, ab)), axis=1)
    D = np.stack([segd(Pg, n) if n in BODY_BONES else np.full(len(Pg), 9.0) for n in BONES], 1)
    Wd = 1 / (D ** 4 + 1e-10); Wd[D > D.min(1, keepdims=True) * 1.6 + 0.01] = 0
    bad = Wb.sum(1) < 1e-6; Wb[bad] = Wd[bad]
# голова — только Head (теплом на лицо иногда «затекает» шея)
above = np_smooth(0.79, 0.83, Pg[:, 1])
Wb = Wb * (1 - above[:, None]); Wb[:, BI["Head"]] += above
# челюсть
x, y, z = Pg[:, 0], Pg[:, 1], Pg[:, 2]
ly = np.array([lip_y(xx) for xx in x])
lower = np.array([a.value == 1 for a in body.data.attributes["lowerlip"].data], bool)
w_lat = 1 - np_smooth(0.045, 0.085, np.abs(x - CX))
w_dep = np_smooth(-0.01, 0.06, z)
w_low = np_smooth(0.675, 0.715, y)
w_lip = np.where(lower, 1.0, np_smooth(ly, ly - 0.016, y))
# уголки рта (общие для губ) — 40 % челюсти: при открытии чуть опускаются, щёки и нижняя губа не перекашиваются
for c in MOUTH_CORNERS:
    near_c = np.linalg.norm(Pg - np.array(tuple(c)), axis=1) < 0.004
    w_lip[near_c] = np.maximum(w_lip[near_c], 0.4)
w_jaw = np.clip(w_lat * w_dep * w_low * w_lip, 0, 1)
w_jaw[y > 0.80] = 0
Wb = Wb * (1 - w_jaw[:, None]); Wb[:, BI["Jaw"]] += w_jaw
# дыхание: перед груди
dc = np.linalg.norm(Pg - np.array([0, 0.50, 0.03]), axis=1)
w_br = 0.55 * np_smooth(0.20, 0.06, dc) * np_smooth(-0.04, 0.02, z) * (np.abs(x) < 0.2)
Wb = Wb * (1 - w_br[:, None]); Wb[:, BI["Breath"]] += w_br
set_W(body, Wb)
body.data.attributes.remove(body.data.attributes["lowerlip"])
print(f"JAW verts>0.5: {(w_jaw > 0.5).sum()}, lower-lip verts {lower.sum()}; BREATH verts>0.2: {(w_br > 0.2).sum()}")

# грудь: веса ближайшей точки тела (+чуть больше дыхания — не тонет при вдохе), уши — голова, глаза — кости глаз
tree_body = BVHTree.FromObject(body, bpy.context.evaluated_depsgraph_get())
Wb = get_W(body)
chest = OB["chest"]; Wc = np.zeros((len(chest.data.vertices), len(BONES)))
for v in chest.data.vertices:
    loc, nrm, fi, dd = tree_body.find_nearest(v.co)
    poly = body.data.polygons[fi]
    ds = np.array([(body.data.vertices[i].co - loc).length for i in poly.vertices]); ww = 1 / (ds + 1e-5); ww /= ww.sum()
    Wc[v.index] = sum(ww[k] * Wb[i] for k, i in enumerate(poly.vertices))
# грудь — только торс: веса рук (от подмышек) тянули края пластины наружу серыми полосами
for n in BONES:
    if n.startswith(("Left_", "Right_")): Wc[:, BI[n]] = 0.0
torso = Wc.sum(1) < 1e-6
Wc[torso, BI["Chest"]] = 1.0
Wc[:, BI["Breath"]] += 0.06
set_W(chest, Wc)
onehot(OB["ears"], "Head"); onehot(OB["eyeL"], "Left_Eye"); onehot(OB["eyeR"], "Right_Eye")
# полость рта: верх — голова, низ — челюсть; язык — челюсть
Pb = np.array([tuple(g(v.co)) for v in bag.data.vertices])
wj = np_smooth(lip_y(CX) + 0.004, lip_y(CX) - 0.006, Pb[:, 1])
Wm = np.zeros((len(Pb), len(BONES))); Wm[:, BI["Head"]] = 1 - wj; Wm[:, BI["Jaw"]] = wj; set_W(bag, Wm)
onehot(tongue, "Jaw")
# кисти: обратное расстояние до отрезков костей (локоть/запястье/фаланги гнутся мягко)
def seg_dist(p, name):
    h, t = bw(name), bt(name); ab = t - h
    k = max(0.0, min(1.0, (p - h).dot(ab) / max(1e-12, ab.length_squared))); return (p - (h + ab * k)).length
for side, ob in hand_objs.items():
    P = "Left_" if side > 0 else "Right_"
    cand = [P + "LowerArm", P + "Hand"] + [P + f + s for f in ("Thumb", "Index", "Middle") for s in ("Proximal", "Intermediate", "Distal")]
    Wm = np.zeros((len(ob.data.vertices), len(BONES)))
    for v in ob.data.vertices:
        p = g(v.co); ds = {c: seg_dist(p, c) for c in cand}; dmin = min(ds.values())
        ws = {c: 1.0 / (dd ** 6 + 1e-24) for c, dd in ds.items() if dd <= dmin * 1.4 + 0.004}
        tot = sum(ws.values())
        for c, w in ws.items(): Wm[v.index, BI[c]] = w / tot
    set_W(ob, Wm)

# ============================================================================ 9) сборка, материал, деление на Body / Head
mat = bpy.data.materials.new("Gorilla_V4")
objs = [body, OB["chest"], OB["ears"], OB["eyeL"], OB["eyeR"], bag, tongue] + list(hand_objs.values())
for ob in objs:
    ob.data.materials.clear(); ob.data.materials.append(mat)
    if ob.data.uv_layers.active and ob.data.uv_layers.active.name != "UVMap": ob.data.uv_layers.active.name = "UVMap"
bpy.ops.object.select_all(action="DESELECT")
for ob in objs: ob.select_set(True)
bpy.context.view_layer.objects.active = body
bpy.ops.object.join()
gor = bpy.context.view_layer.objects.active
for p in gor.data.polygons: p.use_smooth = False
bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)

HEAD_SET = {"Head", "Jaw", "Left_Eye", "Right_Eye", "Neck"}
Wg = get_W(gor)
hw = Wg[:, [BI[n] for n in HEAD_SET]].sum(1)
head_face = np.array([hw[list(p.vertices)].mean() > 0.5 for p in gor.data.polygons])
headob = gor.copy(); headob.data = gor.data.copy(); bpy.context.collection.objects.link(headob)
def keep_faces(ob, keep):
    b2 = bmesh.new(); b2.from_mesh(ob.data); b2.faces.ensure_lookup_table()
    bmesh.ops.delete(b2, geom=[f for f in b2.faces if not keep[f.index]], context="FACES")
    bmesh.ops.delete(b2, geom=[v for v in b2.verts if not v.link_faces], context="VERTS")
    b2.to_mesh(ob.data); b2.free()
keep_faces(headob, head_face); keep_faces(gor, ~head_face)
gor.name = gor.data.name = "Body"; headob.name = headob.data.name = "Head"
for ob in (gor, headob):
    ob.modifiers.clear(); md = ob.modifiers.new("Armature", "ARMATURE"); md.object = arm; ob.parent = arm
def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)
for ob in (gor, headob):
    Wx = get_W(ob)
    print(f"MESH {ob.name}: verts {len(ob.data.vertices)} tris {tris(ob)} unweighted {(Wx.sum(1) < 1e-6).sum()} max influences {(Wx > 1e-4).sum(1).max()}")
print(f"TOTAL TRIS {tris(gor) + tris(headob)}")

# ============================================================================ 10) экспорт
bpy.ops.object.select_all(action="DESELECT")
for o in (arm, gor, headob): o.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.fbx(filepath=OUT_FBX, use_selection=True, object_types={"ARMATURE", "MESH"}, apply_unit_scale=True,
                         apply_scale_options="FBX_SCALE_ALL", bake_space_transform=False, axis_forward="-Z", axis_up="Y",
                         mesh_smooth_type="FACE", add_leaf_bones=False, use_armature_deform_only=False, bake_anim=False,
                         path_mode="STRIP")
print("EXPORTED", OUT_FBX)
bones_json = {n: {"head": list(bw(n)), "tail": list(bt(n))} for n in BONES}
json.dump(bones_json, open(os.path.join(HERE, "gorilla_v4_bones.json"), "w"), indent=1)

# ============================================================================ контрольные позы → .npz
if NPZ:
    def dump(tag):
        dg = bpy.context.evaluated_depsgraph_get()
        Ps, Fs, Us, Cs, base = [], [], [], [], 0
        for ob in (gor, headob):
            ev = ob.evaluated_get(dg); me = ev.to_mesh()
            uvl = me.uv_layers.active.data
            Wj = get_W(ob)[:, BI["Jaw"]]
            for poly in me.polygons:
                vs = list(poly.vertices); ls = list(poly.loop_indices)
                for k in range(1, len(vs) - 1):
                    for t in (0, k, k + 1):
                        Ps.append(tuple(g(ev.matrix_world @ me.vertices[vs[t]].co)))
                        uv = uvl[ls[t]].uv; Us.append((uv.x, 1 - uv.y)); Cs.append(Wj[vs[t]])
            ev.to_mesh_clear()
        P = np.array(Ps); F = np.arange(len(P)).reshape(-1, 3)
        joints = {n: (tuple(g(arm.matrix_world @ pb.head)), tuple(g(arm.matrix_world @ pb.tail))) for n, pb in arm.pose.bones.items()}
        np.savez(os.path.join(NPZ, f"pose_{tag}.npz"), P=P, F=F, UV=np.array(Us), J=json.dumps(joints), JAW=np.array(Cs))
    dump("bind")
    pb = arm.pose.bones
    # «экшен»: руки вперёд-вверх, кулаки, рот открыт, глаза сплющены (моргание), голова повёрнута
    for s, P in ((1, "Left_"), (-1, "Right_")):
        pb[P + "UpperArm"].rotation_mode = "XYZ"; pb[P + "UpperArm"].rotation_euler = (math.radians(-60), 0, 0)
        pb[P + "LowerArm"].rotation_mode = "XYZ"; pb[P + "LowerArm"].rotation_euler = (math.radians(-50), 0, 0)
        for f in ("Index", "Middle", "Thumb"):
            for k, part in enumerate(("Proximal", "Intermediate", "Distal")):
                b = pb[P + f + part]; b.rotation_mode = "XYZ"
                b.rotation_euler = (math.radians((70, 85, 60)[k] if f != "Thumb" else (30, 40, 40)[k]), 0, 0)
    pb["Jaw"].rotation_mode = "XYZ"; pb["Jaw"].rotation_euler = (math.radians(14), 0, 0)
    for n in ("Left_Eye", "Right_Eye"): pb[n].scale = (1, 1, 0.12)
    bpy.context.view_layer.update()
    dump("action")
    for b in pb: b.rotation_euler = (0, 0, 0); b.scale = (1, 1, 1)
    pb["Jaw"].rotation_euler = (math.radians(-14), 0, 0)
    bpy.context.view_layer.update(); dump("jawneg")
print("DONE")
