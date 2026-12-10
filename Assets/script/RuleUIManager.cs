using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[Serializable]
public class RulePage
{
    public string title;
    [TextArea(6, 20)] public string body;
}

// Game Rule 화면: 규칙 설명을 좌/우 버튼으로 넘겨 본다. 내용은 인스펙터에서 수정할 수 있다.
public class RuleUIManager : MonoBehaviour
{
    public string mainMenuSceneName = "MainUI";

    [Header("UI References")]
    public Text pageTitleText;
    public Text bodyText;
    public Text pageIndicatorText;
    public Button leftButton;
    public Button rightButton;

    [Header("Rule Pages")]
    public RulePage[] pages = new RulePage[]
    {
        new RulePage
        {
            title = "게임 목표",
            body =
                "쿼리도는 자신의 말을 반대편 끝 줄에 먼저 도착시키는 사람이 이기는 게임입니다.\n\n" +
                "• 보드는 9 × 9 칸입니다.\n" +
                "• 각 플레이어는 말 1개와 벽 10개를 가지고 시작합니다.\n" +
                "• 자기 차례에는 '말을 한 번 이동'하거나 '벽 1개를 설치'하는 것 중 하나만 할 수 있습니다.\n" +
                "• 자신의 말이 반대편 끝 줄에 먼저 도착하면 승리합니다."
        },
        new RulePage
        {
            title = "말 이동",
            body =
                "• 말은 앞, 뒤, 왼쪽, 오른쪽으로 한 칸씩 이동합니다.\n" +
                "• 벽이 가로막고 있는 방향으로는 이동할 수 없습니다.\n" +
                "• 상대 말이 바로 옆 칸에 있으면, 그 방향으로 상대 말을 뛰어넘어 두 칸 이동할 수 있습니다.\n" +
                "• 상대 말 바로 뒤가 벽으로 막혀 뛰어넘을 수 없다면, 상대 말의 옆 칸(대각선 방향)으로 이동할 수 있습니다."
        },
        new RulePage
        {
            title = "벽 설치",
            body =
                "• 벽은 칸 두 개 길이이며, 칸과 칸 사이에 놓아 길을 막습니다.\n" +
                "• 이미 설치된 벽과 겹치는 위치에는 놓을 수 없습니다.\n" +
                "• 어느 한 플레이어라도 목표 줄까지 가는 길이 완전히 막히는 위치에는 놓을 수 없습니다.\n" +
                "• 설치할 수 있는 위치에서는 벽이 파란색, 설치할 수 없는 위치에서는 빨간색으로 보입니다.\n" +
                "• 한번 설치한 벽은 옮기거나 없앨 수 없습니다. 벽 10개를 모두 쓰면 말 이동만 할 수 있습니다."
        },
        new RulePage
        {
            title = "조작 방법과 제한 시간",
            body =
                "• Player 1 : W A S D        • Player 2 : 방향키 (PVE에서는 AI가 조종)\n" +
                "• Tab : 말 이동 모드와 벽 설치 모드를 전환합니다.\n" +
                "• 벽 설치 모드 : 이동 키로 한 칸 이동, R 키로 회전, Space 키로 설치합니다. 벽은 판 안에서만 이동합니다.\n" +
                "• ESC : 메뉴 (계속하기 / 항복 / 다시 시작 / 메인 화면으로)\n\n" +
                "• 플레이어마다 제한 시간이 있고, 자기 차례일 때만 시간이 줄어듭니다. 시간이 0이 되면 패배합니다.\n" +
                "• 제한 시간, 선공, AI 난이도는 메인 화면의 Setting에서 바꿀 수 있습니다."
        }
    };

    private int pageIndex;

    void Start()
    {
        foreach (var page in pages)
        {
            page.body = page.body.Replace("이동 키로 회전·이동", "이동 키로 이동, R로 회전")
                .Replace("이동 키를 누르면 벽이 그 방향 축으로 회전하고, 같은 축의 키를 다시 누르면 한 칸 이동합니다.", "이동 키로 한 칸 이동하고, R 키로 회전합니다.");
        }
        AlignRuleText();
        ShowPage(0);
    }

    void AlignRuleText()
    {
        foreach(var title in FindObjectsOfType<TMPro.TMP_Text>())
        {
            if(title.name!="Title")continue;
            var rect=title.rectTransform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,1);
            rect.anchoredPosition=new Vector2(0,-36);rect.sizeDelta=new Vector2(1400,90);
            title.alignment=TMPro.TextAlignmentOptions.Center;title.fontSize=48;
            title.enableAutoSizing=true;title.fontSizeMin=32;title.fontSizeMax=48;
        }
        if(pageTitleText!=null)
        {
            var rect=pageTitleText.rectTransform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,1);
            rect.anchoredPosition=new Vector2(0,-30);rect.sizeDelta=new Vector2(1300,70);
            pageTitleText.alignment=TextAnchor.MiddleCenter;
        }
        if(bodyText!=null)
        {
            var rect=bodyText.rectTransform;
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=new Vector2(50,85);rect.offsetMax=new Vector2(-50,-130);
            bodyText.alignment=TextAnchor.UpperLeft;bodyText.lineSpacing=1.15f;
            bodyText.resizeTextForBestFit=true;bodyText.resizeTextMinSize=22;bodyText.resizeTextMaxSize=30;
            bodyText.horizontalOverflow=HorizontalWrapMode.Wrap;bodyText.verticalOverflow=VerticalWrapMode.Truncate;
        }
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.LeftArrow)) PrevPage();
        else if (Input.GetKeyDown(KeyCode.RightArrow)) NextPage();
        else if (Input.GetKeyDown(KeyCode.Escape)) OnClickBack();
    }

    public void PrevPage()
    {
        ShowPage(pageIndex - 1);
    }

    public void NextPage()
    {
        ShowPage(pageIndex + 1);
    }

    public void OnClickBack()
    {
        SceneManager.LoadScene(mainMenuSceneName);
    }

    void ShowPage(int index)
    {
        if (pages == null || pages.Length == 0) return;

        pageIndex = Mathf.Clamp(index, 0, pages.Length - 1);
        RulePage page = pages[pageIndex];

        if (pageTitleText != null) pageTitleText.text = page.title;
        if (bodyText != null) bodyText.text = page.body;
        if (pageIndicatorText != null) pageIndicatorText.text = (pageIndex + 1) + " / " + pages.Length;

        if (leftButton != null) leftButton.interactable = pageIndex > 0;
        if (rightButton != null) rightButton.interactable = pageIndex < pages.Length - 1;
    }
}
