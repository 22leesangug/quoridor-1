using System;
using System.Collections.Generic;
using QuoridorAI;
using UnityEngine;

// 진행 중인 게임의 행동 로그를 모은다.
// 키는 턴 단위로 묶고, 턴이 끝날 때 보드 상태 요약과 남은 시간을 붙인다.
public class ReplayRecorder
{
    public static ReplayRecorder Active { get; private set; }

    // 가장 최근에 끝난 게임의 로그 (결과 창의 "AI 코치 복기"가 사용)
    public static ReplayData LastFinished { get; private set; }

    public ReplayData Data { get; private set; }

    private GameManager gm;
    private PlayerMovement p1, p2;
    private BoardSnapshot lastBoard;
    private List<ReplayKey> pendingKeys = new List<ReplayKey>();
    private ReplayAIAction pendingAI;

    // ---------------------------------------------------------
    // 시작 / 종료
    // ---------------------------------------------------------
    public static void StartNew(GameManager gameManager, int firstPlayer)
    {
        ReplayRecorder r = new ReplayRecorder();
        r.gm = gameManager;

        r.Data = new ReplayData();
        r.Data.gameId = NewGameId();
        r.Data.date = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        r.Data.mode = gameManager.gameMode.ToString();
        r.Data.difficulty = (gameManager.gameMode == GameManager.GameMode.PVE) ? gameManager.matchDifficulty.ToString() : "";
        r.Data.maxTime = gameManager.maxTime;
        r.Data.firstPlayer = firstPlayer;

        if (gameManager.gameMode == GameManager.GameMode.ONLINE)
        {
            r.Data.localPlayer = OnlineSession.LocalPlayer;
            r.Data.p1Name = OnlineSession.NameOf(1);
            r.Data.p2Name = OnlineSession.NameOf(2);
        }

        r.FindPlayers();
        r.lastBoard = r.Capture();
        r.Data.initialBoard = r.Capture();

        LastFinished = null;
        Active = r;
    }

    // 이어하기: 원본 로그의 앞 turnCount 턴을 복사한 새 게임으로 기록을 시작한다.
    // 원본 파일은 수정하지 않고, 어느 게임의 몇 턴에서 갈라졌는지 남긴다.
    public static void StartBranch(GameManager gameManager, ReplayData source, int turnCount)
    {
        ReplayRecorder r = new ReplayRecorder();
        r.gm = gameManager;

        ReplayData d = JsonUtility.FromJson<ReplayData>(JsonUtility.ToJson(source)); // 깊은 복사
        turnCount = Mathf.Clamp(turnCount, 0, d.turns.Count);
        d.turns.RemoveRange(turnCount, d.turns.Count - turnCount);

        d.gameId = NewGameId();
        d.date = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        d.parentGameId = source.gameId;
        d.branchTurn = turnCount;
        d.finished = false;
        d.winner = "";
        d.reason = "";
        if (d.mode == "ONLINE")
        {
            // 온라인 대전의 기록에서 이어하면, 이 PC 에서 둘이 두는 대전이 된다
            d.mode = "PVP";
            d.localPlayer = 0;
        }
        r.Data = d;

        r.FindPlayers();
        r.lastBoard = r.Capture();

        Active = r;
        r.Persist(false);
    }

    public static void Stop()
    {
        Active = null;
    }

    static string NewGameId()
    {
        return DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + UnityEngine.Random.Range(0, 0x10000).ToString("x4");
    }

    // ---------------------------------------------------------
    // 기록 (PlayerMovement / GameManager 에서 호출)
    // ---------------------------------------------------------
    // 이동 화살표를 마우스로 클릭한 경우: Mouse0 키와 클릭한 칸을 기록한다
    public static void RecordClick(int player, int cellX, int cellY)
    {
        ReplayRecorder r = Active;
        if (r == null) return;

        int before = r.pendingKeys.Count;
        RecordKey(KeyCode.Mouse0, player);
        if (r.pendingKeys.Count > before)
        {
            r.pendingKeys[before].cellX = cellX;
            r.pendingKeys[before].cellY = cellY;
        }
    }

