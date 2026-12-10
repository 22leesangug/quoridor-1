using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// 메인 메뉴 위에 뜨는 "게임 방법"과 "플레이 기록" 창.
// 게임 설정 창(AI와 플레이 / 친구와 플레이)과 같은 틀로, 메뉴 배경 위에 그린다.
// 씬 파일은 바꾸지 않고, MainUI 씬이 열릴 때 코드로 붙는다.
public class MenuPagesUI : MonoBehaviour
{
    public enum Page { None, Rule, Record }

    private const string MenuSceneName = "MainUI";

    // 다른 씬에서 메뉴로 돌아오면서 바로 열 창 (게임이 끝난 뒤 기록 보기 등)
    public static Page OpenOnMenu = Page.None;

    private static MenuPagesUI instance;
    private Page page = Page.None;
    private List<Canvas> hiddenCanvases;

    // 메뉴 위에 창(규칙, 기록, 온라인 로비, 코치 리포트)이 떠 있는가. 떠 있는 동안 메뉴 버튼은 눌리지 않는다.
    public static bool AnyOverlayOpen
    {
        get { return (instance != null && instance.page != Page.None) || OnlineLobbyUI.IsOpen || CoachOverviewUI.IsOpen; }
    }

    // 기록·규칙 창이 떠 있거나, 이 씬이 열리자마자 뜰 예정인가
    public static bool ShowsPage
    {
        get { return OpenOnMenu != Page.None || (instance != null && instance.page != Page.None); }
    }

    public static void Open(Page p)
    {
        if (instance != null) instance.Show(p);
    }

    // 게임 씬에서: 메인 메뉴로 돌아가 기록 창을 연다
    public static void GoToRecords()
    {
        OpenOnMenu = Page.Record;
        Time.timeScale = 1f;
        SceneManager.LoadScene(MenuSceneName);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SceneManager.sceneLoaded += (scene, mode) => Attach(scene);
        Attach(SceneManager.GetActiveScene());
    }

    static void Attach(Scene scene)
    {
        if (scene.name != MenuSceneName) return;
        if (FindObjectOfType<MenuPagesUI>() != null) return;
        new GameObject("Menu pages").AddComponent<MenuPagesUI>();
    }

    void Awake()
    {
        instance = this;
    }

