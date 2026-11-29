using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Пальцы гориллы от кнопок VR-контроллеров (кости Thumb / Index / Middle / Ring / Pinky модели Gorilla_Final):
///  • Grip + Trigger — плотный кулак (все 5 пальцев);
///  • только Grip    — «указка»: большой, средний, безымянный и мизинец согнуты, указательный ПРЯМОЙ
///                     (удобно тыкать клавиши компьютера — на кончике указательного стоит ComputerKeyTrigger);
///  • только Trigger — указательный слегка согнут;
///  • ничего         — расслабленная ладонь.
/// Если рука держит предмет (свой VRGrabber.Held или, у чужой гориллы, лут у сжатой ладони), каждый палец
/// сгибается только до касания предмета — кисть обхватывает его, а не проходит насквозь.
/// У Gorilla_V4 пальцев три (Thumb, Index, Middle) — Ring/Pinky просто не находятся.
/// Сгиб считается от позы привязки: ось сгиба каждой фаланги = перпендикуляр к пальцу в сторону ладони
/// (сторону ладони определяет то, куда пальцы уже чуть согнуты в T-позе).
/// Висит на VRGorillaPlayer, выполняется после рига рук.
/// </summary>
[DefaultExecutionOrder(1100)]
public class VRHandPoseController : MonoBehaviour
{
    [System.Serializable]
    public class Hand
    {
        public string prefix = "Left_";
        public Transform hand;
        [Tooltip("Хват этой руки (VR-игрок): пальцы обхватывают предмет, который он держит. Пусто — ищется лут у ладони")]
        public VRGrabber grabber;
        // строится в рантайме (Setup); null = ещё не настроено, поэтому не сериализуем
        [System.NonSerialized] public Finger[] fingers;
        [HideInInspector] public float grip, trigger;
        [HideInInspector] public InputAction gripAction, triggerAction;
        [System.NonSerialized] public readonly List<Collider> wrap = new List<Collider>();
        [System.NonSerialized] public float nextWrapSearch;
    }

    [System.Serializable]
    public class Finger
    {
        public Transform[] bones;     // Proximal, Intermediate, Distal
        public Quaternion[] bind;
        public Vector3[] axis;        // ось сгиба в осях каждой кости
        public bool isThumb, isIndex;
    }

    public Transform avatarRoot;
    public Hand left = new Hand { prefix = "Left_" };
    public Hand right = new Hand { prefix = "Right_" };
    [Tooltip("Углы сгиба фаланг в кулаке: основная, средняя, ногтевая")]
    public Vector3 fistAngles = new Vector3(80f, 95f, 70f);
    public Vector3 thumbAngles = new Vector3(35f, 45f, 45f);
    [Tooltip("Скорость сгибания (1/с)")]
    public float speed = 18f;
    [Range(0f, 1f)] public float relaxedCurl = 0.12f;

    [Header("Обхват предмета")]
    [Tooltip("Пальцы сгибаются только до касания предмета в руке (а не насквозь в кулак)")]
    public bool wrapHeldItems = true;
    [Tooltip("Толщина пальца (м, в мире): палец останавливается, когда до поверхности предмета меньше этого")]
    public float fingerRadius = 0.014f;
    [Tooltip("Радиус поиска лута у ладони для чужой гориллы (м)")]
    public float wrapSearchRadius = 0.16f;

    static readonly string[] Names = { "Thumb", "Index", "Middle", "Ring", "Pinky" };
    static readonly string[] Parts = { "Proximal", "Intermediate", "Distal" };

    void Awake()
    {
        if (!avatarRoot) { var r = GetComponentInChildren<GorillaFinalRig>(true); if (r) avatarRoot = r.transform; }
        Setup(left); Setup(right);
    }

