using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using QuoridorAI;
using QuoridorOnline;

namespace QuoridorServer
{
    // 서버의 시계. 테스트에서는 시간을 직접 넘긴다.
    public interface IClock
    {
        long NowMs { get; }
    }

    public sealed class SystemClock : IClock
    {
        public long NowMs { get { return Environment.TickCount64; } }
    }

    // 접속 하나. 실제 전송은 ServerHost 가 맡고, 여기서는 보낼 메시지를 넘기기만 한다.
    public sealed class Client
    {
        public string Ip = "";
        public string Name = "";
        public bool WantsRoomList;
        public Room Room;
        public Member Member;
        public Action<NetMessage> Send = m => { };
        public Action Close = () => { };

        // 메시지 속도 제한
        public long WindowStartMs;
        public int WindowCount;
    }

    public sealed class Member
    {
        public string PublicId = "";
        public string Token = "";     // 재접속용 비밀 값. 본인에게만 보낸다
        public string Name = "";
        public int Seat = -1;
        public Client Client;         // 끊겨 있으면 null
        public long DisconnectedAtMs;
        public bool Connected { get { return Client != null; } }
    }

    public sealed class Match
    {
        public string Id = "";
        public QuoridorBoard Board = new QuoridorBoard();
        public List<int> Actions = new List<int>();
        public string[] Names = { "", "" };
        public int FirstSeat;
        public int TurnSeat;
        public int TimeSeconds;
        public bool AllowHints;
        public long[] RemainingMs = new long[2];
        public long TurnStartedMs;
        public bool Finished;
        public int WinnerSeat = -1;
        public string Reason = "";
    }

    public sealed class Room
    {
        public string Id = "";
        public string Title = "";
        public string Password = "";   // 빈 문자열이면 공개 방
        public string Status = Net.StatusWaiting;
        public NetRoomSettings Settings = new NetRoomSettings();
        public List<Member> Members = new List<Member>();
        public Member Host;
        public Match Match;
        public int GamesPlayed;
        public readonly Dictionary<string, PasswordFails> Fails = new Dictionary<string, PasswordFails>();

        public Member Seated(int seat)
        {
            foreach (Member m in Members) if (m.Seat == seat) return m;
            return null;
        }

        public int SpectatorCount()
        {
            int n = 0;
            foreach (Member m in Members) if (m.Seat < 0) n++;
            return n;
        }
    }

    public sealed class PasswordFails
    {
        public long WindowStartMs;
        public int Count;
    }

    // 방과 대전을 관리한다. 판(QuoridorBoard)은 서버만 바꾸고, 모든 수를 게임과 같은 규칙 코드로 검증한다.
    // 모든 공개 메서드는 한 번에 하나씩만 실행된다 (gate).
    public sealed class Hub
    {
        public const int MaxRooms = 200;
        public const int MaxMessagesPerSecond = 20;
        public const int PasswordMaxFails = 5;        // 1분 안에 이만큼 틀리면
        public const int PasswordLockMs = 60_000;     // 1분간 그 IP 의 입장을 막는다
        public const int EndedRoomIdleMs = 10 * 60_000;

        private readonly object gate = new object();
        private readonly IClock clock;
        private readonly Dictionary<string, Room> rooms = new Dictionary<string, Room>();
        private readonly HashSet<Client> clients = new HashSet<Client>();
        private readonly Dictionary<Room, long> emptySince = new Dictionary<Room, long>();
        public Action<string> Log = s => { };

        public Hub(IClock clock)
        {
            this.clock = clock;
        }

        public int RoomCount { get { lock (gate) return rooms.Count; } }
        public int ClientCount { get { lock (gate) return clients.Count; } }

        // ---------------------------------------------------------
        // 접속 / 끊김
        // ---------------------------------------------------------
        public void Connect(Client c)
        {
            lock (gate)
            {
                clients.Add(c);
                c.Name = CleanName("", c);
            }
        }

