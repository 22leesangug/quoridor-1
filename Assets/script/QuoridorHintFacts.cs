using System.Text;
using QuoridorAI;

// AI 추천 수의 근거가 되는 "계산된 사실" 묶음.
// 설명 문장은 이 사실만으로 만든다 (LLM 에게도 이것만 넘긴다. 보드를 직접 해석하게 하지 않는다).
public class QuoridorHintFacts
{
    public string actionText;   // 예: "말을 앞으로 이동", "가로 벽 설치"
    public bool isWall;

    public int myBefore, myAfter;     // 내 목표까지 최단 거리 (수를 두기 전 / 둔 뒤)
    public int oppBefore, oppAfter;   // 상대 목표까지 최단 거리
    public int myWalls, oppWalls;     // 수를 둔 뒤의 남은 벽 수

    public bool Wins { get { return !isWall && myAfter == 0; } }

    // before: 지금 보드, after: 추천 수를 적용한 보드 (player = 추천을 받는 쪽)
    public static QuoridorHintFacts Build(QuoridorBoard before, QuoridorBoard after, int player, int action, string actionText)
    {
        int opp = 1 - player;

        QuoridorHintFacts f = new QuoridorHintFacts();
        f.actionText = actionText;
        f.isWall = !QuoridorBoard.IsPawnAction(action);
        f.myBefore = before.ShortestPath(player);
        f.oppBefore = before.ShortestPath(opp);
        f.myAfter = after.ShortestPath(player);
        f.oppAfter = after.ShortestPath(opp);
        f.myWalls = after.wallsLeft[player];
        f.oppWalls = after.wallsLeft[opp];
        return f;
    }

    // LLM 없이도 항상 보여줄 수 있는 설명 (오프라인 / API 키 없음 / 응답 실패 시 그대로 사용)
    public string TemplateSentence()
    {
        if (Wins) return "이 수로 목표 줄에 도착해 승리합니다.";

        if (!isWall)
        {
            if (myAfter < myBefore)
                return "목표까지 " + myBefore + "칸에서 " + myAfter + "칸으로 줄어듭니다. (상대는 " + oppAfter + "칸 남음)";
            return "목표까지 거리는 " + myAfter + "칸 그대로지만, AI가 고른 위치입니다. (상대는 " + oppAfter + "칸 남음)";
        }

        int oppDetour = oppAfter - oppBefore;
        int myDetour = myAfter - myBefore;

        string text = (oppDetour > 0)
            ? "상대가 " + oppDetour + "칸 더 돌아가야 합니다. (" + oppBefore + "칸 → " + oppAfter + "칸)"
            : "당장 상대의 거리는 그대로지만, 길을 미리 좁혀 두는 벽입니다.";
        if (myDetour > 0) text += " 내 길도 " + myDetour + "칸 늘어납니다.";
        return text;
    }

    // LLM 에 넘길 사실 목록
    public string ToPrompt()
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("추천 수: ").Append(actionText).Append('\n');
        sb.Append("[계산된 사실]\n");
        sb.Append("- 내 목표까지 최단 거리: 두기 전 ").Append(myBefore).Append("칸, 둔 뒤 ").Append(myAfter).Append("칸\n");
        sb.Append("- 상대 목표까지 최단 거리: 두기 전 ").Append(oppBefore).Append("칸, 둔 뒤 ").Append(oppAfter).Append("칸\n");
        sb.Append("- 이 수를 둔 뒤 남는 벽: 나 ").Append(myWalls).Append("개, 상대 ").Append(oppWalls).Append("개\n");
        sb.Append("- 이 수를 둔 다음은 상대 차례\n");
        if (Wins) sb.Append("- 이 수로 내 말이 목표 줄에 도착해 바로 승리\n");
        return sb.ToString();
    }
}
