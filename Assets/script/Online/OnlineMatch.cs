using System.Collections.Generic;
using QuoridorAI;
using QuoridorOnline;
using UnityEngine;

// 온라인 대전 한 판을 게임 씬에서 진행한다. GameManager 가 온라인 모드일 때 자동으로 붙인다.
//
//  - 내 수: 평소처럼 키/클릭으로 두면, 보드가 바뀐 것을 보고 행동 번호를 구해 서버로 보낸다.
//  - 상대의 수: 서버에서 받은 행동 번호를 PlayerMovement.ApplyNetworkAction 으로 둔다
//    (AI 가 수를 둘 때와 같은 호출이라 규칙 검사와 연출이 그대로 적용된다).
//  - 시계와 승패는 서버가 정한다. 다시 연결되면 서버의 수 목록과 맞춰 빠진 수를 이어서 둔다.
public class OnlineMatch : MonoBehaviour
{
    public static OnlineMatch Instance { get; private set; }

    // 채팅 입력 중에는 말이 움직이지 않도록 입력을 막는다
    public static bool ChatOpen { get { return Instance != null && Instance.chatOpen; } }

    private const float CatchUpTimeScale = 8f; // 밀린 수가 많을 때(재접속·관전 입장) 빠르게 따라잡는다

    private OnlineClient client;
    private GameManager gm;
    private PlayerMovement p1, p2;

    private NetMatch match;
    private int localSeat;

    private QuoridorBoard mirror;                 // 지금까지 둔 수를 그대로 따라간 보드 (씬과 항상 같아야 한다)
    private readonly List<int> history = new List<int>();
    private readonly Dictionary<int, int> pending = new Dictionary<int, int>(); // 받았지만 아직 두지 않은 수 (ply → 행동)
    private int turnSeat;
    private int lastCommitFrame = -1;
    private float lastCommitFixedTime = -1f;

    private NetMessage pendingOver;
    private float overWaited;
    private int resentPly = -1;
    private bool finished;
    private string fatal = "";

    private bool chatOpen;
    private string chatInput = "";
    private float chatShownUntil;
    private int chatSeen;

    public string MatchId { get { return match != null ? match.matchId : ""; } }
    public bool IsSpectator { get { return localSeat < 0; } }
    public bool CanResign { get { return !IsSpectator && !finished && fatal.Length == 0 && !gm.IsGameEnded; } }

    void Awake()
    {
        Instance = this;
        gm = GetComponent<GameManager>();
        match = OnlineSession.Match;
        localSeat = OnlineSession.LocalSeat;
        turnSeat = match.firstSeat;
        mirror = new QuoridorBoard();

        GameInput.UseOnline(OnlineSession.LocalPlayer);

        client = OnlineClient.Instance;
        client.Received += OnMessage;
        chatSeen = client.ChatLog.Count;

        for (int i = 0; i < match.actions.Count; i++) pending[i] = match.actions[i];
    }

    void Start()
    {
        foreach (PlayerMovement p in FindObjectsOfType<PlayerMovement>())
        {
            if (p.playerNumber == 1) p1 = p;
            else if (p.playerNumber == 2) p2 = p;
        }
        if (p1 == null || p2 == null)
        {
            Fail("게임 씬에서 말을 찾지 못했습니다.");
            return;
        }
        if (p1.CellX != mirror.pawnX[0] || p1.CellY != mirror.pawnY[0] || p2.CellX != mirror.pawnX[1] || p2.CellY != mirror.pawnY[1])
        {
            Fail("이 씬의 시작 배치가 온라인 규칙과 다릅니다.");
            return;
        }

        SetClocks(match.p1Ms, match.p2Ms);

        // 씬을 여는 사이에 온 수를 놓치지 않도록 지금 판을 한 번 더 받는다
        client.Send(Net.Sync);
    }

    void OnDestroy()
    {
        if (client != null) client.Received -= OnMessage;
        if (Instance == this) Instance = null;
        Time.timeScale = 1f;
    }

    // 방을 나가고 온라인 대전 상태를 끝낸다 (대전 중이면 서버가 상대의 승리로 처리한다)
    public static void LeaveRoomAndSession()
    {
        if (OnlineClient.Exists) OnlineClient.Instance.LeaveRoom();
        OnlineSession.End();
    }

    public void Resign()
    {
        if (CanResign) client.Send(Net.Resign);
    }

