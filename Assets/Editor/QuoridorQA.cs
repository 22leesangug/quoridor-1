using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Reproducible Unity-only scene audit and Windows build.
public static class QuoridorQA
{
    [MenuItem("Quoridor/QA/Build Windows")]
    public static void Build()
    {
        string output = Environment.GetEnvironmentVariable("QUORIDOR_BUILD_PATH");
        if (string.IsNullOrEmpty(output)) output = "Builds/Quoridor/Quoridor.exe";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = output,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        Debug.Log("QA_BUILD: " + report.summary.result + ", errors=" + report.summary.totalErrors);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Windows build failed");
    }

    [MenuItem("Quoridor/QA/Audit Scenes")]
    public static void Audit()
    {
        foreach (var entry in EditorBuildSettings.scenes.Where(s => s.enabled))
        {
            var scene = EditorSceneManager.OpenScene(entry.path);
            foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (missing > 0) Debug.LogWarning("QA_MISSING: " + entry.path + "/" + t.name + " = " + missing);
                var scaler = t.GetComponent<CanvasScaler>();
                if (scaler != null) Debug.Log("QA_CANVAS: " + entry.path + "/" + t.name + " " + scaler.uiScaleMode);
                var button = t.GetComponent<Button>();
                if (button != null)
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                {
                    var target = button.onClick.GetPersistentTarget(i);
                    string method = button.onClick.GetPersistentMethodName(i);
                    if (target == null || target.GetType().GetMethod(method) == null)
                        Debug.LogWarning("QA_BROKEN_BUTTON: " + entry.path + "/" + t.name + " -> " + method);
                }
            }
        }
    }

    [MenuItem("Quoridor/QA/Repair Scene UI")]
    public static void RepairScenes()
    {
        foreach (var entry in EditorBuildSettings.scenes.Where(s => s.enabled))
        {
            var scene = EditorSceneManager.OpenScene(entry.path);
            foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                // Remove only components which Unity has positively identified as missing.
                int removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                if (removed > 0) Debug.Log("QA_REPAIRED_MISSING: " + t.name + " = " + removed);
                var scaler = t.GetComponent<CanvasScaler>();
                if (scaler != null && scaler.GetComponent<Canvas>().renderMode != RenderMode.WorldSpace)
                {
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(1920, 1080);
                    scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                    EditorUtility.SetDirty(scaler);
                }
                if (scene.name == "RuleUI" && t.name == "Title")
                {
                    var rect = t.GetComponent<RectTransform>();
                    rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
                    rect.pivot = new Vector2(0, 1);
                    rect.anchoredPosition = new Vector2(180, -40);
                    rect.sizeDelta = new Vector2(1000, 100);
                    var title = t.GetComponent<TMP_Text>();
                    if (title != null) title.text = "Quoridor Rule";
                }
                var rules = t.GetComponent<RuleUIManager>();
                if (rules != null && rules.pages != null && rules.pages.Length >= 4)
                {
                    rules.pages[3].body =
                        "• Player 1: WASD / Player 2: 방향키. 이동 화살표를 클릭해도 이동합니다.\n" +
                        "• 상대 뒤가 막히면 대각선 이동 가능한 칸도 표시됩니다.\n" +
                        "• Tab: 벽 배치 / 말 이동. 벽 배치 중 Tab 또는 Backspace로 취소하면 투명한 미리보기와 위치·회전을 보관합니다. 다시 Tab으로 이어서 배치합니다.\n" +
                        "• 벽 배치: 이동 키로 이동, R로 회전, Space로 설치합니다. 미리보기는 길을 막지 않습니다.\n" +
                        "• ESC: 계속하기 / 환경설정 / 항복 / 다시 시작 / 메인 화면 / 종료\n\n" +
                        "• 자기 차례에만 시간이 줄어들며, 0이 되면 패배합니다.\n" +
                        "• 선공·시간·난이도는 Setting 또는 ESC 환경설정에서 선택합니다. 변경은 다음 대전부터 적용됩니다.";
                    EditorUtility.SetDirty(rules);
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        AssetDatabase.SaveAssets();
        OpenMainMenu();
    }

    public static void OpenMainMenu()
    {
        EditorSceneManager.OpenScene(EditorBuildSettings.scenes.First(s => s.enabled).path);
    }

    public static void AuditAndBuild() { Audit(); Build(); }
    public static void RepairAndBuild() { Audit(); RepairScenes(); Build(); }
}
