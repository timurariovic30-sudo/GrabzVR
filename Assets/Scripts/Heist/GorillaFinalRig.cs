using UnityEngine;

/// <summary>
/// Риг финальной гориллы (Tripo, со скелетом) в духе Gorilla Tag:
///  • корень аватара стоит так, что глаза модели совпадают с камерой, и поворачивается за взглядом только по Y;
///  • кость головы повторяет наклоны шлема (сама голова — отдельный меш на слое LocalHead:
///    своей камере не видна, в зеркале и другим игрокам видна);
///  • руки — Two Bone IK (плечо → локоть → кисть) к сферам-рукам GorillaLocomotion, локти смотрят вниз-назад;
///    если контроллер дальше длины руки — рука «тянется» (плечевая кость выдвигается, как в Gorilla Tag);
///  • кисть поворачивается вместе с контроллером.
/// Каждый кадр кости сначала возвращаются в позу привязки, поэтому решение не «уплывает».
/// Собирается в редакторе: Tools/Heist/Player/Build Gorilla Final Avatar.
/// </summary>
[DefaultExecutionOrder(1000)] // после GorillaLocomotion.Player и TrackedPoseDriver
public class GorillaFinalRig : MonoBehaviour
{
    [System.Serializable]
    public class Limb
    {
        public Transform upper, lower, hand;
        [Tooltip("Куда должна прийти ладонь (сфера-рука GorillaLocomotion)")]
        public Transform target;
        [Tooltip("Откуда брать поворот кисти (VR-контроллер). Пусто — поворот сферы-руки")]
        public Transform rotationSource;
        [Tooltip("-1 левая, +1 правая")]
        public float side = -1f;
        [Tooltip("Расстояние запястье → центр ладони (м)")]
        public float palmOffset = 0.08f;
        [Tooltip("Доп. поворот кисти в осях контроллера (градусы). Подбирается так, чтобы при естественном хвате " +
                 "контроллера перед собой ладонь обезьяны смотрела вниз. Можно крутить прямо в Play Mode.")]
        public Vector3 rotationOffset;
        [Tooltip("Основания большого и среднего пальцев. Если заданы и включён neutralFromBind, «нейтральный» хват " +
                 "контроллера считается из позы привязки (вперёд — вдоль пальцев, вверх — к большому пальцу), " +
                 "а не из предположения «руки в T-позе». Нужно моделям, у которых руки в привязке опущены (Gorilla_V4).")]
        public Transform thumbBase, fingerBase;

        [HideInInspector] public Vector3 upperBindPos;
        [HideInInspector] public Quaternion upperBindRot, lowerBindRot, handBindRot;
        [HideInInspector] public Quaternion handFromController, handBindRel;
        [HideInInspector] public float lenUpper, lenLower;
        // сгиб локтя в позе привязки (в осях корня): направления плеча и предплечья, нормаль плоскости сгиба
        [System.NonSerialized] public Vector3 upperDir0, lowerDir0, bend0;
        [System.NonSerialized] public Quaternion upperBindRel, lowerBindRel;
        [System.NonSerialized] public bool hasBend;
    }

    public Transform head;            // камера игрока
    [Tooltip("Точка между глаз модели в осях корня аватара (м)")]
    public Vector3 eyeLocal;
    [Tooltip("Камера чуть впереди глаз модели (м) — изнутри головы ничего не попадёт в кадр")]
    public float eyeForwardOffset = 0.03f;
    public Transform headBone;
    public Limb left = new Limb { side = -1f };
    public Limb right = new Limb { side = 1f };
    [Tooltip("Насколько рука может «вытянуться» сверх своей длины (м)")]
    public float maxStretch = 0.35f;
    [Tooltip("Куда смотрят локти (в осях корня, на единицу длины руки): x — наружу, y — вниз, z — назад")]
    public Vector3 elbowHint = new Vector3(0.6f, -1f, -0.5f);
    [Range(0f, 1f), Tooltip("Какая доля скрутки кисти передаётся предплечью (иначе вся скрутка в запястье — «фантик»)")]
    public float forearmTwist = 0.6f;
    [Tooltip("Правая кисть = точное зеркальное отражение левой (модель симметрична, а оси костей правой кисти " +
             "в риге Tripo перекручены). Настраивается только Rotation Offset левой руки.")]
    public bool mirrorRightFromLeft = true;
    [Tooltip("Нейтральный хват контроллера — из позы привязки кисти (см. Limb.thumbBase / fingerBase)")]
    public bool neutralFromBind;
    [Tooltip("Локоть-шарнир: ось сгиба локтя из позы привязки совмещается с плоскостью руки, которую решил IK, — " +
             "плечо не перекручивается, локоть гнётся «как надо» (важно для моделей с опущенными в привязке руками). " +
             "Если рука в привязке прямая (T-поза), работает прежний способ.")]
    public bool hingeElbow = true;
    [Tooltip("Куда смотрят локти в режиме локтя-шарнира (в осях корня, x — наружу, y — вниз, z — назад). " +
             "Назад и чуть наружу, как у обезьяны; «наружу-вниз» (elbowHint) разводил локти крабом")]
    public Vector3 hingeElbowHint = new Vector3(0.25f, -0.3f, -1f);

