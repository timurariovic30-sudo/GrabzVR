using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Проверка расчленёнки в настоящем Play Mode (без шлема, XR Device Simulator) на GoreTestScene:
/// K (левая рука) → нити и кровь → L (вторая рука, культя) → R → L (правая, модель без зеркала) → M (разрыв) → R → хват части.
/// На каждом шаге — состояние (модель, зеркало, руки GorillaLocomotion, хват, части, пятна, нити, точность рига)
/// и снимки спектатор-камерой, из глаз игрока и из зеркала. Все ошибки консоли за проверку — в отчёт.
/// Отчёт: Logs/GorePlayCheck.txt, снимки: production/qa/evidence/gore/*.png. Меню: Tools/Gore/Play Check (screenshots).
/// Настройки Enter Play Mode возвращает как были; сцены не сохраняет.
/// </summary>
[InitializeOnLoad]
public static class GorePlayCheck
{
    const string Key = "GorePlayCheck";
    const string Evidence = "production/qa/evidence/gore";
    enum View { Front, Side, LeftSide, ThreeQuarter, Floor, FirstPerson, Mirror }

    static readonly List<string> errors = new List<string>();
    static readonly StringBuilder trace = new StringBuilder();
    static int step;
    static float mark, lastTrace;
    static GorillaDismemberment dis;
    static Camera spec;
    static RenderTexture rt;
    static Texture2D tex;

    static GorePlayCheck()
    {
        if (SessionState.GetBool(Key, false)) EditorApplication.playModeStateChanged += OnState;
    }

