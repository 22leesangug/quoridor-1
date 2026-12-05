using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Game Record 화면: 저장된 대전 기록을 목록으로 보여준다.
public class RecordUIManager : MonoBehaviour
{
    public string mainMenuSceneName = "MainUI";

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

            if (isPve) { if (p1Won) pveWin++; else pveLose++; }
            else { if (p1Won) pvpP1++; else pvpP2++; }

            if (rowTemplate == null || rowParent == null) continue;

            GameObject row = Instantiate(rowTemplate, rowParent);
            row.name = "Row";
            row.SetActive(true);
            rows.Add(row);

            Text[] cells = row.GetComponentsInChildren<Text>(true);
            SetCell(cells, 0, r.date);
            SetCell(cells, 1, isPve ? "PVE · " + r.difficulty : "PVP");
            SetCell(cells, 2, isPve ? (p1Won ? "승리" : "패배 (AI 승)") : r.winner + " 승");
            SetCell(cells, 3, r.reason);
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
