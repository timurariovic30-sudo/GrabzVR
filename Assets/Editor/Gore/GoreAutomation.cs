using System.IO;
using UnityEditor;

/// <summary>
/// Запуск инструментов расчленёнки «снаружи» (скриптом или агентом), пока проект открыт в редакторе
/// (batchmode в это время недоступен): создайте пустой файл-запрос — редактор выполнит его и удалит.
///  • Logs/GoreBuild.request      → Tools/Gore/Build Gore Test (отчёт Logs/GoreBuild.txt);
///  • Logs/GorePlayCheck.request  → Tools/Gore/Play Check (отчёт Logs/GorePlayCheck.txt);
///  • Logs/GoreStopPlay.request   → выйти из Play Mode (если игру оставили запущенной).
/// Проверка файлов раз в 1.5 с — нагрузки нет. Unity перекомпилирует скрипты только когда окно редактора в фокусе.
/// </summary>
[InitializeOnLoad]
static class GoreAutomation
{
    const string BuildRequest = "Logs/GoreBuild.request";
    const string PlayCheckRequest = "Logs/GorePlayCheck.request";
    const string StopPlayRequest = "Logs/GoreStopPlay.request";
    static double next;

    static GoreAutomation() => EditorApplication.update += Poll;

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 1.5;
        if (EditorApplication.isPlaying && File.Exists(StopPlayRequest))
        {
            File.Delete(StopPlayRequest);
            EditorApplication.ExitPlaymode();
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (File.Exists(StopPlayRequest)) File.Delete(StopPlayRequest);
        if (File.Exists(BuildRequest))
        {
            File.Delete(BuildRequest);
            GoreSceneBuilder.Run(false);
            return;
        }
        if (File.Exists(PlayCheckRequest))
        {
            File.Delete(PlayCheckRequest);
            GorePlayCheck.Start();
        }
    }
}
