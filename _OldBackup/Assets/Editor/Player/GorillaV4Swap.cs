using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Замена модели игрока на Gorilla_V4 (Blender: Assets/Art/GeneratedModels/Gorilla_V4/Source/build_gorilla_v4.py) и
/// подключение её «живой» анимации. Точечно и повторяемо — билдеры игрока не вызываются, префабы не пересоздаются:
///  • в каждом аватаре с GorillaFinalRig (VRGorillaPlayer, NetworkGorillaAvatar, ПК-гориллы в MainHub и HeistLevel_Test)
///    дочерний «Model» заменяется новой моделью: масштаб по длине руки 0.55 м, глаза модели = начало аватара;
///  • навесное (косметика, триггеры клавиш, голос) переносится на кости с теми же именами, ссылки компонентов —
///    на одноимённые объекты новой модели; старые 3D-глаза/рот-накладка (FaceReactions) убираются — у V4 своё лицо;
///  • Body — слой Player, Head — LocalHead; один материал M_Gorilla_V4 (URP Lit, матовый), шерсть красит
///    PlayerSkinController через detail-карту по маске;
///  • риг: нейтральный хват — из позы привязки (руки опущены), шея плавно доворачивает торс;
///    пальцы (3 на руке) — VRHandPoseController с обхватом предмета; взгляд — кости глаз (GorillaEyeGaze);
///    моргание и эмоции — сплющивание глаз (GorillaFaceEmotes); рот по голосу — кость Jaw (GorillaVoiceMouth);
///    дыхание — кость Breath (GorillaBreathing);
///  • в конце пересобирается маска грабителя (FaceMaskBuilder) и снимаются кадры в HubPreview/GorillaV4_*.png.
/// Меню: Tools/Heist/Player/Swap To Gorilla V4. Снимки отдельно: Tools/Heist/Player/Gorilla V4 Preview.
/// </summary>
public static class GorillaV4Swap
{
    public const string ModelPath = "Assets/Art/GeneratedModels/Gorilla_V4/Gorilla_V4.fbx";
    const string Dir = "Assets/Art/GeneratedModels/Gorilla_V4";
    const string TexPath = Dir + "/Textures/Gorilla_V4_BaseColor.png";
    const string TintPath = Dir + "/Textures/Gorilla_V4_FurTint.png";
    const string TintJson = Dir + "/Textures/Gorilla_V4_FurTint.json";
    const string MatPath = Dir + "/Materials/M_Gorilla_V4.mat";
    const string VRPrefab = "Assets/Prefabs/Player/VRGorillaPlayer.prefab";
    const string NetPrefab = "Assets/Prefabs/Network/NetworkGorillaAvatar.prefab";
    const string HubPath = "Assets/Scenes/MainHub.unity";
    const string HeistPath = "Assets/Scenes/HeistLevel_Test.unity";
    const float ArmLength = 0.55f;
    // поворот кисти относительно «нейтрального» хвата — как у Gorilla_Final: при естественном хвате ладонь смотрит вниз
    static readonly Vector3 rotOffsetL = new Vector3(0, 0, -90), rotOffsetR = new Vector3(0, 0, 90);
    // рот модели (ед. модели от середины глаз): ниже на 0.089, впереди центров глаз на 0.05
    const float MouthDown = 0.0892f, MouthFwd = 0.05f, EyeSpacing = 0.0745f;

    static readonly StringBuilder log = new StringBuilder();
    static Material mat;
    static Color furDefault = new Color(0.25f, 0.13f, 0.43f);

    [MenuItem("Tools/Heist/Player/Swap To Gorilla V4")]
    static void Menu() => Debug.Log(Run());

    [MenuItem("Tools/Heist/Player/Gorilla V4 Preview")]
    static void PreviewMenu() => Debug.Log(Shots());

    public static string Run()
    {
        log.Clear().AppendLine("[GorillaV4Swap]");
        if (EditorApplication.isPlayingOrWillChangePlaymode) return log.AppendLine("ERROR: выйдите из Play Mode").ToString();
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                return log.AppendLine($"ERROR: в сцене {SceneManager.GetSceneAt(i).name} есть несохранённые изменения — сохраните её и запустите снова").ToString();
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            SetupAssets();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath) ?? throw new Exception("no " + ModelPath);

