using UnityEngine;

// 게임 중 메뉴(일시정지/항복/나가기)와 게임 종료 결과 창을 그리는 UI.
// GameManager가 Awake에서 자동으로 붙이므로 씬에 따로 배치할 필요가 없다.
[DefaultExecutionOrder(-200)]
public class GameMenuUI : MonoBehaviour
{
    private enum Panel { None, Pause, ConfirmSurrender, Settings }

    private const float RefHeight = 1080f; // 이 높이를 기준으로 화면 크기에 맞춰 확대/축소

    private Panel panel = Panel.None;

    private Texture2D dimTex;
    private Texture2D panelTex;
    private GUIStyle titleStyle;
    private GUIStyle textStyle;
    private GUIStyle buttonStyle;
    private string playMinutes;
    private int firstPlayer;
    private int difficulty;

    void Update()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null || gm.IsGameEnded) return;
        if (ReplaySession.IsReplaying) return; // 리플레이 중에는 리플레이 화면이 조작을 맡는다
        if (OnlineMatch.ChatOpen) return;      // 채팅 입력 중의 ESC 는 채팅창만 닫는다

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (panel == Panel.None) OpenPanel(Panel.Pause);
            else if (panel == Panel.ConfirmSurrender || panel == Panel.Settings) OpenPanel(Panel.Pause);
            else ClosePanel();
        }
    }

    void OpenPanel(Panel p)
    {
        if (p == Panel.Settings)
        {
            playMinutes = GameSettings.PlayTimeMinutes.ToString();
            firstPlayer = GameSettings.FirstPlayer;
            difficulty = (int)GameSettings.Difficulty;
        }
        panel = p;
        GameManager.Instance.SetPaused(true);
    }

    void ClosePanel()
    {
        panel = Panel.None;
        GameManager.Instance.SetPaused(false);
    }

    void OnGUI()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null) return;
        if (ReplaySession.IsReplaying) return;

        EnsureStyles();
        GUI.depth = -10; // 플레이어 정보 HUD보다 위에 그린다

        float scale = Mathf.Min(Screen.height / RefHeight, Screen.width / 720f);
        float vw = Screen.width / scale;
        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(new Vector3(0, (Screen.height - RefHeight * scale) / 2f, 0), Quaternion.identity, new Vector3(scale, scale, 1f));

        if (gm.IsGameEnded)
        {
            DrawResult(gm, vw);
        }
        else if (panel == Panel.Pause)
        {
            DrawPause(gm, vw);
        }
        else if (panel == Panel.ConfirmSurrender)
        {
            DrawConfirmSurrender(gm, vw);
        }
        else if (panel == Panel.Settings)
        {
            DrawSettings(vw);
        }
        else
        {
            if (GUI.Button(new Rect(vw / 2f - 90f, 20f, 180f, 50f), "메뉴 (ESC)", buttonStyle))
                OpenPanel(Panel.Pause);
        }

        GUI.matrix = oldMatrix;
    }

    // ---------------------------------------------------------
    // 게임 종료 결과 창
    // ---------------------------------------------------------
    void DrawResult(GameManager gm, float vw)
    {
        if (gm.gameMode == GameManager.GameMode.ONLINE)
        {
            DrawOnlineResult(gm, vw);
            return;
        }

        bool coach = gm.CanOpenCoachReview;
        Rect r = BeginPanel(vw, 600f, coach ? 555f : 470f);

        // PVP: "Player N 승리!" + 사유 / PVE: "승리!" 또는 "패배..." + 승자와 사유
        string title = gm.winnerName + " 승리!";
        string detail = gm.endReason;
        if (gm.gameMode == GameManager.GameMode.PVE)
        {
            title = (gm.winnerName == "Player 1") ? "승리!" : "패배...";
            detail = gm.winnerName + " 승리 (" + gm.endReason + ")";
        }

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), title, titleStyle);
        GUI.Label(new Rect(r.x, r.y + 105f, r.width, 45f), detail, textStyle);

        float bx = r.x + 100f, bw = r.width - 200f;
        float by = r.y + 180f;
        if (coach)
        {
            // 내 수를 하나씩 평가해 주는 복기 화면
            if (GUI.Button(new Rect(bx, by, bw, 65f), "AI 코치 복기", buttonStyle)) gm.OpenCoachReview();
            by += 85f;
        }
        if (GUI.Button(new Rect(bx, by, bw, 65f), "다시 하기", buttonStyle)) gm.RestartGame();
        if (GUI.Button(new Rect(bx, by + 85f, bw, 65f), "메인 화면으로", buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, by + 170f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    // 온라인: 내 자리 기준으로 승패를 보여주고, 다음 판은 방(대기실)에서 방장이 시작한다
    void DrawOnlineResult(GameManager gm, float vw)
    {
        bool coach = gm.CanOpenCoachReview;
        bool inRoom = OnlineClient.Exists && OnlineClient.Instance.InRoom;
        int buttons = 2 + (coach ? 1 : 0) + (inRoom ? 1 : 0);
        Rect r = BeginPanel(vw, 600f, 215f + buttons * 85f);

        int winner = (gm.winnerName == "Player 1") ? 1 : 2;
        string winnerNick = OnlineSession.NameOf(winner);
        int local = OnlineSession.LocalPlayer; // 관전이면 0
        string title = (local == 0) ? winnerNick + " 승리!" : (local == winner ? "승리!" : "패배...");

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), title, titleStyle);
        GUI.Label(new Rect(r.x, r.y + 105f, r.width, 45f), winnerNick + " 승리 (" + gm.endReason + ")", textStyle);

        float bx = r.x + 100f, bw = r.width - 200f;
        float by = r.y + 180f;
        if (coach)
        {
            if (GUI.Button(new Rect(bx, by, bw, 65f), "AI 코치 복기", buttonStyle)) gm.OpenCoachReview();
            by += 85f;
        }
        if (inRoom)
        {
            if (GUI.Button(new Rect(bx, by, bw, 65f), "대기실로 (재대결)", buttonStyle)) gm.GoToOnlineRoom();
            by += 85f;
        }
        if (GUI.Button(new Rect(bx, by, bw, 65f), "방 나가기 (메인 화면)", buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, by + 85f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    // ---------------------------------------------------------
    // 일시정지 메뉴
    // ---------------------------------------------------------
    void DrawPause(GameManager gm, float vw)
    {
        if (gm.gameMode == GameManager.GameMode.ONLINE)
        {
            DrawOnlinePause(gm, vw);
            return;
        }

        Rect r = BeginPanel(vw, 600f, 675f);

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), "일시정지", titleStyle);

        float bx = r.x + 100f, bw = r.width - 200f;
        if (GUI.Button(new Rect(bx, r.y + 130f, bw, 65f), "계속하기", buttonStyle)) ClosePanel();
        if (GUI.Button(new Rect(bx, r.y + 215f, bw, 65f), "환경설정", buttonStyle)) OpenPanel(Panel.Settings);
        if (GUI.Button(new Rect(bx, r.y + 300f, bw, 65f), "항복", buttonStyle)) panel = Panel.ConfirmSurrender;
        if (GUI.Button(new Rect(bx, r.y + 385f, bw, 65f), "다시 시작", buttonStyle)) gm.RestartGame();
        if (GUI.Button(new Rect(bx, r.y + 470f, bw, 65f), "메인 화면으로", buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, r.y + 555f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    // 온라인: 게임은 멈추지 않는다 (시계는 서버에서 계속 간다). 설정 변경과 다시 시작은 없다
    void DrawOnlinePause(GameManager gm, float vw)
    {
        bool canResign = OnlineMatch.Instance != null && OnlineMatch.Instance.CanResign;
        Rect r = BeginPanel(vw, 600f, canResign ? 545f : 460f);

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), "메뉴", titleStyle);
        GUI.Label(new Rect(r.x, r.y + 95f, r.width, 40f), "온라인 대전은 멈추지 않습니다", textStyle);

        float bx = r.x + 100f, bw = r.width - 200f;
        float by = r.y + 155f;
        if (GUI.Button(new Rect(bx, by, bw, 65f), "계속하기", buttonStyle)) ClosePanel();
        by += 85f;
        if (canResign)
        {
            if (GUI.Button(new Rect(bx, by, bw, 65f), "항복", buttonStyle)) panel = Panel.ConfirmSurrender;
            by += 85f;
        }
        string leave = canResign ? "방 나가기 (기권패)" : "방 나가기 (메인 화면)";
        if (GUI.Button(new Rect(bx, by, bw, 65f), leave, buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, by + 85f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    void DrawSettings(float vw)
    {
        Rect r = BeginPanel(vw, 660f, 630f);
        GUI.Label(new Rect(r.x, r.y + 20, r.width, 65), "환경설정", titleStyle);
        GUI.Label(new Rect(r.x, r.y + 95, r.width, 45), "변경 사항은 다음 대전부터 적용됩니다.", textStyle);
        GUI.Label(new Rect(r.x + 30, r.y + 165, 260, 55), "선공 플레이어", textStyle);
        firstPlayer = GUI.SelectionGrid(new Rect(r.x + 300, r.y + 165, 330, 55), firstPlayer - 1,
            new[] { "Player 1", "Player 2" }, 2, buttonStyle) + 1;
        GUI.Label(new Rect(r.x + 30, r.y + 245, 260, 55), "제한 시간 (1~60분)", textStyle);
        playMinutes = GUI.TextField(new Rect(r.x + 300, r.y + 245, 330, 55), playMinutes, 3, buttonStyle);
        if (GameManager.Instance.gameMode == GameManager.GameMode.PVE)
        {
        GUI.Label(new Rect(r.x + 30, r.y + 325, 260, 55), "AI 난이도", textStyle);
        difficulty = GUI.SelectionGrid(new Rect(r.x + 300, r.y + 325, 330, 55), difficulty,
            new[] { "초급", "중급", "고급" }, 3, buttonStyle);
        }
        if (GUI.Button(new Rect(r.x + 80, r.y + 395, 500, 40),
            Screen.fullScreen ? "창 모드로 전환 (F11)" : "전체화면으로 전환 (F11)", buttonStyle))
            QuoridorDisplay.Toggle();
        if (GUI.Button(new Rect(r.x + 80, r.y + 450, 500, 60), "저장 후 돌아가기", buttonStyle))
        {
            int minutes;
            if (!int.TryParse(playMinutes, out minutes)) minutes = GameSettings.PlayTimeMinutes;
            GameSettings.PlayTimeMinutes = minutes;
            GameSettings.FirstPlayer = firstPlayer;
            GameSettings.Difficulty = (GameSettings.AIDifficulty)difficulty;
            GameSettings.Save();
            panel = Panel.Pause;
        }
        if (GUI.Button(new Rect(r.x + 80, r.y + 530, 500, 60), "취소 (ESC)", buttonStyle)) panel = Panel.Pause;
    }

    // ---------------------------------------------------------
    // 항복 확인 창
    // ---------------------------------------------------------
    void DrawConfirmSurrender(GameManager gm, float vw)
    {
        Rect r = BeginPanel(vw, 600f, 330f);

        if (gm.gameMode == GameManager.GameMode.ONLINE)
        {
            // 온라인: 내가 항복한다. 결과는 서버가 양쪽에 알려 준다
            GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), "항복", titleStyle);
            GUI.Label(new Rect(r.x, r.y + 110f, r.width, 45f), "이 판을 항복하시겠습니까?", textStyle);
            if (GUI.Button(new Rect(r.x + 80f, r.y + 215f, 200f, 65f), "항복하기", buttonStyle))
            {
                if (OnlineMatch.Instance != null) OnlineMatch.Instance.Resign();
                ClosePanel();
            }
            if (GUI.Button(new Rect(r.xMax - 280f, r.y + 215f, 200f, 65f), "취소", buttonStyle))
                panel = Panel.Pause;
            return;
        }

        // PVE에서는 사람(Player 1)이, PVP에서는 현재 턴인 플레이어가 항복한다.
        bool p1Surrenders = gm.gameMode == GameManager.GameMode.PVE
                            || gm.currentTurn == GameManager.TurnState.Player1;
        string loser = p1Surrenders ? "Player 1" : "Player 2";
        string winner = p1Surrenders ? "Player 2" : "Player 1";

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), "항복", titleStyle);
        GUI.Label(new Rect(r.x, r.y + 110f, r.width, 45f), loser + "이(가) 항복하시겠습니까?", textStyle);

        float bw = 200f;
        if (GUI.Button(new Rect(r.x + 80f, r.y + 215f, bw, 65f), "항복하기", buttonStyle))
        {
            panel = Panel.None;
            gm.EndGame(winner, "항복");
        }
        if (GUI.Button(new Rect(r.xMax - 80f - bw, r.y + 215f, bw, 65f), "취소", buttonStyle))
            panel = Panel.Pause;
    }

    // 화면을 어둡게 덮고 가운데에 패널 배경을 그린 뒤 그 영역을 돌려준다.
    Rect BeginPanel(float vw, float w, float h)
    {
        GUI.DrawTexture(new Rect(0f, 0f, vw, RefHeight), dimTex);
        Rect r = new Rect((vw - w) / 2f, (RefHeight - h) / 2f, w, h);
        GUI.DrawTexture(r, panelTex);
        return r;
    }

    void EnsureStyles()
    {
        if (dimTex == null) dimTex = MakeTex(new Color(0f, 0f, 0f, 0.6f));
        if (panelTex == null) panelTex = MakeTex(new Color(0.13f, 0.14f, 0.18f, 0.97f));
        if (titleStyle != null) return;

        titleStyle = new GUIStyle(GUI.skin.label);
        titleStyle.font = QuoridorUIFont.Get();
        titleStyle.fontSize = 48;
        titleStyle.fontStyle = FontStyle.Bold;
        titleStyle.alignment = TextAnchor.MiddleCenter;
        titleStyle.normal.textColor = Color.white;

        textStyle = new GUIStyle(GUI.skin.label);
        textStyle.font = QuoridorUIFont.Get();
        textStyle.fontSize = 26;
        textStyle.alignment = TextAnchor.MiddleCenter;
        textStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);

        buttonStyle = new GUIStyle(GUI.skin.button);
        buttonStyle.font = QuoridorUIFont.Get();
        buttonStyle.fontSize = 26;
        buttonStyle.fontStyle = FontStyle.Bold;
    }

    static Texture2D MakeTex(Color c)
    {
        Texture2D t = new Texture2D(1, 1);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    void OnDestroy()
    {
        if (dimTex != null) Destroy(dimTex);
        if (panelTex != null) Destroy(panelTex);
    }
}
