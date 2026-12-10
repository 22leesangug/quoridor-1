using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// 플레이 기록 창의 "AI 코치 종합 리포트".
// 최근 게임들을 한꺼번에 복기해서 평균 정확도, 판정 분포, 반복되는 약점과 조언을 보여 준다.
// 씬 파일은 바꾸지 않고, MainUI 씬이 열릴 때 코드로 붙는다. 기록 창(MenuPagesUI)에서 AI 코칭을 켜면 열 수 있다.
public class CoachOverviewUI : MonoBehaviour
{
    private const string MenuSceneName = "MainUI";

    private static CoachOverviewUI instance;
    public static bool IsOpen { get { return instance != null && instance.open; } }
    public static int ClosedFrame = -1; // 닫은 프레임 (같은 ESC 로 뒤의 기록 창까지 닫히지 않게)

    public static void OpenFromMenu(string gameScene)
    {
        if (instance == null) return;
        if (!string.IsNullOrEmpty(gameScene)) instance.gameSceneName = gameScene;
        instance.Open();
    }
    private const int MaxGames = 20;
    private const int MinTurns = 4; // 이보다 짧은 기록은 평가하지 않는다

    private class Entry
    {
        public GameRecord record;
        public ReplayData data;
        public CoachJob job;
        public CoachReport report; // 이 게임만의 리포트
    }

