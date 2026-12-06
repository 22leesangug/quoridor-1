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
