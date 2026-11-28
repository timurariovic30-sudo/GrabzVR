using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// Play в редакторе всегда начинается с лобби (MainHub), какая бы сцена ни была открыта —
/// как в настоящей игре. Выключить, чтобы тестировать открытую сцену напрямую:
/// Tools/Heist/Play From Lobby (галочка, хранится на этом ПК).
/// </summary>
[InitializeOnLoad]
static class PlayFromLobby
{
    const string Menu = "Tools/Heist/Play From Lobby";
    const string Pref = "GrabzVR.PlayFromLobby";
    const string Lobby = "Assets/Scenes/MainHub.unity";

    static PlayFromLobby() => EditorApplication.delayCall += Apply;

    static bool Enabled => EditorPrefs.GetBool(Pref, true);

    static void Apply()
    {
        EditorSceneManager.playModeStartScene = Enabled ? AssetDatabase.LoadAssetAtPath<SceneAsset>(Lobby) : null;
        Menu_Validate();
    }

    [MenuItem(Menu)]
    static void Toggle()
    {
        EditorPrefs.SetBool(Pref, !Enabled);
        Apply();
    }

    [MenuItem(Menu, true)]
    static bool Menu_Validate()
    {
        UnityEditor.Menu.SetChecked(Menu, Enabled);
        return true;
    }
}
