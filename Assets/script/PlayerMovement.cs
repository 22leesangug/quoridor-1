using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using QuoridorAI;

public class PlayerMovement : MonoBehaviour
{
    [Header("📝 Player Setup")]
    public int playerNumber = 1; // 1: WASD, 2: 방향키 (AI일 경우 자동 제어)

    [Header("📏 Movement Settings")]
    public float moveDistance = 12f; // 한 칸 이동 거리 (타일 10 + 간격 2)
    public float moveSpeed = 20f;    // 이동 속도

    [Header("🧱 Wall Settings")]
    public int maxWalls = 10;
    public int remainingWalls;

    public GameObject wallPrefab;      // 실제 벽 프리팹
    public GameObject ghostWall;       // 유령 벽 프리팹 (또는 씬 오브젝트)
    public Material blueTransparent;   // 설치 가능 재질
    public Material redTransparent;    // 설치 불가 재질
    public LayerMask obstacleLayer;    // 'Wall' 레이어 (플레이어도 감지되도록 설정 필수)

    [Header("🎨 Visual Stock Settings")]
    public Vector3[] initialWallPositions;
    public Vector3[] initialWallRotations;

    private List<GameObject> stockWalls = new List<GameObject>();

    // --- 내부 변수들 ---
    private Vector3 targetPosition;
    private bool isWallMode = false;
    private Renderer ghostRenderer;
    private bool hasWallDraft;
    private GameObject selectedStockWall;
    private readonly Dictionary<Transform,int> stockPreviewLayers = new Dictionary<Transform,int>();
    private Material parkedWallMaterial;
    public bool IsWallMode => isWallMode;
    public bool CanShowMoveHints => GameManager.Instance != null && !GameManager.Instance.IsGameEnded &&
        !GameManager.Instance.isPaused && IsMyTurnNow() && !isWallMode &&
        !(GameManager.Instance.gameMode == GameManager.GameMode.PVE && playerNumber == 2) &&
        !IsRemoteControlled &&
        Vector3.Distance(transform.position, targetPosition) <= .05f;

    // AI 관련 변수
    private bool isAIThinking = false;

    // --- 로그/리플레이용 조회 ---
    private bool started = false;
    private PlayerMovement cachedOpponent;

    // 이동 애니메이션과 무관한 논리적 위치 (Start 전에는 현재 위치)
    public Vector3 LogicalPosition { get { return started ? targetPosition : transform.position; } }
    public int CellX { get { return QuoridorBoard.WorldToCell(LogicalPosition.x); } }
    public int CellY { get { return QuoridorBoard.WorldToCell(LogicalPosition.z); } }
    public int WallsLeft { get { return started ? remainingWalls : maxWalls; } }

    // 말이 목표 칸에 도착해 멈춰 있는가
    public bool IsSettled { get { return Vector3.Distance(transform.position, LogicalPosition) <= 0.05f; } }

    bool IsAIControlled
    {
        get { return GameManager.Instance.gameMode == GameManager.GameMode.PVE && playerNumber == 2; }
    }

    // 온라인 대전에서 이 PC 가 조종하지 않는 말 (상대 또는 관전 중인 양쪽). 수는 서버에서 받아서 둔다
    public bool IsRemoteControlled
    {
        get
        {
            return GameManager.Instance != null && GameManager.Instance.gameMode == GameManager.GameMode.ONLINE &&
                   playerNumber != OnlineSession.LocalPlayer;
        }
    }

    // 키 입력이 아니라 행동 번호로 둔 수 (AI, 온라인으로 받은 수). 로그에 결과를 따로 남긴다
    private bool scriptedMove;
    bool RecordsAsScripted { get { return IsAIControlled || scriptedMove; } }

    // 두 말이 모두 도착했는가 (도착 전에는 다음 행동을 받지 않는다)
    bool AllPawnsSettled()
    {
        if (cachedOpponent == null) cachedOpponent = FindOpponent();
        return IsSettled && (cachedOpponent == null || cachedOpponent.IsSettled);
    }

    void Start()
    {
        targetPosition = transform.position;
        remainingWalls = maxWalls;
        started = true;

        // 🛠️ Ghost Wall 자동 설정
        if (ghostWall != null)
        {
            // Prefab인 경우 Scene에 생성
            if (ghostWall.scene.rootCount == 0)
            {
                GameObject ghostInstance = Instantiate(ghostWall);
                GroundWall(ghostInstance.transform);
                ghostInstance.name = $"GhostWall_Player{playerNumber}";
                ghostWall = ghostInstance;
            }

            // 렌더러 확보 및 초기화
            ghostRenderer = ghostWall.GetComponentInChildren<Renderer>();
            if (ghostRenderer != null) ghostRenderer.enabled = true;

            ConfigurePreviewVisibility();
            ghostWall.SetActive(false);

            // 유령 벽의 콜라이더 제거 (자체 충돌 방지)
            Collider[] ghostCols = ghostWall.GetComponentsInChildren<Collider>();
            foreach (var col in ghostCols) Destroy(col);
        }
        else
        {
            Debug.LogError($"❌ [Player {playerNumber}] Ghost Wall이 연결되지 않았습니다!");
        }

        // 재고 벽 생성
        SpawnStockWalls();
    }

