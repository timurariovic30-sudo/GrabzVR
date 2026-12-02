using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Хват оторванных частей рукой VR-рига (вешается на сферу-руку GorillaLocomotion).
/// Курок или кнопка хвата — взять ближайшую часть (GoreGrabbable) в радиусе руки, отпустить — бросить:
/// часть держится через скорость (velocity tracking), поэтому сохраняет скорость руки при броске,
/// а ragdoll-сегменты, за которые не держат, болтаются. Компонент выключают, когда руку оторвало.
/// </summary>
public class GoreGrabber : MonoBehaviour
{
    public enum Hand { Left, Right }

    public Hand hand = Hand.Left;
    [Tooltip("Радиус хвата вокруг руки (м)")]
    public float grabRadius = 0.2f;
    [Tooltip("Откуда брать поворот предмета (VR-контроллер). Пусто — этот объект")]
    public Transform rotationReference;
    [Tooltip("Слои, на которых лежат части")]
    public LayerMask grabLayers = ~0;
    [Range(0.05f, 1f), Tooltip("Насколько жёстко часть догоняет руку за шаг физики")]
    public float followStrength = 0.55f;
    public float maxCarrySpeed = 14f;
    [Tooltip("Бросок чуть сильнее скорости руки")]
    public float throwMultiplier = 1.25f;

    /// <summary>Что держит рука.</summary>
    public GoreGrabbable Held { get; private set; }
    /// <summary>За какой сегмент держит.</summary>
    public Rigidbody HeldBody { get; private set; }

    InputAction grab;
    Quaternion rotOffset;
    Vector3 posOffset;
    bool savedGravity;
    readonly Collider[] hits = new Collider[32];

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
        if (grab == null) return;
        if (grab.WasPressedThisFrame() && Held == null) TryGrab();
        else if (grab.WasReleasedThisFrame() && Held != null) Release(true);
    }

    /// <summary>Взять ближайшую часть в радиусе руки. Возвращает true, если взяли.</summary>
    public bool TryGrab()
    {
        int n = Physics.OverlapSphereNonAlloc(transform.position, grabRadius, hits, grabLayers, QueryTriggerInteraction.Ignore);
        GoreGrabbable best = null; Rigidbody bestBody = null; float bestD = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var rb = hits[i].attachedRigidbody;
            if (!rb || rb.isKinematic) continue;
            var g = rb.GetComponentInParent<GoreGrabbable>();
            if (!g) continue;
            float d = (hits[i].ClosestPoint(transform.position) - transform.position).sqrMagnitude;
            if (d < bestD) { bestD = d; best = g; bestBody = rb; }
        }
        if (!best) return false;

        best.OnGrabbed(this);
        Held = best;
        HeldBody = bestBody;
        posOffset = Quaternion.Inverse(Aim.rotation) * (bestBody.position - transform.position);
        // держим там, где схватили, но не дальше радиуса хвата
        posOffset = Vector3.ClampMagnitude(posOffset, grabRadius * 0.6f);
        rotOffset = Quaternion.Inverse(Aim.rotation) * bestBody.rotation;
        savedGravity = bestBody.useGravity;
        bestBody.useGravity = false;
        return true;
    }

    /// <summary>Отпустить часть. throwIt — добавить к скорости бросок.</summary>
    public void Release(bool throwIt = false)
    {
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
        if (!HeldBody || !Held) { Held = null; HeldBody = null; return; }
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
