using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Game Record 화면: 저장된 대전 기록을 목록으로 보여준다.
public class RecordUIManager : MonoBehaviour
{
    public string mainMenuSceneName = "MainUI";
    public string gameSceneName = "SampleScene"; // 리플레이를 재생할 게임 씬 (Build Settings에 등록된 이름)

    [Header("UI References")]
    public Text summaryText;       // 전적 요약
    public Text emptyText;         // 기록이 없을 때 표시
    public Transform rowParent;    // 스크롤 Content
    public GameObject rowTemplate; // 비활성 상태의 행 원본 (자식 Text 5개: 일시/모드/결과/사유/플레이 시간)

    private readonly List<GameObject> rows = new List<GameObject>();

    void Start()
    {
        Refresh();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) OnClickBack();
    }

    public void OnClickBack()
    {
        SceneManager.LoadScene(mainMenuSceneName);
    }

    public void OnClickClear()
    {
        GameRecords.Clear();
        Refresh();
    }

    public void Refresh()
    {
        foreach (GameObject row in rows) Destroy(row);
        rows.Clear();

        List<GameRecord> records = GameRecords.Load();

        int pveWin = 0, pveLose = 0, pvpP1 = 0, pvpP2 = 0;

        foreach (GameRecord r in records)
        {
            bool isPve = r.mode == "PVE";
            bool p1Won = r.winner == "Player 1";

            // 끝나지 않은 게임은 전적에 넣지 않는다 (gameId가 없는 예전 기록은 모두 끝난 게임)
            bool finished = r.finished || string.IsNullOrEmpty(r.gameId);
            if (finished)
            {
                if (isPve) { if (p1Won) pveWin++; else pveLose++; }
                else { if (p1Won) pvpP1++; else pvpP2++; }
            }

            if (rowTemplate == null || rowParent == null) continue;

            GameObject row = Instantiate(rowTemplate, rowParent);
            row.name = "Row";
            row.SetActive(true);
            rows.Add(row);

            Text[] cells = row.GetComponentsInChildren<Text>(true);
            // 행동 로그가 있는 기록은 행을 클릭하면 리플레이로 들어간다
            bool hasReplay = ReplayStorage.Exists(r.gameId);
            if (hasReplay) MakeRowClickable(row, r.gameId);

            string modeText = isPve ? "PVE · " + r.difficulty : (r.mode == "ONLINE" ? "온라인" : "PVP");
            if (!string.IsNullOrEmpty(r.parentGameId)) modeText += " (" + r.branchTurn + "턴에서 이어하기)";

            string resultText = isPve ? (p1Won ? "승리" : "패배 (AI 승)") : r.winner + " 승";
            if (!finished) resultText = "진행 중 (" + r.turnCount + "턴)";

            SetCell(cells, 0, (hasReplay ? "▶ " : "") + r.date);
            SetCell(cells, 1, modeText);
            SetCell(cells, 2, resultText);
            SetCell(cells, 3, finished ? r.reason : "-");
            SetCell(cells, 4, FormatTime(r.playTime));
        }

        if (summaryText != null)
        {
            summaryText.text = string.Format(
                "PVE  {0}전 {1}승 {2}패      |      PVP  {3}전 (Player 1 {4}승 · Player 2 {5}승)",
                pveWin + pveLose, pveWin, pveLose, pvpP1 + pvpP2, pvpP1, pvpP2);
        }

        if (emptyText != null) emptyText.gameObject.SetActive(records.Count == 0);
    }

    // 행에 버튼을 코드로 붙인다 (씬 파일은 수정하지 않음)
    void MakeRowClickable(GameObject row, string gameId)
    {
        Graphic target = row.GetComponent<Graphic>();
        bool addedGraphic = false;
        if (target == null)
        {
            // 클릭을 받을 그래픽이 없으면 투명한 이미지를 깔아 둔다
            target = row.AddComponent<Image>();
            addedGraphic = true;
        }
        target.raycastTarget = true;

        Button button = row.GetComponent<Button>();
        if (button == null) button = row.AddComponent<Button>();
        button.targetGraphic = target;

        if (addedGraphic)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.15f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.3f);
            colors.selectedColor = new Color(1f, 1f, 1f, 0f);
            button.colors = colors;
        }

        button.onClick.AddListener(() => OpenReplay(gameId));
    }

    void OpenReplay(string gameId)
    {
        ReplayData data = ReplayStorage.Load(gameId);
        if (data == null)
        {
            Debug.LogWarning("리플레이 파일을 열 수 없습니다: " + gameId);
            return;
        }

        ReplaySession.Begin(data);
        SceneManager.LoadScene(gameSceneName);
    }

    static void SetCell(Text[] cells, int index, string value)
    {
        if (index < cells.Length) cells[index].text = value;
    }

    static string FormatTime(float seconds)
    {
        int total = Mathf.FloorToInt(Mathf.Max(0f, seconds));
        return string.Format("{0:00}:{1:00}", total / 60, total % 60);
    }
}