    // ---------------------------------------------------------
    // 서버 메시지
    // ---------------------------------------------------------
    void OnMessage(NetMessage msg)
    {
        switch (msg.type)
        {
            case Net.Move:
                pending[msg.ply] = msg.action;
                SetClocks(msg.p1Ms, msg.p2Ms);
                break;

            case Net.MatchStart:
            case Net.MatchState:
                if (msg.match.matchId == match.matchId) Reconcile(msg.match);
                break;

            case Net.GameOver:
                pendingOver = msg;
                break;

            case Net.Left:
                if (!finished && !gm.IsGameEnded) Fail(string.IsNullOrEmpty(msg.message) ? "방에서 나왔습니다." : msg.message);
                break;

            case Net.Chat:
                chatShownUntil = Time.unscaledTime + 8f;
                break;
        }
    }

    // 서버가 가진 수 목록과 내가 둔 수를 맞춘다
    void Reconcile(NetMatch server)
    {
        int common = Mathf.Min(history.Count, server.actions.Count);
        for (int i = 0; i < common; i++)
        {
            if (history[i] != server.actions[i])
            {
                Fail("서버의 판과 내 화면의 판이 달라졌습니다.");
                return;
            }
        }

        for (int i = history.Count; i < server.actions.Count; i++) pending[i] = server.actions[i];

        // 내가 둔 수가 서버에 닿지 못했으면(끊긴 순간에 둔 수) 다시 보낸다
        if (server.actions.Count < history.Count && !server.finished)
        {
            int ply = server.actions.Count;
            if (resentPly == ply)
            {
                // 다시 보낸 수도 받아들여지지 않았다: 내 화면만 앞서 나간 상태라 이어갈 수 없다
                Fail("서버가 내 수를 받아들이지 않았습니다.");
                return;
            }
            resentPly = ply;
            client.SendAction(history[ply], ply);
        }

        SetClocks(server.p1Ms, server.p2Ms);

        if (server.finished && pendingOver == null)
        {
            pendingOver = new NetMessage(Net.GameOver)
            {
                winnerSeat = server.winnerSeat,
                reason = server.reason,
                ply = server.actions.Count,
                p1Ms = server.p1Ms,
                p2Ms = server.p2Ms
            };
        }
    }

    void SetClocks(int p1Ms, int p2Ms)
    {
        gm.p1Timer = p1Ms / 1000f;
        gm.p2Timer = p2Ms / 1000f;
    }

    void Fail(string message)
    {
        if (fatal.Length > 0) return;
        fatal = message;
        gm.inputBlocked = true;
        Debug.LogWarning("[온라인] " + message);
    }

    // ---------------------------------------------------------
    // 진행
    // ---------------------------------------------------------
    void Update()
    {
        if (fatal.Length > 0 || p1 == null || p2 == null) return;

        DetectLocalMove();
        ApplyNextRemote();
        FinishIfOver();

        // 밀린 수가 많으면 빠르게 따라잡는다
        if (!gm.IsGameEnded) Time.timeScale = pending.Count > 2 ? CatchUpTimeScale : 1f;
    }

    int SceneWallCount()
    {
        return QuoridorWallRegistry.GetWalls().Count;
    }

    int MirrorWallCount()
    {
        return QuoridorBoard.MaxWalls * 2 - mirror.wallsLeft[0] - mirror.wallsLeft[1];
    }

    bool SceneMatchesMirror()
    {
        return p1.CellX == mirror.pawnX[0] && p1.CellY == mirror.pawnY[0] &&
               p2.CellX == mirror.pawnX[1] && p2.CellY == mirror.pawnY[1] &&
               SceneWallCount() == MirrorWallCount();
    }

    // 내가 방금 수를 뒀으면(씬의 보드가 바뀌었으면) 행동 번호를 구해 서버로 보낸다
    void DetectLocalMove()
    {
        if (SceneMatchesMirror()) return;

        if (turnSeat != localSeat)
        {
            Fail("내 차례가 아닌데 보드가 바뀌었습니다.");
            return;
        }

        int action = DeriveSceneAction(turnSeat);
        if (action < 0 || !Commit(turnSeat, action)) return;
        client.SendAction(action, history.Count - 1);
    }

