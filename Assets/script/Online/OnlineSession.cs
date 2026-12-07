using QuoridorOnline;

// 씬이 바뀌어도 유지되는 온라인 대전 상태.
// 로비에서 Begin 을 부르고 게임 씬을 열면, GameManager 가 온라인 모드로 시작한다.
public static class OnlineSession
{
    // 지금 열려 있는(또는 곧 열릴) 게임 씬이 온라인 대전인가
    public static bool InMatch { get; private set; }
    public static NetMatch Match { get; private set; }

    // 메인 메뉴가 열릴 때 로비(대기실)를 바로 띄울지
    public static bool OpenLobbyOnMenu;

    // 이 PC 의 좌석 (0 = Player 1, 1 = Player 2, -1 = 관전)
    public static int LocalSeat { get { return (InMatch && Match != null) ? Match.yourSeat : -1; } }

    // 이 PC 가 조종하는 플레이어 번호 (1 또는 2, 관전이면 0)
    public static int LocalPlayer { get { return LocalSeat + 1; } }

    public static bool AllowHints { get { return InMatch && Match != null && Match.allowHints && LocalSeat >= 0; } }

    public static void Begin(NetMatch match)
    {
        Match = match;
        InMatch = match != null;
        if (InMatch) GameManager.SelectMode = GameManager.GameMode.ONLINE;
    }

    public static void End()
    {
        InMatch = false;
    }

    // 플레이어 번호(1/2)의 닉네임. 온라인이 아니면 "Player N"
    public static string NameOf(int player)
    {
        if (InMatch && Match != null)
        {
            string name = player == 1 ? Match.p1Name : Match.p2Name;
            if (!string.IsNullOrEmpty(name)) return name;
        }
        return "Player " + player;
    }
}
