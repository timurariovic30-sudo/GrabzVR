using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Диагностика Gorilla_V4 в Play Mode (MainHub, ПК-горилла): что видит игрок, без шлема.
///  • рот: уровень микрофона (Photon Voice Recorder), раскрытие рта в покое;
///  • лицо: крупный план в покое (рот управляется голосом) и с принудительно закрытым ртом;
///  • руки: цели рук ставятся как при естественном хвате контроллеров (перед грудью, внизу, вверху, «опора на руки»),
///    снимки спереди/сбоку/сверху и замер: куда смотрят пальцы и большой палец, где локоть.
/// Отчёт Logs/GorillaV4Diag.txt, снимки HubPreview/GorillaV4_diag_*.png. Меню: Tools/Heist/Player/Gorilla V4 Diagnostics.
/// </summary>
[InitializeOnLoad]
public static class GorillaV4Diag
{
    const string Key = "GorillaV4Diag";
    static int frame;
    static readonly StringBuilder log = new StringBuilder();
    static GorillaFinalRig rig;
    static DesktopAvatarDriver driver;
    static GorillaVoiceMouth mouth;

    static GorillaV4Diag()
    {
        if (!SessionState.GetBool(Key, false)) return;
        EditorApplication.playModeStateChanged += OnState;
    }

