using System.Collections.Generic;
using System.Text;
using QuoridorAI;
using Unity.MLAgents.Policies;
using Unity.Sentis;
using UnityEngine;

// AI 코치 복기 화면. 리플레이 화면의 오른쪽에 붙어, 방금 재생된 수의 판정과 근거를 보여 준다.
//  - 판정과 설명: CoachEngine (수읽기 봇 QuoridorSearchBot 으로 몇 수 앞까지 읽은 값)
//  - 참고: 같은 상황에서 강화학습 AI 가 고른 수 (보드에는 손대지 않고 모델에 묻기만 한다)
//  - 전체 리포트: 정확도, 판정 분포, 약점 Top 3 와 조언, 다시 볼 수
// GameManager 가 리플레이 모드일 때 자동으로 붙인다.
public class CoachReplayUI : MonoBehaviour, IQuoridorAgentHost
{
    public static CoachReplayUI Instance { get; private set; }

    public const float PanelWidth = 430f;
    private const float AITimeout = 3f;
    private static readonly Color BestMoveColor = new Color(1f, 0.85f, 0.1f, 0.9f);

    public static readonly Color[] VerdictColors =
    {
        new Color(0.25f, 0.85f, 0.95f), // 탁월
        new Color(0.35f, 0.85f, 0.4f),  // 최선
        new Color(0.55f, 0.82f, 0.45f), // 훌륭
        new Color(0.75f, 0.82f, 0.6f),  // 좋음
        new Color(1f, 0.85f, 0.3f),     // 부정확
        new Color(1f, 0.6f, 0.25f),     // 실수
        new Color(1f, 0.38f, 0.33f)     // 블런더
    };

    // 씬을 다시 열어도(이전 턴으로 이동) 유지되는 화면 상태
    public static bool OpenReportOnStart;
    private static bool collapsed;
    private static bool reportOpen;
    private static int reportPlayer;        // 리포트에서 보는 플레이어 (0 = 자동)
    private static int lastBlockedFrame = -1;

    public static bool ReportOpen { get { return reportOpen && Instance != null; } }

    // 리포트가 떠 있는 동안에는 리플레이 화면이 키를 받지 않는다 (닫는 프레임 포함)
    public static bool BlocksInput { get { return ReportOpen || lastBlockedFrame == Time.frameCount; } }

    // 리플레이 화면이 비워 둘 오른쪽 폭 (화면 너비에 대한 비율)
    public static float PanelFraction
    {
        get
        {
            if (Instance == null || collapsed) return 0f;
            return PanelWidth * (Screen.height / QuoridorGUI.RefHeight) / Screen.width;
        }
    }

    private ReplayPlayer player;
    private GameManager gm;
    private ReplayData data;
    private CoachJob job;
    private CoachGameReview review;
    private CoachReport report;
    private int reportBuiltFor = -1;
    private Vector2 reportScroll;

    // 강화학습 AI 에게 묻기
    private QuoridorAgent agent;
    private QuoridorBoard aiBoard;
    private int aiIndex = -1;     // 지금 묻고 있는 decisions 의 위치
    private float aiWaited;
    private bool aiPending;       // 모델의 답을 기다리는 중
    private bool aiFinished;
    private readonly bool[] legalBuffer = new bool[QuoridorBoard.ActionCount];

    // 보드 위 표시
    private QuoridorBoardMarker marker;
    private int markedTurn = -2;

    // API 설명 (수마다 한 번 받아 둔다)
    private readonly Dictionary<int, string> llmText = new Dictionary<int, string>();
    private int llmWaitingTurn = -1;
    private readonly HashSet<int> llmFailed = new HashSet<int>(); // 설명을 받지 못한 턴 (다시 묻지 않는다)

    public QuoridorBoard Board { get { return aiBoard; } }

    void Awake()
    {
        Instance = this;
        gm = GetComponent<GameManager>();
        data = ReplaySession.Data;
        marker = new QuoridorBoardMarker("Coach best move", BestMoveColor);
        if (OpenReportOnStart)
        {
            reportOpen = true;
            collapsed = false;
            OpenReportOnStart = false;
        }
    }

