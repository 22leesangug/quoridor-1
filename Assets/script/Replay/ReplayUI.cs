using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

// 리플레이 화면: 왼쪽 패널에 턴 목록과 조작 버튼을 그린다.
// GameManager 가 리플레이 모드일 때 자동으로 붙이므로 씬에 따로 배치할 필요가 없다.
public class ReplayUI : MonoBehaviour
{
    public string recordSceneName = "RecordUI";

    private const float RefHeight = 1080f; // GameMenuUI 와 같은 기준 높이
    private const float PanelWidth = 440f;
    private const float RowHeight = 58f;

    private static readonly float[] Speeds = { 0.5f, 1f, 2f, 3f, ReplayPlayer.FastForwardSpeed };
    private static readonly string[] SpeedLabels = { "0.5x", "1x", "2x", "3x", "빠르게" };

    private ReplayPlayer player;
    private GameManager gm;
    private List<string> rowTitles;
    private List<string> rowDetails;

    private Vector2 scroll;
    private bool confirmResume; // "게임을 재개하시겠습니까?" 확인창 표시 중
    private int lastShownTurn = -1;

    private Texture2D panelTex;
    private Texture2D dimTex;
    private GUIStyle titleStyle;
    private GUIStyle textStyle;
    private GUIStyle warnStyle;
    private GUIStyle buttonStyle;
    private GUIStyle rowTitleStyle;
    private GUIStyle rowDetailStyle;

    void Start()
    {
        player = GetComponent<ReplayPlayer>();
        gm = GetComponent<GameManager>();
        BuildRows();
    }