        public void Disconnect(Client c)
        {
            lock (gate)
            {
                if (!clients.Remove(c)) return;
                Member m = c.Member;
                Room room = c.Room;
                c.Member = null;
                c.Room = null;
                if (m == null || room == null || m.Client != c) return;

                // 자리는 잠시 지켜 둔다 (Tick 이 유예 시간이 지나면 정리)
                m.Client = null;
                m.DisconnectedAtMs = clock.NowMs;
                Log("끊김: " + m.Name + " (방 " + room.Id + ")");
                BroadcastRoom(room);
            }
        }

        // ---------------------------------------------------------
        // 메시지 처리
        // ---------------------------------------------------------
        public void Receive(Client c, NetMessage msg)
        {
            if (msg == null || string.IsNullOrEmpty(msg.type)) return;

            lock (gate)
            {
                if (!clients.Contains(c)) return;
                if (!AllowMessage(c))
                {
                    Error(c, "메시지를 너무 빨리 보내고 있습니다.");
                    return;
                }

                switch (msg.type)
                {
                    case Net.Hello: OnHello(c, msg); break;
                    case Net.Rooms: c.WantsRoomList = true; SendRoomList(c); break;
                    case Net.Create: OnCreate(c, msg); break;
                    case Net.Join: OnJoin(c, msg); break;
                    case Net.Resume: OnResume(c, msg); break;
                    case Net.Leave: OnLeave(c); break;
                    case Net.Sit: OnSit(c); break;
                    case Net.Settings: OnSettings(c, msg); break;
                    case Net.Start: OnStart(c); break;
                    case Net.Act: OnAct(c, msg); break;
                    case Net.Resign: OnResign(c); break;
                    case Net.Sync: OnSync(c); break;
                    case Net.Chat: OnChat(c, msg); break;
                    case Net.Kick: OnKick(c, msg); break;
                    case Net.Ping: c.Send(Msg(Net.Pong)); break;
                }
            }
        }

        bool AllowMessage(Client c)
        {
            long now = clock.NowMs;
            if (now - c.WindowStartMs >= 1000)
            {
                c.WindowStartMs = now;
                c.WindowCount = 0;
            }
            return ++c.WindowCount <= MaxMessagesPerSecond;
        }

        void OnHello(Client c, NetMessage msg)
        {
            c.Name = CleanName(msg.name, c);
            NetMessage reply = Msg(Net.Welcome);
            reply.name = c.Name;
            c.Send(reply);
        }

        void OnCreate(Client c, NetMessage msg)
        {
            if (c.Room != null) { Error(c, "이미 방에 들어가 있습니다."); return; }
            if (rooms.Count >= MaxRooms) { Error(c, "방이 너무 많습니다. 잠시 뒤에 다시 시도해 주세요."); return; }

            string password = (msg.password ?? "").Trim();
            if (password.Length > 0 && !IsFourDigits(password)) { Error(c, "비밀번호는 숫자 4자리여야 합니다."); return; }

            Room room = new Room();
            room.Id = NewRoomId();
            room.Title = CleanText(msg.title, Net.MaxTitleLength);
            if (room.Title.Length == 0) room.Title = c.Name + "의 방";
            room.Password = password;
            room.Settings = (msg.settings ?? new NetRoomSettings()).Clone();
            room.Settings.Sanitize();
            rooms[room.Id] = room;

            Member m = AddMember(room, c, 0);
            room.Host = m;
            Log("방 생성: " + room.Id + " \"" + room.Title + "\" (" + c.Name + ")");

            SendJoined(c, room, m);
            BroadcastRoom(room);
            BroadcastRoomList();
        }

