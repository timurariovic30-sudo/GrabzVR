using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Сборка тестовой сцены расчленёнки (Tools/Gore/...). Идемпотентный: можно запускать повторно.
///  • материалы, текстуры (из .glb + сгенерированные), меши (тело/голова аватаров, капля), префабы частей и крови —
///    создаются или обновляются на месте (GUID сохраняются);
///  • VRGorillaPlayer.prefab: убираются отсутствующие (архивные) скрипты и старый аватар, добавляются
///    FullGorilla + OneArmGorilla (GoreGorillaRig), GorillaDismemberment, GoreBloodSystem, GoreGrabber на руках;
///  • Assets/Scenes/GoreTestScene.unity создаётся, только если её нет (ручные правки не затираются);
///    пересоздать — Tools/Gore/Rebuild GoreTestScene (overwrite);
///  • Build Settings: GoreTestScene первой.
/// Если в редакторе есть несохранённая сцена — билдер ничего не делает (сначала сохранить или закрыть).
/// Работает в новой пустой сцене (открытые сцены закрываются — они сохранены) и в конце открывает GoreTestScene.
/// Отчёт — Logs/GoreBuild.txt.
/// </summary>
public static class GoreSceneBuilder
{
    const string ArtDir = "Assets/Art/Gore";
    const string ModelDir = ArtDir + "/Models";
    const string TexDir = ArtDir + "/Textures";
    const string MatDir = ArtDir + "/Materials";
    const string MeshDir = ArtDir + "/Meshes";
    const string EnvMeshDir = MeshDir + "/Env";
    const string PrefabDir = "Assets/Prefabs/Gore";
    public const string PlayerPrefabPath = "Assets/Prefabs/Player/VRGorillaPlayer.prefab";
    public const string ScenePath = "Assets/Scenes/GoreTestScene.unity";
    const string SimulatorPath = "Assets/Samples/XR Interaction Toolkit/3.7.0/XR Device Simulator/XR Device Simulator.prefab";
    const string SoundDir = "Assets/Audio/Kenney_ImpactSounds";
    const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
    public const string PartsLayerName = "GoreParts";
    const int PlayerLayer = 8, LocalHeadLayer = 9;

    const string FullGlb = ModelDir + "/Gore_FullGorilla.glb";
    const string OneArmGlb = ModelDir + "/Gore_OneArmGorilla_Rigged.glb";
    const string OneArmSrcGlb = ModelDir + "/Gore_OneArmGorilla.glb";
    const string ArmGlb = ModelDir + "/Gore_SeveredArm.glb";
    const string HeadGlb = ModelDir + "/Gore_SeveredHead.glb";
    const string TorsoGlb = ModelDir + "/Gore_LowerTorso.glb";

    /// Длина руки аватара от плеча до запястья (м) — по ней подбирается масштаб гориллы.
    const float TargetArmLength = 0.62f;

    class Ctx
    {
        public StringBuilder log;
        public int partsLayer;
        public bool failed;
        public float avatarScale = 2f, armFullLength = 0.75f, headWorld = 0.4f, chestWidth = 0.55f;
        public byte[] oneArmJpg, armJpg;
        public Texture2D texFull, texOneArm, texArm, texHead, texTorso, texSplats, texGrid, texBloody1, texBloody2;
        public RenderTexture mirrorRT;
        public Material mFull, mOneArm, mBloody1, mBloody2, mArm, mHead, mTorso, mDrop, mDecal, mTendon, mStump;
        public Material mFloor, mWall, mPlatform, mRed, mBlue, mMirror, mSign, mFrame;
        public Mesh fullBody, fullHead, oneBody, oneHead, arm, head, torso, drop;
        public ProceduralLimbRagdoll armPrefab, headPrefab;
        public Rigidbody torsoPrefab;
        public ParticleSystem burstPrefab, dripPrefab;
        public bool armIsLeft = true;
        public void Fail(string msg) { failed = true; log.AppendLine("ОШИБКА: " + msg); }
    }

    // ------------------------------------------------------------------ меню

    [MenuItem("Tools/Gore/Build Gore Test (assets + player + scene)")]
    static void MenuBuild() => Run(false);

    [MenuItem("Tools/Gore/Rebuild GoreTestScene (overwrite)")]
    static void MenuRebuildScene()
    {
        if (!EditorUtility.DisplayDialog("GoreTestScene", "Сцена будет пересоздана: ручные правки в ней пропадут. Продолжить?", "Пересоздать", "Отмена")) return;
        Run(true);
    }

    /// <summary>Собрать всё и записать отчёт в Logs/GoreBuild.txt. Возвращает true, если без ошибок.</summary>
    public static bool Run(bool rebuildScene)
    {
        var log = new StringBuilder();
        bool ok;
        try { ok = Build(log, rebuildScene); }
        catch (System.Exception e) { log.AppendLine("ИСКЛЮЧЕНИЕ: " + e); ok = false; }
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/GoreBuild.txt", log.ToString());
        if (ok) Debug.Log("[Gore] сборка готова\n" + log);
        else Debug.LogError("[Gore] сборка с ошибками\n" + log);
        return ok;
    }

    static bool Build(StringBuilder log, bool rebuildScene)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { log.AppendLine("Сначала выйдите из Play Mode."); return false; }
        foreach (var p in new[] { FullGlb, OneArmGlb, OneArmSrcGlb, ArmGlb, HeadGlb, TorsoGlb })
            if (!AssetDatabase.LoadAssetAtPath<GameObject>(p)) { log.AppendLine("НЕТ импортированной модели (glTFast): " + p); return false; }

