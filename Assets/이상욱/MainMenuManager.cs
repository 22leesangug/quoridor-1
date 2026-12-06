using UnityEngine;
using UnityEngine.SceneManagement; // 씬 전환을 위해 필수

public class MainMenuManager : MonoBehaviour
{
    // 게임 플레이 씬의 이름을 정확히 입력해주세요 (예: "GameScene", "PlayScene" 등)
    // 유니티 File > Build Settings에 등록된 씬 이름이어야 합니다.
    public string gameSceneName = "GameScene";

    // Scene names for the Game Record / Game Rule screens (must be in Build Settings)
    public string recordSceneName = "RecordUI";
    public string ruleSceneName = "RuleUI";

    // Setting popup (SettingOption object in the main canvas)
    public GameObject settingPanel;

    void Awake()
    {
        if (GetComponent<SoftMainMenu>() == null) gameObject.AddComponent<SoftMainMenu>();
    }

    // Solo Play (PVE) 버튼 클릭 시 호출
    public void OnClickPVE()
    {
        // GameManager의 정적 변수에 PVE 모드 설정
        GameManager.SelectMode = GameManager.GameMode.PVE;

        // 게임 씬 로드
        OpenMatchSettings(GameManager.GameMode.PVE);
    }

    // Multi Play (PVP) 버튼 클릭 시 호출
    public void OnClickPVP()
    {
        // GameManager의 정적 변수에 PVP 모드 설정
        GameManager.SelectMode = GameManager.GameMode.PVP;

        // 게임 씬 로드
        OpenMatchSettings(GameManager.GameMode.PVP);
    }

    // Quit 버튼 클릭 시 호출
    public void OnClickQuit()
    {
        Debug.Log("게임 종료");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false; // Application.Quit does nothing in the editor
#else
        Application.Quit();
#endif
    }

    // Game Record button
    public void OnClickRecord()
    {
        SceneManager.LoadScene(recordSceneName);
    }

    // Game Rule button
    public void OnClickRule()
    {
        SceneManager.LoadScene(ruleSceneName);
    }

    // Setting button: open the setting popup
    public void OnClickSetting()
    {
        OpenMatchSettings(GameManager.SelectMode);
    }

    void OpenMatchSettings(GameManager.GameMode mode)
    {
        if (settingPanel == null) return;
        var settings = settingPanel.GetComponent<SettingsPanel>();
        settings.ConfigureForMode(mode, () => SceneManager.LoadScene(gameSceneName));
        settingPanel.SetActive(true);
    }
}