        void OnJoin(Client c, NetMessage msg)
        {
            if (c.Room != null) { Error(c, "이미 방에 들어가 있습니다."); return; }

            Room room;
            string id = (msg.roomId ?? "").Trim().ToUpperInvariant();
            if (!rooms.TryGetValue(id, out room)) { Error(c, "방을 찾을 수 없습니다."); return; }

            if (room.Password.Length > 0)
            {
                PasswordFails fails;
                long now = clock.NowMs;
                if (room.Fails.TryGetValue(c.Ip, out fails) && now - fails.WindowStartMs >= PasswordLockMs) { room.Fails.Remove(c.Ip); fails = null; }
                if (fails != null && fails.Count >= PasswordMaxFails) { Error(c, "비밀번호를 여러 번 틀렸습니다. 1분 뒤에 다시 시도해 주세요."); return; }

                if ((msg.password ?? "").Trim() != room.Password)
                {
                    if (fails == null) room.Fails[c.Ip] = fails = new PasswordFails { WindowStartMs = now };
                    fails.Count++;
                    Error(c, "비밀번호가 틀렸습니다.");
                    return;
                }
            }

            int seat = -1;
            if (!msg.spectate && room.Status != Net.StatusPlaying)
            {
                if (room.Seated(0) == null) seat = 0;
                else if (room.Seated(1) == null) seat = 1;
            }

            if (seat < 0)
            {
                if (!room.Settings.allowSpectators) { Error(c, room.Status == Net.StatusPlaying ? "게임이 진행 중인 방입니다." : "방이 가득 찼습니다."); return; }
                if (room.SpectatorCount() >= Net.MaxSpectators) { Error(c, "관전 자리가 가득 찼습니다."); return; }
            }

            Member m = AddMember(room, c, seat);
            Log("입장: " + m.Name + " → 방 " + room.Id + (seat < 0 ? " (관전)" : " (자리 " + (seat + 1) + ")"));

            SendJoined(c, room, m);
            BroadcastRoom(room);
            BroadcastRoomList();

            // 진행 중인 방에 관전으로 들어왔으면 지금 판을 보낸다
            if (room.Status == Net.StatusPlaying && room.Match != null) SendMatch(m, room, Net.MatchStart, true);
        }

        void OnResume(Client c, NetMessage msg)
        {
            if (c.Room != null) { Error(c, "이미 방에 들어가 있습니다."); return; }

            Room room;
            Member m = null;
            if (rooms.TryGetValue((msg.roomId ?? "").Trim().ToUpperInvariant(), out room) && !string.IsNullOrEmpty(msg.token))
                foreach (Member x in room.Members) if (x.Token == msg.token) { m = x; break; }

            if (m == null)
            {
                // 유예 시간이 지났거나 방이 사라졌다
                NetMessage left = Msg(Net.Left);
                left.message = "이전 방으로 돌아갈 수 없습니다.";
                c.Send(left);
                return;
            }

            // 같은 자리에 붙어 있던 예전 접속은 정리한다
            if (m.Client != null && m.Client != c)
            {
                Client old = m.Client;
                old.Member = null;
                old.Room = null;
                old.Close();
            }

            m.Client = c;
            c.Member = m;
            c.Room = room;
            c.Name = m.Name;
            Log("재접속: " + m.Name + " (방 " + room.Id + ")");

            SendJoined(c, room, m);
            BroadcastRoom(room);
            if (room.Status == Net.StatusPlaying && room.Match != null) SendMatch(m, room, Net.MatchStart, true);
        }

        void OnLeave(Client c)
        {
            Member m = c.Member;
            Room room = c.Room;
            if (m == null || room == null) return;

            RemoveMember(room, m, NetReason.Left, "");
            NetMessage left = Msg(Net.Left);
            c.Send(left);
            if (c.WantsRoomList) SendRoomList(c);
        }

        // 관전자가 빈자리에 앉는다 (대기 중이거나 게임이 끝난 뒤에만)
        void OnSit(Client c)
        {
            Member m = c.Member;
            Room room = c.Room;
            if (m == null || room == null) return;
            if (m.Seat >= 0) return;
            if (room.Status == Net.StatusPlaying) { Error(c, "게임이 끝난 뒤에 앉을 수 있습니다."); return; }

            if (room.Seated(0) == null) m.Seat = 0;
            else if (room.Seated(1) == null) m.Seat = 1;
            else { Error(c, "빈자리가 없습니다."); return; }

            BroadcastRoom(room);
            BroadcastRoomList();
        }