    void Start()
    {
        player = GetComponent<ReplayPlayer>();
        job = CoachService.Get(data);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (marker != null) marker.Destroy();
        if (agent != null) Destroy(agent.gameObject);
    }

    // 리플레이에서 실제 플레이로 넘어갈 때(이어하기) 호출
    public void Close()
    {
        reportOpen = false;
        Destroy(this);
    }

    // ---------------------------------------------------------
    // 진행
    // ---------------------------------------------------------
    void Update()
    {
        if (reportOpen) lastBlockedFrame = Time.frameCount;
        if (job == null || player == null) return;

        if (review == null)
        {
            job.Poll();
            if (job.Review != null)
            {
                review = job.Review;
                aiFinished = review.hasAI;
            }
        }

        if (review != null && !aiFinished) AskNextAI();

        if (reportOpen && Input.GetKeyDown(KeyCode.Escape)) reportOpen = false;

        UpdateMarker();
        marker.Pulse();
    }

    CoachDecision Current()
    {
        if (review == null || player == null) return null;
        return review.ForTurn(player.AppliedTurns - 1);
    }

    int ViewPlayer()
    {
        if (reportPlayer != 0 && CoachEngine.IsReviewedPlayer(data, reportPlayer)) return reportPlayer;
        return CoachEngine.IsReviewedPlayer(data, 1) ? 1 : 2;
    }

    bool BothReviewed()
    {
        return CoachEngine.IsReviewedPlayer(data, 1) && CoachEngine.IsReviewedPlayer(data, 2);
    }

    // 방금 재생된 수가 최선이 아니었으면, 코치의 최선을 노란색으로 보여 준다
    void UpdateMarker()
    {
        CoachDecision d = (collapsed || reportOpen || player.IsBusy) ? null : Current();
        int turn = (d != null && !d.isBest) ? d.turnIndex : -1;
        if (turn == markedTurn) return;
        markedTurn = turn;

        if (turn < 0) marker.Hide();
        else marker.Show(CoachEngine.BoardBefore(data, d.turnIndex), d.player - 1, d.bestAction);
    }

    // ---------------------------------------------------------
    // 강화학습 AI 의 선택 (수마다 한 번씩 차례로 묻는다)
    // ---------------------------------------------------------
    ModelAsset FindModel()
    {
        QuoridorRLBrain brain = (gm != null && gm.player2 != null) ? gm.player2.GetComponent<QuoridorRLBrain>() : null;
        if (brain == null) return null;
        if (brain.hardModel != null) return brain.hardModel;
        if (brain.normalModel != null) return brain.normalModel;
        return brain.beginnerModel;
    }

    void AskNextAI()
    {
        if (aiPending)
        {
            aiWaited += Time.unscaledDeltaTime;
            if (aiWaited < AITimeout) return;
            aiPending = false;
            aiIndex++; // 답이 오지 않으면 이 수는 건너뛴다
        }

        if (agent == null)
        {
            ModelAsset model = FindModel();
            if (model == null)
            {
                aiFinished = true; // 모델이 없으면 계산 모델의 판정만 보여 준다
                return;
            }
            agent = QuoridorAgent.Create(null, "Coach_Agent", this, 0, 0, model, BehaviorType.InferenceOnly, true);
            aiIndex = 0;
        }

        while (aiIndex < review.decisions.Count && review.decisions[aiIndex].aiAction >= 0) aiIndex++;
        if (aiIndex >= review.decisions.Count)
        {
            aiFinished = true;
            aiBoard = null;
            review.hasAI = true;
            CoachService.Save(review);
            reportBuiltFor = -1; // 판정이 바뀌었을 수 있으니 리포트를 다시 만든다
            return;
        }

        CoachDecision d = review.decisions[aiIndex];
        aiBoard = CoachEngine.BoardBefore(data, d.turnIndex);
        agent.playerIndex = d.player - 1;
        aiWaited = 0f;
        aiPending = true;
        agent.RequestDecision(); // 다음 Academy 스텝(FixedUpdate)에 OnAgentAction 으로 답이 온다
    }

