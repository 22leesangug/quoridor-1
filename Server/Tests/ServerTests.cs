using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using QuoridorAI;
using QuoridorOnline;
using QuoridorServer;

namespace QuoridorTests
{
    // The real server on a spare port, with real WebSocket clients.
    static class ServerTests
    {
        public static async Task Run(TestLog log)
        {
            TestClock clock = new TestClock();
            Hub hub = new Hub(clock);
            await using ServerHost host = await ServerHost.StartAsync(0, hub, log: false);
            int port = host.Port;

            await Lobby(log, port);
            await FullGame(log, port);
            await Validation(log, port);
            await ResignAndRematch(log, port);
            await Timeout(log, port, clock, hub);
            await Reconnect(log, port);
            await GraceExpiry(log, port, clock, hub);
            await PasswordRoom(log, port, clock);
            await Spectators(log, port);
            await LeaveKickChat(log, port);
            await BadInput(log, port, hub);

            await Task.Delay(200);
            hub.Tick();
            log.Check("server: no rooms left behind", hub.RoomCount == 0, "rooms " + hub.RoomCount);
        }

        static NetMessage Create(string title, string password = "", int first = 1, int minutes = 5, bool spectators = true)
        {
            return new NetMessage(Net.Create)
            {
                title = title,
                password = password,
                settings = new NetRoomSettings { firstPlayer = first, timeMinutes = minutes, allowSpectators = spectators }
            };
        }

        // Host creates, guest joins, host starts. Returns after both have the match.
        // 떠 있는 서버를 상대로: 시계나 서버 내부에 손대지 않는 시험만 돌린다
        public static async Task RunRemote(TestLog log)
        {
            await Lobby(log, 0);
            await FullGame(log, 0);
            await ResignAndRematch(log, 0);
            await Reconnect(log, 0);
            await Spectators(log, 0);
            await LeaveKickChat(log, 0);
        }

