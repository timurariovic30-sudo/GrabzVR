using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Хват рукой VR-рига (вешается на сферу-руку GorillaLocomotion). Курок или кнопка хвата:
///  • оторванная часть или ошмёток (GoreGrabbable) — взять и нести, отпустить — бросить (velocity tracking:
///    часть сохраняет скорость руки, сегменты ragdoll болтаются);
///  • место на живом теле (GoreGrabPoint: палец, рука, голова, торс — своё или манекена) — держать и тянуть:
///    натяжение = расстояние от руки до точки; больше порога точки — часть отрывается (GorillaDismemberment)
///    и сразу оказывается в этой руке. Свою же руку и пальцы той же стороны схватить нельзя.
/// В ПК-режиме кнопки не читаются — хватом управляет GoreDesktopRig (externalControl).
/// Компонент выключают, когда руку оторвали.
/// </summary>
public class GoreGrabber : MonoBehaviour
{
    public enum Hand { Left, Right }

    public Hand hand = Hand.Left;
    [Tooltip("Чьё это тело — чтобы рука не хватала саму себя")]
    public GorillaDismemberment self;
    [Tooltip("Радиус хвата вокруг руки (м)")]
    public float grabRadius = 0.2f;
    [Tooltip("Откуда брать поворот предмета (VR-контроллер). Пусто — этот объект")]
    public Transform rotationReference;
    [Tooltip("Слои: оторванные части (GoreParts) и места хвата на телах (GoreGrabPoint)")]
    public LayerMask grabLayers = ~0;
    [Range(0.05f, 1f), Tooltip("Насколько жёстко часть догоняет руку за шаг физики")]
    public float followStrength = 0.55f;
    public float maxCarrySpeed = 14f;
    [Tooltip("Бросок чуть сильнее скорости руки")]
    public float throwMultiplier = 1.25f;
    [Tooltip("Кнопки контроллера не читаются: хватом управляет другой скрипт (ПК-режим)")]
    public bool externalControl;

    /// <summary>Что держит рука (оторванная часть или ошмёток).</summary>
    public GoreGrabbable Held { get; private set; }
    /// <summary>За какое тело держит.</summary>
    public Rigidbody HeldBody { get; private set; }
    /// <summary>За какое место живого тела держит.</summary>
    public GoreGrabPoint HeldPoint { get; private set; }
    /// <summary>Натяжение: 0 — не тянем, 1 — порог отрыва.</summary>
    public float Tension01 { get; private set; }
    /// <summary>Рука что-то держит.</summary>
    public bool IsHolding => Held || HeldPoint;

    InputAction grab;
    Quaternion rotOffset;
    Vector3 posOffset, pointLocal;
    bool savedGravity;
    readonly Collider[] hits = new Collider[48];

    Transform Aim => rotationReference ? rotationReference : transform;

    void OnEnable()
    {
        string side = hand == Hand.Left ? "LeftHand" : "RightHand";
        grab = new InputAction("GoreGrab", InputActionType.Button);
        grab.AddBinding($"<XRController>{{{side}}}/{{GripButton}}");
        grab.AddBinding($"<XRController>{{{side}}}/gripPressed");
        grab.AddBinding($"<XRController>{{{side}}}/{{TriggerButton}}");
        grab.AddBinding($"<XRController>{{{side}}}/triggerPressed");
        grab.Enable();
    }

    void OnDisable()
    {
        Release();
        grab?.Disable();
        grab?.Dispose();
        grab = null;
    }

    void Update()
    {
        if (grab != null && !externalControl)
        {
            if (grab.WasPressedThisFrame() && !IsHolding) TryGrab();
            else if (grab.WasReleasedThisFrame() && IsHolding) Release(true);
        }
        UpdateTug();
    }

    // ------------------------------------------------------------------ хват

    /// <summary>Взять ближайшее у руки: оторванную часть или место на теле. Возвращает true, если взяли.</summary>
    public bool TryGrab() => TryGrabNear(transform.position);

