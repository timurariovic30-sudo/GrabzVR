using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Двери банка после переноса в BankQ (Tools/Heist/Bank/Fix BankQ Doors). Идемпотентный, трогает только двери:
///  • 5 сетевых дверей (ServiceDoor_A/B_Net, RoomDoor_*_Net): корень стоял в центре проёма, а петля у старых дверей —
///    на левом краю створки, поэтому створка закрывала половину проёма (рядом можно было просто пройти, взлом не нужен).
///    Теперь петля — на краю проёма, створка растянута на всю ширину и высоту проёма кита, кнопки — на стене рядом.
///  • круглая дверь хранилища: центр считался по всем рендерам (с лампой и табличкой) → диск уезжал на ~1 м от рамы
///    и сбоку оставалась щель. Теперь центр — по рендерам самой двери (под Hinge).
///  • кнопки хранилища GatePlate_Hall («ВЗЛОМ») и GatePlate_Vault («ДВЕРЬ») были спрятаны вместе со старой геометрией —
///    хранилище нельзя было открыть. Теперь они на стене VaultWallN по обе стороны и включены.
/// Вызывается и из BankQIntegration.PlaceDoors.
/// </summary>
public static class BankQDoorFix
{
    const string ScenePath = "Assets/Scenes/HeistLevel_Test.unity";
    const float FL = BankQuaterniusBuilder.FL;

    // проёмы модульного кита (build_bank_modular.py): Bank_WallDoor_4x7 — 2.8 × 3.6, Bank_WallDoor_4x3_5 — 2.0 × 2.8
    static readonly (string door, string anchor, float w, float h)[] Doors =
    {
        ("ServiceDoor_A_Net", "ServiceDoorA", 2.8f, 3.6f),
        ("ServiceDoor_B_Net", "ServiceDoorB", 2.8f, 3.6f),
        ("RoomDoor_Director_Net", "RoomDoor_Director", 2.0f, 2.8f),
        ("RoomDoor_BreakRoom_Net", "RoomDoor_BreakRoom", 2.0f, 2.8f),
        ("RoomDoor_ServerRoom_Net", "RoomDoor_ServerRoom", 2.0f, 2.8f),
    };