    // 씬과 mirror 의 차이에서 방금 둔 수를 읽는다
    int DeriveSceneAction(int seat)
    {
        if (SceneWallCount() > MirrorWallCount())
        {
            foreach (Transform wall in QuoridorWallRegistry.GetWalls())
            {
                bool horizontal = ReplayRecorder.IsHorizontal(wall.rotation);
                int wx = QuoridorBoard.WorldToWallIndex(wall.position.x);
                int wy = QuoridorBoard.WorldToWallIndex(wall.position.z);
                if (wx < 0 || wx >= QuoridorBoard.WallGrid || wy < 0 || wy >= QuoridorBoard.WallGrid) continue;
                bool known = horizontal ? mirror.hWall[wx, wy] : mirror.vWall[wx, wy];
                if (!known) return QuoridorBoard.EncodeWall(horizontal, wx, wy);
            }
            Fail("방금 놓은 벽의 위치를 읽지 못했습니다.");
            return -1;
        }

        PlayerMovement pawn = seat == 0 ? p1 : p2;
        List<QuoridorBoard.PawnMove> moves = new List<QuoridorBoard.PawnMove>();
        mirror.GetPawnMoves(seat, moves);
        foreach (QuoridorBoard.PawnMove m in moves)
            if (m.x == pawn.CellX && m.y == pawn.CellY) return m.action;

        Fail("방금 둔 수를 읽지 못했습니다.");
        return -1;
    }

    bool Commit(int seat, int action)
    {
        if (!mirror.Apply(seat, action))
        {
            Fail("규칙에 맞지 않는 수가 놓였습니다.");
            return false;
        }
        history.Add(action);
        turnSeat = 1 - seat;
        lastCommitFrame = Time.frameCount;
        lastCommitFixedTime = Time.fixedTime;
        return true;
    }

    // 말이 멈춰 있고, 방금 놓인 벽의 충돌체가 물리에 반영된 뒤에만 다음 수를 둔다
    bool BoardReady()
    {
        if (!p1.IsSettled || !p2.IsSettled) return false;
        return Time.frameCount > lastCommitFrame && Time.fixedTime > lastCommitFixedTime;
    }

    void ApplyNextRemote()
    {
        // 이미 둔 수의 확인 응답(내 수가 되돌아온 것)은 내용만 확인하고 지운다
        if (pending.Count > 0)
        {
            List<int> echoed = null;
            foreach (KeyValuePair<int, int> p in pending)
            {
                if (p.Key >= history.Count) continue;
                if (history[p.Key] != p.Value)
                {
                    Fail("서버의 판과 내 화면의 판이 달라졌습니다.");
                    return;
                }
                if (echoed == null) echoed = new List<int>();
                echoed.Add(p.Key);
            }
            if (echoed != null) foreach (int ply in echoed) pending.Remove(ply);
        }

        int action;
        if (!pending.TryGetValue(history.Count, out action)) return;
        if (gm.IsGameEnded || !BoardReady()) return;

        Physics.SyncTransforms();
        int seat = turnSeat;
        PlayerMovement actor = seat == 0 ? p1 : p2;

        bool turnMatches = (gm.currentTurn == GameManager.TurnState.Player1) == (seat == 0);
        if (!turnMatches || !actor.ApplyNetworkAction(action))
        {
            Fail("받은 수를 둘 수 없습니다. (서버와 판이 달라졌습니다)");
            return;
        }

        pending.Remove(history.Count);
        Commit(seat, action);
    }

    // 서버가 알린 결과로 게임을 끝낸다 (그 전에 받은 수는 모두 둔 뒤에)
    void FinishIfOver()
    {
        if (pendingOver == null || finished) return;
        if (history.Count < pendingOver.ply && !gm.IsGameEnded)
        {
            // 아직 둘 수가 남았다. 오래 걸리면 놓친 수가 있는 것이니 판을 다시 받는다
            overWaited += Time.unscaledDeltaTime;
            if (overWaited > 3f)
            {
                overWaited = 0f;
                client.Send(Net.Sync);
            }
            return;
        }

        finished = true;
        SetClocks(pendingOver.p1Ms, pendingOver.p2Ms);
        if (!gm.IsGameEnded) gm.EndGame("Player " + (pendingOver.winnerSeat + 1), pendingOver.reason);
        Time.timeScale = 1f;
    }

    // ---------------------------------------------------------
    // 화면: 대전 정보, 연결 상태, 채팅
    // ---------------------------------------------------------
    bool OpponentDisconnected()
    {
        NetRoom room = client.Room;
        if (room == null || IsSpectator) return false;
        foreach (NetMember m in room.members) if (m.seat == 1 - localSeat && !m.connected) return true;
        return false;
    }

