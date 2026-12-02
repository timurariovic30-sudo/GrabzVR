using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Модульная расчленёнка VR-гориллы (вешается на корень VRGorillaPlayer).
///  • SeverArm(isLeft) — FullGorilla прячется, включается OneArmGorilla (мясной срез на правом плече модели;
///    для левой руки — та же модель с Scale X = -1), рука перестаёт отталкиваться в GorillaLocomotion и хватать,
///    в позе плеча появляется физическая оторванная рука, между раной и рукой тянутся и рвутся волокна,
///    из раны бьёт кровь и 6–8 с капает, на торсе проступают подтёки (подмена материала). Вторая рука —
///    тоже отрывается: её кости «схлопываются» в плечо, на месте остаётся культя.
///  • DismemberFullBody() — модель скрывается, на её месте разлетаются голова с позвоночником, нижний торс
///    и оставшиеся руки.
///  • RestorePlayer() — игрок снова целый (оторванные части остаются лежать, лишние удаляются по лимиту).
/// </summary>
[DisallowMultipleComponent]
public class GorillaDismemberment : MonoBehaviour
{
    [Header("Игрок")]
    public GorillaLocomotion.Player locomotion;
    public Transform leftController, rightController;
    public GoreGrabber leftGrabber, rightGrabber;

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
    [Tooltip("Материал культи, когда оторвали и вторую руку")]
    public Material stumpMaterial;

    [Header("Оторванные части")]
    public ProceduralLimbRagdoll severedArmPrefab;
    [Tooltip("Меш оторванной руки — левая рука (для правой он отражается по X), иначе наоборот")]
    public bool severedArmMeshIsLeft;
    public ProceduralLimbRagdoll severedHeadPrefab;
    public Rigidbody lowerTorsoPrefab;
    [Tooltip("Сколько оторванных частей может лежать одновременно (старые удаляются)")]
    public int maxParts = 14;
    [Tooltip("Слой частей: не сталкиваются с телом игрока, руки GorillaLocomotion от них не отталкиваются")]
    public string partsLayerName = "GoreParts";

    [Header("Волокна")]
    public Material tendonMaterial;
    public Vector2Int tendonCount = new Vector2Int(5, 7);
    public float tendonSnapDistance = 0.7f;
    public float tendonSnapTime = 0.5f;

    [Header("Кровь")]
    public GoreBloodSystem blood;
    public int armBurstCount = 70;
    public int bodyBurstCount = 120;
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

    /// <summary>Левая рука на месте.</summary>
    public bool LeftArmAttached { get; private set; } = true;
    /// <summary>Правая рука на месте.</summary>
    public bool RightArmAttached { get; private set; } = true;
    /// <summary>Тело не разорвано.</summary>
    public bool BodyIntact { get; private set; } = true;
    /// <summary>Сколько оторванных частей сейчас лежит в мире.</summary>
    public int SpawnedPartCount { get { parts.RemoveAll(p => !p); return parts.Count; } }

    /// <summary>Оторвали руку (true — левую).</summary>
    public event System.Action<bool> ArmSevered;
    /// <summary>Тело разорвано на части.</summary>
    public event System.Action BodyDismembered;
    /// <summary>Игрок восстановлен.</summary>
    public event System.Action Restored;

    readonly List<GameObject> parts = new List<GameObject>();
    readonly List<ParticleSystem> avatarDrips = new List<ParticleSystem>();
    Material[] oneArmClean;
    bool oneArmMirrored;
    Transform woundR, woundL;           // точки плеч однорукой модели (дети ключиц)
    GameObject stump;
    int partsLayer = -1;
    Rigidbody body;
    Vector3 lastL, lastR, velL, velR;
    Coroutine bloodyRoutine;

    // ------------------------------------------------------------------ жизненный цикл

