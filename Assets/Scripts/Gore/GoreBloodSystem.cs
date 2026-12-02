using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// «Живая» стилизованная кровь, оптимизированная под Quest (всё непрозрачное — без прозрачного овердроу):
///  • многослойный выброс: кровавая пыль (мелкие быстрые брызги без следов), тяжёлые капли с гравитацией
///    (толчками, как бьёт сердце) и струя из раны, которая тянется за костью раны;
///  • у каждой капли свой оттенок — от ярко-алого до густого бордового и запёкшегося; материалы влажные (блик);
///  • капли бьются о пол, стены и о саму гориллу (коллайдеры слоя GoreSplat на костях) — на теле пятна
///    прилипают к кости и ездят вместе с ней;
///  • пятна — пул квадов с Alpha Clipping (до maxDecals на сцене): 9 рваных форм атласа 3×3, вытянутые брызги
///    ложатся по направлению полёта капли; капли, упавшие рядом с пятном, растят его в лужу, большая лужа темнеет;
///  • капель из раны — короткоживущая система на кости раны.
/// Пулы живут в корне сцены и создаются заранее.
/// </summary>
public class GoreBloodSystem : MonoBehaviour
{
    /// <summary>Последняя включённая система (для GoreBloodParticles, GoreGib без явной ссылки).</summary>
    public static GoreBloodSystem Instance { get; private set; }

    [Header("Частицы")]
    [Tooltip("Тяжёлые капли с коллизией (ParticleSystem + GoreBloodParticles)")]
    public ParticleSystem burstPrefab;
    [Tooltip("Кровавая пыль: мелкие быстрые брызги без коллизии")]
    public ParticleSystem mistPrefab;
    [Tooltip("Струя из раны: поток капель с коллизией")]
    public ParticleSystem jetPrefab;
    [Tooltip("Капель из раны")]
    public ParticleSystem dripPrefab;
    public int burstPoolSize = 6;

    [Header("Пятна и лужи")]
    [Tooltip("Материалы пятна по оттенкам: алый, красный, бордовый, запёкшийся (непрозрачные, Alpha Clipping, атлас 3×3)")]
    public Material[] decalMaterials;
    [Tooltip("Устаревшее поле (один материал) — используется, если decalMaterials пуст")]
    public Material decalMaterial;
    [Range(8, 120)] public int maxDecals = 60;
    [Range(0, 80)] public int maxBodyDecals = 40;
    public Vector2 decalSize = new Vector2(0.12f, 0.32f);
    [Tooltip("Капля ближе этого к пятну растит его, а не ставит новое (м)")]
    public float puddleMergeRadius = 0.07f;
    [Tooltip("На сколько растёт лужа от каждой капли (м)")]
    public float puddleGrowth = 0.04f;
    public float puddleMaxSize = 0.7f;
    [Tooltip("Не больше стольких новых пятен за кадр")]
    public int maxDecalsPerFrame = 16;
    [Tooltip("Слои мира, на которых остаются пятна")]
    public LayerMask worldLayers = 1;
    [Tooltip("Имя слоя коллайдеров тела гориллы для брызг на модели")]
    public string splatLayerName = "GoreSplat";

    class Decal { public Transform t; public MeshRenderer r; public float size; public Vector3 normal; public bool active; public int tone; }

    const int Grid = 3;
    Transform container;
    readonly List<ParticleSystem> bursts = new List<ParticleSystem>();
    readonly List<ParticleSystem> mists = new List<ParticleSystem>();
    readonly List<ParticleSystem> jets = new List<ParticleSystem>();
    readonly List<ParticleSystem> drips = new List<ParticleSystem>();
    Decal[] decals, bodyDecals;
    Mesh[] decalMeshes;
    int nextDecal, nextBody, decalsThisFrame, frame = -1, splatLayer = -1;

    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    void Awake()
    {
        Instance = this;
        container = new GameObject("GoreBlood (pool)").transform; // корень сцены
        decalMeshes = new Mesh[Grid * Grid];
        for (int i = 0; i < decalMeshes.Length; i++) decalMeshes[i] = MakeQuad(i);
        decals = new Decal[Mathf.Max(1, maxDecals)];
        bodyDecals = new Decal[Mathf.Max(0, maxBodyDecals)];
        splatLayer = LayerMask.NameToLayer(splatLayerName);
        if ((decalMaterials == null || decalMaterials.Length == 0) && decalMaterial) decalMaterials = new[] { decalMaterial };
    }

