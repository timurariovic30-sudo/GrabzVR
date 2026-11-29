using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Одноразовый запуск Tools/Heist/Player/Swap To Gorilla V4 в открытом редакторе (batchmode недоступен, пока
/// проект открыт). Выполняется после перекомпиляции, пишет отчёт в Logs/GorillaV4Swap.txt и удаляет себя.
/// </summary>
[InitializeOnLoad]
static class GorillaV4RunOnce
{
    const string Self = "Assets/Editor/Player/GorillaV4RunOnce.cs";
    const string Done = "Logs/GorillaV4Swap.run1.done";

    static GorillaV4RunOnce() => EditorApplication.delayCall += Run;

    static void Run()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { EditorApplication.delayCall += Run; return; }
        if (File.Exists(Done)) { AssetDatabase.DeleteAsset(Self); return; }
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            File.WriteAllText("Logs/GorillaV4Swap.txt", "SKIPPED: редактор в Play Mode — запустите Tools/Heist/Player/Swap To Gorilla V4 вручную");
            File.WriteAllText(Done, "skipped");
            AssetDatabase.DeleteAsset(Self);
            return;
        }
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));   // до запуска: даже при сбое не повторится
        string result;
        try { result = GorillaV4Swap.Run(); }
        catch (System.Exception e) { result = "EXCEPTION " + e; }
        File.WriteAllText("Logs/GorillaV4Swap.txt", result);
        Debug.Log(result);
        AssetDatabase.DeleteAsset(Self);
    }
}