    void Awake()
    {
        if (!locomotion) locomotion = GetComponent<GorillaLocomotion.Player>();
        body = GetComponent<Rigidbody>();
        if (!blood) blood = GetComponentInChildren<GoreBloodSystem>(true);
        partsLayer = LayerMask.NameToLayer(partsLayerName);
        if (partsLayer >= 0) Physics.IgnoreLayerCollision(gameObject.layer, partsLayer, true);
        else Debug.LogWarning($"[GorillaDismemberment] нет слоя {partsLayerName} — части будут толкать игрока");

        if (oneArmRenderers != null)
        {
            oneArmClean = new Material[oneArmRenderers.Length];
            for (int i = 0; i < oneArmRenderers.Length; i++) if (oneArmRenderers[i]) oneArmClean[i] = oneArmRenderers[i].sharedMaterial;
        }
        if (oneArmGorilla)
        {
            woundR = MakeWound(oneArmGorilla.LimbBone(false, 0), "Wound_R");
            woundL = MakeWound(oneArmGorilla.LimbBone(true, 0), "Wound_L");
            if (woundL && stumpMaterial)
            {
                stump = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                stump.name = "Stump";
                Destroy(stump.GetComponent<Collider>());
                stump.layer = woundL.gameObject.layer;
                stump.transform.SetParent(woundL, false);
                float s = Mathf.Max(1e-4f, Mathf.Abs(woundL.lossyScale.x));
                stump.transform.localScale = new Vector3(0.11f, 0.09f, 0.11f) / s;
                stump.GetComponent<Renderer>().sharedMaterial = stumpMaterial;
                stump.SetActive(false);
            }
        }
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
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        if (leftController) { velL = (leftController.position - lastL) / dt; lastL = leftController.position; }
        if (rightController) { velR = (rightController.position - lastR) / dt; lastR = rightController.position; }
    }

    Transform MakeWound(Transform upper, string woundName)
    {
        if (!upper || !upper.parent) return null;
        var go = new GameObject(woundName);
        go.layer = upper.gameObject.layer;
        go.transform.SetParent(upper.parent, false);
        go.transform.localPosition = upper.localPosition;
        return go.transform;
    }

    // ------------------------------------------------------------------ состояние аватара

    void ApplyAvatarState()
    {
        bool both = LeftArmAttached && RightArmAttached;
        bool none = !LeftArmAttached && !RightArmAttached;
        if (fullGorilla) fullGorilla.gameObject.SetActive(BodyIntact && both);
        if (oneArmGorilla) oneArmGorilla.gameObject.SetActive(BodyIntact && !both);
        if (!BodyIntact) return;

        if (both && fullGorilla)
        {
            fullGorilla.SetLimbTargets(true, locomotion ? locomotion.leftHandFollower : null, leftController);
            fullGorilla.SetLimbTargets(false, locomotion ? locomotion.rightHandFollower : null, rightController);
            fullGorilla.SetLimbSolved(true, true);
            fullGorilla.SetLimbSolved(false, true);
            return;
        }
        if (!oneArmGorilla) return;
        // у однорукой модели есть только рука модели L; без зеркала она слева от игрока, в зеркале — справа
        oneArmGorilla.mirrored = oneArmMirrored;
        bool remainingIsPlayerLeft = !oneArmMirrored;
        oneArmGorilla.SetLimbTargets(true,
            locomotion ? (remainingIsPlayerLeft ? locomotion.leftHandFollower : locomotion.rightHandFollower) : null,
            remainingIsPlayerLeft ? leftController : rightController);
        oneArmGorilla.SetLimbSolved(true, !none);
        oneArmGorilla.SetLimbCollapsed(true, none);
        oneArmGorilla.SetLimbSolved(false, false);
        if (stump) stump.SetActive(none);
    }

    void SetHand(bool isLeft, bool on)
    {
        if (locomotion)
        {
            locomotion.SetHandEnabled(isLeft, on);
            var follower = isLeft ? locomotion.leftHandFollower : locomotion.rightHandFollower;
            if (follower)
                foreach (var c in follower.GetComponents<Collider>()) c.enabled = on;
        }
        var g = isLeft ? leftGrabber : rightGrabber;
        if (g)
        {
            if (!on) g.Release();
            g.enabled = on;
        }
    }

    // ------------------------------------------------------------------ отрыв руки