            foreach (var path in new[] { VRPrefab, NetPrefab })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (var rig in root.GetComponentsInChildren<GorillaFinalRig>(true)) Swap(rig, asset, root.transform, Path.GetFileNameWithoutExtension(path));
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            foreach (var path in new[] { HubPath, HeistPath })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int n = 0;
                foreach (var rig in Object.FindObjectsByType<GorillaFinalRig>(FindObjectsInactive.Include))
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(rig) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(rig) == VRPrefab) continue;
                    Swap(rig, asset, null, $"{scene.name}/{rig.transform.root.name}"); n++;
                }
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) log.AppendLine("  ERROR: save failed " + path);
                log.AppendLine($"  {scene.name}: scene gorillas swapped {n}");
            }
            AssetDatabase.SaveAssets();
            log.AppendLine(FaceMaskBuilder.Run());
        }
        finally
        {
            if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
        }
        log.AppendLine(Shots());
        return log.ToString();
    }

    // ------------------------------------------------------------------ материал, текстуры, импорт
    static void SetupAssets()
    {
        if (File.Exists(TintJson))
        {
            var j = JsonUtility.FromJson<TintData>(File.ReadAllText(TintJson));
            if (j != null && j.furColorSRGB != null && j.furColorSRGB.Length >= 3) furDefault = new Color(j.furColorSRGB[0], j.furColorSRGB[1], j.furColorSRGB[2]);
        }
        AssetDatabase.ImportAsset(TexPath, ImportAssetOptions.ForceUpdate);   // лимит 1024 и сжатие — TripoAssetPostprocessor
        var ti = (TextureImporter)AssetImporter.GetAtPath(TexPath);
        ti.sRGBTexture = true; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = false;
        ti.wrapMode = TextureWrapMode.Clamp; ti.SaveAndReimport();
        AssetDatabase.ImportAsset(TintPath, ImportAssetOptions.ForceUpdate);
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
        var tint = AssetDatabase.LoadAssetAtPath<Texture2D>(TintPath);

        if (!AssetDatabase.IsValidFolder(Dir + "/Materials")) AssetDatabase.CreateFolder(Dir, "Materials");
        mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (!mat) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, MatPath); }
        mat.shader = sh;
        mat.SetTexture("_BaseMap", tex); mat.SetColor("_BaseColor", Color.white);
        // шерсть: albedo × lerp(1, 2·detail, маска) — маска шерсти в альфе той же текстуры, цвет — detail 4×4
        mat.SetTexture("_DetailMask", tex);
        mat.SetTexture("_DetailAlbedoMap", tint);
        mat.SetFloat("_DetailAlbedoMapScale", 1f);
        mat.EnableKeyword("_DETAIL_MULX2"); mat.DisableKeyword("_DETAIL_SCALED");
        mat.SetFloat("_Smoothness", 0f); mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_SpecularHighlights", 0f); mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        mat.SetFloat("_EnvironmentReflections", 0f); mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);

        var mi = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
        mi.isReadable = true;
        mi.animationType = ModelImporterAnimationType.Generic;
        mi.importAnimation = false; mi.importCameras = false; mi.importLights = false; mi.importBlendShapes = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Gorilla_V4"), mat);
        mi.SaveAndReimport();
        AssetDatabase.SaveAssets();
        log.AppendLine($"  material {MatPath}: base {tex?.width}px, fur default #{ColorUtility.ToHtmlStringRGB(furDefault)}");
    }

    [Serializable] class TintData { public float[] furColorSRGB; }

    // ------------------------------------------------------------------ замена модели
    static void Swap(GorillaFinalRig rig, GameObject asset, Transform scopeRoot, string who)
    {
        int playerLayer = LayerMask.NameToLayer("Player"), localHead = LayerMask.NameToLayer("LocalHead");
        var avatar = rig.transform;
        var oldModel = avatar.Find("Model");
        if (!oldModel) { log.AppendLine($"  ERROR {who}: no Model under {avatar.name}"); return; }
        var oldHead = oldModel.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name == "Head");
        Bounds oldHb = oldHead ? Baked(oldHead) : new Bounds(avatar.position + Vector3.up * 0.05f, Vector3.one * 0.3f);
        var oldBones = new HashSet<Transform>(oldModel.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(s => s.bones).Where(b => b));
        foreach (var b in oldBones.ToList()) for (var p = b.parent; p && p != oldModel; p = p.parent) oldBones.Add(p);

        // старое лицо-накладка (3D-глаза, рот, веки, брови Gorilla_Final) — у V4 своё лицо на костях
        foreach (var fr in oldModel.GetComponentsInChildren<Transform>(true).Where(t => t.name == "FaceReactions").ToList())
            Object.DestroyImmediate(fr.gameObject);

        // ---- новая модель
        var model = Object.Instantiate(asset).transform;
        model.name = "Model";
        model.SetParent(avatar, false);
        model.localPosition = Vector3.zero; model.localRotation = Quaternion.identity; model.localScale = Vector3.one;
        var map = model.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
        Transform B(string n) => map.TryGetValue(n, out var t) ? t : throw new Exception($"{who}: no bone {n}");
        float armLen = Vector3.Distance(B("Left_UpperArm").position, B("Left_LowerArm").position) + Vector3.Distance(B("Left_LowerArm").position, B("Left_Hand").position);
        model.localScale = Vector3.one * (ArmLength / armLen);
        Vector3 eyeMid = (B("Left_Eye").position + B("Right_Eye").position) * 0.5f;
        if (Vector3.Dot(eyeMid - B("Head").position, avatar.forward) < 0f) model.localRotation = Quaternion.Euler(0, 180, 0);
        eyeMid = (B("Left_Eye").position + B("Right_Eye").position) * 0.5f;
        model.position += avatar.position - eyeMid;
        eyeMid = (B("Left_Eye").position + B("Right_Eye").position) * 0.5f;
        float S = Vector3.Distance(B("Left_Eye").position, B("Right_Eye").position) / EyeSpacing;   // метров на ед. модели
        bool leftOk = Vector3.Dot(B("Left_Hand").position - avatar.position, avatar.right) < 0f;
        if (!leftOk) log.AppendLine($"  ERROR {who}: Left_Hand is on the right side");

        foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = playerLayer;
        SkinnedMeshRenderer body = null, head = null;
        foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.updateWhenOffscreen = false;
            smr.rootBone = B("Hips");
            smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.4f / Mathf.Max(0.01f, model.localScale.x));
            smr.sharedMaterials = Enumerable.Repeat(mat, smr.sharedMaterials.Length).ToArray();
            if (smr.name == "Body") body = smr;
            if (smr.name == "Head") { head = smr; smr.gameObject.layer = localHead; }
        }
        if (!body || !head) { log.AppendLine($"  ERROR {who}: Body/Head meshes not found"); return; }

        // ---- навесное: на кости с теми же именами
        var attachments = oldModel.GetComponentsInChildren<Transform>(true)
            .Where(t => t != oldModel && !oldBones.Contains(t) && !t.GetComponent<SkinnedMeshRenderer>() && t.parent && oldBones.Contains(t.parent)).ToList();
        int moved = 0;
        foreach (var t in attachments)
        {
            var target = map.TryGetValue(t.parent.name, out var nb) ? nb
                : t.parent.name.Contains("Head") || t.parent.name.Contains("Neck") || t.parent.name.Contains("Eye") ? B("Head") : B("Chest");
            t.SetParent(target, true); moved++;
        }

        // ---- ссылки компонентов: всё, что указывало внутрь старой модели, — на одноимённое в новой
        int remapped = 0;
        IEnumerable<Component> comps = scopeRoot
            ? scopeRoot.GetComponentsInChildren<Component>(true)
            : avatar.gameObject.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Component>(true));
        foreach (var c in comps)
        {
            if (!c || c.transform.IsChildOf(oldModel) || c is Transform) continue;
            var so = new SerializedObject(c); var it = so.GetIterator(); bool changed = false;
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference || !it.objectReferenceValue) continue;
                var o = it.objectReferenceValue;
                Transform ot = o is GameObject ogo ? ogo.transform : o is Component oc ? oc.transform : null;
                if (!ot || !ot.IsChildOf(oldModel)) continue;
                Object repl = null;
                if (ot == oldModel) repl = o is GameObject ? model.gameObject : (Object)model;
                else if (map.TryGetValue(ot.name, out var nt))
                    repl = o is GameObject ? nt.gameObject : o is Transform ? nt : (Object)nt.GetComponent(o.GetType());
                it.objectReferenceValue = repl; changed = true; remapped++;
            }
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
        }
        Object.DestroyImmediate(oldModel.gameObject);

        // ---- риг: голова, шея, руки
        rig.headBone = B("Head");
        rig.neckBone = B("Neck");
        rig.neckShare = 0.35f;
        rig.smoothBodyYaw = true;
        rig.eyeLocal = avatar.InverseTransformPoint(eyeMid);
        float palm = Vector3.Distance(B("Left_Hand").position, B("Left_MiddleProximal").position) * 0.55f;
        foreach (var (l, P, off) in new[] { (rig.left, "Left_", rotOffsetL), (rig.right, "Right_", rotOffsetR) })
        {
            l.upper = B(P + "UpperArm"); l.lower = B(P + "LowerArm"); l.hand = B(P + "Hand");
            l.thumbBase = B(P + "ThumbProximal"); l.fingerBase = B(P + "MiddleProximal");
            l.palmOffset = palm; l.rotationOffset = off;
        }
        rig.neutralFromBind = true;
        rig.mirrorRightFromLeft = true;
        EditorUtility.SetDirty(rig);

        // ---- пальцы: 3 на руке, хват — VRGrabber той же руки (у VR-игрока)
        var root = scopeRoot ? scopeRoot : PlayerRoot(avatar);
        var pose = root.GetComponentInChildren<VRHandPoseController>(true);
        if (pose)
        {
            pose.avatarRoot = avatar; pose.left.hand = B("Left_Hand"); pose.right.hand = B("Right_Hand");
            var grabbers = root.GetComponentsInChildren<VRGrabber>(true);
            pose.left.grabber = grabbers.FirstOrDefault(g => g.input == VRGrabber.GrabInput.LeftHandTrigger);
            pose.right.grabber = grabbers.FirstOrDefault(g => g.input == VRGrabber.GrabInput.RightHandTrigger);
            pose.wrapHeldItems = true;
            pose.fingerRadius = 0.017f * S;
            EditorUtility.SetDirty(pose);
        }
        foreach (var key in model.GetComponentsInChildren<Transform>(true).Where(t => t.name == "KeyTipTrigger"))
        {
            key.localPosition = Vector3.zero;
            var col = key.GetComponent<SphereCollider>(); if (col) col.radius = 0.018f / Mathf.Max(1e-4f, key.lossyScale.x);
        }

        // ---- шерсть: один материал, цвет — detail-картой
        var skin = root.GetComponentInChildren<PlayerSkinController>(true);
        if (skin)
        {
            skin.furRenderers = new Renderer[] { body, head };
            skin.furMaterial = null;
            skin.useDetailTint = true;
            if (!skin.isNetworkProxy) skin.furColor = furDefault;           // по умолчанию — фиолетовая, как на референсе
            EditorUtility.SetDirty(skin);
        }

        // ---- голос из рта (сетевая горилла): к новому рту
        Vector3 mouthPos = eyeMid + Vector3.down * (MouthDown * S) + avatar.forward * (MouthFwd * S);
        foreach (var mv in root.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Mouth_Voice"))
        { mv.SetParent(B("Head"), true); mv.position = mouthPos; }

        // ---- рот по голосу: кость Jaw (положительный угол — подбородок вниз)
        var go = rig.gameObject;
        var mouth = go.GetComponent<GorillaVoiceMouth>() ?? go.AddComponent<GorillaVoiceMouth>();
        var jaw = B("Jaw");
        mouth.jaw = jaw;
        mouth.jawAxis = (Quaternion.Inverse(jaw.rotation) * avatar.right).normalized;
        mouth.jawOpenAngle = 11f;                                          // 16° — рот «перекашивало» на низкополигональном лице
        mouth.mouthHole = null; mouth.mouthRenderers = new Renderer[0];
        EditorUtility.SetDirty(mouth);

        // ---- взгляд: кости глаз
        var gaze = go.GetComponent<GorillaEyeGaze>() ?? go.AddComponent<GorillaEyeGaze>();
        gaze.rig = rig;
        gaze.rotateEyeBones = true;
        gaze.lookAtHeldItem = true;
        gaze.left = new GorillaEyeGaze.Eye { anchor = B("Left_Eye") };
        gaze.right = new GorillaEyeGaze.Eye { anchor = B("Right_Eye") };
        gaze.maxYaw = 16f; gaze.maxPitch = 10f;
        gaze.wanderYaw = 3f; gaze.wanderPitch = 2f;                       // никого рядом — смотрит вперёд
        gaze.jitter = 1.0f;
        EditorUtility.SetDirty(gaze);

        // ---- моргание и эмоции: сплющивание глаз
        var emotes = go.GetComponent<GorillaFaceEmotes>() ?? go.AddComponent<GorillaFaceEmotes>();
        emotes.left = new GorillaFaceEmotes.EyeParts { eyeBone = B("Left_Eye"), squashAxis = UpAxis(B("Left_Eye"), avatar), side = -1f };
        emotes.right = new GorillaFaceEmotes.EyeParts { eyeBone = B("Right_Eye"), squashAxis = UpAxis(B("Right_Eye"), avatar), side = 1f };
        emotes.browRenderers = new Renderer[0];
        emotes.gaze = gaze;
        emotes.blinkInterval = new Vector2(2f, 6f);
        emotes.normal = GorillaFaceEmotes.DefaultNormal; emotes.strain = GorillaFaceEmotes.DefaultStrain;
        emotes.scared = GorillaFaceEmotes.DefaultScared; emotes.knockedOut = GorillaFaceEmotes.DefaultKnockedOut;
        var netAv = rig.GetComponentInParent<NetworkGorillaAvatar>(true);
        emotes.skin = netAv && netAv.skin ? netAv.skin : skin;
        EditorUtility.SetDirty(emotes);

        var fall = go.GetComponent<GorillaFallRagdoll>() ?? go.AddComponent<GorillaFallRagdoll>();
        fall.rig = rig;
        var breath = go.GetComponent<GorillaBreathing>() ?? go.AddComponent<GorillaBreathing>();
        breath.breathBone = B("Breath");
        EditorUtility.SetDirty(breath);

        // ---- головные уборы и цепь — по новой голове
        var newHb = Baked(head);
        int seated = SeatCosmetics(avatar, head, B("Neck"), S);

        int tris = body.sharedMesh.triangles.Length / 3 + head.sharedMesh.triangles.Length / 3;
        log.AppendLine($"  {who}: scale {model.localScale.x:F3} (S {S:F3}), attachments moved {moved}, refs remapped {remapped}, palm {palm:F3}, " +
                       $"cosmetics re-seated {seated}, head {newHb.size:F3}, tris {tris}, grabbers L {(pose && pose.left.grabber ? "ok" : "-")} R {(pose && pose.right.grabber ? "ok" : "-")}{(leftOk ? "" : " LEFT/RIGHT MISMATCH")}");
    }

    /// Посадка косметики на голову и шею V4 (абсолютные размеры — повторный запуск даёт то же самое):
    ///  • головной убор — по ширине головы, опущен до высоты, где череп становится шире внутреннего радиуса убора
    ///    (обхватывает голову, а не стоит на макушке);
    ///  • цепь — по ширине плеч V4, верх — у основания шеи.
    static int SeatCosmetics(Transform avatar, SkinnedMeshRenderer head, Transform neck, float S)
    {
        var cos = avatar.GetComponent<PlayerCosmetics>();
        if (!cos || cos.items == null) return 0;
        var m = new Mesh(); head.BakeMesh(m, true);
        var vs = m.vertices.Select(v => head.transform.TransformPoint(v)).ToArray();
        Object.DestroyImmediate(m);
        float top = vs.Max(v => v.y), bottom = vs.Min(v => v.y), h = top - bottom;
        var hb = new Bounds(vs[0], Vector3.zero); foreach (var v in vs) hb.Encapsulate(v);
        // центр черепа — по верхней четверти головы (морда и уши его не сдвигают)
        var crown = vs.Where(v => v.y > top - h * 0.25f).ToArray();
        float cx = crown.Average(v => v.x), cz = crown.Average(v => v.z);
        int n = 0;
        foreach (var item in cos.items.Where(i => i))
        {
            var slot = GameSession.SlotOf(item.name);
            var rs = item.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) continue;
            if (slot == GameSession.CosmeticSlot.Headwear)
            {
                // обод — на высоте 13 % роста головы ниже макушки (над маской грабителя), по обхвату черепа там
                float seat = top - h * 0.13f;
                var slab = vs.Where(v => Mathf.Abs(v.y - seat) < 0.012f)
                             .Select(v => new Vector2(v.x - cx, v.z - cz).magnitude).OrderBy(d => d).ToArray();
                float skullR = slab.Length >= 6 ? slab[(int)(slab.Length * 0.85f)] : hb.extents.x * 0.6f;
                var ib = Bounds(rs);
                item.transform.localScale *= skullR * 1.06f / Mathf.Max(0.005f, ib.extents.x * 0.88f);
                ib = Bounds(rs);
                item.transform.position += new Vector3(cx - ib.center.x, seat - 0.012f - ib.min.y, cz - ib.center.z);
                n++;
            }
            else if (slot == GameSession.CosmeticSlot.Neck)
            {
                var ib = Bounds(rs);
                item.transform.localScale *= 0.34f * S / Mathf.Max(0.01f, ib.size.x);
                ib = Bounds(rs);
                Vector3 nk = neck.position;
                item.transform.position += new Vector3(nk.x - ib.center.x, nk.y + 0.035f * S - ib.max.y, nk.z + 0.012f * S - ib.center.z);
                n++;
            }
        }
        return n;
    }

    /// Пересадить косметику на всех гориллах V4 (VR, сеть, ПК-гориллы в сценах) — без замены модели.
    [MenuItem("Tools/Heist/Player/Gorilla V4 Re-seat Cosmetics")]
    public static string ReseatAll()
    {
        var sb = new StringBuilder("[GorillaV4 re-seat]\n");
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty) return sb.AppendLine("ERROR: есть несохранённая сцена").ToString();
        var setup = EditorSceneManager.GetSceneManagerSetup();
        int Do(GorillaFinalRig rig)
        {
            var bones = rig.GetComponentsInChildren<Transform>(true);
            var head = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name == "Head");
            var neck = bones.FirstOrDefault(t => t.name == "Neck");
            var le = bones.FirstOrDefault(t => t.name == "Left_Eye"); var re = bones.FirstOrDefault(t => t.name == "Right_Eye");
            if (!head || !neck || !le || !re || !bones.Any(t => t.name == "Breath")) return 0;
            return SeatCosmetics(rig.transform, head, neck, Vector3.Distance(le.position, re.position) / EyeSpacing);
        }
        try
        {
            foreach (var path in new[] { VRPrefab, NetPrefab })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try { int c = root.GetComponentsInChildren<GorillaFinalRig>(true).Sum(Do); PrefabUtility.SaveAsPrefabAsset(root, path); sb.AppendLine($"  {Path.GetFileNameWithoutExtension(path)}: {c}"); }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            foreach (var path in new[] { HubPath, HeistPath })
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int c = Object.FindObjectsByType<GorillaFinalRig>(FindObjectsInactive.Include)
                    .Where(r => !(PrefabUtility.IsPartOfPrefabInstance(r) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(r) == VRPrefab)).Sum(Do);
                EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"  {scene.name}: {c}");
            }
        }
        finally { if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup); }
        return sb.ToString();
    }

    /// Корень игрока этой гориллы: самый верхний предок, в котором нет другой гориллы (ПК- и VR-игрок могут лежать рядом).
    static Transform PlayerRoot(Transform avatar)
    {
        var best = avatar;
        for (var t = avatar.parent; t; t = t.parent)
        {
            if (t.GetComponentsInChildren<GorillaFinalRig>(true).Length > 1) break;
            best = t;
        }
        return best;
    }

    /// Ось кости, которая в позе привязки смотрит вверх аватара (по ней сплющивается глаз при моргании).
    static int UpAxis(Transform bone, Transform avatar)
    {
        Vector3 u = Quaternion.Inverse(bone.rotation) * avatar.up;
        float ax = Mathf.Abs(u.x), ay = Mathf.Abs(u.y), az = Mathf.Abs(u.z);
        return ax > ay && ax > az ? 0 : ay > az ? 1 : 2;
    }

    static Bounds Bounds(Renderer[] rs) { var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b; }

    /// Высота поверхности головы на окружности радиуса r (вершины верхней половины запечённой головы).
    static float HeadSeat(SkinnedMeshRenderer head, Vector3 center, float r)
    {
        var m = new Mesh(); head.BakeMesh(m, true);
        var vs = m.vertices.Select(v => head.transform.TransformPoint(v)).ToArray();
        Object.DestroyImmediate(m);
        float midY = vs.Average(v => v.y);
        var ring = vs.Where(v => v.y > midY && Mathf.Abs(new Vector2(v.x - center.x, v.z - center.z).magnitude - r) < 0.02f).ToArray();
        return ring.Length >= 6 ? ring.Max(v => v.y) - 0.01f : float.NaN;
    }

    static Bounds Baked(SkinnedMeshRenderer smr)
    {
        var m = new Mesh(); smr.BakeMesh(m, true);
        var v = m.vertices; var b = new Bounds(smr.transform.TransformPoint(v[0]), Vector3.zero);
        foreach (var p in v) b.Encapsulate(smr.transform.TransformPoint(p));
        Object.DestroyImmediate(m); return b;
    }

    // ------------------------------------------------------------------ снимки → HubPreview/GorillaV4_*.png (+ копии в production/qa/evidence)
    public static string Shots()
    {
        var sb = new StringBuilder("[GorillaV4 shots]\n");
        Directory.CreateDirectory("HubPreview"); Directory.CreateDirectory("production/qa/evidence");
        var scene = EditorSceneManager.NewPreviewScene();
        var temps = new List<Object>();
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VRPrefab);
            var p = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            p.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var c in p.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            var rig = p.GetComponentInChildren<GorillaFinalRig>(true);
            var a = rig.transform;
            var bones = a.GetComponentsInChildren<Transform>(true);
            Transform B(string n) => bones.First(t => t.name == n);
            var smrs = a.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var mouth = rig.GetComponent<GorillaVoiceMouth>();
            var emotes = rig.GetComponent<GorillaFaceEmotes>();
            var gaze = rig.GetComponent<GorillaEyeGaze>();
            var pose = p.GetComponentInChildren<VRHandPoseController>(true);
            var cos = a.GetComponent<PlayerCosmetics>();
            if (cos && cos.items != null) foreach (var it in cos.items) if (it) it.SetActive(false);

            GameObject Add(string n) { var g = new GameObject(n); SceneManager.MoveGameObjectToScene(g, scene); temps.Add(g); return g; }
            var l1 = Add("Sun").AddComponent<Light>(); l1.type = LightType.Directional; l1.intensity = 1.25f; l1.transform.rotation = Quaternion.Euler(30, 150, 0);
            var l2 = Add("Fill").AddComponent<Light>(); l2.type = LightType.Directional; l2.intensity = 0.55f; l2.transform.rotation = Quaternion.Euler(15, -140, 0);
            var l3 = Add("Back").AddComponent<Light>(); l3.type = LightType.Directional; l3.intensity = 0.35f; l3.transform.rotation = Quaternion.Euler(20, 0, 0);
            var cam = Add("ShotCam").AddComponent<Camera>(); cam.scene = scene; cam.nearClipPlane = 0.01f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.62f, 0.7f, 0.82f);
            const int Size = 900;
            var rt = new RenderTexture(Size, Size, 24) { antiAliasing = 4 }; cam.targetTexture = rt;
            var tex = new Texture2D(Size, Size, TextureFormat.RGB24, false);

            void SetFur(Color c)
            {
                var t = PlayerSkinController.TintTexture(c); var blk = new MaterialPropertyBlock();
                foreach (var s in smrs) { s.GetPropertyBlock(blk); blk.SetTexture("_DetailAlbedoMap", t); s.SetPropertyBlock(blk); }
            }
            void Shot(string name, Vector3 pos, Vector3 look, float fov, bool mirror = false)
            {
                // в редакторе скиннинг от позы костей не пересчитывается — «запекаем» позу в обычные меши
                var baked = new List<GameObject>();
                foreach (var s in smrs)
                {
                    // BakeMesh отдаёт вершины в локальных осях рендерера — копия висит на нём же (масштаб модели учтён)
                    var m = new Mesh(); s.BakeMesh(m, true);
                    var g = new GameObject(s.name + "_Baked");
                    g.transform.SetParent(s.transform, false);
                    g.AddComponent<MeshFilter>().sharedMesh = m;
                    var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterials = s.sharedMaterials;
                    var blk = new MaterialPropertyBlock(); s.GetPropertyBlock(blk); mr.SetPropertyBlock(blk);
                    s.enabled = false; baked.Add(g); temps.Add(m);
                }
                cam.fieldOfView = fov;
                cam.transform.position = pos; cam.transform.LookAt(look);
                cam.Render(); cam.Render();
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0); tex.Apply();
                if (mirror)
                {
                    var px = tex.GetPixels32(); var o = new Color32[px.Length];
                    for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) o[y * Size + x] = px[y * Size + Size - 1 - x];
                    tex.SetPixels32(o); tex.Apply();
                }
                var png = tex.EncodeToPNG();
                File.WriteAllBytes($"HubPreview/GorillaV4_{name}.png", png);
                File.WriteAllBytes($"production/qa/evidence/gorilla_v4_{name}.png", png);
                sb.AppendLine($"  HubPreview/GorillaV4_{name}.png");
                foreach (var g in baked) Object.DestroyImmediate(g);
                foreach (var s in smrs) s.enabled = true;
            }

            Vector3 eye = (B("Left_Eye").position + B("Right_Eye").position) * 0.5f;
            Vector3 f = a.forward, r = a.right, up = Vector3.up;
            float S = Vector3.Distance(B("Left_Eye").position, B("Right_Eye").position) / EyeSpacing;
            Vector3 chest = B("Chest").position;
            if (emotes) emotes.PreviewPose(FaceEmote.Normal);
            if (gaze) gaze.PreviewLook(Vector3.forward, 0f);
            if (mouth) mouth.PreviewOpen(0f);
            SetFur(furDefault);

            Shot("1_front", eye + f * 1.6f - up * 0.15f, eye - up * 0.32f, 30f);
            Shot("2_side", eye + r * 1.6f + f * 0.2f - up * 0.15f, eye - up * 0.32f, 30f);
            Shot("3_back", eye - f * 1.6f - up * 0.15f, eye - up * 0.32f, 30f);
            Shot("4_face", eye + f * 0.55f, eye - up * 0.03f * S, 24f);
            Shot("5_mirror", eye + f * 1.2f, eye - up * 0.2f, 34f, true);     // так игрок видит себя в зеркале хаба
            if (gaze) gaze.PreviewLook(new Vector3(0.6f, 0.15f, 1f), 0f);
            Shot("6_look_side", eye + f * 0.55f, eye - up * 0.03f * S, 24f);
            if (gaze) gaze.PreviewLook(Vector3.forward, 0f);
            if (mouth) mouth.PreviewOpen(1f);
            Shot("7_mouth_open", eye + f * 0.55f - up * 0.04f, eye - up * 0.06f * S, 24f);
            if (mouth) mouth.PreviewOpen(0f);
            if (emotes) emotes.PreviewPose(FaceEmote.KnockedOut);
            Shot("8_blink", eye + f * 0.55f, eye - up * 0.03f * S, 24f);
            if (emotes) emotes.PreviewPose(FaceEmote.Scared);
            Shot("9_scared", eye + f * 0.55f, eye - up * 0.03f * S, 24f);
            if (emotes) emotes.PreviewPose(FaceEmote.Normal);
            // кулак и указка: руки вперёд (как на снимке «в зеркале» с поднятыми руками) — сгибаем пальцы и смотрим на кисть
            if (pose)
            {
                pose.SetPose(true, 1f, 1f); pose.SetPose(false, 1f, 0f);
                Vector3 lh = B("Left_Hand").position, rh = B("Right_Hand").position;
                Shot("10_fist_left", lh + f * 0.45f + up * 0.05f - r * 0.12f, lh - up * 0.06f * S, 26f);
                Shot("11_point_right", rh + f * 0.45f + up * 0.05f + r * 0.12f, rh - up * 0.06f * S, 26f);
                Shot("12_hands_side", lh - r * 0.5f + f * 0.25f, lh - up * 0.05f * S, 30f);
                pose.SetPose(true, 0f, 0f); pose.SetPose(false, 0f, 0f);
                Shot("13_open_hand", lh + f * 0.45f + up * 0.05f - r * 0.12f, lh - up * 0.06f * S, 26f);
            }
            // перекраска шерсти: оранжевая и голубая (серые грудь, лицо и кисти не меняются)
            SetFur(new Color(0.85f, 0.45f, 0.10f));
            Shot("14_color_orange", eye + f * 1.6f - up * 0.15f, eye - up * 0.32f, 30f);
            SetFur(new Color(0.25f, 0.55f, 0.95f));
            Shot("15_color_blue", eye + f * 1.6f - up * 0.15f, eye - up * 0.32f, 30f);
            SetFur(furDefault);
            // косметика: корона + маска грабителя
            if (cos && cos.items != null)
            {
                foreach (var it in cos.items) if (it) it.SetActive(it.name == "Crown" || it.name == "RobberMask");
                Shot("16_crown_mask", eye + f * 0.85f + r * 0.35f + up * 0.12f, eye, 30f);
                foreach (var it in cos.items) if (it) it.SetActive(it.name == "GoldChain");
                Shot("17_chain", eye + f * 1.0f - up * 0.1f, eye - up * 0.2f, 30f);
                foreach (var it in cos.items) if (it) it.SetActive(false);
            }
            RenderTexture.active = null; cam.targetTexture = null;
            Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
        }
        catch (Exception e) { sb.AppendLine("  ERROR shots: " + e); }
        finally
        {
            foreach (var t in temps) if (t) Object.DestroyImmediate(t);
            EditorSceneManager.ClosePreviewScene(scene);
        }
        return sb.ToString();
    }
}
