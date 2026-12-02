using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Отладочные клавиши расчленёнки в Play Mode: K — оторвать левую руку, L — правую, M — полный разрыв,
/// R — восстановить игрока. Внимание: в XR Device Simulator те же клавиши что-то делают и в нём
/// (K/L — стик «свободной» руки, M — Menu, R — режим мыши), поэтому поворот стиком в симуляторе выключен.
/// </summary>
public class GoreDebugKeys : MonoBehaviour
{
    [Tooltip("Чью расчленёнку дёргать. Пусто — первый GorillaDismemberment в сцене")]
    public GorillaDismemberment target;
    public Key severLeftKey = Key.K;
    public Key severRightKey = Key.L;
    public Key dismemberKey = Key.M;
    public Key restoreKey = Key.R;

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (!target) target = FindAnyObjectByType<GorillaDismemberment>();
        if (!target) return;
        if (kb[severLeftKey].wasPressedThisFrame) target.SeverArm(true);
        if (kb[severRightKey].wasPressedThisFrame) target.SeverArm(false);
        if (kb[dismemberKey].wasPressedThisFrame) target.DismemberFullBody();
        if (kb[restoreKey].wasPressedThisFrame) target.RestorePlayer();
    }
}
