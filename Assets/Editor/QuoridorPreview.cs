using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 게임 화면을 바로 띄워 스크린샷을 찍는 개발용 도구.
// 메뉴: Quoridor > QA > Preview Game (PVE / PVP)
// 명령줄: Unity -projectPath <프로젝트> -executeMethod QuoridorPreview.CapturePVE
// 결과: <프로젝트>/Logs/preview-pve.png, preview-pvp.png
// 에디터가 켜져 있는 동안 <프로젝트>/Logs/preview.request 파일에 PVE 또는 PVP 라고 적으면 같은 일을 한다.
// 그 밖에 MENU / RULE / RECORD / ONLINE / LOBBY / COACH (메인 메뉴와 그 위의 창), RESULT (게임 종료 창), HINT (추천 벽과 놓인 벽),
// WALL (벽 모드를 막 켠 화면), REPORT / REVIEW (가장 최근 기록의 AI 코치 리포트 / 복기 패널) 도 된다.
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
        Begin(mode.Length == 0 ? "PVE" : mode);
    }

    const string ModeKey = "QuoridorPreview.Mode";
    const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    const string MenuScenePath = "Assets/이상욱/Scenes/MainUI.unity";

    static bool IsMenuMode(string mode)
    {
        return mode == "MENU" || mode == "RULE" || mode == "RECORD" || mode == "ONLINE" || mode == "LOBBY" || mode == "COACH" || mode == "REPORT" || mode == "REVIEW";
    }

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
        EditorSceneManager.OpenScene(IsMenuMode(mode) ? MenuScenePath : GameScenePath);
        EditorApplication.EnterPlaymode();
    }

    // 플레이 모드에 들어갈 때 (씬이 열리기 전) 게임 모드를 정한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ApplyMode()
    {
        string mode = SessionState.GetString(ModeKey, "");
        if (mode.Length == 0) return;
        if (IsMenuMode(mode)) return;
        GameManager.SelectMode = mode == "PVP" ? GameManager.GameMode.PVP : GameManager.GameMode.PVE;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ScheduleCapture()
    {
        string mode = SessionState.GetString(ModeKey, "");
        if (mode.Length == 0) return;
        SessionState.EraseString(ModeKey);

        GameObject go = new GameObject("Preview capture");
        Shooter shooter = go.AddComponent<Shooter>();
        shooter.mode = mode;
        shooter.file = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "preview-" + mode.ToLowerInvariant() + ".png");
    }

    // 찍기 전에 화면을 그 상태로 만든다
    static void Prepare(string mode)
    {
        if (mode == "RULE") MenuPagesUI.Open(MenuPagesUI.Page.Rule);
        else if (mode == "RECORD") MenuPagesUI.Open(MenuPagesUI.Page.Record);
        else if (mode == "ONLINE") OnlineLobbyUI.OpenFromMenu();
        else if (mode == "LOBBY") { OnlineLobbyUI.OpenFromMenu(); OnlineClient.Instance.Connect("localhost", "미리보기"); } // 서버가 켜져 있어야 한다
        else if (mode == "COACH") { MenuPagesUI.Open(MenuPagesUI.Page.Record); CoachOverviewUI.OpenFromMenu(null); }
        else if (mode == "RESULT") GameManager.Instance.EndGame("Player 1", "미리보기");
        else if (mode == "WALL")
        {
            PlayerMovement p1 = GameManager.Instance.player1.GetComponent<PlayerMovement>();
            typeof(PlayerMovement).GetMethod("ToggleMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p1, null);
        }
        else if (mode == "REPORT" || mode == "REVIEW")
        {
            // 가장 최근의 충분히 긴 기록을 AI 코치와 함께 연다 (AI 코칭 옵션은 건드리지 않고 코치 화면만 붙인다)
            foreach (GameRecord r in GameRecords.Load())
            {
                if (r.turnCount < 12 || !ReplayStorage.Exists(r.gameId)) continue;
                ReplayData data = ReplayStorage.Load(r.gameId);
                if (data == null) continue;
                ReplaySession.Begin(data);
                ReplaySession.AutoPlay = false;
                if (mode == "REPORT") CoachReplayUI.OpenReportOnStart = true;
                else ReplaySession.PrepareSeek(Mathf.Min(r.turnCount, 11));
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += AttachCoach;
                UnityEngine.SceneManagement.SceneManager.LoadScene("SampleScene");
                break;
            }
        }
        else if (mode == "HINT")
        {
            // 실제 벽 하나를 놓고, 그 옆에 추천 벽 표시를 띄워 높이를 비교한다
            GameManager gm = GameManager.Instance;
            Transform mover = gm.currentTurn == GameManager.TurnState.Player1 ? gm.player1 : gm.player2;
            mover.GetComponent<PlayerMovement>().ApplyNetworkAction(QuoridorAI.QuoridorBoard.EncodeWall(true, 2, 3));
            new QuoridorBoardMarker("Preview hint", new Color(1f, 0.85f, 0.2f, 0.75f))
                .Show(new QuoridorAI.QuoridorBoard(), 0, QuoridorAI.QuoridorBoard.EncodeWall(true, 5, 3));
        }
    }

    static void AttachCoach(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode loadMode)
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= AttachCoach;
        GameManager gm = GameManager.Instance;
        if (gm != null && gm.GetComponent<CoachReplayUI>() == null) gm.gameObject.AddComponent<CoachReplayUI>();
    }

    class Shooter : MonoBehaviour
    {
        public string file;
        public string mode;
        float waited;
        bool done, prepared;

        void Update()
        {
            waited += Time.unscaledDeltaTime;
            if (!prepared && waited >= 1.2f)
            {
                prepared = true;
                if (mode == "REPORT" || mode == "REVIEW") DontDestroyOnLoad(gameObject); // 씬을 넘어가서 찍는다
                Prepare(mode);
            }
            if (done || waited < (mode == "LOBBY" ? 7f : (mode == "REPORT" || mode == "REVIEW") ? 14f : 3f)) return;
            done = true;
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log("[Preview] 스크린샷 저장: " + file);
        }
    }
}
