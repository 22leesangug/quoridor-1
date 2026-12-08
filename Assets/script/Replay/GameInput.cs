using UnityEngine;

// PlayerMovement 가 키 입력을 받는 단일 통로.
// "이번 프레임에 이 플레이어가 이 키를 눌렀는가"만 답한다.
public interface IGameInputSource
{
    bool GetKeyDown(KeyCode key, int player);

    // 이동 화살표 클릭용 마우스 버튼 (리플레이에서는 항상 false)
    bool GetMouseButtonDown(int button, int player);

    // 리플레이에서만: 로그에 저장된 "화살표 클릭" 한 번을 꺼낸다
    bool TryGetRecordedClick(int player, out int cellX, out int cellY);
}

public static class GameInput
{
    private static IGameInputSource current;

    public static IGameInputSource Current
    {
        get
        {
            if (current == null) current = new KeyboardInputSource();
            return current;
        }
    }

    public static bool GetKeyDown(KeyCode key, int player)
    {
        return Current.GetKeyDown(key, player);
    }

    public static bool GetMouseButtonDown(int button, int player)
    {
        return Current.GetMouseButtonDown(button, player);
    }

    public static bool TryGetRecordedClick(int player, out int cellX, out int cellY)
    {
        return Current.TryGetRecordedClick(player, out cellX, out cellY);
    }

    public static void UseKeyboard()
    {
        current = new KeyboardInputSource();
    }

    // 온라인 대전: 이 PC 가 조종하는 플레이어(1 또는 2, 관전이면 0)의 키만 받는다
    public static void UseOnline(int localPlayer)
    {
        current = new OnlineInputSource(localPlayer);
    }

    public static ReplayInputSource UseReplay()
    {
        ReplayInputSource source = new ReplayInputSource();
        current = source;
        return source;
    }
}

// 실제 키보드. 눌린 키는 로그에도 기록한다.
// PlayerMovement 는 자기 턴 / 일시정지 아님 / 게임 진행 중일 때만 키를 조회하므로,
// 여기서 기록되는 키는 게임이 실제로 처리한 키뿐이다.
public class KeyboardInputSource : IGameInputSource
{
    public bool GetKeyDown(KeyCode key, int player)
    {
        if (!Input.GetKeyDown(key)) return false;
        ReplayRecorder.RecordKey(key, player);
        return true;
    }

    // 클릭은 어느 칸을 눌렀는지 알아야 하므로, 칸이 정해진 뒤 PlayerMovement 가 RecordClick 으로 기록한다
    public bool GetMouseButtonDown(int button, int player)
    {
        return Input.GetMouseButtonDown(button);
    }

    public bool TryGetRecordedClick(int player, out int cellX, out int cellY)
    {
        cellX = cellY = -1;
        return false;
    }
}

// 온라인 대전: 내 플레이어의 키만 키보드에서 읽고, 상대 플레이어의 키는 항상 "안 눌림"이다
// (상대의 수는 서버에서 받아 PlayerMovement.ApplyNetworkAction 으로 둔다).
// 화면 분할이 아니므로 어느 자리든 WASD 와 방향키를 둘 다 쓸 수 있다.
public class OnlineInputSource : IGameInputSource
{
    private readonly int localPlayer;

    public OnlineInputSource(int localPlayer)
    {
        this.localPlayer = localPlayer;
    }

    bool Accepts(int player)
    {
        if (player != localPlayer) return false;
        GameManager gm = GameManager.Instance;
        if (OnlineMatch.ChatOpen) return false;  // 채팅을 치는 중
        return gm == null || !gm.inputBlocked;   // 메뉴가 열려 있음
    }

    public bool GetKeyDown(KeyCode key, int player)
    {
        if (!Accepts(player)) return false;
        if (!Input.GetKeyDown(key) && !Input.GetKeyDown(Alternate(key))) return false;
        ReplayRecorder.RecordKey(key, player); // 로그에는 게임이 물어본 키로 남긴다
        return true;
    }

    // 같은 방향의 다른 키 (WASD ↔ 방향키). 방향 키가 아니면 자기 자신
    static KeyCode Alternate(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.W: return KeyCode.UpArrow;
            case KeyCode.S: return KeyCode.DownArrow;
            case KeyCode.A: return KeyCode.LeftArrow;
            case KeyCode.D: return KeyCode.RightArrow;
            case KeyCode.UpArrow: return KeyCode.W;
            case KeyCode.DownArrow: return KeyCode.S;
            case KeyCode.LeftArrow: return KeyCode.A;
            case KeyCode.RightArrow: return KeyCode.D;
        }
        return key;
    }

    public bool GetMouseButtonDown(int button, int player)
    {
        return Accepts(player) && Input.GetMouseButtonDown(button);
    }

    public bool TryGetRecordedClick(int player, out int cellX, out int cellY)
    {
        cellX = cellY = -1;
        return false;
    }
}

// 리플레이: 저장된 키를 하나씩 공급한다. 한 번 읽히면 사라진다.
public class ReplayInputSource : IGameInputSource
{
    private KeyCode pendingKey = KeyCode.None;
    private int pendingPlayer;
    private int pendingCellX, pendingCellY;

    public bool Consumed { get; private set; }

    public void Feed(KeyCode key, int player)
    {
        pendingKey = key;
        pendingPlayer = player;
        Consumed = false;
    }

    // 저장된 화살표 클릭 (key 는 Mouse0)
    public void FeedClick(int player, int cellX, int cellY)
    {
        pendingKey = KeyCode.Mouse0;
        pendingPlayer = player;
        pendingCellX = cellX;
        pendingCellY = cellY;
        Consumed = false;
    }

    public void Clear()
    {
        pendingKey = KeyCode.None;
    }

    public bool GetMouseButtonDown(int button, int player)
    {
        return false; // 리플레이 중에는 실제 마우스로 말을 움직일 수 없다
    }

    public bool TryGetRecordedClick(int player, out int cellX, out int cellY)
    {
        cellX = pendingCellX;
        cellY = pendingCellY;
        if (pendingKey != KeyCode.Mouse0 || player != pendingPlayer) return false;
        pendingKey = KeyCode.None;
        Consumed = true;
        return true;
    }

    public bool GetKeyDown(KeyCode key, int player)
    {
        if (pendingKey == KeyCode.None || key != pendingKey || player != pendingPlayer) return false;
        pendingKey = KeyCode.None;
        Consumed = true;
        return true;
    }
}
