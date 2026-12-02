using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Стилизованная кровь, оптимизированная под Quest:
///  • выброс — пул ParticleSystem с непрозрачными Mesh-частицами-каплями (без прозрачного овердроу),
///    капли сталкиваются с полом и стенами (World collision, только слой мира);
///  • капель из раны — короткоживущая ParticleSystem, прикреплённая к кости раны;
///  • пятна и лужи — пул плоских квадов с alpha-clip (до maxDecals штук, старые переиспользуются);
///    капли, упавшие рядом с уже лежащим пятном, растят его в лужу.
/// Пул объектов создаётся в корне сцены, поэтому лужи не ездят за игроком.
/// </summary>
public class GoreBloodSystem : MonoBehaviour
{
    /// <summary>Последняя включённая система (для GoreBloodParticles без явной ссылки).</summary>
    public static GoreBloodSystem Instance { get; private set; }

    [Header("Капли")]
    [Tooltip("Префаб выброса (ParticleSystem с GoreBloodParticles)")]
    public ParticleSystem burstPrefab;
    [Tooltip("Префаб капели из раны")]
    public ParticleSystem dripPrefab;
    public int burstPoolSize = 6;

    [Header("Пятна и лужи")]
    [Tooltip("Материал пятна: непрозрачный, Alpha Clipping, атлас 2×2")]
    public Material decalMaterial;
    [Range(8, 120)] public int maxDecals = 60;
    public Vector2 decalSize = new Vector2(0.07f, 0.16f);
    [Tooltip("Капля ближе этого к пятну растит его, а не ставит новое (м)")]
    public float puddleMergeRadius = 0.09f;
    [Tooltip("На сколько растёт лужа от каждой капли (м)")]
    public float puddleGrowth = 0.025f;
    public float puddleMaxSize = 0.55f;
    [Tooltip("Не больше стольких новых пятен за кадр")]
    public int maxDecalsPerFrame = 10;

    class Decal { public Transform t; public float size; public Vector3 normal; public bool active; }

    Transform container;
    readonly List<ParticleSystem> bursts = new List<ParticleSystem>();
    readonly List<ParticleSystem> drips = new List<ParticleSystem>();
    Decal[] decals;
    Mesh[] decalMeshes;
    int nextDecal, decalsThisFrame, frame = -1;

    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    void Awake()
    {
        Instance = this;
        container = new GameObject("GoreBlood (pool)").transform; // корень сцены
        decalMeshes = new Mesh[4];
        for (int i = 0; i < 4; i++) decalMeshes[i] = MakeQuad(i);
        decals = new Decal[Mathf.Max(1, maxDecals)];
    }

    void OnDestroy()
    {
        if (container) Destroy(container.gameObject);
        if (decalMeshes != null) foreach (var m in decalMeshes) if (m) Destroy(m);
    }

