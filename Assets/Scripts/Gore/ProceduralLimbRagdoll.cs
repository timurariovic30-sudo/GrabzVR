using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Процедурный ragdoll для статичного меша без скелета (оторванная рука, голова с позвоночником).
/// При сборке сам находит длинную ось меша (метод главных компонент), режет её на 3–4 сегмента, создаёт
/// для каждого Rigidbody + SphereCollider (1–3 сферы вдоль сегмента), соединяет соседей CharacterJoint
/// с ограничением углов и переводит меш на SkinnedMeshRenderer с плавными весами между соседними
/// сегментами — рука гнётся в «локте», позвоночник болтается при падении и переноске.
/// Вершины деформирует движок (скиннинг на GPU у Quest быстрее, чем двигать вершины из C#);
/// раскладка сегментов и веса считаются один раз на меш и общие для всех копий части.
/// Иерархия после сборки: корень части → Visual (статичный меш, выключается), Rig (сегменты), Skin.
/// Visual должен иметь равномерный масштаб (масштаб части задаётся на корне).
/// </summary>
public class ProceduralLimbRagdoll : MonoBehaviour
{
    [Header("Меш")]
    [Tooltip("Статичный меш части (дочерний Visual). Меш должен быть Read/Write")]
    public MeshFilter source;
    [Tooltip("Отзеркалить меш по X (та же рука для другой стороны тела)")]
    public bool mirrorMesh;
    [Tooltip("В осях меша: в какую сторону от центра лежит корневой конец (плечо, макушка)")]
    public Vector3 rootEndHint = Vector3.up;
    [Tooltip("В осях меша: «перед» части (лицо головы, тыльная сторона кисти) — для поворота при спавне")]
    public Vector3 forwardHint = Vector3.forward;

    [Header("Сегменты")]
    [Tooltip("Суставы — доли длины от корневого конца по возрастанию. Сегментов = суставов + 1")]
    public float[] jointSplits = { 0.45f, 0.8f };
    [Tooltip("Предел изгиба в каждом суставе, градусы (по числу суставов)")]
    public float[] swingLimits = { 75f, 45f };
    [Tooltip("Предел скрутки в суставах, градусы")]
    public float twistLimit = 20f;
    [Tooltip("Относительная масса сегментов (пусто — по объёму)")]
    public float[] massWeights;
    [Tooltip("Масса всей части, кг")]
    public float totalMass = 3f;
    [Range(0.01f, 0.3f), Tooltip("Ширина плавного перехода весов между сегментами (доля длины)")]
    public float blendWidth = 0.07f;
    [Range(0.3f, 1.2f), Tooltip("Радиус сфер относительно толщины меша")]
    public float colliderRadiusScale = 0.85f;
    public PhysicsMaterial physicsMaterial;
    public float linearDamping = 0.05f;
    public float angularDamping = 0.8f;
    [Tooltip("Собрать цепочку в Start (иначе — вызвать Build() вручную, например перед позой при спавне)")]
    public bool buildOnStart = true;

    /// <summary>Тела сегментов от корневого конца к кончику.</summary>
    public Rigidbody[] Segments { get; private set; }
    /// <summary>Цепочка уже собрана.</summary>
    public bool IsBuilt => Segments != null;
    /// <summary>Сегмент у корневого конца (плечо / голова).</summary>
    public Rigidbody RootSegment => Segments != null ? Segments[0] : null;
    /// <summary>Сегмент у кончика (кисть / низ позвоночника).</summary>
    public Rigidbody TipSegment => Segments != null ? Segments[Segments.Length - 1] : null;
    /// <summary>Длина сегмента i в локальных единицах (по оси сегмента).</summary>
    public float SegmentLength(int i) => layout != null ? layout.segLength[i] : 0f;

    Layout layout;
    Transform rig;

    // ------------------------------------------------------------------ раскладка (кэш на меш)