    [MenuItem("Tools/Heist/Player/Gorilla V4 Diagnostics")]
    public static void Start()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) { File.WriteAllText("Logs/GorillaV4Diag.txt", "ERROR: unsaved scene"); return; }
        SessionState.SetBool(Key, true);
        SessionState.SetBool(Key + ".opts", EditorSettings.enterPlayModeOptionsEnabled);
        SessionState.SetInt(Key + ".optv", (int)EditorSettings.enterPlayModeOptions);
        SessionState.SetString(Key + ".start", EditorSceneManager.playModeStartScene ? AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) : "");
        SessionState.SetString(Key + ".restore", string.Join("|", EditorSceneManager.GetSceneManagerSetup().Select(s => s.path + "*" + (s.isLoaded ? 1 : 0) + "*" + (s.isActive ? 1 : 0))));
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorApplication.playModeStateChanged -= OnState;
        EditorApplication.playModeStateChanged += OnState;
        EditorSceneManager.OpenScene("Assets/Scenes/MainHub.unity", OpenSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        log.Clear().AppendLine("[GorillaV4Diag]");
        EditorApplication.EnterPlaymode();
    }

    static void OnState(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.EnteredPlayMode) { frame = 0; EditorApplication.update += Tick; }
        if (s == PlayModeStateChange.EnteredEditMode)
        {
            EditorApplication.playModeStateChanged -= OnState;
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(Key + ".opts", false);
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(Key + ".optv", 0);
            string start = SessionState.GetString(Key + ".start", "");
            EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(start) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(start);
            var restore = SessionState.GetString(Key + ".restore", "").Split('|').Where(x => x.Length > 0).Select(x => x.Split('*'))
                .Select(p => new SceneSetup { path = p[0], isLoaded = p[1] == "1", isActive = p[2] == "1" }).ToArray();
            if (restore.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(restore);
            SessionState.EraseBool(Key);
            File.WriteAllText("Logs/GorillaV4Diag.txt", log.ToString());
        }
    }

    static Transform B(string n) => rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        frame++;
        try { Step(); }
        catch (System.Exception e) { log.AppendLine("EXCEPTION " + e); EditorApplication.update -= Tick; EditorApplication.ExitPlaymode(); }
    }

    static void Step()
    {
        if (frame == 40)
        {
            var sw = Object.FindAnyObjectByType<PlayerModeSwitcher>();
            sw.Apply(PlayerModeSwitcher.Mode.Desktop);
            rig = sw.desktopPlayer.GetComponentInChildren<GorillaFinalRig>(true);
            driver = sw.desktopPlayer.GetComponentInChildren<DesktopAvatarDriver>(true);
            mouth = rig.GetComponent<GorillaVoiceMouth>();
            log.AppendLine($"rig {rig.name}, driver {(driver ? "yes" : "no")}, mouth jaw {(mouth && mouth.jaw ? mouth.jaw.name : "-")} axis {mouth?.jawAxis:F3} angle {mouth?.jawOpenAngle}");
            log.AppendLine($"mouth gain {mouth.gain} extra {mouth.extraGain} floor {mouth.noiseFloor} curve {mouth.openCurve} peakMix {mouth.peakMix}");
        }
        if (frame > 40 && frame <= 240 && frame % 20 == 0)
        {
            var rec = FusionNetworkManager.Instance ? FusionNetworkManager.Instance.VoiceRecorder : null;
            string mic = rec ? $"transmit {rec.TransmitEnabled} sending {rec.IsCurrentlyTransmitting} avg {(rec.LevelMeter != null ? rec.LevelMeter.CurrentAvgAmp : -1):F4} peak {(rec.LevelMeter != null ? rec.LevelMeter.CurrentPeakAmp : -1):F4}" : "no recorder";
            log.AppendLine($"f{frame}: mic {mic}; mouth open {mouth.Openness:F2}; jaw local {mouth.jaw.localEulerAngles:F1}");
        }
        if (frame == 250) Shot("face_rest", 0.55f, 0f, -0.05f, 24f);
        if (frame == 251)
        {
            mouth.enabled = false; mouth.PreviewOpen(0f);
            var gaze = rig.GetComponent<GorillaEyeGaze>(); if (gaze) gaze.enabled = false;
            var emo = rig.GetComponent<GorillaFaceEmotes>(); if (emo) { emo.enabled = false; emo.PreviewPose(FaceEmote.Normal); }
            if (gaze) gaze.PreviewLook(Vector3.forward, 0f);
        }
        if (frame == 253) Shot("face_closed", 0.55f, 0f, -0.05f, 24f);
        // руки: позы как при естественном хвате контроллеров (в осях взгляда: x вправо, y вверх, z вперёд)
        Pose(260, "hold_chest", new Vector3(0.20f, -0.42f, 0.38f), 0f);
        Pose(280, "hold_low", new Vector3(0.28f, -0.75f, 0.20f), 35f);
        Pose(300, "reach_up", new Vector3(0.22f, 0.02f, 0.45f), -20f);
        Pose(320, "push_ground", new Vector3(0.30f, -1.05f, 0.35f), 70f);
        // зеркало лобби: игрок перед зеркалом, руки снова «сами», снимок отражения сбоку (своя голова не загораживает)
        if (frame == 340)
        {
            if (driver) driver.enabled = true;
            var gaze = rig.GetComponent<GorillaEyeGaze>(); if (gaze) gaze.enabled = true;
            var emo = rig.GetComponent<GorillaFaceEmotes>(); if (emo) emo.enabled = true;
            mouth.enabled = true;
            StandBeforeMirror();
        }
        if (frame == 400) MirrorShot("mirror_rest");
        if (frame == 401) mouth.simulateTalking = true;
        if (frame == 420) MirrorShot("mirror_talk_a");
        if (frame == 427) MirrorShot("mirror_talk_b");
        if (frame == 440) { EditorApplication.update -= Tick; EditorApplication.ExitPlaymode(); }
    }

    static Renderer Mirror() => Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).FirstOrDefault(x => x.name == "MirrorSurface");

    static void StandBeforeMirror()
    {
        var surf = Mirror();
        if (!surf) { log.AppendLine("mirror not found"); return; }
        var mirror = surf.transform.parent;
        var desk = Object.FindAnyObjectByType<PlayerModeSwitcher>().desktopPlayer.transform;
        Vector3 p = mirror.position + mirror.forward * 1.4f;
        if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, ~LayerMask.GetMask("Player", "LocalHead", "Ignore Raycast"), QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
        else p.y = desk.position.y;
        var cc = desk.GetComponent<CharacterController>(); if (cc) cc.enabled = false;
        desk.SetPositionAndRotation(p, Quaternion.LookRotation(Vector3.ProjectOnPlane(-mirror.forward, Vector3.up)));
        if (cc) cc.enabled = true;
        var dtp = desk.GetComponent<DesktopTestPlayer>();
        if (dtp && dtp.cameraPivot) dtp.cameraPivot.localRotation = Quaternion.Euler(10f, 0, 0);
    }

    static void MirrorShot(string name)
    {
        var surf = Mirror(); if (!surf) return;
        var mirror = surf.transform.parent;
        // камера сбоку от игрока, смотрит в зеркало на отражение его лица и рук
        Vector3 from = rig.head.position + mirror.right * 0.55f + mirror.forward * 0.35f + Vector3.up * 0.05f;
        Vector3 refl = surf.bounds.center; refl.y = rig.head.position.y - 0.25f;
        Capture(name, from, refl, 34f);
        log.AppendLine($"{name}: mouth open {mouth.Openness:F2}, noise est {mouth.NoiseEstimate:F4}");
    }

    /// Поставить цели рук (зеркально), через 3 кадра снять и замерить. pitch — наклон контроллера вниз (градусы).
    static void Pose(int at, string name, Vector3 offset, float pitch)
    {
        if (frame == at)
        {
            if (driver) driver.enabled = false;
            var cam = rig.head;
            var yaw = Quaternion.Euler(0f, cam.eulerAngles.y, 0f);
            var rot = yaw * Quaternion.Euler(pitch, 0f, 0f);
            rig.left.target.SetPositionAndRotation(cam.position + yaw * new Vector3(-offset.x, offset.y, offset.z), rot);
            rig.right.target.SetPositionAndRotation(cam.position + yaw * offset, rot);
            if (rig.left.rotationSource && rig.left.rotationSource != rig.left.target) rig.left.rotationSource.rotation = rot;
            if (rig.right.rotationSource && rig.right.rotationSource != rig.right.target) rig.right.rotationSource.rotation = rot;
        }
        if (frame == at + 3)
        {
            var a = rig.transform;
            string Dir(Vector3 v) { v = a.InverseTransformDirection(v).normalized; return $"({v.x:+0.00;-0.00},{v.y:+0.00;-0.00},{v.z:+0.00;-0.00})"; }
            foreach (var p in new[] { "Left_", "Right_" })
            {
                var hand = B(p + "Hand"); var mid = B(p + "MiddleProximal"); var th = B(p + "ThumbProximal");
                var el = B(p + "LowerArm"); var sh = B(p + "UpperArm");
                Vector3 f = mid.position - hand.position, t = Vector3.ProjectOnPlane(th.position - hand.position, f);
                Vector3 tgt = p == "Left_" ? rig.left.target.position : rig.right.target.position;
                log.AppendLine($"{name} {p}: fingers {Dir(f)} thumb {Dir(t)} elbow(local) {a.InverseTransformPoint(el.position):F2} shoulder {a.InverseTransformPoint(sh.position):F2} " +
                               $"palm→target {Vector3.Distance(Vector3.Lerp(hand.position, mid.position, 0.55f), tgt) * 100f:F1} cm");
            }
            var c = a.position + Vector3.down * 0.45f;
            Capture($"{name}_front", c + a.forward * 1.6f + Vector3.up * 0.25f, c + a.forward * 0.2f, 40f);
            Capture($"{name}_side", c + a.right * 1.6f + a.forward * 0.3f + Vector3.up * 0.1f, c + a.forward * 0.25f, 40f);
            Capture($"{name}_top", c + Vector3.up * 1.7f + a.forward * 0.35f, c + a.forward * 0.3f, 45f);
        }
    }

    static void Shot(string name, float dist, float right, float down, float fov)
    {
        var a = rig.transform;
        Vector3 eye = (B("Left_Eye").position + B("Right_Eye").position) * 0.5f;
        Capture(name, eye + a.forward * dist + a.right * right, eye + Vector3.up * down, fov);
    }

    static void Capture(string name, Vector3 from, Vector3 look, float fov)
    {
        var go = new GameObject("DiagCam"); var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.Skybox; cam.fieldOfView = fov; cam.nearClipPlane = 0.02f;
        go.transform.position = from; go.transform.LookAt(look);
        var rt = new RenderTexture(800, 800, 24) { antiAliasing = 4 }; cam.targetTexture = rt;
        cam.Render(); cam.Render();
        RenderTexture.active = rt; var tex = new Texture2D(800, 800, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 800, 800), 0, 0); tex.Apply();
        Directory.CreateDirectory("HubPreview");
        File.WriteAllBytes($"HubPreview/GorillaV4_diag_{name}.png", tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null;
        Object.Destroy(rt); Object.Destroy(tex); Object.Destroy(go);
    }
}
