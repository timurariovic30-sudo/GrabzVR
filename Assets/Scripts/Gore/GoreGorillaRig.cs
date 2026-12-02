using UnityEngine;

/// <summary>
/// Риг аватара-гориллы со скелетом Tripo (FullGorilla, OneArmGorilla) для системы расчленёнки.
///  • корень модели стоит так, что глаза совпадают с камерой (чуть позади неё), и догоняет взгляд по Y;
///  • шея и голова повторяют наклоны шлема;
///  • руки — Two Bone IK к сферам-рукам GorillaLocomotion, кисть поворачивается за контроллером;
///  • руку можно выключить (кости остаются в позе привязки) или «схлопнуть» (оторвали и вторую руку).
/// Все расчёты идут в осях корня модели (позиции через InverseTransformPoint, повороты — произведение
/// localRotation от корня), поэтому риг верен и при зеркалировании корня Scale X = -1: однорукая модель
/// с мясным срезом справа служит и для левой оторванной руки.
/// Каждый кадр кости сначала возвращаются в позу привязки, поэтому решение не «уплывает».
/// </summary>
[DefaultExecutionOrder(1000)] // после GorillaLocomotion.Player и TrackedPoseDriver
public class GoreGorillaRig : MonoBehaviour
{
    /// <summary>Рука модели: плечо → предплечье → кисть и куда её тянуть.</summary>
    [System.Serializable]
    public class Limb
    {
        public Transform upper, lower, hand;
        [Tooltip("Основание среднего пальца (L_Mid1 / R_Mid1): направление пальцев в позе привязки")]
        public Transform fingerBase;
        [Tooltip("Основание большого пальца (L_Thumb1 / R_Thumb1): «верх» кулака в позе привязки")]
        public Transform thumbBase;
        [Tooltip("Куда тянется ладонь (сфера-рука GorillaLocomotion)")]
        public Transform target;
        [Tooltip("Откуда брать поворот кисти (VR-контроллер). Пусто — поворот цели")]
        public Transform rotationSource;
        [Tooltip("Рука решается IK. Выключенная рука стоит в позе привязки")]
        public bool solve = true;
        [Tooltip("Доп. поворот кисти в осях контроллера (градусы), подбирается в Play Mode")]
        public Vector3 rotationOffset;

        [System.NonSerialized] public Vector3 upperBindLocalPos;
        [System.NonSerialized] public Quaternion upperBindLocal, lowerBindLocal, handBindLocal;
        [System.NonSerialized] public Quaternion handFromController;
        [System.NonSerialized] public Vector3 palmHand;
        [System.NonSerialized] public float lenUpper, lenLower, side;
        [System.NonSerialized] public bool valid, collapsed;
        /// <summary>Руку тянут (за неё схватились): ладонь идёт к tugPoint, а не к цели.</summary>
        [System.NonSerialized] public bool tug;
        [System.NonSerialized] public Vector3 tugPoint;
        [System.NonSerialized] public Transform[] fingers;
    }

    static readonly string[] FingerNames = { "Thumb1", "Index1", "Mid1", "Ring1", "Pinky1" };

    [Tooltip("Камера игрока")]
    public Transform head;
    public Transform headBone, neckBone;
    [Tooltip("Глаза модели: по ним корень ставится под камеру")]
    public Transform leftEye, rightEye;
    [Tooltip("Грудь (Spine02): центр выброса крови при разрыве тела")]
    public Transform chestBone;
    [Tooltip("Таз (Pelvis): где появляется нижний торс")]
    public Transform hipsBone;
    [Tooltip("Левая рука МОДЕЛИ (кости L_*). При зеркалировании она оказывается справа от игрока")]
    public Limb left = new Limb();
    [Tooltip("Правая рука МОДЕЛИ (кости R_*)")]
    public Limb right = new Limb();

    [Header("Корень")]
    [Tooltip("Равномерный масштаб модели (подобран билдером под длину руки)")]
    public float modelScale = 1f;
    [Tooltip("Зеркалировать модель по X (Scale X = -1)")]
    public bool mirrored;
    [Tooltip("Глаза модели позади камеры (м): изнутри головы ничего не попадает в кадр")]
    public float eyeBehindCamera = 0.04f;
    [Tooltip("Скорость, с которой торс догоняет поворот головы (1/с)")]
    public float bodyYawSpeed = 7f;
    [Tooltip("На сколько голова может повернуться относительно торса, прежде чем потянуть его (градусы)")]
    public float maxNeckYaw = 55f;