    [Header("Шея и торс")]
    [Tooltip("Кость шеи: берёт на себя часть наклона и поворота головы")]
    public Transform neckBone;
    [Range(0f, 1f), Tooltip("Доля поворота головы, которую делает шея (остальное — голова)")]
    public float neckShare = 0.35f;
    [Tooltip("Торс догоняет поворот головы плавно (шея доворачивает его), а не поворачивается мгновенно")]
    public bool smoothBodyYaw;
    [Tooltip("Скорость, с которой торс догоняет взгляд (1/с)")]
    public float bodyYawSpeed = 4f;
    [Tooltip("Насколько голова может повернуться относительно торса, прежде чем потянуть его (градусы)")]
    public float maxNeckYaw = 50f;

    Quaternion headBind, neckBind, headBindRel;
    Vector3 neckLocal;
    float bodyYaw;
    int yawFrame = -1;
    bool yawInit;
    bool init;

    void Awake() => Init();
    void OnEnable() => Application.onBeforeRender += UpdateRig;
    void OnDisable() => Application.onBeforeRender -= UpdateRig;
    void LateUpdate() => UpdateRig();

    void Init()
    {
        if (init) return;
        var rootInv = Quaternion.Inverse(transform.rotation);
        if (headBone) { headBind = headBone.localRotation; headBindRel = rootInv * headBone.rotation; }
        if (neckBone)
        {
            neckBind = neckBone.localRotation;
            neckLocal = transform.InverseTransformPoint(neckBone.position);   // точка поворота головы (в осях корня)
        }
        foreach (var l in new[] { left, right })
        {
            if (!l.upper || !l.lower || !l.hand) continue;
            l.upperBindPos = l.upper.localPosition;
            l.upperBindRot = l.upper.localRotation;
            l.lowerBindRot = l.lower.localRotation;
            l.handBindRot = l.hand.localRotation;
            l.lenUpper = Vector3.Distance(l.upper.position, l.lower.position);
            l.lenLower = Vector3.Distance(l.lower.position, l.hand.position);
            l.handBindRel = rootInv * l.hand.rotation;
            l.handFromController = Quaternion.Inverse(Neutral(l, rootInv)) * l.handBindRel;
            l.upperBindRel = rootInv * l.upper.rotation;
            l.lowerBindRel = rootInv * l.lower.rotation;
            l.upperDir0 = (rootInv * (l.lower.position - l.upper.position)).normalized;
            l.lowerDir0 = (rootInv * (l.hand.position - l.lower.position)).normalized;
            Vector3 bend = Vector3.Cross(l.upperDir0, l.lowerDir0);
            l.hasBend = bend.magnitude > 0.08f;                          // локоть в привязке согнут хотя бы на ~5°
            l.bend0 = l.hasBend ? bend.normalized : Vector3.zero;
        }
        init = true;
    }

    /// Поворот контроллера (в осях корня), при котором кисть стоит в позе привязки.
    Quaternion Neutral(Limb l, Quaternion rootInv)
    {
        if (neutralFromBind && l.thumbBase && l.fingerBase)
        {
            // вперёд — вдоль пальцев, вверх — к большому пальцу (так контроллер лежит в кулаке)
            Vector3 fwd = rootInv * (l.fingerBase.position - l.hand.position);
            Vector3 up = rootInv * (l.thumbBase.position - l.hand.position);
            up = Vector3.ProjectOnPlane(up, fwd);
            if (fwd.sqrMagnitude > 1e-10f && up.sqrMagnitude > 1e-10f) return Quaternion.LookRotation(fwd, up);
        }
        // В T-позе: контроллер смотрит вдоль руки наружу, ладонь вниз
        return Quaternion.Euler(0f, 90f * l.side, 0f) * Quaternion.Euler(0f, 0f, 90f * l.side);
    }