    void Start()
    {
        MainMenuManager menu = FindObjectOfType<MainMenuManager>();
        if (menu != null && !string.IsNullOrEmpty(menu.gameSceneName)) gameSceneName = menu.gameSceneName;

        if (OpenOnMenu != Page.None) Show(OpenOnMenu);
        OpenOnMenu = Page.None;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Show(Page p)
    {
        if (page == Page.None) hiddenCanvases = QuoridorGUI.HideCanvases();
        page = p;
        ruleIndex = 0;
        confirmClear = false;
        if (p == Page.Record) LoadRecords();
    }

    void Close()
    {
        page = Page.None;
        QuoridorGUI.ShowCanvases(hiddenCanvases);
        // 온라인 방에 들어가 있는 채로 기록을 보고 있었다면 대기실로 돌아간다
        if (OnlineClient.Exists && OnlineClient.Instance.InRoom) OnlineLobbyUI.OpenFromMenu();
    }

    void Update()
    {
        if (page == Page.None) return;
        if (CoachOverviewUI.IsOpen || CoachOverviewUI.ClosedFrame == Time.frameCount) return; // 코치 리포트가 키를 받는다

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (confirmClear) confirmClear = false;
            else Close();
            return;
        }
        if (page == Page.Rule)
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow)) ruleIndex = Mathf.Max(0, ruleIndex - 1);
            else if (Input.GetKeyDown(KeyCode.RightArrow)) ruleIndex = Mathf.Min(Rules.Length - 1, ruleIndex + 1);
        }
    }

    void OnGUI()
    {
        if (page == Page.None || CoachOverviewUI.IsOpen) return;
        GUI.depth = -20;

        Matrix4x4 old;
        QuoridorGUI.BeginCanvas(out old);
        QuoridorGUI.Dim(1920f);
        if (page == Page.Rule) DrawRule();
        else DrawRecord();
        QuoridorGUI.End(old);
    }

    // ---------------------------------------------------------
    // 게임 방법
    // ---------------------------------------------------------
    private int ruleIndex;

    private static readonly string[][] Rules =
    {
        new[]
        {
            "게임 목표",
            "쿼리도는 자신의 말을 반대편 끝 줄에 먼저 도착시키는 사람이 이기는 게임입니다.\n\n" +
            "•  보드는 9 × 9 칸입니다.\n\n" +
            "•  각 플레이어는 말 1개와 벽 10개를 가지고 시작합니다.\n\n" +
            "•  자기 차례에는 '말을 한 번 이동'하거나 '벽 1개를 설치'하는 것 중 하나만 할 수 있습니다.\n\n" +
            "•  자신의 말이 반대편 끝 줄에 먼저 도착하면 승리합니다."
        },
        new[]
        {
            "말 이동",
            "•  말은 앞, 뒤, 왼쪽, 오른쪽으로 한 칸씩 이동합니다.\n\n" +
            "•  벽이 가로막고 있는 방향으로는 이동할 수 없습니다.\n\n" +
            "•  상대 말이 바로 옆 칸에 있으면, 그 방향으로 상대 말을 뛰어넘어 두 칸 이동할 수 있습니다.\n\n" +
            "•  상대 말 바로 뒤가 벽으로 막혀 뛰어넘을 수 없다면, 상대 말의 옆 칸(대각선 방향)으로 이동할 수 있습니다."
        },
        new[]
        {
            "벽 설치",
            "•  벽은 칸 두 개 길이이며, 칸과 칸 사이에 놓아 길을 막습니다.\n\n" +
            "•  이미 설치된 벽과 겹치는 위치에는 놓을 수 없습니다.\n\n" +
            "•  어느 한 플레이어라도 목표 줄까지 가는 길이 완전히 막히는 위치에는 놓을 수 없습니다.\n\n" +
            "•  설치할 수 있는 위치에서는 벽이 파란색, 설치할 수 없는 위치에서는 빨간색으로 보입니다.\n\n" +
            "•  한번 설치한 벽은 옮기거나 없앨 수 없습니다. 벽 10개를 모두 쓰면 말 이동만 할 수 있습니다."
        },
        new[]
        {
            "조작 방법과 제한 시간",
            "•  Player 1 : W A S D        Player 2 : 방향키 (AI와 플레이에서는 AI가 조종)\n\n" +
            "•  Tab : 말 이동 모드와 벽 설치 모드를 전환합니다.\n\n" +
            "•  벽 설치 모드 : 이동 키로 한 칸 이동, R 키로 회전, Space 키로 설치합니다.\n\n" +
            "•  H : AI 추천 수를 보여 줍니다.        ESC : 메뉴 (계속하기 / 항복 / 다시 시작 / 메인 화면)\n\n" +
            "•  플레이어마다 제한 시간이 있고, 자기 차례일 때만 시간이 줄어듭니다. 시간이 0이 되면 패배합니다.\n\n" +
            "•  제한 시간, 선공, AI 난이도는 게임을 시작할 때 나오는 설정 창에서 바꿀 수 있습니다."
        }
    };

    private GUIStyle ruleBody;

    void DrawRule()
    {
        Rect r = new Rect(360f, 150f, 1200f, 780f);
        QuoridorGUI.Window(r);
        if (QuoridorGUI.WindowHeader(r, "게임 방법")) { Close(); return; }

        if (ruleBody == null || ruleBody.font == null)
            ruleBody = new GUIStyle(QuoridorGUI.Text) { fontSize = 24, richText = false };

        float x = r.x + 48f, w = r.width - 96f;
        QuoridorGUI.Label(new Rect(x, r.y + 128f, w, 44f), Rules[ruleIndex][0], QuoridorGUI.Heading, QuoridorGUI.AccentColor, TextAnchor.MiddleLeft);

        Rect body = new Rect(x, r.y + 184f, w, r.height - 184f - 124f);
        QuoridorGUI.Fill(body, QuoridorGUI.PanelLightColor);
        QuoridorGUI.Label(new Rect(body.x + 28f, body.y + 24f, body.width - 56f, body.height - 48f), Rules[ruleIndex][1], ruleBody, QuoridorGUI.TextColor);

        float by = r.yMax - 100f;
        GUI.enabled = ruleIndex > 0;
        if (GUI.Button(new Rect(x, by, 220f, 64f), "이전", QuoridorGUI.Button)) ruleIndex--;
        GUI.enabled = ruleIndex < Rules.Length - 1;
        if (GUI.Button(new Rect(x + 236f, by, 220f, 64f), "다음", QuoridorGUI.Button)) ruleIndex++;
        GUI.enabled = true;
        QuoridorGUI.Label(new Rect(x + 472f, by, 160f, 64f), (ruleIndex + 1) + " / " + Rules.Length, QuoridorGUI.Text, QuoridorGUI.MutedColor, TextAnchor.MiddleLeft);
        if (GUI.Button(new Rect(r.xMax - 48f - 300f, by, 300f, 64f), "닫기 (ESC)", QuoridorGUI.PrimaryButton)) Close();
    }

    // ---------------------------------------------------------
    // 플레이 기록
    // ---------------------------------------------------------
    private class Row
    {
        public string gameId, date, mode, result, reason, time;
        public bool hasReplay;
    }

    private readonly List<Row> rows = new List<Row>();
    private string summary = "";
    private Vector2 scroll;
    private bool confirmClear;
    private string gameSceneName = "SampleScene";

    void LoadRecords()
    {
        rows.Clear();
        scroll = Vector2.zero;
        int pveWin = 0, pveLose = 0, pvpP1 = 0, pvpP2 = 0, online = 0;

        foreach (GameRecord r in GameRecords.Load())
        {
            bool isPve = r.mode == "PVE";
            bool isOnline = r.mode == "ONLINE";
            bool p1Won = r.winner == "Player 1";

            // 끝나지 않은 게임은 전적에 넣지 않는다 (gameId가 없는 예전 기록은 모두 끝난 게임)
            bool finished = r.finished || string.IsNullOrEmpty(r.gameId);
            if (finished)
            {
                if (isPve) { if (p1Won) pveWin++; else pveLose++; }
                else if (isOnline) online++;
                else { if (p1Won) pvpP1++; else pvpP2++; }
            }

            string mode = isPve ? "AI 대전 · " + r.difficulty : (isOnline ? "온라인" : "친구 대전");
            if (!string.IsNullOrEmpty(r.parentGameId)) mode += " (" + r.branchTurn + "턴에서 이어하기)";

            string result = isPve ? (p1Won ? "승리" : "패배 (AI 승)") : r.winner + " 승";
            if (!finished) result = "진행 중 (" + r.turnCount + "턴)";

            int total = Mathf.FloorToInt(Mathf.Max(0f, r.playTime));
            rows.Add(new Row
            {
                gameId = r.gameId,
                date = r.date,
                mode = mode,
                result = result,
                reason = finished ? r.reason : "-",
                time = string.Format("{0:00}:{1:00}", total / 60, total % 60),
                hasReplay = ReplayStorage.Exists(r.gameId)
            });
        }

        summary = string.Format("AI 대전  {0}전 {1}승 {2}패      |      친구 대전  {3}전 (Player 1 {4}승 · Player 2 {5}승)      |      온라인  {6}전",
            pveWin + pveLose, pveWin, pveLose, pvpP1 + pvpP2, pvpP1, pvpP2, online);
    }

    void DrawRecord()
    {
        Rect r = new Rect(180f, 70f, 1560f, 940f);
        QuoridorGUI.Window(r);
        if (QuoridorGUI.WindowHeader(r, "플레이 기록")) { Close(); return; }

        float x = r.x + 48f, w = r.width - 96f;
        float y = r.y + 122f;
        QuoridorGUI.Label(new Rect(x, y, w, 36f), summary, QuoridorGUI.Text, QuoridorGUI.MutedColor, TextAnchor.MiddleLeft);
        y += 46f;

        // AI 코칭 옵션: 켜 두면 기록을 열 때 AI 코치가 수를 평가해 준다
        Rect option = new Rect(x, y, w, 76f);
        QuoridorGUI.Fill(option, QuoridorGUI.PanelLightColor);
        bool coach = CoachSetting.Enabled;
        bool toggled = QuoridorGUI.Toggle(new Rect(option.x + 20f, option.y + 14f, 190f, 48f), coach, "AI 코칭");
        if (toggled != coach) { CoachSetting.Enabled = toggled; coach = toggled; }
        QuoridorGUI.Label(new Rect(option.x + 220f, option.y, option.width - 520f, option.height),
            coach ? "켜짐 — 기록을 열면 AI 코치가 내가 둔 수를 하나씩 평가하고, 더 좋은 수를 알려 줍니다."
                  : "꺼짐 — 기록을 열면 그 게임을 다시 보기만 합니다. 켜면 AI 코치의 평가를 함께 볼 수 있습니다.",
            QuoridorGUI.Small, coach ? QuoridorGUI.AccentColor : QuoridorGUI.MutedColor, TextAnchor.MiddleLeft);
        GUI.enabled = coach && !confirmClear;
        if (GUI.Button(new Rect(option.xMax - 280f, option.y + 12f, 264f, 52f), "AI 코치 종합 리포트", QuoridorGUI.SmallButton))
            CoachOverviewUI.OpenFromMenu(gameSceneName);
        GUI.enabled = true;
        y += 92f;

        // 표
        float[] cols = { 0f, 250f, 610f, 880f, 1090f }; // 일시 / 종류 / 결과 / 사유 / 시간
        string[] heads = { "일시", "종류", "결과", "사유", "플레이 시간" };
        for (int i = 0; i < heads.Length; i++)
            QuoridorGUI.Label(new Rect(x + 16f + cols[i], y, 300f, 34f), heads[i], QuoridorGUI.Small, QuoridorGUI.MutedColor, TextAnchor.MiddleLeft);
        y += 38f;

        float bottom = r.yMax - 116f;
        Rect view = new Rect(x, y, w, bottom - y);
        QuoridorGUI.Fill(view, QuoridorGUI.PanelLightColor);
        const float rowH = 62f;
        Rect content = new Rect(0f, 0f, view.width - 24f, Mathf.Max(view.height, rows.Count * rowH + 8f));
        GUI.enabled = !confirmClear;
        scroll = GUI.BeginScrollView(view, scroll, content);
        if (rows.Count == 0)
            QuoridorGUI.Label(new Rect(0f, 0f, content.width, view.height), "아직 기록이 없습니다. 게임을 한 판 끝내면 여기에 나옵니다.",
                QuoridorGUI.Text, QuoridorGUI.MutedColor, TextAnchor.MiddleCenter);
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            Rect rr = new Rect(8f, 8f + i * rowH, content.width - 16f, rowH - 8f);
            QuoridorGUI.Fill(rr, QuoridorGUI.PanelColor);
            string[] cells = { row.date, row.mode, row.result, row.reason, row.time };
            for (int c = 0; c < cells.Length; c++)
            {
                float cw = (c + 1 < cols.Length ? cols[c + 1] : cols[c] + 150f) - cols[c] - 12f;
                QuoridorGUI.Label(new Rect(rr.x + 8f + cols[c], rr.y, cw, rr.height), cells[c], QuoridorGUI.Text,
                    c == 2 ? QuoridorGUI.TextColor : (c == 0 ? QuoridorGUI.TextColor : QuoridorGUI.MutedColor), TextAnchor.MiddleLeft);
            }
            if (row.hasReplay)
            {
                if (GUI.Button(new Rect(rr.xMax - 196f, rr.y + 5f, 188f, rr.height - 10f), coach ? "AI 코칭 받기" : "다시 보기",
                        coach ? QuoridorGUI.PrimaryButton : QuoridorGUI.SmallButton))
                    OpenReplay(row.gameId, coach);
            }
            else
            {
                QuoridorGUI.Label(new Rect(rr.xMax - 196f, rr.y, 188f, rr.height), "다시 보기 없음", QuoridorGUI.Small, QuoridorGUI.MutedColor, TextAnchor.MiddleCenter);
            }
        }
        GUI.EndScrollView();
        GUI.enabled = true;

        // 아래 버튼
        float by = r.yMax - 96f;
        if (confirmClear)
        {
            QuoridorGUI.Label(new Rect(x, by, 560f, 64f), "기록을 모두 지울까요? 되돌릴 수 없습니다.", QuoridorGUI.Text, QuoridorGUI.WarnColor, TextAnchor.MiddleLeft);
            if (GUI.Button(new Rect(x + 570f, by, 180f, 64f), "지우기", QuoridorGUI.Button))
            {
                GameRecords.Clear();
                confirmClear = false;
                LoadRecords();
            }
            if (GUI.Button(new Rect(x + 766f, by, 180f, 64f), "취소", QuoridorGUI.Button)) confirmClear = false;
        }
        else
        {
            GUI.enabled = rows.Count > 0;
            if (GUI.Button(new Rect(x, by, 240f, 64f), "기록 모두 지우기", QuoridorGUI.Button)) confirmClear = true;
            GUI.enabled = true;
        }
        if (GUI.Button(new Rect(r.xMax - 48f - 300f, by, 300f, 64f), "닫기 (ESC)", QuoridorGUI.PrimaryButton)) Close();
    }

    void OpenReplay(string gameId, bool coach)
    {
        ReplayData data = ReplayStorage.Load(gameId);
        if (data == null)
        {
            Debug.LogWarning("리플레이 파일을 열 수 없습니다: " + gameId);
            return;
        }

        QuoridorGUI.ShowCanvases(hiddenCanvases);
        ReplaySession.Begin(data);
        if (coach)
        {
            // 코치 리포트부터 보여 준다 (자동 재생은 멈춰 둔다)
            ReplaySession.AutoPlay = false;
            CoachReplayUI.OpenReportOnStart = true;
        }
        SceneManager.LoadScene(gameSceneName);
    }
}
