using System.Collections;
using UnityEngine;

/// <summary>
/// Одна физическая клавиша ретро-компьютера GRABZ OS. Утапливается при касании VR-рукой
/// (сфера-рука с VRGrabber) или клике мышью, щёлкает и даёт короткую вибрацию в контроллер.
/// Триггер на слое Ignore Raycast — руки GorillaLocomotion сквозь него проходят.
/// </summary>
public class ComputerKey : MonoBehaviour, IPressable
{
    public string key = "A";
    public GrabzComputer computer;
    public Transform cap;
    public float pressDepth = 0.012f;

    Vector3 capRest;
    bool restSaved;

    [Header("Защита от случайных нажатий")]
    [Tooltip("Минимальная скорость пальца вниз (вдоль оси клавиши), м/с")]
    public float minDownSpeed = 0.12f;
    [Tooltip("Насколько движение должно быть направлено вниз: 0.5 ≈ отклонение не больше 60° от вертикали клавиши")]
    [Range(0f, 1f)] public float minDownRatio = 0.5f;
    [Tooltip("Палец до касания должен быть над верхом клавиши не ниже этого запаса, м (иначе это касание сбоку или снизу)")]
    public float topMargin = 0.015f;

    BoxCollider box;

    void Awake()
    {
        if (cap) { capRest = cap.localPosition; restSaved = true; }
        box = GetComponent<BoxCollider>();
    }

    void OnTriggerEnter(Collider other)
    {
        // нажимает только кончик указательного пальца (ComputerKeyTrigger), не вся ладонь, не тело и не голова
        var tip = other.GetComponent<ComputerKeyTrigger>();
        if (tip == null || computer == null) return;
        if (!IsIntentionalPress(tip)) return;
        if (computer.TryPressFromHand(this, tip.isLeft))
            GorillaHandFeedback.SendHaptic(tip.isLeft, 0.35f, 0.035f);
    }

    /// <summary>
    /// Нажатие засчитывается, только если палец пришёл сверху и двигается в клавишу (вниз по её оси),
    /// а не скользит вбок по клавиатуре и не задевает её снизу или сбоку.
    /// </summary>
    bool IsIntentionalPress(ComputerKeyTrigger tip)
    {
        Vector3 up = transform.up;
        Vector3 v = tip.Velocity;
        float down = Vector3.Dot(v, -up);
        if (down < minDownSpeed) return false;
        if (down < minDownRatio * v.magnitude) return false;

        // В прошлом кадре кончик пальца был над клавишей, а не рядом и не под ней
        Vector3 prevLocal = transform.InverseTransformPoint(tip.PreviousPosition);
        float top = box ? box.center.y + box.size.y * 0.5f : 0f;
        float scaleY = Mathf.Max(1e-4f, transform.lossyScale.y);
        if (prevLocal.y < top - topMargin / scaleY) return false;
        return true;
    }

    public bool Press() => computer != null && computer.TryPressFromHand(this, null);

    public void Animate()
    {
        if (!cap || !isActiveAndEnabled) return;
        if (!restSaved) { capRest = cap.localPosition; restSaved = true; }
        StopAllCoroutines();
        StartCoroutine(Anim());
    }

    IEnumerator Anim()
    {
        var down = capRest - Vector3.up * pressDepth;
        cap.localPosition = down;                 // мгновенно вниз — ощущается «щелчком»
        yield return new WaitForSeconds(0.08f);
        for (float t = 0; t < 1; t += Time.deltaTime / 0.08f) { cap.localPosition = Vector3.Lerp(down, capRest, t); yield return null; }
        cap.localPosition = capRest;
    }
}