    void Update()
    {
        if (player == null) return;

        // 패널 자리만큼 게임 화면을 오른쪽으로 민다
        gm.SetReplayViewport(PanelWidth * (Screen.height / RefHeight) / Screen.width, CoachReplayUI.PanelFraction);

        if (CoachReplayUI.BlocksInput) return; // AI 코치 리포트가 떠 있는 동안은 그 화면이 키를 받는다

        if (confirmResume)
        {
            if (Input.GetKeyDown(KeyCode.Y)) ConfirmResume();
            else if (Input.GetKeyDown(KeyCode.N) || Input.GetKeyDown(KeyCode.Escape)) confirmResume = false;
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape)) ExitToRecords();
        else if (Input.GetKeyDown(KeyCode.Space)) TogglePlay();
        else if (Input.GetKeyDown(KeyCode.RightArrow)) player.NextTurn();
        else if (Input.GetKeyDown(KeyCode.LeftArrow)) player.PreviousTurn();
    }

    void TogglePlay()
    {
        if (player.IsPlaying) player.Pause();
        else player.Play();
    }

    void ConfirmResume()
    {
        confirmResume = false;
        if (player.ResumeHere())
        {
            player = null; // 이 화면은 곧 사라지고 실제 플레이로 넘어간다 (카메라 배치는 ResumeFromReplay가 되돌림)
        }
    }

    void ExitToRecords()
    {
        ReplaySession.End();
        Time.timeScale = 1f;
        SceneManager.LoadScene(recordSceneName);
    }

    // ---------------------------------------------------------
    // 턴 목록 문구
    // ---------------------------------------------------------
    void BuildRows()
    {
        rowTitles = new List<string>();
        rowDetails = new List<string>();

        rowTitles.Add("0. 시작");
        rowDetails.Add("게임 시작 상태");

        foreach (ReplayTurn t in player.Data.turns)
        {
            string who = t.isAI ? (player.Data.mode == "ONLINE" ? " (온라인) " : " (AI) ") : " ";
            rowTitles.Add(t.turn + ". P" + t.player + who + TypeLabel(t.type));
            rowDetails.Add(DetailLabel(t));
        }
    }

    static string TypeLabel(string type)
    {
        switch (type)
        {
            case ReplayTurn.PawnMove: return "말 이동";
            case ReplayTurn.WallPlace: return "벽 설치";
            case ReplayTurn.Pass: return "패스";
            default: return "미완료";
        }
    }

    static string DetailLabel(ReplayTurn t)
    {
        if (t.isAI)
        {
            if (t.ai.kind == ReplayAIAction.Pawn) return "칸 (" + t.ai.cellX + ", " + t.ai.cellY + ") 으로 이동";
            if (t.ai.kind == ReplayAIAction.Wall)
                return (t.ai.horizontal ? "가로벽 (" : "세로벽 (") + t.ai.wallX.ToString("0") + ", " + t.ai.wallZ.ToString("0") + ")";
            return "둘 곳 없음";
        }

        StringBuilder sb = new StringBuilder();
        foreach (ReplayKey k in t.keys)
        {
            if (sb.Length > 0) sb.Append(", ");
            if (k.key == "Mouse0") sb.Append("클릭 (" + k.cellX + ", " + k.cellY + ")");
            else sb.Append(k.key);
        }
        return sb.Length > 0 ? sb.ToString() : "-";
    }

    // ---------------------------------------------------------
    // 그리기
    // ---------------------------------------------------------
    void OnGUI()
    {
        if (player == null || rowTitles == null) return;

        EnsureStyles();
        GUI.depth = 10; // 플레이어 정보 HUD 보다 아래에 그린다

        float scale = Screen.height / RefHeight;
        float vw = Screen.width / scale;
        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        GUI.DrawTexture(new Rect(0f, 0f, PanelWidth, RefHeight), panelTex);
        GUI.enabled = !confirmResume && !CoachReplayUI.ReportOpen; // 확인창·리포트가 떠 있는 동안 패널 조작은 막는다

        float x = 20f;
        float w = PanelWidth - 40f;
        float y = 150f; // 왼쪽 위의 Player 1 정보 HUD 아래부터 시작

        ReplayData data = player.Data;
        GUI.Label(new Rect(x, y, w, 46f), "리플레이", titleStyle);
        y += 48f;

        string mode = data.mode == "PVE" ? "PVE · " + data.difficulty : "PVP";
        GUI.Label(new Rect(x, y, w, 30f), mode + "   " + data.date, textStyle);
        y += 32f;

        string state = player.IsSeeking ? "이동 중..." : (player.IsPlaying ? "재생 중" : "일시정지");
        GUI.Label(new Rect(x, y, w, 30f), "턴 " + player.AppliedTurns + " / " + player.TotalTurns + "   " + state, textStyle);
        y += 34f;

        if (!string.IsNullOrEmpty(player.Warning))
        {
            GUI.Label(new Rect(x, y, w, 30f), player.Warning, warnStyle);
            y += 34f;
        }

        // 이전 턴 / 재생·일시정지 / 다음 턴
        float bw = (w - 16f) / 3f;
        if (GUI.Button(new Rect(x, y, bw, 52f), "이전 턴", buttonStyle)) player.PreviousTurn();
        if (GUI.Button(new Rect(x + bw + 8f, y, bw, 52f), player.IsPlaying ? "일시정지" : "재생", buttonStyle)) TogglePlay();
        if (GUI.Button(new Rect(x + (bw + 8f) * 2f, y, bw, 52f), "다음 턴", buttonStyle)) player.NextTurn();
        y += 60f;

        // 배속
        float sw = (w - 6f * (Speeds.Length - 1)) / Speeds.Length;
        Color oldBg = GUI.backgroundColor;
        for (int i = 0; i < Speeds.Length; i++)
        {
            GUI.backgroundColor = Mathf.Approximately(player.Speed, Speeds[i]) ? new Color(0.45f, 0.75f, 1f) : oldBg;
            if (GUI.Button(new Rect(x + (sw + 6f) * i, y, sw, 44f), SpeedLabels[i], buttonStyle)) player.Speed = Speeds[i];
        }
        GUI.backgroundColor = oldBg;
        y += 54f;

        // 아래쪽 버튼 영역을 뺀 나머지가 턴 목록
        float bottomHeight = BottomAreaHeight();
        float listHeight = RefHeight - y - bottomHeight - 20f;
        DrawTurnList(new Rect(x, y, w, listHeight));

        DrawBottom(x, RefHeight - bottomHeight - 10f, w);

        GUI.enabled = true;
        if (confirmResume) DrawResumeConfirm(vw);

        GUI.matrix = oldMatrix;
    }

    void DrawTurnList(Rect area)
    {
        int count = rowTitles.Count;
        int current = player.AppliedTurns; // 0 = 시작 상태

        // 재생이 진행되면 현재 턴이 보이도록 따라간다
        if (current != lastShownTurn)
        {
            lastShownTurn = current;
            float target = current * RowHeight - (area.height - RowHeight) / 2f;
            scroll.y = Mathf.Clamp(target, 0f, Mathf.Max(0f, count * RowHeight - area.height));
        }

        Rect content = new Rect(0f, 0f, area.width - 24f, count * RowHeight);
        scroll = GUI.BeginScrollView(area, scroll, content);

        Color oldBg = GUI.backgroundColor;
        for (int i = 0; i < count; i++)
        {
            Rect row = new Rect(0f, i * RowHeight, content.width, RowHeight - 4f);
            if (row.yMax < scroll.y || row.y > scroll.y + area.height) continue; // 보이는 행만 그린다

            GUI.backgroundColor = (i == current) ? new Color(0.45f, 0.75f, 1f) : oldBg;
            if (GUI.Button(row, GUIContent.none, buttonStyle)) player.SeekTo(i);

            GUI.Label(new Rect(row.x + 12f, row.y + 4f, row.width - 20f, 26f), rowTitles[i], rowTitleStyle);
            DrawVerdict(row, i - 1);
            GUI.Label(new Rect(row.x + 12f, row.y + 28f, row.width - 20f, 22f), rowDetails[i], rowDetailStyle);
        }
        GUI.backgroundColor = oldBg;

        GUI.EndScrollView();
    }

    // AI 코치가 평가한 턴이면 행 오른쪽에 판정 기호를 붙인다 (!! ★ ◎ ○ ?! ? ??)
    void DrawVerdict(Rect row, int turnIndex)
    {
        string symbol;
        Color color;
        if (turnIndex < 0 || CoachReplayUI.Instance == null) return;
        if (!CoachReplayUI.Instance.TryGetVerdict(turnIndex, out symbol, out color)) return;

        Color oldColor = rowTitleStyle.normal.textColor;
        TextAnchor oldAnchor = rowTitleStyle.alignment;
        rowTitleStyle.normal.textColor = color;
        rowTitleStyle.alignment = TextAnchor.UpperRight;
        GUI.Label(new Rect(row.x + 12f, row.y + 4f, row.width - 24f, 26f), symbol, rowTitleStyle);
        rowTitleStyle.normal.textColor = oldColor;
        rowTitleStyle.alignment = oldAnchor;
    }

    float BottomAreaHeight()
    {
        return 176f;
    }

    void DrawBottom(float x, float y, float w)
    {
        ReplayData data = player.Data;

        string result = "";
        if (player.AtEnd && !player.IsBusy)
            result = data.finished ? data.winner + " 승리 (" + data.reason + ")" : "기록 끝 (끝나지 않은 게임)";
        GUI.Label(new Rect(x, y, w, 30f), result, textStyle);
        y += 38f;

        // 이어하기는 일시정지한 턴 경계에서만 가능 (턴 도중이나 끝난 게임의 마지막에서는 불가)
        bool wasEnabled = GUI.enabled;
        GUI.enabled = wasEnabled && player.CanResumeHere;
        if (GUI.Button(new Rect(x, y, w, 56f), "여기서부터 이어하기", buttonStyle)) confirmResume = true;
        GUI.enabled = wasEnabled;
        y += 66f;

        if (GUI.Button(new Rect(x, y, w, 56f), "기록 화면으로 (ESC)", buttonStyle)) ExitToRecords();
    }

    void DrawResumeConfirm(float vw)
    {
        GUI.DrawTexture(new Rect(0f, 0f, vw, RefHeight), dimTex);

        Rect r = new Rect((vw - 640f) / 2f, (RefHeight - 300f) / 2f, 640f, 300f);
        GUI.DrawTexture(r, panelTex);

        GUIStyle centered = new GUIStyle(titleStyle);
        centered.alignment = TextAnchor.MiddleCenter;
        centered.fontSize = 30;
        GUI.Label(new Rect(r.x, r.y + 40f, r.width, 50f), "게임을 재개하시겠습니까? (Y/N)", centered);

        GUIStyle info = new GUIStyle(textStyle);
        info.alignment = TextAnchor.MiddleCenter;
        GUI.Label(new Rect(r.x, r.y + 100f, r.width, 36f), player.AppliedTurns + "턴이 끝난 상태에서 이어서 플레이합니다.", info);

        if (GUI.Button(new Rect(r.x + 80f, r.y + 190f, 200f, 65f), "예 (Y)", buttonStyle)) ConfirmResume();
        if (GUI.Button(new Rect(r.xMax - 280f, r.y + 190f, 200f, 65f), "아니오 (N)", buttonStyle)) confirmResume = false;
    }

    void EnsureStyles()
    {
        if (panelTex == null) panelTex = MakeTex(new Color(0.11f, 0.12f, 0.16f, 1f));
        if (dimTex == null) dimTex = MakeTex(new Color(0f, 0f, 0f, 0.6f));
        if (titleStyle != null) return;

        Font font = QuoridorUIFont.Get(); // 게임의 다른 화면과 같은 한글 글꼴

        titleStyle = new GUIStyle(GUI.skin.label);
        titleStyle.font = font;
        titleStyle.fontSize = 34;
        titleStyle.fontStyle = FontStyle.Bold;
        titleStyle.normal.textColor = Color.white;

        textStyle = new GUIStyle(GUI.skin.label);
        textStyle.font = font;
        textStyle.fontSize = 22;
        textStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);

        warnStyle = new GUIStyle(textStyle);
        warnStyle.fontStyle = FontStyle.Bold;
        warnStyle.normal.textColor = new Color(1f, 0.4f, 0.35f);

        buttonStyle = new GUIStyle(GUI.skin.button);
        buttonStyle.font = font;
        buttonStyle.fontSize = 22;
        buttonStyle.fontStyle = FontStyle.Bold;

        rowTitleStyle = new GUIStyle(GUI.skin.label);
        rowTitleStyle.font = font;
        rowTitleStyle.fontSize = 20;
        rowTitleStyle.fontStyle = FontStyle.Bold;
        rowTitleStyle.normal.textColor = Color.white;
        rowTitleStyle.clipping = TextClipping.Clip;
        rowTitleStyle.wordWrap = false;

        rowDetailStyle = new GUIStyle(rowTitleStyle);
        rowDetailStyle.fontSize = 16;
        rowDetailStyle.fontStyle = FontStyle.Normal;
        rowDetailStyle.normal.textColor = new Color(0.8f, 0.8f, 0.8f);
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
