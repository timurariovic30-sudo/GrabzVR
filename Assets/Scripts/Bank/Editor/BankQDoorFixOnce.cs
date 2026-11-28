using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Одноразовый запуск Tools/Heist/Bank/Fix BankQ Doors после перекомпиляции (2026-11-28): чинит двери банка,
/// возвращает открытую до этого сцену и удаляет сам себя. Если в открытой сцене есть несохранённые правки — ничего не делает
/// и ждёт следующей перекомпиляции (чтобы не потерять чужую работу).
/// </summary>
[InitializeOnLoad]
static class BankQDoorFixOnce
{
    const string Self = "Assets/Scripts/Bank/Editor/BankQDoorFixOnce.cs";

    static BankQDoorFixOnce() => EditorApplication.delayCall += Run;

    static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) { EditorApplication.delayCall += Run; return; }
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            if (EditorSceneManager.GetSceneAt(i).isDirty)
            {
                Debug.LogWarning("[BankQDoorFixOnce] в открытой сцене есть несохранённые правки — двери банка не трогаю. Сохраните сцену, и запуск повторится после перекомпиляции (или Tools/Heist/Bank/Fix BankQ Doors).");
                return;
            }
        string back = EditorSceneManager.GetActiveScene().path;
        try { EditorApplication.ExecuteMenuItem("Tools/Heist/Bank/Fix BankQ Doors"); }
        catch (System.Exception e) { Debug.LogException(e); return; }
        if (!string.IsNullOrEmpty(back) && back != EditorSceneManager.GetActiveScene().path) EditorSceneManager.OpenScene(back, OpenSceneMode.Single);
        AssetDatabase.DeleteAsset(Self);
        Debug.Log("[BankQDoorFixOnce] готово, скрипт удалён");
    }
}
