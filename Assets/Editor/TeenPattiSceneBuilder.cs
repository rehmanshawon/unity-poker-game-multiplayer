using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the clean, self-contained TeenPatti.unity scene and registers it
/// at index 0 in EditorBuildSettings for instant WebGL play.
/// </summary>
public static class TeenPattiSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/TeenPatti.unity";

    [MenuItem("Tools/TeenPatti/Setup Scene & Build Settings")]
    public static void SetupSceneAndBuildSettings()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.backgroundColor = new Color(0.04f, 0.18f, 0.11f, 1f);
            cam.orthographic = true;
        }

        GameObject uiObj = new GameObject("TeenPattiUIManager");
        uiObj.AddComponent<TeenPattiUIManager>();

        SocketIOManager.EnsureExists();

        EditorSceneManager.SaveScene(scene, ScenePath);

        EditorBuildSettings.scenes = new[]
        {
            new EditorBuildSettingsScene(ScenePath, true)
        };

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[TeenPattiSceneBuilder] Created Assets/Scenes/TeenPatti.unity and set it to Build Index 0.");
    }
}
