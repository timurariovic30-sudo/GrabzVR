using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Место на живом теле (игрока или манекена), за которое можно схватиться рукой и оторвать: палец, рука,
/// голова, торс (торс — двумя руками). Вешается на кость аватара вместе с триггер-коллайдером на слое
/// GoreGrabPoint (создаёт GorillaDismemberment). Рука (GoreGrabber) держит точку, а когда натяжение —
/// расстояние от руки до точки — больше tearDistance, часть отрывается и остаётся в руке.
/// </summary>
public class GoreGrabPoint : MonoBehaviour
{
    public enum Part { Finger, Arm, Head, Torso }

    [Tooltip("Чьё это тело")]
    public GorillaDismemberment owner;
    public Part part;
    [Tooltip("Аватар (модель), на кости которого висит точка")]
    public GoreGorillaRig rig;
    [Tooltip("Рука МОДЕЛИ (L_*): при зеркале однорукой модели она справа от игрока")]
    public bool modelLeft;
    [Tooltip("Палец: 0 большой, 1 указательный, 2 средний, 3 безымянный, 4 мизинец")]
    public int finger;
    [Tooltip("На сколько метров рука должна оттянуть точку, чтобы оторвать часть")]
    public float tearDistance = 0.25f;

    /// <summary>Руки, которые сейчас держат точку (торс рвётся двумя).</summary>
    public readonly List<GoreGrabber> holders = new List<GoreGrabber>();

    /// <summary>Часть ещё на месте и её можно оторвать.</summary>
    public bool Available => owner && isActiveAndEnabled && owner.CanTear(this);

    /// <summary>Сторона ИГРОКА (или манекена), которой принадлежит палец или рука.</summary>
    public bool PlayerLeft => owner ? owner.PlayerSideOfModel(rig, modelLeft) : modelLeft;

    void OnDisable()
    {
        // точку спрятали (модель сменилась, часть оторвана) — руки её отпускают
        for (int i = holders.Count - 1; i >= 0; i--)
            if (holders[i]) holders[i].ReleasePoint(this);
        holders.Clear();
    }
}