        static async Task<(TestClient a, TestClient b, NetMatch ma, NetMatch mb)> StartMatch(int port, string title, int first = 1, int minutes = 5)
        {
            TestClient a = await TestClient.Connect(port, "방장");
            TestClient b = await TestClient.Connect(port, "참가자");
            await a.Send(Create(title, "", first, minutes));
            await a.Wait(Net.Joined);
            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId });
            await b.Wait(Net.Joined);
            await a.Send(new NetMessage(Net.Start));
            NetMatch ma = (await a.Wait(Net.MatchStart)).match;
            NetMatch mb = (await b.Wait(Net.MatchStart)).match;
            return (a, b, ma, mb);
        }

        static async Task Lobby(TestLog log, int port)
        {
            await using TestClient a = await TestClient.Connect(port, "  방장\u0007  ");
            await using TestClient b = await TestClient.Connect(port, "");
            log.Check("lobby: nickname is cleaned", a.Name == "방장", "'" + a.Name + "'");
            log.Check("lobby: empty nickname gets a guest name", b.Name.StartsWith("손님"), b.Name);

            await b.Send(new NetMessage(Net.Rooms));
            NetMessage empty = await b.Wait(Net.RoomList);
            log.Check("lobby: room list starts empty", empty != null && empty.rooms.Count == 0);

            await a.Send(Create("  첫 방  "));
            NetMessage joined = await a.Wait(Net.Joined);
            NetMessage list = await b.Wait(Net.RoomList);
            log.Check("lobby: created room appears in the list",
                list != null && list.rooms.Count == 1 && list.rooms[0].title == "첫 방" && list.rooms[0].players == 1 && !list.rooms[0].locked && list.rooms[0].host == "방장",
                list == null ? "no list" : JsonText(list));
            log.Check("lobby: room code is 4 characters", joined != null && joined.roomId.Length == 4 && joined.token.Length == 32, joined == null ? "" : joined.roomId);

            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId.ToLowerInvariant() });
            await b.Wait(Net.Joined);
            NetMessage room = await b.Wait(Net.Room);
            bool seats = room != null && room.room.members.Count == 2 && room.room.members[0].seat == 0 && room.room.members[0].host && room.room.members[1].seat == 1;
            log.Check("lobby: guest takes seat 2, creator is host", seats && room.room.you == room.room.members[1].id);

            bool leaked = false;
            foreach (string raw in b.Raw) if (raw.Contains(a.Token)) leaked = true;
            log.Check("lobby: another member's reconnect token is never sent", !leaked && a.Token.Length > 0);

            await b.Send(new NetMessage(Net.Start));
            NetMessage error = await b.Wait(Net.Error);
            log.Check("lobby: only the host can start", error != null && error.message.Contains("방장"), error == null ? "" : error.message);

            await a.Send(new NetMessage(Net.Settings) { settings = new NetRoomSettings { timeMinutes = 999, firstPlayer = 7, allowHints = true } });
            await a.Drain();
            log.Check("lobby: settings are clamped and shared", b.Room.settings.timeMinutes == 60 && b.Room.settings.firstPlayer == 0 && b.Room.settings.allowHints);

            await a.Send(new NetMessage(Net.Leave));
            await b.Send(new NetMessage(Net.Leave));
            await a.Wait(Net.Left);
            await b.Wait(Net.Left);
        }

        // Both sides walk straight to their goal lines (with one jump when they meet).
        static async Task FullGame(TestLog log, int port)
        {
            var (a, b, ma, mb) = await StartMatch(port, "한 판");
            await using TestClient _a = a;
            await using TestClient _b = b;

            log.Check("game: both get their own seat", ma.yourSeat == 0 && mb.yourSeat == 1 && ma.p1Name == "방장" && ma.p2Name == "참가자");
            log.Check("game: host moves first when the room says so", ma.firstSeat == 0 && ma.turnSeat == 0 && ma.timeSeconds == 300 && ma.p1Ms > 299000 && ma.p1Ms <= 300000 && ma.p2Ms == 300000);

            QuoridorBoard board = new QuoridorBoard();
            TestClient[] players = { a, b };
            int seat = 0, ply = 0;
            bool mirrored = true;
            NetMessage over = null;

            while (board.Winner() < 0 && ply < 60)
            {
                int action = board.GetGreedyPawnAction(seat);
                board.Apply(seat, action);
                await players[seat].Act(action, ply);

                NetMessage m0 = await a.Wait(Net.Move);
                NetMessage m1 = await b.Wait(Net.Move);
                if (m0 == null || m1 == null || m0.action != action || m1.action != action || m0.ply != ply || m1.seat != seat || m0.turnSeat != 1 - seat)
                {
                    mirrored = false;
                    break;
                }
                seat = 1 - seat;
                ply++;
            }
            log.Check("game: every move reaches both players in order", mirrored, ply + " plies");

            over = await a.Wait(Net.GameOver);
            NetMessage over2 = await b.Wait(Net.GameOver);
            log.Check("game: reaching the goal line ends the game", over != null && over2 != null && over.winnerSeat == board.Winner() && over.reason == NetReason.Goal,
                over == null ? "no gameOver" : over.winnerSeat + " " + over.reason);
            await a.Drain();
            log.Check("game: room goes back to 'ended'", a.Room.status == Net.StatusEnded);

            await a.Act(0, ply);
            log.Check("game: moves after the end are ignored", await a.Wait(Net.Move, 300) == null);

            await a.Send(new NetMessage(Net.Leave));
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task Validation(TestLog log, int port)
        {
            var (a, b, ma, mb) = await StartMatch(port, "검증");
            await using TestClient _a = a;
            await using TestClient _b = b;

            // not your turn
            await b.Act(1, 0);
            NetMessage state = await b.Wait(Net.MatchState);
            log.Check("rules: a move out of turn changes nothing", state != null && state.match.actions.Count == 0 && await a.Wait(Net.Move, 200) == null);

            // stepping off the board
            await a.Act(1, 0);
            NetMessage error = await a.Wait(Net.Error);
            state = await a.Wait(Net.MatchState);
            log.Check("rules: an impossible pawn move is rejected", error != null && state != null && state.match.actions.Count == 0, error == null ? "" : error.message);

            // a legal wall, then one that overlaps it, then one that crosses it
            int wall = QuoridorBoard.EncodeWall(true, 3, 3);
            await a.Act(wall, 0);
            NetMessage move = await b.Wait(Net.Move);
            log.Check("rules: a legal wall is accepted", move != null && move.action == wall && move.turnSeat == 1);
            await a.Wait(Net.Move);

            await b.Act(QuoridorBoard.EncodeWall(true, 4, 3), 1);
            error = await b.Wait(Net.Error);
            log.Check("rules: an overlapping wall is rejected", error != null && await a.Wait(Net.Move, 200) == null);
            await b.Wait(Net.MatchState);

            await b.Act(QuoridorBoard.EncodeWall(false, 3, 3), 1);
            log.Check("rules: a crossing wall is rejected", await b.Wait(Net.Error) != null);
            await b.Wait(Net.MatchState);

            // the same move sent twice (a retry after a hiccup) is applied once
            await b.Act(1, 1);
            await b.Act(1, 1);
            NetMessage first = await a.Wait(Net.Move);
            NetMessage second = await a.Wait(Net.Move, 300);
            state = await b.Wait(Net.MatchState);
            log.Check("rules: a repeated move is applied once", first != null && second == null && state != null && state.match.actions.Count == 2);

            // walls that would seal a player in are refused by the same code the game uses
            await a.Drain(); await b.Drain();
            await a.Act(999, 2);
            log.Check("rules: an unknown action number is rejected", await a.Wait(Net.Error) != null);

            await a.Send(new NetMessage(Net.Leave));
            NetMessage over = await b.Wait(Net.GameOver);
            log.Check("rules: leaving mid-game gives the win to the other side", over != null && over.winnerSeat == 1 && over.reason == NetReason.Left);
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task ResignAndRematch(TestLog log, int port)
        {
            var (a, b, ma, mb) = await StartMatch(port, "항복", first: 2);
            await using TestClient _a = a;
            await using TestClient _b = b;
            log.Check("rematch: guest moves first when the room says so", ma.firstSeat == 1 && mb.turnSeat == 1);

            await b.Act(1, 0);
            await a.Wait(Net.Move);
            await a.Send(new NetMessage(Net.Resign));
            NetMessage over = await b.Wait(Net.GameOver);
            log.Check("rematch: resigning ends the game for the other side", over != null && over.winnerSeat == 1 && over.reason == NetReason.Resign && over.ply == 1);

            await a.Drain(); await b.Drain();
            await a.Send(new NetMessage(Net.Start));
            NetMatch again = (await b.Wait(Net.MatchStart)).match;
            log.Check("rematch: the host can start again with a clean board", again != null && again.actions.Count == 0 && !again.finished && again.matchId != mb.matchId);

            await a.Send(new NetMessage(Net.Leave));
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task Timeout(TestLog log, int port, TestClock clock, Hub hub)
        {
            var (a, b, ma, mb) = await StartMatch(port, "시간", first: 1, minutes: 1);
            await using TestClient _a = a;
            await using TestClient _b = b;

            await a.Act(0, 0);
            NetMessage move = await b.Wait(Net.Move);
            await a.Wait(Net.Move);
            log.Check("clock: the mover's clock is charged, the other's is not", move != null && move.p1Ms <= 60000 && move.p1Ms > 55000 && move.p2Ms == 60000);

            clock.Advance(30_000);
            await b.Act(1, 1);
            move = await a.Wait(Net.Move);
            log.Check("clock: thinking time comes off the clock", move != null && move.p2Ms <= 30000 && move.p2Ms > 25000, move == null ? "" : move.p2Ms.ToString());

            clock.Advance(61_000);
            hub.Tick();
            NetMessage over = await a.Wait(Net.GameOver);
            log.Check("clock: running out of time loses", over != null && over.winnerSeat == 1 && over.reason == NetReason.Timeout && over.p1Ms == 0,
                over == null ? "no gameOver" : over.winnerSeat + " " + over.reason + " " + over.p1Ms);

            await a.Send(new NetMessage(Net.Leave));
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task Reconnect(TestLog log, int port)
        {
            var (a, b, ma, mb) = await StartMatch(port, "재접속");
            await using TestClient _a = a;

            await a.Act(0, 0);
            await b.Wait(Net.Move);
            await b.Act(1, 1);
            await a.Wait(Net.Move);

            string roomId = b.RoomId, token = b.Token;
            await a.Drain();
            b.Abort();
            await b.DisposeAsync();

            NetMessage room = await a.Wait(Net.Room);
            bool sawDisconnect = room != null && room.room.members.Exists(m => m.seat == 1 && !m.connected);
            log.Check("reconnect: the other side sees the dropped player", sawDisconnect);

            // the opponent keeps playing while the seat is held
            await a.Act(0, 2);
            await a.Wait(Net.Move);

            await using TestClient b2 = await TestClient.Connect(port, "다른 이름");
            await b2.Send(new NetMessage(Net.Resume) { roomId = roomId, token = token });
            NetMessage joined = await b2.Wait(Net.Joined);
            NetMessage start = await b2.Wait(Net.MatchStart);
            log.Check("reconnect: the same seat and the whole game come back",
                joined != null && start != null && start.match.resumed && start.match.yourSeat == 1 && start.match.actions.Count == 3 && start.match.turnSeat == 1,
                start == null ? "no matchStart" : start.match.actions.Count + " actions");

            await b2.Act(1, 3);
            NetMessage move = await a.Wait(Net.Move);
            log.Check("reconnect: play continues", move != null && move.seat == 1 && move.ply == 3);

            await using TestClient stranger = await TestClient.Connect(port, "모르는 사람");
            await stranger.Send(new NetMessage(Net.Resume) { roomId = roomId, token = "0123456789abcdef0123456789abcdef" });
            NetMessage refused = await stranger.Wait(Net.Left);
            log.Check("reconnect: a wrong token is refused", refused != null && await stranger.Wait(Net.MatchStart, 200) == null);

            await a.Send(new NetMessage(Net.Leave));
            await b2.Send(new NetMessage(Net.Leave));
            await b2.Wait(Net.Left);
        }

        static async Task GraceExpiry(TestLog log, int port, TestClock clock, Hub hub)
        {
            var (a, b, ma, mb) = await StartMatch(port, "유예", first: 1, minutes: 30);
            await using TestClient _a = a;

            await a.Act(0, 0);
            await a.Wait(Net.Move);
            b.Abort();
            await b.DisposeAsync();

            // wait until the server has really noticed the drop (an older room message must not be mistaken for it)
            for (int i = 0; i < 20; i++)
            {
                NetMessage room = await a.Wait(Net.Room);
                if (room == null) break;
                bool dropped = false;
                foreach (NetMember m in room.room.members) if (m.seat == 1 && !m.connected) dropped = true;
                if (dropped) break;
            }

            clock.Advance((Net.ReconnectGraceSeconds - 5) * 1000L);
            hub.Tick();
            log.Check("grace: the seat is held while the player may come back", await a.Wait(Net.GameOver, 300) == null);

            clock.Advance(10_000);
            hub.Tick();
            NetMessage over = await a.Wait(Net.GameOver);
            log.Check("grace: after the grace period the remaining player wins", over != null && over.winnerSeat == 0 && over.reason == NetReason.Disconnected);

            await a.Send(new NetMessage(Net.Leave));
            await a.Wait(Net.Left);
        }

        static async Task PasswordRoom(TestLog log, int port, TestClock clock)
        {
            await using TestClient a = await TestClient.Connect(port, "방장");
            await using TestClient b = await TestClient.Connect(port, "참가자");

            await a.Send(Create("짧은 비번", "12"));
            NetMessage bad = await a.Wait(Net.Error);
            log.Check("password: must be four digits", bad != null && bad.message.Contains("4자리"));

            await a.Send(Create("비밀 방", "4821"));
            await a.Wait(Net.Joined);

            await b.Send(new NetMessage(Net.Rooms));
            NetMessage list = await b.Wait(Net.RoomList);
            bool hidden = list != null && list.rooms.Count == 1 && list.rooms[0].locked;
            foreach (string raw in b.Raw) if (raw.Contains("4821")) hidden = false;
            log.Check("password: the list shows a lock but never the password", hidden);

            for (int i = 0; i < Hub.PasswordMaxFails; i++)
            {
                await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId, password = "0000" });
                await b.Wait(Net.Error);
            }
            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId, password = "4821" });
            NetMessage locked = await b.Wait(Net.Error);
            log.Check("password: five wrong tries lock that address out", locked != null && locked.message.Contains("1분"), locked == null ? "" : locked.message);

            clock.Advance(Hub.PasswordLockMs + 1000);
            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId, password = "4821" });
            log.Check("password: the right password works after the lock expires", await b.Wait(Net.Joined) != null);

            await a.Send(new NetMessage(Net.Leave));
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task Spectators(TestLog log, int port)
        {
            var (a, b, ma, mb) = await StartMatch(port, "관전");
            await using TestClient _a = a;
            await using TestClient _b = b;
            await using TestClient c = await TestClient.Connect(port, "관전자");

            await a.Act(0, 0);
            await b.Wait(Net.Move);

            await c.Send(new NetMessage(Net.Join) { roomId = a.RoomId });
            await c.Wait(Net.Joined);
            NetMessage start = await c.Wait(Net.MatchStart);
            log.Check("spectator: joining a running game shows the position so far",
                start != null && start.match.yourSeat == -1 && start.match.actions.Count == 1 && start.match.resumed);

            await b.Act(1, 1);
            NetMessage move = await c.Wait(Net.Move);
            log.Check("spectator: receives the moves", move != null && move.seat == 1);

            await a.Drain();
            await c.Act(0, 2);
            log.Check("spectator: cannot move", await c.Wait(Net.Error) != null && await a.Wait(Net.Move, 300) == null);

            await c.Send(new NetMessage(Net.Sit));
            log.Check("spectator: cannot take a seat mid-game", await c.Wait(Net.Error) != null);

            // when a player leaves after the game, the spectator can sit down
            await b.Send(new NetMessage(Net.Resign));
            await c.Wait(Net.GameOver);
            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
            await c.Drain();
            await c.Send(new NetMessage(Net.Sit));
            await c.Drain();
            log.Check("spectator: takes the free seat after the game", c.Room.members.Exists(m => m.name == "관전자" && m.seat == 1));

            await a.Send(new NetMessage(Net.Start));
            NetMessage next = await c.Wait(Net.MatchStart);
            log.Check("spectator: plays the next game", next != null && next.match.yourSeat == 1 && next.match.p2Name == "관전자");

            await a.Send(new NetMessage(Net.Leave));
            await c.Send(new NetMessage(Net.Leave));
            await c.Wait(Net.Left);

            // a room that does not allow spectators
            await using TestClient d = await TestClient.Connect(port, "방장2");
            await using TestClient e = await TestClient.Connect(port, "참가자2");
            await using TestClient f = await TestClient.Connect(port, "세 번째");
            await d.Send(Create("둘만", "", 1, 5, spectators: false));
            await d.Wait(Net.Joined);
            await e.Send(new NetMessage(Net.Join) { roomId = d.RoomId });
            await e.Wait(Net.Joined);
            await f.Send(new NetMessage(Net.Join) { roomId = d.RoomId });
            NetMessage full = await f.Wait(Net.Error);
            log.Check("spectator: a closed room refuses a third person", full != null && full.message.Contains("가득"));
            await d.Send(new NetMessage(Net.Leave));
            await e.Send(new NetMessage(Net.Leave));
            await e.Wait(Net.Left);
        }

        static async Task LeaveKickChat(TestLog log, int port)
        {
            await using TestClient a = await TestClient.Connect(port, "방장");
            await using TestClient b = await TestClient.Connect(port, "방장");
            await a.Send(Create("대기실"));
            await a.Wait(Net.Joined);
            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId });
            await b.Wait(Net.Joined);
            await a.Drain();
            log.Check("room: duplicate nicknames are told apart", a.Room.members[1].name == "방장(2)", a.Room.members[1].name);

            await b.Send(new NetMessage(Net.Chat) { text = "  안녕하세요\n  " });
            NetMessage chat = await a.Wait(Net.Chat);
            log.Check("room: chat reaches the room, cleaned", chat != null && chat.text == "안녕하세요" && chat.name == "방장(2)" && chat.seat == 1, chat == null ? "" : chat.text);

            await b.Send(new NetMessage(Net.Kick) { memberId = a.Room.members[0].id });
            log.Check("room: a guest cannot kick", await b.Wait(Net.Error) != null);

            await a.Send(new NetMessage(Net.Kick) { memberId = a.Room.members[1].id });
            NetMessage kicked = await b.Wait(Net.Left);
            await a.Drain();
            log.Check("room: the host can kick", kicked != null && kicked.message.Contains("방장") && a.Room.members.Count == 1);

            // host leaves: the remaining player becomes host
            await b.Send(new NetMessage(Net.Join) { roomId = a.RoomId });
            await b.Wait(Net.Joined);
            await a.Send(new NetMessage(Net.Leave));
            await a.Wait(Net.Left);
            await b.Drain();
            log.Check("room: the host role passes on when the host leaves", b.Room.members.Count == 1 && b.Room.members[0].host);

            await b.Send(new NetMessage(Net.Start));
            NetMessage alone = await b.Wait(Net.Error);
            log.Check("room: one player cannot start", alone != null && alone.message.Contains("두 명"));

            await b.Send(new NetMessage(Net.Leave));
            await b.Wait(Net.Left);
        }

        static async Task BadInput(TestLog log, int port, Hub hub)
        {
            await using TestClient a = await TestClient.Connect(port, "장난");
            await a.SendRaw("이건 JSON 이 아니다");
            await a.SendRaw("{\"type\":\"join\",\"roomId\":null}");
            await a.SendRaw("{\"type\":\"act\",\"action\":\"x\"}");
            await a.SendRaw("{\"type\":\"없는 종류\"}");
            await a.Send(new NetMessage(Net.Ping));
            log.Check("input: garbage is ignored and the connection survives", await a.Wait(Net.Pong) != null);

            await a.Send(new NetMessage(Net.Join) { roomId = "ZZZZ" });
            NetMessage missing = await a.Wait(Net.Error);
            log.Check("input: joining a room that does not exist is an error", missing != null && missing.message.Contains("찾을 수"));

            await a.Drain(1100);
            for (int i = 0; i < Hub.MaxMessagesPerSecond + 10; i++) await a.Send(new NetMessage(Net.Ping));
            NetMessage limited = await a.Wait(Net.Error);
            log.Check("input: flooding is rate limited", limited != null && limited.message.Contains("빨리"));

            await using TestClient big = await TestClient.Connect(port, "큰 메시지");
            await big.SendRaw("{\"type\":\"chat\",\"text\":\"" + new string('a', Net.MaxMessageBytes * 2) + "\"}");
            await Task.Delay(300);
            bool dropped = false;
            try { await big.Send(new NetMessage(Net.Ping)); dropped = await big.Wait(Net.Pong, 500) == null; }
            catch (Exception) { dropped = true; }
            log.Check("input: an oversized message closes the connection", dropped);
        }

        static string JsonText(NetMessage m)
        {
            return System.Text.Json.JsonSerializer.Serialize(m, ServerHost.Json);
        }
    }
}