    void OnGUI()
    {
        Matrix4x4 old;
        float vw = QuoridorGUI.Begin(out old);
        GUI.depth = -5;

        // 위쪽 가운데: 누구와 두고 있는지, 지금 상태
        string title = match.p1Name + "  vs  " + match.p2Name;
        string status;
        Color statusColor = QuoridorGUI.TextColor;

        if (fatal.Length > 0) { status = fatal; statusColor = QuoridorGUI.WarnColor; }
        else if (client.Status != OnlineClient.State.Online)
        {
            status = client.Reconnecting ? "서버와 연결이 끊겼습니다. 다시 연결하는 중..." : "서버와 연결이 끊겼습니다.";
            statusColor = QuoridorGUI.WarnColor;
        }
        else if (gm.IsGameEnded) status = "";
        else if (OpponentDisconnected())
        {
            status = "상대의 연결이 끊겼습니다. " + Net.ReconnectGraceSeconds + "초 안에 돌아오지 않으면 승리합니다.";
            statusColor = QuoridorGUI.WarnColor;
        }
        else if (pending.Count > 2) status = "지금까지의 수를 따라가는 중...";
        else if (IsSpectator) status = "관전 중";
        else
        {
            bool mine = turnSeat == localSeat;
            status = mine ? "내 차례입니다" : "상대의 차례입니다";
            if (mine) statusColor = QuoridorGUI.GoodColor;
        }
        if (match.allowHints && !IsSpectator && !gm.IsGameEnded && fatal.Length == 0) title += "   (AI 추천 허용)";

        QuoridorGUI.Label(new Rect(vw / 2f - 400f, 78f, 800f, 30f), title, QuoridorGUI.Text, Color.white, TextAnchor.UpperCenter);
        QuoridorGUI.Label(new Rect(vw / 2f - 500f, 106f, 1000f, 30f), status, QuoridorGUI.Text, statusColor, TextAnchor.UpperCenter);

        if (fatal.Length > 0 && !gm.IsGameEnded)
        {
            Rect r = new Rect(vw / 2f - 300f, 440f, 600f, 200f);
            QuoridorGUI.Fill(r, QuoridorGUI.PanelColor);
            QuoridorGUI.Label(new Rect(r.x + 20f, r.y + 24f, r.width - 40f, 80f), fatal, QuoridorGUI.Text, QuoridorGUI.WarnColor, TextAnchor.UpperCenter);
            if (GUI.Button(new Rect(r.x + 150f, r.y + 120f, 300f, 56f), "메인 화면으로", QuoridorGUI.Button)) gm.GoToMainMenu();
        }

        DrawChat(vw);
        QuoridorGUI.End(old);
    }

    void DrawChat(float vw)
    {
        // Enter: 입력창 열기 / 보내기 (빈 채로 Enter 면 닫기)
        Event e = Event.current;
        if (chatOpen && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            chatOpen = false;
            chatInput = "";
            GUI.FocusControl(null);
            e.Use();
        }
        bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
        if (enter && fatal.Length == 0)
        {
            if (chatOpen)
            {
                client.SendChat(chatInput);
                chatInput = "";
                chatOpen = false;
                GUI.FocusControl(null);
            }
            else if (!gm.inputBlocked || gm.IsGameEnded)
            {
                chatOpen = true;
            }
            e.Use();
        }

        List<string> log = client.ChatLog;
        if (log.Count != chatSeen)
        {
            chatSeen = log.Count;
            chatShownUntil = Time.unscaledTime + 8f;
        }

        float x = 30f, w = 520f;
        float bottom = QuoridorGUI.RefHeight - 150f;

        if (chatOpen || Time.unscaledTime < chatShownUntil)
        {
            int lines = Mathf.Min(chatOpen ? 6 : 3, log.Count);
            float y = bottom - lines * 28f;
            if (lines > 0) QuoridorGUI.Fill(new Rect(x - 8f, y - 6f, w + 16f, lines * 28f + 12f), new Color(0f, 0f, 0f, 0.45f));
            for (int i = log.Count - lines; i < log.Count; i++)
            {
                QuoridorGUI.Label(new Rect(x, y, w, 28f), log[i], QuoridorGUI.Small, Color.white);
                y += 28f;
            }
        }

        if (chatOpen)
        {
            GUI.SetNextControlName("OnlineChat");
            chatInput = GUI.TextField(new Rect(x - 8f, bottom + 10f, w + 16f, 44f), chatInput, Net.MaxChatLength, QuoridorGUI.Field);
            GUI.FocusControl("OnlineChat");
        }
        else if (!gm.IsGameEnded || client.InRoom)
        {
            QuoridorGUI.Label(new Rect(x, bottom + 18f, w, 26f), "Enter: 채팅", QuoridorGUI.Small, QuoridorGUI.MutedColor);
        }
    }
}