    /// <summary>Взять ближайшее к точке at (ПК-режим: точка под прицелом).</summary>
    public bool TryGrabNear(Vector3 at)
    {
        if (IsHolding) return false;
        int n = Physics.OverlapSphereNonAlloc(at, grabRadius, hits, grabLayers, QueryTriggerInteraction.Collide);
        GoreGrabbable bestPart = null; Rigidbody bestBody = null; float bestPartD = float.MaxValue;
        GoreGrabPoint bestPoint = null; Vector3 bestPointPos = at; float bestPointD = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var c = hits[i];
            var gp = c.GetComponent<GoreGrabPoint>();
            if (gp)
            {
                if (!CanUse(gp)) continue;
                Vector3 cp = c.ClosestPoint(at);
                float d = (cp - at).sqrMagnitude;
                if (d < bestPointD) { bestPointD = d; bestPoint = gp; bestPointPos = cp; }
                continue;
            }
            if (c.isTrigger) continue;
            var rb = c.attachedRigidbody;
            if (!rb || rb.isKinematic) continue;
            var g = rb.GetComponentInParent<GoreGrabbable>();
            if (!g || (g.Holder && g.Holder != this)) continue;
            float dd = (c.ClosestPoint(at) - at).sqrMagnitude;
            if (dd < bestPartD) { bestPartD = dd; bestPart = g; bestBody = rb; }
        }
        // свободная часть важнее места на теле, если они рядом
        if (bestPart && bestPartD <= bestPointD + 0.0025f) { TakeBody(bestPart, bestBody, at); return true; }
        if (bestPoint) { TakePoint(bestPoint, bestPointPos); return true; }
        if (bestPart) { TakeBody(bestPart, bestBody, at); return true; }
        return false;
    }

    bool CanUse(GoreGrabPoint gp)
    {
        if (!gp || !gp.Available) return false;
        // нельзя схватить свою же руку (и её пальцы) этой же рукой
        if (self && gp.owner == self && (gp.part == GoreGrabPoint.Part.Arm || gp.part == GoreGrabPoint.Part.Finger)
            && gp.PlayerLeft == (hand == Hand.Left)) return false;
        return true;
    }

    void TakePoint(GoreGrabPoint gp, Vector3 at)
    {
        HeldPoint = gp;
        if (!gp.holders.Contains(this)) gp.holders.Add(this);
        pointLocal = gp.transform.InverseTransformPoint(at);
        Tension01 = 0f;
    }

    void TakeBody(GoreGrabbable g, Rigidbody rb, Vector3 at)
    {
        g.OnGrabbed(this);
        Held = g;
        HeldBody = rb;
        // держим там, где схватили, но не дальше радиуса хвата
        posOffset = Quaternion.Inverse(Aim.rotation) * Vector3.ClampMagnitude(rb.position - at, grabRadius * 0.6f);
        rotOffset = Quaternion.Inverse(Aim.rotation) * rb.rotation;
        savedGravity = rb.useGravity;
        rb.useGravity = false;
    }

    /// <summary>
    /// Вложить в руку только что оторванную часть (её держали за место на теле). Рука держит тело,
    /// ближайшее к себе (для ragdoll — ближайший сегмент).
    /// </summary>
    public void ForceGrab(Rigidbody body)
    {
        if (!body) return;
        if (HeldPoint) ReleasePoint(HeldPoint);
        Release();
        var g = body.GetComponentInParent<GoreGrabbable>();
        if (!g) return;
        // ragdoll: берём сегмент ближе всего к руке
        Rigidbody best = body; float bestD = (body.position - transform.position).sqrMagnitude;
        foreach (var rb in g.GetComponentsInChildren<Rigidbody>())
        {
            float d = (rb.position - transform.position).sqrMagnitude;
            if (d < bestD) { bestD = d; best = rb; }
        }
        TakeBody(g, best, transform.position);
    }

    // ------------------------------------------------------------------ натяжение

    void UpdateTug()
    {
        var gp = HeldPoint;
        if (!gp) return;
        if (!gp.Available) { ReleasePoint(gp); return; }
        Vector3 anchor = gp.transform.TransformPoint(pointLocal);
        float d = Vector3.Distance(transform.position, anchor);
        Tension01 = d / Mathf.Max(0.01f, gp.tearDistance);
        gp.owner.OnTug(gp, this, transform.position, Tension01);
        if (HeldPoint == gp && Tension01 >= 1f && gp.part != GoreGrabPoint.Part.Torso) gp.owner.Tear(gp, this);
    }

    /// <summary>Отпустить место на теле (не оторвав).</summary>
    public void ReleasePoint(GoreGrabPoint gp)
    {
        if (!gp || HeldPoint != gp) return;
        gp.holders.Remove(this);
        HeldPoint = null;
        Tension01 = 0f;
        if (gp.owner) gp.owner.OnTugEnd(gp, this);
    }

    /// <summary>Отпустить всё. throwIt — добавить к скорости бросок.</summary>
    public void Release(bool throwIt = false)
    {
        if (HeldPoint) ReleasePoint(HeldPoint);
        if (Held == null) return;
        var body = HeldBody;
        var g = Held;
        Held = null;
        HeldBody = null;
        if (body)
        {
            body.useGravity = savedGravity;
            if (throwIt) body.linearVelocity *= throwMultiplier;
        }
        if (g) g.OnReleased(this);
    }

    void FixedUpdate()
    {
        if (Held == null) return;
        if (!HeldBody || !Held || !HeldBody.gameObject.activeInHierarchy) { Held = null; HeldBody = null; return; }
        Vector3 targetPos = transform.position + Aim.rotation * posOffset;
        Quaternion targetRot = Aim.rotation * rotOffset;
        float k = followStrength / Time.fixedDeltaTime;
        HeldBody.linearVelocity = Vector3.ClampMagnitude((targetPos - HeldBody.position) * k, maxCarrySpeed);
        Quaternion dq = targetRot * Quaternion.Inverse(HeldBody.rotation);
        dq.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        HeldBody.angularVelocity = !float.IsNaN(axis.x) && Mathf.Abs(angle) > 0.01f ? axis * (angle * Mathf.Deg2Rad * k) : Vector3.zero;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, grabRadius);
    }
}
