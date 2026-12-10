using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// 저장된 행동 로그를 게임 씬에서 다시 재생한다.
// 사람 턴은 저장된 키를 입력 소스로 하나씩 공급하고, AI 턴은 AI 의 적용 함수를 그대로 호출한다.
// GameManager 가 리플레이 모드일 때 자동으로 붙인다.
public class ReplayPlayer : MonoBehaviour
{
    public static ReplayPlayer Instance { get; private set; }

    public const float FastForwardSpeed = 8f; // "빠르게 감기" 배속
    private const float SeekTimeScale = 20f;  // 턴 이동(처음부터 다시 재생)할 때의 배속
    private const float KeyGap = 0.18f;       // 키 사이 간격(초, 배속 적용)
    private const float TurnGap = 0.25f;      // 턴 사이 간격(초, 배속 적용)

    private ReplayData data;
    private ReplayInputSource input;
    private GameManager gm;
    private PlayerMovement p1, p2;

    private int targetTurn;   // 이 턴까지 재생하고 멈춘다
    private bool seeking;     // 목표 턴까지 빠르게 이동 중

    private int savedVSync;
    private int savedFrameRate;
    private bool frameSettingsChanged;

    public ReplayData Data { get { return data; } }
    public int AppliedTurns { get; private set; }  // 지금까지 적용이 끝난 턴 수
    public int TotalTurns { get { return data.turns.Count; } }
    public bool IsBusy { get; private set; }       // 턴을 적용하는 도중 (턴 경계가 아님)
    public bool IsSeeking { get { return seeking; } }
    public bool IsPlaying { get { return targetTurn > AppliedTurns; } }
    public bool AtEnd { get { return AppliedTurns >= TotalTurns; } }
    public int MismatchTurn { get; private set; }  // 처음 불일치가 난 턴 (없으면 0)
    public string Warning { get; private set; }

    public float Speed
    {
        get { return ReplaySession.Speed; }
        set { ReplaySession.Speed = Mathf.Clamp(value, 0.25f, FastForwardSpeed); }
    }

    void Awake()
    {
        Instance = this;
        gm = GetComponent<GameManager>();
        data = ReplaySession.Data;
        input = GameInput.UseReplay();
        Warning = "";
    }

    void Start()
    {
        int total = data.turns.Count;
        if (ReplaySession.TargetTurn > 0)
        {
            targetTurn = Mathf.Min(ReplaySession.TargetTurn, total);
            seeking = true;
        }
        else
        {
            targetTurn = ReplaySession.AutoPlay ? total : 0;
        }
        ReplaySession.TargetTurn = 0;

        StartCoroutine(Run());
    }

    void Update()
    {
        // 배속은 Time.timeScale 로 적용하므로 말의 이동 속도도 같은 배율로 빨라진다
        Time.timeScale = seeking ? SeekTimeScale : Speed;
        SetUncappedFrameRate(seeking);
    }

