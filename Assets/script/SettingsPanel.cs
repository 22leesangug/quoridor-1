using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 메인 화면의 Setting 팝업(SettingOption). 열릴 때 저장된 값을 표시하고, 닫힐 때 저장한다.
public class SettingsPanel : MonoBehaviour
{
    [Header("First player")]
    public Toggle firstPlayer1Toggle; // Left  = Player 1
    public Toggle firstPlayer2Toggle; // Right = Player 2 (PVE에서는 AI)

    [Header("Play time (minutes)")]
    public TMP_InputField playTimeInput;

    [Header("AI difficulty")]
    public Toggle beginnerToggle;
    public Toggle normalToggle;
    public Toggle hardToggle;

    [Header("Etc")]
    public GameObject blocker; // 팝업 뒤의 메인 메뉴 버튼이 눌리지 않게 막는 배경
    public GameObject difficultyRoot;
    private System.Action startMatch;
    private GameManager.GameMode pendingMode;

    public void ConfigureForMode(GameManager.GameMode mode, System.Action onStart)
    {
        pendingMode = mode;
        startMatch = onStart;
        if (difficultyRoot != null) difficultyRoot.SetActive(mode == GameManager.GameMode.PVE);
    }

    public void StartMatch()
    {
        if (!isActiveAndEnabled || startMatch == null) return;
        SaveFromUI();
        GameManager.SelectMode = pendingMode;
        startMatch.Invoke();
    }

    void OnEnable()
    {
        if (blocker != null) blocker.SetActive(true);
        if (playTimeInput != null) playTimeInput.onEndEdit.AddListener(OnPlayTimeEndEdit);
        LoadToUI();
    }

    void OnDisable()
    {
        if (blocker != null) blocker.SetActive(false);
        if (playTimeInput != null) playTimeInput.onEndEdit.RemoveListener(OnPlayTimeEndEdit);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    // X 버튼
    public void Close()
    {
        SaveFromUI();
        gameObject.SetActive(false);
    }

    void LoadToUI()
    {
        // 토글 그룹은 켜진 토글을 끌 수 없으므로, 켤 것을 먼저 켠다.
        SelectToggle(GameSettings.FirstPlayer == 2 ? firstPlayer2Toggle : firstPlayer1Toggle,
            firstPlayer1Toggle, firstPlayer2Toggle);

        GameSettings.AIDifficulty difficulty = GameSettings.Difficulty;
        Toggle selected = difficulty == GameSettings.AIDifficulty.Beginner ? beginnerToggle :
            difficulty == GameSettings.AIDifficulty.Hard ? hardToggle : normalToggle;
        SelectToggle(selected, beginnerToggle, normalToggle, hardToggle);

        if (playTimeInput != null) playTimeInput.text = GameSettings.PlayTimeMinutes.ToString();
    }

    void SaveFromUI()
    {
        GameSettings.FirstPlayer = (firstPlayer2Toggle != null && firstPlayer2Toggle.isOn) ? 2 : 1;

        if (difficultyRoot != null && !difficultyRoot.activeSelf) { } // PVP preserves the saved PVE difficulty.
        else if (beginnerToggle != null && beginnerToggle.isOn) GameSettings.Difficulty = GameSettings.AIDifficulty.Beginner;
        else if (hardToggle != null && hardToggle.isOn) GameSettings.Difficulty = GameSettings.AIDifficulty.Hard;
        else GameSettings.Difficulty = GameSettings.AIDifficulty.Normal;

        GameSettings.PlayTimeMinutes = ParsePlayTime();
        GameSettings.Save();
    }

    // 입력을 마치면 허용 범위(1~60분)로 고쳐서 다시 보여준다.
    void OnPlayTimeEndEdit(string _)
    {
        if (playTimeInput != null) playTimeInput.text = ParsePlayTime().ToString();
    }

    int ParsePlayTime()
    {
        int minutes;
        if (playTimeInput == null || !int.TryParse(playTimeInput.text, out minutes))
            minutes = GameSettings.PlayTimeMinutes; // 비었거나 숫자가 아니면 기존 값 유지

        return Mathf.Clamp(minutes, GameSettings.MinPlayTimeMinutes, GameSettings.MaxPlayTimeMinutes);
    }

    static void SelectToggle(Toggle selected, params Toggle[] toggles)
    {
        if (selected == null) return;
        // The parent's OnEnable runs before child toggles register with their group.
        // Explicitly clear every toggle so serialized defaults cannot override the saved choice.
        ToggleGroup group = selected.group;
        bool allowSwitchOff = group != null && group.allowSwitchOff;
        if (group != null) group.allowSwitchOff = true;
        foreach (Toggle toggle in toggles)
            if (toggle != null) toggle.SetIsOnWithoutNotify(false);
        selected.SetIsOnWithoutNotify(true);
        if (group != null) group.allowSwitchOff = allowSwitchOff;
    }
}
