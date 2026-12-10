using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuoridorOnline;
using QuoridorServer;

namespace QuoridorTests
{
    // Real time plus whatever the test skips ahead.
    sealed class TestClock : IClock
    {
        readonly Stopwatch watch = Stopwatch.StartNew();
        long offset;
        public long NowMs { get { return 1_000_000 + watch.ElapsedMilliseconds + Interlocked.Read(ref offset); } }
        public void Advance(long ms) { Interlocked.Add(ref offset, ms); }
    }

    // A player as the server sees one: a real WebSocket speaking the game's JSON messages.
    sealed class TestClient : IAsyncDisposable
    {
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly List<NetMessage> inbox = new List<NetMessage>();
        readonly SemaphoreSlim arrived = new SemaphoreSlim(0);
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        public readonly List<string> Raw = new List<string>();
        public string Name = "";
        public string RoomId = "";
        public string Token = "";
        public NetRoom Room;
        Task reader;

        // 실제로 떠 있는 서버를 시험할 때의 주소 (예: ws://100.123.46.106:5300/ws). 비어 있으면 테스트가 띄운 로컬 서버를 쓴다.
        public static string RemoteUrl = "";

        public static async Task<TestClient> Connect(int port, string name)
        {
            TestClient c = new TestClient();
            string url = RemoteUrl.Length > 0 ? RemoteUrl : "ws://localhost:" + port + Net.WebSocketPath;
            await c.socket.ConnectAsync(new Uri(url), CancellationToken.None);
            c.reader = c.ReadLoop();
            await c.Send(new NetMessage(Net.Hello) { name = name });
            c.Name = (await c.Wait(Net.Welcome)).name;
            return c;
        }

        async Task ReadLoop()
        {
            byte[] buffer = new byte[64 * 1024];
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    int length = 0;
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), stop.Token);
                        length += result.Count;
                    }
                    while (!result.EndOfMessage);
                    if (result.MessageType == WebSocketMessageType.Close) break;

                    string text = Encoding.UTF8.GetString(buffer, 0, length);
                    NetMessage msg = JsonSerializer.Deserialize<NetMessage>(text, ServerHost.Json);
                    lock (inbox)
                    {
                        Raw.Add(text);
                        if (msg.type == Net.Joined) { RoomId = msg.roomId; Token = msg.token; }
                        if (msg.type == Net.Room) Room = msg.room;
                        inbox.Add(msg);
                    }
                    arrived.Release();
                }
            }
            catch (Exception) { }
        }

        public Task Send(NetMessage msg)
        {
            // the Unity client sends every field, like JsonUtility does
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg, new JsonSerializerOptions { IncludeFields = true }));
            return socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }

        public Task SendRaw(string text)
        {
            return socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        }

        public Task Act(int action, int ply) { return Send(new NetMessage(Net.Act) { action = action, ply = ply }); }

        // The first message of this type not yet taken (waits for it). Null on timeout.
        public async Task<NetMessage> Wait(string type, int timeoutMs = 3000)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                lock (inbox)
                {
                    for (int i = 0; i < inbox.Count; i++)
                    {
                        if (inbox[i].type != type) continue;
                        NetMessage m = inbox[i];
                        inbox.RemoveAt(i);
                        return m;
                    }
                }
                long left = timeoutMs - sw.ElapsedMilliseconds;
                if (left <= 0) return null;
                await arrived.WaitAsync((int)left);
            }
        }

        // Let the server finish whatever it is sending, then forget everything received so far.
        public async Task Drain(int quietMs = 120)
        {
            await Task.Delay(quietMs);
            lock (inbox) inbox.Clear();
        }

        public int Count(string type)
        {
            lock (inbox) { int n = 0; foreach (NetMessage m in inbox) if (m.type == type) n++; return n; }
        }

        // Drop the connection without a goodbye, like a lost network.
        public void Abort()
        {
            socket.Abort();
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            try { socket.Abort(); } catch (Exception) { }
            if (reader != null) { try { await reader; } catch (Exception) { } }
            socket.Dispose();
        }
    }
}