    [Header("Шея и руки")]
    [Range(0f, 1f), Tooltip("Доля поворота головы, которую делает шея")]
    public float neckShare = 0.35f;
    [Tooltip("Насколько рука может «вытянуться» сверх своей длины (м)")]
    public float maxStretch = 0.35f;
    [Tooltip("Куда смотрят локти (в осях корня на единицу длины руки): x — наружу, y — вниз, z — назад")]
    public Vector3 elbowHint = new Vector3(0.6f, -1f, -0.5f);
    [Range(0f, 1f), Tooltip("Доля скрутки кисти, которую берёт предплечье")]
    public float forearmTwist = 0.5f;

    Vector3 eyeLocal, neckLocal;
    Quaternion headBindLocal, neckBindLocal, headBindRS, neckBindRS;
    float bodyYaw;
    int yawFrame = -1;
    bool yawInit, init;

    /// <summary>Вызывается после каждого решения рига (LateUpdate и перед рендером).</summary>
    public event System.Action Solved;

    void Awake() => Init();
    void OnEnable() { Application.onBeforeRender += UpdateRig; yawInit = false; }
    void OnDisable() => Application.onBeforeRender -= UpdateRig;
    void LateUpdate() => UpdateRig();

    // ---------------------------------------------------------------- оси корня

    /// Позиция точки в осях корня модели.
    Vector3 P(Transform t) => transform.InverseTransformPoint(t.position);
    Vector3 P(Vector3 world) => transform.InverseTransformPoint(world);

    /// Поворот кости в осях корня: произведение localRotation от корня до кости.
    Quaternion RS(Transform t)
    {
        Quaternion q = Quaternion.identity;
        for (var x = t; x != null && x != transform; x = x.parent) q = x.localRotation * q;
        return q;
    }

    /// Задать поворот кости в осях корня.
    void SetRS(Transform t, Quaternion rs) => t.localRotation = Quaternion.Inverse(RS(t.parent)) * rs;

    /// Направление из мира в оси корня (с учётом зеркала), нормированное.
    Vector3 Dir(Vector3 world) => transform.InverseTransformVector(world).normalized;

    // ---------------------------------------------------------------- инициализация

    void Init()
    {
        if (init) return;
        init = true;
        if (headBone)
        {
            headBindLocal = headBone.localRotation;
            headBindRS = RS(headBone);
        }
        if (neckBone)
        {
            neckBindLocal = neckBone.localRotation;
            neckBindRS = RS(neckBone);
        }
        if (leftEye && rightEye) eyeLocal = (P(leftEye) + P(rightEye)) * 0.5f;
        else if (headBone) eyeLocal = P(headBone) + Vector3.forward * 0.05f + Vector3.up * 0.05f;
        neckLocal = neckBone ? P(neckBone) : headBone ? P(headBone) : eyeLocal;
        InitLimb(left);
        InitLimb(right);
    }

    void InitLimb(Limb l)
    {
        l.valid = l.upper && l.lower && l.hand;
        if (!l.valid) return;
        // кости пальцев: L_Thumb1 … L_Pinky1 (у Tripo — прямые дети кисти)
        l.fingers = new Transform[FingerNames.Length];
        string prefix = l.hand.name.StartsWith("R_") ? "R_" : "L_";
        for (int i = 0; i < FingerNames.Length; i++) l.fingers[i] = FindChild(l.hand, prefix + FingerNames[i]);
        l.upperBindLocalPos = l.upper.localPosition;
        l.upperBindLocal = l.upper.localRotation;
        l.lowerBindLocal = l.lower.localRotation;
        l.handBindLocal = l.hand.localRotation;
        Vector3 pu = P(l.upper), pl = P(l.lower), ph = P(l.hand);
        l.lenUpper = Vector3.Distance(pu, pl);
        l.lenLower = Vector3.Distance(pl, ph);
        l.side = pu.x < 0f ? -1f : 1f;

        // «нейтральный» хват: контроллер смотрит вдоль пальцев, его верх — к большому пальцу
        Vector3 fingers = l.fingerBase ? P(l.fingerBase) - ph : ph - pl;
        if (fingers.sqrMagnitude < 1e-10f) fingers = ph - pl;
        Vector3 thumb = l.thumbBase ? P(l.thumbBase) - ph : Vector3.forward;
        thumb = Vector3.ProjectOnPlane(thumb, fingers);
        if (thumb.sqrMagnitude < 1e-10f) thumb = Vector3.ProjectOnPlane(Vector3.forward, fingers);
        Quaternion neutral = Quaternion.LookRotation(fingers, thumb);
        Quaternion handBindRS = RS(l.hand);
        l.handFromController = Quaternion.Inverse(neutral) * handBindRS;
        // запястье → центр ладони (половина пути до оснований пальцев) в осях кисти
        l.palmHand = Quaternion.Inverse(handBindRS) * (fingers * 0.5f);
    }