    [MenuItem("Tools/Heist/Bank/Fix BankQ Doors")]
    static void Menu()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var log = new StringBuilder("[BankQDoorFix]\n");
        Apply(log);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorApplication.ExecuteMenuItem("Tools/Fusion/Scene/Bake Scene Objects");
        if (!EditorSceneManager.SaveScene(scene)) log.AppendLine("  ERROR: save failed");
        Debug.Log(log.ToString());
    }

    /// Применить к открытой сцене. Возвращает трансформы, которые надо считать «расставленными» (для HideLeftovers).
    public static Transform[] Apply(StringBuilder log)
    {
        var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
        var bank = all.FirstOrDefault(t => t.parent == null && t.name == "BankQ");
        if (!bank) { log.AppendLine("  ERROR: BankQ not in scene"); return new Transform[0]; }
        var anchors = bank.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Anchor_"))
                          .GroupBy(t => t.name.Substring(7)).ToDictionary(g => g.Key, g => g.First());
        var placed = new System.Collections.Generic.List<Transform>();

        foreach (var (doorName, anchorName, w, h) in Doors)
        {
            var door = all.FirstOrDefault(t => t.name == doorName && t.GetComponent<NetworkVaultDoor>());
            if (!door || !anchors.TryGetValue(anchorName, out var a)) { log.AppendLine($"  ERROR: {doorName} or anchor {anchorName} missing"); continue; }
            FitDoor(door, a, w, h, log);
            placed.Add(door);
        }

        var vd = all.FirstOrDefault(t => t.name == "VaultDoor_Net" && t.GetComponent<NetworkVaultDoor>());
        if (vd && anchors.TryGetValue("VaultDoor", out var va)) { CenterVaultDoor(vd, va.position, log); placed.Add(vd); }
        else log.AppendLine("  ERROR: VaultDoor_Net or Anchor_VaultDoor missing");

        // кнопки хранилища: на стену VaultWallN (x 23.6…24.4, z 27…28), снаружи — «ВЗЛОМ», внутри — «ДВЕРЬ»
        placed.AddRange(PlacePlate(all, "GatePlate_Hall", new Vector3(23.58f, FL + 1.3f, 27.5f), Vector3.left, log));
        placed.AddRange(PlacePlate(all, "GatePlate_Vault", new Vector3(24.42f, FL + 1.3f, 27.5f), Vector3.right, log));
        Physics.SyncTransforms();
        return placed.ToArray();
    }

    static void FitDoor(Transform door, Transform anchor, float w, float h, StringBuilder log)
    {
        var hinge = door.Find("Hinge");
        var leaf = hinge ? hinge.Find("Leaf") : null;
        if (!hinge || !leaf) { log.AppendLine($"  ERROR: {door.name} without Hinge/Leaf"); return; }
        Undo.RecordObject(door, "Fix door"); Undo.RecordObject(hinge, "Fix door");

        // створка в координатах петли: левый край у 0.02, правый у span − 0.02 (так её строили BankDoors / BankServiceWing)
        float right = leaf.localPosition.x + leaf.localScale.x / 2f;
        float top = leaf.localPosition.y + leaf.localScale.y / 2f;
        float span = right + 0.02f;
        bool firstTime = Mathf.Approximately(hinge.localScale.x, 1f);

        var rot = Quaternion.Euler(0, anchor.eulerAngles.y, 0);
        door.SetPositionAndRotation(anchor.position - rot * Vector3.right * (w / 2f), rot);
        hinge.localPosition = Vector3.zero;
        hinge.localScale = new Vector3((w - 0.02f) / right, (h - 0.02f) / top, 1f);

        if (firstTime)
        {
            // кнопки, лампа и табличка — дети корня, стояли от старой ширины: переносим к краю нового проёма
            foreach (Transform c in door)
            {
                if (c == hinge) continue;
                Undo.RecordObject(c, "Fix door");
                var p = c.localPosition;
                if (c.name == "DoorStatus") { p.x = w / 2f; p.y = Mathf.Max(p.y, h + 0.3f); }
                else if (p.x > span * 0.75f) p.x += w - span;
                c.localPosition = p;
            }
        }
        log.AppendLine($"  {door.name}: hinge at opening edge, leaf {w:0.00}×{h:0.00} (scale {hinge.localScale.x:0.00}, {hinge.localScale.y:0.00})");
    }

    static void CenterVaultDoor(Transform vd, Vector3 target, StringBuilder log)
    {
        Undo.RecordObject(vd, "Fix vault door");
        vd.rotation = Quaternion.Euler(0, 90f, 0);
        Physics.SyncTransforms();
        var hinge = vd.Find("Hinge");
        var rs = (hinge ? hinge : vd).GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
        if (rs.Length == 0) { log.AppendLine("  ERROR: vault door has no renderers"); return; }
        var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
        vd.position += target - b.center;
        log.AppendLine($"  vault door disc centred: was {b.center}, now {target} (size {b.size.x:0.00}×{b.size.y:0.00}×{b.size.z:0.00})");
    }

    static Transform[] PlacePlate(Transform[] all, string name, Vector3 pos, Vector3 facing, StringBuilder log)
    {
        var plate = all.FirstOrDefault(t => t.name == name && t.GetComponentInChildren<PushButton>(true));
        if (!plate) { log.AppendLine($"  ERROR: {name} not found"); return new Transform[0]; }
        Undo.RecordObject(plate, "Fix vault button"); Undo.RecordObject(plate.gameObject, "Fix vault button");
        // плиту строили лицом в −Z (снаружи) / +Z (внутри) и потом только переносили. Поворачиваем один раз —
        // пока она ещё не на новом месте, — чтобы повторный запуск не крутил её дальше.
        var built = name == "GatePlate_Hall" ? Vector3.back : Vector3.forward;
        bool alreadyPlaced = plate.gameObject.activeSelf && (plate.position - pos).sqrMagnitude < 0.01f;
        if (!alreadyPlaced) plate.rotation = Quaternion.FromToRotation(built, facing) * plate.rotation;
        plate.position = pos;
        plate.gameObject.SetActive(true);
        log.AppendLine($"  {name}: at {pos}, facing {facing}, active{(alreadyPlaced ? " (already placed)" : "")}");
        return new[] { plate };
    }
}
