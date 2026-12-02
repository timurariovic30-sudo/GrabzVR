using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Пул мелких ошмётков: не больше maxActive кусков на сцене одновременно (для стабильного FPS на Quest).
/// Когда лимит достигнут, самый старый кусок (не в руке) возвращается в пул и переиспользуется.
/// Куски живут в корне сцены, создаются заранее (prewarm) — взрыв не создаёт объекты в кадре.
/// </summary>
public class GoreGibPool : MonoBehaviour
{
    /// <summary>Пул сцены (последний включённый).</summary>
    public static GoreGibPool Instance { get; private set; }

    [Tooltip("Префабы ошмётков: палец, кисть, кусок груди, куски мяса (несколько вариантов)")]
    public GoreGib[] prefabs;
    [Range(10, 120)] public int maxActive = 55;
    [Tooltip("Сколько кусков каждого префаба создать заранее")]
    public int prewarmEach = 4;

    readonly List<GoreGib> active = new List<GoreGib>();
    readonly Dictionary<GoreGib, Stack<GoreGib>> free = new Dictionary<GoreGib, Stack<GoreGib>>();
    Transform container;

    /// <summary>Сколько кусков сейчас на сцене.</summary>
    public int ActiveCount { get { active.RemoveAll(g => !g); return active.Count; } }

    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    void Awake()
    {
        Instance = this;
        container = new GameObject("GoreGibs (pool)").transform; // корень сцены
    }

    void Start()
    {
        if (prefabs == null) return;
        foreach (var p in prefabs)
        {
            if (!p) continue;
            var stack = Stack(p);
            for (int i = 0; i < prewarmEach; i++) stack.Push(Create(p));
        }
    }

    void OnDestroy()
    {
        if (container) Destroy(container.gameObject);
    }

    Stack<GoreGib> Stack(GoreGib prefab)
    {
        if (!free.TryGetValue(prefab, out var s)) free[prefab] = s = new Stack<GoreGib>();
        return s;
    }

    GoreGib Create(GoreGib prefab)
    {
        var g = Instantiate(prefab, container);
        g.Source = prefab;
        g.gameObject.SetActive(false);
        return g;
    }

    /// <summary>Случайный префаб нужного вида.</summary>
    public GoreGib PrefabOf(GoreGib.Kind kind)
    {
        if (prefabs == null) return null;
        int count = 0;
        foreach (var p in prefabs) if (p && p.kind == kind) count++;
        if (count == 0) return null;
        int pick = Random.Range(0, count);
        foreach (var p in prefabs)
            if (p && p.kind == kind && pick-- == 0) return p;
        return null;
    }

    /// <summary>Выпустить кусок вида kind с позой и скоростью. Возвращает кусок (или null, если префаба нет).</summary>
    public GoreGib Spawn(GoreGib.Kind kind, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity)
    {
        var prefab = PrefabOf(kind);
        if (!prefab) return null;
        // лимит: возвращаем в пул самый старый кусок, который никто не держит
        active.RemoveAll(g => !g);
        while (active.Count >= maxActive)
        {
            int idx = active.FindIndex(g => !g.IsHeld);
            if (idx < 0) break;
            Recycle(active[idx]);
        }
        var stack = Stack(prefab);
        var gib = stack.Count > 0 ? stack.Pop() : Create(prefab);
        gib.transform.SetPositionAndRotation(position, rotation);
        gib.ResetGib();
        gib.SpawnTime = Time.time;
        gib.gameObject.SetActive(true);
        var rb = gib.Body ? gib.Body : gib.GetComponent<Rigidbody>();
        rb.position = position;
        rb.rotation = rotation;
        rb.linearVelocity = velocity;
        rb.angularVelocity = angularVelocity;
        active.Add(gib);
        return gib;
    }

    /// <summary>Выпустить кусок так, чтобы его корень (рана) был в rootWorld, а ось смотрела по axisWorld.</summary>
    public GoreGib SpawnAligned(GoreGib.Kind kind, Vector3 rootWorld, Vector3 axisWorld, Vector3 velocity, Vector3 angularVelocity)
    {
        var prefab = PrefabOf(kind);
        if (!prefab) return null;
        Vector3 ax = prefab.axisLocal.sqrMagnitude > 1e-6f ? prefab.axisLocal.normalized : Vector3.right;
        Quaternion rot = axisWorld.sqrMagnitude > 1e-8f ? Quaternion.FromToRotation(ax, axisWorld.normalized) : Random.rotation;
        Vector3 pos = rootWorld - rot * Vector3.Scale(prefab.rootLocal, prefab.transform.localScale);
        return Spawn(kind, pos, rot, velocity, angularVelocity);
    }

    void Recycle(GoreGib g)
    {
        active.Remove(g);
        if (!g) return;
        var grab = g.GetComponent<GoreGrabbable>();
        if (grab && grab.Holder) grab.Holder.Release();
        g.gameObject.SetActive(false);
        if (g.Source) Stack(g.Source).Push(g);
    }

    /// <summary>Убрать все куски со сцены.</summary>
    public void ClearAll()
    {
        for (int i = active.Count - 1; i >= 0; i--) Recycle(active[i]);
        active.Clear();
    }
}