    private readonly List<Entry> entries = new List<Entry>();
    private readonly Dictionary<CoachDecision, Entry> owner = new Dictionary<CoachDecision, Entry>();
    private CoachReport total;
    private bool open;
    private bool loaded;
    private List<Canvas> hiddenCanvases;
    private Vector2 leftScroll, rightScroll;
    private string gameSceneName = "SampleScene";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SceneManager.sceneLoaded += (scene, mode) => Attach(scene);
        Attach(SceneManager.GetActiveScene());
    }

    static void Attach(Scene scene)
    {
        if (scene.name != MenuSceneName) return;
        if (FindObjectOfType<CoachOverviewUI>() != null) return;
        new GameObject("AI Coach overview").AddComponent<CoachOverviewUI>();
    }

    void Awake()
    {
        instance = this;
    }

    void Open()
    {
        if (open) return;
        open = true;
        hiddenCanvases = QuoridorGUI.HideCanvases();
        if (!loaded) LoadGames();
    }

    void Close()
    {
        open = false;
        ClosedFrame = Time.frameCount;
        QuoridorGUI.ShowCanvases(hiddenCanvases);
    }

    void LoadGames()
    {
        loaded = true;
        foreach (GameRecord r in GameRecords.Load())
        {
            if (entries.Count >= MaxGames) break;
            if (r.turnCount < MinTurns || !ReplayStorage.Exists(r.gameId)) continue;

            ReplayData data = ReplayStorage.Load(r.gameId);
            if (data == null) continue;
            entries.Add(new Entry { record = r, data = data, job = CoachService.Get(data) });
        }
    }

    void Update()
    {
        if (!open) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }

        bool changed = false;
        foreach (Entry e in entries)
        {
            if (e.job == null || e.report != null) continue;
            e.job.Poll();
            if (e.job.Review == null) continue;

            List<CoachDecision> decisions = e.job.Review.ForPlayer(0);
            e.report = CoachEngine.BuildReport(decisions);
            foreach (CoachDecision d in decisions) owner[d] = e;
            changed = true;
        }

        if (changed || total == null)
        {
            List<CoachDecision> all = new List<CoachDecision>();
            foreach (Entry e in entries)
                if (e.job != null && e.job.Review != null) all.AddRange(e.job.Review.ForPlayer(0));
            total = CoachEngine.BuildReport(all);
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (open) QuoridorGUI.ShowCanvases(hiddenCanvases);
    }

    int DoneCount()
    {
        int n = 0;
        foreach (Entry e in entries) if (e.report != null || (e.job != null && e.job.Error != null)) n++;
        return n;
    }

    void OpenReplay(Entry e, int seekTurn)
    {
        QuoridorGUI.ShowCanvases(hiddenCanvases);
        ReplaySession.Begin(e.data);
        if (seekTurn > 0) ReplaySession.PrepareSeek(seekTurn);
        else
        {
            ReplaySession.AutoPlay = false;
            CoachReplayUI.OpenReportOnStart = true;
        }
        SceneManager.LoadScene(gameSceneName);
    }

    // ---------------------------------------------------------
    // 그리기
    // ---------------------------------------------------------
    void OnGUI()
    {
        if (!open) return;
        GUI.depth = -20;

        Matrix4x4 old;
        float vw = QuoridorGUI.Begin(out old);
        QuoridorGUI.Dim(vw);

        float w = Mathf.Min(1500f, vw - 140f);
        float x = (vw - w) / 2f, y = 62f;
        QuoridorGUI.Window(new Rect(x - 40f, 30f, w + 80f, QuoridorGUI.RefHeight - 60f)); // 설정 창과 같은 틀

        GUI.Label(new Rect(x, y, w - 240f, 50f), "AI 코치 종합 리포트", QuoridorGUI.Title);
        if (GUI.Button(new Rect(x + w - 220f, y, 220f, 52f), "돌아가기 (ESC)", QuoridorGUI.Button)) { Close(); QuoridorGUI.End(old); return; }
        y += 62f;

        if (entries.Count == 0)
        {
            QuoridorGUI.Paragraph(x, y, w, "복기할 기록이 없습니다. " + MinTurns + "턴 이상 진행한 게임이 있으면 여기에 종합 리포트가 나옵니다.",
                QuoridorGUI.Text, QuoridorGUI.TextColor);
            QuoridorGUI.End(old);
            return;
        }

        int done = DoneCount();
        string status = "최근 " + entries.Count + "판에서 사람이 둔 수를 평가했습니다 (PVE는 Player 1, 온라인은 내 자리, PVP는 양쪽).";
        if (done < entries.Count) status = "복기하는 중... " + done + " / " + entries.Count + "판";
        GUI.Label(new Rect(x, y, w, 28f), status, QuoridorGUI.Text);
        y += 34f;
        if (done < entries.Count)
        {
            float progress = 0f;
            foreach (Entry e in entries) progress += e.job != null ? e.job.Progress : 1f;
            QuoridorGUI.Bar(new Rect(x, y, w, 8f), progress / entries.Count, QuoridorGUI.AccentColor);
        }
        y += 22f;

        float leftW = Mathf.Min(620f, w * 0.44f), gap = 40f;
        float rx = x + leftW + gap, rw = w - leftW - gap;
        float areaH = QuoridorGUI.RefHeight - y - 60f;

        float leftH = LeftColumn(0f, leftW - 24f, false);
        leftScroll = GUI.BeginScrollView(new Rect(x, y, leftW, areaH), leftScroll, new Rect(0f, 0f, leftW - 24f, leftH));
        LeftColumn(0f, leftW - 24f, true);
        GUI.EndScrollView();

        float rightH = RightColumn(0f, rw - 24f, false);
        rightScroll = GUI.BeginScrollView(new Rect(rx, y, rw, areaH), rightScroll, new Rect(0f, 0f, rw - 24f, rightH));
        RightColumn(0f, rw - 24f, true);
        GUI.EndScrollView();

        QuoridorGUI.End(old);
    }

    // 왼쪽: 전체 숫자, 판정 분포, 약점과 조언
    float LeftColumn(float y, float w, bool draw)
    {
        if (total == null || total.decisions == 0)
        {
            if (draw) GUI.Label(new Rect(0f, y, w, 30f), "아직 평가한 수가 없습니다.", QuoridorGUI.Text);
            return y + 40f;
        }

        if (draw)
        {
            QuoridorGUI.Label(new Rect(0f, y, w, 60f), Mathf.RoundToInt(total.avgAccuracy) + "%", QuoridorGUI.Title,
                CoachReplayUI.AccuracyColor(total.avgAccuracy));
            GUI.Label(new Rect(110f, y + 6f, w - 110f, 30f), "평균 정확도 · 평가한 수 " + total.decisions + "개", QuoridorGUI.Text);
        }
        y += 56f;

        if (draw) GUI.Label(new Rect(0f, y, w, 30f), "판정 분포", QuoridorGUI.Heading);
        y += 36f;
        for (int v = 0; v < 7; v++)
        {
            if (draw)
            {
                int count = total.verdictCounts[v];
                QuoridorGUI.Label(new Rect(0f, y, 130f, 26f), CoachEngine.VerdictSymbol(v) + " " + CoachEngine.VerdictName(v), QuoridorGUI.Small, CoachReplayUI.VerdictColors[v]);
                QuoridorGUI.Bar(new Rect(135f, y + 6f, w - 195f, 14f), count / (float)total.decisions, CoachReplayUI.VerdictColors[v]);
                QuoridorGUI.Label(new Rect(w - 55f, y, 55f, 26f), count.ToString(), QuoridorGUI.Small, QuoridorGUI.TextColor, TextAnchor.UpperRight);
            }
            y += 28f;
        }
        y += 18f;

        if (draw) GUI.Label(new Rect(0f, y, w, 30f), "반복되는 약점", QuoridorGUI.Heading);
        y += 38f;
        if (total.weaknesses.Count == 0)
        {
            if (draw) QuoridorGUI.Label(new Rect(0f, y, w, 28f), "뚜렷한 약점이 없습니다.", QuoridorGUI.Text, QuoridorGUI.GoodColor);
            y += 38f;
        }
        foreach (CoachTagStat s in total.weaknesses)
        {
            if (draw)
            {
                QuoridorGUI.Label(new Rect(0f, y, w, 28f), s.title + "  ×" + s.count, QuoridorGUI.Text, Color.white);
                QuoridorGUI.Label(new Rect(0f, y, w, 28f), "손해 " + s.loss.ToString("0.#") + "칸 (" + Mathf.RoundToInt(s.share * 100f) + "%)",
                    QuoridorGUI.Small, QuoridorGUI.MutedColor, TextAnchor.UpperRight);
            }
            y += 30f;
            if (draw) QuoridorGUI.Label(new Rect(0f, y, w, 26f), "조언: " + s.advice, QuoridorGUI.Small, QuoridorGUI.AccentColor);
            y += 30f;

            float bx = 0f;
            foreach (CoachDecision d in s.examples)
            {
                Entry e;
                if (!owner.TryGetValue(d, out e)) continue;
                if (draw && GUI.Button(new Rect(bx, y, 190f, 38f), ShortDate(e.record.date) + " " + d.turnNumber + "턴", QuoridorGUI.SmallButton))
                    OpenReplay(e, d.turnIndex + 1);
                bx += 198f;
            }
            y += 54f;
        }

        if (draw) GUI.Label(new Rect(0f, y, w, 30f), "구간별 평균 손해", QuoridorGUI.Heading);
        y += 36f;
        foreach (CoachPhaseStat phase in total.phases)
        {
            if (draw)
            {
                string line = phase.decisions == 0
                    ? phase.name + "  -"
                    : phase.name + "  " + phase.AvgLoss.ToString("0.0") + "칸 (수 " + phase.decisions + "개, 실수 " + phase.mistakes + ")";
                GUI.Label(new Rect(0f, y, w, 26f), line, QuoridorGUI.Small);
            }
            y += 28f;
        }
        y += 18f;

        if (total.strengths.Count > 0)
        {
            if (draw) GUI.Label(new Rect(0f, y, w, 30f), "잘한 점", QuoridorGUI.Heading);
            y += 36f;
            foreach (string s in total.strengths)
            {
                if (draw) QuoridorGUI.Label(new Rect(0f, y, w, 26f), "· " + s, QuoridorGUI.Small, QuoridorGUI.GoodColor);
                y += 28f;
            }
        }
        return y + 10f;
    }

    // 오른쪽: 게임별 정확도 (최근 순). 누르면 그 게임의 복기 화면으로 간다.
    float RightColumn(float y, float w, bool draw)
    {
        if (draw) GUI.Label(new Rect(0f, y, w, 30f), "게임별 정확도", QuoridorGUI.Heading);
        y += 38f;

        foreach (Entry e in entries)
        {
            if (draw)
            {
                QuoridorGUI.Fill(new Rect(0f, y, w, 64f), QuoridorGUI.PanelLightColor);

                string mode = e.record.mode == "PVE" ? "PVE · " + e.record.difficulty : (e.record.mode == "ONLINE" ? "온라인" : "PVP");
                string result = e.record.finished ? e.record.winner + " 승" : "진행 중";
                QuoridorGUI.Label(new Rect(12f, y + 6f, w - 330f, 26f), e.record.date + "   " + mode, QuoridorGUI.Text, Color.white);
                QuoridorGUI.Label(new Rect(12f, y + 34f, w - 330f, 24f), result + " · " + e.record.turnCount + "턴", QuoridorGUI.Small, QuoridorGUI.MutedColor);

                if (e.report != null && e.report.decisions > 0)
                {
                    QuoridorGUI.Label(new Rect(w - 320f, y + 6f, 90f, 30f), Mathf.RoundToInt(e.report.avgAccuracy) + "%", QuoridorGUI.Heading,
                        CoachReplayUI.AccuracyColor(e.report.avgAccuracy));
                    QuoridorGUI.Bar(new Rect(w - 230f, y + 16f, 100f, 12f), e.report.avgAccuracy / 100f, CoachReplayUI.AccuracyColor(e.report.avgAccuracy));
                    QuoridorGUI.Label(new Rect(w - 320f, y + 36f, 190f, 24f),
                        "실수 " + e.report.verdictCounts[5] + " · 블런더 " + e.report.verdictCounts[6], QuoridorGUI.Small, QuoridorGUI.MutedColor);
                }
                else
                {
                    string state = e.report != null ? "평가할 수 없음" : (e.job != null && e.job.Error != null ? "실패" : "복기 중...");
                    QuoridorGUI.Label(new Rect(w - 320f, y + 18f, 190f, 26f), state, QuoridorGUI.Small, QuoridorGUI.MutedColor);
                }

                if (GUI.Button(new Rect(w - 116f, y + 10f, 104f, 44f), "복기", QuoridorGUI.SmallButton)) OpenReplay(e, 0);
            }
            y += 72f;
        }
        return y + 10f;
    }

    static string ShortDate(string date)
    {
        // "yyyy-MM-dd HH:mm" → "MM-dd HH:mm"
        return (date != null && date.Length >= 16) ? date.Substring(5) : (date ?? "");
    }
}