        void OnSettings(Client c, NetMessage msg)
        {
            Room room = c.Room;
            if (room == null || c.Member != room.Host) { Error(c, "방장만 설정을 바꿀 수 있습니다."); return; }
            if (room.Status == Net.StatusPlaying) { Error(c, "게임 중에는 설정을 바꿀 수 없습니다."); return; }
            if (msg.settings == null) return;

            room.Settings = msg.settings.Clone();
            room.Settings.Sanitize();
            BroadcastRoom(room);
            BroadcastRoomList();
        }

        void OnStart(Client c)
        {
            Room room = c.Room;
            if (room == null || c.Member != room.Host) { Error(c, "방장만 시작할 수 있습니다."); return; }
            if (room.Status == Net.StatusPlaying) return;

            Member p1 = room.Seated(0), p2 = room.Seated(1);
            if (p1 == null || p2 == null) { Error(c, "두 명이 모여야 시작할 수 있습니다."); return; }
            if (!p1.Connected || !p2.Connected) { Error(c, "연결이 끊긴 참가자가 있습니다."); return; }

            Match match = new Match();
            match.Id = room.Id + "-" + (++room.GamesPlayed);
            match.Names[0] = p1.Name;
            match.Names[1] = p2.Name;
            match.TimeSeconds = room.Settings.timeMinutes * 60;
            match.AllowHints = room.Settings.allowHints;
            match.FirstSeat = room.Settings.firstPlayer == 1 ? 0 : (room.Settings.firstPlayer == 2 ? 1 : RandomNumberGenerator.GetInt32(2));
            match.TurnSeat = match.FirstSeat;
            match.RemainingMs[0] = match.RemainingMs[1] = match.TimeSeconds * 1000L;
            match.TurnStartedMs = clock.NowMs;

            room.Match = match;
            room.Status = Net.StatusPlaying;
            Log("시작: " + match.Id + "  " + p1.Name + " vs " + p2.Name + " (선공 자리 " + (match.FirstSeat + 1) + ")");

            BroadcastRoom(room);
            foreach (Member m in room.Members) SendMatch(m, room, Net.MatchStart, false);
            BroadcastRoomList();
        }

        void OnAct(Client c, NetMessage msg)
        {
            Member m = c.Member;
            Room room = c.Room;
            Match match = room != null ? room.Match : null;
            if (m == null || match == null || room.Status != Net.StatusPlaying || match.Finished) return;
            if (m.Seat < 0) { Error(c, "관전 중에는 수를 둘 수 없습니다."); return; }

            // 이미 받은 수를 다시 보냈거나 순서가 어긋났으면, 지금 판을 통째로 다시 보낸다
            if (msg.ply != match.Actions.Count || m.Seat != match.TurnSeat)
            {
                SendMatch(m, room, Net.MatchState, false);
                return;
            }

            long now = clock.NowMs;
            long remaining = match.RemainingMs[m.Seat] - (now - match.TurnStartedMs);
            if (remaining <= 0)
            {
                match.RemainingMs[m.Seat] = 0;
                Finish(room, 1 - m.Seat, NetReason.Timeout);
                return;
            }

            // 게임과 같은 규칙 코드로 검증한다. 둘 수 없는 수면 판은 그대로다
            if (!match.Board.Apply(m.Seat, msg.action))
            {
                Error(c, "둘 수 없는 수입니다.");
                SendMatch(m, room, Net.MatchState, false);
                return;
            }

            match.RemainingMs[m.Seat] = remaining;
            match.Actions.Add(msg.action);
            match.TurnSeat = 1 - m.Seat;
            match.TurnStartedMs = now;

            NetMessage move = Msg(Net.Move);
            move.seat = m.Seat;
            move.action = msg.action;
            move.ply = match.Actions.Count - 1;
            move.turnSeat = match.TurnSeat;
            move.p1Ms = (int)match.RemainingMs[0];
            move.p2Ms = (int)match.RemainingMs[1];
            Broadcast(room, move);

            if (match.Board.Winner() == m.Seat) Finish(room, m.Seat, NetReason.Goal);
        }

