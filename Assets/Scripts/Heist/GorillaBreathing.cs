using UnityEngine;

/// <summary>
/// Лёгкое дыхание гориллы в покое: кость Breath (лист под Chest, на ней перед груди) чуть раздувается и
/// выдвигается вперёд по синусу. Остальные кости не трогает, поэтому руки и голова от дыхания не «плывут».
/// Когда горилла двигается быстро (бег, прыжки), дыхание чаще и глубже. Сеть не нужна — у каждого клиента своё.
/// </summary>
[DefaultExecutionOrder(1050)] // после GorillaFinalRig
public class GorillaBreathing : MonoBehaviour
{
    [Tooltip("Кость Breath")]
    public Transform breathBone;
    [Tooltip("Период вдоха-выдоха в покое (с)")]
    public float period = 3.6f;
    [Tooltip("Раздувание груди на вдохе (доля)")]
    public float amplitude = 0.035f;
    [Tooltip("Насколько грудь выдвигается вперёд на вдохе (м, в осях аватара)")]
    public float forward = 0.004f;
    [Tooltip("Скорость движения (м/с), при которой дыхание становится вдвое чаще и глубже")]
    public float exertionSpeed = 3f;

    Vector3 bindScale, bindPos;
    float phase, exertion;
    Vector3 lastPos;
    bool cached, hasLast;
    NetworkGorillaAvatar net;

    void Awake() { net = GetComponentInParent<NetworkGorillaAvatar>(true); Cache(); phase = Random.value * Mathf.PI * 2f; }

    void Cache()
    {
        if (cached || !breathBone) return;
        bindScale = breathBone.localScale; bindPos = breathBone.localPosition; cached = true;
    }

    void LateUpdate()
    {
        if (!breathBone || (net && net.IsHiddenSelf)) return;
        Cache();
        float dt = Time.deltaTime;
        if (dt > 0f)
        {
            Vector3 p = transform.position;
            if (hasLast)
            {
                float v = (p - lastPos).magnitude / dt;
                exertion = Mathf.Lerp(exertion, Mathf.Clamp01(v / Mathf.Max(0.1f, exertionSpeed)), 1f - Mathf.Exp(-1.5f * dt));
            }
            lastPos = p; hasLast = true;
        }
        phase += dt * Mathf.PI * 2f / Mathf.Max(0.5f, period) * (1f + exertion);
        Apply(Mathf.Sin(phase) * 0.5f + 0.5f, 1f + exertion);
    }

    /// Поза дыхания 0 (выдох) … 1 (вдох).
    public void Apply(float breath, float depth = 1f)
    {
        if (!breathBone) return;
        Cache();
        float k = breath * amplitude * depth;
        breathBone.localScale = bindScale * (1f + k);
        var parent = breathBone.parent;
        Vector3 fwdLocal = parent ? parent.InverseTransformDirection(transform.forward) : transform.forward;
        float s = parent ? parent.lossyScale.x : 1f;
        breathBone.localPosition = bindPos + fwdLocal * (forward * breath * depth / Mathf.Max(1e-4f, s));
    }
}