    static Transform FindChild(Transform root, string childName)
    {
        foreach (Transform c in root)
        {
            if (c.name == childName) return c;
            var r = FindChild(c, childName);
            if (r) return r;
        }
        return null;
    }

    // ---------------------------------------------------------------- API

    /// <summary>Мгновенно развернуть торс за взглядом (телепорт, переключение модели).</summary>
    public void SnapBody() => yawInit = false;

    /// <summary>Кость основания пальца руки модели (0 большой … 4 мизинец) или null.</summary>
    public Transform FingerBone(bool modelLeft, int finger)
    {
        Init();
        var l = modelLeft ? left : right;
        return l.fingers != null && finger >= 0 && finger < l.fingers.Length ? l.fingers[finger] : null;
    }

    /// <summary>Тянуть руку модели к точке мира (за неё схватились) или отпустить (active = false).</summary>
    public void SetTug(bool modelLeft, bool active, Vector3 point)
    {
        var l = modelLeft ? left : right;
        l.tug = active;
        l.tugPoint = point;
    }

    /// <summary>Сменить цели руки модели (какая сфера-рука и какой контроллер её ведут).</summary>
    public void SetLimbTargets(bool modelLeft, Transform target, Transform rotationSource)
    {
        var l = modelLeft ? left : right;
        l.target = target;
        l.rotationSource = rotationSource;
    }

    /// <summary>Включить или выключить IK руки модели (выключенная стоит в позе привязки).</summary>
    public void SetLimbSolved(bool modelLeft, bool solve) => (modelLeft ? left : right).solve = solve;

    /// <summary>«Схлопнуть» руку модели в плечо (кость плеча сжимается почти в ноль) или вернуть её.</summary>
    public void SetLimbCollapsed(bool modelLeft, bool collapsed)
    {
        var l = modelLeft ? left : right;
        l.collapsed = collapsed;
        if (l.upper) l.upper.localScale = collapsed ? Vector3.one * 0.001f : Vector3.one;
    }

    /// <summary>Кость руки модели: 0 — плечо, 1 — локоть, 2 — кисть, 3 — основание пальцев.</summary>
    public Transform LimbBone(bool modelLeft, int index)
    {
        var l = modelLeft ? left : right;
        switch (index)
        {
            case 0: return l.upper;
            case 1: return l.lower;
            case 2: return l.hand;
            default: return l.fingerBase ? l.fingerBase : l.hand;
        }
    }

    /// <summary>Длина руки модели (плечо → кисть) в метрах мира.</summary>
    public float ArmLengthWorld(bool modelLeft)
    {
        Init();
        var l = modelLeft ? left : right;
        return (l.lenUpper + l.lenLower) * modelScale;
    }

    // ---------------------------------------------------------------- решение

    /// <summary>Поставить корень под камеру и решить шею, голову и руки.</summary>
    public void UpdateRig()
    {
        if (!isActiveAndEnabled) return;
        Init();
        if (!head)
        {
            // манекен: корень стоит, где поставлен; решаются только руки (висят на целях или тянутся к руке игрока)
            float ms = Mathf.Max(1e-4f, modelScale);
            transform.localScale = new Vector3(mirrored ? -ms : ms, ms, ms);
            Solve(left, ms);
            Solve(right, ms);
            Solved?.Invoke();
            return;
        }

        // 1) корень: поворот по Y за взглядом, масштаб (с зеркалом), глаза — под камерой
        float yaw = BodyYaw(HeadYaw());
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        float s = Mathf.Max(1e-4f, modelScale);
        transform.localScale = new Vector3(mirrored ? -s : s, s, s);

        // поворот шлема в осях корня (при зеркале — зеркальный, и голова в мире смотрит туда же, куда камера)
        Quaternion cam = Quaternion.LookRotation(Dir(head.forward), Dir(head.up));
        Vector3 eye = neckLocal + cam * (eyeLocal - neckLocal) + cam * new Vector3(0f, 0f, -eyeBehindCamera / s);
        transform.position = head.position - transform.TransformVector(eye);

        // 2) шея и голова
        if (neckBone)
        {
            neckBone.localRotation = neckBindLocal;
            SetRS(neckBone, Quaternion.Slerp(Quaternion.identity, cam, neckShare) * neckBindRS);
        }
        if (headBone)
        {
            headBone.localRotation = headBindLocal;
            SetRS(headBone, cam * headBindRS);
        }

        // 3) руки
        Solve(left, s);
        Solve(right, s);
        Solved?.Invoke();
    }

