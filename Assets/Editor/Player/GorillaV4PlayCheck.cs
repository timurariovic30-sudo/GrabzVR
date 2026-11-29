using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Проверка Gorilla_V4 в настоящем Play Mode (без шлема) в MainHub и HeistLevel_Test:
///  • ПК-режим (DesktopTestPlayer): модель V4, рот «болтает» (simulateTalking), снимок спереди; в MainHub игрок
///    ставится перед зеркалом — снимок отражения;
///  • VR-руки с клавиатуры (как F1, XR Device Simulator): риг V4 за камерой, кулак / указка, снимки;
///    в Банке рука берёт лут — пальцы обхватывают предмет (замер сгиба против кулака), снимок;
///  • все ошибки и исключения консоли за время проверки — в отчёт.
/// Отчёт: Logs/GorillaV4PlayCheck.txt, снимки HubPreview/GorillaV4_play_*.png. Меню: Tools/Heist/Player/Gorilla V4 Play Check.
/// Сцены проекта не сохраняет; настройки Enter Play Mode и «Play From Lobby» возвращает как были.
/// </summary>
[InitializeOnLoad]
public static class GorillaV4PlayCheck
{
    const string Key = "GorillaV4PlayCheck";
    static readonly string[] Scenes = { "Assets/Scenes/MainHub.unity", "Assets/Scenes/HeistLevel_Test.unity" };
    static int frame;
    static string sceneName;
    static readonly List<string> errors = new List<string>();
    static GorillaFinalRig deskRig, vrRig;
    static PlayerModeSwitcher switcher;
    static VRGrabber grabR;
    static LootItem loot;

    static GorillaV4PlayCheck()
    {
        if (!SessionState.GetBool(Key, false)) return;
        EditorApplication.playModeStateChanged += OnState;
    }

