using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuoridorOnline;
using UnityEngine;
using UnityEngine.SceneManagement;

// 온라인 서버와의 연결. 씬이 바뀌어도 유지된다 (메인 메뉴의 로비 ↔ 게임 씬).
//  - 통신은 별도 스레드에서 하고, 받은 메시지는 Update 에서 메인 스레드로 넘긴다.
//  - 방에 들어가 있는 동안 연결이 끊기면 자동으로 다시 연결해 같은 자리로 돌아간다.
public class OnlineClient : MonoBehaviour
{
    public enum State { Offline, Connecting, Online }

    private const string PrefUrl = "Online.ServerUrl";
    private const string PrefName = "Online.Nickname";
    private const string PrefRoom = "Online.RoomId";
    private const string PrefToken = "Online.Token";
    private const float PingInterval = 15f;
    private const float RetryInterval = 2f;
    private const int MaxChatLines = 40;

    // 대전이 시작되면 여는 게임 씬 (로비가 메인 메뉴의 설정값으로 바꿔 둔다)
    public static string GameSceneName = "SampleScene";

    private static OnlineClient instance;

    public static OnlineClient Instance
    {
        get
        {
            if (instance == null)
            {
                GameObject go = new GameObject("Online client");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<OnlineClient>();
            }
            return instance;
        }
    }

    public static bool Exists { get { return instance != null; } }

    // ---- 상태 (메인 스레드에서만 읽고 쓴다) ----
    public State Status { get; private set; }
    public string LastError { get; private set; } = "";
    public string Nickname { get; private set; } = "";
    public List<NetRoomSummary> Rooms { get; private set; } = new List<NetRoomSummary>();
    public NetRoom Room { get; private set; }          // 방에 들어가 있지 않으면 null
    public NetMatch Match { get; private set; }        // 가장 최근에 받은 판 상태
    public readonly List<string> ChatLog = new List<string>();
    public bool Reconnecting { get; private set; }     // 방에 있다가 끊겨서 다시 붙는 중

    // 받은 메시지 (상태 갱신이 끝난 뒤 호출된다)
    public event Action<NetMessage> Received;

    public static string SavedUrl
    {
        get { return PlayerPrefs.GetString(PrefUrl, "localhost:" + Net.DefaultPort); }
    }

    public static string SavedNickname
    {
        get { return PlayerPrefs.GetString(PrefName, ""); }
    }

    private string url = "";
    private string roomId = "";
    private string token = "";
    private bool wantOnline;         // 사용자가 접속을 원한다 (끊기면 다시 시도)
    private float retryTimer;
    private float pingTimer;
    private int generation;          // 연결을 새로 만들 때마다 증가. 예전 연결의 메시지를 걸러낸다

    private ClientWebSocket socket;
    private CancellationTokenSource cancel;
    private readonly ConcurrentQueue<Incoming> incoming = new ConcurrentQueue<Incoming>();
    private ConcurrentQueue<string> outgoing = new ConcurrentQueue<string>();
    private SemaphoreSlim outgoingSignal = new SemaphoreSlim(0);

    private struct Incoming
    {
        public int generation;
        public string text;      // 메시지 JSON. null 이면 연결 상태 알림
        public bool opened;
        public string error;
    }

    public bool InRoom { get { return Room != null; } }

    public NetMember Me
    {
        get
        {
            if (Room == null) return null;
            foreach (NetMember m in Room.members) if (m.id == Room.you) return m;
            return null;
        }
    }

    public bool IsHost { get { NetMember me = Me; return me != null && me.host; } }

    // ---------------------------------------------------------
    // 접속
    // ---------------------------------------------------------

    // 사용자가 적은 주소를 웹소켓 주소로 바꾼다.
    //  "192.168.0.5" → ws://192.168.0.5:5300/ws,  "https://abc.trycloudflare.com" → wss://abc.trycloudflare.com/ws
    public static string NormalizeUrl(string input)
    {
        string s = (input ?? "").Trim();
        if (s.Length == 0) s = "localhost";

        string scheme = "ws://";
        bool hasScheme = s.Contains("://");
        if (s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) { scheme = "wss://"; s = s.Substring(6); }
        else if (s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(5); }
        else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { scheme = "wss://"; s = s.Substring(8); }
        else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(7); }

        string path = "";
        int slash = s.IndexOf('/');
        if (slash >= 0) { path = s.Substring(slash); s = s.Substring(0, slash); }
        if (path.Length <= 1) path = Net.WebSocketPath;

