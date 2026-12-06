using UnityEngine;

// 메인 화면 Setting에서 고른 값을 저장/조회한다 (PlayerPrefs에 보관되어 재실행 후에도 유지).
public static class GameSettings
{
    public enum AIDifficulty { Beginner, Normal, Hard }

    public const int MinPlayTimeMinutes = 1;
    public const int MaxPlayTimeMinutes = 60;
    public const int DefaultPlayTimeMinutes = 5;

    private const string KeyFirstPlayer = "Setting.FirstPlayer";
    private const string KeyPlayTime = "Setting.PlayTimeMinutes";
    private const string KeyDifficulty = "Setting.AIDifficulty";

    // 선공 플레이어 번호 (1 = 왼쪽 화면 Player 1, 2 = 오른쪽 화면 Player 2 / PVE에서는 AI)
    public static int FirstPlayer
    {
        get { return Mathf.Clamp(PlayerPrefs.GetInt(KeyFirstPlayer, 1), 1, 2); }
        set { PlayerPrefs.SetInt(KeyFirstPlayer, Mathf.Clamp(value, 1, 2)); }
    }

    // 플레이어 한 명당 제한 시간 (분)
    public static int PlayTimeMinutes
    {
        get
        {
            return Mathf.Clamp(PlayerPrefs.GetInt(KeyPlayTime, DefaultPlayTimeMinutes),
                MinPlayTimeMinutes, MaxPlayTimeMinutes);
        }
        set
        {
            PlayerPrefs.SetInt(KeyPlayTime, Mathf.Clamp(value, MinPlayTimeMinutes, MaxPlayTimeMinutes));
        }
    }

    // 리플레이/이어하기 동안에는 그 게임의 난이도를 쓴다 (저장된 설정은 바꾸지 않음)
    private static bool hasDifficultyOverride;
    private static AIDifficulty difficultyOverride;

    public static void SetDifficultyOverride(string difficultyName)
    {
        AIDifficulty parsed;
        hasDifficultyOverride = System.Enum.TryParse(difficultyName, out parsed);
        difficultyOverride = parsed;
    }

    public static void ClearDifficultyOverride()
    {
        hasDifficultyOverride = false;
    }

    public static AIDifficulty Difficulty
    {
        get
        {
            if (hasDifficultyOverride) return difficultyOverride;
            int v = PlayerPrefs.GetInt(KeyDifficulty, (int)AIDifficulty.Normal);
            return (AIDifficulty)Mathf.Clamp(v, 0, 2);
        }
        set { PlayerPrefs.SetInt(KeyDifficulty, (int)value); }
    }

    public static void Save()
    {
        PlayerPrefs.Save();
    }
}