    float HeadYaw()
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        // смотрим строго вниз/вверх — направление берём по «верху» шлема
        if (f.sqrMagnitude < 0.01f) f = Vector3.ProjectOnPlane(head.up * -Mathf.Sign(head.forward.y), Vector3.up);
        return f.sqrMagnitude < 1e-6f ? bodyYaw : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    float BodyYaw(float hmdYaw)
    {
        if (!yawInit) { yawInit = true; bodyYaw = hmdYaw; yawFrame = Time.frameCount; return bodyYaw; }
        if (yawFrame != Time.frameCount)              // UpdateRig зовётся дважды за кадр — интегрируем один раз
        {
            yawFrame = Time.frameCount;
            float k = 1f - Mathf.Exp(-bodyYawSpeed * Time.deltaTime);
            bodyYaw += Mathf.DeltaAngle(bodyYaw, hmdYaw) * k;
            float diff = Mathf.DeltaAngle(bodyYaw, hmdYaw);
            if (Mathf.Abs(diff) > maxNeckYaw) bodyYaw = hmdYaw - Mathf.Sign(diff) * maxNeckYaw;
        }
        return bodyYaw;
    }

    void Solve(Limb l, float s)
    {
        if (!l.valid) return;
        // 1) поза привязки
        l.upper.localPosition = l.upperBindLocalPos;
        l.upper.localRotation = l.upperBindLocal;
        l.lower.localRotation = l.lowerBindLocal;
        l.hand.localRotation = l.handBindLocal;
        if (!l.solve || l.collapsed || (!l.target && !l.tug)) return;

        // 2) поворот кисти = поворот контроллера (в осях корня); тянут — кисть смотрит по руке, к точке хвата
        Quaternion handRS;
        if (l.target || l.rotationSource)
        {
            Transform src = l.rotationSource ? l.rotationSource : l.target;
            Quaternion ctrl = Quaternion.LookRotation(Dir(src.forward), Dir(src.up)) * Quaternion.Euler(l.rotationOffset);
            handRS = ctrl * l.handFromController;
        }
        else handRS = RS(l.hand);
        Vector3 goal = l.tug ? l.tugPoint : l.target.position;
        if (l.tug && !l.rotationSource)
        {
            Vector3 along = P(goal) - P(l.upper);
            if (along.sqrMagnitude > 1e-8f) handRS = Quaternion.FromToRotation(handRS * l.palmHand, along) * handRS;
        }
        Vector3 wristTarget = P(goal) - handRS * l.palmHand;

        // 3) рука «вытягивается» из плеча, если не достаёт
        float a = l.lenUpper, b = l.lenLower;
        Vector3 A = P(l.upper);
        float dist = Vector3.Distance(A, wristTarget);
        if (dist > a + b)
        {
            float shift = Mathf.Min(dist - (a + b) + 1e-4f, maxStretch / s);
            A += (wristTarget - A).normalized * shift;
            l.upper.position = transform.TransformPoint(A);
        }

        // 4) Two Bone IK в осях корня
        Vector3 toW = wristTarget - A;
        float d = Mathf.Clamp(toW.magnitude, Mathf.Abs(a - b) + 1e-4f, a + b - 1e-4f);
        Vector3 n = toW.sqrMagnitude > 1e-10f ? toW.normalized : Vector3.forward;
        Vector3 pole = Vector3.ProjectOnPlane(new Vector3(elbowHint.x * l.side, elbowHint.y, elbowHint.z), n);
        if (pole.sqrMagnitude < 1e-6f) pole = Vector3.ProjectOnPlane(Vector3.down, n);
        pole.Normalize();
        float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
        Vector3 elbow = A + n * (a * cosA) + pole * (a * Mathf.Sqrt(1f - cosA * cosA));
        Vector3 wrist = A + n * d;

        SetRS(l.upper, Quaternion.FromToRotation(P(l.lower) - A, elbow - A) * RS(l.upper));
        Vector3 L = P(l.lower);
        SetRS(l.lower, Quaternion.FromToRotation(P(l.hand) - L, wrist - L) * RS(l.lower));

        // 5) часть скрутки кисти отдаём предплечью (вращение вокруг его оси не сдвигает локоть и запястье)
        Vector3 axis = wrist - L;
        if (forearmTwist > 0f && axis.sqrMagnitude > 1e-10f)
        {
            axis.Normalize();
            Quaternion lowerRS = RS(l.lower);
            Quaternion delta = handRS * Quaternion.Inverse(lowerRS * l.handBindLocal);
            Vector3 v = new Vector3(delta.x, delta.y, delta.z);
            Vector3 p = Vector3.Dot(v, axis) * axis;
            var twist = new Quaternion(p.x, p.y, p.z, delta.w);
            float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (mag > 1e-6f)
            {
                twist = new Quaternion(twist.x / mag, twist.y / mag, twist.z / mag, twist.w / mag);
                SetRS(l.lower, Quaternion.Slerp(Quaternion.identity, twist, forearmTwist) * lowerRS);
            }
        }
        SetRS(l.hand, handRS);
    }
}