    public void OnAgentAction(QuoridorAgent from, int realAction)
    {
        if (!aiPending || review == null || aiIndex < 0 || aiIndex >= review.decisions.Count || aiBoard == null) return;
        aiPending = false;

        CoachDecision d = review.decisions[aiIndex];
        int me = d.player - 1;
        aiBoard.GetLegalActions(me, legalBuffer);
        int action = realAction;
        if (action < 0 || action >= legalBuffer.Length || !legalBuffer[action]) action = aiBoard.GetGreedyPawnAction(me);

        CoachEngine.ApplyAIChoice(d, aiBoard, action);
        aiIndex++; // 다음 프레임에 다음 수를 묻는다
        reportBuiltFor = -1;
    }

    // ---------------------------------------------------------
    // 턴 목록에 붙일 판정 (ReplayUI 가 사용)
    // ---------------------------------------------------------
    public bool TryGetVerdict(int turnIndex, out string symbol, out Color color)
    {
        symbol = "";
        color = Color.white;
        CoachDecision d = review != null ? review.ForTurn(turnIndex) : null;
        if (d == null) return false;
        symbol = CoachEngine.VerdictSymbol(d.verdict);
        color = VerdictColors[d.verdict];
        return true;
    }

    void JumpToMistake(int direction)
    {
        if (review == null) return;
        int current = player.AppliedTurns - 1;
        int viewPlayer = BothReviewed() ? 0 : ViewPlayer();
        CoachDecision target = null;

        foreach (CoachDecision d in review.ForPlayer(viewPlayer))
        {
            if (d.verdict < (int)CoachVerdict.Inaccuracy) continue;
            if (direction > 0 && d.turnIndex > current) { target = d; break; }
            if (direction < 0 && d.turnIndex < current) target = d;
        }
        if (target != null) player.SeekTo(target.turnIndex + 1);
    }

    // ---------------------------------------------------------
    // API 설명
    // ---------------------------------------------------------
    private const string CoachPrompt =
        "너는 쿼리도(Quoridor) 보드게임 복기를 도와주는 친절한 코치다. " +
        "플레이어가 둔 수 하나에 대한 프로그램의 판정과 계산된 사실이 주어진다. " +
        "주어진 사실만 근거로, 이 수가 왜 그런 판정을 받았는지와 다음에 무엇을 살펴보면 좋은지를 설명해라. " +
        "사실에 없는 보드 상황이나 앞으로의 전개는 지어내지 마라. " +
        "한국어 존댓말로 두세 문장, 전체 160자 이내로 쓴다. 마크다운이나 따옴표, 머리말 없이 설명 문장만 출력한다.";