    void Start()
    {
        // пулы создаём заранее: первый отрыв не должен тормозить кадр созданием объектов
        Fill(bursts, burstPrefab, burstPoolSize, "BloodBurst_");
        Fill(mists, mistPrefab, 3, "BloodMist_");
        Fill(jets, jetPrefab, 3, "BloodJet_");
        Fill(drips, dripPrefab, 4, "BloodDrip_");
        for (int i = 0; i < decals.Length; i++) decals[i] = MakeDecalSlot("BloodDecal_" + i);
        for (int i = 0; i < bodyDecals.Length; i++) bodyDecals[i] = MakeDecalSlot("BodyBlood_" + i);
    }

    void OnDestroy()
    {
        if (container) Destroy(container.gameObject);
        foreach (var d in bodyDecals ?? new Decal[0]) if (d != null && d.t) Destroy(d.t.gameObject);
        if (decalMeshes != null) foreach (var m in decalMeshes) if (m) Destroy(m);
    }

    void Fill(List<ParticleSystem> list, ParticleSystem prefab, int count, string prefix)
    {
        if (!prefab) return;
        while (list.Count < count) list.Add(Make(prefab, prefix + list.Count));
    }

    ParticleSystem Make(ParticleSystem prefab, string name)
    {
        var ps = Instantiate(prefab, container);
        ps.name = name;
        var fwd = ps.GetComponent<GoreBloodParticles>();
        if (fwd) fwd.system = this;
        return ps;
    }

