using QuoridorAI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 상단 메뉴 Quoridor > ... 에서 학습 씬 생성 / Player 2 에 RL 브레인 추가
public static class QuoridorRLMenu
{
    const string TrainingScenePath = "Assets/Scenes/QuoridorTraining.unity";

    [MenuItem("Quoridor/Create RL Training Scene")]
    static void CreateTrainingScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var cam = new GameObject("Main Camera");
        cam.tag = "MainCamera";
        var camera = cam.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.1f, 0.1f, 0.12f);

        var go = new GameObject("QuoridorTraining");
        go.AddComponent<QuoridorTrainingManager>();

        EditorSceneManager.SaveScene(scene, TrainingScenePath);
        Selection.activeGameObject = go;
        Debug.Log($"[Quoridor RL] 학습 씬을 만들었습니다: {TrainingScenePath}");
    }

    [MenuItem("Quoridor/Add RL Brain To Player 2")]
    static void AddBrainToPlayer2()
    {
        foreach (var pm in Object.FindObjectsOfType<PlayerMovement>())
        {
            if (pm.playerNumber != 2) continue;

            var brain = pm.GetComponent<QuoridorRLBrain>();
            if (brain == null) brain = Undo.AddComponent<QuoridorRLBrain>(pm.gameObject);
            Selection.activeGameObject = pm.gameObject;
            EditorGUIUtility.PingObject(pm.gameObject);
            Debug.Log("[Quoridor RL] Player 2 에 QuoridorRLBrain 을 추가했습니다. Inspector 에서 .onnx 모델을 연결한 뒤 씬을 저장하세요.");
            return;
        }
        Debug.LogWarning("[Quoridor RL] 열린 씬에서 playerNumber = 2 인 PlayerMovement 를 찾지 못했습니다. 게임 씬(SampleScene)을 연 뒤 다시 실행하세요.");
    }
}
