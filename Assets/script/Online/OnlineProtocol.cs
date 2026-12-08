using System;
using System.Collections.Generic;

// 온라인 대전에서 게임(클라이언트)과 서버가 주고받는 메시지.
// 이 파일은 Unity 게임과 서버(Server/QuoridorServer)가 같이 컴파일한다. UnityEngine 을 쓰지 않는다.
// 한 메시지는 JSON 한 줄이고, type 에 따라 필요한 필드만 채운다.
//
// 좌석: 0 = Player 1 (아래쪽에서 시작), 1 = Player 2 (위쪽에서 시작), -1 = 관전
// 행동: QuoridorBoard 의 행동 번호 (0~139)
namespace QuoridorOnline
{
    public static class Net
    {
        public const int DefaultPort = 5300;
        public const string WebSocketPath = "/ws";

        public const int MaxNameLength = 16;
        public const int MaxTitleLength = 30;
        public const int MaxChatLength = 120;
        public const int MaxMessageBytes = 4096;
        public const int ReconnectGraceSeconds = 60; // 끊겨도 이 시간 안에 돌아오면 같은 자리로 이어진다
        public const int MaxSpectators = 8;

        // 클라이언트 → 서버
        public const string Hello = "hello";         // name
        public const string Rooms = "rooms";         // 공개 방 목록 구독
        public const string Create = "create";       // title, password, settings
        public const string Join = "join";           // roomId, password, spectate
        public const string Resume = "resume";       // roomId, token (끊긴 뒤 같은 자리로)
        public const string Leave = "leave";
        public const string Sit = "sit";             // 관전자가 빈자리에 앉기
        public const string Settings = "settings";   // 방장: settings
        public const string Start = "start";         // 방장: 시작 / 재대결
        public const string Act = "act";             // action, ply
        public const string Resign = "resign";
        public const string Sync = "sync";           // 지금 판 전체를 다시 달라
        public const string Chat = "chat";           // text (서버가 name, seat 을 붙여 방 전체에 돌려준다)
        public const string Kick = "kick";           // 방장: memberId
        public const string Ping = "ping";

        // 서버 → 클라이언트
        public const string Welcome = "welcome";     // name (서버가 다듬은 닉네임)
        public const string RoomList = "roomList";   // rooms
        public const string Joined = "joined";       // roomId, token
        public const string Room = "room";           // room
        public const string Left = "left";           // message (방에서 나옴 / 강퇴 / 방 사라짐)
        public const string MatchStart = "matchStart"; // match
        public const string Move = "move";           // seat, action, ply, p1Ms, p2Ms, turnSeat
        public const string MatchState = "matchState"; // match (sync 의 답)
        public const string GameOver = "gameOver";   // winnerSeat, reason, p1Ms, p2Ms
        public const string Error = "error";         // message
        public const string Pong = "pong";

        public const string StatusWaiting = "waiting";
        public const string StatusPlaying = "playing";
        public const string StatusEnded = "ended";
    }

    // 방 설정. 방장이 대기 중에 바꾸고 양쪽에 똑같이 적용된다.
    [Serializable]
    public class NetRoomSettings
    {
        public int timeMinutes = 5;        // 한 사람당 제한 시간 (1~60분)
        public int firstPlayer = 0;        // 선공: 0 = 무작위, 1 = 방장(Player 1), 2 = 참가자(Player 2)
        public bool allowHints = false;    // 대전 중 H 키(강화학습 AI 추천) 허용. 한쪽만 쓰면 불공평하므로 방 전체 설정
        public bool allowSpectators = true;

        public NetRoomSettings Clone()
        {
            return new NetRoomSettings { timeMinutes = timeMinutes, firstPlayer = firstPlayer, allowHints = allowHints, allowSpectators = allowSpectators };
        }

        public void Sanitize()
        {
            if (timeMinutes < 1) timeMinutes = 1;
            if (timeMinutes > 60) timeMinutes = 60;
            if (firstPlayer < 0 || firstPlayer > 2) firstPlayer = 0;
        }
    }

    // 공개 방 목록의 한 줄 (비밀번호는 담지 않는다)
    [Serializable]
    public class NetRoomSummary
    {
        public string id = "";
        public string title = "";
        public string host = "";
        public int players;
        public int spectators;
        public string status = "";
        public bool locked;
        public NetRoomSettings settings = new NetRoomSettings();
    }

    [Serializable]
    public class NetMember
    {
        public string id = "";     // 공개 ID (재접속 토큰과 다르다)
        public string name = "";
        public int seat = -1;      // 0, 1 또는 -1(관전)
        public bool connected = true;
        public bool host;
    }

    [Serializable]
    public class NetRoom
    {
        public string id = "";
        public string title = "";
        public bool locked;
        public string status = "";
        public string you = "";    // 받는 사람의 공개 ID
        public NetRoomSettings settings = new NetRoomSettings();
        public List<NetMember> members = new List<NetMember>();
    }

    // 한 판의 전체 상태. 시작할 때, 그리고 다시 연결했을 때 받는다.
    [Serializable]
    public class NetMatch
    {
        public string matchId = "";
        public int yourSeat = -1;
        public string p1Name = "";
        public string p2Name = "";
        public int firstSeat;                  // 선공 좌석
        public int timeSeconds = 300;          // 한 사람당 제한 시간
        public bool allowHints;
        public List<int> actions = new List<int>(); // 지금까지 둔 수 (선공부터 번갈아)
        public int turnSeat;                   // 지금 둘 차례
        public int p1Ms;                       // 남은 시간 (밀리초)
        public int p2Ms;
        public bool finished;
        public int winnerSeat = -1;
        public string reason = "";
        public bool resumed;                   // 다시 연결해서 받은 것
    }

    [Serializable]
    public class NetMessage
    {
        public string type = "";

        public string name = "";
        public string title = "";
        public string password = "";
        public string roomId = "";
        public string token = "";
        public string text = "";
        public string message = "";
        public string memberId = "";
        public bool spectate;

        public int action = -1;
        public int ply = -1;       // 이 수가 몇 번째 수인가 (0부터). 중복·순서 어긋남을 걸러낸다
        public int seat = -1;
        public int turnSeat = -1;
        public int winnerSeat = -1;
        public int p1Ms;
        public int p2Ms;
        public string reason = "";

        public NetRoomSettings settings = new NetRoomSettings();
        public List<NetRoomSummary> rooms = new List<NetRoomSummary>();
        public NetRoom room = new NetRoom();
        public NetMatch match = new NetMatch();

        public NetMessage() { }
        public NetMessage(string type) { this.type = type; }
    }

    // 게임 종료 사유 (기록과 화면에 그대로 쓴다)
    public static class NetReason
    {
        public const string Goal = "목표 도달";
        public const string Timeout = "시간 초과";
        public const string Resign = "항복";
        public const string Disconnected = "상대 연결 끊김";
        public const string Left = "상대 퇴장";
    }
}