    void Update()
    {
        if (GameManager.Instance == null) return;
        // GameManager에서 게임 종료 여부 확인
        if (GameManager.Instance.isTimeOver)
        {
            isWallMode = false;
            if (ghostWall != null) ghostWall.SetActive(false);
            // 게임이 끝나도 마지막 이동 애니메이션은 마무리한다
            MovePlayerSmoothly();
            FixRotation();
            return;
        }

        // 일시정지(메뉴 열림) 중에는 입력을 받지 않는다
        if (GameManager.Instance.isPaused) return;

        // 내 턴인지 확인
        bool isMyTurn = false;
        if (playerNumber == 1 && GameManager.Instance.currentTurn == GameManager.TurnState.Player1) isMyTurn = true;
        if (playerNumber == 2 && GameManager.Instance.currentTurn == GameManager.TurnState.Player2) isMyTurn = true;

        if (!isMyTurn)
        {
            MovePlayerSmoothly();
            FixRotation();
            return;
        }

        // 🤖 PVE 모드이고 플레이어 2(AI)인 경우
        if (GameManager.Instance.gameMode == GameManager.GameMode.PVE && playerNumber == 2)
        {
            // 리플레이 중에는 AI가 스스로 두지 않고, 저장된 수를 ReplayApplyAI로 재현한다
            if (!isAIThinking && !ReplaySession.IsReplaying)
            {
                StartCoroutine(AI_ThinkAndAct());
            }
            MovePlayerSmoothly();
            FixRotation();
            return; // 사용자 입력 차단
        }

        // 상대 말이 아직 이동 중이면 도착할 때까지 입력을 받지 않는다
        if (!AllPawnsSettled())
        {
            MovePlayerSmoothly();
            FixRotation();
            return;
        }

        // 🎮 사람 플레이어 입력 처리 (키와 클릭은 입력 소스를 통해서만 읽는다)
        if (GameInput.GetKeyDown(KeyCode.Tab, playerNumber)) ToggleMode();
        else if (isWallMode && GameInput.GetKeyDown(KeyCode.Backspace, playerNumber)) CancelWallPreview();

        if (isWallMode)
        {
            HandleWallMode();
        }
        else
        {
            HandlePlayerMode();
        }

        MovePlayerSmoothly();
        FixRotation();
    }

    void FixRotation()
    {
        transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
    }

