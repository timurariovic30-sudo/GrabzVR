using UnityEngine;

/// <summary>
/// Маленький триггер на кончике указательного пальца гориллы (кость *_IndexDistalEnd).
/// Только он нажимает клавиши компьютера GRABZ OS — так нажатия точные, а ладонь соседние клавиши не задевает.
/// Считает скорость кончика пальца: клавиша засчитывает только движение «сверху вниз»,
/// а не скольжение пальца вбок, когда игрок просто идёт мимо и машет руками.
/// </summary>
[RequireComponent(typeof(SphereCollider), typeof(Rigidbody))]
public class ComputerKeyTrigger : MonoBehaviour
{
    public bool isLeft;

    /// <summary>Сглаженная скорость кончика пальца в мире, м/с.</summary>
    public Vector3 Velocity { get; private set; }
    /// <summary>Позиция кончика пальца в прошлом кадре (до текущего движения).</summary>
    public Vector3 PreviousPosition { get; private set; }

    Vector3 lastPos;
    bool hasLast;

    void OnEnable() { hasLast = false; Velocity = Vector3.zero; }

    void Sample(float dt)
    {
        var p = transform.position;
        if (!hasLast) { lastPos = p; PreviousPosition = p; hasLast = true; return; }
        if (dt > 1e-5f)
        {
            var v = (p - lastPos) / dt;
            Velocity = Vector3.Lerp(Velocity, v, 0.6f);
        }
        PreviousPosition = lastPos;
        lastPos = p;
    }

    // Руки двигаются в Update, поэтому скорость снимаем в LateUpdate, когда поза кадра уже готова.
    void LateUpdate() => Sample(Time.deltaTime);
}
