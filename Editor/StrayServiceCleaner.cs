#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The battle services create themselves while the game runs and belong to no scene. When one is left behind in a scene that is
/// being edited (made while play mode shut down, or once saved into the scene by accident), it is taken out again.
/// </summary>
[InitializeOnLoad]
internal static class StrayServiceCleaner
{
    static StrayServiceCleaner()
    {
        EditorApplication.playModeStateChanged += change => { if (change == PlayModeStateChange.EnteredEditMode) CleanAll(); };
        EditorSceneManager.sceneOpened += (scene, mode) => Clean(scene);
        EditorSceneManager.sceneSaving += (scene, path) => Clean(scene);
        EditorApplication.hierarchyChanged += CleanSoon;
        EditorApplication.delayCall += CleanAll;
    }

    // Catches whatever appears later, at any moment the scene is only being edited.
    private static void CleanSoon()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode) CleanAll();
    }

    private static void CleanAll()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++) Clean(SceneManager.GetSceneAt(i));
    }

    private static void Clean(Scene scene)
    {
        if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode || !scene.IsValid() || !scene.isLoaded) return;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!IsService(root)) continue;
            Debug.Log($"[StrayServiceCleaner] Removed '{root.name}' from the scene '{scene.name}'. The game creates it by itself when it is needed.");
            Object.DestroyImmediate(root);
            EditorSceneManager.MarkSceneDirty(scene);
        }
    }

    private static bool IsService(GameObject root) =>
        root.transform.childCount == 0 && root.GetComponents<Component>().Length == 2 && !PrefabUtility.IsPartOfPrefabInstance(root) &&
        (root.GetComponent<MilitaryCommanderAssignmentService>() != null || root.GetComponent<GameInteractionStateService>() != null || root.GetComponent<BattleRecoveryHoldingService>() != null);
}
#endif