    // =========================================================
    // 🖥️ UI 표시 (OnGUI)
    // =========================================================
    void OnGUI()
    {
        if (GameManager.Instance == null) return;
        // 폰트 스타일 설정
        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.fontSize = 25;
        style.fontStyle = FontStyle.Bold;
        style.font = QuoridorUIFont.Get();

        // 시간은 GameManager에서 가져옴
        float myTimer = (playerNumber == 1) ? GameManager.Instance.p1Timer : GameManager.Instance.p2Timer;
        string timeStr = string.Format("{0:00}:{1:00}", Mathf.FloorToInt(myTimer / 60), Mathf.FloorToInt(myTimer % 60));

        bool active = IsMyTurnNow() && !GameManager.Instance.IsGameEnded;
        bool online = GameManager.Instance.gameMode == GameManager.GameMode.ONLINE;
        string title = online ? OnlineSession.NameOf(playerNumber) : $"Player {playerNumber}";
        string turnMark = (online && IsRemoteControlled) ? "  [차례]" : "  [내 차례]";
        string infoText = title + (active ? turnMark : "") +
            $"\n시간: {timeStr}\n벽: {remainingWalls}";
        Matrix4x4 oldMatrix = GUI.matrix;
        float scale = Mathf.Min(Screen.height / 1080f, Screen.width / 960f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        float width = Screen.width / scale;

        // 플레이어별 위치 및 색상 설정 (둘 다 하얀색으로 통일)
        if (playerNumber == 1)
        {
            style.normal.textColor = Color.white;
            GUI.Label(new Rect(30, 30, 300, 100), infoText, style);
        }
        else if (playerNumber == 2)
        {
            style.normal.textColor = Color.white;
            GUI.Label(new Rect(width - 330, 30, 300, 100), infoText, style);
        }
        // 조작 안내는 한 번만: 보통은 Player 1 쪽에서, 온라인에서는 내가 조종하는 말 쪽에서 그린다
        bool showHelp = online ? (playerNumber == OnlineSession.LocalPlayer) : (playerNumber == 1);
        if (showHelp && !GameManager.Instance.IsGameEnded && !GameManager.Instance.isPaused && !ReplaySession.IsReplaying)
        {
            style.fontSize = 21;
            style.alignment = TextAnchor.LowerCenter;
            style.wordWrap = true;
            GUI.Label(new Rect(20, Screen.height / scale - 70, width - 40, 60),
                "화살표 클릭 / WASD·방향키: 이동  |  Tab: 벽/말  |  R: 벽 회전  |  Backspace: 취소  |  Space: 설치  |  ESC: 메뉴", style);
        }
        GUI.matrix = oldMatrix;
    }

    // =========================================================
    // 🧠 AI Logic (Minimax + Pathfinding)
    // =========================================================
    IEnumerator AI_ThinkAndAct()
    {
        isAIThinking = true;
        yield return new WaitForSeconds(1.0f); // 생각하는 척 딜레이 (1초)

        // 사람과 같은 규칙: 두 말이 모두 도착한 뒤에 행동한다
        while (!AllPawnsSettled()) yield return null;

        // 생각하는 동안 게임이 끝났다면(항복 등) 아무 행동도 하지 않는다
        if (GameManager.Instance.isTimeOver)
        {
            isAIThinking = false;
            yield break;
        }

        // 🤖 강화학습 모델이 연결되어 있으면 그 모델로 수를 고른다 (없으면 아래 기존 AI 사용)
        QuoridorRLBrain rlBrain = GetComponent<QuoridorRLBrain>();
        if (rlBrain != null && rlBrain.enabled && rlBrain.HasModel)
        {
            yield return StartCoroutine(AI_RLTurn(rlBrain));
            isAIThinking = false;
            yield break;
        }

        // 1. 상태 평가: 나와 상대방의 거리 계산
        PlayerMovement opponent = FindOpponent();
        int oppDist = GetBFSPathDistance(opponent.transform.position, opponent.playerNumber);

        // 2. 전략 수립 및 벽 설치 시도 (Setting에서 고른 난이도에 따라 달라짐)
        GameSettings.AIDifficulty difficulty = GameManager.Instance.matchDifficulty;
        bool actionDone = false;

        if (difficulty == GameSettings.AIDifficulty.Hard)
        {
            // Hard: 상대가 나보다 빠르거나 같으면, 상대 경로를 가장 많이 늘리는 벽을 찾아 설치
            int myDist = GetBFSPathDistance(transform.position, playerNumber);
            if (remainingWalls > 0 && oppDist <= myDist)
            {
                actionDone = TryAIPlaceBestWall(opponent, myDist, oppDist);
            }
        }
        else
        {
            // Normal: 상대가 3칸 이내면 70% 확률로 벽 설치 시도
            // Beginner: 상대가 2칸 이내일 때만 30% 확률로 시도
            bool isBeginner = difficulty == GameSettings.AIDifficulty.Beginner;
            int wallRange = isBeginner ? 2 : 3;
            float wallChance = isBeginner ? 0.3f : 0.7f;

            if (remainingWalls > 0 && oppDist <= wallRange && Random.value < wallChance)
            {
                actionDone = TryAIPlaceWall(opponent);
            }
        }

        // 3. 벽 설치를 안 했거나 실패했으면 이동
        if (!actionDone)
        {
            // Beginner는 40% 확률로 아무 방향으로나 이동, 그 외에는 최단 경로 방향으로 이동
            Vector3 bestMove = (difficulty == GameSettings.AIDifficulty.Beginner && Random.value < 0.4f)
                ? GetRandomMove()
                : GetBestMove_Minimax();
            if (bestMove != Vector3.zero)
            {
                ClearWallDraft();
                targetPosition = transform.position + bestMove;
                ReplayRecorder.NoteAIPawn(playerNumber, CellX, CellY);

                // 승리 체크 및 턴 넘기기
                CheckWinCondition();
                if (!GameManager.Instance.isTimeOver) // 게임이 안 끝났다면
                    GameManager.Instance.SwitchTurn();
            }
            else
            {
                // 움직일 곳이 없으면 턴 넘기기
                GameManager.Instance.SwitchTurn();
            }
        }

        isAIThinking = false;
    }

    // =========================================================
    // 🧠 강화학습(ML-Agents) AI 연동
    // =========================================================
    const float WallPlacementY = 4.9f; // 재고 벽과 같은 높이

    IEnumerator AI_RLTurn(QuoridorRLBrain brain)
    {
        PlayerMovement opponent = FindOpponent();
        QuoridorBoard board = BuildBoardFromScene(opponent);
        int me = playerNumber - 1;

        int action = -1;
        yield return brain.Decide(board, me, a => action = a);

        // 생각하는 동안 게임이 끝났거나(항복/시간초과) 차례가 바뀌었으면 아무것도 하지 않는다
        if (GameManager.Instance.isTimeOver || !IsMyTurnNow()) yield break;

        if (ExecuteBoardAction(board, me, action)) yield break;

        // 모델이 고른 수를 실제 씬에서 둘 수 없으면 최단 경로 이동으로 대체
        if (ExecuteBoardAction(board, me, board.GetGreedyPawnAction(me))) yield break;

        GameManager.Instance.SwitchTurn(); // 움직일 곳이 없으면 턴 넘기기
    }

    bool IsMyTurnNow()
    {
        var turn = GameManager.Instance.currentTurn;
        return (playerNumber == 1 && turn == GameManager.TurnState.Player1) ||
               (playerNumber == 2 && turn == GameManager.TurnState.Player2);
    }

    // 현재 씬(말 위치, 설치된 벽, 남은 벽 수)을 QuoridorBoard 로 변환한다
    QuoridorBoard BuildBoardFromScene(PlayerMovement opponent)
    {
        QuoridorBoard board = new QuoridorBoard();
        board.ClearWalls();

        PlayerMovement p1 = (playerNumber == 1) ? this : opponent;
        PlayerMovement p2 = (playerNumber == 2) ? this : opponent;

        board.SetPawn(0, QuoridorBoard.WorldToCell(p1.targetPosition.x), QuoridorBoard.WorldToCell(p1.targetPosition.z));
        board.SetPawn(1, QuoridorBoard.WorldToCell(p2.targetPosition.x), QuoridorBoard.WorldToCell(p2.targetPosition.z));
        board.wallsLeft[0] = p1.remainingWalls;
        board.wallsLeft[1] = p2.remainingWalls;

        foreach (Transform wall in QuoridorWallRegistry.GetWalls())
        {
            // 벽 프리팹의 긴 축은 로컬 Y → 월드 X 방향이면 가로벽, Z 방향이면 세로벽
            Vector3 longAxis = wall.up;
            bool horizontal = Mathf.Abs(longAxis.x) > Mathf.Abs(longAxis.z);
            int wx = QuoridorBoard.WorldToWallIndex(wall.position.x);
            int wy = QuoridorBoard.WorldToWallIndex(wall.position.z);
            board.AddWallUnchecked(horizontal, wx, wy);
        }
        return board;
    }

    // 현재 씬의 보드 상태 (AI 추천 표시용)
    public QuoridorBoard BuildBoardSnapshot()
    {
        return BuildBoardFromScene(FindOpponent());
    }

    // QuoridorBoard 의 행동 번호를 실제 게임 동작으로 실행한다. 성공하면 true (턴도 넘어감)
    bool ExecuteBoardAction(QuoridorBoard board, int me, int action)
    {
        if (action < 0) return false;

        if (QuoridorBoard.IsPawnAction(action))
        {
            if (!board.TryGetPawnTarget(me, action, out int tx, out int ty)) return false;

            ClearWallDraft();
            targetPosition = new Vector3(QuoridorBoard.CellToWorld(tx), transform.position.y, QuoridorBoard.CellToWorld(ty));
            if (RecordsAsScripted) ReplayRecorder.NoteAIPawn(playerNumber, tx, ty); // 사람의 이동은 키/클릭으로 기록된다
            CheckWinCondition();
            if (!GameManager.Instance.isTimeOver) GameManager.Instance.SwitchTurn();
            return true;
        }

        // 벽 설치
        if (remainingWalls <= 0 || ghostWall == null) return false;

        QuoridorBoard.DecodeWall(action, out bool horizontal, out int wx, out int wy);
        isWallMode = true;
        ghostWall.SetActive(true);
        ghostWall.transform.position = new Vector3(QuoridorBoard.WallIndexToWorld(wx), WallPlacementY, QuoridorBoard.WallIndexToWorld(wy));
        ghostWall.transform.rotation = horizontal ? Quaternion.Euler(90, 90, 0) : Quaternion.Euler(90, 0, 0);

        if (IsValidPosition() && !DoesWallBlockPath())
        {
            int before = remainingWalls;
            PlaceWall(); // 성공 시 PlaceWall 내부에서 턴 종료됨
            if (remainingWalls < before) return true;
        }

        ghostWall.SetActive(false);
        isWallMode = false;
        return false;
    }

    // 온라인: 서버에서 받은 수(행동 번호)를, AI가 수를 둘 때와 같은 호출로 둔다. 성공하면 true (턴도 넘어감)
    public bool ApplyNetworkAction(int action)
    {
        PlayerMovement opponent = FindOpponent();
        if (opponent == null) return false;

        scriptedMove = true;
        bool done = ExecuteBoardAction(BuildBoardFromScene(opponent), playerNumber - 1, action);
        scriptedMove = false;
        return done;
    }

    // 리플레이: 로그에 저장된 AI의 수를, AI가 실제로 수를 둘 때와 같은 호출로 재현한다.
    // 성공하면 true (턴도 넘어감)
    public bool ReplayApplyAI(ReplayAIAction action)
    {
        if (action == null) return false;

        if (action.kind == ReplayAIAction.Pawn)
        {
            ClearWallDraft();
            targetPosition = new Vector3(QuoridorBoard.CellToWorld(action.cellX), transform.position.y, QuoridorBoard.CellToWorld(action.cellY));
            CheckWinCondition();
            if (!GameManager.Instance.isTimeOver) GameManager.Instance.SwitchTurn();
            return true;
        }

        if (action.kind == ReplayAIAction.Wall)
        {
            if (remainingWalls <= 0 || ghostWall == null) return false;

            isWallMode = true;
            ghostWall.SetActive(true);
            ghostWall.transform.position = new Vector3(action.wallX, action.wallY, action.wallZ);
            ghostWall.transform.rotation = new Quaternion(action.rotX, action.rotY, action.rotZ, action.rotW);

            int before = remainingWalls;
            PlaceWall(); // 성공 시 PlaceWall 내부에서 턴 종료됨
            if (remainingWalls < before) return true;

            ghostWall.SetActive(false);
            isWallMode = false;
            return false;
        }

        // Pass: 둘 곳이 없어 턴만 넘긴 경우
        GameManager.Instance.SwitchTurn();
        return true;
    }

    // Minimax를 이용한 최적 이동 방향 찾기 (Depth 1~2 수준의 탐욕 알고리즘)
    Vector3 GetBestMove_Minimax()
    {
        Vector3[] dirs = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        Vector3 bestDir = Vector3.zero;
        int minScore = int.MaxValue; // 점수(거리)가 낮을수록 좋음

        foreach (Vector3 dir in dirs)
        {
            if (IsValidMove(transform.position, dir))
            {
                // 가상의 내 위치
                Vector3 nextPos = transform.position + (dir * moveDistance);
                int dist = GetBFSPathDistance(nextPos, playerNumber);

                // 내 목표까지의 거리가 가장 짧아지는 방향 선택
                if (dist < minScore)
                {
                    minScore = dist;
                    bestDir = dir * moveDistance;
                }
            }
        }
        return bestDir;
    }

    // 이동 가능한 방향 중 하나를 무작위로 고른다 (Beginner 난이도용)
    Vector3 GetRandomMove()
    {
        Vector3[] dirs = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        List<Vector3> validDirs = new List<Vector3>();

        foreach (Vector3 dir in dirs)
        {
            if (IsValidMove(transform.position, dir)) validDirs.Add(dir);
        }

        if (validDirs.Count == 0) return Vector3.zero;
        return validDirs[Random.Range(0, validDirs.Count)] * moveDistance;
    }

    // Hard 난이도용: 상대 주변의 모든 후보 위치를 살펴보고,
    // (상대 경로 증가량 - 내 경로 증가량)이 가장 큰 벽을 설치한다. 이득이 없으면 설치하지 않는다.
    bool TryAIPlaceBestWall(PlayerMovement opponent, int myDist, int oppDist)
    {
        if (ghostWall == null) return false;

        isWallMode = true;
        ghostWall.SetActive(true);
        if (ghostRenderer != null) ghostRenderer.enabled = true;

        Vector3 basePos = SnapWallPosition(opponent.LogicalPosition);

        Quaternion[] rotations = { Quaternion.Euler(90, 0, 0), Quaternion.Euler(90, 90, 0) };

        int bestGain = 0;
        Vector3 bestPos = Vector3.zero;
        Quaternion bestRot = Quaternion.identity;
        bool found = false;

        for (int dx = -2; dx <= 2; dx++)
        {
            for (int dz = -2; dz <= 2; dz++)
            {
                Vector3 tryPos = basePos + new Vector3(dx * moveDistance, 0, dz * moveDistance);
                if (tryPos.x < -48 || tryPos.x > 48 || tryPos.z < -48 || tryPos.z > 48) continue;

                foreach (Quaternion rot in rotations)
                {
                    ghostWall.transform.position = tryPos;
                    ghostWall.transform.rotation = rot;

                    if (!IsValidPosition()) continue;

                    int newMyDist, newOppDist;
                    MeasurePathsWithGhostWall(opponent, out newMyDist, out newOppDist);
                    if (newMyDist >= 999 || newOppDist >= 999) continue; // 길을 완전히 막는 벽은 불가

                    int gain = (newOppDist - oppDist) - (newMyDist - myDist);
                    if (gain > bestGain)
                    {
                        bestGain = gain;
                        bestPos = tryPos;
                        bestRot = rot;
                        found = true;
                    }
                }
            }
        }

        if (found)
        {
            ghostWall.transform.position = bestPos;
            ghostWall.transform.rotation = bestRot;
            PlaceWall(); // 성공 시 PlaceWall 내부에서 턴 종료됨
            return true;
        }

        ghostWall.SetActive(false);
        isWallMode = false;
        return false;
    }

    // 유령 벽이 현재 위치에 실제로 놓였다고 가정했을 때 나와 상대의 최단 거리를 구한다
    void MeasurePathsWithGhostWall(PlayerMovement opponent, out int myDist, out int oppDist)
    {
        var board = BuildBoardFromScene(opponent);
        Vector3 position = ghostWall.transform.position;
        Vector3 axis = ghostWall.transform.up;
        board.AddWallUnchecked(Mathf.Abs(axis.x) > Mathf.Abs(axis.z),
            QuoridorBoard.WorldToWallIndex(position.x), QuoridorBoard.WorldToWallIndex(position.z));
        myDist = board.ShortestPath(playerNumber - 1);
        oppDist = board.ShortestPath(opponent.playerNumber - 1);
    }

    // AI 벽 설치 시도 (수정됨: 그리드 스내핑 적용)
    bool TryAIPlaceWall(PlayerMovement opponent)
    {
        isWallMode = true;
        ghostWall.SetActive(true);
        if (ghostRenderer != null) ghostRenderer.enabled = true; // 강제 렌더링 활성화

        // Rack spacing must never determine the board's wall grid.
        Vector3 basePos = SnapWallPosition(opponent.LogicalPosition);

        // 랜덤하게 가로/세로 설정
        if (Random.value > 0.5f) ghostWall.transform.rotation = Quaternion.Euler(90, 0, 0);
        else ghostWall.transform.rotation = Quaternion.Euler(90, 90, 0);

        // 3. 상대방 주변 4방향 + 랜덤 오프셋으로 설치 시도
        for (int i = 0; i < 5; i++)
        {
            Vector3 tryPos = basePos + (new Vector3(Random.Range(-1, 2), 0, Random.Range(-1, 2)) * moveDistance);

            // 맵 밖으로 나가는지 체크
            if (tryPos.x < -48 || tryPos.x > 48 || tryPos.z < -48 || tryPos.z > 48) continue;

            ghostWall.transform.position = tryPos;

            // 설치 가능하고 길을 막지 않는다면 설치
            if (IsValidPosition() && !DoesWallBlockPath())
            {
                PlaceWall(); // 성공 시 PlaceWall 내부에서 턴 종료됨
                return true;
            }

            // 실패하면 회전 바꿔서 한 번 더 시도
            RotateWallPreview();
            if (IsValidPosition() && !DoesWallBlockPath())
            {
                PlaceWall();
                return true;
            }
        }

        // 실패 시 정리
        ghostWall.SetActive(false);
        isWallMode = false;
        return false;
    }

    // BFS를 이용한 목표까지의 최단 거리 계산
    int GetBFSPathDistance(Vector3 startPos, int pNum)
    {
        Vector2Int startNode = new Vector2Int(Mathf.RoundToInt(startPos.x), Mathf.RoundToInt(startPos.z));
        Queue<KeyValuePair<Vector2Int, int>> queue = new Queue<KeyValuePair<Vector2Int, int>>();
        HashSet<Vector2Int> visited = new HashSet<Vector2Int>();

        queue.Enqueue(new KeyValuePair<Vector2Int, int>(startNode, 0));
        visited.Add(startNode);

        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            Vector2Int pos = current.Key;
            int dist = current.Value;

            // 목표 도달 체크
            if (pNum == 1 && pos.y >= 48) return dist;
            if (pNum == 2 && pos.y <= -48) return dist;

            foreach (var d in dirs)
            {
                Vector3 checkDir = new Vector3(d.x, 0, d.y);
                // 이동 가능 여부 체크 (벽 확인)
                if (IsValidMove(new Vector3(pos.x, 0, pos.y), checkDir))
                {
                    Vector2Int nextPos = pos + (d * (int)moveDistance);
                    if (!visited.Contains(nextPos))
                    {
                        visited.Add(nextPos);
                        queue.Enqueue(new KeyValuePair<Vector2Int, int>(nextPos, dist + 1));
                    }
                }
            }
        }
        return 999; // 길 없음
    }

