using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Модульная расчленёнка гориллы — игрока (корень VRGorillaPlayer) или манекена (тот же набор моделей без игрока).
///  • SeverFinger(isLeft, finger) — кость пальца сжимается в ноль, на суставе — красный срез и кровь, на пол
///    падает физический палец (ошмёток из пула);
///  • SeverArm(isLeft) — FullGorilla прячется, включается OneArmGorilla (срез на правом плече модели; для левой
///    руки — та же модель со Scale X = -1); у игрока рука перестаёт отталкиваться в GorillaLocomotion и хватать;
///    вторая рука — оставшаяся «схлопывается» в плечо (культя), игрок — беспомощный торс с головой;
///  • SeverHead() — голова с позвоночником отрывается; у игрока тело рассыпается, а камера переезжает
///    в упавшую голову; у манекена тело стоит дальше (с красной культёй шеи);
///  • DismemberFullBody() — голова с позвоночником, нижний торс, руки и 14–18 мелких ошмётков разлетаются;
///  • отрыв рукой: GoreGrabber держит место на теле (GoreGrabPoint) и тянет — при натяжении больше порога часть
///    отрывается и остаётся в этой руке; торс манекена рвётся двумя руками;
///  • RestorePlayer() — всё на место (игрок с камерой в голове возвращается на точку старта).
/// Каждое событие — волокна (14–20 нитей), многослойная кровь, капель из раны, брызги на модели и звук.
/// </summary>
[DisallowMultipleComponent]
public class GorillaDismemberment : MonoBehaviour
{
    [Header("Игрок (пусто — манекен)")]
    public GorillaLocomotion.Player locomotion;
    public Transform leftController, rightController;
    public GoreGrabber leftGrabber, rightGrabber;

    [Header("Манекен")]
    [Tooltip("Куда свисают руки манекена (у игрока руки ведут контроллеры)")]
    public Transform leftHang, rightHang;

    [Header("Модели")]
    [Tooltip("Целая горилла")]
    public GoreGorillaRig fullGorilla;
    [Tooltip("Горилла без правой руки (мясной срез на правом плече модели)")]
    public GoreGorillaRig oneArmGorilla;
    [Tooltip("Рендереры однорукой модели (тело, голова) — на них подменяется материал")]
    public Renderer[] oneArmRenderers;
    [Tooltip("Однорукая: кровавые брызги и короткие подтёки (сразу после отрыва)")]
    public Material oneArmBloody;
    [Tooltip("Однорукая: подтёки стекли ниже (через bloodyStage2Delay секунд)")]
    public Material oneArmBloodyHeavy;
    public float bloodyStage2Delay = 1.8f;
    [Tooltip("Материал срезов: культя руки, сустав пальца, шея")]
    public Material stumpMaterial;

    [Header("Оторванные части")]
    public ProceduralLimbRagdoll severedArmPrefab;
    [Tooltip("Меш оторванной руки — левая рука (для правой он отражается по X), иначе наоборот")]
    public bool severedArmMeshIsLeft;
    public ProceduralLimbRagdoll severedHeadPrefab;
    public Rigidbody lowerTorsoPrefab;
    [Tooltip("Сколько крупных частей может лежать одновременно (старые удаляются)")]
    public int maxParts = 14;
    [Tooltip("Слой частей: не сталкиваются с телом игрока, руки GorillaLocomotion от них не отталкиваются")]
    public string partsLayerName = "GoreParts";

    [Header("Ошмётки")]
    [Tooltip("Пул мелких кусков. Пусто — GoreGibPool.Instance")]
    public GoreGibPool gibs;
    public Vector2Int bodyGibCount = new Vector2Int(14, 18);

    [Header("Отрыв рукой: на сколько оттянуть, чтобы оторвать (м)")]
    public float fingerTearDistance = 0.12f;
    public float armTearDistance = 0.3f;
    public float headTearDistance = 0.35f;
    [Tooltip("Торс манекена: обе руки должны оттянуть хотя бы на 60% этого")]
    public float torsoTearDistance = 0.4f;
    public string grabPointLayerName = "GoreGrabPoint";
    public string splatLayerName = "GoreSplat";

    [Header("Волокна")]
    public Material tendonMaterial;
    public Vector2Int tendonCount = new Vector2Int(14, 20);
    public float tendonSnapDistance = 0.7f;
    public float tendonSnapTime = 0.5f;

    [Header("Кровь")]
    [Tooltip("Пусто — GoreBloodSystem.Instance")]
    public GoreBloodSystem blood;
    public float armBloodStrength = 1f;
    public float fingerBloodStrength = 0.35f;
    public float headBloodStrength = 1.4f;
    public float bodyBloodStrength = 2.2f;
    public Vector2 woundDripSeconds = new Vector2(6f, 8f);
    public float woundDripRate = 5f;

    [Header("Отлёт частей")]
    public float armFlingSpeed = 2.6f;
    public float bodyBlastSpeed = 3.2f;
    public float upBoost = 1.4f;
    public float spin = 6f;

    [Header("Звук")]
    public AudioClip[] tearSounds;
    [Range(0f, 1f)] public float tearVolume = 0.9f;

    /// <summary>Это игрок (есть GorillaLocomotion), а не манекен.</summary>
    public bool IsPlayer => locomotion;
    /// <summary>Левая рука на месте.</summary>
    public bool LeftArmAttached { get; private set; } = true;
    /// <summary>Правая рука на месте.</summary>
    public bool RightArmAttached { get; private set; } = true;
    /// <summary>Голова на месте.</summary>
    public bool HeadAttached { get; private set; } = true;
    /// <summary>Тело не разорвано (не рассыпалось).</summary>
    public bool BodyIntact { get; private set; } = true;
    /// <summary>Камера игрока сейчас в оторванной голове.</summary>
    public bool HeadCamActive => headCam;
    /// <summary>Сколько крупных оторванных частей лежит в мире.</summary>
    public int SpawnedPartCount { get { parts.RemoveAll(p => !p); return parts.Count; } }

