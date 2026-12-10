using UnityEngine;

// AI 코칭을 켜고 끄는 옵션. 플레이 기록 창에서 고르고, 다음에 실행해도 유지된다.
// 켜져 있을 때만 기록을 열면 AI 코치(수 평가, 추천 수, 리포트)가 함께 나온다.
public static class CoachSetting
{
    private const string Pref = "coach.enabled";

    public static bool Enabled
    {
        get { return PlayerPrefs.GetInt(Pref, 0) == 1; }
        set
        {
            PlayerPrefs.SetInt(Pref, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