    /// Квадрат в плоскости XZ (нормаль +Y) с UV на одну из четырёх клеток атласа 2×2.
    static Mesh MakeQuad(int cell)
    {
        float u0 = (cell % 2) * 0.5f, v0 = (cell / 2) * 0.5f;
        var m = new Mesh { name = "GoreDecalQuad_" + cell };
        m.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(-0.5f, 0, 0.5f) };
        m.uv = new[] { new Vector2(u0, v0), new Vector2(u0 + 0.5f, v0), new Vector2(u0 + 0.5f, v0 + 0.5f), new Vector2(u0, v0 + 0.5f) };
        m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        m.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.RecalculateBounds();
        return m;
    }

    // ------------------------------------------------------------------ выброс

    /// <summary>
    /// Мощный выброс капель из точки в направлении dir: несколько толчков подряд («как сердце бьётся»).
    /// follow — кость раны: каждый следующий толчок вылетает из её текущей позиции.
    /// </summary>
    public void Burst(Vector3 position, Vector3 direction, int count = 60, float speedMin = 1.6f, float speedMax = 4.8f,
        float coneAngle = 28f, int pulses = 3, float pulseInterval = 0.11f, Transform follow = null)
    {
        if (!burstPrefab) return;
        StartCoroutine(BurstRoutine(position, direction, count, speedMin, speedMax, coneAngle, Mathf.Max(1, pulses), pulseInterval, follow));
    }

    IEnumerator BurstRoutine(Vector3 pos, Vector3 dir, int count, float vMin, float vMax, float cone, int pulses, float interval, Transform follow)
    {
        var ps = GetBurst();
        int left = count;
        for (int p = 0; p < pulses; p++)
        {
            Vector3 at = follow ? follow.position : pos;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.up;
            ps.transform.SetPositionAndRotation(at, Quaternion.LookRotation(dir));
            var shape = ps.shape;
            shape.angle = cone;
            var main = ps.main;
            float fade = 1f - 0.22f * p;                      // каждый следующий толчок слабее
            main.startSpeed = new ParticleSystem.MinMaxCurve(vMin * fade, vMax * fade);
            int n = p == pulses - 1 ? left : Mathf.RoundToInt(count * (p == 0 ? 0.5f : 0.5f / (pulses - 1)));
            n = Mathf.Clamp(n, 0, left);
            left -= n;
            if (n > 0) ps.Emit(n);
            if (p < pulses - 1) yield return new WaitForSeconds(interval);
        }
    }

    ParticleSystem GetBurst()
    {
        // свободная (без живых частиц) или самая старая
        foreach (var b in bursts) if (b && b.particleCount == 0) return b;
        if (bursts.Count < burstPoolSize)
        {
            var b = Instantiate(burstPrefab, container);
            b.name = "BloodBurst_" + bursts.Count;
            Bind(b);
            bursts.Add(b);
            return b;
        }
        var oldest = bursts[0];
        bursts.RemoveAt(0);
        bursts.Add(oldest);
        return oldest;
    }

    void Bind(ParticleSystem ps)
    {
        var fwd = ps.GetComponent<GoreBloodParticles>();
        if (!fwd) fwd = ps.gameObject.AddComponent<GoreBloodParticles>();
        fwd.system = this;
    }

    // ------------------------------------------------------------------ капель

    /// <summary>
    /// Начать капель из раны: редкие капли вниз в течение duration секунд (частота плавно падает).
    /// Возвращает систему частиц — её можно остановить через StopDrip.
    /// </summary>
    public ParticleSystem StartDrip(Transform parent, Vector3 localPosition, float duration, float ratePerSecond = 5f)
    {
        if (!dripPrefab || !parent) return null;
        ParticleSystem ps = null;
        foreach (var d in drips) if (d && !d.isPlaying && d.particleCount == 0) { ps = d; break; }
        if (!ps)
        {
            ps = Instantiate(dripPrefab, container);
            ps.name = "BloodDrip_" + drips.Count;
            Bind(ps);
            drips.Add(ps);
        }
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.transform.SetParent(parent, false);
        ps.transform.localPosition = localPosition;
        ps.transform.localRotation = Quaternion.identity;
        var main = ps.main;
        main.duration = Mathf.Max(0.5f, duration);
        var em = ps.emission;
        // частота: ratePerSecond в начале → четверть к концу
        em.rateOverTime = new ParticleSystem.MinMaxCurve(ratePerSecond,
            new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.35f, 0.6f), new Keyframe(1f, 0.25f)));
        ps.Play(true);
        StartCoroutine(ReturnDripWhenDone(ps, duration + 0.1f));
        return ps;
    }

    IEnumerator ReturnDripWhenDone(ParticleSystem ps, float after)
    {
        yield return new WaitForSeconds(after);
        if (ps && ps.transform.parent != container) ps.transform.SetParent(container, true); // частицы в мире — долетят
    }

    /// <summary>Остановить капель (игрок восстановлен).</summary>
    public void StopDrip(ParticleSystem ps)
    {
        if (!ps) return;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        ps.transform.SetParent(container, true);
    }

    // ------------------------------------------------------------------ пятна и лужи

    /// <summary>Капля упала на поверхность (из GoreBloodParticles).</summary>
    public void OnDropHit(Vector3 point, Vector3 normal, float dropSize)
    {
        if (frame != Time.frameCount) { frame = Time.frameCount; decalsThisFrame = 0; }
        if (decalsThisFrame >= maxDecalsPerFrame) return;
        decalsThisFrame++;
        float size = Mathf.Clamp(dropSize * Random.Range(3.2f, 5.2f), decalSize.x, decalSize.y);
        SpawnDecal(point, normal, size);
    }

    /// <summary>Положить пятно (или дорастить лужу, если рядом уже есть пятно).</summary>
    public void SpawnDecal(Vector3 point, Vector3 normal, float size)
    {
        if (decals == null || !decalMaterial) return;
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
        normal.Normalize();

        // рядом уже есть пятно на той же поверхности — растим лужу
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
            }
            return;
        }

        var slot = decals[nextDecal];
        if (slot == null)
        {
            var go = new GameObject("BloodDecal_" + nextDecal);
            go.transform.SetParent(container, false);
            go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = decalMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
            slot = new Decal { t = go.transform };
            decals[nextDecal] = slot;
        }
        slot.t.GetComponent<MeshFilter>().sharedMesh = decalMeshes[Random.Range(0, decalMeshes.Length)];
        // чуть над поверхностью; каждое новое пятно на волосок выше — без мерцания при наложении
        float lift = 0.003f + (nextDecal % 16) * 0.00025f;
        slot.t.SetPositionAndRotation(point + normal * lift,
            Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up));
        slot.size = size;
        slot.normal = normal;
        slot.t.localScale = Vector3.one * size;
        slot.t.gameObject.SetActive(true);
        slot.active = true;
        nextDecal = (nextDecal + 1) % decals.Length;
    }

    /// <summary>Убрать все пятна.</summary>
    public void ClearDecals()
    {
        if (decals == null) return;
        foreach (var d in decals)
            if (d != null && d.t) { d.active = false; d.t.gameObject.SetActive(false); }
    }

    /// <summary>Сколько пятен сейчас лежит (для автотеста).</summary>
    public int ActiveDecalCount
    {
        get
        {
            int n = 0;
            if (decals != null) foreach (var d in decals) if (d != null && d.active) n++;
            return n;
        }
    }
}
