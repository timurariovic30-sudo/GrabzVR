using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Проверка локтей и кистей V4 без Play Mode: VR-горилла в превью-сцене, цели рук ставятся в позы с сильным сгибом
/// локтя, риг решается тем же кодом (GorillaFinalRig.UpdateRig), позы запекаются и снимаются спереди/сбоку/сверху.
/// Batchmode (без -nographics): -executeMethod GorillaV4ArmCheck.RunBatch → HubPreview/GorillaV4_arm_*.png, Logs/GorillaV4ArmCheck.txt
/// </summary>
public static class GorillaV4ArmCheck
{
    [MenuItem("Tools/Heist/Player/Gorilla V4 Arm Check")]
    public static void Menu() => Debug.Log(Run());

    public static void RunBatch()
    {
        string r; try { r = Run(); } catch (System.Exception e) { r = "EXCEPTION " + e; }
        File.WriteAllText("Logs/GorillaV4ArmCheck.txt", r); Debug.Log(r);
        EditorApplication.Exit(0);
    }

    public static string Run()
    {
        var sb = new StringBuilder("[GorillaV4ArmCheck]\n");
        Directory.CreateDirectory("HubPreview");
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var p = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/VRGorillaPlayer.prefab"), scene);
            p.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var c in p.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            var rig = p.GetComponentInChildren<GorillaFinalRig>(true);
            var bones = rig.GetComponentsInChildren<Transform>(true);
            Transform B(string n) => bones.First(t => t.name == n);
            // своя «камера-голова» и цели рук (не трогаем объекты игрока)
            GameObject Add(string n) { var g = new GameObject(n); SceneManager.MoveGameObjectToScene(g, scene); return g; }
            var head = Add("Head").transform; head.position = new Vector3(0, 1.5f, 0);
            var lt = Add("LT").transform; var rt = Add("RT").transform;
            rig.head = head;
            rig.left.target = lt; rig.left.rotationSource = lt; rig.right.target = rt; rig.right.rotationSource = rt;
            rig.smoothBodyYaw = false;
            var l1 = Add("Sun").AddComponent<Light>(); l1.type = LightType.Directional; l1.intensity = 1.2f; l1.transform.rotation = Quaternion.Euler(35, 150, 0);
            var l2 = Add("Fill").AddComponent<Light>(); l2.type = LightType.Directional; l2.intensity = 0.6f; l2.transform.rotation = Quaternion.Euler(20, -120, 0);
            var cam = Add("Cam").AddComponent<Camera>(); cam.scene = scene; cam.nearClipPlane = 0.01f; cam.fieldOfView = 40;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.62f, 0.7f, 0.82f);
            const int S = 600; var rtx = new RenderTexture(S, S, 24) { antiAliasing = 4 }; cam.targetTexture = rtx;
            var tex = new Texture2D(S, S, TextureFormat.RGB24, false);
            var smrs = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            // позы: смещение кисти от головы (x — наружу для левой, y, z — вперёд) и наклон «контроллера» вниз
            var poses = new (string name, Vector3 off, float pitch)[]
            {
                ("chest_close", new Vector3(0.12f, -0.38f, 0.22f), 20f),
                ("face", new Vector3(0.10f, -0.08f, 0.25f), -10f),
                ("side_bent", new Vector3(0.40f, -0.45f, 0.10f), 30f),
                ("low_front", new Vector3(0.25f, -0.80f, 0.35f), 60f),
                ("ground_push", new Vector3(0.30f, -1.10f, 0.25f), 80f),
                ("forward_far", new Vector3(0.22f, -0.30f, 0.60f), 0f),
            };
            foreach (var (name, off, pitch) in poses)
            {
                var rot = Quaternion.Euler(pitch, 0, 0);
                lt.SetPositionAndRotation(head.position + new Vector3(-off.x, off.y, off.z), rot);
                rt.SetPositionAndRotation(head.position + off, rot);
                rig.UpdateRig();
                foreach (var side in new[] { "Left_", "Right_" })
                {
                    Vector3 sh = B(side + "UpperArm").position, el = B(side + "LowerArm").position, wr = B(side + "Hand").position;
                    float bend = Vector3.Angle(el - sh, wr - el);
                    // куда смотрит локоть относительно линии плечо→кисть (в осях аватара)
                    Vector3 line = (wr - sh).normalized; Vector3 off2 = Vector3.ProjectOnPlane(el - sh, line).normalized;
                    sb.AppendLine($"  {name} {side}: elbow bend {bend:F0}°, elbow points {rig.transform.InverseTransformDirection(off2):F2}");
                }
                var baked = smrs.Select(s =>
                {
                    var m = new Mesh(); s.BakeMesh(m, true);
                    var g = new GameObject("baked"); g.transform.SetParent(s.transform, false);
                    g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterials = s.sharedMaterials;
                    s.enabled = false; return g;
                }).ToList();
                Vector3 c = head.position + new Vector3(0, -0.5f, 0.15f);
                foreach (var (v, from, fov) in new[] { ("front", c + new Vector3(0, 0.25f, 1.7f), 40f), ("side", c + new Vector3(1.7f, 0.2f, 0.2f), 40f), ("top", c + new Vector3(0.01f, 1.8f, 0.3f), 45f) })
                {
                    cam.fieldOfView = fov; cam.transform.position = from; cam.transform.LookAt(c);
                    cam.Render(); cam.Render();
                    RenderTexture.active = rtx; tex.ReadPixels(new Rect(0, 0, S, S), 0, 0); tex.Apply();
                    File.WriteAllBytes($"HubPreview/GorillaV4_arm_{name}_{v}.png", tex.EncodeToPNG());
                }
                foreach (var g in baked) Object.DestroyImmediate(g);
                foreach (var s in smrs) s.enabled = true;
            }
            RenderTexture.active = null; cam.targetTexture = null;
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
        return sb.ToString();
    }
}