        // несохранённые сцены не трогаем: билдер работает в своей новой сцене и закрывает открытые
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.isDirty) { log.AppendLine($"Сцена «{(string.IsNullOrEmpty(s.name) ? "Untitled" : s.name)}» не сохранена — сохраните или закройте её и запустите снова."); return false; }
        }

        foreach (var d in new[] { TexDir, MatDir, MeshDir, EnvMeshDir, PrefabDir }) GoreEditorUtil.EnsureFolder(d);
        var c = new Ctx { log = log };
        c.partsLayer = EnsureLayer(c);
        EditorSceneManager.playModeStartScene = null; // архивный PlayFromLobby запускал Play из MainHub

        // рабочая сцена: временные объекты живут в ней, потом она же становится GoreTestScene
        var work = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Measure(c);
        if (!c.failed) BuildTextures(c);
        if (!c.failed) BuildMaterials(c);
        if (!c.failed) BuildMeshes(c);
        if (!c.failed) BuildPartPrefabs(c);
        if (!c.failed) BuildFxPrefabs(c);
        if (!c.failed) BuildPlayerPrefab(c);
        foreach (var go in work.GetRootGameObjects()) Object.DestroyImmediate(go); // остатки временных объектов
        if (!c.failed) BuildScene(c, work, rebuildScene);
        SetBuildSettings(c);
        AssetDatabase.SaveAssets();
        Verify(c);
        return !c.failed;
    }

    // ------------------------------------------------------------------ слой частей

    static int EnsureLayer(Ctx c)
    {
        var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tm.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
            if (layers.GetArrayElementAtIndex(i).stringValue == PartsLayerName) { c.log.AppendLine($"Слой {PartsLayerName}: {i}"); return i; }
        for (int i = 13; i < layers.arraySize; i++)
        {
            var p = layers.GetArrayElementAtIndex(i);
            if (!string.IsNullOrEmpty(p.stringValue)) continue;
            p.stringValue = PartsLayerName;
            tm.ApplyModifiedPropertiesWithoutUndo();
            c.log.AppendLine($"Слой {PartsLayerName}: добавлен как {i}");
            return i;
        }
        c.Fail("нет свободного слоя для " + PartsLayerName);
        return 0;
    }

    // ------------------------------------------------------------------ замеры моделей

    static GameObject Spawn(string glb)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(glb));
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        return go;
    }

    /// Позиции вершин скин-меша в осях модели (поза привязки).
    static Vector3[] BakedPositions(SkinnedMeshRenderer smr)
    {
        var baked = new Mesh();
        smr.BakeMesh(baked, false);
        var v = baked.vertices;
        var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
        for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
        Object.DestroyImmediate(baked);
        return v;
    }

    static void Measure(Ctx c)
    {
        var full = Spawn(FullGlb);
        try
        {
            Transform B(string n) => GoreEditorUtil.FindDeep(full.transform, n);
            var lu = B("L_Upperarm"); var lf = B("L_Forearm"); var lh = B("L_Hand"); var lm = B("L_Mid1");
            var ru = B("R_Upperarm"); var head = B("Head"); var neck = B("NeckTwist01"); var le = B("L_Eye"); var re = B("R_Eye");
            if (!lu || !lf || !lh || !ru || !head || !neck) { c.Fail("у FullGorilla нет костей Tripo (L_Upperarm, Head, NeckTwist01…)"); return; }
            float arm = Vector3.Distance(lu.position, lf.position) + Vector3.Distance(lf.position, lh.position);
            c.avatarScale = TargetArmLength / Mathf.Max(1e-4f, arm);
            Vector3 tip = lm ? lm.position + (lm.position - lh.position) * 1.2f : lh.position + (lh.position - lf.position) * 0.5f;
            c.armFullLength = Vector3.Distance(lu.position, tip) * c.avatarScale;
            var smr = full.GetComponentInChildren<SkinnedMeshRenderer>(true);
            float top = BakedPositions(smr).Max(p => p.y);
            c.headWorld = (top - neck.position.y) * c.avatarScale;
            c.chestWidth = Vector3.Distance(lu.position, ru.position) * c.avatarScale;
            Vector3 eyes = le && re ? (le.position + re.position) * 0.5f : head.position;
            c.log.AppendLine($"FullGorilla: рука {arm:F3} ед. → масштаб {c.avatarScale:F3}; рука до пальцев {c.armFullLength:F2} м, " +
                             $"голова {c.headWorld:F2} м, плечи {c.chestWidth:F2} м");
            c.log.AppendLine($"  ориентация: лицо {(eyes.z > head.position.z ? "+Z ✓" : "−Z ✗")}, левая рука {(lu.position.x < 0 ? "на −X ✓" : "на +X ✗")}");
        }
        finally { Object.DestroyImmediate(full); }
    }

    // ------------------------------------------------------------------ текстуры

    static Texture2D Extract(Ctx c, string glb, string baseName, out byte[] bytes)
    {
        bytes = GoreTextureBaker.GlbImage(glb, out string ext);
        if (bytes == null) { c.Fail("в " + glb + " нет текстуры"); return null; }
        string path = $"{TexDir}/{baseName}{ext}";
        GoreTextureBaker.WriteIfChanged(path, bytes);
        return GoreTextureBaker.ImportTexture(path, 512, true);
    }

    static void BuildTextures(Ctx c)
    {
        c.texFull = Extract(c, FullGlb, "T_Gore_FullGorilla_BaseColor", out _);
        c.texOneArm = Extract(c, OneArmSrcGlb, "T_Gore_OneArmGorilla_BaseColor", out c.oneArmJpg);
        c.texArm = Extract(c, ArmGlb, "T_Gore_SeveredArm_BaseColor", out c.armJpg);
        c.texHead = Extract(c, HeadGlb, "T_Gore_SeveredHead_BaseColor", out _);
        c.texTorso = Extract(c, TorsoGlb, "T_Gore_LowerTorso_BaseColor", out _);

        string splats = TexDir + "/T_Gore_BloodSplats.png";
        GoreTextureBaker.MakeSplatAtlas(splats);
        c.texSplats = GoreTextureBaker.ImportTexture(splats, 512, false, alphaClip: true);
        string grid = TexDir + "/T_Gore_Grid.png";
        GoreTextureBaker.MakeGrid(grid);
        c.texGrid = GoreTextureBaker.ImportTexture(grid, 256, true, false, aniso: 8);

        // кровь на однорукой: брызги и подтёки запекаются по 3D-позициям поверхности
        if (c.oneArmJpg == null) return;
        var one = Spawn(OneArmGlb);
        try
        {
            var smr = one.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var shoulder = GoreEditorUtil.FindDeep(one.transform, "R_Upperarm");
            var chest = GoreEditorUtil.FindDeep(one.transform, "Spine02");
            if (!smr || !shoulder || !chest) { c.Fail("у OneArmGorilla_Rigged нет SkinnedMeshRenderer/R_Upperarm/Spine02"); return; }
            var mesh = smr.sharedMesh;
            if (!mesh.isReadable) { c.Fail("меш OneArmGorilla не Read/Write — нельзя запечь кровь"); return; }
            string p1 = TexDir + "/T_Gore_OneArmGorilla_Bloody.png", p2 = TexDir + "/T_Gore_OneArmGorilla_BloodyHeavy.png";
            string report = GoreTextureBaker.BakeBloody(c.oneArmJpg, BakedPositions(smr), mesh.uv, mesh.triangles,
                shoulder.position, new Vector2(chest.position.x, chest.position.z), p1, p2);
            c.log.AppendLine("Кровь на однорукой: " + report);
            c.texBloody1 = GoreTextureBaker.ImportTexture(p1, 1024, true);
            c.texBloody2 = GoreTextureBaker.ImportTexture(p2, 1024, true);
        }
        finally { Object.DestroyImmediate(one); }
    }

    // ------------------------------------------------------------------ материалы

    static string M(string n) => $"{MatDir}/{n}.mat";

    static void BuildMaterials(Ctx c)
    {
        var white = Color.white;
        c.mFull = GoreEditorUtil.Mat(M("M_Gore_FullGorilla"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texFull, white, 0.12f));
        c.mOneArm = GoreEditorUtil.Mat(M("M_Gore_OneArmGorilla"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texOneArm, white, 0.12f));
        c.mBloody1 = GoreEditorUtil.Mat(M("M_Gore_OneArmGorilla_Bloody"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texBloody1 ? c.texBloody1 : c.texOneArm, white, 0.3f));
        c.mBloody2 = GoreEditorUtil.Mat(M("M_Gore_OneArmGorilla_BloodyHeavy"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texBloody2 ? c.texBloody2 : c.texOneArm, white, 0.32f));
        c.mArm = GoreEditorUtil.Mat(M("M_Gore_SeveredArm"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texArm, white, 0.25f));
        c.mHead = GoreEditorUtil.Mat(M("M_Gore_SeveredHead"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texHead, white, 0.25f));
        c.mTorso = GoreEditorUtil.Mat(M("M_Gore_LowerTorso"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texTorso, white, 0.25f));
        c.mStump = GoreEditorUtil.Mat(M("M_Gore_Stump"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, null, new Color(0.42f, 0.03f, 0.04f), 0.55f));
        // кровь: всё непрозрачное — без овердроу
        c.mDrop = GoreEditorUtil.Mat(M("M_Gore_BloodDrop"), GoreEditorUtil.ParticlesSimpleLit, m => GoreEditorUtil.SetupOpaqueParticles(m, true, white, 0.8f));
        c.mDecal = GoreEditorUtil.Mat(M("M_Gore_BloodDecal"), GoreEditorUtil.SimpleLit,
            m => GoreEditorUtil.SetupSimpleLit(m, c.texSplats, new Color(0.45f, 0.02f, 0.03f), 0.75f, new Color(0.3f, 0.3f, 0.3f), true, 0.45f));
        c.mTendon = GoreEditorUtil.Mat(M("M_Gore_Tendon"), GoreEditorUtil.ParticlesUnlit, m => GoreEditorUtil.SetupOpaqueParticles(m, false, white, 0f));
        // окружение
        c.mFloor = GoreEditorUtil.Mat(M("M_Gore_Floor"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texGrid, new Color(0.78f, 0.8f, 0.84f), 0.05f));
        c.mWall = GoreEditorUtil.Mat(M("M_Gore_Wall"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texGrid, new Color(0.9f, 0.8f, 0.66f), 0.05f));
        c.mPlatform = GoreEditorUtil.Mat(M("M_Gore_Platform"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, c.texGrid, new Color(0.62f, 0.74f, 0.9f), 0.05f));
        c.mRed = GoreEditorUtil.Mat(M("M_Gore_RedCube"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, null, new Color(0.85f, 0.08f, 0.08f), 0.4f, new Color(0.7f, 0.03f, 0.03f)));
        c.mBlue = GoreEditorUtil.Mat(M("M_Gore_BlueCube"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, null, new Color(0.1f, 0.25f, 0.95f), 0.4f, new Color(0.04f, 0.12f, 0.8f)));
        c.mSign = GoreEditorUtil.Mat(M("M_Gore_Sign"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, null, new Color(0.07f, 0.07f, 0.09f), 0.2f));
        c.mFrame = GoreEditorUtil.Mat(M("M_Gore_Frame"), GoreEditorUtil.Lit, m => GoreEditorUtil.SetupLit(m, null, new Color(0.25f, 0.2f, 0.16f), 0.3f));

        string rtPath = MatDir + "/RT_GoreMirror.renderTexture";
        c.mirrorRT = AssetDatabase.LoadAssetAtPath<RenderTexture>(rtPath);
        if (!c.mirrorRT)
        {
            c.mirrorRT = new RenderTexture(720, 800, 24) { name = "RT_GoreMirror", antiAliasing = 2 };
            AssetDatabase.CreateAsset(c.mirrorRT, rtPath);
        }
        // камера зеркала снимает обычный вид — отражаем по горизонтали в материале
        c.mMirror = GoreEditorUtil.Mat(M("M_Gore_Mirror"), GoreEditorUtil.Unlit, m => GoreEditorUtil.SetupUnlit(m, c.mirrorRT, white, new Vector2(-1f, 1f), new Vector2(1f, 0f)));
    }

    // ------------------------------------------------------------------ меши

    static string MeshPath(string n) => $"{MeshDir}/{n}.asset";

    static void BuildMeshes(Ctx c)
    {
        SplitAvatar(c, FullGlb, "Gore_FullGorilla", out c.fullBody, out c.fullHead);
        SplitAvatar(c, OneArmGlb, "Gore_OneArmGorilla", out c.oneBody, out c.oneHead);
        c.arm = CopyMesh(c, ArmGlb, "Gore_SeveredArm");
        c.head = CopyMesh(c, HeadGlb, "Gore_SeveredHead");
        c.torso = CopyMesh(c, TorsoGlb, "Gore_LowerTorso");
        c.drop = GoreEditorUtil.SaveMesh(GoreMeshTools.DropMesh(), MeshPath("Gore_BloodDrop"));
    }

    static void SplitAvatar(Ctx c, string glb, string baseName, out Mesh body, out Mesh head)
    {
        body = head = null;
        var smr = AssetDatabase.LoadAssetAtPath<GameObject>(glb).GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (!smr || !smr.sharedMesh) { c.Fail($"{glb}: нет SkinnedMeshRenderer"); return; }
        if (!smr.sharedMesh.isReadable) { c.Fail($"{glb}: меш не Read/Write"); return; }
        GoreMeshTools.SplitHead(smr.sharedMesh, smr.bones, out var b, out var h, out int headTris);
        body = GoreEditorUtil.SaveMesh(b, MeshPath(baseName + "_Body"));
        head = GoreEditorUtil.SaveMesh(h, MeshPath(baseName + "_Head"));
        c.log.AppendLine($"{baseName}: {smr.sharedMesh.vertexCount} верш., голова {headTris} треуг. (слой LocalHead), тело {body.triangles.Length / 3} треуг.");
    }

    static Mesh CopyMesh(Ctx c, string glb, string baseName)
    {
        var src = GoreEditorUtil.GlbMesh(glb);
        if (!src) { c.Fail(glb + ": нет меша"); return null; }
        if (!src.isReadable) { c.Fail(glb + ": меш не Read/Write"); return null; }
        var copy = Object.Instantiate(src);
        copy.RecalculateBounds();
        return GoreEditorUtil.SaveMesh(copy, MeshPath(baseName));
    }

    // ------------------------------------------------------------------ анализ статичных мешей

    /// Главная ось меша (PCA) от корневого конца (по подсказке) к кончику; длина; центры концов.
    static void Axis(Mesh m, Vector3 rootHint, out Vector3 axis, out float tMin, out float tMax, out Vector3 mean)
    {
        var v = m.vertices;
        mean = Vector3.zero;
        foreach (var p in v) mean += p;
        mean /= Mathf.Max(1, v.Length);
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var p in v)
        {
            Vector3 d = p - mean;
            xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z;
        }
        axis = Vector3.right;
        for (int i = 0; i < 40; i++)
        {
            var n = new Vector3((float)(xx * axis.x + xy * axis.y + xz * axis.z), (float)(xy * axis.x + yy * axis.y + yz * axis.z), (float)(xz * axis.x + yz * axis.y + zz * axis.z));
            if (n.sqrMagnitude < 1e-20f) break;
            axis = n.normalized;
        }
        if (Vector3.Dot(axis, rootHint) > 0f) axis = -axis;
        tMin = float.MaxValue; tMax = float.MinValue;
        foreach (var p in v)
        {
            float t = Vector3.Dot(p - mean, axis);
            tMin = Mathf.Min(tMin, t); tMax = Mathf.Max(tMax, t);
        }
    }

    /// Средняя «краснота» текстуры у одного из концов меша (мясо и кровь — на месте отрыва).
    static float EndRedness(Mesh m, Texture2D tex, Vector3 axis, Vector3 mean, float tMin, float tMax, bool rootEnd)
    {
        var v = m.vertices; var uv = m.uv;
        float len = tMax - tMin, sum = 0f; int cnt = 0;
        for (int i = 0; i < v.Length; i++)
        {
            float u = (Vector3.Dot(v[i] - mean, axis) - tMin) / len;
            if (rootEnd ? u > 0.08f : u < 0.92f) continue;
            Color col = tex.GetPixelBilinear(uv[i].x, uv[i].y);
            sum += col.r - (col.g + col.b) * 0.5f;
            cnt++;
        }
        return cnt > 0 ? sum / cnt : 0f;
    }

    /// Где кончается голова: по профилю толщины от макушки — первое место, где меш резко тоньше (начался позвоночник).
    static float HeadFraction(Mesh m, Vector3 axis, Vector3 mean, float tMin, float tMax)
    {
        const int bins = 40;
        var v = m.vertices;
        var lists = new List<float>[bins];
        for (int i = 0; i < bins; i++) lists[i] = new List<float>();
        float len = tMax - tMin;
        foreach (var p in v)
        {
            float t = Vector3.Dot(p - mean, axis);
            int b = Mathf.Clamp((int)((t - tMin) / len * bins), 0, bins - 1);
            lists[b].Add(Vector3.ProjectOnPlane(p - mean, axis).magnitude);
        }
        var r = new float[bins];
        for (int i = 0; i < bins; i++)
        {
            if (lists[i].Count == 0) { r[i] = i > 0 ? r[i - 1] : 0f; continue; }
            lists[i].Sort();
            r[i] = lists[i][lists[i].Count * 3 / 4];
        }
        float max = 0f; int maxAt = 0;
        for (int i = 0; i < bins / 2; i++) if (r[i] > max) { max = r[i]; maxAt = i; }
        for (int i = maxAt + 1; i < bins; i++)
            if (r[i] < max * 0.45f) return Mathf.Clamp(i / (float)bins, 0.3f, 0.65f);
        return 0.45f;
    }

    // ------------------------------------------------------------------ префабы частей

    static void BuildPartPrefabs(Ctx c)
    {
        if (!c.arm || !c.head || !c.torso) { c.Fail("нет мешей частей"); return; }

        // --- рука: корень — плечо (там мясо и кость), по рендеру Tripo — +X в осях Unity
        Vector3 hint = new Vector3(1f, 0.6f, 0f);
        Axis(c.arm, hint, out var ax, out float t0, out float t1, out var mean);
        if (c.armJpg != null)
        {
            var tex = new Texture2D(2, 2);
            tex.LoadImage(c.armJpg);
            float redRoot = EndRedness(c.arm, tex, ax, mean, t0, t1, true), redTip = EndRedness(c.arm, tex, ax, mean, t0, t1, false);
            Object.DestroyImmediate(tex);
            c.log.AppendLine($"Оторванная рука: краснота у плеча {redRoot:F2}, у кисти {redTip:F2}");
            if (redTip > redRoot + 0.05f)
            {
                hint = -hint;
                Axis(c.arm, hint, out ax, out t0, out t1, out mean);
                c.log.AppendLine("  кровавый конец оказался с другой стороны — корень развёрнут");
            }
        }
        float armLen = t1 - t0;
        c.armIsLeft = ax.x < 0f; // рука тянется от плеча к −X — левая (модель смотрит на +Z)
        float armScale = c.armFullLength / Mathf.Max(1e-4f, armLen);
        Vector3 armHint = hint;
        c.armPrefab = MakeLimbPrefab(c, "Gore_SeveredArm", c.arm, c.mArm, armScale, r =>
        {
            r.rootEndHint = armHint;
            r.forwardHint = Vector3.forward;
            r.jointSplits = new[] { 0.45f, 0.8f };
            r.swingLimits = new[] { 80f, 50f };
            r.twistLimit = 20f;
            r.totalMass = 3f;
            r.blendWidth = 0.07f;
            r.colliderRadiusScale = 0.85f;
        });
        c.log.AppendLine($"  длина {armLen:F3} ед. → масштаб {armScale:F3}, {(c.armIsLeft ? "левая" : "правая")} рука (для другой стороны отражается)");

        // --- голова с позвоночником: макушка сверху, лицо по рендеру Tripo — +X в осях Unity
        Axis(c.head, Vector3.up, out var hax, out float h0, out float h1, out var hmean);
        float headFrac = HeadFraction(c.head, hax, hmean, h0, h1);
        float headScale = c.headWorld / Mathf.Max(1e-4f, headFrac * (h1 - h0));
        float rest = 1f - headFrac;
        c.headPrefab = MakeLimbPrefab(c, "Gore_SeveredHead", c.head, c.mHead, headScale, r =>
        {
            r.rootEndHint = Vector3.up;
            r.forwardHint = Vector3.right;
            r.jointSplits = new[] { headFrac, headFrac + rest / 3f, headFrac + rest * 2f / 3f };
            r.swingLimits = new[] { 35f, 40f, 40f };
            r.twistLimit = 15f;
            r.totalMass = 5.5f;
            r.massWeights = new[] { 4f, 1.2f, 1f, 0.8f };
            r.blendWidth = 0.05f;
            r.colliderRadiusScale = 0.8f;
        });
        c.log.AppendLine($"Голова с позвоночником: длина {h1 - h0:F3} ед., голова {headFrac:P0} длины → масштаб {headScale:F3}, сегментов 4");

        // --- нижний торс: обычное твёрдое тело с выпуклым коллайдером
        var b = c.torso.bounds;
        float torsoScale = c.chestWidth * 0.95f / Mathf.Max(1e-4f, Mathf.Max(b.size.x, b.size.z));
        var root = new GameObject("Gore_LowerTorso");
        root.transform.localScale = Vector3.one * torsoScale;
        root.AddComponent<MeshFilter>().sharedMesh = c.torso;
        var mr = root.AddComponent<MeshRenderer>();
        mr.sharedMaterial = c.mTorso;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var mc = root.AddComponent<MeshCollider>();
        mc.sharedMesh = c.torso;
        mc.convex = true;
        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 9f;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.5f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        root.AddComponent<GoreGrabbable>();
        var top = new GameObject("WoundTop").transform;
        top.SetParent(root.transform, false);
        top.localPosition = new Vector3(b.center.x, b.max.y - b.size.y * 0.08f, b.center.z);
        GoreEditorUtil.SetLayer(root, c.partsLayer);
        var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabDir + "/Gore_LowerTorso.prefab");
        Object.DestroyImmediate(root);
        c.torsoPrefab = saved ? saved.GetComponent<Rigidbody>() : null;
        c.log.AppendLine($"Нижний торс: размер {b.size} ед. → масштаб {torsoScale:F3}, Rigidbody 9 кг + Convex MeshCollider");
    }

    static ProceduralLimbRagdoll MakeLimbPrefab(Ctx c, string name, Mesh mesh, Material mat, float scale, System.Action<ProceduralLimbRagdoll> setup)
    {
        var root = new GameObject(name);
        root.transform.localScale = Vector3.one * scale;
        var vis = new GameObject("Visual");
        vis.transform.SetParent(root.transform, false);
        var mf = vis.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        var mr = vis.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var rag = root.AddComponent<ProceduralLimbRagdoll>();
        rag.source = mf;
        setup(rag);
        root.AddComponent<GoreGrabbable>();
        GoreEditorUtil.SetLayer(root, c.partsLayer);
        var saved = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{name}.prefab");
        Object.DestroyImmediate(root);
        return saved ? saved.GetComponent<ProceduralLimbRagdoll>() : null;
    }

    // ------------------------------------------------------------------ кровь (частицы)

    static void BuildFxPrefabs(Ctx c)
    {
        c.burstPrefab = MakeBloodFx(c, "FX_BloodBurst", false);
        c.dripPrefab = MakeBloodFx(c, "FX_BloodDrip", true);
    }

    static ParticleSystem MakeBloodFx(Ctx c, string name, bool drip)
    {
        var go = new GameObject(name);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = drip ? 7f : 1f;
        main.startLifetime = drip ? new ParticleSystem.MinMaxCurve(1.6f, 2.4f) : new ParticleSystem.MinMaxCurve(2.2f, 3.2f);
        main.startSpeed = drip ? new ParticleSystem.MinMaxCurve(0f, 0.15f) : new ParticleSystem.MinMaxCurve(1.8f, 5.2f);
        main.startSize = drip ? new ParticleSystem.MinMaxCurve(0.016f, 0.03f) : new ParticleSystem.MinMaxCurve(0.025f, 0.07f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.55f, 0.03f, 0.04f), new Color(0.28f, 0.01f, 0.015f));
        main.gravityModifier = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = drip ? 40 : 260;

        var em = ps.emission;
        em.enabled = true;
        em.rateOverTime = drip ? 5f : 0f;

        var shape = ps.shape;
        shape.enabled = true;
        if (drip)
        {
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.02f;
        }
        else
        {
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 28f;
            shape.radius = 0.035f;
        }
        shape.radiusThickness = 1f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.4f)));

        // капли бьются о пол и стены (слой мира) и умирают, оставляя пятно (GoreBloodParticles)
        var col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = ParticleSystemCollisionQuality.High;
        col.collidesWith = 1 << 0;
        col.enableDynamicColliders = false;
        col.dampen = 1f;
        col.bounce = 0f;
        col.lifetimeLoss = 1f;
        col.radiusScale = 0.6f;
        col.sendCollisionMessages = true;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = c.drop;
        r.sharedMaterial = c.mDrop;
        r.alignment = ParticleSystemRenderSpace.Velocity;
        r.enableGPUInstancing = true;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        var fwd = go.AddComponent<GoreBloodParticles>();
        fwd.decalScale = drip ? 0.65f : 1f;

        var saved = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
        Object.DestroyImmediate(go);
        return saved ? saved.GetComponent<ParticleSystem>() : null;
    }

    // ------------------------------------------------------------------ игрок

    static void BuildPlayerPrefab(Ctx c)
    {
        if (c.failed) return;
        var root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            int removed = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            foreach (var n in new[] { "GorillaAvatar", "GoreAvatar", "GoreFX" })
            {
                var x = root.transform.Find(n);
                if (x) Object.DestroyImmediate(x.gameObject);
            }
            c.log.AppendLine($"VRGorillaPlayer: убрано отсутствующих (архивных) скриптов: {removed}, старый аватар удалён");

            var loco = root.GetComponent<GorillaLocomotion.Player>();
            if (!loco || !loco.headCollider || !loco.leftHandFollower || !loco.rightHandFollower) { c.Fail("в VRGorillaPlayer нет GorillaLocomotion.Player с руками"); return; }
            Transform cam = loco.headCollider.transform;
            Transform leftCtrl = loco.leftHandTransform, rightCtrl = loco.rightHandTransform;
            var camera = cam.GetComponent<Camera>();
            if (camera) camera.cullingMask &= ~(1 << LocalHeadLayer); // своя голова не видна, в зеркале видна

            // руки: шары не видны (руки рисует аватар), хват оторванных частей
            foreach (var (follower, isLeft) in new[] { (loco.leftHandFollower, true), (loco.rightHandFollower, false) })
            {
                var fr = follower.GetComponent<MeshRenderer>();
                if (fr) fr.enabled = false;
                foreach (var a in follower.GetComponents<AudioSource>()) Object.DestroyImmediate(a);
                var g = follower.GetComponent<GoreGrabber>();
                if (!g) g = follower.gameObject.AddComponent<GoreGrabber>();
                g.hand = isLeft ? GoreGrabber.Hand.Left : GoreGrabber.Hand.Right;
                g.rotationReference = isLeft ? leftCtrl : rightCtrl;
                g.grabLayers = 1 << c.partsLayer;
                g.grabRadius = 0.2f;
            }

            // аватары
            var gore = new GameObject("GoreAvatar");
            gore.layer = PlayerLayer;
            gore.transform.SetParent(root.transform, false);
            var full = BuildAvatar(c, gore.transform, "FullGorilla", FullGlb, c.fullBody, c.fullHead, c.mFull, cam, out _, out _);
            var one = BuildAvatar(c, gore.transform, "OneArmGorilla", OneArmGlb, c.oneBody, c.oneHead, c.mOneArm, cam, out var oneBodyR, out var oneHeadR);
            if (!full || !one) return;
            one.left.solve = true;
            one.right.solve = false;              // у однорукой руки модели R нет — срез
            one.gameObject.SetActive(false);

            // кровь
            var fx = new GameObject("GoreFX");
            fx.transform.SetParent(root.transform, false);
            var blood = fx.AddComponent<GoreBloodSystem>();
            blood.burstPrefab = c.burstPrefab;
            blood.dripPrefab = c.dripPrefab;
            blood.decalMaterial = c.mDecal;

            // расчленёнка
            var dis = root.GetComponent<GorillaDismemberment>();
            if (!dis) dis = root.AddComponent<GorillaDismemberment>();
            dis.locomotion = loco;
            dis.leftController = leftCtrl;
            dis.rightController = rightCtrl;
            dis.leftGrabber = loco.leftHandFollower.GetComponent<GoreGrabber>();
            dis.rightGrabber = loco.rightHandFollower.GetComponent<GoreGrabber>();
            dis.fullGorilla = full;
            dis.oneArmGorilla = one;
            dis.oneArmRenderers = new Renderer[] { oneBodyR, oneHeadR };
            dis.oneArmBloody = c.mBloody1;
            dis.oneArmBloodyHeavy = c.mBloody2;
            dis.stumpMaterial = c.mStump;
            dis.severedArmPrefab = c.armPrefab;
            dis.severedArmMeshIsLeft = c.armIsLeft;
            dis.severedHeadPrefab = c.headPrefab;
            dis.lowerTorsoPrefab = c.torsoPrefab;
            dis.tendonMaterial = c.mTendon;
            dis.blood = blood;
            dis.armBurstCount = 110;
            dis.bodyBurstCount = 200;
            dis.partsLayerName = PartsLayerName;
            dis.tearSounds = Enumerable.Range(0, 5)
                .Select(i => AssetDatabase.LoadAssetAtPath<AudioClip>($"{SoundDir}/impact_punch_medium_00{i}.ogg"))
                .Where(a => a).ToArray();

            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath, out bool ok);
            c.log.AppendLine(ok ? "VRGorillaPlayer.prefab сохранён" : "ОШИБКА: VRGorillaPlayer.prefab не сохранился");
            if (!ok) c.failed = true;
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static GoreGorillaRig BuildAvatar(Ctx c, Transform parent, string name, string glb, Mesh body, Mesh head, Material mat, Transform cam,
        out SkinnedMeshRenderer bodyR, out SkinnedMeshRenderer headR)
    {
        bodyR = headR = null;
        var holder = new GameObject(name);
        holder.transform.SetParent(parent, false);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(glb), holder.transform);
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        model.name = "Model";
        model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        model.transform.localScale = Vector3.one;
        foreach (var a in model.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(a);
        foreach (var a in model.GetComponentsInChildren<Animation>(true)) Object.DestroyImmediate(a);
        GoreEditorUtil.SetLayer(holder, PlayerLayer);

        bodyR = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (!bodyR || !body || !head) { c.Fail($"{name}: нет SkinnedMeshRenderer или мешей тела/головы"); return null; }
        bodyR.gameObject.name = "Body";
        bodyR.sharedMesh = body;
        bodyR.sharedMaterial = mat;
        bodyR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bodyR.updateWhenOffscreen = false;
        bodyR.localBounds = new Bounds(Vector3.zero, Vector3.one * (4f / Mathf.Max(0.01f, c.avatarScale)));

        // голова отдельным мешем на слое LocalHead: своя камера её не видит, зеркало и другие — видят
        var hgo = new GameObject("Head");
        hgo.layer = LocalHeadLayer;
        hgo.transform.SetParent(bodyR.transform.parent, false);
        hgo.transform.SetLocalPositionAndRotation(bodyR.transform.localPosition, bodyR.transform.localRotation);
        hgo.transform.localScale = bodyR.transform.localScale;
        headR = hgo.AddComponent<SkinnedMeshRenderer>();
        headR.sharedMesh = head;
        headR.bones = bodyR.bones;
        headR.rootBone = bodyR.rootBone;
        headR.sharedMaterial = mat;
        headR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        headR.updateWhenOffscreen = false;
        headR.localBounds = bodyR.localBounds;

        var rig = holder.AddComponent<GoreGorillaRig>();
        Transform B(string n) => GoreEditorUtil.FindDeep(model.transform, n);
        rig.head = cam;
        rig.headBone = B("Head");
        rig.neckBone = B("NeckTwist01");
        rig.leftEye = B("L_Eye");
        rig.rightEye = B("R_Eye");
        rig.chestBone = B("Spine02");
        rig.hipsBone = B("Pelvis");
        rig.left.upper = B("L_Upperarm"); rig.left.lower = B("L_Forearm"); rig.left.hand = B("L_Hand");
        rig.left.fingerBase = B("L_Mid1"); rig.left.thumbBase = B("L_Thumb1");
        rig.right.upper = B("R_Upperarm"); rig.right.lower = B("R_Forearm"); rig.right.hand = B("R_Hand");
        rig.right.fingerBase = B("R_Mid1"); rig.right.thumbBase = B("R_Thumb1");
        rig.modelScale = c.avatarScale;
        holder.transform.localScale = Vector3.one * c.avatarScale;

        var missing = new List<string>();
        if (!rig.headBone) missing.Add("Head");
        if (!rig.neckBone) missing.Add("NeckTwist01");
        if (!rig.left.upper || !rig.left.lower || !rig.left.hand) missing.Add("L-рука");
        if (!rig.right.upper || !rig.right.lower || !rig.right.hand) missing.Add("R-рука");
        if (!rig.leftEye || !rig.rightEye) missing.Add("глаза");
        c.log.AppendLine($"  {name}: масштаб {c.avatarScale:F3}" + (missing.Count > 0 ? ", НЕТ костей: " + string.Join(", ", missing) : ", кости найдены"));
        if (missing.Contains("Head") || missing.Contains("L-рука")) c.Fail(name + ": не хватает костей");
        return rig;
    }

    // ------------------------------------------------------------------ сцена

    static void BuildScene(Ctx c, Scene work, bool rebuild)
    {
        if (File.Exists(ScenePath) && !rebuild)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            c.log.AppendLine("GoreTestScene: уже есть — не пересоздаю, открыта (пересоздать: Tools/Gore/Rebuild GoreTestScene)");
            return;
        }
        SceneManager.SetActiveScene(work);
        Populate(c);
        bool saved = EditorSceneManager.SaveScene(work, ScenePath);
        c.log.AppendLine(saved ? "GoreTestScene сохранена и открыта: " + ScenePath : "ОШИБКА: сцена не сохранилась");
        if (!saved) c.failed = true;
    }

    static Mesh EnvBox(Vector3 size)
    {
        string key = string.Format(CultureInfo.InvariantCulture, "Box_{0:0.###}x{1:0.###}x{2:0.###}", size.x, size.y, size.z);
        string path = $"{EnvMeshDir}/{key}.asset";
        var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        return m ? m : GoreEditorUtil.SaveMesh(GoreMeshTools.Box(size), path);
    }

    static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material mat, Vector3? euler = null, bool collider = true)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(center, Quaternion.Euler(euler ?? Vector3.zero));
        go.AddComponent<MeshFilter>().sharedMesh = EnvBox(size);
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        if (collider) go.AddComponent<BoxCollider>().size = size;
        return go;
    }

    static TextMeshPro Text(Transform parent, string name, string text, Vector3 pos, Vector3 facing, float size, Color color, Vector2 rect)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-facing, Vector3.up)); // 3D-текст в мире, не Canvas
        var t = go.AddComponent<TextMeshPro>();
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.rectTransform.sizeDelta = rect;
        return t;
    }

    static void Populate(Ctx c)
    {
        // окружение: свет, небо, фон
        RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.58f, 0.64f, 0.74f);
        RenderSettings.ambientEquatorColor = new Color(0.46f, 0.44f, 0.42f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.2f);
        RenderSettings.fog = false;
        var sunGo = new GameObject("Directional Light");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.15f;
        sun.color = new Color(1f, 0.96f, 0.9f);
        sun.shadows = LightShadows.Soft;
        sunGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
        RenderSettings.sun = sun;

        // пол, бортики арены и паркур (всё на слое Default — от него отталкиваются руки)
        var env = new GameObject("Environment").transform;
        Box(env, "Floor", new Vector3(0f, -0.1f, 0f), new Vector3(34f, 0.2f, 34f), c.mFloor);
        Box(env, "ArenaWall_N", new Vector3(0f, 0.6f, 16.8f), new Vector3(34f, 1.2f, 0.4f), c.mWall);
        Box(env, "ArenaWall_S", new Vector3(0f, 0.6f, -16.8f), new Vector3(34f, 1.2f, 0.4f), c.mWall);
        Box(env, "ArenaWall_E", new Vector3(16.8f, 0.6f, 0f), new Vector3(0.4f, 1.2f, 33.2f), c.mWall);
        Box(env, "ArenaWall_W", new Vector3(-16.8f, 0.6f, 0f), new Vector3(0.4f, 1.2f, 33.2f), c.mWall);

        var park = new GameObject("Parkour").transform;
        park.SetParent(env, false);
        Box(park, "ClimbWall_Left", new Vector3(-4.6f, 1.75f, 4f), new Vector3(0.4f, 3.5f, 8f), c.mWall);
        float[] stepH = { 0.5f, 1f, 1.5f, 2f, 2.5f };
        for (int i = 0; i < stepH.Length; i++)
            Box(park, "Step_" + (i + 1), new Vector3(4.6f, stepH[i] * 0.5f, -1.5f + i * 1.5f), new Vector3(1.4f, stepH[i], 1.4f), c.mPlatform);
        Box(park, "Tower", new Vector3(7.6f, 2.75f, 7f), new Vector3(2.2f, 5.5f, 2.2f), c.mWall);
        Box(park, "Gap_PlatformA", new Vector3(-1.9f, 1f, 9f), new Vector3(2f, 2f, 2.4f), c.mPlatform);
        Box(park, "Gap_PlatformB", new Vector3(1.9f, 1f, 9f), new Vector3(2f, 2f, 2.4f), c.mPlatform);
        Box(park, "LedgeWall", new Vector3(0f, 2.5f, 13f), new Vector3(10f, 5f, 0.6f), c.mWall);
        for (int i = 0; i < 3; i++)
            Box(park, "Ledge_" + (i + 1), new Vector3(0f, 1.2f + i * 1.2f, 12.55f), new Vector3(10f, 0.12f, 0.3f), c.mPlatform);
        for (int i = 0; i < 4; i++)
            Box(park, "Pillar_" + (i + 1), new Vector3(-3f + i * 2f, 1.75f, -5f), new Vector3(0.5f, 3.5f, 0.5f), c.mPlatform);
        Box(park, "Ramp", new Vector3(-8.5f, 0.85f, -4f), new Vector3(3f, 0.3f, 6f), c.mPlatform, new Vector3(-17f, 0f, 0f));

        // тестовая станция: кубы-триггеры, подсказки, зеркало
        var st = new GameObject("GoreTest").transform;
        MakeCube(c, st, "RedCube_SeverArm", new Vector3(-0.9f, 0.85f, 1.9f), c.mRed, GoreTestTrigger.Action.SeverArm,
            "ОТРЫВ РУКИ\n<size=60%>коснись рукой</size>", new Color(1f, 0.45f, 0.4f));
        MakeCube(c, st, "BlueCube_Dismember", new Vector3(0.9f, 0.85f, 1.9f), c.mBlue, GoreTestTrigger.Action.DismemberFullBody,
            "РАЗРЫВ ТЕЛА\n<size=60%>коснись</size>", new Color(0.5f, 0.7f, 1f));

        var board = new GameObject("InfoBoard").transform;
        board.SetParent(st, false);
        Vector3 boardPos = new Vector3(-2.7f, 1.45f, 2.3f);
        Vector3 toPlayer = Vector3.ProjectOnPlane(new Vector3(0f, 1.2f, 0f) - boardPos, Vector3.up).normalized;
        var panel = Box(board, "Panel", boardPos - toPlayer * 0.03f, new Vector3(1.9f, 1.25f, 0.04f), c.mSign, null, false);
        panel.transform.rotation = Quaternion.LookRotation(-toPlayer);
        Text(board, "Text", "<b>GORE TEST</b>\n" +
                            "<size=70%>K — оторвать левую руку\nL — оторвать правую руку\nM — разорвать тело\nR — восстановить игрока\n\n" +
                            "Красный куб — отрыв руки, синий — разрыв тела.\nЧасти можно брать курком или грипом и кидать\n(в симуляторе: G — грип, T — курок).</size>",
            boardPos + toPlayer * 0.01f, toPlayer, 1.05f, new Color(0.95f, 0.92f, 0.85f), new Vector2(1.8f, 1.15f));

        MakeMirror(c, st, new Vector3(0f, 1.25f, 3.8f));

        // игрок, симулятор шлема, переключатель режимов, отладочные клавиши
        var player = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath));
        player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        GameObject sim = null;
        var simAsset = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPath);
        if (simAsset)
        {
            sim = (GameObject)PrefabUtility.InstantiatePrefab(simAsset);
            sim.SetActive(false);
        }
        else c.log.AppendLine("ВНИМАНИЕ: нет XR Device Simulator — без шлема руки не будут двигаться");
        var sw = new GameObject("PlayerModeSwitcher").AddComponent<PlayerModeSwitcher>();
        sw.vrPlayer = player;
        sw.deviceSimulator = sim;
        var keys = new GameObject("GoreDebugKeys").AddComponent<GoreDebugKeys>();
        keys.target = player.GetComponent<GorillaDismemberment>();
        c.log.AppendLine("Сцена: пол 34×34 м, паркур (стена, ступени, башня, разрыв, уступы, столбы, пандус), 2 куба, табличка, зеркало, игрок, симулятор");
    }

    static void MakeCube(Ctx c, Transform parent, string name, Vector3 pos, Material mat, GoreTestTrigger.Action action, string label, Color labelColor)
    {
        const float size = 0.4f;
        Box(parent, name + "_Pedestal", new Vector3(pos.x, (pos.y - size * 0.5f) * 0.5f, pos.z),
            new Vector3(0.28f, pos.y - size * 0.5f, 0.28f), c.mFrame);
        var cube = Box(parent, name, pos, Vector3.one * size, mat, null, false);
        var bc = cube.AddComponent<BoxCollider>();
        bc.size = Vector3.one * size;
        bc.isTrigger = true;
        var trig = cube.AddComponent<GoreTestTrigger>();
        trig.action = action;
        Text(parent, name + "_Label", label, pos + new Vector3(0f, 0.42f, 0f), Vector3.back, 1.2f, labelColor, new Vector2(1.2f, 0.4f));
    }

    static void MakeMirror(Ctx c, Transform parent, Vector3 center)
    {
        var mirror = new GameObject("Mirror").transform;
        mirror.SetParent(parent, false);
        mirror.SetPositionAndRotation(center, Quaternion.identity);
        const float w = 2.2f, h = 2.3f;
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "MirrorSurface";
        Object.DestroyImmediate(quad.GetComponent<Collider>());
        quad.transform.SetParent(mirror, false);
        quad.transform.localScale = new Vector3(w, h, 1f);
        quad.GetComponent<MeshRenderer>().sharedMaterial = c.mMirror;
        Box(mirror, "Frame_T", center + new Vector3(0f, h * 0.5f + 0.05f, 0.03f), new Vector3(w + 0.2f, 0.1f, 0.06f), c.mFrame, null, false);
        Box(mirror, "Frame_B", center + new Vector3(0f, -h * 0.5f - 0.05f, 0.03f), new Vector3(w + 0.2f, 0.1f, 0.06f), c.mFrame, null, false);
        Box(mirror, "Frame_L", center + new Vector3(-w * 0.5f - 0.05f, 0f, 0.03f), new Vector3(0.1f, h, 0.06f), c.mFrame, null, false);
        Box(mirror, "Frame_R", center + new Vector3(w * 0.5f + 0.05f, 0f, 0.03f), new Vector3(0.1f, h, 0.06f), c.mFrame, null, false);
        Box(mirror, "Back", center + new Vector3(0f, 0f, 0.09f), new Vector3(w + 0.2f, h + 0.2f, 0.06f), c.mFrame);

        var camGo = new GameObject("MirrorCamera");
        camGo.transform.SetParent(mirror, false);
        camGo.transform.SetPositionAndRotation(center + new Vector3(0f, 0f, -0.05f), Quaternion.LookRotation(Vector3.back));
        var cam = camGo.AddComponent<Camera>();
        cam.targetTexture = c.mirrorRT;
        cam.fieldOfView = 42f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 60f;
        cam.cullingMask = ~0;                          // включая LocalHead: в зеркале видна своя голова
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        var prox = camGo.AddComponent<ProximityCameraEnabler>();
        prox.distance = 8f;
        prox.surface = quad.GetComponent<Renderer>();
    }

    // ------------------------------------------------------------------ Build Settings и проверка

    static void SetBuildSettings(Ctx c)
    {
        if (!File.Exists(ScenePath)) return;
        var list = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
        if (File.Exists("Assets/Scenes/SampleScene.unity")) list.Add(new EditorBuildSettingsScene("Assets/Scenes/SampleScene.unity", false));
        EditorBuildSettings.scenes = list.ToArray();
        c.log.AppendLine("Build Settings: GoreTestScene (0)" + (list.Count > 1 ? ", SampleScene выключена" : ""));
    }

    static void Verify(Ctx c)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (!prefab) { c.Fail("нет VRGorillaPlayer.prefab"); return; }
        int missing = prefab.GetComponentsInChildren<Component>(true).Count(x => x == null);
        var dis = prefab.GetComponent<GorillaDismemberment>();
        var nulls = new List<string>();
        if (!dis) nulls.Add("GorillaDismemberment");
        else
        {
            if (!dis.fullGorilla) nulls.Add("fullGorilla");
            if (!dis.oneArmGorilla) nulls.Add("oneArmGorilla");
            if (!dis.severedArmPrefab) nulls.Add("severedArmPrefab");
            if (!dis.severedHeadPrefab) nulls.Add("severedHeadPrefab");
            if (!dis.lowerTorsoPrefab) nulls.Add("lowerTorsoPrefab");
            if (!dis.tendonMaterial) nulls.Add("tendonMaterial");
            if (!dis.blood) nulls.Add("blood");
            if (!dis.oneArmBloody || !dis.oneArmBloodyHeavy) nulls.Add("кровавые материалы");
            if (!dis.leftGrabber || !dis.rightGrabber) nulls.Add("GoreGrabber");
            if (dis.tearSounds == null || dis.tearSounds.Length == 0) nulls.Add("звуки отрыва");
        }
        c.log.AppendLine($"Проверка префаба игрока: пропавших скриптов {missing}" + (nulls.Count > 0 ? ", НЕ ЗАДАНО: " + string.Join(", ", nulls) : ", все ссылки на месте"));
        if (missing > 0 || nulls.Count > 0) c.failed = true;
        foreach (var path in Directory.GetFiles(MatDir, "*.mat"))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path.Replace('\\', '/'));
            if (m && (m.shader == null || m.shader.name.Contains("InternalErrorShader"))) c.Fail("розовый материал: " + path);
        }
        c.log.AppendLine($"Слой частей {LayerMask.NameToLayer(PartsLayerName)}, сцена {(File.Exists(ScenePath) ? "есть" : "НЕТ")}");
    }
}