    public static void RecordKey(KeyCode key, int player)
    {
        ReplayRecorder r = Active;
        if (r == null || r.gm == null) return;

        // 게임이 실제로 처리하는 키만: 진행 중, 일시정지 아님, 자기 턴
        if (r.gm.IsGameEnded || r.gm.isPaused) return;
        if (player != r.CurrentPlayer()) return;

        ReplayKey k = new ReplayKey();
        k.key = key.ToString();
        k.player = player;
        k.p1Time = r.gm.p1Timer;
        k.p2Time = r.gm.p2Timer;
        r.pendingKeys.Add(k);
    }

    public static void NoteAIPawn(int player, int cellX, int cellY)
    {
        if (Active == null) return;
        ReplayAIAction a = new ReplayAIAction();
        a.kind = ReplayAIAction.Pawn;
        a.cellX = cellX;
        a.cellY = cellY;
        Active.pendingAI = a;
    }

    public static void NoteAIWall(int player, Vector3 position, Quaternion rotation)
    {
        if (Active == null) return;
        ReplayAIAction a = new ReplayAIAction();
        a.kind = ReplayAIAction.Wall;
        a.wallX = position.x; a.wallY = position.y; a.wallZ = position.z;
        a.rotX = rotation.x; a.rotY = rotation.y; a.rotZ = rotation.z; a.rotW = rotation.w;
        a.horizontal = IsHorizontal(rotation);
        Active.pendingAI = a;
    }

    // GameManager.SwitchTurn 에서 턴이 바뀌기 직전에 호출
    public static void OnTurnEnded()
    {
        if (Active == null) return;
        Active.CloseTurn(true);
        Active.Persist(false);
    }

    // GameManager.EndGame 에서 호출
    public static void OnGameEnded(string winner, string reason)
    {
        ReplayRecorder r = Active;
        if (r == null) return;

        // 목표 도달로 끝났으면 마지막 턴은 완료된 턴이고,
        // 시간 초과/항복이면 누르던 키만 미완료 턴으로 남긴다.
        bool boardChanged = !r.Capture().Matches(r.lastBoard);
        r.CloseTurn(boardChanged);

        r.Data.finished = true;
        r.Data.winner = winner;
        r.Data.reason = reason;
        r.Persist(false);
        LastFinished = r.Data;
        Active = null;
    }

    // 메뉴로 나가기 / 재시작 / 앱 종료처럼 게임이 끝나지 않은 채 떠날 때 호출
    public static void SaveAndClose()
    {
        ReplayRecorder r = Active;
        if (r == null) return;
        r.Persist(true);
        Active = null;
    }

    // ---------------------------------------------------------
    // 내부 구현
    // ---------------------------------------------------------
    int CurrentPlayer()
    {
        return gm.currentTurn == GameManager.TurnState.Player1 ? 1 : 2;
    }

    bool IsAIPlayer(int player)
    {
        return Data.mode == "PVE" && player == 2;
    }

    void CloseTurn(bool completed)
    {
        int player = CurrentPlayer();

        if (!completed && pendingKeys.Count == 0)
        {
            pendingAI = null;
            return; // 아무 것도 하지 않은 미완료 턴은 남기지 않는다
        }

        ReplayTurn t = BuildTurn(player, completed);
        Data.turns.Add(t);

        if (completed) lastBoard = t.board;
        pendingKeys = new List<ReplayKey>();
        pendingAI = null;
    }