    bool IsValidMove(Vector3 currentPos, Vector3 direction)
    {
        // 맵 경계 체크
        Vector3 nextPos = currentPos + (direction * moveDistance);
        if (nextPos.x < -48 || nextPos.x > 48 || nextPos.z < -48 || nextPos.z > 48) return false;

        // Raycast로 벽 확인
        if (Physics.Raycast(currentPos, direction, moveDistance, obstacleLayer)) return false;

        return true;
    }

    PlayerMovement FindOpponent()
    {
        PlayerMovement[] players = FindObjectsOfType<PlayerMovement>();
        foreach (var p in players)
        {
            if (p.playerNumber != this.playerNumber) return p;
        }
        return null; // 못 찾음 (에러)
    }

    // =========================================================
    // 🧱 재고 벽(Visual Stock) 관리 (기존 유지)
    // =========================================================
    void SpawnStockWalls()
    {
        if (initialWallPositions == null || wallPrefab == null) return;

        int count = Mathf.Min(initialWallPositions.Length, maxWalls);

        for (int i = 0; i < count; i++)
        {
            Vector3 spawnPos = initialWallPositions[i];
            // Leave enough clearance for the near row to remain visible at a lower camera angle.
            if(Mathf.Abs(spawnPos.z)>54f) spawnPos.z=Mathf.Sign(spawnPos.z)*Mathf.Max(72f,Mathf.Abs(spawnPos.z));
            Vector3 spawnRotEuler = new Vector3(90, 0, 0);

            if (initialWallRotations != null && i < initialWallRotations.Length)
            {
                spawnRotEuler = initialWallRotations[i];
            }

            GameObject stockObj = Instantiate(wallPrefab, spawnPos, Quaternion.Euler(spawnRotEuler));
            GroundWall(stockObj.transform);
            initialWallPositions[i] = stockObj.transform.position;

            // 재고 벽의 Collider 끄기 (AI 경로 계산 등 방해 금지)
            Collider[] cols = stockObj.GetComponentsInChildren<Collider>();
            foreach (var c in cols) c.enabled = false;

            stockWalls.Add(stockObj);
        }
    }