    /// <summary>Оторвать руку игрока (isLeft — левую). Повторный вызов для уже оторванной руки ничего не делает.</summary>
    public void SeverArm(bool isLeft)
    {
        if (!BodyIntact) return;
        if (isLeft ? !LeftArmAttached : !RightArmAttached) return;
        bool first = LeftArmAttached && RightArmAttached;
        var cur = first ? fullGorilla : oneArmGorilla;
        if (!cur || !oneArmGorilla) return;

        // 1) поза отрываемой руки — с модели, которая видна сейчас
        bool modelLeft = first ? isLeft : true;
        Vector3[] pts = ArmPoints(cur, modelLeft);
        Vector3 chest = ChestPoint(cur);
        Vector3 vel = PlayerVelocity() + (isLeft ? velL : velR) * 0.6f;

        // 2) смена модели: первая рука — однорукая (зеркало для левой), вторая — схлопываем оставшуюся
        if (first) oneArmMirrored = isLeft;
        if (isLeft) LeftArmAttached = false; else RightArmAttached = false;
        ApplyAvatarState();
        oneArmGorilla.SnapBody();
        oneArmGorilla.UpdateRig();

        // 3) рука больше не отталкивается и не хватает
        SetHand(isLeft, false);

        // 4) рана на однорукой модели: первая рука — мясной срез (сторона R модели), вторая — сторона L
        Transform wound = first ? woundR : woundL;
        Vector3 woundPos = wound ? wound.position : pts[0];

        // 5) оторванная рука
        var arm = SpawnArm(pts, isLeft, vel, chest, cur.transform.forward);

        // 6) волокна, кровь, звук
        if (arm && wound) MakeTendons(wound, Vector3.zero, arm.RootSegment.transform, Vector3.zero);
        Vector3 outward = Vector3.ProjectOnPlane(woundPos - chest, Vector3.up);
        if (outward.sqrMagnitude < 1e-6f) outward = isLeft ? -transform.right : transform.right;
        Vector3 dir = (outward.normalized + Vector3.up * 0.55f + (pts[1] - pts[0]).normalized * 0.35f).normalized;
        if (blood)
        {
            blood.Burst(woundPos, dir, armBurstCount, follow: wound);
            if (wound) avatarDrips.Add(blood.StartDrip(wound, Vector3.zero, Random.Range(woundDripSeconds.x, woundDripSeconds.y), woundDripRate));
            if (arm) blood.StartDrip(arm.RootSegment.transform, Vector3.zero, Random.Range(2.5f, 4f), 3f);
        }
        if (bloodyRoutine != null) StopCoroutine(bloodyRoutine);
        bloodyRoutine = StartCoroutine(BloodyRoutine(first));
        PlayTear(woundPos);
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
        // «перед» меша руки смотрит туда же, куда смотрело тело
        arm.AlignTo(pts[0], pts[2] - pts[0], bodyForward);
        arm.PoseChain(pts);
        Vector3 outward = Vector3.ProjectOnPlane(pts[0] - chest, Vector3.up);
        Vector3 v = vel + outward.normalized * armFlingSpeed + Vector3.up * upBoost + Random.insideUnitSphere * 0.4f;
        arm.SetVelocity(v, Random.insideUnitSphere * spin);
        Register(arm.gameObject);
        return arm;
    }

    // ------------------------------------------------------------------ полный разрыв

