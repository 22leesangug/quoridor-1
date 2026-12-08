using System;
using System.Collections.Generic;
using UnityEngine;

// 행동 로그(리플레이) 데이터. JsonUtility 로 그대로 직렬화된다 (Dictionary 사용 안 함).

// 플레이어가 실제로 누른 키 하나
[Serializable]
public class ReplayKey
{
    public string key;    // KeyCode 이름 그대로 (예: "W", "UpArrow", "Tab", "Space")
    public int player;    // 누른 플레이어 (1 또는 2)
    public float p1Time;  // 누른 시점의 Player 1 남은 시간(초)
    public float p2Time;  // 누른 시점의 Player 2 남은 시간(초)

    // key 가 "Mouse0"(이동 화살표 클릭)일 때만 사용: 클릭한 칸. 그 외에는 -1
    public int cellX = -1;
    public int cellY = -1;
}

// PVE 에서 AI 가 둔 수 (키 입력이 아니므로 결과를 따로 저장)
[Serializable]
public class ReplayAIAction
{
    public const string Pawn = "Pawn";
    public const string Wall = "Wall";
    public const string Pass = "Pass";

    public string kind = "";   // "" (사람 턴) / Pawn / Wall / Pass

    // Pawn: 목표 칸 (0~8)
    public int cellX;
    public int cellY;

    // Wall: 설치 위치와 방향 (월드 좌표, 회전은 쿼터니언)
    public float wallX, wallY, wallZ;
    public float rotX, rotY, rotZ, rotW = 1f;
    public bool horizontal;    // 읽기 편하도록 같이 저장 (재현에는 rot* 사용)
}

[Serializable]
public class WallInfo
{
    public float x;
    public float z;
    public bool horizontal;
}

// 턴이 끝났을 때의 보드 상태 요약 (리플레이 재현에는 쓰지 않고 검증용)
[Serializable]
public class BoardSnapshot
{
    public int p1x, p1y;   // Player 1 칸 좌표
    public int p2x, p2y;   // Player 2 칸 좌표
    public int p1Walls;    // 남은 벽 수
    public int p2Walls;
    public List<WallInfo> walls = new List<WallInfo>(); // 설치된 순서대로

    public bool Matches(BoardSnapshot other)
    {
        if (other == null) return false;
        if (p1x != other.p1x || p1y != other.p1y || p2x != other.p2x || p2y != other.p2y) return false;
        if (p1Walls != other.p1Walls || p2Walls != other.p2Walls) return false;
        if (walls.Count != other.walls.Count) return false;

        for (int i = 0; i < walls.Count; i++)
        {
            WallInfo a = walls[i], b = other.walls[i];
            if (a.horizontal != b.horizontal) return false;
            if (Mathf.Abs(a.x - b.x) > 0.1f || Mathf.Abs(a.z - b.z) > 0.1f) return false;
        }
        return true;
    }
}

[Serializable]
public class ReplayTurn
{
    public const string PawnMove = "PawnMove";
    public const string WallPlace = "WallPlace";
    public const string Pass = "Pass";             // 둘 곳이 없어 턴만 넘김 (AI)
    public const string Incomplete = "Incomplete"; // 턴이 끝나기 전에 게임이 끝나거나 중단됨

    public int turn;       // 1부터 시작하는 턴 번호
    public int player;     // 이 턴의 플레이어 (1 또는 2)
    public string type;    // 위 상수 중 하나
    public bool isAI;      // true 면 keys 대신 ai 를 사용
    public List<ReplayKey> keys = new List<ReplayKey>();
    public ReplayAIAction ai = new ReplayAIAction();
    public float p1TimeEnd; // 턴이 끝난 시점의 남은 시간
    public float p2TimeEnd;
    public BoardSnapshot board = new BoardSnapshot();
}

[Serializable]
public class ReplayData
{
    public int version = 1;
    public string gameId = "";
    public string date = "";         // "yyyy-MM-dd HH:mm"
    public string mode = "";         // "PVP" / "PVE"
    public string difficulty = "";   // PVE 일 때의 AI 난이도
    public float maxTime;            // 플레이어 한 명당 제한 시간(초)
    public int firstPlayer = 1;      // 선공

    // 온라인 대전(mode = "ONLINE")일 때: 이 PC 에서 직접 둔 플레이어 (1 또는 2, 관전이면 0)와 양쪽 닉네임
    public int localPlayer;
    public string p1Name = "";
    public string p2Name = "";

    // 이어하기로 만들어진 게임이면: 어느 게임의 몇 턴에서 갈라졌는지
    public string parentGameId = "";
    public int branchTurn;

    public bool finished;
    public string winner = "";
    public string reason = "";

    public BoardSnapshot initialBoard = new BoardSnapshot();
    public List<ReplayTurn> turns = new List<ReplayTurn>();

    // 끝까지 완료된 턴의 수 (마지막의 미완료 턴은 제외)
    public int CompletedTurnCount
    {
        get
        {
            int n = turns.Count;
            if (n > 0 && turns[n - 1].type == ReplayTurn.Incomplete) n--;
            return n;
        }
    }
}