    void RemoveOneStockWall()
    {
        if (stockWalls.Count > 0)
        {
            GameObject wallToRemove = selectedStockWall != null ? selectedStockWall : LeftmostStockWall();
            stockWalls.Remove(wallToRemove);
            RestoreStockLayers();
            selectedStockWall = null;
            Destroy(wallToRemove);
        }
    }

    // =========================================================
    // 🎮 모드 전환 (기존 유지)
    // =========================================================
    void ToggleMode()
    {
        if (ghostWall == null) return;

        if (!isWallMode)
        {
            if (remainingWalls <= 0) return;

            isWallMode = true;
            ghostWall.SetActive(true);
            if (ghostRenderer != null) ghostRenderer.enabled = true;

            if (!hasWallDraft)
            {
                // 내 쪽에서 보아 가장 왼쪽에 남은 재고 벽을 집어 든다: 미리보기는 그 벽이 서 있던 자리에서 출발하고,
                // 처음 움직일 때 판의 가장 가까운 벽 자리로 들어온다 (MoveWallPreview 가 판 안으로 맞춘다)
                selectedStockWall = LeftmostStockWall();
                if (selectedStockWall == null) { isWallMode = false; ghostWall.SetActive(false); return; }
                ghostWall.transform.SetPositionAndRotation(selectedStockWall.transform.position, selectedStockWall.transform.rotation);
                GroundWall(ghostWall.transform);
                int oppositeLayer = LayerMask.NameToLayer(playerNumber == 1 ? "PreviewP2" : "PreviewP1");
                foreach (Transform part in selectedStockWall.GetComponentsInChildren<Transform>(true))
                {
                    stockPreviewLayers[part] = part.gameObject.layer;
                    if (oppositeLayer >= 0) part.gameObject.layer = oppositeLayer;
                }
                hasWallDraft = true;
            }

            UpdateGhostWallColor();
        }
        else
        {
            CancelWallPreview();
        }
    }