    /// <summary>Запустить проверку (из меню или GoreAutomation).</summary>
    [MenuItem("Tools/Gore/Play Check (screenshots)")]
    public static void Start()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Write("ERROR: сначала выйдите из Play Mode"); return; }
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) { Write("ERROR: есть несохранённая сцена — проверка не запущена"); return; }
        if (!File.Exists(GoreSceneBuilder.ScenePath)) { Write("ERROR: нет GoreTestScene — сначала Tools/Gore/Build Gore Test"); return; }
        SessionState.SetBool(Key, true);
        SessionState.SetBool(Key + ".opts", EditorSettings.enterPlayModeOptionsEnabled);
        SessionState.SetInt(Key + ".optv", (int)EditorSettings.enterPlayModeOptions);
        SessionState.SetString(Key + ".log", $"[GorePlayCheck] {System.DateTime.Now:yyyy-MM-dd HH:mm}\n");
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
        EditorSceneManager.OpenScene(GoreSceneBuilder.ScenePath, OpenSceneMode.Single);
        EditorSceneManager.playModeStartScene = null;
        EditorApplication.playModeStateChanged -= OnState;
        EditorApplication.playModeStateChanged += OnState;
        EditorApplication.EnterPlaymode();
    }

    static void Log(string s) => SessionState.SetString(Key + ".log", SessionState.GetString(Key + ".log", "") + s + "\n");

    static void Write(string s)
    {
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/GorePlayCheck.txt", s);
        Debug.Log(s);
    }

    static void OnState(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.EnteredPlayMode)
        {
            step = 0;
            errors.Clear();
            trace.Clear();
            lastTrace = 0f;
            dis = null;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += Tick;
        }
        else if (s == PlayModeStateChange.EnteredEditMode) Finish();
    }

    static void OnLog(string msg, string stack, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            errors.Add($"{type}: {msg.Split('\n')[0]}" + (type == LogType.Exception && stack != null ? " @ " + stack.Split('\n').FirstOrDefault() : ""));
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        try { Trace(Time.time); Step(Time.time); }
        catch (System.Exception e) { Log($"FAIL: исключение в проверке {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); Stop(); }
    }

    /// Высоты игрока каждые 0.05 с вокруг первого отрыва: что именно двигается — корень, камера или капсула тела.
    static void Trace(float t)
    {
        if (t < 1.2f || t > 3.4f || t - lastTrace < 0.05f) return;
        if (!dis) dis = Object.FindAnyObjectByType<GorillaDismemberment>();
        if (!dis) return;
        lastTrace = t;
        var loco = dis.locomotion;
        var root = loco.transform;
        var cam = loco.headCollider.transform;
        var rb = root.GetComponent<Rigidbody>();
        trace.AppendLine($"    t={t:F2} корень.y={root.position.y:F3} камера.y={cam.position.y:F3} (лок.{cam.localPosition.y:F3}, offset {cam.parent.localPosition.y:F3}) " +
                         $"капсула.y={loco.bodyCollider.transform.position.y:F3} вкл={(loco.bodyCollider.enabled ? 1 : 0)} " +
                         $"rb.vy={(rb ? rb.linearVelocity.y : 0f):F2} касание L={(loco.wasLeftHandTouching ? 1 : 0)} R={(loco.wasRightHandTouching ? 1 : 0)}");
    }

    static void Step(float t)
    {
        switch (step)
        {
            case 0:
                if (t < 1.5f) return;
                dis = Object.FindAnyObjectByType<GorillaDismemberment>();
                if (!dis) { Log("FAIL: в сцене нет активного GorillaDismemberment (VRGorillaPlayer не включился?)"); Stop(); return; }
                var sw = Object.FindAnyObjectByType<PlayerModeSwitcher>();
                Log($"  режим игрока: {(sw ? sw.Current.ToString() : "нет PlayerModeSwitcher")}");
                Log(State("старт"));
                Shot("01_start_front", View.Front);
                step++; break;
            case 1:
                if (t < 1.6f) return;
                Shot("01_start_fp", View.FirstPerson); Shot("01_start_mirror", View.Mirror);
                step++; break;
            case 2:
                if (t < 1.9f) return;
                dis.SeverArm(true); mark = t; Log(State("K — оторвать левую"));
                step++; break;
            case 3:
                if (t < mark + 0.12f) return;
                Log("  через 0.12 с: " + Tendons());
                Shot("02_left_tendons", View.LeftSide);
                step++; break;
            case 4:
                if (t < mark + 1.8f) return;
                Log("  трасса высот:\n" + trace.ToString().TrimEnd());
                Log(State("левая +1.8 с") + "; " + Tendons());
                Shot("03_left_front", View.Front); Shot("03_left_mirror", View.Mirror); Shot("03_left_floor", View.Floor); Shot("03_left_fp", View.FirstPerson);
                step++; break;
            case 5:
                dis.SeverArm(false); mark = t; Log(State("L — оторвать вторую (правую)"));
                step++; break;
            case 6:
                if (t < mark + 1.2f) return;
                Log(State("обе руки +1.2 с"));
                Shot("04_both_front", View.Front); Shot("04_both_mirror", View.Mirror);
                step++; break;
            case 7:
                dis.RestorePlayer(); mark = t; Log(State("R — восстановить"));
                step++; break;
            case 8:
                if (t < mark + 0.5f) return;
                Shot("05_restored_front", View.Front);
                step++; break;
            case 9:
                dis.SeverArm(false); mark = t; Log(State("L — оторвать правую (без зеркала)"));
                step++; break;
            case 10:
                if (t < mark + 0.12f) return;
                Log("  через 0.12 с: " + Tendons());
                Shot("06_right_tendons", View.Side);
                step++; break;
            case 11:
                if (t < mark + 1.2f) return;
                Log(State("правая +1.2 с"));
                Shot("06_right_front", View.Front); Shot("06_right_mirror", View.Mirror);
                step++; break;
            case 12:
                dis.DismemberFullBody(); mark = t; Log(State("M — полный разрыв"));
                step++; break;
            case 13:
                if (t < mark + 0.15f) return;
                Log("  через 0.15 с: " + Tendons());
                Shot("07_dismember_burst", View.ThreeQuarter);
                step++; break;
            case 14:
                if (t < mark + 2.2f) return;
                Log(State("разрыв +2.2 с") + "; " + Tendons());
                Shot("08_dismember_after", View.ThreeQuarter); Shot("08_dismember_floor", View.Floor); Shot("08_dismember_mirror", View.Mirror);
                step++; break;
            case 15:
                dis.RestorePlayer(); mark = t; Log(State("R — восстановить"));
                step++; break;
            case 16:
                if (t < mark + 0.5f) return;
                GrabTest(); mark = t;
                step++; break;
            case 17:
                if (t < mark + 0.6f) return;
                GrabCheck();
                Shot("09_grab", View.Side);
                mark = t;
                step++; break;
            case 18:
                if (t < mark + 0.4f) return;
                Log(State("конец"));
                Stop();
                step++; break;
        }
    }

    // ------------------------------------------------------------------ состояние

    static string State(string label)
    {
        var sb = new StringBuilder($"  [{Time.time:F1} с] {label}: тело={(dis.BodyIntact ? 1 : 0)} L={(dis.LeftArmAttached ? 1 : 0)} R={(dis.RightArmAttached ? 1 : 0)}");
        var full = dis.fullGorilla; var one = dis.oneArmGorilla;
        string oneState = one && one.gameObject.activeInHierarchy ? (one.mirrored ? "вкл (Scale X -1)" : "вкл") : "выкл";
        sb.Append($"; FullGorilla {(full && full.gameObject.activeInHierarchy ? "вкл" : "выкл")}, OneArm {oneState}");
        if (one && one.gameObject.activeInHierarchy)
        {
            sb.Append($" scaleX={one.transform.localScale.x:F2}");
            var r = dis.oneArmRenderers != null && dis.oneArmRenderers.Length > 0 ? dis.oneArmRenderers[0] : null;
            if (r) sb.Append($", материал {r.sharedMaterial.name}");
        }
        var loco = dis.locomotion;
        sb.Append($"; камера y={loco.headCollider.transform.position.y:F2}");
        sb.Append($"; GorillaLocomotion руки L={(loco.leftHandEnabled ? 1 : 0)} R={(loco.rightHandEnabled ? 1 : 0)}");
        sb.Append($"; хват L={(dis.leftGrabber && dis.leftGrabber.enabled ? 1 : 0)} R={(dis.rightGrabber && dis.rightGrabber.enabled ? 1 : 0)}");
        sb.Append($"; частей {dis.SpawnedPartCount}, пятен {(dis.blood ? dis.blood.ActiveDecalCount : -1)}");
        var rig = full && full.gameObject.activeInHierarchy ? full : one && one.gameObject.activeInHierarchy ? one : null;
        if (rig)
        {
            var cam = rig.head;
            if (rig.leftEye && rig.rightEye && cam)
                sb.Append($"; глаза↔камера {Vector3.Distance((rig.leftEye.position + rig.rightEye.position) * 0.5f, cam.position):F3} м");
            foreach (var (l, n) in new[] { (rig.left, "L"), (rig.right, "R") })
                if (l.solve && !l.collapsed && l.target && l.hand)
                    sb.Append($"; кисть {n}↔цель {Vector3.Distance(l.hand.position, l.target.position):F2} м");
        }
        return sb.ToString();
    }

    static string Tendons()
    {
        var all = Object.FindObjectsByType<StretchingTendons>();
        int lines = all.Sum(t => t.GetComponentsInChildren<LineRenderer>().Count(l => l.enabled));
        return $"пучков нитей {all.Length}, видимых линий {lines}";
    }

    static void GrabTest()
    {
        var hand = dis.locomotion.leftHandFollower;
        var part = Object.FindObjectsByType<GoreGrabbable>()
            .OrderBy(p => (p.transform.position - hand.position).sqrMagnitude).FirstOrDefault();
        var rb = part ? part.GetComponentsInChildren<Rigidbody>().FirstOrDefault() : null;
        if (!rb) { Log("  FAIL хват: нет оторванных частей"); return; }
        // подносим часть к левой руке и жмём «курок» программно
        rb.transform.position = hand.position + Vector3.up * 0.03f;
        rb.position = rb.transform.position;
        rb.linearVelocity = Vector3.zero;
        Physics.SyncTransforms();
        bool ok = dis.leftGrabber && dis.leftGrabber.TryGrab();
        Log(ok ? $"  хват: левая рука взяла «{part.name}» за {rb.name}" : "  FAIL хват: TryGrab ничего не нашёл");
    }

    static void GrabCheck()
    {
        var g = dis.leftGrabber;
        if (g && g.Held)
        {
            float d = Vector3.Distance(g.HeldBody.position, g.transform.position);
            Log($"  через 0.6 с часть в руке, до руки {d:F2} м{(d > 0.3f ? " — FAIL: отстаёт" : "")}");
            g.Release(true);
            Log("  отпустил (бросок)");
        }
        else Log("  FAIL: в руке ничего нет");
    }

    // ------------------------------------------------------------------ снимки

    static void Shot(string name, View v)
    {
        const int S = 900;
        if (!rt) rt = new RenderTexture(S, S, 24) { antiAliasing = 4 };
        if (!tex) tex = new Texture2D(S, S, TextureFormat.RGB24, false);
        Transform head = dis.locomotion.headCollider.transform;
        Vector3 P = head.position;
        Vector3 F = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        F = F.sqrMagnitude > 1e-4f ? F.normalized : Vector3.forward;
        Vector3 R = Vector3.Cross(Vector3.up, F);
        Camera cam;
        RenderTexture old = null;
        if (v == View.FirstPerson || v == View.Mirror)
        {
            cam = v == View.FirstPerson ? head.GetComponent<Camera>() : GameObject.Find("MirrorCamera")?.GetComponent<Camera>();
            if (!cam) { Log($"  снимок {name}: нет камеры"); return; }
            old = cam.targetTexture;
        }
        else
        {
            if (!spec)
            {
                var go = new GameObject("GoreCheckCamera");
                spec = go.AddComponent<Camera>();
                spec.enabled = false;
                spec.clearFlags = CameraClearFlags.Skybox;
                spec.nearClipPlane = 0.02f;
                spec.cullingMask = ~0;
                spec.stereoTargetEye = StereoTargetEyeMask.None;
            }
            cam = spec;
            Vector3 from, look;
            switch (v)
            {
                case View.Front: from = P + F * 1.9f + Vector3.down * 0.2f; look = P + Vector3.down * 0.35f; cam.fieldOfView = 50f; break;
                case View.Side: from = P + R * 1.9f + F * 0.9f + Vector3.up * 0.1f; look = P + Vector3.down * 0.35f + R * 0.3f; cam.fieldOfView = 55f; break;
                case View.LeftSide: from = P - R * 1.9f + F * 0.9f + Vector3.up * 0.1f; look = P + Vector3.down * 0.35f - R * 0.3f; cam.fieldOfView = 55f; break;
                case View.ThreeQuarter: from = P + (F + R) * 1.5f + Vector3.up * 0.6f; look = new Vector3(P.x, 0.25f, P.z) + F * 0.5f; cam.fieldOfView = 55f; break;
                default: from = new Vector3(P.x, 0f, P.z) + F * 0.6f + Vector3.up * 2.8f; look = new Vector3(P.x, 0f, P.z) + F * 0.9f; cam.fieldOfView = 60f; break;
            }
            cam.transform.position = from;
            cam.transform.LookAt(look);
        }
        cam.targetTexture = rt;
        cam.Render();
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, S, S), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = old;
        Directory.CreateDirectory(Evidence);
        File.WriteAllBytes($"{Evidence}/{name}.png", tex.EncodeToPNG());
        Log($"  снимок {Evidence}/{name}.png");
    }

    // ------------------------------------------------------------------ завершение

    static void Stop()
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        var uniq = errors.GroupBy(e => e).Select(g => $"{g.Key}  ×{g.Count()}").ToList();
        Log($"  ошибок консоли: {errors.Count}" + (uniq.Count > 0 ? "\n    " + string.Join("\n    ", uniq.Take(20)) : ""));
        if (spec) Object.Destroy(spec.gameObject);
        if (rt) { rt.Release(); Object.Destroy(rt); }
        if (tex) Object.Destroy(tex);
        spec = null; rt = null; tex = null;
        EditorApplication.ExitPlaymode();
    }

    static void Finish()
    {
        EditorApplication.playModeStateChanged -= OnState;
        EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(Key + ".opts", false);
        EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(Key + ".optv", 0);
        string log = SessionState.GetString(Key + ".log", "");
        SessionState.EraseBool(Key);
        Write(log + (log.Contains("FAIL") || errors.Count > 0 ? "RESULT: FAIL" : "RESULT: OK"));
    }
}