    class Layout
    {
        public Mesh mesh;              // копия меша с весами и bindposes
        public Vector3[] joints;       // N+1 точек осевой линии (оси меша): корень, суставы, кончик
        public Quaternion[] boneRot;   // поворот покоя сегментов: Z — вдоль сегмента
        public float[] segLength;
        public Vector3[][] spheres;    // центры сфер в осях сегмента
        public float[] radius;
        public float[] mass01;
        public Vector3 axis;           // корень → кончик
        public Vector3 forward;        // «перед» ⟂ оси
        public float length;
    }

    // кэш: исходный меш → (настройки → раскладка); отражённые копии мешей
    static readonly Dictionary<Mesh, Dictionary<string, Layout>> cache = new Dictionary<Mesh, Dictionary<string, Layout>>();
    static readonly Dictionary<Mesh, Mesh> mirrored = new Dictionary<Mesh, Mesh>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCache() { cache.Clear(); mirrored.Clear(); }

    string Key()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(mirrorMesh ? "M" : "N").Append(rootEndHint).Append(forwardHint)
          .Append(blendWidth.ToString("F3")).Append(colliderRadiusScale.ToString("F3"));
        foreach (var s in jointSplits) sb.Append('|').Append(s.ToString("F3"));
        if (massWeights != null) foreach (var w in massWeights) sb.Append('m').Append(w.ToString("F2"));
        return sb.ToString();
    }

    /// <summary>Посчитать раскладку заранее (чтобы первый отрыв не тормозил).</summary>
    public static void Prewarm(ProceduralLimbRagdoll prefab, bool mirror)
    {
        if (!prefab) return;
        bool old = prefab.mirrorMesh;
        prefab.mirrorMesh = mirror;
        var mf = prefab.source ? prefab.source : prefab.GetComponentInChildren<MeshFilter>(true);
        if (mf && mf.sharedMesh) prefab.GetLayout(mf.sharedMesh);
        prefab.mirrorMesh = old;
    }

    Layout GetLayout(Mesh src)
    {
        string key = Key();
        if (!cache.TryGetValue(src, out var byKey)) cache[src] = byKey = new Dictionary<string, Layout>();
        if (byKey.TryGetValue(key, out var cached) && cached.mesh != null) return cached;
        var lay = ComputeLayout(mirrorMesh ? Mirrored(src) : src);
        byKey[key] = lay;
        return lay;
    }

    /// Копия меша, отражённая по X (с разворотом треугольников).
    static Mesh Mirrored(Mesh src)
    {
        if (mirrored.TryGetValue(src, out var m) && m != null) return m;
        m = Instantiate(src);
        m.name = src.name + "_Mirror";
        var v = m.vertices;
        for (int i = 0; i < v.Length; i++) v[i].x = -v[i].x;
        m.vertices = v;
        var n = m.normals;
        if (n != null && n.Length == v.Length) { for (int i = 0; i < n.Length; i++) n[i].x = -n[i].x; m.normals = n; }
        var t = m.tangents;
        if (t != null && t.Length == v.Length) { for (int i = 0; i < t.Length; i++) { t[i].x = -t[i].x; t[i].w = -t[i].w; } m.tangents = t; }
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var tri = m.GetTriangles(s);
            for (int i = 0; i < tri.Length; i += 3) { int a = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = a; }
            m.SetTriangles(tri, s);
        }
        m.RecalculateBounds();
        mirrored[src] = m;
        return m;
    }

    Layout ComputeLayout(Mesh src)
    {
        var verts = src.vertices;
        int n = verts.Length;
        var lay = new Layout();
        Vector3 hint = mirrorMesh ? new Vector3(-rootEndHint.x, rootEndHint.y, rootEndHint.z) : rootEndHint;
        Vector3 fwdHint = mirrorMesh ? new Vector3(-forwardHint.x, forwardHint.y, forwardHint.z) : forwardHint;

        // 1) главная ось (PCA): ковариация + степенной метод
        Vector3 mean = Vector3.zero;
        for (int i = 0; i < n; i++) mean += verts[i];
        mean /= Mathf.Max(1, n);
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        for (int i = 0; i < n; i++)
        {
            Vector3 d = verts[i] - mean;
            xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z;
        }
        Vector3 axis = src.bounds.size.x >= src.bounds.size.y && src.bounds.size.x >= src.bounds.size.z ? Vector3.right
                     : src.bounds.size.y >= src.bounds.size.z ? Vector3.up : Vector3.forward;
        for (int it = 0; it < 40; it++)
        {
            var next = new Vector3(
                (float)(xx * axis.x + xy * axis.y + xz * axis.z),
                (float)(xy * axis.x + yy * axis.y + yz * axis.z),
                (float)(xz * axis.x + yz * axis.y + zz * axis.z));
            if (next.sqrMagnitude < 1e-20f) break;
            axis = next.normalized;
        }
        if (Vector3.Dot(axis, hint) > 0f) axis = -axis; // ось идёт от корневого конца к кончику
        lay.axis = axis;

        // 2) параметр u ∈ [0,1] вдоль оси от корня
        var t = new float[n];
        float tMin = float.MaxValue, tMax = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            t[i] = Vector3.Dot(verts[i] - mean, axis);
            if (t[i] < tMin) tMin = t[i];
            if (t[i] > tMax) tMax = t[i];
        }
        float len = Mathf.Max(1e-5f, tMax - tMin);
        lay.length = len;
        var u = new float[n];
        for (int i = 0; i < n; i++) u[i] = (t[i] - tMin) / len;

        int segs = jointSplits.Length + 1;
        var b = new float[segs + 1];
        b[0] = 0f; b[segs] = 1f;
        for (int j = 0; j < jointSplits.Length; j++) b[j + 1] = Mathf.Clamp(jointSplits[j], b[j] + 0.02f, 0.98f);

        // 3) точки осевой линии: центроиды тонких «срезов» меша (линия идёт по середине, а не по оси PCA)
        lay.joints = new Vector3[segs + 1];
        for (int k = 0; k <= segs; k++)
        {
            float lo = k == 0 ? 0f : k == segs ? 0.93f : b[k] - 0.035f;
            float hi = k == 0 ? 0.07f : k == segs ? 1.01f : b[k] + 0.035f;
            Vector3 c = Vector3.zero; int cnt = 0;
            for (int i = 0; i < n; i++) if (u[i] >= lo && u[i] <= hi) { c += verts[i]; cnt++; }
            Vector3 onAxis = mean + axis * (tMin + b[k] * len);
            Vector3 p = cnt > 0 ? c / cnt : onAxis;
            // по оси — ровно на границе сегмента, поперёк — по центру среза
            p += axis * (Vector3.Dot(onAxis - p, axis));
            lay.joints[k] = p;
        }

        // 4) повороты сегментов (Z — вдоль сегмента, Y — к «переду») и сферы
        Vector3 fwdPerp = Vector3.ProjectOnPlane(fwdHint, axis);
        if (fwdPerp.sqrMagnitude < 1e-6f) fwdPerp = Vector3.ProjectOnPlane(Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right, axis);
        lay.forward = fwdPerp.normalized;
        lay.boneRot = new Quaternion[segs];
        lay.segLength = new float[segs];
        lay.spheres = new Vector3[segs][];
        lay.radius = new float[segs];
        lay.mass01 = new float[segs];
        var dist = new List<float>();
        var centroids = new Vector3[segs];
        float massSum = 0f;
        for (int k = 0; k < segs; k++)
        {
            Vector3 a0 = lay.joints[k], a1 = lay.joints[k + 1];
            Vector3 dir = a1 - a0;
            float segLen = dir.magnitude;
            dir = segLen > 1e-6f ? dir / segLen : axis;
            Vector3 up = Vector3.ProjectOnPlane(lay.forward, dir);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.up, dir);
            lay.boneRot[k] = Quaternion.LookRotation(dir, up);
            lay.segLength[k] = segLen;

            dist.Clear();
            Vector3 c = Vector3.zero; int cnt = 0;
            for (int i = 0; i < n; i++)
            {
                if (u[i] < b[k] || u[i] > b[k + 1]) continue;
                Vector3 r = verts[i] - a0;
                dist.Add(Vector3.ProjectOnPlane(r, dir).magnitude);
                c += verts[i]; cnt++;
            }
            float rad;
            if (dist.Count > 0) { dist.Sort(); rad = dist[(int)(dist.Count * 0.6f)]; }
            else rad = segLen * 0.25f;
            rad = Mathf.Max(rad * colliderRadiusScale, len * 0.02f);
            lay.radius[k] = rad;
            centroids[k] = cnt > 0 ? c / cnt : (a0 + a1) * 0.5f;

            // центры сфер в осях сегмента: вдоль сегмента, со смещением к центроиду поперёк оси
            Quaternion inv = Quaternion.Inverse(lay.boneRot[k]);
            Vector3 cLocal = inv * (centroids[k] - a0);
            int count = Mathf.Clamp(Mathf.RoundToInt(segLen / (1.7f * rad)), 1, 3);
            lay.spheres[k] = new Vector3[count];
            for (int s = 0; s < count; s++)
            {
                float z = count == 1 ? Mathf.Clamp(cLocal.z, rad * 0.5f, Mathf.Max(rad * 0.5f, segLen - rad * 0.5f))
                                     : Mathf.Lerp(rad * 0.8f, Mathf.Max(rad * 0.8f, segLen - rad * 0.8f), s / (float)(count - 1));
                lay.spheres[k][s] = new Vector3(cLocal.x, cLocal.y, z);
            }
            float m = massWeights != null && k < massWeights.Length ? Mathf.Max(0.01f, massWeights[k]) : segLen * rad * rad;
            lay.mass01[k] = m;
            massSum += m;
        }
        for (int k = 0; k < segs; k++) lay.mass01[k] /= Mathf.Max(1e-6f, massSum);
        // соседние тела не должны отличаться по массе больше чем в 4 раза — иначе суставы «дрожат»
        for (int pass = 0; pass < 3; pass++)
            for (int k = 1; k < segs; k++)
            {
                float lo = Mathf.Min(lay.mass01[k], lay.mass01[k - 1]), hi = Mathf.Max(lay.mass01[k], lay.mass01[k - 1]);
                if (hi > lo * 4f)
                {
                    if (lay.mass01[k] < lay.mass01[k - 1]) lay.mass01[k] = lay.mass01[k - 1] / 4f;
                    else lay.mass01[k - 1] = lay.mass01[k] / 4f;
                }
            }
        massSum = 0f;
        for (int k = 0; k < segs; k++) massSum += lay.mass01[k];
        for (int k = 0; k < segs; k++) lay.mass01[k] /= massSum;

        // 5) веса кожи: вершина принадлежит своему сегменту, у суставов — плавный переход (smoothstep)
        var weights = new BoneWeight[n];
        for (int i = 0; i < n; i++)
        {
            int k = segs - 1;
            for (int s = 0; s < segs; s++) if (u[i] <= b[s + 1]) { k = s; break; }
            var w = new BoneWeight { boneIndex0 = k, weight0 = 1f };
            for (int j = 1; j < segs; j++)
            {
                float d = u[i] - b[j];
                if (Mathf.Abs(d) >= blendWidth) continue;
                float x = Mathf.SmoothStep(0f, 1f, (d + blendWidth) / (2f * blendWidth)); // 0 → сегмент j-1, 1 → сегмент j
                w = new BoneWeight { boneIndex0 = j - 1, weight0 = 1f - x, boneIndex1 = j, weight1 = x };
                break;
            }
            weights[i] = w;
        }

        var mesh = Instantiate(src);
        mesh.name = src.name + "_Ragdoll";
        mesh.boneWeights = weights;
        var bind = new Matrix4x4[segs];
        for (int k = 0; k < segs; k++) bind[k] = Matrix4x4.TRS(lay.joints[k], lay.boneRot[k], Vector3.one).inverse;
        mesh.bindposes = bind;
        lay.mesh = mesh;
        return lay;
    }

    // ------------------------------------------------------------------ сборка

    void Start()
    {
        if (buildOnStart) Build();
    }

    /// <summary>Собрать цепочку сегментов и перевести меш на скиннинг (повторный вызов ничего не делает).</summary>
    public void Build()
    {
        if (IsBuilt) return;
        if (!source) source = GetComponentInChildren<MeshFilter>(true);
        if (!source || !source.sharedMesh)
        {
            Debug.LogWarning($"[ProceduralLimbRagdoll] {name}: нет меша", this);
            return;
        }
        if (!source.sharedMesh.isReadable)
        {
            Debug.LogError($"[ProceduralLimbRagdoll] {name}: меш {source.sharedMesh.name} не Read/Write", this);
            return;
        }
        var visualRenderer = source.GetComponent<MeshRenderer>();
        layout = GetLayout(source.sharedMesh);
        int segs = layout.joints.Length - 1;

        // пространство меша = пространство Visual; кости и кожа живут в копиях его локального TRS
        rig = MakeChild("Rig", source.transform);
        var skinT = MakeChild("Skin", source.transform);

        Segments = new Rigidbody[segs];
        var bones = new Transform[segs];
        for (int k = 0; k < segs; k++)
        {
            var go = new GameObject("Segment_" + k);
            go.layer = gameObject.layer;
            go.transform.SetParent(rig, false);
            go.transform.SetLocalPositionAndRotation(layout.joints[k], layout.boneRot[k]);
            bones[k] = go.transform;

            foreach (var c in layout.spheres[k])
            {
                var sc = go.AddComponent<SphereCollider>();
                sc.center = c;
                sc.radius = layout.radius[k];
                if (physicsMaterial) sc.sharedMaterial = physicsMaterial;
            }
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = Mathf.Max(0.05f, totalMass * layout.mass01[k]);
            rb.linearDamping = linearDamping;
            rb.angularDamping = angularDamping;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            Segments[k] = rb;

            if (k > 0)
            {
                var j = go.AddComponent<CharacterJoint>();
                j.connectedBody = Segments[k - 1];
                j.anchor = Vector3.zero;
                j.axis = Vector3.forward;      // скрутка — вдоль сегмента
                j.swingAxis = Vector3.up;
                float swing = swingLimits != null && swingLimits.Length >= k ? swingLimits[k - 1] : 45f;
                j.lowTwistLimit = new SoftJointLimit { limit = -twistLimit };
                j.highTwistLimit = new SoftJointLimit { limit = twistLimit };
                j.swing1Limit = new SoftJointLimit { limit = swing };
                j.swing2Limit = new SoftJointLimit { limit = swing };
                j.enableProjection = true;
                j.projectionDistance = 0.02f;
                j.projectionAngle = 20f;
                j.enableCollision = false;
            }
        }

        // соседние сегменты не сталкиваются (CharacterJoint), несоседние — тоже не нужно
        for (int a = 0; a < segs; a++)
            for (int c = a + 2; c < segs; c++)
                foreach (var ca in Segments[a].GetComponents<Collider>())
                    foreach (var cc in Segments[c].GetComponents<Collider>())
                        Physics.IgnoreCollision(ca, cc, true);

        var smr = skinT.gameObject.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = layout.mesh;
        smr.bones = bones;
        smr.rootBone = bones[0];
        smr.quality = SkinQuality.Bone2;
        smr.updateWhenOffscreen = false;
        float l = layout.length;
        smr.localBounds = new Bounds(new Vector3(0f, 0f, l * 0.5f), Vector3.one * (l * 2.4f));
        if (visualRenderer)
        {
            smr.sharedMaterials = visualRenderer.sharedMaterials;
            smr.shadowCastingMode = visualRenderer.shadowCastingMode;
            smr.receiveShadows = visualRenderer.receiveShadows;
        }
        source.gameObject.SetActive(false);
    }

    Transform MakeChild(string childName, Transform like)
    {
        var go = new GameObject(childName);
        go.layer = gameObject.layer;
        var t = go.transform;
        t.SetParent(like.parent, false);
        t.SetLocalPositionAndRotation(like.localPosition, like.localRotation);
        t.localScale = like.localScale;
        return t;
    }

    // ------------------------------------------------------------------ поза и скорость

    /// <summary>
    /// Поставить часть так, чтобы корневой конец оказался в rootWorld, ось (корень → кончик) смотрела по axisWorld,
    /// а «перед» части — как можно ближе к forwardWorld. Вызывать после Build() до первого шага физики.
    /// </summary>
    public void AlignTo(Vector3 rootWorld, Vector3 axisWorld, Vector3 forwardWorld)
    {
        Build();
        if (layout == null || rig == null) return;
        Vector3 curAxis = rig.TransformDirection(layout.axis);
        Vector3 curFwd = rig.TransformDirection(layout.forward);
        Vector3 fw = Vector3.ProjectOnPlane(forwardWorld, axisWorld);
        if (fw.sqrMagnitude < 1e-6f) fw = Vector3.ProjectOnPlane(curFwd, axisWorld);
        if (fw.sqrMagnitude < 1e-6f) fw = Vector3.ProjectOnPlane(Vector3.up, axisWorld);
        if (axisWorld.sqrMagnitude < 1e-8f) return;
        Quaternion delta = Quaternion.LookRotation(axisWorld, fw) * Quaternion.Inverse(Quaternion.LookRotation(curAxis, curFwd));
        transform.rotation = delta * transform.rotation;
        transform.position += rootWorld - rig.TransformPoint(layout.joints[0]);
    }

    /// <summary>
    /// Согнуть цепочку по точкам мира (плечо, локоть, запястье, кончик пальцев…): каждый сегмент смотрит
    /// на следующую точку. Лишние точки игнорируются. Вызывать после AlignTo.
    /// </summary>
    public void PoseChain(IList<Vector3> points)
    {
        if (!IsBuilt || points == null || points.Count < 2) return;
        int segs = Segments.Length;
        for (int k = 0; k < segs && k + 1 < points.Count; k++)
        {
            var t = Segments[k].transform;
            if (k > 0)
            {
                var prev = Segments[k - 1].transform;
                t.position = prev.TransformPoint(new Vector3(0f, 0f, layout.segLength[k - 1]));
            }
            Vector3 want = points[k + 1] - points[k];
            if (want.sqrMagnitude < 1e-8f) continue;
            t.rotation = Quaternion.FromToRotation(t.forward, want) * t.rotation;
        }
    }

    /// <summary>Задать всем сегментам скорость и угловую скорость.</summary>
    public void SetVelocity(Vector3 linear, Vector3 angular)
    {
        if (!IsBuilt) return;
        foreach (var rb in Segments)
        {
            rb.linearVelocity = linear;
            rb.angularVelocity = angular;
        }
    }

    /// <summary>Точка на конце сегмента i (у кончика для последнего) в мире.</summary>
    public Vector3 SegmentEndWorld(int i)
    {
        if (!IsBuilt) return transform.position;
        i = Mathf.Clamp(i, 0, Segments.Length - 1);
        return Segments[i].transform.TransformPoint(new Vector3(0f, 0f, layout.segLength[i]));
    }
}
