using UnityEngine;

// 게임 중 메뉴(일시정지/항복/나가기)와 게임 종료 결과 창을 그리는 UI.
// GameManager가 Awake에서 자동으로 붙이므로 씬에 따로 배치할 필요가 없다.
public class GameMenuUI : MonoBehaviour
{
    private enum Panel { None, Pause, ConfirmSurrender }

    private const float RefHeight = 1080f; // 이 높이를 기준으로 화면 크기에 맞춰 확대/축소

    private Panel panel = Panel.None;

    private Texture2D dimTex;
    private Texture2D panelTex;
    private GUIStyle titleStyle;
    private GUIStyle textStyle;
    private GUIStyle buttonStyle;

    void Update()
    {
        GameManager gm = GameManager.Instance;
        if (gm == null || gm.IsGameEnded) return;
        if (ReplaySession.IsReplaying) return; // 리플레이 중에는 리플레이 화면이 조작을 맡는다

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (panel == Panel.None) OpenPanel(Panel.Pause);
            else if (panel == Panel.ConfirmSurrender) OpenPanel(Panel.Pause);
            else ClosePanel();
        }
    }

    void OpenPanel(Panel p)
    {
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

        float scale = Screen.height / RefHeight;
        float vw = Screen.width / scale;
        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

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
        Rect r = BeginPanel(vw, 600f, 470f);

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
        if (GUI.Button(new Rect(bx, r.y + 180f, bw, 65f), "다시 하기", buttonStyle)) gm.RestartGame();
        if (GUI.Button(new Rect(bx, r.y + 265f, bw, 65f), "메인 화면으로", buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, r.y + 350f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    // ---------------------------------------------------------
    // 일시정지 메뉴
    // ---------------------------------------------------------
    void DrawPause(GameManager gm, float vw)
    {
        Rect r = BeginPanel(vw, 600f, 590f);

        GUI.Label(new Rect(r.x, r.y + 30f, r.width, 70f), "일시정지", titleStyle);

        float bx = r.x + 100f, bw = r.width - 200f;
        if (GUI.Button(new Rect(bx, r.y + 130f, bw, 65f), "계속하기", buttonStyle)) ClosePanel();
        if (GUI.Button(new Rect(bx, r.y + 215f, bw, 65f), "항복", buttonStyle)) panel = Panel.ConfirmSurrender;
        if (GUI.Button(new Rect(bx, r.y + 300f, bw, 65f), "다시 시작", buttonStyle)) gm.RestartGame();
        if (GUI.Button(new Rect(bx, r.y + 385f, bw, 65f), "메인 화면으로", buttonStyle)) gm.GoToMainMenu();
        if (GUI.Button(new Rect(bx, r.y + 470f, bw, 65f), "게임 종료", buttonStyle)) gm.QuitGame();
    }

    // ---------------------------------------------------------
    // 항복 확인 창
    // ---------------------------------------------------------
    void DrawConfirmSurrender(GameManager gm, float vw)
    {
        Rect r = BeginPanel(vw, 600f, 330f);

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
        titleStyle.fontSize = 48;
        titleStyle.fontStyle = FontStyle.Bold;
        titleStyle.alignment = TextAnchor.MiddleCenter;
        titleStyle.normal.textColor = Color.white;

        textStyle = new GUIStyle(GUI.skin.label);
        textStyle.fontSize = 26;
        textStyle.alignment = TextAnchor.MiddleCenter;
        textStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);

        buttonStyle = new GUIStyle(GUI.skin.button);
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
}
