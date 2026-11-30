using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Одноразовый запуск в открытом редакторе (batchmode недоступен, пока проект открыт): после перекомпиляции
/// выполняет Tools/Heist/Player/Gorilla V4 Preview, пишет отчёт в Logs/GorillaV4Swap.txt и удаляет себя.
/// </summary>
[InitializeOnLoad]
static class GorillaV4RunOnce
{
    const string Self = "Assets/Editor/Player/GorillaV4RunOnce.cs";
    const string Done = "Logs/GorillaV4Swap.run2.done";

    static GorillaV4RunOnce() => EditorApplication.delayCall += Run;

    static void Run()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { EditorApplication.delayCall += Run; return; }
        if (File.Exists(Done) || EditorApplication.isPlayingOrWillChangePlaymode) { AssetDatabase.DeleteAsset(Self); return; }
        File.WriteAllText(Done, System.DateTime.Now.ToString("s"));
        string result;
        try { result = GorillaV4Swap.Shots(); }
        catch (System.Exception e) { result = "EXCEPTION " + e; }
        File.WriteAllText("Logs/GorillaV4Swap.txt", result);
        Debug.Log(result);
        AssetDatabase.DeleteAsset(Self);
    }
}
