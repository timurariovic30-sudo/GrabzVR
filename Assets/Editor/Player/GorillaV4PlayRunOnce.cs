using System.IO;
using UnityEditor;

/// <summary>
/// Одноразовый запуск Tools/Heist/Player/Gorilla V4 Play Check в открытом редакторе (после перекомпиляции).
/// Сам себя не удаляет (удаление во время Play Mode вызвало бы перекомпиляцию) — повтор не даёт метка Logs/…done.
/// </summary>
[InitializeOnLoad]
static class GorillaV4PlayRunOnce
{
    const string Done = "Logs/GorillaV4PlayCheck.run1.done";

    static GorillaV4PlayRunOnce() => EditorApplication.delayCall += Run;

    static void Run()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { EditorApplication.delayCall += Run; return; }
        if (File.Exists(Done) || EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool("GorillaV4PlayCheck", false)) return;
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));
        GorillaV4PlayCheck.Start();
    }
}
