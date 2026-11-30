using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Одноразовый запуск: (1) угол челюсти 11° у ПК-гориллы в MainHub (сцена открыта в редакторе — правится через API),
/// (2) Tools/Heist/Player/Gorilla V4 Diagnostics. Ждёт выхода из Play Mode. Повтор не даёт метка Logs/…done.
/// </summary>
[InitializeOnLoad]
static class GorillaV4DiagRunOnce
{
    const string Done = "Logs/GorillaV4Diag.run4.done";
    static GorillaV4DiagRunOnce() => EditorApplication.update += Poll;
    static void Poll()
    {
        if (File.Exists(Done) || SessionState.GetBool("GorillaV4Diag", false)) { EditorApplication.update -= Poll; return; }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= Poll;
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) { File.WriteAllText("Logs/GorillaV4Diag.txt", "ERROR: unsaved scene — save it and run Tools/Heist/Player/Gorilla V4 Diagnostics"); return; }
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/MainHub.unity", OpenSceneMode.Single);
        int n = 0;
        foreach (var m in Object.FindObjectsByType<GorillaVoiceMouth>(FindObjectsInactive.Include).Where(m => m.jaw && !PrefabUtility.IsPartOfPrefabInstance(m)))
        { m.jawOpenAngle = 11f; EditorUtility.SetDirty(m); n++; }
        if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
        Debug.Log($"[GorillaV4] MainHub jaw angle 11° on {n} gorilla(s)");
        GorillaV4Diag.Start();
    }
}