    void OnEnable()
    {
        foreach (var (h, side) in new[] { (left, "LeftHand"), (right, "RightHand") })
        {
            h.gripAction = new InputAction(h.prefix + "Grip", InputActionType.Value, expectedControlType: "Axis");
            h.gripAction.AddBinding($"<XRController>{{{side}}}/grip");
            h.triggerAction = new InputAction(h.prefix + "Trigger", InputActionType.Value, expectedControlType: "Axis");
            h.triggerAction.AddBinding($"<XRController>{{{side}}}/trigger");
            h.gripAction.Enable(); h.triggerAction.Enable();
        }
    }

    void OnDisable()
    {
        foreach (var h in new[] { left, right })
        {
            h.gripAction?.Dispose(); h.triggerAction?.Dispose();
            h.gripAction = h.triggerAction = null;
        }
    }

    Transform Find(string n)
    {
        foreach (var t in avatarRoot.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
        return null;
    }

    void Setup(Hand h)
    {
        if (!avatarRoot) return;
        if (!h.hand) h.hand = Find(h.prefix + "Hand");
        if (!h.hand) return;
        var list = new System.Collections.Generic.List<Finger>();
        // сторона ладони: куда пальцы уже согнуты в позе привязки
        Vector3 palm = Vector3.zero;
        foreach (var n in Names)
        {
            if (n == "Thumb") continue;
            var p = Find(h.prefix + n + "Proximal"); var d = Find(h.prefix + n + "Distal");
            var i = Find(h.prefix + n + "Intermediate");
            if (!p || !i || !d) continue;
            Vector3 baseDir = (i.position - p.position).normalized;
            palm += Vector3.ProjectOnPlane(d.position - i.position, baseDir);
        }
        if (palm.sqrMagnitude < 1e-8f) palm = -avatarRoot.up;
        palm.Normalize();

        foreach (var n in Names)
        {
            var f = new Finger { isThumb = n == "Thumb", isIndex = n == "Index", bones = new Transform[3], bind = new Quaternion[3], axis = new Vector3[3] };
            bool ok = true;
            for (int k = 0; k < 3; k++)
            {
                f.bones[k] = Find(h.prefix + n + Parts[k]);
                if (!f.bones[k]) { ok = false; break; }
            }
            if (!ok) continue;
            for (int k = 0; k < 3; k++)
            {
                var b = f.bones[k];
                Transform next = k < 2 ? f.bones[k + 1] : (b.childCount > 0 ? b.GetChild(0) : null);
                Vector3 dir = next ? (next.position - b.position).normalized : b.up;
                Vector3 axisW = Vector3.Cross(dir, palm);     // поворот вокруг неё ведёт палец к ладони
                if (axisW.sqrMagnitude < 1e-6f) axisW = Vector3.Cross(dir, -avatarRoot.up);
                f.bind[k] = b.localRotation;
                f.axis[k] = Quaternion.Inverse(b.rotation) * axisW.normalized;
            }
            list.Add(f);
        }
        h.fingers = list.ToArray();
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        foreach (var h in new[] { left, right })
        {
            if (h.fingers == null) continue;
            float g = h.gripAction != null ? h.gripAction.ReadValue<float>() : 0f;
            float t = h.triggerAction != null ? h.triggerAction.ReadValue<float>() : 0f;
            h.grip = Mathf.MoveTowards(h.grip, g, speed * dt);
            h.trigger = Mathf.MoveTowards(h.trigger, t, speed * dt);
            Apply(h);
        }
    }

    /// Сгиб 0…1 для пальца по текущим кнопкам.
    float Curl(Hand h, Finger f)
    {
        if (f.isIndex)
            return Mathf.Max(relaxedCurl, h.trigger * (h.grip > 0.5f ? 1f : 0.6f)); // при Grip без Trigger — прямой
        return Mathf.Max(relaxedCurl, h.grip);
    }

    void Apply(Hand h)
    {
        bool wrap = wrapHeldItems && FindWrapTargets(h);
        foreach (var f in h.fingers)
        {
            // держит предмет (курком или грипом) — сжимаются все пальцы, но только до касания
            float c = wrap ? 1f : Curl(h, f);
            if (wrap && c > relaxedCurl) c = WrapCurl(f, relaxedCurl, c, h.wrap);
            Pose(f, c);
        }
    }

    void Pose(Finger f, float c)
    {
        Vector3 ang = f.isThumb ? thumbAngles : fistAngles;
        for (int k = 0; k < 3; k++)
            f.bones[k].localRotation = f.bind[k] * Quaternion.AngleAxis(ang[k] * c, f.axis[k]);
    }

    // ------------------------------------------------------------------ обхват предмета
    /// Что держит рука: предмет своего VRGrabber или (чужая горилла) лут у ладони, пока сжат хват.
    bool FindWrapTargets(Hand h)
    {
        if (h.grabber)
        {
            var held = h.grabber.Held;
            h.wrap.Clear();
            if (held) foreach (var c in held.GetComponentsInChildren<Collider>()) if (c.enabled && !c.isTrigger) h.wrap.Add(c);
            return h.wrap.Count > 0;
        }
        if (Mathf.Max(h.grip, h.trigger) < 0.4f) { h.wrap.Clear(); return false; }
        if (Time.time >= h.nextWrapSearch)                       // поиск — не чаще 5 раз в секунду
        {
            h.nextWrapSearch = Time.time + 0.2f;
            h.wrap.Clear();
            int n = Physics.OverlapSphereNonAlloc(PalmCenter(h), wrapSearchRadius, overlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = overlap[i];
                var rb = c.attachedRigidbody;
                if (rb && rb.CompareTag("Loot") && !c.isTrigger) h.wrap.Add(c);
            }
        }
        return h.wrap.Count > 0;
    }

    readonly Collider[] overlap = new Collider[16];

    Vector3 PalmCenter(Hand h)
    {
        if (h.fingers == null || h.fingers.Length == 0) return h.hand.position;
        Vector3 s = Vector3.zero; int n = 0;
        foreach (var f in h.fingers) if (!f.isThumb) { s += f.bones[0].position; n++; }
        return n > 0 ? Vector3.Lerp(h.hand.position, s / n, 0.7f) : h.hand.position;
    }

    /// Наибольший сгиб в [lo, hi], при котором фаланги пальца ещё не входят в предмет (бинарный поиск).
    float WrapCurl(Finger f, float lo, float hi, List<Collider> cols)
    {
        Pose(f, hi);
        if (!Touches(f, cols)) return hi;
        Pose(f, lo);
        if (Touches(f, cols)) return lo;
        for (int i = 0; i < 6; i++)
        {
            float mid = (lo + hi) * 0.5f;
            Pose(f, mid);
            if (Touches(f, cols)) hi = mid; else lo = mid;
        }
        return lo;
    }

    bool Touches(Finger f, List<Collider> cols)
    {
        float r = fingerRadius;
        for (int k = 0; k < 3; k++)
        {
            var b = f.bones[k];
            Vector3 a = b.position;
            Vector3 e = k < 2 ? f.bones[k + 1].position : (b.childCount > 0 ? b.GetChild(0).position : a + b.up * 0.02f);
            Vector3 m = (a + e) * 0.5f;
            foreach (var c in cols)
            {
                if (!c) continue;
                // середина и конец фаланги: ближе радиуса пальца к поверхности (или внутри) — касание
                if (Near(c, m, r) || Near(c, e, r)) return true;
            }
        }
        return false;
    }

    static bool Near(Collider c, Vector3 p, float r)
    {
        // ClosestPoint работает только с выпуклыми коллайдерами; у невыпуклого меша берём его габарит
        if (c is MeshCollider mc && !mc.convex) return c.bounds.SqrDistance(p) < r * r;
        return (c.ClosestPoint(p) - p).sqrMagnitude < r * r;
    }

    /// Для тестов и ПК-режима: задать хват вручную (0…1).
    public void SetPose(bool leftHand, float grip, float trigger)
    {
        var h = leftHand ? left : right;
        if (h.fingers == null) Setup(h);
        h.grip = grip; h.trigger = trigger;
        if (h.fingers != null) Apply(h);
    }
}