    public event System.Action<bool> ArmSevered;
    public event System.Action<bool, int> FingerSevered;
    public event System.Action HeadSevered;
    public event System.Action BodyDismembered;
    public event System.Action Restored;

    class RigDeco
    {
        public GoreGorillaRig rig;
        public GameObject[,] fingerCaps = new GameObject[2, 5];   // [0 — рука модели L, 1 — R, палец]
        public GameObject neckCap;
        public Renderer[] headRenderers;
        public readonly List<GoreGrabPoint> torso = new List<GoreGrabPoint>();
    }

    readonly List<RigDeco> decos = new List<RigDeco>();
    readonly List<GameObject> parts = new List<GameObject>();
    readonly List<ParticleSystem> avatarDrips = new List<ParticleSystem>();
    readonly bool[] fingerOffL = new bool[5], fingerOffR = new bool[5];
    Material[] oneArmClean;
    bool oneArmMirrored;
    Transform woundR, woundL;
    GameObject stump;
    int partsLayer = -1, grabLayer = -1, splatLayer = -1;
    Rigidbody body;
    Vector3 lastL, lastR, velL, velR;
    Coroutine bloodyRoutine;
    Transform headCam;
    Vector3 headCamEye;
    GameObject headCamSkin;
    int headCamSkinLayer;
    Vector3 spawnPos;
    Quaternion spawnRot;

    GoreBloodSystem Blood => blood ? blood : (blood = GoreBloodSystem.Instance);
    GoreGibPool Gibs => gibs ? gibs : (gibs = GoreGibPool.Instance);
    GoreGorillaRig CurrentRig => LeftArmAttached && RightArmAttached ? fullGorilla : oneArmGorilla;

    // ------------------------------------------------------------------ жизненный цикл

    void Awake()
    {
        if (!locomotion) locomotion = GetComponent<GorillaLocomotion.Player>();
        body = GetComponent<Rigidbody>();
        partsLayer = LayerMask.NameToLayer(partsLayerName);
        grabLayer = LayerMask.NameToLayer(grabPointLayerName);
        splatLayer = LayerMask.NameToLayer(splatLayerName);
        if (IsPlayer && partsLayer >= 0) Physics.IgnoreLayerCollision(gameObject.layer, partsLayer, true);
        // коллайдеры брызг на теле ни с чем не сталкиваются (их ловят только капли крови)
        if (splatLayer >= 0) for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(splatLayer, i, true);
        if (!IsPlayer && partsLayer < 0) Debug.LogWarning($"[GorillaDismemberment] нет слоя {partsLayerName}");

        if (oneArmRenderers != null)
        {
            oneArmClean = new Material[oneArmRenderers.Length];
            for (int i = 0; i < oneArmRenderers.Length; i++) if (oneArmRenderers[i]) oneArmClean[i] = oneArmRenderers[i].sharedMaterial;
        }
        if (oneArmGorilla)
        {
            woundR = MakeMarker(oneArmGorilla.LimbBone(false, 0), "Wound_R");
            woundL = MakeMarker(oneArmGorilla.LimbBone(true, 0), "Wound_L");
            if (woundL) stump = MakeCap(woundL, Vector3.zero, new Vector3(0.11f, 0.09f, 0.11f), "Stump");
        }
        Decorate(fullGorilla, false);
        Decorate(oneArmGorilla, true);
        spawnPos = transform.position;
        spawnRot = transform.rotation;
        ApplyAvatarState();
    }

    void Start()
    {
        // раскладку ragdoll считаем заранее — первый отрыв не дёргает кадр
        ProceduralLimbRagdoll.Prewarm(severedArmPrefab, false);
        ProceduralLimbRagdoll.Prewarm(severedArmPrefab, true);
        ProceduralLimbRagdoll.Prewarm(severedHeadPrefab, false);
        if (leftController) lastL = leftController.position;
        if (rightController) lastR = rightController.position;
        if (tearSounds != null) foreach (var clip in tearSounds) if (clip) clip.LoadAudioData();
    }

