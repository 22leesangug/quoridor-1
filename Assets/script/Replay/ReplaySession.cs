// 씬이 바뀌어도 유지되는 리플레이 상태.
// Game Record 화면에서 Begin 을 부르고 게임 씬을 열면, GameManager 가 리플레이 모드로 시작한다.
public static class ReplaySession
{
    public static bool IsReplaying { get; private set; }
    public static ReplayData Data { get; private set; }

    // 씬을 연 직후 이 턴까지 빠르게 재생한다 (0 이면 처음부터)
    public static int TargetTurn;

    // 씬을 연 뒤 자동으로 재생을 시작할지
    public static bool AutoPlay = true;

    // 재생 배속 (씬을 다시 열어도 유지)
    public static float Speed = 1f;

    public static void Begin(ReplayData data)
    {
        Data = data;
        IsReplaying = data != null;
        TargetTurn = 0;
        AutoPlay = true;
        Speed = 1f;
    }

    // 이전 턴으로 갈 때: 씬을 다시 열고 처음부터 해당 턴까지 빠르게 재생
    public static void PrepareSeek(int turn)
    {
        TargetTurn = turn;
        AutoPlay = false;
    }

    public static void End()
    {
        IsReplaying = false;
        Data = null;
        TargetTurn = 0;
    }
}