    void OnDestroy()
    {
        SetUncappedFrameRate(false);
        Time.timeScale = 1f;
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------
    // 조작 (ReplayUI 에서 호출)
    // ---------------------------------------------------------
    public void Play()
    {
        targetTurn = TotalTurns;
    }

    // 진행 중인 턴이 있으면 그 턴까지만 끝내고 멈춘다 (항상 턴 경계에서 멈춤)
    public void Pause()
    {
        targetTurn = IsBusy ? AppliedTurns + 1 : AppliedTurns;
    }

    public void NextTurn()
    {
        targetTurn = Mathf.Min(TotalTurns, AppliedTurns + 1);
    }

    public void PreviousTurn()
    {
        SeekTo(IsBusy ? AppliedTurns : AppliedTurns - 1);
    }

    // turn 번째 턴이 끝난 상태로 이동한다 (0 = 시작 상태)
    public void SeekTo(int turn)
    {
        turn = Mathf.Clamp(turn, 0, TotalTurns);

        if (turn == AppliedTurns && !IsBusy)
        {
            targetTurn = turn;
            return;
        }

        if (turn > AppliedTurns)
        {
            // 앞으로 가는 것은 그대로 빠르게 재생
            targetTurn = turn;
            seeking = true;
            return;
        }

        // 뒤로 가는 것은 씬을 다시 열고 처음부터 해당 턴까지 빠르게 재생
        ReplaySession.PrepareSeek(turn);
        SetUncappedFrameRate(false);
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // ---------------------------------------------------------
    // 여기서부터 이어하기
    // ---------------------------------------------------------

    // 턴 경계에서 멈춰 있고, 게임이 끝나지 않았고, 완료된 턴까지만 적용된 상태에서만 가능
    public bool CanResumeHere
    {
        get
        {
            return !IsBusy && !IsPlaying && !gm.IsGameEnded && AppliedTurns <= data.CompletedTurnCount;
        }
    }

    // 지금 보드 상태 그대로 실제 플레이로 전환한다 (씬을 다시 열지 않음)
    public bool ResumeHere()
    {
        if (!CanResumeHere) return false;

        ReplayData source = data;
        int turns = AppliedTurns;

        // 양쪽 남은 시간은 로그에 저장된 값으로 복원
        float p1Time = (turns > 0) ? source.turns[turns - 1].p1TimeEnd : source.maxTime;
        float p2Time = (turns > 0) ? source.turns[turns - 1].p2TimeEnd : source.maxTime;

        StopAllCoroutines();
        input.Clear();
        SetUncappedFrameRate(false);

        // 리플레이 모드 해제: 타이머가 다시 흐르고, PVE면 AI가 이어서 둔다.
        // 모드와 난이도는 리플레이를 열 때 로그 값으로 맞춰 둔 것이 그대로 유지된다.
        ReplaySession.End();
        GameInput.UseKeyboard();
        gm.ResumeFromReplay(p1Time, p2Time);

        // 새 gameId 로 기록 시작 (원본 기록은 그대로)
        ReplayRecorder.StartBranch(gm, source, turns);

        ReplayUI ui = GetComponent<ReplayUI>();
        if (ui != null) Destroy(ui);
        CoachReplayUI coach = GetComponent<CoachReplayUI>();
        if (coach != null) coach.Close();
        Destroy(this);
        return true;
    }

    // ---------------------------------------------------------
    // 재생
    // ---------------------------------------------------------
    IEnumerator Run()
    {
        yield return null; // 모든 PlayerMovement 의 Start 가 끝난 뒤 시작
        FindPlayers();

        while (true)
        {
            if (AppliedTurns >= targetTurn || AtEnd)
            {
                targetTurn = Mathf.Min(targetTurn, AppliedTurns);
                seeking = false;
                IsBusy = false;
                yield return null;
                continue;
            }

            IsBusy = true;
            yield return ApplyTurn(data.turns[AppliedTurns]);
            AppliedTurns++;
            IsBusy = false;
        }
    }

    IEnumerator ApplyTurn(ReplayTurn turn)
    {
        PlayerMovement actor = (turn.player == 1) ? p1 : p2;

        // 사람이 둔 수도, 그 턴이 끝났을 때의 보드 기록에서 결과(어느 칸으로 갔나 / 어디에 벽을 놓았나)를 알 수 있으면
        // 결과를 그대로 둔다. 키를 다시 눌러 재현하면 조작 방식이 바뀐 뒤(벽 출발 위치, 회전 키 등)에는
        // 예전 기록이 다른 수가 되어 버린다. 결과를 알 수 없는 턴(미완료 등)만 키로 재현한다.
        ReplayAIAction result = turn.isAI ? turn.ai : ResultOf(turn);

        if (result != null)
        {
            yield return WaitForBoard();
            SetClocks(turn.p1TimeEnd, turn.p2TimeEnd);
            if (actor == null || !actor.ReplayApplyAI(result)) ReportMismatch(turn.turn);
            if (!turn.isAI) yield return Pace(KeyGap);
        }
        else
        {
            foreach (ReplayKey key in turn.keys)
            {
                // 말이 도착하고 턴 처리가 끝난 뒤에 다음 키를 넣는다
                yield return WaitForBoard();
                SetClocks(key.p1Time, key.p2Time);

                KeyCode code;
                if (!Enum.TryParse(key.key, out code))
                {
                    ReportMismatch(turn.turn);
                    continue;
                }

                if (code == KeyCode.Mouse0) input.FeedClick(key.player, key.cellX, key.cellY);
                else input.Feed(code, key.player);
                for (int frame = 0; frame < 10 && !input.Consumed; frame++) yield return null;

                if (!input.Consumed)
                {
                    // 게임이 이 키를 읽지 않았다 (원래 게임과 상태가 달라짐)
                    input.Clear();
                    ReportMismatch(turn.turn);
                }

                yield return Pace(KeyGap);
            }
        }

        SetClocks(turn.p1TimeEnd, turn.p2TimeEnd);

        // 저장해 둔 보드 상태 요약과 비교 (말의 논리적 위치 기준이라 이동 애니메이션을 기다릴 필요가 없다)
        if (turn.type != ReplayTurn.Incomplete)
        {
            BoardSnapshot now = ReplayRecorder.CaptureBoard(p1, p2);
            if (!now.Matches(turn.board)) ReportMismatch(turn.turn);
        }

        // 턴 경계에서는 항상 말이 멈춰 있도록 한다 (여기서 일시정지/이어하기가 가능)
        yield return WaitSettled();
        yield return Pace(TurnGap);
    }

    // 사람 턴의 결과를 앞 턴과 이 턴의 보드 기록을 비교해 구한다. 알 수 없으면 null.
    ReplayAIAction ResultOf(ReplayTurn turn)
    {
        int index = data.turns.IndexOf(turn);
        if (index < 0 || turn.board == null) return null;
        BoardSnapshot before = index == 0 ? data.initialBoard : data.turns[index - 1].board;
        BoardSnapshot after = turn.board;
        if (before == null) return null;

        if (turn.type == ReplayTurn.WallPlace)
        {
            if (after.walls.Count != before.walls.Count + 1) return null;
            WallInfo wall = after.walls[after.walls.Count - 1];
            // 방향은 벽을 실제로 둘 때(PlayerMovement.ExecuteBoardAction)와 같은 기준. 높이는 놓을 때 바닥에 맞춰진다.
            Quaternion rotation = wall.horizontal ? Quaternion.Euler(90, 90, 0) : Quaternion.Euler(90, 0, 0);
            return new ReplayAIAction
            {
                kind = ReplayAIAction.Wall,
                wallX = wall.x, wallY = 4.9f, wallZ = wall.z,
                rotX = rotation.x, rotY = rotation.y, rotZ = rotation.z, rotW = rotation.w,
                horizontal = wall.horizontal
            };
        }

        if (turn.type == ReplayTurn.PawnMove)
        {
            int x = turn.player == 1 ? after.p1x : after.p2x, y = turn.player == 1 ? after.p1y : after.p2y;
            int oldX = turn.player == 1 ? before.p1x : before.p2x, oldY = turn.player == 1 ? before.p1y : before.p2y;
            if (x == oldX && y == oldY) return null;
            return new ReplayAIAction { kind = ReplayAIAction.Pawn, cellX = x, cellY = y };
        }
        return null;
    }

    // 두 말이 도착할 때까지 기다린 뒤, 한 프레임과 물리 업데이트 한 번을 더 보낸다.
    // 방금 Instantiate 된 벽의 콜라이더가 레이캐스트에 반영되도록 하기 위함.
    IEnumerator WaitForBoard()
    {
        yield return WaitSettled();
        yield return null;
        yield return new WaitForFixedUpdate();
        Physics.SyncTransforms();
    }

    IEnumerator WaitSettled()
    {
        while ((p1 != null && !p1.IsSettled) || (p2 != null && !p2.IsSettled)) yield return null;
    }

    // 보기 좋게 잠깐 쉰다. 빠르게 이동 중에는 쉬지 않는다.
    IEnumerator Pace(float seconds)
    {
        float waited = 0f;
        while (!seeking && waited < seconds)
        {
            waited += Time.deltaTime;
            yield return null;
        }
    }

    // 리플레이 중에는 타이머가 흐르지 않고, 로그에 저장된 남은 시간을 표시한다
    void SetClocks(float p1Time, float p2Time)
    {
        gm.p1Timer = p1Time;
        gm.p2Timer = p2Time;
    }

    void ReportMismatch(int turn)
    {
        Debug.LogWarning("리플레이 불일치: 턴 " + turn);
        if (MismatchTurn != 0) return;
        MismatchTurn = turn;
        Warning = "리플레이 불일치: 턴 " + turn;
    }

    void FindPlayers()
    {
        foreach (PlayerMovement p in FindObjectsOfType<PlayerMovement>())
        {
            if (p.playerNumber == 1) p1 = p;
            else if (p.playerNumber == 2) p2 = p;
        }
    }

    // 턴 이동 중에는 프레임 제한을 풀어 빨리 끝낸다
    void SetUncappedFrameRate(bool uncapped)
    {
        if (uncapped == frameSettingsChanged) return;

        if (uncapped)
        {
            savedVSync = QualitySettings.vSyncCount;
            savedFrameRate = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
        }
        else
        {
            QualitySettings.vSyncCount = savedVSync;
            Application.targetFrameRate = savedFrameRate;
        }
        frameSettingsChanged = uncapped;
    }
}