        void OnResign(Client c)
        {
            Member m = c.Member;
            Room room = c.Room;
            if (m == null || room == null || room.Status != Net.StatusPlaying || m.Seat < 0) return;
            Finish(room, 1 - m.Seat, NetReason.Resign);
        }

        void OnSync(Client c)
        {
            if (c.Member == null || c.Room == null || c.Room.Match == null) return;
            SendMatch(c.Member, c.Room, Net.MatchState, false);
        }

        void OnChat(Client c, NetMessage msg)
        {
            Member m = c.Member;
            Room room = c.Room;
            if (m == null || room == null) return;

            string text = CleanText(msg.text, Net.MaxChatLength);
            if (text.Length == 0) return;

            NetMessage chat = Msg(Net.Chat);
            chat.name = m.Name;
            chat.seat = m.Seat;
            chat.text = text;
            Broadcast(room, chat);
        }

        void OnKick(Client c, NetMessage msg)
        {
            Room room = c.Room;
            if (room == null || c.Member != room.Host) { Error(c, "방장만 내보낼 수 있습니다."); return; }

            Member target = null;
            foreach (Member m in room.Members) if (m.PublicId == msg.memberId) { target = m; break; }
            if (target == null || target == room.Host) return;

            Client targetClient = target.Client;
            RemoveMember(room, target, NetReason.Left, "방장이 내보냈습니다.");
            if (targetClient != null && targetClient.WantsRoomList) SendRoomList(targetClient);
        }

        // ---------------------------------------------------------
        // 시간 (ServerHost 가 주기적으로 호출)
        // ---------------------------------------------------------
        public void Tick()
        {
            lock (gate)
            {
                long now = clock.NowMs;
                bool listChanged = false;

                foreach (Room room in new List<Room>(rooms.Values))
                {
                    // 차례인 사람의 시간이 다 됐는가
                    Match match = room.Match;
                    if (room.Status == Net.StatusPlaying && match != null && !match.Finished)
                    {
                        long remaining = match.RemainingMs[match.TurnSeat] - (now - match.TurnStartedMs);
                        if (remaining <= 0)
                        {
                            match.RemainingMs[match.TurnSeat] = 0;
                            Finish(room, 1 - match.TurnSeat, NetReason.Timeout);
                            listChanged = true;
                        }
                    }

                    // 끊긴 채로 유예 시간이 지난 사람은 내보낸다
                    foreach (Member m in new List<Member>(room.Members))
                    {
                        if (m.Connected || now - m.DisconnectedAtMs < Net.ReconnectGraceSeconds * 1000L) continue;
                        Log("유예 시간 초과: " + m.Name + " (방 " + room.Id + ")");
                        RemoveMember(room, m, NetReason.Disconnected, "");
                        listChanged = true;
                    }

                    // 끝난 채로 오래 방치된 방은 닫는다
                    if (rooms.ContainsKey(room.Id) && room.Status == Net.StatusEnded)
                    {
                        long since;
                        if (!emptySince.TryGetValue(room, out since)) emptySince[room] = now;
                        else if (now - since >= EndedRoomIdleMs)
                        {
                            foreach (Member m in new List<Member>(room.Members)) RemoveMember(room, m, NetReason.Left, "오래 비어 있던 방이 닫혔습니다.");
                            listChanged = true;
                        }
                    }
                    else emptySince.Remove(room);
                }

                if (listChanged) BroadcastRoomList();
            }
        }

        // ---------------------------------------------------------
        // 내부 구현
        // ---------------------------------------------------------
        Member AddMember(Room room, Client c, int seat)
        {
            Member m = new Member();
            m.PublicId = RandomHex(6);
            m.Token = RandomHex(16);
            m.Seat = seat;
            m.Client = c;

            // 같은 방 안에서는 닉네임이 겹치지 않게 한다
            string name = c.Name;
            int n = 2;
            while (NameTaken(room, name)) name = c.Name + "(" + (n++) + ")";
            m.Name = name;

            room.Members.Add(m);
            c.Member = m;
            c.Room = room;
            return m;
        }

