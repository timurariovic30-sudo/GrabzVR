using UnityEngine;

/// <summary>
/// Горилла для ПК-режима (DesktopTestPlayer): та же модель и риг, что у VR-игрока, но руки ведутся
/// не контроллерами, а «по-обезьяньи» сами: висят перед телом, покачиваются при ходьбе,
/// а правая тянется к предмету, который игрок несёт. Весь аватар на слое LocalHead —
/// своя камера ПК-игрока его не рисует (не мешает целиться), а зеркало видит.
/// </summary>
[DefaultExecutionOrder(900)] // раньше GorillaFinalRig (1000)
public class DesktopAvatarDriver : MonoBehaviour
{
    public GorillaFinalRig rig;
    public Transform playerRoot;
    public VRGrabber grabber;
    public Transform leftTarget, rightTarget;
    public Vector3 restOffset = new Vector3(0.32f, -0.78f, 0.28f);
    public float swing = 0.12f;

    Vector3 lastPos;
    float phase, speed;

    void OnEnable() { if (playerRoot) lastPos = playerRoot.position; }

    void LateUpdate()
    {
        if (!rig || !rig.head || !leftTarget || !rightTarget) return;
        // скорость ходьбы → размах рук
        if (playerRoot && Time.deltaTime > 0f)
        {
            Vector3 v = playerRoot.position - lastPos; v.y = 0f;
            speed = Mathf.Lerp(speed, v.magnitude / Time.deltaTime, 10f * Time.deltaTime);
            lastPos = playerRoot.position;
        }
        phase += Time.deltaTime * (2f + speed * 2.2f);
        float k = Mathf.Clamp01(speed / 4f) * swing;

        var cam = rig.head;
        var yaw = Quaternion.Euler(0f, cam.eulerAngles.y, 0f);
        Vector3 l = new Vector3(-restOffset.x, restOffset.y, restOffset.z + Mathf.Sin(phase) * k);
        Vector3 r = new Vector3(restOffset.x, restOffset.y, restOffset.z - Mathf.Sin(phase) * k);
        Vector3 lp = cam.position + yaw * l, rp = cam.position + yaw * r;
        if (restUnderShoulders && rig.left.upper && rig.right.upper)
        {
            // руки висят под плечами (длинные руки V4 иначе торчат наискосок в стороны)
            lp = Hang(rig.left, yaw, Mathf.Sin(phase) * k);
            rp = Hang(rig.right, yaw, -Mathf.Sin(phase) * k);
        }
        if (grabber && grabber.Held) rp = grabber.Held.transform.position;
        leftTarget.SetPositionAndRotation(lp, Relaxed(rig.left, lp, yaw));
        rightTarget.SetPositionAndRotation(rp, Relaxed(rig.right, rp, yaw));
        // GorillaFinalRig решит IK сам в своём LateUpdate (он выполняется позже)
    }

    [Tooltip("Кисти висят прямо под плечами на расстоянии длины руки (а не в точке restOffset от камеры)")]
    public bool restUnderShoulders = true;
    [Tooltip("Доля длины руки, на которой висит кисть (меньше 1 — локоть чуть согнут)")]
    [Range(0.7f, 1f)] public float hangReach = 0.93f;
    [Tooltip("Наклон висящей руки вперёд (градусы)")]
    public float hangForward = 18f;

    Vector3 Hang(GorillaFinalRig.Limb limb, Quaternion yaw, float swingZ)
    {
        float len = Vector3.Distance(limb.upper.position, limb.lower.position) + Vector3.Distance(limb.lower.position, limb.hand.position);
        Vector3 dir = yaw * (Quaternion.Euler(-hangForward, 0f, 0f) * Vector3.down);
        return limb.upper.position + dir * (len * hangReach + limb.palmOffset) + yaw * Vector3.forward * swingZ;
    }

    [Tooltip("Насколько кисть продолжает линию руки (1) или смотрит строго вперёд, как контроллер в VR (0)")]
    [Range(0f, 1f)] public float wristRelax = 0.8f;

    /// «Контроллер» без шлема: вдоль линии плечо → кисть (запястье прямое, кисть не загибается вверх),
    /// большой палец — вверх (после поворота рига ладонь смотрит вниз-назад, как у висящей руки).
    Quaternion Relaxed(GorillaFinalRig.Limb limb, Vector3 hand, Quaternion yaw)
    {
        if (limb == null || !limb.upper) return yaw;
        Vector3 along = hand - limb.upper.position;
        if (along.sqrMagnitude < 1e-6f) return yaw;
        Vector3 fwd = Vector3.Slerp(yaw * Vector3.forward, along.normalized, wristRelax);
        return Quaternion.LookRotation(fwd, Vector3.up);
    }
}
