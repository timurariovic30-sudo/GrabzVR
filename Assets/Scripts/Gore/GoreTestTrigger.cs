using UnityEngine;

/// <summary>
/// Тестовый куб-триггер расчленёнки: красный — отрывает руку (ту, что коснулась; если коснулись головой
/// или телом — ближайшую), синий — разрывает тело целиком. Срабатывает от коллайдеров игрока
/// (сферы-руки GorillaLocomotion, голова, тело), потом короткая пауза.
/// </summary>
[RequireComponent(typeof(Collider))]
public class GoreTestTrigger : MonoBehaviour
{
    public enum Action { SeverArm, DismemberFullBody }

    public Action action = Action.SeverArm;
    [Tooltip("Пауза между срабатываниями (с)")]
    public float cooldown = 1f;
    [Tooltip("Визуальный «пульс» куба при срабатывании")]
    public Transform pulseTarget;

    float readyAt;
    Vector3 baseScale;
    float pulse;

    void Awake()
    {
        GetComponent<Collider>().isTrigger = true;
        if (!pulseTarget) pulseTarget = transform;
        baseScale = pulseTarget.localScale;
    }

    void OnTriggerEnter(Collider other) => Fire(other);

    /// <summary>Сработать от коллайдера игрока (вызывает и автотест).</summary>
    public bool Fire(Collider other)
    {
        if (Time.time < readyAt || !other) return false;
        var gore = other.GetComponentInParent<GorillaDismemberment>();
        if (!gore || !gore.BodyIntact) return false;

        if (action == Action.DismemberFullBody)
        {
            gore.DismemberFullBody();
        }
        else
        {
            if (!gore.LeftArmAttached && !gore.RightArmAttached) return false;
            bool left = PickSide(gore, other);
            if (left ? !gore.LeftArmAttached : !gore.RightArmAttached) left = !left; // этой руки уже нет — рвём другую
            gore.SeverArm(left);
        }
        readyAt = Time.time + cooldown;
        pulse = 1f;
        return true;
    }

    bool PickSide(GorillaDismemberment gore, Collider other)
    {
        var loco = gore.locomotion;
        if (loco)
        {
            if (loco.leftHandFollower && other.transform == loco.leftHandFollower) return true;
            if (loco.rightHandFollower && other.transform == loco.rightHandFollower) return false;
            if (loco.leftHandFollower && loco.rightHandFollower)
                return (loco.leftHandFollower.position - transform.position).sqrMagnitude <
                       (loco.rightHandFollower.position - transform.position).sqrMagnitude;
        }
        return false;
    }

    void Update()
    {
        if (pulse <= 0f) return;
        pulse = Mathf.Max(0f, pulse - Time.deltaTime * 3f);
        pulseTarget.localScale = baseScale * (1f + 0.25f * Mathf.Sin(pulse * Mathf.PI));
    }
}