        static bool NameTaken(Room room, string name)
        {
            foreach (Member m in room.Members) if (m.Name == name) return true;
            return false;
        }

        // 방에서 뺀다. 대전 중인 자리였으면 상대의 승리로 끝낸다. notice 가 있으면 당사자에게 알린다.
        void RemoveMember(Room room, Member m, string reasonIfPlaying, string notice)
        {
            if (!room.Members.Contains(m)) return;

            if (room.Status == Net.StatusPlaying && m.Seat >= 0 && room.Match != null && !room.Match.Finished)
                Finish(room, 1 - m.Seat, reasonIfPlaying);

            room.Members.Remove(m);
            Client c = m.Client;
            if (c != null)
            {
                c.Member = null;
                c.Room = null;
                if (notice.Length > 0)
                {
                    NetMessage left = Msg(Net.Left);
                    left.message = notice;
                    c.Send(left);
                }
            }
            m.Client = null;

            if (room.Members.Count == 0)
            {
                rooms.Remove(room.Id);
                emptySince.Remove(room);
                Log("방 닫힘: " + room.Id);
            }
            else
            {
                if (room.Host == m)
                {
                    // 방장이 나가면 자리에 앉은 사람, 없으면 남은 사람 중 첫 번째가 이어받는다
                    room.Host = room.Seated(0) ?? room.Seated(1) ?? room.Members[0];
                }
                BroadcastRoom(room);
            }
            BroadcastRoomList();
        }

        void Finish(Room room, int winnerSeat, string reason)
        {
            Match match = room.Match;
            if (match == null || match.Finished) return;

            // 지금 차례인 사람이 쓴 시간까지 반영한다
            long now = clock.NowMs;
            long remaining = match.RemainingMs[match.TurnSeat] - (now - match.TurnStartedMs);
            match.RemainingMs[match.TurnSeat] = Math.Max(0, remaining);
            match.TurnStartedMs = now;

            match.Finished = true;
            match.WinnerSeat = winnerSeat;
            match.Reason = reason;
            room.Status = Net.StatusEnded;
            Log("종료: " + match.Id + "  승자 자리 " + (winnerSeat + 1) + " (" + reason + ", " + match.Actions.Count + "수)");

            NetMessage over = Msg(Net.GameOver);
            over.winnerSeat = winnerSeat;
            over.reason = reason;
            over.ply = match.Actions.Count;
            over.p1Ms = (int)match.RemainingMs[0];
            over.p2Ms = (int)match.RemainingMs[1];
            Broadcast(room, over);
            BroadcastRoom(room);
            BroadcastRoomList();
        }

        void SendJoined(Client c, Room room, Member m)
        {
            NetMessage joined = Msg(Net.Joined);
            joined.roomId = room.Id;
            joined.token = m.Token;
            c.Send(joined);
        }

        void SendMatch(Member m, Room room, string type, bool resumed)
        {
            if (m.Client == null || room.Match == null) return;
            Match match = room.Match;
            long now = clock.NowMs;

            NetMatch net = new NetMatch();
            net.matchId = match.Id;
            net.yourSeat = m.Seat;
            net.p1Name = match.Names[0];
            net.p2Name = match.Names[1];
            net.firstSeat = match.FirstSeat;
            net.timeSeconds = match.TimeSeconds;
            net.allowHints = match.AllowHints;
            net.actions = new List<int>(match.Actions);
            net.turnSeat = match.TurnSeat;
            net.finished = match.Finished;
            net.winnerSeat = match.WinnerSeat;
            net.reason = match.Reason;
            net.resumed = resumed;

            long[] ms = { match.RemainingMs[0], match.RemainingMs[1] };
            if (!match.Finished) ms[match.TurnSeat] = Math.Max(0, ms[match.TurnSeat] - (now - match.TurnStartedMs));
            net.p1Ms = (int)ms[0];
            net.p2Ms = (int)ms[1];

            NetMessage msg = Msg(type);
            msg.match = net;
            m.Client.Send(msg);
        }