        // 포트를 적지 않았으면: 내 PC·공유기 안 주소(localhost, 192.168.x.x)는 기본 포트를 붙이고,
        // 도메인 이름(터널 주소 등)은 보안 연결(wss)로 본다
        if (s.IndexOf(':') < 0)
        {
            bool domain = false;
            if (!hasScheme && s.IndexOf('.') >= 0)
                foreach (char ch in s) if (char.IsLetter(ch)) { domain = true; break; }

            if (domain) scheme = "wss://";
            else if (scheme == "ws://") s += ":" + Net.DefaultPort;
        }
        return scheme + s + path;
    }

    public void Connect(string serverUrl, string nickname)
    {
        PlayerPrefs.SetString(PrefUrl, (serverUrl ?? "").Trim());
        PlayerPrefs.SetString(PrefName, (nickname ?? "").Trim());
        PlayerPrefs.Save();

        url = NormalizeUrl(serverUrl);
        Nickname = (nickname ?? "").Trim();
        LastError = "";
        wantOnline = true;

        // 지난번에 들어가 있던 방이 있으면 돌아가 본다 (게임 도중 프로그램이 꺼졌을 때)
        roomId = PlayerPrefs.GetString(PrefRoom, "");
        token = PlayerPrefs.GetString(PrefToken, "");

        Open();
    }

    public void Disconnect()
    {
        wantOnline = false;
        Reconnecting = false;
        CloseSocket();
        Status = State.Offline;
        Room = null;
        Match = null;
        Rooms.Clear();
        ChatLog.Clear();
    }

    void Open()
    {
        CloseSocket();
        Status = State.Connecting;
        int gen = ++generation;

        ClientWebSocket ws = new ClientWebSocket();
        CancellationTokenSource cts = new CancellationTokenSource();
        ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        SemaphoreSlim signal = new SemaphoreSlim(0);
        socket = ws;
        cancel = cts;
        outgoing = queue;
        outgoingSignal = signal;
        string target = url;

        Task.Run(() => Run(ws, cts.Token, target, gen, queue, signal));
    }

    void CloseSocket()
    {
        generation++;
        if (cancel != null)
        {
            try { cancel.Cancel(); } catch (Exception) { }
            cancel = null;
        }
        if (socket != null)
        {
            try { socket.Abort(); } catch (Exception) { }
            socket = null;
        }
    }

    // ---- 통신 스레드 ----
    async Task Run(ClientWebSocket ws, CancellationToken ct, string target, int gen, ConcurrentQueue<string> queue, SemaphoreSlim signal)
    {
        try
        {
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(8000);
                await ws.ConnectAsync(new Uri(target), timeout.Token).ConfigureAwait(false);
            }
            incoming.Enqueue(new Incoming { generation = gen, opened = true });

            Task sender = SendLoop(ws, ct, queue, signal);

            byte[] buffer = new byte[64 * 1024];
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                int length = 0;
                WebSocketReceiveResult result;
                do
                {
                    if (length >= buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), ct).ConfigureAwait(false);
                    length += result.Count;
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close) break;
                if (result.MessageType != WebSocketMessageType.Text) continue;
                incoming.Enqueue(new Incoming { generation = gen, text = Encoding.UTF8.GetString(buffer, 0, length) });
            }
            incoming.Enqueue(new Incoming { generation = gen, error = "서버와의 연결이 끊겼습니다." });
        }
        catch (Exception e)
        {
            if (!ct.IsCancellationRequested)
                incoming.Enqueue(new Incoming { generation = gen, error = "서버에 연결하지 못했습니다. (" + Short(e) + ")" });
        }
        finally
        {
            try { ws.Dispose(); } catch (Exception) { }
        }
    }

    static async Task SendLoop(ClientWebSocket ws, CancellationToken ct, ConcurrentQueue<string> queue, SemaphoreSlim signal)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await signal.WaitAsync(ct).ConfigureAwait(false);
                string text;
                while (queue.TryDequeue(out text))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(text);
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception) { }
    }

    static string Short(Exception e)
    {
        Exception inner = e;
        while (inner.InnerException != null) inner = inner.InnerException;
        string s = inner.Message ?? inner.GetType().Name;
        return s.Length > 80 ? s.Substring(0, 80) : s;
    }

    // ---------------------------------------------------------
    // 보내기
    // ---------------------------------------------------------
    public void Send(NetMessage msg)
    {
        if (Status != State.Online || msg == null) return;
        outgoing.Enqueue(JsonUtility.ToJson(msg));
        outgoingSignal.Release();
    }

    public void Send(string type)
    {
        Send(new NetMessage(type));
    }

    public void CreateRoom(string title, string password, NetRoomSettings settings)
    {
        Send(new NetMessage(Net.Create) { title = title ?? "", password = password ?? "", settings = settings });
    }

    public void JoinRoom(string id, string password, bool spectate)
    {
        Send(new NetMessage(Net.Join) { roomId = id ?? "", password = password ?? "", spectate = spectate });
    }

    public void LeaveRoom()
    {
        Send(Net.Leave);
        ForgetRoom();
    }

    public void SendChat(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Send(new NetMessage(Net.Chat) { text = text });
    }

    public void SendAction(int action, int ply)
    {
        Send(new NetMessage(Net.Act) { action = action, ply = ply });
    }

    void ForgetRoom()
    {
        Room = null;
        Match = null;
        roomId = "";
        token = "";
        Reconnecting = false;
        ChatLog.Clear();
        PlayerPrefs.DeleteKey(PrefRoom);
        PlayerPrefs.DeleteKey(PrefToken);
        PlayerPrefs.Save();
    }

    // ---------------------------------------------------------
    // 받기 (메인 스레드)
    // ---------------------------------------------------------
    void Update()
    {
        Incoming item;
        while (incoming.TryDequeue(out item))
        {
            if (item.generation != generation) continue; // 이미 닫은 연결에서 온 것

            if (item.opened) OnOpened();
            else if (item.error != null) OnClosed(item.error);
            else OnText(item.text);
        }

        if (Status == State.Online)
        {
            pingTimer += Time.unscaledDeltaTime;
            if (pingTimer >= PingInterval)
            {
                pingTimer = 0f;
                Send(Net.Ping);
            }
        }
        else if (Status == State.Offline && wantOnline && Reconnecting)
        {
            retryTimer += Time.unscaledDeltaTime;
            if (retryTimer >= RetryInterval)
            {
                retryTimer = 0f;
                Open();
            }
        }
    }

    void OnOpened()
    {
        Status = State.Online;
        LastError = "";
        pingTimer = 0f;

        Send(new NetMessage(Net.Hello) { name = Nickname });
        if (roomId.Length > 0 && token.Length > 0) Send(new NetMessage(Net.Resume) { roomId = roomId, token = token });
        Send(Net.Rooms);
    }

    void OnClosed(string error)
    {
        CloseSocket();
        Status = State.Offline;
        LastError = error;

        // 방에 들어가 있었다면 자리는 서버가 잠시 지켜 준다: 계속 다시 붙어 본다
        Reconnecting = wantOnline && roomId.Length > 0 && token.Length > 0;
        retryTimer = 0f;
        if (!Reconnecting) wantOnline = false;

        Raise(new NetMessage("offline") { message = error });
    }

    void OnText(string text)
    {
        NetMessage msg;
        try { msg = JsonUtility.FromJson<NetMessage>(text); }
        catch (Exception e)
        {
            Debug.LogWarning("[온라인] 메시지를 해석하지 못했습니다: " + e.Message);
            return;
        }
        if (msg == null || string.IsNullOrEmpty(msg.type)) return;

        switch (msg.type)
        {
            case Net.Welcome:
                Nickname = msg.name;
                break;

            case Net.RoomList:
                Rooms = msg.rooms ?? new List<NetRoomSummary>();
                break;

            case Net.Joined:
                roomId = msg.roomId;
                token = msg.token;
                Reconnecting = false;
                PlayerPrefs.SetString(PrefRoom, roomId);
                PlayerPrefs.SetString(PrefToken, token);
                PlayerPrefs.Save();
                break;

            case Net.Room:
                Room = msg.room;
                break;

            case Net.Left:
                ForgetRoom();
                if (!string.IsNullOrEmpty(msg.message)) LastError = msg.message;
                break;

            case Net.MatchStart:
            case Net.MatchState:
                Match = msg.match;
                break;

            case Net.GameOver:
                if (Match != null)
                {
                    Match.finished = true;
                    Match.winnerSeat = msg.winnerSeat;
                    Match.reason = msg.reason;
                }
                break;

            case Net.Chat:
                ChatLog.Add(msg.name + ": " + msg.text);
                if (ChatLog.Count > MaxChatLines) ChatLog.RemoveAt(0);
                break;

            case Net.Error:
                LastError = msg.message;
                break;
        }

        Raise(msg);

        if (msg.type == Net.MatchStart || msg.type == Net.MatchState) EnterMatchIfNeeded(msg.match, msg.type == Net.MatchStart);
    }

    // 방장이 시작했거나(재대결 포함) 진행 중인 판에 다시 들어왔으면 게임 씬을 연다.
    // 이미 그 판의 게임 씬에 있으면 OnlineMatch 가 이어서 처리한다.
    void EnterMatchIfNeeded(NetMatch match, bool started)
    {
        if (match == null || string.IsNullOrEmpty(match.matchId)) return;
        if (!started && match.finished) return;
        // 이미 그 판에 들어가 있거나 씬을 여는 중
        if (OnlineSession.InMatch && OnlineSession.Match != null && OnlineSession.Match.matchId == match.matchId) return;

        ReplayRecorder.SaveAndClose();
        ReplaySession.End();
        OnlineSession.Begin(match);
        Time.timeScale = 1f;
        SceneManager.LoadScene(GameSceneName);
    }

    void Raise(NetMessage msg)
    {
        Action<NetMessage> handler = Received;
        if (handler == null) return;
        try { handler(msg); }
        catch (Exception e) { Debug.LogException(e); }
    }

    public void ClearError()
    {
        LastError = "";
    }

    void OnDestroy()
    {
        CloseSocket();
        if (instance == this) instance = null;
    }

    void OnApplicationQuit()
    {
        CloseSocket();
    }
}