    /// Поворот торса по Y: сразу за шлемом или плавно (шея доворачивает торс), не дальше maxNeckYaw от взгляда.
    float BodyYaw(float hmdYaw)
    {
        if (!smoothBodyYaw || !yawInit) { yawInit = true; bodyYaw = hmdYaw; yawFrame = Time.frameCount; return bodyYaw; }
        if (yawFrame != Time.frameCount)            // UpdateRig зовётся дважды за кадр — интегрируем один раз
        {
            yawFrame = Time.frameCount;
            float k = 1f - Mathf.Exp(-bodyYawSpeed * Time.deltaTime);
            bodyYaw += Mathf.DeltaAngle(bodyYaw, hmdYaw) * k;
            float diff = Mathf.DeltaAngle(bodyYaw, hmdYaw);
            if (Mathf.Abs(diff) > maxNeckYaw) bodyYaw = hmdYaw - Mathf.Sign(diff) * maxNeckYaw;
        }
        return bodyYaw;
    }

    /// Мгновенно развернуть торс за взглядом (телепорт, спавн).
    public void SnapBody() => yawInit = false;

    public void UpdateRig()
    {
        if (!head) return;
        Init();
        float hmdYaw = head.eulerAngles.y;
        var yaw = Quaternion.Euler(0f, BodyYaw(hmdYaw), 0f);
        // голова может смотреть в сторону от торса — тогда глаза поворачиваются вокруг шеи, а торс стоит на месте
        var rel = Quaternion.Euler(0f, Mathf.DeltaAngle(bodyYaw, hmdYaw), 0f);
        Vector3 s = transform.lossyScale;
        Vector3 eye = eyeLocal + Vector3.forward * eyeForwardOffset; // глаза модели чуть позади камеры
        Vector3 pivot = neckBone ? neckLocal : eyeLocal;
        transform.SetPositionAndRotation(
            head.position - yaw * Vector3.Scale(pivot, s) - rel * (yaw * Vector3.Scale(eye - pivot, s)), yaw);

        var tilt = head.rotation * Quaternion.Inverse(yaw);              // поворот шлема относительно торса
        if (neckBone)
        {
            neckBone.localRotation = neckBind;
            neckBone.rotation = Quaternion.Slerp(Quaternion.identity, tilt, neckShare) * neckBone.rotation;
        }
        if (headBone)
        {
            headBone.localRotation = headBind;
            headBone.rotation = tilt * (yaw * headBindRel);              // голова целиком за шлемом
        }
        Solve(left);
        Solve(right);
        Solved?.Invoke();
    }

    /// Вызывается после каждого решения рига (LateUpdate и перед рендером) —
    /// например, GorillaFallRagdoll плавно смешивает позу «лёжа» с позой рига, когда горилла встаёт.
    public event System.Action Solved;

    /// Кости, которые риг сам выставляет каждый кадр (голова и обе руки).
    public bool Drives(Transform bone) =>
        bone && (bone == headBone || bone == neckBone || bone == left.upper || bone == left.lower || bone == left.hand ||
                 bone == right.upper || bone == right.lower || bone == right.hand);