    [MenuItem("Tools/Heist/Player/Gorilla V4 Play Check")]
    public static void Start()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[GorillaV4PlayCheck] выйдите из Play Mode"); return; }
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) { Write("ERROR: есть несохранённая сцена — проверка не запущена"); return; }
        SessionState.SetBool(Key, true);
        SessionState.SetBool(Key + ".opts", EditorSettings.enterPlayModeOptionsEnabled);
        SessionState.SetInt(Key + ".optv", (int)EditorSettings.enterPlayModeOptions);
        SessionState.SetString(Key + ".start", EditorSceneManager.playModeStartScene ? AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) : "");
        SessionState.SetString(Key + ".restore", string.Join("|", EditorSceneManager.GetSceneManagerSetup().Select(s => s.path + "*" + (s.isLoaded ? 1 : 0) + "*" + (s.isActive ? 1 : 0))));
        SessionState.SetInt(Key + ".next", 0);
        SessionState.SetString(Key + ".log", "[GorillaV4PlayCheck]\n");
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorApplication.playModeStateChanged -= OnState;
        EditorApplication.playModeStateChanged += OnState;
        Next();
    }

    static void Log(string s) => SessionState.SetString(Key + ".log", SessionState.GetString(Key + ".log", "") + s + "\n");
    static void Write(string s) { Directory.CreateDirectory("Logs"); File.WriteAllText("Logs/GorillaV4PlayCheck.txt", s); Debug.Log(s); }

    static void Next()
    {
        int i = SessionState.GetInt(Key + ".next", 0);
        if (i >= Scenes.Length) { Finish(); return; }
        SessionState.SetInt(Key + ".next", i + 1);
        EditorSceneManager.OpenScene(Scenes[i], OpenSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;            // эту сцену, а не лобби
        EditorApplication.EnterPlaymode();
    }

    static void Finish()
    {
        EditorApplication.playModeStateChanged -= OnState;
        EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(Key + ".opts", false);
        EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(Key + ".optv", 0);
        string start = SessionState.GetString(Key + ".start", "");
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(start) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(start);
        var restore = SessionState.GetString(Key + ".restore", "").Split('|').Where(x => x.Length > 0).Select(x => x.Split('*'))
            .Select(p => new SceneSetup { path = p[0], isLoaded = p[1] == "1", isActive = p[2] == "1" }).ToArray();
        if (restore.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(restore);
        string log = SessionState.GetString(Key + ".log", "");
        SessionState.EraseBool(Key);
        Write(log + (log.Contains("FAIL") ? "RESULT: FAIL" : "RESULT: OK"));
    }

    static void OnState(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.EnteredPlayMode)
        {
            frame = 0; errors.Clear(); deskRig = vrRig = null; loot = null;
            sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
        }
        if (s == PlayModeStateChange.EnteredEditMode) Next();
    }

    static void OnLog(string msg, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            errors.Add($"{type}: {msg.Split('\n')[0]}" + (type == LogType.Exception && stack != null ? " @ " + stack.Split('\n').FirstOrDefault() : ""));
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        frame++;
        try { Step(); }
        catch (System.Exception e) { Log($"  FAIL {sceneName}: exception in check {e.GetType().Name}: {e.Message}"); Stop(); }
    }

    static void Stop()
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        var uniq = errors.GroupBy(e => e).Select(g => $"{g.Key}  ×{g.Count()}").ToList();
        Log($"  {sceneName}: console errors {errors.Count}" + (uniq.Count > 0 ? "\n    " + string.Join("\n    ", uniq.Take(15)) : ""));
        EditorApplication.ExitPlaymode();
    }

    static Transform Bone(GorillaFinalRig r, string n) => r.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

    static void Step()
    {
        switch (frame)
        {
            case 40:
                switcher = Object.FindAnyObjectByType<PlayerModeSwitcher>();
                if (!switcher) { Log($"  FAIL {sceneName}: no PlayerModeSwitcher"); Stop(); return; }
                switcher.Apply(PlayerModeSwitcher.Mode.Desktop);
                deskRig = switcher.desktopPlayer ? switcher.desktopPlayer.GetComponentInChildren<GorillaFinalRig>(true) : null;
                vrRig = switcher.vrPlayer ? switcher.vrPlayer.GetComponentInChildren<GorillaFinalRig>(true) : null;
                Log($"  {sceneName}: desktop rig {(deskRig ? "ok" : "MISSING")}, vr rig {(vrRig ? "ok" : "MISSING")}");
                break;
            case 80:
                CheckRig(deskRig, "desktop");
                if (deskRig && deskRig.GetComponent<GorillaVoiceMouth>()) deskRig.GetComponent<GorillaVoiceMouth>().simulateTalking = true;
                break;
            case 100:
                if (deskRig) Shot($"desktop_{sceneName}", deskRig.transform, 1.7f, -0.25f, 30f);
                if (deskRig && sceneName == "MainHub") StandBeforeMirror();
                break;
            case 150:
                if (sceneName == "MainHub") MirrorShot();
                break;
            case 170:
                switcher.Apply(PlayerModeSwitcher.Mode.VRSimulator);        // как F1: VR-руки с клавиатуры
                break;
            case 230:
                CheckRig(vrRig, "vr");
                if (vrRig && vrRig.GetComponent<GorillaVoiceMouth>()) vrRig.GetComponent<GorillaVoiceMouth>().simulateTalking = true;
                if (vrRig) Shot($"vr_{sceneName}", vrRig.transform, 1.5f, -0.25f, 32f);
                break;
            case 240:
                Fist();
                break;
            case 250:
                if (sceneName == "HeistLevel_Test") GrabLoot();
                break;
            case 300:
                if (sceneName == "HeistLevel_Test") CheckGrab();
                break;
            case 320:
                Stop();
                break;
        }
    }

    static void CheckRig(GorillaFinalRig r, string mode)
    {
        if (!r) { Log($"  FAIL {sceneName}/{mode}: rig missing"); return; }
        bool v4 = Bone(r, "Breath") && Bone(r, "Jaw");
        var mouth = r.GetComponent<GorillaVoiceMouth>(); var gaze = r.GetComponent<GorillaEyeGaze>();
        var emo = r.GetComponent<GorillaFaceEmotes>(); var br = r.GetComponent<GorillaBreathing>();
        int fingers = new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }.Count(f => Bone(r, "Left_" + f + "Proximal"));
        bool active = r.isActiveAndEnabled && r.head;
        Vector3 eye = (Bone(r, "Left_Eye").position + Bone(r, "Right_Eye").position) * 0.5f;
        float camErr = r.head ? Vector3.Distance(eye, r.head.position) : -1f;
        Log($"  {sceneName}/{mode}: V4 {(v4 ? "yes" : "NO — FAIL")}, rig active {active}, fingers per hand {fingers}, jaw {(mouth && mouth.jaw ? "ok" : "FAIL")}, " +
            $"eye bones {(gaze && gaze.rotateEyeBones ? "ok" : "FAIL")}, blink squash {(emo && emo.left.eyeBone ? "ok" : "FAIL")}, breathing {(br && br.breathBone ? "ok" : "FAIL")}, " +
            $"eyes↔camera {camErr * 100f:F1} cm, scale {r.transform.Find("Model")?.localScale.x:F3}");
        if (!v4 || fingers != 3) Log("  FAIL: not Gorilla_V4 / wrong finger count");
    }

    static void StandBeforeMirror()
    {
        var surf = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).FirstOrDefault(x => x.name == "MirrorSurface");
        if (!surf) { Log("  MainHub: mirror not found"); return; }
        var mirror = surf.transform.parent;
        var desk = switcher.desktopPlayer.transform;
        Vector3 p = mirror.position + mirror.forward * 1.5f;
        if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, ~LayerMask.GetMask("Player", "LocalHead", "Ignore Raycast"), QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
        else p.y = desk.position.y;
        var cc = desk.GetComponent<CharacterController>(); if (cc) cc.enabled = false;
        desk.SetPositionAndRotation(p, Quaternion.LookRotation(Vector3.ProjectOnPlane(-mirror.forward, Vector3.up)));
        if (cc) cc.enabled = true;
        var dtp = desk.GetComponent<DesktopTestPlayer>();
        if (dtp && dtp.cameraPivot) dtp.cameraPivot.localRotation = Quaternion.Euler(8f, 0, 0);
    }

    static void MirrorShot()
    {
        var surf = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).FirstOrDefault(x => x.name == "MirrorSurface");
        if (!surf || !deskRig || !deskRig.head) return;
        var mirror = surf.transform.parent;
        Vector3 from = deskRig.head.position + mirror.forward * 0.45f + Vector3.up * 0.12f + mirror.right * 0.15f;
        Capture("hub_mirror", from, surf.bounds.center + Vector3.down * 0.15f, 48f);
    }

    static void Fist()
    {
        if (!vrRig) return;
        var pose = switcher.vrPlayer.GetComponentInChildren<VRHandPoseController>(true);
        if (!pose) { Log("  FAIL: no VRHandPoseController on VR player"); return; }
        pose.SetPose(true, 1f, 1f); pose.SetPose(false, 1f, 0f);
        var lh = Bone(vrRig, "Left_Hand"); var rh = Bone(vrRig, "Right_Hand");
        Log($"  {sceneName}/vr: fist curl L index {Curl(vrRig, "Left_Index"):F0}° middle {Curl(vrRig, "Left_Middle"):F0}° thumb {Curl(vrRig, "Left_Thumb"):F0}°; point R index {Curl(vrRig, "Right_Index"):F0}° middle {Curl(vrRig, "Right_Middle"):F0}°");
        Vector3 mid = (lh.position + rh.position) * 0.5f;
        Capture($"vr_fists_{sceneName}", mid + vrRig.transform.forward * 0.7f + Vector3.up * 0.2f, mid, 40f);
    }

    /// Сгиб пальца: угол между основной фалангой и кистью относительно позы привязки ≈ сумма поворотов фаланг.
    static float Curl(GorillaFinalRig r, string finger)
    {
        float a = 0;
        foreach (var part in new[] { "Proximal", "Intermediate", "Distal" })
        {
            var b = Bone(r, finger + part); if (!b) continue;
            var c = b.childCount > 0 ? b.GetChild(0) : null; if (!c) continue;
            a += Vector3.Angle(b.position - b.parent.position, c.position - b.position);
        }
        return a;
    }

    static void GrabLoot()
    {
        grabR = switcher.vrPlayer.GetComponentsInChildren<VRGrabber>(true).FirstOrDefault(g => g.input == VRGrabber.GrabInput.RightHandTrigger);
        if (!grabR) { Log("  FAIL: no right-hand VRGrabber"); return; }
        loot = Object.FindObjectsByType<LootItem>(FindObjectsInactive.Exclude)
            .Where(l => l.CanBeGrabbed && !l.isHeavy && l.Body)
            .OrderBy(l => l.GetComponentsInChildren<Collider>().Sum(c => c.bounds.size.magnitude)).FirstOrDefault();
        if (!loot) { Log("  HeistLevel_Test: no grabbable loot found — grab test skipped"); return; }
        loot.Body.position = grabR.transform.position; loot.transform.position = grabR.transform.position;
        Physics.SyncTransforms();
        typeof(VRGrabber).GetMethod("TryGrab", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(grabR, null);
        Log($"  HeistLevel_Test/vr: grab {loot.name}: held {(grabR.Held ? "yes" : "NO")}");
    }

    static void CheckGrab()
    {
        if (!grabR || !loot || !grabR.Held || !vrRig) return;
        var pose = switcher.vrPlayer.GetComponentInChildren<VRHandPoseController>(true);
        float idx = Curl(vrRig, "Right_Index"), midc = Curl(vrRig, "Right_Middle");
        // для сравнения — полный кулак без предмета
        pose.wrapHeldItems = false; pose.SetPose(false, 1f, 1f);
        float fi = Curl(vrRig, "Right_Index"), fm = Curl(vrRig, "Right_Middle");
        pose.wrapHeldItems = true; pose.SetPose(false, 1f, 1f);
        Log($"  HeistLevel_Test/vr: wrap around {loot.name}: index {idx:F0}° (fist {fi:F0}°), middle {midc:F0}° (fist {fm:F0}°) — " +
            (idx < fi - 3f || midc < fm - 3f ? "fingers stop on the item" : "fingers close fully (item small or not touched)"));
        var rh = Bone(vrRig, "Right_Hand");
        Capture("vr_grab_loot", rh.position + vrRig.transform.forward * 0.45f + vrRig.transform.right * 0.2f + Vector3.up * 0.15f, rh.position, 40f);
        grabR.Release();
    }

    static void Shot(string name, Transform avatar, float dist, float down, float fov)
    {
        Vector3 c = avatar.position + Vector3.up * down;
        Capture(name, c + avatar.forward * dist + Vector3.up * 0.1f, c, fov);
    }

    static void Capture(string name, Vector3 from, Vector3 look, float fov)
    {
        var go = new GameObject("CheckCam"); var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.Skybox; cam.fieldOfView = fov; cam.nearClipPlane = 0.02f;
        go.transform.position = from; go.transform.LookAt(look);
        var rt = new RenderTexture(1000, 1000, 24) { antiAliasing = 4 }; cam.targetTexture = rt;
        cam.Render(); cam.Render();
        RenderTexture.active = rt; var tex = new Texture2D(1000, 1000, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1000, 1000), 0, 0); tex.Apply();
        Directory.CreateDirectory("HubPreview"); Directory.CreateDirectory("production/qa/evidence");
        var png = tex.EncodeToPNG();
        File.WriteAllBytes($"HubPreview/GorillaV4_play_{name}.png", png);
        File.WriteAllBytes($"production/qa/evidence/gorilla_v4_play_{name}.png", png);
        RenderTexture.active = null; cam.targetTexture = null;
        Object.Destroy(rt); Object.Destroy(tex); Object.Destroy(go);
        Log($"  shot HubPreview/GorillaV4_play_{name}.png");
    }
}
