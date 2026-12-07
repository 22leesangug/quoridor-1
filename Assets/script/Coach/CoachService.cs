using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

// 복기 계산을 화면이 멈추지 않도록 뒤에서 돌리고, 결과를 coach/{gameId}.json 에 저장해 둔다.
// 한 번 복기한 게임은 다시 열 때 저장된 결과를 바로 쓴다.
public class CoachJob
{
    public ReplayData Data { get; private set; }
    public CoachGameReview Review { get; private set; } // 끝나면 채워진다
    public string Error { get; private set; }
    public float Progress { get { return progress; } }
    public bool Done { get { return Review != null || Error != null; } }

    private volatile float progress;
    private volatile bool cancelled;
    private Task<CoachGameReview> task;

    public CoachJob(ReplayData data, CoachGameReview cached)
    {
        Data = data;
        if (cached != null)
        {
            Review = cached;
            progress = 1f;
            return;
        }

        // 계산은 로그의 복사본으로 한다 (화면 쪽에서 쓰는 객체와 분리)
        ReplayData copy = JsonUtility.FromJson<ReplayData>(JsonUtility.ToJson(data));
        task = Task.Run(() => CoachEngine.ReviewGame(copy, () => cancelled, p => progress = p));
    }

    public void Cancel()
    {
        cancelled = true;
    }

    // 메인 스레드에서 매 프레임 호출: 계산이 끝났으면 결과를 받아 저장한다
    public void Poll()
    {
        if (Done || task == null || !task.IsCompleted) return;

        if (task.IsFaulted)
        {
            Error = task.Exception != null ? task.Exception.GetBaseException().Message : "알 수 없는 오류";
            Debug.LogWarning("[AI 코치] 복기 실패: " + Error);
        }
        else if (task.Result == null)
        {
            Error = "취소됨";
        }
        else
        {
            Review = task.Result;
            CoachService.Save(Review);
        }
        task = null;
    }
}

public static class CoachService
{
    static readonly Dictionary<string, CoachJob> jobs = new Dictionary<string, CoachJob>();

    public static string Folder
    {
        get { return Path.Combine(Application.persistentDataPath, "coach"); }
    }

    static string PathFor(string gameId)
    {
        return Path.Combine(Folder, gameId + ".json");
    }

    // 이 게임의 복기를 가져온다 (저장된 결과가 있으면 바로, 없으면 계산을 시작)
    public static CoachJob Get(ReplayData data)
    {
        if (data == null || string.IsNullOrEmpty(data.gameId)) return null;

        CoachJob job;
        if (jobs.TryGetValue(data.gameId, out job))
        {
            bool stale = job.Review != null && job.Review.turnCount != data.CompletedTurnCount;
            if (!stale && job.Error == null) return job;
            job.Cancel();
        }

        job = new CoachJob(data, Load(data));
        jobs[data.gameId] = job;
        return job;
    }

    // 저장된 복기 (없거나 기록이 그 뒤로 늘어났으면 null)
    public static CoachGameReview Load(ReplayData data)
    {
        try
        {
            string path = PathFor(data.gameId);
            if (!File.Exists(path)) return null;
            CoachGameReview review = JsonUtility.FromJson<CoachGameReview>(File.ReadAllText(path));
            if (review == null || review.decisions == null) return null;
            if (review.version != new CoachGameReview().version) return null;
            if (review.turnCount != data.CompletedTurnCount) return null;
            return review;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[AI 코치] 저장된 복기를 읽지 못했습니다: " + e.Message);
            return null;
        }
    }

    public static void Save(CoachGameReview review)
    {
        if (review == null || string.IsNullOrEmpty(review.gameId)) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PathFor(review.gameId), JsonUtility.ToJson(review));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[AI 코치] 복기를 저장하지 못했습니다: " + e.Message);
        }
    }

    // 기록을 지울 때 같이 지운다
    public static void DeleteAll()
    {
        foreach (CoachJob job in jobs.Values) job.Cancel();
        jobs.Clear();
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (string file in Directory.GetFiles(Folder, "*.json")) File.Delete(file);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[AI 코치] 복기를 지우지 못했습니다: " + e.Message);
        }
    }
}