        void BroadcastRoom(Room room)
        {
            if (!rooms.ContainsKey(room.Id)) return;

            foreach (Member to in room.Members)
            {
                if (to.Client == null) continue;

                NetRoom net = new NetRoom();
                net.id = room.Id;
                net.title = room.Title;
                net.locked = room.Password.Length > 0;
                net.status = room.Status;
                net.you = to.PublicId;
                net.settings = room.Settings.Clone();
                foreach (Member m in room.Members)
                    net.members.Add(new NetMember { id = m.PublicId, name = m.Name, seat = m.Seat, connected = m.Connected, host = m == room.Host });

                NetMessage msg = Msg(Net.Room);
                msg.room = net;
                to.Client.Send(msg);
            }
        }

        void Broadcast(Room room, NetMessage msg)
        {
            foreach (Member m in room.Members) if (m.Client != null) m.Client.Send(msg);
        }

        NetMessage RoomListMessage()
        {
            NetMessage msg = Msg(Net.RoomList);
            msg.rooms = new List<NetRoomSummary>();
            foreach (Room room in rooms.Values)
            {
                int players = 0;
                foreach (Member m in room.Members) if (m.Seat >= 0) players++;
                msg.rooms.Add(new NetRoomSummary
                {
                    id = room.Id,
                    title = room.Title,
                    host = room.Host != null ? room.Host.Name : "",
                    players = players,
                    spectators = room.SpectatorCount(),
                    status = room.Status,
                    locked = room.Password.Length > 0,
                    settings = room.Settings.Clone()
                });
            }
            return msg;
        }

        void SendRoomList(Client c)
        {
            c.Send(RoomListMessage());
        }

        // 방에 들어가 있지 않고 목록을 보고 있는 사람들에게만 보낸다
        void BroadcastRoomList()
        {
            NetMessage msg = null;
            foreach (Client c in clients)
            {
                if (!c.WantsRoomList || c.Room != null) continue;
                if (msg == null) msg = RoomListMessage();
                c.Send(msg);
            }
        }

        void Error(Client c, string message)
        {
            NetMessage msg = Msg(Net.Error);
            msg.message = message;
            c.Send(msg);
        }

        // 쓰지 않는 묶음 필드는 비워서 보낸다 (JSON 에서 빠진다)
        static NetMessage Msg(string type)
        {
            NetMessage m = new NetMessage(type);
            m.settings = null;
            m.rooms = null;
            m.room = null;
            m.match = null;
            return m;
        }

        // ---------------------------------------------------------
        // 입력 다듬기
        // ---------------------------------------------------------
        static string CleanText(string s, int maxLength)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (char.IsControl(ch)) continue;
                sb.Append(ch);
            }
            string t = sb.ToString().Trim();
            return t.Length > maxLength ? t.Substring(0, maxLength) : t;
        }

        string CleanName(string s, Client c)
        {
            string name = CleanText(s, Net.MaxNameLength);
            if (name.Length == 0) name = "손님" + RandomNumberGenerator.GetInt32(100, 1000);
            return name;
        }

        static bool IsFourDigits(string s)
        {
            if (s.Length != 4) return false;
            foreach (char ch in s) if (ch < '0' || ch > '9') return false;
            return true;
        }

        // 말로 불러 주기 쉬운 4글자 코드 (헷갈리는 0/O, 1/I 는 뺀다)
        string NewRoomId()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            while (true)
            {
                char[] id = new char[4];
                for (int i = 0; i < id.Length; i++) id[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
                string s = new string(id);
                if (!rooms.ContainsKey(s)) return s;
            }
        }

        static string RandomHex(int bytes)
        {
            return Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
        }
    }
}
