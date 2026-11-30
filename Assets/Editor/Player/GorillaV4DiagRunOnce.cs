using System.IO;
using UnityEditor;

/// <summary>
/// Одноразовый запуск Tools/Heist/Player/Gorilla V4 Diagnostics после перекомпиляции: если редактор в Play Mode,
/// ждёт выхода из него. Повтор не даёт метка Logs/…done.
/// </summary>
[InitializeOnLoad]
static class GorillaV4DiagRunOnce
{
    const string Done = "Logs/GorillaV4Diag.run2.done";
    static GorillaV4DiagRunOnce() => EditorApplication.update += Poll;
    static void Poll()
    {
        if (File.Exists(Done) || SessionState.GetBool("GorillaV4Diag", false)) { EditorApplication.update -= Poll; return; }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorApplication.update -= Poll;
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));
        GorillaV4Diag.Start();
    }
}