    /// Квадрат в плоскости XZ (нормаль +Y), UV — клетка атласа 3×3. Клетки 0–3 круглые, 4–8 вытянуты по +Z.
    static Mesh MakeQuad(int cell)
    {
        float s = 1f / Grid, u0 = (cell % Grid) * s, v0 = (cell / Grid) * s;
        var m = new Mesh { name = "GoreDecalQuad_" + cell };
        m.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(-0.5f, 0, 0.5f) };
        m.uv = new[] { new Vector2(u0, v0), new Vector2(u0 + s, v0), new Vector2(u0 + s, v0 + s), new Vector2(u0, v0 + s) };
        m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        m.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.RecalculateBounds();
        return m;
    }

    Decal MakeDecalSlot(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(container, false);
        go.AddComponent<MeshFilter>().sharedMesh = decalMeshes[0];
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = Tone(1);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = true;
        go.SetActive(false);
        return new Decal { t = go.transform, r = mr };
    }

    Material Tone(int i)
    {
        if (decalMaterials == null || decalMaterials.Length == 0) return decalMaterial;
        return decalMaterials[Mathf.Clamp(i, 0, decalMaterials.Length - 1)];
    }

    /// Случайный оттенок: чаще красный и бордовый, реже алый и запёкшийся.
    int RandomTone()
    {
        int n = decalMaterials != null ? decalMaterials.Length : 1;
        if (n <= 1) return 0;
        float r = Random.value;
        int t = r < 0.22f ? 0 : r < 0.6f ? 1 : r < 0.86f ? 2 : 3;
        return Mathf.Min(t, n - 1);
    }

    // ------------------------------------------------------------------ выброс

    /// <summary>
    /// Многослойный выброс из раны в направлении direction: кровавая пыль + тяжёлые капли толчками + струя.
    /// strength — множитель количества (1 — оторванная рука, 0.3 — палец, 2 — разрыв тела).
    /// follow — кость раны: толчки и струя идут из её текущей позиции.
    /// </summary>
    public void Burst(Vector3 position, Vector3 direction, float strength = 1f, Transform follow = null)
    {
        if (direction.sqrMagnitude < 1e-6f) direction = Vector3.up;
        direction.Normalize();
        strength = Mathf.Max(0.05f, strength);
        // 1) пыль — сразу, широким конусом
        var mist = Get(mists, mistPrefab, "BloodMist_");
        if (mist)
        {
            mist.transform.SetPositionAndRotation(follow ? follow.position : position, Quaternion.LookRotation(direction));
            mist.Emit(Mathf.RoundToInt(70 * strength));
        }
        // 2) тяжёлые капли — три толчка
        if (burstPrefab) StartCoroutine(HeavyRoutine(position, direction, Mathf.RoundToInt(90 * strength), follow));
        // 3) струя из раны — тянется за костью
        if (jetPrefab) StartCoroutine(JetRoutine(position, direction, strength, follow));
    }

    IEnumerator HeavyRoutine(Vector3 pos, Vector3 dir, int count, Transform follow)
    {
        var ps = Get(bursts, burstPrefab, "BloodBurst_");
        if (!ps) yield break;
        const int pulses = 3;
        int left = count;
        for (int p = 0; p < pulses; p++)
        {
            ps.transform.SetPositionAndRotation(follow ? follow.position : pos, Quaternion.LookRotation(dir));
            var main = ps.main;
            float fade = 1f - 0.22f * p;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f * fade, 5.2f * fade);
            int n = p == pulses - 1 ? left : Mathf.Min(left, Mathf.RoundToInt(count * (p == 0 ? 0.5f : 0.25f)));
            left -= n;
            if (n > 0) ps.Emit(n);
            if (p < pulses - 1) yield return new WaitForSeconds(0.11f);
        }
    }

    IEnumerator JetRoutine(Vector3 pos, Vector3 dir, float strength, Transform follow)
    {
        var ps = Get(jets, jetPrefab, "BloodJet_");
        if (!ps) yield break;
        float duration = Mathf.Lerp(0.45f, 0.9f, Mathf.Clamp01(strength / 2f));
        float rate = 150f * Mathf.Sqrt(strength);
        float t = 0f, acc = 0f;
        while (t < duration)
        {
            ps.transform.SetPositionAndRotation(follow ? follow.position : pos, Quaternion.LookRotation(dir));
            // напор падает: струя «ослабевает» к концу
            acc += rate * (1f - t / duration) * Time.deltaTime;
            int n = Mathf.FloorToInt(acc);
            if (n > 0) { ps.Emit(n); acc -= n; }
            t += Time.deltaTime;
            yield return null;
        }
    }

    /// <summary>Несколько тяжёлых капель от удара куска о поверхность.</summary>
    public void Spray(Vector3 position, Vector3 normal, int count)
    {
        var ps = Get(bursts, burstPrefab, "BloodBurst_");
        if (!ps || count <= 0) return;
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
        ps.transform.SetPositionAndRotation(position + normal * 0.02f, Quaternion.LookRotation(normal));
        var main = ps.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
        ps.Emit(count);
    }

    ParticleSystem Get(List<ParticleSystem> list, ParticleSystem prefab, string prefix)
    {
        if (!prefab) return null;
        foreach (var b in list) if (b && b.particleCount == 0) return b;
        if (list.Count < burstPoolSize * 2)
        {
            var b = Make(prefab, prefix + list.Count);
            list.Add(b);
            return b;
        }
        // все заняты — берём самый старый (его живые частицы продолжат лететь)
        var oldest = list[0];
        list.RemoveAt(0);
        list.Add(oldest);
        return oldest;
    }

    // ------------------------------------------------------------------ капель

    /// <summary>Капель из раны: редкие капли вниз duration секунд (частота плавно падает). Остановить — StopDrip.</summary>
    public ParticleSystem StartDrip(Transform parent, Vector3 localPosition, float duration, float ratePerSecond = 5f)
    {
        if (!dripPrefab || !parent) return null;
        ParticleSystem ps = null;
        foreach (var d in drips) if (d && !d.isPlaying && d.particleCount == 0) { ps = d; break; }
        if (!ps) { ps = Make(dripPrefab, "BloodDrip_" + drips.Count); drips.Add(ps); }
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.transform.SetParent(parent, false);
        ps.transform.localPosition = localPosition;
        ps.transform.localRotation = Quaternion.identity;
        var main = ps.main;
        main.duration = Mathf.Max(0.5f, duration);
        var em = ps.emission;
        em.rateOverTime = new ParticleSystem.MinMaxCurve(ratePerSecond,
            new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.35f, 0.6f), new Keyframe(1f, 0.25f)));
        ps.Play(true);
        StartCoroutine(ReturnDripWhenDone(ps, duration + 0.1f));
        return ps;
    }

    IEnumerator ReturnDripWhenDone(ParticleSystem ps, float after)
    {
        yield return new WaitForSeconds(after);
        if (ps && ps.transform.parent != container) ps.transform.SetParent(container, true);
    }

    /// <summary>Остановить капель (игрок восстановлен).</summary>
    public void StopDrip(ParticleSystem ps)
    {
        if (!ps) return;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        ps.transform.SetParent(container, true);
    }

    // ------------------------------------------------------------------ пятна

    /// <summary>Капля упала (из GoreBloodParticles): пятно на мире или на теле гориллы.</summary>
    public void OnDropHit(Vector3 point, Vector3 normal, float dropSize, Vector3 velocity, Component hit)
    {
        if (frame != Time.frameCount) { frame = Time.frameCount; decalsThisFrame = 0; }
        if (decalsThisFrame >= maxDecalsPerFrame) return;
        decalsThisFrame++;
        if (hit && splatLayer >= 0 && hit.gameObject.layer == splatLayer)
        {
            SpawnBodyDecal(hit.transform, point, normal, Mathf.Clamp(dropSize * Random.Range(1.4f, 2.6f), 0.025f, 0.09f), velocity);
            return;
        }
        float size = Mathf.Clamp(dropSize * Random.Range(3.2f, 5.2f), decalSize.x, decalSize.y);
        SpawnDecal(point, normal, size, velocity);
    }

    /// <summary>Пятно на мире (или рост лужи, если рядом уже есть пятно). dir — куда летела капля (для вытянутых брызг).</summary>
    public void SpawnDecal(Vector3 point, Vector3 normal, float size, Vector3 dir = default)
    {
        if (decals == null) return;
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
        normal.Normalize();

        float merge2 = puddleMergeRadius * puddleMergeRadius;
        Decal best = null; float bestD = float.MaxValue;
        foreach (var d in decals)
        {
            if (d == null || !d.active || !d.t) continue;
            if (Vector3.Dot(d.normal, normal) < 0.85f) continue;
            float dd = (d.t.position - point).sqrMagnitude;
            float r = Mathf.Max(merge2, d.size * d.size * 0.2f);
            if (dd < r && dd < bestD) { bestD = dd; best = d; }
        }
        if (best != null)
        {
            if (best.size < puddleMaxSize)
            {
                best.size = Mathf.Min(puddleMaxSize, best.size + puddleGrowth);
                best.t.localScale = Vector3.one * best.size;
                // большая лужа густеет и темнеет
                if (best.size > 0.3f && best.tone < 2) { best.tone = 2; best.r.sharedMaterial = Tone(2); }
            }
            return;
        }

        var slot = decals[nextDecal] ?? (decals[nextDecal] = MakeDecalSlot("BloodDecal_" + nextDecal));
        float lift = 0.003f + (nextDecal % 16) * 0.00025f;
        Place(slot, container, point + normal * lift, normal, size, dir);
        nextDecal = (nextDecal + 1) % decals.Length;
    }

    void SpawnBodyDecal(Transform bone, Vector3 point, Vector3 normal, float size, Vector3 dir)
    {
        if (bodyDecals == null || bodyDecals.Length == 0) return;
        var slot = bodyDecals[nextBody] ?? (bodyDecals[nextBody] = MakeDecalSlot("BodyBlood_" + nextBody));
        Place(slot, bone, point + normal * 0.004f, normal, size, dir);
        nextBody = (nextBody + 1) % bodyDecals.Length;
    }

    void Place(Decal slot, Transform parent, Vector3 pos, Vector3 normal, float size, Vector3 dir)
    {
        Vector3 along = Vector3.ProjectOnPlane(dir, normal);
        bool directional = along.sqrMagnitude > 0.4f;   // капля летела вскользь — вытянутые брызги
        int cell = directional ? Random.Range(4, Grid * Grid) : Random.Range(0, 4);
        // квад лежит в XZ (нормаль +Y), вытянутые формы атласа — вдоль +Z: +Z → по полёту капли, +Y → нормаль
        Quaternion rot = directional
            ? Quaternion.LookRotation(along.normalized, normal)
            : Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up);
        slot.t.GetComponent<MeshFilter>().sharedMesh = decalMeshes[cell];
        slot.tone = RandomTone();
        slot.r.sharedMaterial = Tone(slot.tone);
        slot.t.SetParent(parent, true);
        slot.t.SetPositionAndRotation(pos, rot);
        Vector3 ls = parent ? parent.lossyScale : Vector3.one;
        float sx = Mathf.Abs(ls.x) > 1e-4f ? Mathf.Abs(ls.x) : 1f;
        slot.t.localScale = Vector3.one * (size / sx) * (directional ? 1.15f : 1f);
        slot.size = size;
        slot.normal = normal;
        slot.t.gameObject.SetActive(true);
        slot.active = true;
    }

    /// <summary>Убрать все пятна с мира.</summary>
    public void ClearDecals()
    {
        if (decals != null) foreach (var d in decals) if (d != null && d.t) { d.active = false; d.t.gameObject.SetActive(false); }
    }

    /// <summary>Снять пятна крови с тела (всё, что прилипло к костям внутри root) — при восстановлении.</summary>
    public void ClearBodyDecals(Transform root)
    {
        if (bodyDecals == null) return;
        foreach (var d in bodyDecals)
        {
            if (d == null || !d.t || !d.active) continue;
            if (root && !d.t.IsChildOf(root)) continue;
            d.active = false;
            d.t.SetParent(container, false);
            d.t.gameObject.SetActive(false);
        }
    }

    /// <summary>Сколько пятен сейчас лежит на мире (для автотеста).</summary>
    public int ActiveDecalCount
    {
        get { int n = 0; if (decals != null) foreach (var d in decals) if (d != null && d.active) n++; return n; }
    }

    /// <summary>Сколько пятен прилипло к телам (для автотеста).</summary>
    public int ActiveBodyDecalCount
    {
        get { int n = 0; if (bodyDecals != null) foreach (var d in bodyDecals) if (d != null && d.active && d.t && d.t.gameObject.activeInHierarchy) n++; return n; }
    }
}