    static string FactsFor(CoachDecision d)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("판정: ").Append(CoachEngine.VerdictName(d.verdict)).Append('\n');
        sb.Append("둔 수: ").Append(d.takenLabel).Append('\n');
        sb.Append("코치가 계산한 최선: ").Append(d.bestLabel).Append(d.isBest ? " (둔 수와 같음)" : "").Append('\n');
        sb.Append("[계산된 사실]\n");
        sb.Append("- 최선 대비 손해: 약 ").Append(d.loss.ToString("0.#")).Append("칸\n");
        sb.Append("- 두기 전 목표까지 최단 거리: 나 ").Append(d.myBefore).Append("칸, 상대 ").Append(d.oppBefore).Append("칸\n");
        sb.Append("- 둔 뒤: 나 ").Append(d.myAfter).Append("칸, 상대 ").Append(d.oppAfter).Append("칸\n");
        if (!d.isBest)
            sb.Append("- 최선을 뒀다면: 나 ").Append(d.bestMyAfter).Append("칸, 상대 ").Append(d.bestOppAfter).Append("칸\n");
        sb.Append("- 두기 전 남은 벽: 나 ").Append(d.myWalls).Append("개, 상대 ").Append(d.oppWalls).Append("개\n");
        if (d.Tag != CoachTag.None) sb.Append("- 실수 유형: ").Append(CoachEngine.TagTitle(d.Tag)).Append('\n');
        if (d.aiAction >= 0)
            sb.Append("- 강화학습 AI가 같은 상황에서 고른 수: ").Append(d.aiLabel).Append(d.matchesAI ? " (둔 수와 같음)" : "").Append('\n');
        return sb.ToString();
    }

    void AskLLM(CoachDecision d)
    {
        int turn = d.turnIndex;
        llmWaitingTurn = turn;
        StartCoroutine(QuoridorHintLLM.Ask(CoachPrompt, FactsFor(d), 320, text =>
        {
            if (llmWaitingTurn == turn) llmWaitingTurn = -1;
            if (!string.IsNullOrEmpty(text)) llmText[turn] = text;
            else llmFailed.Add(turn);
        }));
    }

    // ---------------------------------------------------------
    // 그리기
    // ---------------------------------------------------------
    void OnGUI()
    {
        if (player == null || job == null) return;

        Matrix4x4 old;
        float vw = QuoridorGUI.Begin(out old);

        if (reportOpen)
        {
            GUI.depth = -20; // 모든 화면 위
            DrawReport(vw);
        }
        else
        {
            GUI.depth = 10;  // 플레이어 정보 HUD 보다 아래 (리플레이 패널과 같음)
            if (collapsed)
            {
                if (GUI.Button(new Rect(vw - 170f, 150f, 150f, 46f), "AI 코치 열기", QuoridorGUI.SmallButton)) collapsed = false;
            }
            else DrawPanel(vw);
        }

        QuoridorGUI.End(old);
    }

    void DrawPanel(float vw)
    {
        float px = vw - PanelWidth;
        QuoridorGUI.Fill(new Rect(px, 0f, PanelWidth, QuoridorGUI.RefHeight), QuoridorGUI.PanelColor);

        float x = px + 20f, w = PanelWidth - 40f;
        float y = 150f; // 오른쪽 위의 Player 2 정보 HUD 아래부터

        GUI.Label(new Rect(x, y, w - 90f, 46f), "AI 코치", QuoridorGUI.Title);
        if (GUI.Button(new Rect(x + w - 84f, y + 4f, 84f, 38f), "접기", QuoridorGUI.SmallButton)) collapsed = true;
        y += 52f;

        if (review == null)
        {
            if (job.Error != null)
            {
                QuoridorGUI.Paragraph(x, y, w, "복기하지 못했습니다: " + job.Error, QuoridorGUI.Text, QuoridorGUI.WarnColor);
                return;
            }
            GUI.Label(new Rect(x, y, w, 30f), "수를 하나씩 평가하는 중... " + Mathf.RoundToInt(job.Progress * 100f) + "%", QuoridorGUI.Text);
            QuoridorGUI.Bar(new Rect(x, y + 36f, w, 10f), job.Progress, QuoridorGUI.AccentColor);
            return;
        }

        // 요약
        EnsureReport();
        if (BothReviewed())
        {
            int view = ViewPlayer();
            Color oldBg = GUI.backgroundColor;
            for (int p = 1; p <= 2; p++)
            {
                GUI.backgroundColor = (view == p) ? QuoridorGUI.AccentColor : oldBg;
                if (GUI.Button(new Rect(x + (p - 1) * (w / 2f + 4f), y, w / 2f - 4f, 38f), "Player " + p, QuoridorGUI.SmallButton)) reportPlayer = p;
            }
            GUI.backgroundColor = oldBg;
            y += 46f;
        }

        string summary = report.decisions == 0
            ? "평가할 수가 없습니다"
            : "정확도 " + Mathf.RoundToInt(report.avgAccuracy) + "%   ·   실수 " + report.verdictCounts[5] + "   블런더 " + report.verdictCounts[6];
        y += QuoridorGUI.Paragraph(x, y, w, summary, QuoridorGUI.Heading, QuoridorGUI.TextColor) + 8f;

        float bw = (w - 16f) / 3f;
        if (GUI.Button(new Rect(x, y, bw, 46f), "◀ 실수", QuoridorGUI.SmallButton)) JumpToMistake(-1);
        if (GUI.Button(new Rect(x + bw + 8f, y, bw, 46f), "실수 ▶", QuoridorGUI.SmallButton)) JumpToMistake(1);
        if (GUI.Button(new Rect(x + (bw + 8f) * 2f, y, bw, 46f), "리포트", QuoridorGUI.SmallButton)) reportOpen = true;
        y += 58f;

        QuoridorGUI.Fill(new Rect(x, y, w, 2f), QuoridorGUI.PanelLightColor);
        y += 14f;

        DrawDecision(x, y, w);

        QuoridorGUI.Label(new Rect(x, QuoridorGUI.RefHeight - 76f, w, 66f),
            "코치는 수읽기 봇이 " + CoachEngine.SearchDepth + "수 앞까지 읽은 결과로 판정합니다. 강화학습 AI의 선택은 참고용입니다.",
            QuoridorGUI.Small, QuoridorGUI.MutedColor);
    }

    void DrawDecision(float x, float y, float w)
    {
        if (player.IsBusy || player.IsSeeking)
        {
            GUI.Label(new Rect(x, y, w, 30f), "재생 중...", QuoridorGUI.Text);
            return;
        }

        CoachDecision d = Current();
        if (d == null)
        {
            string hint = player.AppliedTurns == 0
                ? "턴을 넘기면 방금 둔 수의 평가가 여기에 나옵니다.\n\n왼쪽 턴 목록의 기호가 판정입니다.\n!! 탁월  ★ 최선  ◎ 훌륭  ○ 좋음\n?! 부정확  ? 실수  ?? 블런더"
                : "이 턴은 복기 대상이 아닙니다 (AI 또는 상대가 둔 수).";
            QuoridorGUI.Paragraph(x, y, w, hint, QuoridorGUI.Text, QuoridorGUI.TextColor);
            return;
        }

        Color vc = VerdictColors[d.verdict];
        GUI.Label(new Rect(x, y, w, 28f), d.turnNumber + "턴 · Player " + d.player + " · " + d.takenLabel, QuoridorGUI.Text);
        y += 32f;

        QuoridorGUI.Label(new Rect(x, y, w, 44f), CoachEngine.VerdictSymbol(d.verdict) + "  " + CoachEngine.VerdictName(d.verdict), QuoridorGUI.Title, vc);
        QuoridorGUI.Label(new Rect(x, y + 8f, w, 30f), "정확도 " + Mathf.RoundToInt(d.accuracy), QuoridorGUI.Text, QuoridorGUI.MutedColor, TextAnchor.UpperRight);
        y += 52f;

        y += QuoridorGUI.Paragraph(x, y, w, d.situation, QuoridorGUI.Small, QuoridorGUI.MutedColor) + 8f;
        y += QuoridorGUI.Paragraph(x, y, w, d.reasoning, QuoridorGUI.Text, QuoridorGUI.TextColor) + 8f;

        // 설명은 한 곳에만 보여 준다. 실수한 수(부정확·실수·블런더)는 API 키가 있으면 AI 코치의 설명을 자동으로 받아
        // 계산으로 만든 설명 자리에 바꿔 넣는다. 키가 없거나 받지 못하면 계산으로 만든 설명이 그대로 남는다.
        bool wantsAI = d.verdict >= 4 && QuoridorHintLLM.HasApiKey;
        if (wantsAI && !llmText.ContainsKey(d.turnIndex) && !llmFailed.Contains(d.turnIndex) && llmWaitingTurn < 0) AskLLM(d);

        string verdictText;
        bool fromAI = llmText.TryGetValue(d.turnIndex, out verdictText);
        if (!fromAI) verdictText = d.justification;
        if (fromAI)
        {
            QuoridorGUI.Label(new Rect(x, y, w, 24f), "AI 코치의 설명", QuoridorGUI.Small, QuoridorGUI.AccentColor);
            y += 28f;
        }
        y += QuoridorGUI.Paragraph(x, y, w, verdictText, QuoridorGUI.Text, QuoridorGUI.TextColor) + 8f;
        if (wantsAI && llmWaitingTurn == d.turnIndex)
            y += QuoridorGUI.Paragraph(x, y, w, "AI 코치가 더 자세한 설명을 쓰는 중...", QuoridorGUI.Small, QuoridorGUI.MutedColor) + 4f;
        y += 4f;

        if (!d.isBest)
            y += QuoridorGUI.Paragraph(x, y, w, "코치의 최선: " + d.bestLabel + " (노란 표시)", QuoridorGUI.Text, BestMoveColor) + 6f;

        string ai;
        if (d.aiAction >= 0) ai = "강화학습 AI의 선택: " + d.aiLabel + (d.matchesAI ? "  — 내 수와 같음" : "");
        else ai = aiFinished ? "" : "강화학습 AI의 선택을 확인하는 중...";
        if (ai.Length > 0)
            y += QuoridorGUI.Paragraph(x, y, w, ai, QuoridorGUI.Text, d.matchesAI ? QuoridorGUI.GoodColor : QuoridorGUI.AccentColor) + 12f;

        // 후보 (최선 대비 차이)
        if (d.top.Count > 1 && d.valueBest < CoachEngine.WinValue - 1f && d.valueBest > -CoachEngine.WinValue + 1f)
        {
            GUI.Label(new Rect(x, y, w, 24f), "코치가 본 후보", QuoridorGUI.Small);
            y += 26f;
            for (int i = 0; i < d.top.Count; i++)
            {
                CoachOption o = d.top[i];
                float diff = o.value - d.top[0].value;
                string value = o.value <= -CoachEngine.WinValue + 1f ? "패배" : (diff >= -0.05f ? "최선" : diff.ToString("0.#") + "칸");
                QuoridorGUI.Label(new Rect(x, y, w, 26f), (i + 1) + ". " + o.label, QuoridorGUI.Small,
                    o.action == d.action ? Color.white : QuoridorGUI.TextColor);
                QuoridorGUI.Label(new Rect(x, y, w, 26f), value, QuoridorGUI.Small, QuoridorGUI.MutedColor, TextAnchor.UpperRight);
                y += 26f;
            }
            y += 10f;
        }

    }

    void EnsureReport()
    {
        int view = ViewPlayer();
        if (report != null && reportBuiltFor == view) return;
        report = CoachEngine.BuildReport(review.ForPlayer(view));
        reportBuiltFor = view;
    }

    // ---------------------------------------------------------
    // 전체 리포트
    // ---------------------------------------------------------
    void DrawReport(float vw)
    {
        QuoridorGUI.Dim(vw);

        float w = Mathf.Min(1240f, vw - 40f), h = 960f;
        Rect r = new Rect((vw - w) / 2f, (QuoridorGUI.RefHeight - h) / 2f, w, h);
        QuoridorGUI.Window(r); // 다른 창과 같은 틀

        float x = r.x + 36f, y = r.y + 26f, cw = r.width - 72f;

        GUI.Label(new Rect(x, y, cw - 200f, 46f), "AI 코치 리포트", QuoridorGUI.Title);
        if (GUI.Button(new Rect(r.xMax - 196f, y, 160f, 46f), "닫기 (ESC)", QuoridorGUI.SmallButton)) reportOpen = false;
        y += 54f;

        string mode = data.mode == "PVE" ? "PVE · " + data.difficulty : (data.mode == "ONLINE" ? "온라인" : "PVP");
        GUI.Label(new Rect(x, y, cw, 28f), mode + "   " + data.date + "   " +
            (data.finished ? data.winner + " 승리 (" + data.reason + ")" : "끝나지 않은 게임"), QuoridorGUI.Text);
        y += 40f;

        if (review == null)
        {
            if (job.Error != null)
            {
                QuoridorGUI.Paragraph(x, y, cw, "복기하지 못했습니다: " + job.Error, QuoridorGUI.Text, QuoridorGUI.WarnColor);
                return;
            }
            GUI.Label(new Rect(x, y, cw, 30f), "수를 하나씩 평가하는 중... " + Mathf.RoundToInt(job.Progress * 100f) + "%", QuoridorGUI.Text);
            QuoridorGUI.Bar(new Rect(x, y + 40f, cw, 12f), job.Progress, QuoridorGUI.AccentColor);
            return;
        }

        EnsureReport();

        if (BothReviewed())
        {
            int view = ViewPlayer();
            Color oldBg = GUI.backgroundColor;
            for (int p = 1; p <= 2; p++)
            {
                GUI.backgroundColor = (view == p) ? QuoridorGUI.AccentColor : oldBg;
                if (GUI.Button(new Rect(x + (p - 1) * 168f, y, 160f, 40f), "Player " + p, QuoridorGUI.SmallButton)) reportPlayer = p;
            }
            GUI.backgroundColor = oldBg;
            y += 52f;
        }

        if (report.decisions == 0)
        {
            GUI.Label(new Rect(x, y, cw, 30f), "이 게임에는 평가할 수가 없습니다.", QuoridorGUI.Text);
            return;
        }

        float leftW = 440f, gap = 40f;
        float rx = x + leftW + gap, rw = cw - leftW - gap;
        float top = y;

        // ---- 왼쪽: 숫자 ----
        QuoridorGUI.Label(new Rect(x, y, leftW, 70f), Mathf.RoundToInt(report.avgAccuracy) + "%", QuoridorGUI.Title,
            AccuracyColor(report.avgAccuracy));
        GUI.Label(new Rect(x + 110f, y + 6f, leftW - 110f, 30f), "정확도 · 평가한 수 " + report.decisions + "개", QuoridorGUI.Text);
        y += 50f;
        string sub = "최선 대비 손해 합계 " + report.totalLoss.ToString("0.#") + "칸";
        if (report.aiCompared > 0) sub += "\n강화학습 AI와 같은 선택 " + report.aiAgreed + " / " + report.aiCompared;
        else if (!aiFinished) sub += "\n강화학습 AI의 선택을 확인하는 중...";
        y += QuoridorGUI.Paragraph(x, y, leftW, sub, QuoridorGUI.Small, QuoridorGUI.MutedColor) + 18f;

        GUI.Label(new Rect(x, y, leftW, 36f), "판정 분포", QuoridorGUI.Heading);
        y += 42f;
        for (int v = 0; v < 7; v++)
        {
            int count = report.verdictCounts[v];
            QuoridorGUI.Label(new Rect(x, y, 130f, 26f), CoachEngine.VerdictSymbol(v) + " " + CoachEngine.VerdictName(v), QuoridorGUI.Small, VerdictColors[v]);
            QuoridorGUI.Bar(new Rect(x + 135f, y + 6f, leftW - 190f, 14f), count / (float)report.decisions, VerdictColors[v]);
            QuoridorGUI.Label(new Rect(x + leftW - 50f, y, 50f, 26f), count.ToString(), QuoridorGUI.Small, QuoridorGUI.TextColor, TextAnchor.UpperRight);
            y += 28f;
        }
        y += 16f;

        GUI.Label(new Rect(x, y, leftW, 36f), "구간별 평균 손해", QuoridorGUI.Heading);
        y += 42f;
        foreach (CoachPhaseStat phase in report.phases)
        {
            string line = phase.decisions == 0
                ? phase.name + "  -"
                : phase.name + "  " + phase.AvgLoss.ToString("0.0") + "칸 (수 " + phase.decisions + "개, 실수 " + phase.mistakes + ")";
            GUI.Label(new Rect(x, y, leftW, 26f), line, QuoridorGUI.Small);
            y += 28f;
        }
        y += 16f;

        if (report.strengths.Count > 0)
        {
            GUI.Label(new Rect(x, y, leftW, 36f), "잘한 점", QuoridorGUI.Heading);
            y += 42f;
            foreach (string s in report.strengths)
                y += QuoridorGUI.Paragraph(x, y, leftW, "· " + s, QuoridorGUI.Small, QuoridorGUI.GoodColor) + 4f;
        }

        // ---- 오른쪽: 약점과 다시 볼 수 ----
        Rect area = new Rect(rx, top, rw, r.yMax - top - 70f);
        float contentHeight = RightColumn(0f, 0f, rw - 24f, false);
        reportScroll = GUI.BeginScrollView(area, reportScroll, new Rect(0f, 0f, rw - 24f, contentHeight));
        RightColumn(0f, 0f, rw - 24f, true);
        GUI.EndScrollView();

        QuoridorGUI.Label(new Rect(x, r.yMax - 56f, cw, 44f),
            "판정은 수읽기 봇이 " + CoachEngine.SearchDepth + "수 앞까지 읽은 결과를 기준으로 합니다. 더 멀리 내다본 수는 낮게 평가될 수 있어, 강화학습 AI와 같은 수는 '좋음' 이상으로 봅니다.",
            QuoridorGUI.Small, QuoridorGUI.MutedColor);
    }

    // draw = false 면 높이만 계산한다
    float RightColumn(float x, float y, float w, bool draw)
    {
        if (draw) GUI.Label(new Rect(x, y, w, 36f), "약점 Top " + Mathf.Max(1, report.weaknesses.Count), QuoridorGUI.Heading);
        y += 44f;

        if (report.weaknesses.Count == 0)
        {
            if (draw) QuoridorGUI.Label(new Rect(x, y, w, 28f), "뚜렷한 약점이 없습니다. 부정확 이상인 수가 없었습니다.", QuoridorGUI.Text, QuoridorGUI.GoodColor);
            y += 40f;
        }

        foreach (CoachTagStat s in report.weaknesses)
        {
            if (draw)
            {
                QuoridorGUI.Label(new Rect(x, y, w, 28f), s.title + "  ×" + s.count, QuoridorGUI.Text, Color.white);
                QuoridorGUI.Label(new Rect(x, y, w, 28f), "손해 " + s.loss.ToString("0.#") + "칸 (" + Mathf.RoundToInt(s.share * 100f) + "%)",
                    QuoridorGUI.Small, QuoridorGUI.MutedColor, TextAnchor.UpperRight);
            }
            y += 32f;
            y += QuoridorGUI.Paragraph(draw, x, y, w, "조언: " + s.advice, QuoridorGUI.Small, QuoridorGUI.AccentColor) + 8f;

            float bx = x;
            foreach (CoachDecision d in s.examples)
            {
                if (draw && GUI.Button(new Rect(bx, y, 120f, 38f), d.turnNumber + "턴 보기", QuoridorGUI.SmallButton)) GoTo(d);
                bx += 128f;
            }
            y += 54f;
        }

        if (draw) GUI.Label(new Rect(x, y, w, 36f), "다시 볼 수", QuoridorGUI.Heading);
        y += 44f;

        if (report.worst.Count == 0)
        {
            if (draw) GUI.Label(new Rect(x, y, w, 28f), "손해가 1칸 이상인 수가 없습니다.", QuoridorGUI.Text);
            y += 36f;
        }

        foreach (CoachDecision d in report.worst)
        {
            if (draw)
            {
                QuoridorGUI.Fill(new Rect(x, y, w, 76f), QuoridorGUI.PanelLightColor);
                QuoridorGUI.Label(new Rect(x + 12f, y + 6f, 60f, 30f), CoachEngine.VerdictSymbol(d.verdict), QuoridorGUI.Heading, VerdictColors[d.verdict]);
                QuoridorGUI.Label(new Rect(x + 64f, y + 8f, w - 200f, 28f), d.turnNumber + "턴 · " + d.takenLabel, QuoridorGUI.Text, Color.white);
                QuoridorGUI.Label(new Rect(x + 64f, y + 40f, w - 200f, 26f), "최선: " + d.bestLabel + "  (-" + d.loss.ToString("0.#") + "칸)", QuoridorGUI.Small, QuoridorGUI.MutedColor);
                if (GUI.Button(new Rect(x + w - 124f, y + 16f, 112f, 44f), "보기", QuoridorGUI.SmallButton)) GoTo(d);
            }
            y += 84f;
        }
        return y;
    }

    void GoTo(CoachDecision d)
    {
        reportOpen = false;
        collapsed = false;
        player.SeekTo(d.turnIndex + 1);
    }

    public static Color AccuracyColor(float accuracy)
    {
        if (accuracy >= 85f) return VerdictColors[1];
        if (accuracy >= 70f) return VerdictColors[3];
        if (accuracy >= 55f) return VerdictColors[4];
        return VerdictColors[5];
    }
}
