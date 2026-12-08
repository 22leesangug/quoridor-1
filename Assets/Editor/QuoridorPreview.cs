using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 게임 화면을 바로 띄워 스크린샷을 찍는 개발용 도구.
// 메뉴: Quoridor > QA > Preview Game (PVE / PVP)
// 명령줄: Unity -projectPath <프로젝트> -executeMethod QuoridorPreview.CapturePVE
// 결과: <프로젝트>/Logs/preview-pve.png, preview-pvp.png
// 에디터가 켜져 있는 동안 <프로젝트>/Logs/preview.request 파일에 PVE 또는 PVP 라고 적으면 같은 일을 한다.
[InitializeOnLoad]
public static class QuoridorPreview
{
    static double nextPoll;
    static bool started; // Poll 이 한 번이라도 돌았다 = 에디터가 다 떴다

    static QuoridorPreview()
    {
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 1.0;

        string request = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "preview.request");
        if (!File.Exists(request) || EditorApplication.isCompiling) return;

        if (EditorApplication.isPlaying)
        {
            EditorApplication.ExitPlaymode(); // 다음 확인 때 시작한다
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        // 에디터가 뒤에 있어도 방금 고친 스크립트가 반영되게 한다 (컴파일이 시작되면 끝난 뒤 다시 온다)
        AssetDatabase.Refresh();
        if (EditorApplication.isCompiling) return;

        string mode = File.ReadAllText(request).Trim().ToUpperInvariant();
        File.Delete(request);
        started = true;
        Begin(mode == "PVP" ? "PVP" : "PVE");
    }

    const string ModeKey = "QuoridorPreview.Mode";
    const string GameScenePath = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Quoridor/QA/Preview Game (PVE)")]
    public static void CapturePVE() { Begin("PVE"); }

    [MenuItem("Quoridor/QA/Preview Game (PVP)")]
    public static void CapturePVP() { Begin("PVP"); }

    static void Begin(string mode)
    {
        if (EditorApplication.isPlaying) return;
        // 명령줄로 불렸을 때는 에디터가 다 뜬 뒤에 시작하도록, 요청 파일을 남겨 Poll 이 처리하게 한다
        if (!started)
        {
            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "Logs", "preview.request"), mode);
            return;
        }
        SessionState.SetString(ModeKey, mode);
        EditorSceneManager.OpenScene(GameScenePath);
        EditorApplication.EnterPlaymode();
    }

    // 플레이 모드에 들어갈 때 (씬이 열리기 전) 게임 모드를 정한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ApplyMode()
    {
        string mode = SessionState.GetString(ModeKey, "");
        if (mode.Length == 0) return;
        GameManager.SelectMode = mode == "PVE" ? GameManager.GameMode.PVE : GameManager.GameMode.PVP;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ScheduleCapture()
    {
        string mode = SessionState.GetString(ModeKey, "");
        if (mode.Length == 0) return;
        SessionState.EraseString(ModeKey);

        GameObject go = new GameObject("Preview capture");
        go.AddComponent<Shooter>().file = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "preview-" + mode.ToLowerInvariant() + ".png");
    }

    class Shooter : MonoBehaviour
    {
        public string file;
        float waited;
        bool done;

        void Update()
        {
            waited += Time.unscaledDeltaTime;
            if (done || waited < 2.5f) return;
            done = true;
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log("[Preview] 스크린샷 저장: " + file);
        }
    }
}
