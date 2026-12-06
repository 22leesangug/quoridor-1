using System;
using System.IO;
using UnityEngine;

// 행동 로그를 Application.persistentDataPath/replays/{gameId}.json 으로 저장하고 불러온다.
public static class ReplayStorage
{
    public static string Folder
    {
        get { return Path.Combine(Application.persistentDataPath, "replays"); }
    }

    public static string PathFor(string gameId)
    {
        return Path.Combine(Folder, gameId + ".json");
    }

    public static bool Exists(string gameId)
    {
        return !string.IsNullOrEmpty(gameId) && File.Exists(PathFor(gameId));
    }

    public static bool Save(ReplayData data)
    {
        if (data == null || string.IsNullOrEmpty(data.gameId)) return false;

        try
        {
            Directory.CreateDirectory(Folder);

            // 쓰는 도중 앱이 꺼져도 기존 파일이 깨지지 않도록 임시 파일에 쓴 뒤 교체한다
            string path = PathFor(data.gameId);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(data, true));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("리플레이를 저장하지 못했습니다: " + e.Message);
            return false;
        }
    }

    public static ReplayData Load(string gameId)
    {
        if (!Exists(gameId)) return null;

        try
        {
            ReplayData data = JsonUtility.FromJson<ReplayData>(File.ReadAllText(PathFor(gameId)));
            if (data != null && data.turns != null) return data;
        }
        catch (Exception e)
        {
            Debug.LogWarning("리플레이를 읽지 못했습니다: " + e.Message);
        }
        return null;
    }

    public static void Delete(string gameId)
    {
        if (!Exists(gameId)) return;
        try { File.Delete(PathFor(gameId)); }
        catch (Exception e) { Debug.LogWarning("리플레이를 지우지 못했습니다: " + e.Message); }
    }

    public static void DeleteAll()
    {
        if (!Directory.Exists(Folder)) return;
        try
        {
            foreach (string file in Directory.GetFiles(Folder, "*.json")) File.Delete(file);
        }
        catch (Exception e) { Debug.LogWarning("리플레이를 지우지 못했습니다: " + e.Message); }
    }
}
