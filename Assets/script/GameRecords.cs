using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class GameRecord
{
    public string date;       // "yyyy-MM-dd HH:mm"
    public string mode;       // "PVE" 또는 "PVP"
    public string difficulty; // PVE일 때의 AI 난이도, PVP면 빈 문자열
    public string winner;     // "Player 1" 또는 "Player 2"
    public string reason;     // 목표 도달 / 시간 초과 / 항복
    public float playTime;    // 두 플레이어가 사용한 시간의 합 (초)
}

// 끝난 게임의 결과를 PlayerPrefs에 JSON으로 저장한다. 최신 기록이 맨 앞.
public static class GameRecords
{
    [Serializable]
    private class RecordList
    {
        public List<GameRecord> items = new List<GameRecord>();
    }

    private const string Key = "GameRecords";
    private const int MaxRecords = 100;

    public static List<GameRecord> Load()
    {
        string json = PlayerPrefs.GetString(Key, "");
        if (string.IsNullOrEmpty(json)) return new List<GameRecord>();

        try
        {
            RecordList list = JsonUtility.FromJson<RecordList>(json);
            if (list != null && list.items != null) return list.items;
        }
        catch (Exception e)
        {
            Debug.LogWarning("게임 기록을 읽지 못했습니다: " + e.Message);
        }
        return new List<GameRecord>();
    }

    public static void Add(GameManager.GameMode mode, string winner, string reason, float playTime, GameSettings.AIDifficulty? difficulty = null)
    {
        List<GameRecord> items = Load();

        GameRecord record = new GameRecord();
        record.date = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        record.mode = mode.ToString();
        record.difficulty = (mode == GameManager.GameMode.PVE) ? (difficulty ?? GameSettings.Difficulty).ToString() : "";
        record.winner = winner;
        record.reason = reason;
        record.playTime = Mathf.Max(0f, playTime);

        items.Insert(0, record);
        if (items.Count > MaxRecords) items.RemoveRange(MaxRecords, items.Count - MaxRecords);

        RecordList list = new RecordList();
        list.items = items;
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(list));
        PlayerPrefs.Save();
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
    }
}
