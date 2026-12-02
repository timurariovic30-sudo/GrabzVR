using UnityEngine;

/// <summary>
/// Мелкий ошмёток (палец, кисть, кусок груди с рёбрами, кусок мяса): Rigidbody + Convex MeshCollider,
/// можно брать рукой (GoreGrabbable). При ударе о пол или стену оставляет кровавое пятно и брызги.
/// Живёт в пуле GoreGibPool (до 55 штук на сцене).
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class GoreGib : MonoBehaviour
{
    public enum Kind { Finger, Hand, ChestRibs, Meat }

    public Kind kind;
    [Tooltip("Длинная ось в осях объекта: от раны (корня) к кончику")]
    public Vector3 axisLocal = Vector3.right;
    [Tooltip("Точка раны (корень пальца, запястье) в осях объекта")]
    public Vector3 rootLocal;
    [Tooltip("С какой скорости удара появляется пятно (м/с)")]
    public float splatSpeed = 1.1f;
    [Tooltip("Сколько пятен оставляет один кусок")]
    public int maxSplats = 4;
    [Tooltip("Размер пятна от удара (м)")]
    public Vector2 splatSize = new Vector2(0.06f, 0.14f);

    /// <summary>Тело куска.</summary>
    public Rigidbody Body { get; private set; }
    /// <summary>Когда кусок появился (для очереди пула).</summary>
    public float SpawnTime { get; set; }
    /// <summary>Префаб, из которого сделан кусок (ключ пула).</summary>
    public GoreGib Source { get; set; }

    int splats;
    float nextSplat;
    GoreGrabbable grabbable;

    void Awake()
    {
        Body = GetComponent<Rigidbody>();
        grabbable = GetComponent<GoreGrabbable>();
    }

    /// <summary>Кусок в руке — пул его не переиспользует.</summary>
    public bool IsHeld => grabbable && grabbable.IsHeld;

    /// <summary>Сбросить счётчик пятен (кусок взят из пула заново).</summary>
    public void ResetGib()
    {
        splats = 0;
        nextSplat = 0f;
    }

    void OnCollisionEnter(Collision c)
    {
        if (splats >= maxSplats || Time.time < nextSplat) return;
        float speed = c.relativeVelocity.magnitude;
        if (speed < splatSpeed) return;
        var blood = GoreBloodSystem.Instance;
        if (!blood || ((1 << c.gameObject.layer) & blood.worldLayers) == 0) return;
        var cp = c.GetContact(0);
        float k = Mathf.InverseLerp(splatSpeed, splatSpeed * 4f, speed);
        blood.SpawnDecal(cp.point, cp.normal, Mathf.Lerp(splatSize.x, splatSize.y, k), -c.relativeVelocity);
        blood.Spray(cp.point, cp.normal, Mathf.RoundToInt(Mathf.Lerp(3f, 10f, k)));
        splats++;
        nextSplat = Time.time + 0.15f;
    }
}
