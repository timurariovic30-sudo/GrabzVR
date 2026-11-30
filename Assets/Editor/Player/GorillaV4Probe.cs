using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Зонд рук V4 в ИДУЩЕЙ игре (ничего не сохраняет): ждёт Play Mode, берёт активную гориллу (ПК или VR), снимает её
/// спереди и пишет данные локтей; потом по очереди пробует варианты (без скрутки предплечья, без поворота кисти,
/// локоть-подсказка назад/наружу) и снимает каждый — видно, что даёт кривизну. Всё возвращает как было.
/// Отчёт Logs/GorillaV4Probe.txt, снимки HubPreview/GorillaV4_probe_*.png. Повтор не даёт метка Logs/GorillaV4Probe.run1.done.
/// </summary>
[InitializeOnLoad]
static class GorillaV4Probe
{
    const string Done = "Logs/GorillaV4Probe.run1.done";
    static int frame = -1, variant;
    static GorillaFinalRig rig;
    static readonly StringBuilder log = new StringBuilder("[GorillaV4Probe]\n");
    static Vector3 offL, offR, hint0; static float twist0; static bool hinge0;

    static GorillaV4Probe() { if (!File.Exists(Done)) EditorApplication.update += Tick; }

    static Transform B(string n) => rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

    static void Tick()
    {
        if (!EditorApplication.isPlaying) { frame = -1; return; }
        if (frame < 0)
        {
            rig = Object.FindObjectsByType<GorillaFinalRig>(FindObjectsInactive.Exclude)
                .FirstOrDefault(r => r.isActiveAndEnabled && r.head && !r.GetComponentInParent<NetworkGorillaAvatar>());
            if (!rig) return;
            frame = 0; variant = 0;
            offL = rig.left.rotationOffset; offR = rig.right.rotationOffset; hint0 = rig.hingeElbowHint; twist0 = rig.forearmTwist; hinge0 = rig.hingeElbow;
            log.AppendLine($"rig {rig.name} ({rig.transform.root.name}) hinge {rig.hingeElbow} hasBend L {rig.left.hasBend} R {rig.right.hasBend} neutralFromBind {rig.neutralFromBind} " +
                           $"offset L {rig.left.rotationOffset} twist {rig.forearmTwist} hint {rig.hingeElbowHint} elbowHint {rig.elbowHint}");
        }
        frame++;
        if (frame % 15 != 0) return;
        string[] names = { "current", "no_twist", "no_offset", "hint_back", "old_solver" };
        if (variant < names.Length)
        {
            Measure(names[variant]);
            Shot(names[variant]);
            variant++;
            // следующий вариант (действует с этого кадра)
            rig.forearmTwist = twist0; rig.left.rotationOffset = offL; rig.right.rotationOffset = offR; rig.hingeElbowHint = hint0; rig.hingeElbow = hinge0;
            if (variant == 1) rig.forearmTwist = 0f;
            if (variant == 2) { rig.left.rotationOffset = Vector3.zero; rig.right.rotationOffset = Vector3.zero; }
            if (variant == 3) rig.hingeElbowHint = new Vector3(0f, 0f, -1f);
            if (variant == 4) rig.hingeElbow = false;
            return;
        }
        File.WriteAllText("Logs/GorillaV4Probe.txt", log.ToString());
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));
        EditorApplication.update -= Tick;
    }

    static void Measure(string name)
    {
        var a = rig.transform;
        foreach (var p in new[] { "Left_", "Right_" })
        {
            Vector3 sh = B(p + "UpperArm").position, el = B(p + "LowerArm").position, wr = B(p + "Hand").position;
            Vector3 line = (wr - sh).normalized;
            Vector3 off = Vector3.ProjectOnPlane(el - sh, line);
            log.AppendLine($"{name} {p}: shoulder {a.InverseTransformPoint(sh):F2} elbow {a.InverseTransformPoint(el):F2} wrist {a.InverseTransformPoint(wr):F2} " +
                           $"bend {Vector3.Angle(el - sh, wr - el):F0}° elbowDir {a.InverseTransformDirection(off.normalized):F2} reach {Vector3.Distance(sh, wr):F2}");
        }
    }

    static void Shot(string name)
    {
        var a = rig.transform;
        var go = new GameObject("ProbeCam"); var cam = go.AddComponent<Camera>();
        cam.fieldOfView = 45; cam.nearClipPlane = 0.02f;
        Vector3 c = a.position + Vector3.down * 0.45f;
        go.transform.position = c + a.forward * 1.6f + Vector3.up * 0.2f; go.transform.LookAt(c);
        var rt = new RenderTexture(700, 700, 24) { antiAliasing = 4 }; cam.targetTexture = rt;
        cam.Render(); cam.Render();
        RenderTexture.active = rt; var tex = new Texture2D(700, 700, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 700, 700), 0, 0); tex.Apply();
        File.WriteAllBytes($"HubPreview/GorillaV4_probe_{name}.png", tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null; Object.Destroy(rt); Object.Destroy(tex); Object.Destroy(go);
    }
}