    /// Отражение поворота через плоскость YZ (лево ↔ право в осях корня).
    static Quaternion MirrorX(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

    void Solve(Limb l)
    {
        if (!l.upper || !l.lower || !l.hand || !l.target) return;
        // 1) поза привязки
        l.upper.localPosition = l.upperBindPos;
        l.upper.localRotation = l.upperBindRot;
        l.lower.localRotation = l.lowerBindRot;
        l.hand.localRotation = l.handBindRot;

        // 2) поворот кисти = поворот контроллера
        var rotSrc = l.rotationSource ? l.rotationSource : l.target;
        Quaternion handRot;
        if (mirrorRightFromLeft && l == right && left.hand)
        {
            // зеркалим контроллер через плоскость тела → считаем, как повернулась бы ЛЕВАЯ кисть →
            // отражаем её поворот (относительно T-позы) обратно на правую сторону
            Quaternion root = transform.rotation;
            Quaternion ctrlRel = Quaternion.Inverse(root) * rotSrc.rotation;
            Quaternion leftRel = MirrorX(ctrlRel) * Quaternion.Euler(left.rotationOffset) * left.handFromController;
            Quaternion deltaL = leftRel * Quaternion.Inverse(left.handBindRel);
            handRot = root * (MirrorX(deltaL) * right.handBindRel);
        }
        else handRot = rotSrc.rotation * Quaternion.Euler(l.rotationOffset) * l.handFromController;
        // кость кисти направлена вдоль своей оси Y → запястье чуть позади центра ладони
        Vector3 wrist = l.target.position - handRot * Vector3.up * l.palmOffset;

        // 3) вытягивание, если не достаём
        float a = l.lenUpper, b = l.lenLower;
        Vector3 A = l.upper.position;
        float dist = Vector3.Distance(A, wrist);
        if (dist > a + b)
        {
            float shift = Mathf.Min(dist - (a + b) + 0.001f, maxStretch);
            A += (wrist - A).normalized * shift;
            l.upper.position = A;
        }

        // 4) Two Bone IK
        Vector3 toT = wrist - A;
        float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
        Vector3 n = toT.sqrMagnitude > 1e-8f ? toT.normalized : transform.forward;
        Vector3 eh = hingeElbow && l.hasBend ? hingeElbowHint : elbowHint;
        Vector3 hint = transform.rotation * new Vector3(eh.x * l.side, eh.y, eh.z);
        Vector3 pole = Vector3.ProjectOnPlane(hint, n);
        if (pole.sqrMagnitude < 1e-6f) pole = Vector3.ProjectOnPlane(-transform.up, n);
        pole.Normalize();
        float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
        Vector3 elbow = A + n * (a * cosA) + pole * (a * Mathf.Sqrt(1f - cosA * cosA));

        Vector3 W = A + n * d;
        if (hingeElbow && l.hasBend)
        {
            // шарнир: рамка (направление кости, нормаль сгиба) из привязки → такая же рамка решения IK
            Quaternion root = transform.rotation;
            Vector3 u1 = elbow - A, w1 = W - elbow;
            Vector3 n1 = Vector3.Cross(u1, w1);
            if (n1.sqrMagnitude < 1e-12f) n1 = Vector3.Cross(pole, n);            // рука почти прямая — плоскость по полюсу
            Quaternion bindU = Quaternion.LookRotation(root * l.upperDir0, root * l.bend0);
            Quaternion bindL = Quaternion.LookRotation(root * l.lowerDir0, root * l.bend0);
            l.upper.rotation = Quaternion.LookRotation(u1, n1) * Quaternion.Inverse(bindU) * (root * l.upperBindRel);
            l.lower.rotation = Quaternion.LookRotation(w1, n1) * Quaternion.Inverse(bindL) * (root * l.lowerBindRel);
        }
        else
        {
            l.upper.rotation = Quaternion.FromToRotation(l.lower.position - A, elbow - A) * l.upper.rotation;
            l.lower.rotation = Quaternion.FromToRotation(l.hand.position - l.lower.position, W - l.lower.position) * l.lower.rotation;
        }

        // 5) скрутку кисти частично отдаём предплечью (вращение вокруг его оси не сдвигает локоть и запястье)
        Vector3 axis = W - l.lower.position;
        if (forearmTwist > 0f && axis.sqrMagnitude > 1e-8f)
        {
            axis.Normalize();
            Quaternion delta = handRot * Quaternion.Inverse(l.lower.rotation * l.handBindRot);
            Vector3 v = new Vector3(delta.x, delta.y, delta.z);
            Vector3 p = Vector3.Dot(v, axis) * axis;
            var twist = new Quaternion(p.x, p.y, p.z, delta.w);
            float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (mag > 1e-6f)
            {
                twist = new Quaternion(twist.x / mag, twist.y / mag, twist.z / mag, twist.w / mag);
                l.lower.rotation = Quaternion.Slerp(Quaternion.identity, twist, forearmTwist) * l.lower.rotation;
            }
        }
        l.hand.rotation = handRot;
    }
}