    ReplayTurn BuildTurn(int player, bool completed)
    {
        BoardSnapshot now = Capture();

        ReplayTurn t = new ReplayTurn();
        t.turn = Data.turns.Count + 1;
        t.player = player;
        // 키 입력이 아니라 결과로 남긴 수: AI 의 수, 온라인에서 받은 수
        t.isAI = IsAIPlayer(player) || pendingAI != null;
        t.keys = new List<ReplayKey>(pendingKeys);
        t.p1TimeEnd = gm.p1Timer;
        t.p2TimeEnd = gm.p2Timer;
        t.board = now;

        if (!completed)
        {
            t.type = ReplayTurn.Incomplete;
            t.isAI = false;
            return t;
        }

        bool wallPlaced = now.walls.Count > lastBoard.walls.Count;
        bool pawnMoved = (player == 1)
            ? (now.p1x != lastBoard.p1x || now.p1y != lastBoard.p1y)
            : (now.p2x != lastBoard.p2x || now.p2y != lastBoard.p2y);

        t.type = wallPlaced ? ReplayTurn.WallPlace : (pawnMoved ? ReplayTurn.PawnMove : ReplayTurn.Pass);

        if (t.isAI)
        {
            t.ai = pendingAI ?? new ReplayAIAction();
            if (pendingAI == null) t.ai.kind = ReplayAIAction.Pass;
        }
        return t;
    }

    void FindPlayers()
    {
        foreach (PlayerMovement p in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
        {
            if (p.playerNumber == 1) p1 = p;
            else if (p.playerNumber == 2) p2 = p;
        }
    }

    BoardSnapshot Capture()
    {
        if (p1 == null || p2 == null) FindPlayers();
        return CaptureBoard(p1, p2);
    }

    // 현재 씬의 보드 상태 요약 (리플레이 검증에서도 같은 함수를 쓴다)
    public static BoardSnapshot CaptureBoard(PlayerMovement p1, PlayerMovement p2)
    {
        BoardSnapshot s = new BoardSnapshot();
        if (p1 != null)
        {
            s.p1x = p1.CellX; s.p1y = p1.CellY; s.p1Walls = p1.WallsLeft;
        }
        if (p2 != null)
        {
            s.p2x = p2.CellX; s.p2y = p2.CellY; s.p2Walls = p2.WallsLeft;
        }

        foreach (Transform wall in QuoridorWallRegistry.GetWalls())
        {
            WallInfo w = new WallInfo();
            w.x = wall.position.x;
            w.z = wall.position.z;
            w.horizontal = IsHorizontal(wall.rotation);
            s.walls.Add(w);
        }
        return s;
    }

    // 벽 프리팹의 긴 축은 로컬 Y. 월드 X 방향이면 가로벽 (PlayerMovement.BuildBoardFromScene 과 같은 기준)
    public static bool IsHorizontal(Quaternion rotation)
    {
        Vector3 longAxis = rotation * Vector3.up;
        return Mathf.Abs(longAxis.x) > Mathf.Abs(longAxis.z);
    }

    // 로그 파일과 기록 목록(Game Record)을 함께 갱신한다.
    // includePartialTurn: 턴 도중에 떠나는 경우, 누르던 키를 미완료 턴으로 붙여서 저장
    void Persist(bool includePartialTurn)
    {
        bool addedPartial = false;
        if (includePartialTurn && pendingKeys.Count > 0)
        {
            Data.turns.Add(BuildTurn(CurrentPlayer(), false));
            addedPartial = true;
        }

        // 아무 것도 하지 않고 나간 게임은 기록을 남기지 않는다
        if (Data.turns.Count > 0 || Data.finished)
        {
            ReplayStorage.Save(Data);
            GameRecords.Upsert(ToRecord());
        }

        if (addedPartial) Data.turns.RemoveAt(Data.turns.Count - 1);
    }

    GameRecord ToRecord()
    {
        GameRecord record = new GameRecord();
        record.date = Data.date;
        record.mode = Data.mode;
        record.difficulty = Data.difficulty;
        record.winner = Data.winner;
        record.reason = Data.reason;
        record.playTime = (gm.maxTime - gm.p1Timer) + (gm.maxTime - gm.p2Timer);
        record.gameId = Data.gameId;
        record.finished = Data.finished;
        record.turnCount = Data.CompletedTurnCount;
        record.parentGameId = Data.parentGameId;
        record.branchTurn = Data.branchTurn;
        return record;
    }
}
