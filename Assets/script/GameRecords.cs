using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class GameRecord
{
    public string date;       // "yyyy-MM-dd HH:mm"
    public string mode;       // "PVE" 또는 "PVP"
    public string difficulty; // PVE일 때의 AI 난이도, PVP면 빈 문자열
    public string winner;     // "Player 1" 또는 "Player 2" (진행 중이면 빈 문자열)
    public string reason;     // 목표 도달 / 시간 초과 / 항복
    public float playTime;    // 두 플레이어가 사용한 시간의 합 (초)

    // --- 리플레이 연결 ---
    public string gameId = "";       // replays/{gameId}.json (예전 기록은 빈 문자열)
    public bool finished = true;     // false면 끝나지 않은 게임 (이어하기 가능)
    public int turnCount;            // 완료된 턴 수
    public string parentGameId = ""; // 이어하기로 만들어진 게임이면 원본 게임
    public int branchTurn;           // 원본의 몇 턴에서 갈라졌는지
}

// 게임 결과를 PlayerPrefs에 JSON으로 저장한다. 최신 기록이 맨 앞.
// 행동 로그 자체는 ReplayStorage가 파일로 저장하고, 여기의 gameId로 연결한다.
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

    // 같은 gameId의 기록이 있으면 교체하고, 없으면 새로 추가한다.
    public static void Upsert(GameRecord record)
    {
        if (record == null) return;
        List<GameRecord> items = Load();

        if (!string.IsNullOrEmpty(record.gameId))
            items.RemoveAll(r => r.gameId == record.gameId);

        record.playTime = Mathf.Max(0f, record.playTime);
        items.Insert(0, record);

        // 목록에서 밀려난 기록의 리플레이 파일도 함께 지운다
        while (items.Count > MaxRecords)
        {
            ReplayStorage.Delete(items[items.Count - 1].gameId);
            items.RemoveAt(items.Count - 1);
        }

        RecordList list = new RecordList();
        list.items = items;
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(list));
        PlayerPrefs.Save();
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
        ReplayStorage.DeleteAll();
        CoachService.DeleteAll();
    }
}
