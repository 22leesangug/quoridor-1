using System;
using System.Collections.Generic;

// AI 코치(복기) 데이터. 끝난 게임의 행동 로그에서 사람이 둔 수를 하나씩 평가한 결과다.
// JsonUtility 로 그대로 저장한다 (Dictionary 사용 안 함).

// 판정 7단계 (체스 복기식). 숫자가 클수록 나쁜 수.
public enum CoachVerdict
{
    Brilliant = 0,  // 탁월: 유일하게 좋은 수
    Best = 1,       // 최선: 코치가 꼽은 수와 같음
    Excellent = 2,  // 훌륭: 손해 0.5칸 미만
    Good = 3,       // 좋음: 손해 1칸 미만
    Inaccuracy = 4, // 부정확: 손해 2칸 미만
    Mistake = 5,    // 실수: 손해 4칸 미만
    Blunder = 6     // 블런더: 손해 4칸 이상, 승리를 놓치거나 상대의 도착을 허용
}

// 약점 범주. 한 수에는 최대 하나만 붙는다 (부정확 이상일 때만).
public enum CoachTag
{
    None = 0,
    SlowMove = 1,     // 돌아가는 이동: 더 빠른 길이 있었다
    MissedWall = 2,   // 벽 타이밍 놓침: 이동보다 벽이 좋았다
    WeakWall = 3,     // 효과 약한 벽: 더 좋은 벽 자리가 있었다
    NeedlessWall = 4, // 불필요한 벽: 벽보다 이동이 좋았다
    SelfBlock = 5,    // 내 길을 막는 벽
    MissedWin = 6,    // 바로 이길 수 있었는데 놓침
    LetWin = 7        // 상대가 다음 수에 도착하는 것을 막지 않음
}

[Serializable]
public class CoachOption
{
    public int action;    // QuoridorBoard 행동 번호
    public float value;   // 코치 평가값 (칸 단위, 클수록 좋음)
    public string label = "";
}

// 사람이 둔 수 하나에 대한 평가
[Serializable]
public class CoachDecision
{
    public int turnIndex;   // ReplayData.turns 안의 위치 (0부터)
    public int turnNumber;  // 화면에 보이는 턴 번호 (1부터)
    public int player;      // 1 또는 2
    public int ordinal;     // 이 플레이어의 몇 번째 수인가 (0부터)

    public int action;
    public string takenLabel = "";
    public int bestAction;
    public string bestLabel = "";

    public float valueTaken;
    public float valueBest;
    public float loss;        // 최선 대비 손해 (칸). 0 이상
    public float accuracy;    // 0~100
    public bool isBest;
    public int verdict;       // CoachVerdict
    public int tag;           // CoachTag

    // 계산된 사실: 목표까지 최단 거리와 남은 벽
    public int myBefore, oppBefore;        // 두기 전
    public int myAfter, oppAfter;          // 실제로 둔 뒤
    public int bestMyAfter, bestOppAfter;  // 코치의 최선을 둔 뒤
    public int myWalls, oppWalls;          // 두기 전 남은 벽

    // 강화학습 AI 가 같은 상황에서 고른 수 (모르면 -1)
    public int aiAction = -1;
    public string aiLabel = "";
    public bool matchesAI;

    public string note = "";          // 한 줄 요약
    public string situation = "";     // 그 시점의 상황
    public string reasoning = "";     // 둔 수가 무엇을 바꿨는가
    public string justification = ""; // 정당한 선택인가, 아니면 무엇이 더 좋았는가

    public List<CoachOption> top = new List<CoachOption>(); // 평가가 높은 후보 (최대 3개)

    public CoachVerdict Verdict { get { return (CoachVerdict)verdict; } }
    public CoachTag Tag { get { return (CoachTag)tag; } }
}

// 한 게임의 복기 결과 (coach/{gameId}.json 으로 저장)
[Serializable]
public class CoachGameReview
{
    public int version = 2; // 2: 수읽기 봇(QuoridorSearchBot) 기준 평가
    public string gameId = "";
    public string date = "";
    public string mode = "";
    public int turnCount;       // 평가한 시점의 완료 턴 수 (기록이 늘어나면 다시 평가)
    public bool hasAI;          // 강화학습 AI 의 선택까지 채워졌는가
    public List<CoachDecision> decisions = new List<CoachDecision>();

    public CoachDecision ForTurn(int turnIndex)
    {
        foreach (CoachDecision d in decisions) if (d.turnIndex == turnIndex) return d;
        return null;
    }

    public List<CoachDecision> ForPlayer(int player)
    {
        List<CoachDecision> list = new List<CoachDecision>();
        foreach (CoachDecision d in decisions) if (player == 0 || d.player == player) list.Add(d);
        return list;
    }
}

[Serializable]
public class CoachTagStat
{
    public int tag;
    public int count;
    public float loss;
    public float share;   // 전체 손해 중 비율
    public string title = "";
    public string advice = "";
    public List<CoachDecision> examples = new List<CoachDecision>(); // 손해 큰 순 (최대 3개)
}

[Serializable]
public class CoachPhaseStat
{
    public string name = "";
    public int decisions;
    public float loss;
    public int mistakes;  // 실수 이상
    public float AvgLoss { get { return decisions > 0 ? loss / decisions : 0f; } }
}

// 여러 수(한 게임 또는 여러 게임)를 모은 리포트
public class CoachReport
{
    public int decisions;
    public float avgAccuracy;       // 결정이 없으면 -1
    public float totalLoss;
    public int[] verdictCounts = new int[7];
    public List<CoachTagStat> byTag = new List<CoachTagStat>();       // 손해 큰 순
    public List<CoachTagStat> weaknesses = new List<CoachTagStat>();  // 상위 3개
    public List<CoachPhaseStat> phases = new List<CoachPhaseStat>();  // 초반 / 중반 / 후반
    public List<CoachDecision> worst = new List<CoachDecision>();     // 다시 볼 수 (최대 5개)
    public List<string> strengths = new List<string>();
    public int aiCompared;          // 강화학습 AI 의 선택과 비교한 수
    public int aiAgreed;            // 그중 같은 수를 둔 횟수
}
