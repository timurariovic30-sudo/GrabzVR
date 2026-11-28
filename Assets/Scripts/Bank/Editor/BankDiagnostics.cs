using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fusion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools/Heist/Bank/Diagnose + Clear Doorways (идемпотентный, только HeistLevel_Test).
///  • Проёмы: для каждого дверного проёма модульного кита (Bank_WallDoor_*) ищет твёрдые коллайдеры,
///    которые стоят в проходе (проём ± 1.2 м по обе стороны). Мебель и декор из старых корней
///    (HeistMap, BankDecor, BankDetail) прячет (SetActive(false), не удаляет); сетевые объекты, лут,
///    кнопки, стены и всё внутри BankQ только пишет в отчёт.
///  • Отчёт производительности и картинки: рендеры, треугольники, свет и тени, камеры, частицы,
///    старая геометрия, которая перекрывается с BankQ (мерцание поверхностей), битые материалы.
/// Отчёт: Logs/BankDiag.txt.
/// </summary>
public static class BankDiagnostics
{
    const string ScenePath = "Assets/Scenes/HeistLevel_Test.unity";
    public const string ReportPath = "Logs/BankDiag.txt";
    static readonly string[] OldRoots = { "HeistMap", "BankDecor", "BankDetail" };

    [MenuItem("Tools/Heist/Bank/Diagnose + Clear Doorways")]
    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var log = new StringBuilder("[BankDiag] " + System.DateTime.Now + "\n");
        int hidden = ClearDoorways(log);
        Report(log);
        if (hidden > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) log.AppendLine("ERROR: save failed");
        }
        File.WriteAllText(ReportPath, log.ToString());
        Debug.Log(log.ToString());
    }

    static string PathOf(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }
    static Transform RootOf(Transform t) { while (t.parent) t = t.parent; return t; }

    // ------------------------------------------------------------------ проёмы
    static int ClearDoorways(StringBuilder log)
    {
        var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude);
        var walls = all.Where(t => t.name.StartsWith("Bank_WallDoor_") && t.GetComponentInChildren<Renderer>()).ToList();
        // одна и та же стена может встретиться как корень и как меш — берём верхние
        walls = walls.Where(w => !walls.Any(o => o != w && w.IsChildOf(o))).ToList();
        var colliders = Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude).Where(c => c.enabled && !c.isTrigger).ToArray();
        Physics.SyncTransforms();
        log.AppendLine($"== Doorways: {walls.Count}");
        var toHide = new HashSet<GameObject>();
        foreach (var w in walls)
        {
            bool big = w.name.Contains("4x7");
            float ow = big ? 2.8f : 2.0f, ot = big ? 3.6f : 2.8f;
            var s = w.lossyScale;
            // проход в локальных координатах стены (x — вдоль стены, z — сквозь неё)
            var half = new Vector3(ow / 2f - 0.15f, (ot - 0.3f) / 2f, 1.2f);
            var center = new Vector3(0, 0.15f + (ot - 0.3f) / 2f + 0.05f, 0);
            var hits = new List<Collider>();
            foreach (var c in colliders)
            {
                if (c.transform.IsChildOf(w)) continue;
                if (!OverlapsLocalBox(w, center, half, c.bounds)) continue;
                hits.Add(c);
            }
            if (hits.Count == 0) continue;
            log.AppendLine($"  {PathOf(w)} @ {w.position}:");
            foreach (var c in hits)
            {
                var t = c.transform;
                string why = Classify(t, c, out bool hide);
                log.AppendLine($"     {(hide ? "HIDE" : "keep")}  {PathOf(t)}  [{why}] size {c.bounds.size}");
                if (hide) toHide.Add(t.gameObject);
            }
        }
        foreach (var go in toHide) { Undo.RecordObject(go, "Clear doorway"); go.SetActive(false); }
        log.AppendLine($"  hidden in doorways: {toHide.Count}");
        return toHide.Count;
    }

    static string Classify(Transform t, Collider c, out bool hide)
    {
        hide = false;
        if (t.GetComponentInParent<NetworkObject>(true)) return "network object (door/loot/button)";
        if (t.GetComponentInParent<LootItem>(true)) return "loot";
        if (t.GetComponentInParent<PushButton>(true)) return "button";
        if (t.gameObject.layer == LayerMask.NameToLayer("Player")) return "player";
        var root = RootOf(t).name;
        var b = c.bounds;
        if (b.size.y < 0.25f) return "floor/step";
        if (t.name.StartsWith("Bank_Wall") || t.name.Contains("Wall")) return "wall";
        if (root == "BankQ") return "inside BankQ (new layout, check by eye)";
        if (!OldRoots.Contains(root)) return "other root " + root;
        if (b.size.x > 6f || b.size.z > 6f || b.size.y > 4.5f) return "big old geometry (check by eye)";
        hide = true;
        return "old prop in new doorway";
    }

    static bool OverlapsLocalBox(Transform w, Vector3 center, Vector3 half, Bounds b)
    {
        Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            var p = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
            var l = w.InverseTransformPoint(p);
            l = Vector3.Scale(l, w.lossyScale);     // в метрах
            mn = Vector3.Min(mn, l); mx = Vector3.Max(mx, l);
        }
        var lo = center - half; var hi = center + half;
        return mn.x < hi.x && mx.x > lo.x && mn.y < hi.y && mx.y > lo.y && mn.z < hi.z && mx.z > lo.z;
    }

    // ------------------------------------------------------------------ отчёт
    static void Report(StringBuilder log)
    {
        var rs = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).Where(r => r.enabled).ToArray();
        long tris = 0;
        var byRoot = new Dictionary<string, (int n, long tris)>();
        foreach (var r in rs)
        {
            long t = 0;
            if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh)
                for (int i = 0; i < mf.sharedMesh.subMeshCount; i++) t += mf.sharedMesh.GetIndexCount(i) / 3;
            else if (r is SkinnedMeshRenderer smr && smr.sharedMesh) t = smr.sharedMesh.triangles.Length / 3;
            tris += t;
            var k = RootOf(r.transform).name;
            byRoot.TryGetValue(k, out var v); byRoot[k] = (v.n + 1, v.tris + t);
        }
        log.AppendLine($"== Render: {rs.Length} renderers, {tris:N0} triangles, materials {rs.SelectMany(r => r.sharedMaterials).Where(m => m).Distinct().Count()}");
        foreach (var kv in byRoot.OrderByDescending(k => k.Value.tris)) log.AppendLine($"   {kv.Key}: {kv.Value.n} renderers, {kv.Value.tris:N0} tris");

        var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude).Where(l => l.enabled).ToArray();
        log.AppendLine($"== Lights: {lights.Length} (shadows: {lights.Count(l => l.shadows != LightShadows.None)})");
        foreach (var l in lights.Where(l => l.shadows != LightShadows.None)) log.AppendLine($"   shadow: {PathOf(l.transform)} {l.type}");
        var cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude).Where(c => c.enabled).ToArray();
        log.AppendLine($"== Cameras enabled: {cams.Length}");
        foreach (var c in cams) log.AppendLine($"   {PathOf(c.transform)} target={(c.targetTexture ? c.targetTexture.name : "screen")}");
        var ps = Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude);
        log.AppendLine($"== Particle systems: {ps.Length}, max particles total {ps.Sum(p => p.main.maxParticles)}");
        log.AppendLine($"== Rigidbodies: {Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Exclude).Length}, colliders: {Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude).Length}");
        log.AppendLine($"== Reflection probes: {Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude).Length}");

        // битые материалы
        int broken = 0;
        foreach (var r in rs)
            foreach (var m in r.sharedMaterials)
                if (m == null || m.shader == null || m.shader.name.Contains("InternalErrorShader") || !m.shader.isSupported)
                { if (broken++ < 30) log.AppendLine($"   BROKEN material on {PathOf(r.transform)}: {(m ? m.name + " / " + m.shader?.name : "null")}"); }
        log.AppendLine($"== Broken materials: {broken}");

        // старая геометрия внутри BankQ (два слоя пола/стен → мерцание)
        var bankQ = rs.Where(r => RootOf(r.transform).name == "BankQ").ToArray();
        if (bankQ.Length > 0)
        {
            var qb = bankQ[0].bounds; foreach (var r in bankQ) qb.Encapsulate(r.bounds);
            qb.Expand(-0.5f);
            log.AppendLine($"== BankQ bounds {qb.min} .. {qb.max}");
            foreach (var root in OldRoots)
            {
                var inside = rs.Where(r => RootOf(r.transform).name == root && qb.Intersects(r.bounds)).ToArray();
                log.AppendLine($"   old '{root}' renderers overlapping BankQ: {inside.Length}");
                foreach (var r in inside.OrderByDescending(r => r.bounds.size.x * r.bounds.size.z).Take(25))
                    log.AppendLine($"      {PathOf(r.transform)} size {r.bounds.size} at {r.bounds.center}");
            }
        }
    }
}