    void OnEnable() => Application.onBeforeRender += FollowHead;
    void OnDisable() => Application.onBeforeRender -= FollowHead;

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        if (leftController) { velL = (leftController.position - lastL) / dt; lastL = leftController.position; }
        if (rightController) { velR = (rightController.position - lastR) / dt; lastR = rightController.position; }
    }

    void LateUpdate() => FollowHead();

    /// <summary>Скорость руки игрока (м/с) — слабое касание отрывает палец, сильное — руку.</summary>
    public float HandSpeed(bool left) => (left ? velL : velR).magnitude;

    // ------------------------------------------------------------------ подготовка моделей

    Transform MakeMarker(Transform upper, string markerName)
    {
        if (!upper || !upper.parent) return null;
        var go = new GameObject(markerName);
        go.layer = upper.gameObject.layer;
        go.transform.SetParent(upper.parent, false);
        go.transform.localPosition = upper.localPosition;
        return go.transform;
    }

    /// Красный «срез» (сплющенная сфера без коллайдера), размер в метрах мира. Создаётся выключенным.
    GameObject MakeCap(Transform parent, Vector3 localPos, Vector3 worldSize, string capName)
    {
        if (!parent || !stumpMaterial) return null;
        var cap = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        cap.SetActive(false);
        cap.name = capName;
        DestroyImmediate(cap.GetComponent<Collider>());
        cap.layer = parent.gameObject.layer;
        cap.transform.SetParent(parent, false);
        cap.transform.localPosition = localPos;
        float s = Mathf.Max(1e-4f, Mathf.Abs(parent.lossyScale.x));
        cap.transform.localScale = worldSize / s;
        var r = cap.GetComponent<Renderer>();
        r.sharedMaterial = stumpMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return cap;
    }

    /// Капсула от кости a к точке b (радиус в метрах мира) на дочернем объекте a.
    Collider AddCapsule(Transform a, Vector3 bWorld, float worldRadius, int layer, bool trigger, string colName)
    {
        if (!a || layer < 0) return null;
        var go = new GameObject(colName);
        go.SetActive(false);
        go.layer = layer;
        go.transform.SetParent(a, false);
        Vector3 local = a.InverseTransformPoint(bWorld);
        float s = Mathf.Max(1e-4f, Mathf.Abs(a.lossyScale.x));
        float r = worldRadius / s;
        Collider col;
        if (local.magnitude < r * 0.5f)
        {
            var sc = go.AddComponent<SphereCollider>();
            sc.radius = r;
            col = sc;
        }
        else
        {
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, local.normalized);
            var cc = go.AddComponent<CapsuleCollider>();
            cc.direction = 1;
            cc.radius = r;
            cc.height = local.magnitude + 2f * r;
            cc.center = new Vector3(0f, local.magnitude * 0.5f, 0f);
            col = cc;
        }
        col.isTrigger = trigger;
        go.SetActive(true);
        return col;
    }

    Collider AddSphere(Transform a, Vector3 worldCenter, float worldRadius, int layer, bool trigger, string colName)
    {
        if (!a || layer < 0) return null;
        var go = new GameObject(colName);
        go.SetActive(false);
        go.layer = layer;
        go.transform.SetParent(a, false);
        go.transform.position = worldCenter;
        var sc = go.AddComponent<SphereCollider>();
        sc.radius = worldRadius / Mathf.Max(1e-4f, Mathf.Abs(a.lossyScale.x));
        sc.isTrigger = trigger;
        go.SetActive(true);
        return sc;
    }

    GoreGrabPoint AddPoint(Collider c, GoreGrabPoint.Part part, GoreGorillaRig rig, bool modelLeft, int finger, float tear)
    {
        if (!c) return null;
        var gp = c.gameObject.AddComponent<GoreGrabPoint>();
        gp.owner = this;
        gp.part = part;
        gp.rig = rig;
        gp.modelLeft = modelLeft;
        gp.finger = finger;
        gp.tearDistance = tear;
        return gp;
    }

    static Transform Deepest(Transform t)
    {
        while (t.childCount > 0) t = t.GetChild(0);
        return t;
    }

    /// Места хвата, коллайдеры брызг, срезы пальцев и шеи на костях одной модели.
    void Decorate(GoreGorillaRig rig, bool oneArm)
    {
        if (!rig) return;
        var d = new RigDeco { rig = rig };
        foreach (bool ml in oneArm ? new[] { true } : new[] { true, false })
        {
            var upper = rig.LimbBone(ml, 0); var lower = rig.LimbBone(ml, 1); var hand = rig.LimbBone(ml, 2);
            if (!upper || !lower || !hand) continue;
            AddCapsule(upper, lower.position, 0.075f, splatLayer, false, "Splat_UpperArm");
            AddCapsule(lower, hand.position, 0.06f, splatLayer, false, "Splat_Forearm");
            AddPoint(AddCapsule(upper, lower.position, 0.08f, grabLayer, true, "Grab_UpperArm"), GoreGrabPoint.Part.Arm, rig, ml, 0, armTearDistance);
            AddPoint(AddCapsule(lower, hand.position, 0.07f, grabLayer, true, "Grab_Forearm"), GoreGrabPoint.Part.Arm, rig, ml, 0, armTearDistance);
            for (int f = 0; f < 5; f++)
            {
                var fb = rig.FingerBone(ml, f);
                if (!fb) continue;
                var tip = Deepest(fb);
                Vector3 tipPos = tip == fb ? fb.position : tip.position + (tip.position - tip.parent.position) * 0.6f;
                AddPoint(AddCapsule(fb, tipPos, 0.024f, grabLayer, true, "Grab_Finger"), GoreGrabPoint.Part.Finger, rig, ml, f, fingerTearDistance);
                d.fingerCaps[ml ? 0 : 1, f] = MakeCap(hand, hand.InverseTransformPoint(fb.position), Vector3.one * 0.03f, "FingerCut_" + f);
            }
        }
        var head = rig.headBone;
        if (head)
        {
            Vector3 eyes = rig.leftEye && rig.rightEye ? (rig.leftEye.position + rig.rightEye.position) * 0.5f : head.position + rig.transform.up * 0.1f;
            Vector3 center = Vector3.Lerp(head.position, eyes, 0.6f);
            AddPoint(AddSphere(head, center, 0.14f, grabLayer, true, "Grab_Head"), GoreGrabPoint.Part.Head, rig, true, 0, headTearDistance);
            AddSphere(head, center, 0.13f, splatLayer, false, "Splat_Head");
            var neck = rig.neckBone ? rig.neckBone : head.parent;
            if (neck) d.neckCap = MakeCap(neck, neck.InverseTransformPoint(head.position), new Vector3(0.17f, 0.07f, 0.17f), "NeckCut");
        }
        if (rig.chestBone)
        {
            Vector3 neckPos = rig.neckBone ? rig.neckBone.position : rig.chestBone.position + rig.transform.up * 0.2f;
            AddCapsule(rig.chestBone, neckPos, 0.19f, splatLayer, false, "Splat_Chest");
            if (!IsPlayer)
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 c = rig.chestBone.position + rig.transform.right * side * 0.14f + rig.transform.forward * 0.06f;
                    var gp = AddPoint(AddSphere(rig.chestBone, c, 0.13f, grabLayer, true, "Grab_Torso"), GoreGrabPoint.Part.Torso, rig, side < 0f, 0, torsoTearDistance);
                    if (gp) d.torso.Add(gp);
                }
        }
        if (rig.hipsBone) AddSphere(rig.hipsBone, rig.hipsBone.position, 0.18f, splatLayer, false, "Splat_Hips");
        var heads = new List<Renderer>();
        foreach (var r in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.name == "Head") heads.Add(r);
        d.headRenderers = heads.ToArray();
        decos.Add(d);
    }

    // ------------------------------------------------------------------ соответствие сторон

    /// <summary>Сторона ИГРОКА для руки модели: у однорукой без зеркала рука L — слева, в зеркале — справа.</summary>
    public bool PlayerSideOfModel(GoreGorillaRig rig, bool modelLeft)
    {
        if (rig && rig == oneArmGorilla) return modelLeft ? !oneArmMirrored : oneArmMirrored;
        return modelLeft;
    }

    bool ModelLeftFor(bool playerLeft) => CurrentRig == fullGorilla ? playerLeft : true;

    /// <summary>Рука на месте.</summary>
    public bool ArmAttached(bool left) => left ? LeftArmAttached : RightArmAttached;

    /// <summary>Палец на месте (и рука тоже).</summary>
    public bool FingerAttached(bool left, int finger) =>
        ArmAttached(left) && finger >= 0 && finger < 5 && !(left ? fingerOffL : fingerOffR)[finger];

    /// <summary>Можно ли оторвать то, за что держится точка.</summary>
    public bool CanTear(GoreGrabPoint p)
    {
        if (!p || !p.rig || !p.rig.gameObject.activeInHierarchy || !BodyIntact) return false;
        if (p.rig == oneArmGorilla && !p.modelLeft && p.part != GoreGrabPoint.Part.Head && p.part != GoreGrabPoint.Part.Torso) return false;
        switch (p.part)
        {
            case GoreGrabPoint.Part.Finger: return FingerAttached(p.PlayerLeft, p.finger);
            case GoreGrabPoint.Part.Arm: return ArmAttached(p.PlayerLeft);
            case GoreGrabPoint.Part.Head: return HeadAttached;
            default: return true;
        }
    }

    // ------------------------------------------------------------------ состояние модели

    void ApplyAvatarState()
    {
        bool both = LeftArmAttached && RightArmAttached;
        bool none = !LeftArmAttached && !RightArmAttached;
        if (fullGorilla) fullGorilla.gameObject.SetActive(BodyIntact && both);
        if (oneArmGorilla) oneArmGorilla.gameObject.SetActive(BodyIntact && !both);
        if (BodyIntact)
        {
            Transform tL = IsPlayer ? locomotion.leftHandFollower : leftHang, tR = IsPlayer ? locomotion.rightHandFollower : rightHang;
            Transform rL = IsPlayer ? leftController : leftHang, rR = IsPlayer ? rightController : rightHang;
            if (both && fullGorilla)
            {
                fullGorilla.SetLimbTargets(true, tL, rL);
                fullGorilla.SetLimbTargets(false, tR, rR);
                fullGorilla.SetLimbSolved(true, true);
                fullGorilla.SetLimbSolved(false, true);
            }
            else if (oneArmGorilla)
            {
                oneArmGorilla.mirrored = oneArmMirrored;
                bool remLeft = !oneArmMirrored; // оставшаяся рука модели L — слева без зеркала, справа в зеркале
                oneArmGorilla.SetLimbTargets(true, remLeft ? tL : tR, remLeft ? rL : rR);
                oneArmGorilla.SetLimbSolved(true, !none);
                oneArmGorilla.SetLimbCollapsed(true, none);
                oneArmGorilla.SetLimbSolved(false, false);
            }
            if (stump) stump.SetActive(!both && none);
        }
        ApplyFingersAndHead();
    }

    void ApplyFingersAndHead()
    {
        foreach (var d in decos)
        {
            if (d.headRenderers != null) foreach (var r in d.headRenderers) if (r) r.enabled = HeadAttached;
            if (d.neckCap) d.neckCap.SetActive(!HeadAttached);
            foreach (bool ml in new[] { true, false })
            {
                if (d.rig == oneArmGorilla && !ml) continue;
                bool pl = PlayerSideOfModel(d.rig, ml);
                for (int f = 0; f < 5; f++)
                {
                    var fb = d.rig.FingerBone(ml, f);
                    bool off = (pl ? fingerOffL : fingerOffR)[f];
                    if (fb) fb.localScale = off ? Vector3.one * 0.001f : Vector3.one;
                    var cap = d.fingerCaps[ml ? 0 : 1, f];
                    if (cap) cap.SetActive(off);
                }
            }
        }
    }

    void SetHand(bool isLeft, bool on)
    {
        if (!IsPlayer) return;
        locomotion.SetHandEnabled(isLeft, on);
        var follower = isLeft ? locomotion.leftHandFollower : locomotion.rightHandFollower;
        if (follower) foreach (var c in follower.GetComponents<Collider>()) c.enabled = on;
        var g = isLeft ? leftGrabber : rightGrabber;
        if (g)
        {
            if (!on) g.Release();
            g.enabled = on;
        }
    }

    // ------------------------------------------------------------------ отрыв хватом

    /// <summary>Рука тянет место на теле (каждый кадр, пока держит). Манекен тянется к руке; торс рвётся двумя руками.</summary>
    public void OnTug(GoreGrabPoint p, GoreGrabber g, Vector3 handPos, float tension01)
    {
        if (!p) return;
        if (!IsPlayer && (p.part == GoreGrabPoint.Part.Arm || p.part == GoreGrabPoint.Part.Finger) && p.rig)
            p.rig.SetTug(p.modelLeft, true, Vector3.Lerp(p.transform.position, handPos, 0.85f));
        if (p.part != GoreGrabPoint.Part.Torso) return;
        var d = decos.Find(x => x.rig == p.rig);
        if (d == null) return;
        var holders = new List<GoreGrabber>();
        float minT = float.MaxValue;
        foreach (var tp in d.torso)
            foreach (var h in tp.holders)
                if (h && !holders.Contains(h)) { holders.Add(h); minT = Mathf.Min(minT, h.Tension01); }
        if (holders.Count < 2 || minT < 0.6f) return;
        // торс разорван двумя руками: в каждой руке остаётся кусок груди с рёбрами
        Vector3 c = d.rig.chestBone ? d.rig.chestBone.position : transform.position;
        DismemberFullBody();
        foreach (var h in holders)
        {
            if (!h) continue;
            var gib = Gibs ? Gibs.Spawn(GoreGib.Kind.ChestRibs, h.transform.position, Random.rotation, Vector3.zero, Vector3.zero) : null;
            if (gib) { h.ForceGrab(gib.Body); MakeTendons(gib.transform, Vector3.zero, h.transform, Vector3.zero, 0.8f, false, c); }
        }
    }

    /// <summary>Рука отпустила место, не оторвав.</summary>
    public void OnTugEnd(GoreGrabPoint p, GoreGrabber g)
    {
        if (!p || !p.rig || IsPlayer) return;
        if (p.part == GoreGrabPoint.Part.Arm || p.part == GoreGrabPoint.Part.Finger) p.rig.SetTug(p.modelLeft, false, Vector3.zero);
    }

    /// <summary>Натяжение превысило порог: оторвать то, за что держат, и отдать часть руке.</summary>
    public void Tear(GoreGrabPoint p, GoreGrabber g)
    {
        if (!p || !CanTear(p)) return;
        if (p.rig && !IsPlayer) p.rig.SetTug(p.modelLeft, false, Vector3.zero);
        switch (p.part)
        {
            case GoreGrabPoint.Part.Finger: SeverFinger(p.PlayerLeft, p.finger, g); break;
            case GoreGrabPoint.Part.Arm: SeverArm(p.PlayerLeft, g); break;
            case GoreGrabPoint.Part.Head: SeverHead(g); break;
        }
    }

    // ------------------------------------------------------------------ палец

    /// <summary>Оторвать палец (0 большой … 4 мизинец). grabbedBy — рука, в которой палец окажется.</summary>
    public void SeverFinger(bool isLeft, int finger, GoreGrabber grabbedBy = null)
    {
        if (!BodyIntact || !FingerAttached(isLeft, finger)) return;
        var rig = CurrentRig;
        if (!rig) return;
        bool ml = ModelLeftFor(isLeft);
        var bone = rig.FingerBone(ml, finger);
        var hand = rig.LimbBone(ml, 2);
        if (!bone || !hand) return;
        var tip = Deepest(bone);
        Vector3 root = bone.position;
        Vector3 tipPos = tip == bone ? bone.position + (bone.position - hand.position) : tip.position + (tip.position - tip.parent.position) * 0.6f;
        Vector3 dir = tipPos - root;
        if (dir.sqrMagnitude < 1e-8f) dir = hand.up;
        Vector3 handVel = PlayerVelocity() + (isLeft ? velL : velR);

        (isLeft ? fingerOffL : fingerOffR)[finger] = true;
        ApplyFingersAndHead();

        var gib = Gibs ? Gibs.SpawnAligned(GoreGib.Kind.Finger, root, dir, handVel + dir.normalized * 1.2f + Vector3.up * 0.9f + Random.insideUnitSphere * 0.4f,
            Random.insideUnitSphere * 14f) : null;
        if (gib && grabbedBy) grabbedBy.ForceGrab(gib.Body);
        if (gib) MakeTendons(hand, hand.InverseTransformPoint(root), gib.transform, gib.rootLocal, 0.45f, true, root, 0.35f, 0.012f);
        var cap = FindCap(rig, ml, finger);
        if (Blood)
        {
            Blood.Burst(root, (dir.normalized + Vector3.up * 0.4f).normalized, fingerBloodStrength, cap ? cap.transform : null);
            if (cap) avatarDrips.Add(Blood.StartDrip(cap.transform, Vector3.zero, Random.Range(3f, 4.5f), 3f));
        }
        PlayTear(root, 0.5f);
        FingerSevered?.Invoke(isLeft, finger);
    }

    GameObject FindCap(GoreGorillaRig rig, bool ml, int finger)
    {
        var d = decos.Find(x => x.rig == rig);
        return d != null ? d.fingerCaps[ml ? 0 : 1, finger] : null;
    }

    // ------------------------------------------------------------------ рука

    /// <summary>Оторвать руку (isLeft — левую). grabbedBy — рука, в которой оторванная рука окажется.</summary>
    public void SeverArm(bool isLeft, GoreGrabber grabbedBy = null)
    {
        if (!BodyIntact || !ArmAttached(isLeft)) return;
        bool first = LeftArmAttached && RightArmAttached;
        var cur = first ? fullGorilla : oneArmGorilla;
        if (!cur || !oneArmGorilla) return;

        bool modelLeft = first ? isLeft : true;
        Vector3[] pts = ArmPoints(cur, modelLeft);
        Vector3 chest = ChestPoint(cur);
        Vector3 vel = PlayerVelocity() + (isLeft ? velL : velR) * 0.6f;

        if (first) oneArmMirrored = isLeft;
        if (isLeft) LeftArmAttached = false; else RightArmAttached = false;
        ApplyAvatarState();
        oneArmGorilla.SnapBody();
        oneArmGorilla.UpdateRig();
        SetHand(isLeft, false);

        Transform wound = first ? woundR : woundL;
        Vector3 woundPos = wound ? wound.position : pts[0];
        var arm = SpawnArm(pts, isLeft, vel, chest, cur.transform.forward);
        if (arm && grabbedBy) grabbedBy.ForceGrab(arm.RootSegment);
        if (arm && wound) MakeTendons(wound, Vector3.zero, arm.RootSegment.transform, Vector3.zero, 1f, false, woundPos);

        Vector3 outward = Vector3.ProjectOnPlane(woundPos - chest, Vector3.up);
        if (outward.sqrMagnitude < 1e-6f) outward = isLeft ? -transform.right : transform.right;
        Vector3 dir = (outward.normalized + Vector3.up * 0.55f + (pts[1] - pts[0]).normalized * 0.35f).normalized;
        if (Blood)
        {
            Blood.Burst(woundPos, dir, armBloodStrength, wound);
            if (wound) avatarDrips.Add(Blood.StartDrip(wound, Vector3.zero, Random.Range(woundDripSeconds.x, woundDripSeconds.y), woundDripRate));
            if (arm) Blood.StartDrip(arm.RootSegment.transform, Vector3.zero, Random.Range(2.5f, 4f), 3f);
        }
        if (bloodyRoutine != null) StopCoroutine(bloodyRoutine);
        bloodyRoutine = StartCoroutine(BloodyRoutine(first));
        PlayTear(woundPos, 1f);
        ArmSevered?.Invoke(isLeft);
    }

    IEnumerator BloodyRoutine(bool firstArm)
    {
        SetOneArmMaterial(firstArm ? oneArmBloody : oneArmBloodyHeavy);
        if (!firstArm) yield break;
        yield return new WaitForSeconds(bloodyStage2Delay);
        if (BodyIntact && !(LeftArmAttached && RightArmAttached)) SetOneArmMaterial(oneArmBloodyHeavy);
        bloodyRoutine = null;
    }

    void SetOneArmMaterial(Material m)
    {
        if (oneArmRenderers == null) return;
        for (int i = 0; i < oneArmRenderers.Length; i++)
        {
            if (!oneArmRenderers[i]) continue;
            oneArmRenderers[i].sharedMaterial = m ? m : (oneArmClean != null ? oneArmClean[i] : oneArmRenderers[i].sharedMaterial);
        }
    }

    ProceduralLimbRagdoll SpawnArm(Vector3[] pts, bool isLeft, Vector3 vel, Vector3 chest, Vector3 bodyForward)
    {
        if (!severedArmPrefab) return null;
        var arm = Instantiate(severedArmPrefab);
        arm.name = isLeft ? "Severed Arm (L)" : "Severed Arm (R)";
        arm.buildOnStart = false;
        arm.mirrorMesh = isLeft != severedArmMeshIsLeft;
        SetLayer(arm.gameObject);
        arm.Build();
        arm.AlignTo(pts[0], pts[2] - pts[0], bodyForward);   // «перед» руки — туда, куда смотрело тело
        arm.PoseChain(pts);
        Vector3 outward = Vector3.ProjectOnPlane(pts[0] - chest, Vector3.up);
        Vector3 v = vel + outward.normalized * armFlingSpeed + Vector3.up * upBoost + Random.insideUnitSphere * 0.4f;
        arm.SetVelocity(v, Random.insideUnitSphere * spin);
        Register(arm.gameObject);
        return arm;
    }

    // ------------------------------------------------------------------ голова

    /// <summary>
    /// Оторвать голову с позвоночником. grabbedBy — рука, в которой окажется голова. У игрока тело рассыпается,
    /// а камера переезжает в оторванную голову; у манекена тело стоит дальше (красная культя шеи).
    /// </summary>
    public void SeverHead(GoreGrabber grabbedBy = null)
    {
        if (!BodyIntact || !HeadAttached) return;
        var cur = CurrentRig;
        if (!cur) return;
        Vector3 eye = EyePoint(cur);
        Vector3 face = FaceDir(cur);
        Vector3 chest = ChestPoint(cur);
        Vector3 neckPos = cur.headBone ? cur.headBone.position : eye + Vector3.down * 0.12f;
        Transform neck = cur.neckBone ? cur.neckBone : cur.headBone;

        HeadAttached = false;
        var head = SpawnHead(eye, face, PlayerVelocity());
        if (head && grabbedBy) grabbedBy.ForceGrab(head.RootSegment);

        if (IsPlayer)
        {
            // тело без головы рассыпается, камера — в голову
            Rigidbody torso;
            CollapseBody(cur, chest, false, out torso, head);
            if (head) StartHeadCam(head, eye + face * 0.07f);
            if (Blood) Blood.Burst(neckPos, Vector3.up, headBloodStrength, null);
        }
        else
        {
            ApplyAvatarState();
            if (head && neck) MakeTendons(neck, neck.InverseTransformPoint(neckPos), head.TipSegment.transform,
                new Vector3(0f, 0f, head.SegmentLength(head.Segments.Length - 1)), 1.1f, false, neckPos);
            var d = decos.Find(x => x.rig == cur);
            if (Blood)
            {
                Blood.Burst(neckPos, Vector3.up, headBloodStrength, d != null && d.neckCap ? d.neckCap.transform : null);
                if (d != null && d.neckCap) avatarDrips.Add(Blood.StartDrip(d.neckCap.transform, Vector3.zero, Random.Range(woundDripSeconds.x, woundDripSeconds.y), woundDripRate));
            }
        }
        if (head && Blood) Blood.StartDrip(head.TipSegment.transform, new Vector3(0f, 0f, head.SegmentLength(head.Segments.Length - 1)), Random.Range(4f, 6f), 4f);
        PlayTear(neckPos, 1f);
        HeadSevered?.Invoke();
    }

    ProceduralLimbRagdoll SpawnHead(Vector3 eye, Vector3 face, Vector3 baseVel)
    {
        if (!severedHeadPrefab) return null;
        var head = Instantiate(severedHeadPrefab);
        head.name = "Severed Head";
        head.buildOnStart = false;
        SetLayer(head.gameObject);
        head.Build();
        float headLen = head.SegmentLength(0) * Mathf.Abs(head.transform.lossyScale.x);
        head.AlignTo(eye + Vector3.up * headLen * 0.55f, Vector3.down, face);
        head.SetVelocity(baseVel + Vector3.up * 0.6f, Random.insideUnitSphere * 2f);
        Register(head.gameObject);
        return head;
    }

    // ------------------------------------------------------------------ тело

    /// <summary>Разорвать тело: голова с позвоночником, нижний торс, оставшиеся руки и 14–18 мелких ошмётков.</summary>
    public void DismemberFullBody()
    {
        if (!BodyIntact) return;
        var cur = CurrentRig;
        if (!cur) return;
        Vector3 chest = ChestPoint(cur);
        Vector3 eye = EyePoint(cur);
        Vector3 face = FaceDir(cur);
        Vector3 baseVel = PlayerVelocity();

        ProceduralLimbRagdoll head = null;
        if (HeadAttached)
        {
            HeadAttached = false;
            head = SpawnHead(eye, face, baseVel);
            if (head) Blast(head.Segments, chest, baseVel, 1.2f);
        }
        CollapseBody(cur, chest, true, out _, head);
        SpawnBodyGibs(chest, baseVel);
        if (Blood) Blood.Burst(chest, Vector3.up, bodyBloodStrength, null);
        if (head && IsPlayer) StartHeadCam(head, eye + face * 0.07f);
        PlayTear(chest, 1f);
        PlayTear(eye, 0.8f);
        BodyDismembered?.Invoke();
    }

    /// Тело рассыпается: нижний торс и оставшиеся руки — физические части; blast — разлёт взрывом.
    void CollapseBody(GoreGorillaRig cur, Vector3 chest, bool blast, out Rigidbody torso, ProceduralLimbRagdoll head)
    {
        Vector3 hips = cur.hipsBone ? cur.hipsBone.position : chest + Vector3.down * 0.35f;
        Vector3 face = FaceDir(cur);
        float yaw = cur.transform.eulerAngles.y;
        Vector3 baseVel = PlayerVelocity();
        var arms = new List<(Vector3[] pts, bool isLeft)>();
        bool full = cur == fullGorilla;
        if (LeftArmAttached) arms.Add((ArmPoints(cur, true), true));
        if (RightArmAttached) arms.Add((ArmPoints(cur, !full), false));

        StopAvatarDrips();
        BodyIntact = false;
        LeftArmAttached = false;
        RightArmAttached = false;
        ApplyAvatarState();
        SetHand(true, false);
        SetHand(false, false);

        torso = null;
        Transform torsoTop = null;
        if (lowerTorsoPrefab)
        {
            torso = Instantiate(lowerTorsoPrefab, hips, Quaternion.Euler(0f, yaw, 0f));
            torso.name = "Severed Lower Torso";
            SetLayer(torso.gameObject);
            if (blast) Blast(new[] { torso }, chest + Vector3.up * 0.15f, baseVel, 0.6f);
            else torso.linearVelocity = baseVel;
            Register(torso.gameObject);
            torsoTop = torso.transform.Find("WoundTop");
            if (Blood) Blood.StartDrip(torsoTop ? torsoTop : torso.transform, Vector3.zero, Random.Range(4f, 6f), 4f);
        }
        foreach (var (pts, isLeft) in arms)
        {
            var arm = SpawnArm(pts, isLeft, baseVel, chest, face);
            if (!arm) continue;
            if (blast) Blast(arm.Segments, chest, baseVel, 1f);
            else arm.SetVelocity(baseVel + Random.insideUnitSphere * 0.5f, Random.insideUnitSphere * 2f);
            Transform anchor = head ? head.Segments[Mathf.Min(1, head.Segments.Length - 1)].transform : torsoTop ? torsoTop : torso ? torso.transform : null;
            if (anchor) MakeTendons(anchor, Vector3.zero, arm.RootSegment.transform, Vector3.zero, 1f, false, pts[0]);
        }
        if (head && torso)
            MakeTendons(head.TipSegment.transform, new Vector3(0f, 0f, head.SegmentLength(head.Segments.Length - 1)),
                torsoTop ? torsoTop : torso.transform, Vector3.zero, 1.2f, false, chest);
        if (!blast && Gibs)
            for (int i = 0; i < 4; i++)
                Gibs.Spawn(GoreGib.Kind.Meat, chest + Random.insideUnitSphere * 0.12f, Random.rotation, baseVel + Random.insideUnitSphere * 1.2f, Random.insideUnitSphere * 10f);
    }

    /// 14–18 мелких кусков взрывом: куски груди с рёбрами, пальцы, кисти, мясо — с вращением.
    void SpawnBodyGibs(Vector3 center, Vector3 baseVel)
    {
        if (!Gibs) return;
        int n = Random.Range(bodyGibCount.x, bodyGibCount.y + 1);
        for (int i = 0; i < n; i++)
        {
            GoreGib.Kind kind = i < 3 ? GoreGib.Kind.ChestRibs : i < 7 ? GoreGib.Kind.Finger : i < 9 ? GoreGib.Kind.Hand : GoreGib.Kind.Meat;
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.8f + 0.2f;
            Vector3 pos = center + dir * Random.Range(0.05f, 0.2f);
            Vector3 v = baseVel + dir.normalized * bodyBlastSpeed * Random.Range(0.6f, 1.4f) + Vector3.up * Random.Range(1f, 3f);
            Gibs.Spawn(kind, pos, Random.rotation, v, Random.insideUnitSphere * Random.Range(8f, 18f));
        }
    }

    void Blast(Rigidbody[] bodies, Vector3 from, Vector3 baseVel, float strength)
    {
        if (bodies == null) return;
        Vector3 center = Vector3.zero;
        foreach (var rb in bodies) center += rb.position;
        center /= Mathf.Max(1, bodies.Length);
        Vector3 radial = center - from;
        radial = radial.sqrMagnitude > 1e-4f ? radial.normalized : Random.onUnitSphere;
        Vector3 v = baseVel + (radial * bodyBlastSpeed + Vector3.up * upBoost) * strength + Random.insideUnitSphere * 0.6f;
        Vector3 w = Random.insideUnitSphere * spin;
        foreach (var rb in bodies)
        {
            rb.linearVelocity = v;
            rb.angularVelocity = w;
        }
    }

    // ------------------------------------------------------------------ камера в голове

    void StartHeadCam(ProceduralLimbRagdoll head, Vector3 eyeWorld)
    {
        if (!IsPlayer || !head || !head.RootSegment) return;
        headCam = head.RootSegment.transform;
        headCamEye = headCam.InverseTransformPoint(eyeWorld);
        locomotion.enabled = false;
        if (body) { body.linearVelocity = Vector3.zero; body.isKinematic = true; }
        // свою голову изнутри не видно (слой LocalHead убран из камеры игрока), в зеркале видно
        var skin = head.transform.Find("Skin");
        if (skin)
        {
            headCamSkin = skin.gameObject;
            headCamSkinLayer = skin.gameObject.layer;
            int lh = LayerMask.NameToLayer("LocalHead");
            if (lh >= 0) skin.gameObject.layer = lh;
        }
    }

    void FollowHead()
    {
        if (!headCam || !IsPlayer || !locomotion.headCollider) return;
        Vector3 eye = headCam.TransformPoint(headCamEye);
        transform.position += eye - locomotion.headCollider.transform.position;
    }

    void EndHeadCam()
    {
        if (headCamSkin) headCamSkin.layer = headCamSkinLayer;
        headCamSkin = null;
        bool was = headCam;
        headCam = null;
        if (!IsPlayer) return;
        if (body) body.isKinematic = false;
        locomotion.enabled = true;
        if (was) TeleportToSpawn();
    }

    void TeleportToSpawn()
    {
        transform.SetPositionAndRotation(spawnPos, spawnRot);
        if (body) { body.position = spawnPos; body.linearVelocity = Vector3.zero; }
        if (locomotion.leftHandFollower && locomotion.leftHandTransform) locomotion.leftHandFollower.position = locomotion.leftHandTransform.position;
        if (locomotion.rightHandFollower && locomotion.rightHandTransform) locomotion.rightHandFollower.position = locomotion.rightHandTransform.position;
        locomotion.InitializeValues();
    }

    // ------------------------------------------------------------------ восстановление

    /// <summary>Вернуть целое тело: руки, пальцы, голову. Оторванные части и ошмётки остаются лежать.</summary>
    public void RestorePlayer()
    {
        StopAvatarDrips();
        if (bloodyRoutine != null) { StopCoroutine(bloodyRoutine); bloodyRoutine = null; }
        EndHeadCam();
        LeftArmAttached = true;
        RightArmAttached = true;
        HeadAttached = true;
        BodyIntact = true;
        for (int i = 0; i < 5; i++) { fingerOffL[i] = false; fingerOffR[i] = false; }
        oneArmMirrored = false;
        SetOneArmMaterial(null);
        if (oneArmGorilla) oneArmGorilla.SetLimbCollapsed(true, false);
        foreach (var d in decos) { d.rig.SetTug(true, false, Vector3.zero); d.rig.SetTug(false, false, Vector3.zero); }
        ApplyAvatarState();
        SetHand(true, true);
        SetHand(false, true);
        if (Blood) Blood.ClearBodyDecals(transform);
        if (fullGorilla) fullGorilla.SnapBody();
        Restored?.Invoke();
    }

    void StopAvatarDrips()
    {
        if (Blood) foreach (var d in avatarDrips) Blood.StopDrip(d);
        avatarDrips.Clear();
    }

    // ------------------------------------------------------------------ помощники

    static Vector3[] ArmPoints(GoreGorillaRig rig, bool modelLeft)
    {
        Vector3 s = rig.LimbBone(modelLeft, 0).position;
        Vector3 e = rig.LimbBone(modelLeft, 1).position;
        Vector3 w = rig.LimbBone(modelLeft, 2).position;
        Vector3 f = rig.LimbBone(modelLeft, 3).position;
        Vector3 tip = w + (f - w) * 2.2f;
        if ((tip - w).sqrMagnitude < 1e-6f) tip = w + (w - e).normalized * 0.12f;
        return new[] { s, e, w, tip };
    }

    static Vector3 ChestPoint(GoreGorillaRig rig)
    {
        if (rig.chestBone) return rig.chestBone.position;
        if (rig.neckBone && rig.neckBone.parent) return rig.neckBone.parent.position;
        return rig.transform.position;
    }

    static Vector3 EyePoint(GoreGorillaRig rig)
    {
        if (rig.leftEye && rig.rightEye) return (rig.leftEye.position + rig.rightEye.position) * 0.5f;
        return rig.headBone ? rig.headBone.position + Vector3.up * 0.1f : rig.transform.position + Vector3.up;
    }

    Vector3 FaceDir(GoreGorillaRig rig)
    {
        Vector3 f = rig.head ? Vector3.ProjectOnPlane(rig.head.forward, Vector3.up) : Vector3.ProjectOnPlane(rig.transform.forward, Vector3.up);
        return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
    }

    Vector3 PlayerVelocity() => body && !body.isKinematic ? body.linearVelocity : Vector3.zero;

    /// Пучок волокон. thickness — толщина (палец 0.45), thinOnly — только капилляры; snap/spread — масштаб разрыва и разброс концов.
    void MakeTendons(Transform a, Vector3 aLocal, Transform b, Vector3 bLocal, float thickness, bool thinOnly, Vector3 at,
        float snapScale = 1f, float spread = 0.04f)
    {
        if (!tendonMaterial || !a || !b) return;
        int n = Random.Range(tendonCount.x, tendonCount.y + 1);
        StretchingTendons.Create(a, aLocal, b, bLocal, tendonMaterial, n, tendonSnapDistance * snapScale, tendonSnapTime, spread, thickness, thinOnly);
    }

    void SetLayer(GameObject go)
    {
        if (partsLayer < 0) return;
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = partsLayer;
    }

    void Register(GameObject go)
    {
        parts.RemoveAll(p => !p);
        parts.Add(go);
        while (parts.Count > Mathf.Max(1, maxParts))
        {
            var old = parts[0];
            parts.RemoveAt(0);
            if (old && (!headCam || !headCam.IsChildOf(old.transform))) Destroy(old);
        }
    }

    void PlayTear(Vector3 at, float volume)
    {
        if (tearSounds == null || tearSounds.Length == 0) return;
        var clip = tearSounds[Random.Range(0, tearSounds.Length)];
        if (clip) AudioSource.PlayClipAtPoint(clip, at, tearVolume * volume);
    }

    /// <summary>Убрать все оторванные части (для тестов).</summary>
    public void ClearParts()
    {
        foreach (var p in parts) if (p && (!headCam || !headCam.IsChildOf(p.transform))) Destroy(p);
        parts.RemoveAll(p => !p);
    }
}
