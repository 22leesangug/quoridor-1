using UnityEngine;

// PlayerMovement 가 키 입력을 받는 단일 통로.
// "이번 프레임에 이 플레이어가 이 키를 눌렀는가"만 답한다.
public interface IGameInputSource
{
    bool GetKeyDown(KeyCode key, int player);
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
}

// 리플레이: 저장된 키를 하나씩 공급한다. 한 번 읽히면 사라진다.
public class ReplayInputSource : IGameInputSource
{
    private KeyCode pendingKey = KeyCode.None;
    private int pendingPlayer;

    public bool Consumed { get; private set; }

    public void Feed(KeyCode key, int player)
    {
        pendingKey = key;
        pendingPlayer = player;
        Consumed = false;
    }

    public void Clear()
    {
        pendingKey = KeyCode.None;
    }

    public bool GetKeyDown(KeyCode key, int player)
    {
        if (pendingKey == KeyCode.None || key != pendingKey || player != pendingPlayer) return false;
        pendingKey = KeyCode.None;
        Consumed = true;
        return true;
    }
}