    // Keep the uncommitted preview, including rotation, without consuming a wall or a turn.
    public void CancelWallPreview()
    {
        if (!isWallMode || ghostWall == null) return;
        isWallMode = false;
        hasWallDraft = true;
        if (parkedWallMaterial == null)
        {
            parkedWallMaterial = new Material(blueTransparent);
            parkedWallMaterial.color = new Color(.65f, .75f, .85f, .3f);
        }
        if (ghostRenderer != null) ghostRenderer.sharedMaterial = parkedWallMaterial;
    }

    void ConfigurePreviewVisibility()
    {
        int ownLayer = LayerMask.NameToLayer(playerNumber == 1 ? "PreviewP1" : "PreviewP2");
        int otherLayer = LayerMask.NameToLayer(playerNumber == 1 ? "PreviewP2" : "PreviewP1");
        if (ownLayer < 0 || otherLayer < 0) return;
        foreach (Transform child in ghostWall.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = ownLayer;
        var gm = GameManager.Instance;
        var own = playerNumber == 1 ? gm.cameraP1 : gm.cameraP2;
        var other = playerNumber == 1 ? gm.cameraP2 : gm.cameraP1;
        if (own != null) own.cullingMask = (own.cullingMask | (1 << ownLayer)) & ~(1 << otherLayer);
        if (other != null) other.cullingMask &= ~(1 << ownLayer);
        foreach (var renderer in ghostWall.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // 자기 자리에서 보았을 때 가장 왼쪽에 남아 있는 재고 벽.
    // Player 1 은 x 가 작은 쪽이 왼쪽이고, 맞은편에서 보는 Player 2 는 x 가 큰 쪽이 왼쪽이다.
    GameObject LeftmostStockWall()
    {
        GameObject best = null;
        foreach (GameObject stock in stockWalls)
        {
            if (stock == null) continue;
            if (best == null) { best = stock; continue; }
            float x = stock.transform.position.x, bestX = best.transform.position.x;
            if (playerNumber == 1 ? x < bestX : x > bestX) best = stock;
        }
        return best;
    }

    // 미리보기가 아직 재고 자리(판 밖)에 있는가
    bool PreviewIsOnRack()
    {
        Vector3 p = ghostWall.transform.position;
        return Mathf.Abs(p.z) > QuoridorBoard.BoardHalf || Mathf.Abs(p.x) > QuoridorBoard.BoardHalf;
    }

    void RestoreStockLayers()
    {
        foreach (var entry in stockPreviewLayers)
            if (entry.Key != null) entry.Key.gameObject.layer = entry.Value;
        stockPreviewLayers.Clear();
    }

    void ClearWallDraft()
    {
        RestoreStockLayers();
        hasWallDraft = false;
        isWallMode = false;
        selectedStockWall = null;
        if (ghostWall != null) ghostWall.SetActive(false);
    }

    public List<QuoridorBoard.PawnMove> GetLegalMoves()
    {
        var moves = new List<QuoridorBoard.PawnMove>();
        var opponent = FindOpponent();
        if (opponent != null) BuildBoardFromScene(opponent).GetPawnMoves(playerNumber - 1, moves);
        return moves;
    }

    public bool TryMoveToCell(int x, int y)
    {
        if (!CanShowMoveHints) return false;
        var board = BuildBoardFromScene(FindOpponent());
        foreach (var move in GetLegalMoves())
            if (move.x == x && move.y == y) return ExecuteBoardAction(board, playerNumber - 1, move.action);
        return false;
    }

    void OnDestroy()
    {
        if (parkedWallMaterial != null) Destroy(parkedWallMaterial);
    }

    // =========================================================
    // 🏃 플레이어 이동 로직 (기존 유지)
    // =========================================================
    void HandlePlayerMode()
    {
        if (!CanShowMoveHints) return;
        Vector3 direction = GetInputDirection();
        if (direction != Vector3.zero)
        {
            int action = direction.z > 0 ? 0 : direction.z < 0 ? 1 : direction.x > 0 ? 2 : 3;
            var board = BuildBoardFromScene(FindOpponent());
            int me = playerNumber - 1, other = 1 - me;
            bool besideOpponent = direction.x != 0 ? board.pawnX[me] == board.pawnX[other] : board.pawnY[me] == board.pawnY[other];
            if (besideOpponent)
            foreach (var move in GetLegalMoves())
            {
                if (move.action < 8) continue;
                if ((move.x - board.pawnX[me]) * direction.x + (move.y - board.pawnY[me]) * direction.z > 0)
                {
                    ExecuteBoardAction(board, me, move.action);
                    return;
                }
            }
            if (!ExecuteBoardAction(board, playerNumber - 1, action))
                ExecuteBoardAction(board, playerNumber - 1, action + 4);
            return;
        }
        // 리플레이: 로그에 저장된 화살표 클릭을 그대로 재현한다
        int clickX, clickY;
        if (GameInput.TryGetRecordedClick(playerNumber, out clickX, out clickY))
        {
            TryMoveToCell(clickX, clickY);
            return;
        }

        // Clicking a highlighted tile also makes diagonal jump choices unambiguous.
        if (!GameInput.GetMouseButtonDown(0, playerNumber)) return;
        Camera camera = playerNumber == 1 ? GameManager.Instance.cameraP1 : GameManager.Instance.cameraP2;
        if (camera == null || !camera.pixelRect.Contains(Input.mousePosition)) return;
        Ray ray = camera.ScreenPointToRay(Input.mousePosition);
        if (!new Plane(Vector3.up, new Vector3(0, 1, 0)).Raycast(ray, out float distance)) return;
        Vector3 point = ray.GetPoint(distance);
        foreach (var move in GetLegalMoves())
        {
            if (Mathf.Abs(point.x - QuoridorBoard.CellToWorld(move.x)) <= 5f &&
                Mathf.Abs(point.z - QuoridorBoard.CellToWorld(move.y)) <= 5f)
            {
                ReplayRecorder.RecordClick(playerNumber, move.x, move.y); // 턴이 넘어가기 전에 기록
                TryMoveToCell(move.x, move.y);
                break;
            }
        }
    }

    bool IsValidMapPosition(Vector3 pos)
    {
        if (pos.x < -48f || pos.x > 48f) return false;
        if (pos.z < -48f || pos.z > 48f) return false;
        return true;
    }

    void CheckWinCondition()
    {
        if (playerNumber == 1 && targetPosition.z >= 48f)
            GameManager.Instance.EndGame("Player 1", "목표 도달");
        else if (playerNumber == 2 && targetPosition.z <= -48f)
            GameManager.Instance.EndGame("Player 2", "목표 도달");
    }

    void MovePlayerSmoothly()
    {
        transform.position = Vector3.MoveTowards(transform.position, targetPosition, moveSpeed * Time.deltaTime);
    }

    // =========================================================
    // 🧱 벽 설치 로직 (기존 유지)
    // =========================================================
    void HandleWallMode()
    {
        if (ghostWall == null) return;

        Vector3 inputDir = GetInputDirection();

        MoveWallPreview(inputDir);
        if (GameInput.GetKeyDown(KeyCode.R, playerNumber)) RotateWallPreview();
        if (GameInput.GetKeyDown(KeyCode.Space, playerNumber))
        {
            if (IsValidPosition()) PlaceWall();
        }
    }

    void MoveWallPreview(Vector3 inputDir)
    {
        if (ghostWall == null || inputDir == Vector3.zero) return;
        ghostWall.transform.position = SnapWallPosition(ghostWall.transform.position + inputDir * 12f);
        UpdateGhostWallColor();
    }

    static Vector3 SnapWallPosition(Vector3 position)
    {
        int x = Mathf.Clamp(QuoridorBoard.WorldToWallIndex(position.x), 0, QuoridorBoard.WallGrid - 1);
        int z = Mathf.Clamp(QuoridorBoard.WorldToWallIndex(position.z), 0, QuoridorBoard.WallGrid - 1);
        return new Vector3(QuoridorBoard.WallIndexToWorld(x), WallPlacementY, QuoridorBoard.WallIndexToWorld(z));
    }

    void RotateWallPreview()
    {
        bool horizontal = Mathf.Abs(ghostWall.transform.up.x) > Mathf.Abs(ghostWall.transform.up.z);
        ghostWall.transform.rotation = horizontal ? Quaternion.Euler(90, 0, 0) : Quaternion.Euler(90, 90, 0);
        ghostWall.transform.position = SnapWallPosition(ghostWall.transform.position);
        UpdateGhostWallColor();
    }

    void UpdateGhostWallColor()
    {
        if (ghostRenderer == null) return;
        if (PreviewIsOnRack()) { ghostRenderer.sharedMaterial = blueTransparent; return; } // 아직 집어 들기만 한 상태
        bool physicallyValid = IsValidPosition();
        bool pathValid = physicallyValid && !DoesWallBlockPath();
        ghostRenderer.sharedMaterial = (physicallyValid && pathValid) ? blueTransparent : redTransparent;
    }

    // The red board base is centered at -1 with height 1: its surface is -0.5.
    // Use actual transformed mesh bounds so previews, rotations and stock share the same floor.
    public static void GroundWall(Transform wall)
    {
        // Target 60% of the original 18-unit wall, but always taller than either pawn.
        float targetHeight=10.8f;
        var manager=GameManager.Instance;
        if(manager!=null)
            foreach(var pawn in new[]{manager.player1,manager.player2})
            {
                if(pawn==null)continue;
                var renderers=pawn.GetComponentsInChildren<Renderer>();
                if(renderers.Length==0)continue;
                Bounds pawnBounds=renderers[0].bounds;
                foreach(var renderer in renderers)pawnBounds.Encapsulate(renderer.bounds);
                targetHeight=Mathf.Max(targetHeight,pawnBounds.size.y+1f);
            }
        Bounds wallBounds=new Bounds();bool hasBounds=false;
        foreach(var renderer in wall.GetComponentsInChildren<Renderer>(true))
        {if(!hasBounds){wallBounds=renderer.bounds;hasBounds=true;}else wallBounds.Encapsulate(renderer.bounds);}
        if(hasBounds && wallBounds.size.y>.001f)
        {
            Vector3 scale=wall.localScale;
            Vector3 up=wall.InverseTransformDirection(Vector3.up);
            int axis=Mathf.Abs(up.x)>Mathf.Abs(up.y)?0:1;
            if(Mathf.Abs(up.z)>Mathf.Abs(up[axis]))axis=2;
            scale[axis]*=targetHeight/wallBounds.size.y;
            wall.localScale=scale;
        }
        float bottom=float.PositiveInfinity;
        foreach(var filter in wall.GetComponentsInChildren<MeshFilter>(true))
        {
            if(filter.sharedMesh==null) continue;
            Bounds bounds=filter.sharedMesh.bounds;
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                bottom=Mathf.Min(bottom,filter.transform.TransformPoint(bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,z))).y);
        }
        if(!float.IsInfinity(bottom)) wall.position+=Vector3.up*(-.5f-bottom);
    }

    bool IsValidPosition()
    {
        if (ghostWall == null) return false;
        GroundWall(ghostWall.transform);
        Vector3 position = ghostWall.transform.position;
        int wx = QuoridorBoard.WorldToWallIndex(position.x);
        int wy = QuoridorBoard.WorldToWallIndex(position.z);
        if (wx < 0 || wx >= QuoridorBoard.WallGrid || wy < 0 || wy >= QuoridorBoard.WallGrid) return false;
        if (Mathf.Abs(position.x - QuoridorBoard.WallIndexToWorld(wx)) > .05f ||
            Mathf.Abs(position.z - QuoridorBoard.WallIndexToWorld(wy)) > .05f) return false;
        PlayerMovement opponent = FindOpponent();
        if (opponent == null) return false;
        Vector3 longAxis = ghostWall.transform.up;
        bool horizontal = Mathf.Abs(longAxis.x) > Mathf.Abs(longAxis.z);
        // The board owns overlap/crossing rules; a rotated physics box can reject
        // valid touching endpoints or test the wrong axis of this prefab.
        return BuildBoardFromScene(opponent).IsWallSpotFree(horizontal, wx, wy);
    }

    bool DoesWallBlockPath()
    {
        var opponent = FindOpponent();
        if (ghostWall == null || opponent == null) return true;
        GroundWall(ghostWall.transform);
        Vector3 position = ghostWall.transform.position;
        Vector3 axis = ghostWall.transform.up;
        return !BuildBoardFromScene(opponent).IsWallLegal(playerNumber - 1,
            Mathf.Abs(axis.x) > Mathf.Abs(axis.z), QuoridorBoard.WorldToWallIndex(position.x),
            QuoridorBoard.WorldToWallIndex(position.z));
    }

    void PlaceWall()
    {
        if (GameManager.Instance.IsGameEnded || GameManager.Instance.isPaused || !IsValidPosition()) return;
        if (remainingWalls > 0)
        {
            if (DoesWallBlockPath()) return;

            GameObject newWall = Instantiate(wallPrefab, ghostWall.transform.position, ghostWall.transform.rotation);
            GroundWall(newWall.transform);
            QuoridorWallRegistry.Register(newWall.transform); // AI가 보드 상태를 읽을 때 사용
            if (RecordsAsScripted) ReplayRecorder.NoteAIWall(playerNumber, newWall.transform.position, newWall.transform.rotation);
            int layerId = LayerMask.NameToLayer("Wall");
            if (layerId != -1)
            {
                newWall.layer = layerId;
                foreach (Transform t in newWall.transform) t.gameObject.layer = layerId;
            }

            remainingWalls--;
            hasWallDraft = false;
            RemoveOneStockWall();
            isWallMode = false;
            ghostWall.SetActive(false);
            GameManager.Instance.SwitchTurn();
        }
    }

    // BFS (위에서 정의한 GetBFSPathDistance와 유사하지만, 여기선 bool 반환 목적)
    bool HasPathToGoal(PlayerMovement p)
    {
        return GetBFSPathDistance(p.transform.position, p.playerNumber) < 999;
    }

    Vector3 GetInputDirection()
    {
        Vector3 dir = Vector3.zero;

        if (playerNumber == 1) // WASD
        {
            if (GameInput.GetKeyDown(KeyCode.W, playerNumber)) dir = Vector3.forward;
            else if (GameInput.GetKeyDown(KeyCode.S, playerNumber)) dir = Vector3.back;
            else if (GameInput.GetKeyDown(KeyCode.A, playerNumber)) dir = Vector3.left;
            else if (GameInput.GetKeyDown(KeyCode.D, playerNumber)) dir = Vector3.right;
        }
        else if (playerNumber == 2) // 화살표
        {
            if (GameInput.GetKeyDown(KeyCode.UpArrow, playerNumber)) dir = Vector3.back;
            else if (GameInput.GetKeyDown(KeyCode.DownArrow, playerNumber)) dir = Vector3.forward;
            else if (GameInput.GetKeyDown(KeyCode.LeftArrow, playerNumber)) dir = Vector3.right;
            else if (GameInput.GetKeyDown(KeyCode.RightArrow, playerNumber)) dir = Vector3.left;
        }
        return dir;
    }
}