    /// <summary>Разорвать тело: модель скрывается, разлетаются голова с позвоночником, нижний торс и оставшиеся руки.</summary>
    public void DismemberFullBody()
    {
        if (!BodyIntact) return;
        bool full = LeftArmAttached && RightArmAttached;
        var cur = full ? fullGorilla : oneArmGorilla;
        if (!cur) return;

        Vector3 chest = ChestPoint(cur);
        Vector3 hips = cur.hipsBone ? cur.hipsBone.position : chest + Vector3.down * 0.35f;
        Vector3 eye = cur.leftEye && cur.rightEye ? (cur.leftEye.position + cur.rightEye.position) * 0.5f
                    : cur.headBone ? cur.headBone.position : chest + Vector3.up * 0.3f;
        Vector3 face = cur.head ? Vector3.ProjectOnPlane(cur.head.forward, Vector3.up) : transform.forward;
        if (face.sqrMagnitude < 1e-4f) face = cur.transform.forward;
        float yaw = cur.transform.eulerAngles.y;
        Vector3 baseVel = PlayerVelocity();

        // руки, которые ещё на месте (у однорукой — рука модели L на нужной стороне)
        var arms = new List<(Vector3[] pts, bool isLeft)>();
        if (LeftArmAttached) arms.Add((ArmPoints(cur, full || !oneArmMirrored), true));
        if (RightArmAttached) arms.Add((ArmPoints(cur, full ? false : true), false));

        StopAvatarDrips();
        BodyIntact = false;
        LeftArmAttached = false;
        RightArmAttached = false;
        ApplyAvatarState();
        SetHand(true, false);
        SetHand(false, false);

        // голова с позвоночником: голова там, где была, позвоночник свисает вниз, лицо — по взгляду
        ProceduralLimbRagdoll head = null;
        if (severedHeadPrefab)
        {
            head = Instantiate(severedHeadPrefab);
            head.name = "Severed Head";
            head.buildOnStart = false;
            SetLayer(head.gameObject);
            head.Build();
            float headLen = head.SegmentLength(0) * Mathf.Abs(head.transform.lossyScale.x);
            head.AlignTo(eye + Vector3.up * headLen * 0.55f, Vector3.down, face);
            Blast(head.Segments, chest, baseVel, 1.2f);
            Register(head.gameObject);
        }

        // нижний торс: срезом вверх
        Rigidbody torso = null;
        Transform torsoTop = null;
        if (lowerTorsoPrefab)
        {
            torso = Instantiate(lowerTorsoPrefab, hips, Quaternion.Euler(0f, yaw, 0f));
            torso.name = "Severed Lower Torso";
            SetLayer(torso.gameObject);
            Blast(new[] { torso }, chest + Vector3.up * 0.15f, baseVel, 0.6f);
            Register(torso.gameObject);
            torsoTop = torso.transform.Find("WoundTop");
        }

        // руки
        foreach (var (pts, isLeft) in arms)
        {
            var arm = SpawnArm(pts, isLeft, baseVel, chest, face);
            if (!arm) continue;
            Blast(arm.Segments, chest, baseVel, 1f);
            if (head) MakeTendons(head.Segments[Mathf.Min(1, head.Segments.Length - 1)].transform, Vector3.zero, arm.RootSegment.transform, Vector3.zero);
        }

        // волокна между позвоночником и торсом
        if (head && torso)
        {
            var tip = head.TipSegment.transform;
            MakeTendons(tip, new Vector3(0f, 0f, head.SegmentLength(head.Segments.Length - 1)),
                torsoTop ? torsoTop : torso.transform, Vector3.zero);
        }

        // кровь: большой выброс из груди + капель с ран
        if (blood)
        {
            blood.Burst(chest, Vector3.up, bodyBurstCount, 2f, 5.5f, 70f, 4, 0.1f);
            if (head) blood.StartDrip(head.TipSegment.transform, new Vector3(0f, 0f, head.SegmentLength(head.Segments.Length - 1)), Random.Range(4f, 6f), 4f);
            if (torso) blood.StartDrip(torsoTop ? torsoTop : torso.transform, Vector3.zero, Random.Range(4f, 6f), 4f);
        }
        PlayTear(chest);
        PlayTear(eye);
        BodyDismembered?.Invoke();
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

    // ------------------------------------------------------------------ восстановление

    /// <summary>Вернуть игроку целое тело и обе руки. Оторванные части остаются лежать.</summary>
    public void RestorePlayer()
    {
        StopAvatarDrips();
        if (bloodyRoutine != null) { StopCoroutine(bloodyRoutine); bloodyRoutine = null; }
        LeftArmAttached = true;
        RightArmAttached = true;
        BodyIntact = true;
        oneArmMirrored = false;
        SetOneArmMaterial(null);
        if (oneArmGorilla) oneArmGorilla.SetLimbCollapsed(true, false);
        if (stump) stump.SetActive(false);
        ApplyAvatarState();
        SetHand(true, true);
        SetHand(false, true);
        if (fullGorilla) fullGorilla.SnapBody();
        Restored?.Invoke();
    }

    void StopAvatarDrips()
    {
        if (blood) foreach (var d in avatarDrips) blood.StopDrip(d);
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

    Vector3 PlayerVelocity() => body ? body.linearVelocity : Vector3.zero;

    void MakeTendons(Transform a, Vector3 aLocal, Transform b, Vector3 bLocal)
    {
        if (!tendonMaterial) return;
        int n = Random.Range(tendonCount.x, tendonCount.y + 1);
        StretchingTendons.Create(a, aLocal, b, bLocal, tendonMaterial, n, tendonSnapDistance, tendonSnapTime);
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
            if (old) Destroy(old);
        }
    }

    void PlayTear(Vector3 at)
    {
        if (tearSounds == null || tearSounds.Length == 0) return;
        var clip = tearSounds[Random.Range(0, tearSounds.Length)];
        if (clip) AudioSource.PlayClipAtPoint(clip, at, tearVolume);
    }

    /// <summary>Убрать все оторванные части (для тестов).</summary>
    public void ClearParts()
    {
        foreach (var p in parts) if (p) Destroy(p);
        parts.Clear();
    }
}
