using System;
using System.Collections.Generic;
using QuoridorAI;

// AI 코치의 평가 모델 (순수 계산, 화면·저장과 무관).
//
// 평가 방식
//  - 수읽기 봇(QuoridorSearchBot, 알파-베타 탐색)으로 각 후보 수를 SearchDepth 수 앞까지 읽어 형세를 구한다.
//    후보 = 말 이동 전부 + 상대를 가장 많이 돌아가게 하는 벽 WallCandidates 개 + 실제로 둔 수.
//  - 형세 = (상대의 최단 거리 - 내 최단 거리) + 남은 벽 수 차이 (벽 한 개 = WallWeight 칸), 칸 단위.
//  - 둔 수의 값과 최선의 값의 차이가 손해(칸)이고, 손해 크기로 판정을 붙인다.
//
// 강화학습 모델은 "어느 수를 둘지"만 알려 주고 이유를 숫자로 내놓지 않으므로,
// 판정과 설명은 이 계산 모델로 하고 강화학습 AI 의 선택은 참고로 나란히 보여 준다.
public static class CoachEngine
{
    public const float WinValue = 1000f;
    public const int SearchDepth = 4;       // 몇 수 앞까지 읽는가 (나-상대-나-상대)
    public const int WallCandidates = 10;   // 한 국면에서 따져 볼 벽의 수
    public const float WallWeight = 1f;     // 남은 벽 한 개의 가치 (칸)
    const float BestTolerance = 0.05f;
    const float ForcedLoss = 6f;            // 승리를 놓치거나 상대 도착을 허용했을 때의 손해

    public static readonly string[] VerdictNames = { "탁월", "최선", "훌륭", "좋음", "부정확", "실수", "블런더" };
    public static readonly string[] VerdictSymbols = { "!!", "★", "◎", "○", "?!", "?", "??" };

    public static string VerdictName(int verdict) { return VerdictNames[Clamp(verdict, 0, 6)]; }
    public static string VerdictSymbol(int verdict) { return VerdictSymbols[Clamp(verdict, 0, 6)]; }

    public static string TagTitle(CoachTag tag)
    {
        switch (tag)
        {
            case CoachTag.SlowMove: return "돌아가는 이동";
            case CoachTag.MissedWall: return "벽 타이밍 놓침";
            case CoachTag.WeakWall: return "효과 약한 벽";
            case CoachTag.NeedlessWall: return "불필요한 벽";
            case CoachTag.SelfBlock: return "내 길을 막는 벽";
            case CoachTag.MissedWin: return "승리 기회 놓침";
            case CoachTag.LetWin: return "상대 도착 허용";
        }
        return "";
    }

    public static string TagAdvice(CoachTag tag)
    {
        switch (tag)
        {
            case CoachTag.SlowMove: return "이동하기 전에 목표까지 가장 짧은 길을 먼저 확인하기";
            case CoachTag.MissedWall: return "상대가 나보다 빠르면 전진보다 벽으로 먼저 늦추기";
            case CoachTag.WeakWall: return "벽은 상대가 가장 많이 돌아가야 하는 자리에 놓기";
            case CoachTag.NeedlessWall: return "내가 앞서 있을 때는 벽을 아끼고 전진하기";
            case CoachTag.SelfBlock: return "벽을 놓기 전에 내 최단 경로가 늘어나지 않는지 확인하기";
            case CoachTag.MissedWin: return "목표 줄까지 한 칸이면 바로 도착하기";
            case CoachTag.LetWin: return "상대가 한 칸 남았으면 반드시 벽으로 막기";
        }
        return "";
    }

    // ---------------------------------------------------------
    // 행동 로그 → 보드
    // ---------------------------------------------------------
    public static QuoridorBoard ToBoard(BoardSnapshot s)
    {
        QuoridorBoard b = new QuoridorBoard();
        b.ClearWalls();
        b.SetPawn(0, s.p1x, s.p1y);
        b.SetPawn(1, s.p2x, s.p2y);
        b.wallsLeft[0] = s.p1Walls;
        b.wallsLeft[1] = s.p2Walls;
        foreach (WallInfo w in s.walls)
            b.AddWallUnchecked(w.horizontal, QuoridorBoard.WorldToWallIndex(w.x), QuoridorBoard.WorldToWallIndex(w.z));
        return b;
    }

    public static QuoridorBoard Clone(QuoridorBoard src)
    {
        QuoridorBoard b = new QuoridorBoard();
        b.pawnX[0] = src.pawnX[0]; b.pawnX[1] = src.pawnX[1];
        b.pawnY[0] = src.pawnY[0]; b.pawnY[1] = src.pawnY[1];
        b.wallsLeft[0] = src.wallsLeft[0]; b.wallsLeft[1] = src.wallsLeft[1];
        Array.Copy(src.hWall, b.hWall, src.hWall.Length);
        Array.Copy(src.vWall, b.vWall, src.vWall.Length);
        Array.Copy(src.hBlock, b.hBlock, src.hBlock.Length);
        Array.Copy(src.vBlock, b.vBlock, src.vBlock.Length);
        return b;
    }

    // 턴 전후의 보드 요약을 비교해 그 턴에 둔 행동 번호를 구한다 (알 수 없으면 -1)
    public static int DeriveAction(QuoridorBoard before, BoardSnapshot beforeSnap, BoardSnapshot afterSnap, int player)
    {
        int me = player - 1;

        if (afterSnap.walls.Count > beforeSnap.walls.Count)
        {
            WallInfo w = afterSnap.walls[afterSnap.walls.Count - 1];
            int wx = QuoridorBoard.WorldToWallIndex(w.x);
            int wy = QuoridorBoard.WorldToWallIndex(w.z);
            if (wx < 0 || wx >= QuoridorBoard.WallGrid || wy < 0 || wy >= QuoridorBoard.WallGrid) return -1;
            return QuoridorBoard.EncodeWall(w.horizontal, wx, wy);
        }

        int tx = (player == 1) ? afterSnap.p1x : afterSnap.p2x;
        int ty = (player == 1) ? afterSnap.p1y : afterSnap.p2y;
        if (tx == before.pawnX[me] && ty == before.pawnY[me]) return -1;

        List<QuoridorBoard.PawnMove> moves = new List<QuoridorBoard.PawnMove>();
        before.GetPawnMoves(me, moves);
        foreach (QuoridorBoard.PawnMove m in moves) if (m.x == tx && m.y == ty) return m.action;
        return -1;
    }

    // 이 게임에서 복기할 플레이어 (사람이 직접 둔 쪽)
    public static bool IsReviewedPlayer(ReplayData data, int player)
    {
        if (data.mode == "PVE") return player == 1;
        if (data.mode == "ONLINE" && data.localPlayer > 0) return player == data.localPlayer;
        return true;
    }

    // ---------------------------------------------------------
    // 수 평가
    // ---------------------------------------------------------
    [ThreadStatic] static QuoridorSearchBot searchBot; // 복기는 백그라운드 스레드에서도 돈다
    [ThreadStatic] static int[] candidateBuffer;

    static QuoridorSearchBot Bot()
    {
        if (searchBot == null)
        {
            searchBot = new QuoridorSearchBot(1);
            candidateBuffer = new int[QuoridorBoard.ActionCount];
        }
        searchBot.depth = SearchDepth;
        searchBot.maxWallCandidates = WallCandidates;
        searchBot.wallValue = (int)Math.Round(WallWeight * QuoridorSearchBot.ScorePerStep);
        return searchBot;
    }

    // 봇의 점수를 칸 단위 값으로 바꾼다. 탐색 범위 안에서 승패가 확정되면 ±WinValue
    static float ToValue(int score)
    {
        if (QuoridorSearchBot.IsWinScore(score)) return WinValue;
        if (QuoridorSearchBot.IsLossScore(score)) return -WinValue;
        return score / (float)QuoridorSearchBot.ScorePerStep;
    }

    // me 가 둘 차례인 보드에서 후보 수들의 값을 구한다 (값이 큰 순서로 정렬).
    // 후보는 수읽기 봇이 따져 보는 수(말 이동 전부 + 효과가 큰 벽)이고, include 로 준 수(실제로 둔 수)는 항상 넣는다.
    public static List<CoachOption> Evaluate(QuoridorBoard board, int me, int include = -1)
    {
        QuoridorSearchBot bot = Bot();
        int[] buffer = candidateBuffer;
        QuoridorBoard work = Clone(board); // 봇은 보드를 둬 보고 되돌린다. 원본은 건드리지 않는다

        bool[] legal = new bool[QuoridorBoard.ActionCount];
        work.GetLegalActions(me, legal);

        int count = bot.ListCandidates(work, me, buffer);
        bool[] added = new bool[QuoridorBoard.ActionCount];
        List<CoachOption> options = new List<CoachOption>();

        for (int i = 0; i <= count; i++)
        {
            int a = i < count ? buffer[i] : include;
            if (a < 0 || a >= legal.Length || !legal[a] || added[a]) continue;
            added[a] = true;
            options.Add(new CoachOption { action = a, value = ToValue(bot.ScoreAction(work, me, a)) });
        }

        // 값이 같으면 말 이동을 앞에 둔다 (벽을 아끼는 쪽을 최선으로 본다)
        options.Sort((x, y) =>
        {
            int c = y.value.CompareTo(x.value);
            return c != 0 ? c : x.action.CompareTo(y.action);
        });
        return options;
    }

    // 이 수로 바로 목표 줄에 도착하는가
    static bool WinsNow(QuoridorBoard before, int me, int action)
    {
        int tx, ty;
        return QuoridorBoard.IsPawnAction(action) && before.TryGetPawnTarget(me, action, out tx, out ty) && ty == QuoridorBoard.GoalRow(me);
    }

    // 이 보드에서 player 가 다음 수에 바로 도착할 수 있는가
    static bool CanArriveNow(QuoridorBoard board, int player)
    {
        List<QuoridorBoard.PawnMove> moves = new List<QuoridorBoard.PawnMove>(8);
        board.GetPawnMoves(player, moves);
        int goal = QuoridorBoard.GoalRow(player);
        foreach (QuoridorBoard.PawnMove m in moves) if (m.y == goal) return true;
        return false;
    }

    // ---------------------------------------------------------
    // 한 수 복기
    // ---------------------------------------------------------
    public static CoachDecision ReviewDecision(QuoridorBoard before, int player, int action)
    {
        int me = player - 1, opp = 1 - me;

        List<CoachOption> options = Evaluate(before, me, action);
        CoachOption taken = null;
        foreach (CoachOption o in options) if (o.action == action) { taken = o; break; }
        if (taken == null || options.Count == 0) return null;

        // 바로 도착하는 수가 있으면 그것을 최선으로 꼽는다 (이기는 수끼리는 값이 같다)
        for (int i = 1; i < options.Count && options[i].value >= WinValue - 1f; i++)
        {
            if (!WinsNow(before, me, options[i].action) || WinsNow(before, me, options[0].action)) continue;
            CoachOption win = options[i];
            options.RemoveAt(i);
            options.Insert(0, win);
            break;
        }

        CoachOption best = options[0];
        float secondBest = float.MinValue; // 둔 수를 뺀 나머지 중 최고
        foreach (CoachOption o in options)
            if (o.action != action) { secondBest = o.value; break; }

        CoachDecision d = new CoachDecision();
        d.player = player;
        d.action = action;
        d.takenLabel = ActionLabel(before, me, action);
        d.valueTaken = taken.value;
        d.valueBest = best.value;

        d.myBefore = before.ShortestPath(me);
        d.oppBefore = before.ShortestPath(opp);
        d.myWalls = before.wallsLeft[me];
        d.oppWalls = before.wallsLeft[opp];

        QuoridorBoard afterTaken = Clone(before);
        afterTaken.Apply(me, action);
        d.myAfter = afterTaken.ShortestPath(me);
        d.oppAfter = afterTaken.ShortestPath(opp);

        // 손해
        CoachTag forced = CoachTag.None;
        bool hopeless = false;
        bool bestWins = best.value >= WinValue - 1f, takenWins = taken.value >= WinValue - 1f;
        bool bestLoses = best.value <= -WinValue + 1f, takenLoses = taken.value <= -WinValue + 1f;
        if (bestWins && !takenWins)
        {
            // 이기는 길을 놓쳤다. 한 수에 도착할 수 있었으면 따로 표시한다
            d.loss = ForcedLoss;
            if (WinsNow(before, me, best.action)) forced = CoachTag.MissedWin;
        }
        else if (takenLoses && !bestLoses)
        {
            // 막을 수 있던 패배. 상대가 바로 다음 수에 도착하면 따로 표시한다
            d.loss = ForcedLoss;
            if (CanArriveNow(afterTaken, opp)) forced = CoachTag.LetWin;
        }
        else if (takenLoses) { d.loss = 0f; hopeless = true; }
        else if (takenWins) d.loss = 0f; // 이기는 수끼리는 차이를 두지 않는다
        else d.loss = Math.Min(ForcedLoss, Math.Max(0f, best.value - taken.value));

        d.isBest = d.loss <= BestTolerance;
        if (d.isBest) { d.loss = 0f; best = taken; }

        d.bestAction = best.action;
        d.bestLabel = ActionLabel(before, me, best.action);
        QuoridorBoard afterBest = Clone(before);
        afterBest.Apply(me, best.action);
        d.bestMyAfter = afterBest.ShortestPath(me);
        d.bestOppAfter = afterBest.ShortestPath(opp);

        for (int i = 0; i < options.Count && i < 3; i++)
        {
            options[i].label = ActionLabel(before, me, options[i].action);
            d.top.Add(options[i]);
        }

        // 탁월: 최선이면서 차선보다 2칸 이상 좋은 유일한 수 (벽이거나, 그 수가 아니면 지는 경우)
        bool isWall = !QuoridorBoard.IsPawnAction(action);
        bool onlyMove = secondBest > float.MinValue && taken.value - secondBest >= 2f;
        bool savesGame = secondBest <= -WinValue + 1f && taken.value > -WinValue + 1f;
        bool brilliant = d.isBest && !hopeless && taken.value < WinValue - 1f &&
                         ((isWall && onlyMove && d.oppAfter - d.oppBefore >= 3) || savesGame);

        d.verdict = (int)VerdictOf(d.loss, d.isBest, brilliant);
        d.accuracy = AccuracyOf(d.loss);
        d.tag = (int)(forced != CoachTag.None ? forced : Classify(d, isWall));

        Describe(d, isWall, brilliant, hopeless, savesGame);
        return d;
    }

    public static CoachVerdict VerdictOf(float loss, bool isBest, bool brilliant)
    {
        if (loss >= 4f) return CoachVerdict.Blunder;
        if (loss >= 2f) return CoachVerdict.Mistake;
        if (loss >= 1f) return CoachVerdict.Inaccuracy;
        if (brilliant) return CoachVerdict.Brilliant;
        if (isBest) return CoachVerdict.Best;
        if (loss < 0.5f) return CoachVerdict.Excellent;
        return CoachVerdict.Good;
    }

    // 손해 2칸(실수 문턱)에서 약 61점, 4칸(블런더 문턱)에서 약 37점
    public static float AccuracyOf(float loss)
    {
        return 100f * (float)Math.Exp(-0.25 * loss);
    }

    static CoachTag Classify(CoachDecision d, bool isWall)
    {
        if (d.loss < 1f) return CoachTag.None;

        bool bestIsWall = !QuoridorBoard.IsPawnAction(d.bestAction);
        if (!isWall) return bestIsWall ? CoachTag.MissedWall : CoachTag.SlowMove;

        if (d.myAfter - d.myBefore > d.oppAfter - d.oppBefore) return CoachTag.SelfBlock;
        return bestIsWall ? CoachTag.WeakWall : CoachTag.NeedlessWall;
    }

    // ---------------------------------------------------------
    // 문장
    // ---------------------------------------------------------
    static void Describe(CoachDecision d, bool isWall, bool brilliant, bool hopeless, bool savesGame)
    {
        // 상황
        int lead = d.oppBefore - d.myBefore;
        string race = lead > 0 ? "내가 " + lead + "칸 앞서 있습니다" : (lead < 0 ? "상대가 " + (-lead) + "칸 앞서 있습니다" : "거리가 같습니다");
        d.situation = "목표까지 나 " + d.myBefore + "칸 · 상대 " + d.oppBefore + "칸 (" + race + "). 남은 벽 나 " +
                      d.myWalls + "개 · 상대 " + d.oppWalls + "개.";

        // 둔 수가 바꾼 것
        if (d.valueTaken >= WinValue - 1f && d.myAfter == 0)
        {
            d.reasoning = "이 수로 목표 줄에 도착해 승리했습니다.";
        }
        else if (isWall)
        {
            int oppGain = d.oppAfter - d.oppBefore, myGain = d.myAfter - d.myBefore;
            d.reasoning = oppGain > 0
                ? "이 벽으로 상대의 길이 " + d.oppBefore + "칸에서 " + d.oppAfter + "칸으로 " + oppGain + "칸 늘었습니다."
                : "이 벽은 상대의 최단 거리(" + d.oppBefore + "칸)를 바꾸지 못했습니다.";
            if (myGain > 0) d.reasoning += " 내 길도 " + myGain + "칸 늘었습니다.";
        }
        else
        {
            if (d.myAfter < d.myBefore) d.reasoning = "이 이동으로 내 거리가 " + d.myBefore + "칸에서 " + d.myAfter + "칸으로 줄었습니다.";
            else if (d.myAfter == d.myBefore) d.reasoning = "이 이동으로는 내 거리(" + d.myAfter + "칸)가 줄지 않았습니다.";
            else d.reasoning = "이 이동으로 내 거리가 " + d.myBefore + "칸에서 " + d.myAfter + "칸으로 늘었습니다.";
        }

        // 정당성
        string lossText = d.loss.ToString("0.#");
        if (hopeless)
        {
            d.justification = "코치가 읽은 범위에서는 어떤 수를 두어도 상대의 도착을 막을 수 없었습니다.";
            d.note = "막을 수 없는 상황";
        }
        else if (brilliant)
        {
            d.justification = savesGame
                ? "탁월한 수입니다. 이 수가 아니면 상대의 도착을 막을 수 없었습니다."
                : "탁월한 수입니다. 다른 어떤 수보다 2칸 이상 이득인 유일한 자리였습니다.";
            d.note = savesGame ? "패배를 막은 유일한 수" : "유일하게 좋은 벽";
        }
        else if (d.isBest)
        {
            d.justification = "정당한 선택입니다. 코치가 꼽은 최선과 같습니다.";
            d.note = "최선의 수";
        }
        else if (d.Tag == CoachTag.MissedWin)
        {
            d.justification = d.takenLabel + " 대신 " + d.bestLabel + "(으)로 바로 이길 수 있었습니다.";
            d.note = "승리 기회를 놓침";
        }
        else if (d.Tag == CoachTag.LetWin)
        {
            d.justification = "상대가 다음 수에 목표 줄에 도착합니다. " + d.bestLabel + "(으)로 막을 수 있었습니다.";
            d.note = "상대의 도착을 막지 않음";
        }
        else if (d.valueBest >= WinValue - 1f)
        {
            d.justification = d.bestLabel + "(으)로 두면 코치가 읽은 범위에서 승리가 확정이었습니다.";
            d.note = "이기는 길을 놓침";
        }
        else if (d.valueTaken <= -WinValue + 1f)
        {
            d.justification = "이 수 뒤에는 상대의 도착을 막기 어렵습니다. " + d.bestLabel + "(으)로 버틸 수 있었습니다.";
            d.note = "막을 수 있던 패배";
        }
        else
        {
            string why;
            if (!QuoridorBoard.IsPawnAction(d.bestAction))
            {
                int gain = d.bestOppAfter - d.oppBefore;
                why = gain > 0 ? "그 벽은 상대를 " + gain + "칸 돌아가게 합니다." : "그 벽은 상대가 다음에 놓을 벽의 효과를 줄입니다.";
            }
            else
            {
                why = d.bestMyAfter < d.myBefore
                    ? "그 이동은 내 거리를 " + d.bestMyAfter + "칸으로 줄입니다."
                    : "그 이동은 상대의 벽에 덜 흔들리는 자리입니다.";
                if (isWall) why += " 벽도 한 개 아낍니다.";
            }

            if (d.loss < 1f)
            {
                d.justification = "충분히 좋은 수입니다. 코치의 최선은 " + d.bestLabel + "이고 차이는 약 " + lossText + "칸입니다.";
                d.note = "최선과 " + lossText + "칸 차이";
            }
            else
            {
                d.justification = d.takenLabel + " 대신 " + d.bestLabel + "이(가) 약 " + lossText + "칸 더 좋았습니다. " + why;
                d.note = TagTitle(d.Tag) + " (−" + lossText + "칸)";
            }
        }
    }

    // 행동 번호를 그 플레이어의 시점에서 읽기 쉬운 말로 바꾼다
    public static string ActionLabel(QuoridorBoard before, int me, int action)
    {
        if (QuoridorBoard.IsPawnAction(action))
        {
            int tx, ty;
            if (!before.TryGetPawnTarget(me, action, out tx, out ty)) return "말 이동";
            int dx = tx - before.pawnX[me], dy = ty - before.pawnY[me];
            if (me == 1) { dx = -dx; dy = -dy; } // Player 2 는 반대편에서 본다

            string forward = dy > 0 ? "앞" : (dy < 0 ? "뒤" : "");
            string side = dx > 0 ? "오른쪽" : (dx < 0 ? "왼쪽" : "");
            if (forward.Length > 0 && side.Length > 0) return "말 " + forward + "·" + side + " 대각선 이동";
            bool jump = Math.Abs(dx) + Math.Abs(dy) > 1;
            return "말 " + (forward.Length > 0 ? forward : side) + "으로 " + (jump ? "점프" : "이동");
        }

        bool horizontal;
        int wx, wy;
        QuoridorBoard.DecodeWall(action, out horizontal, out wx, out wy);
        return (horizontal ? "가로 벽 " : "세로 벽 ") + WallName(wx, wy);
    }

    // 벽 자리 이름: 벽 중심의 왼쪽 아래 칸 (열 a~h, 행 1~8)
    public static string WallName(int wx, int wy)
    {
        return ((char)('a' + wx)).ToString() + (wy + 1);
    }

    // 강화학습 AI 가 고른 수를 붙인다. 같은 수를 뒀다면 판정을 "좋음" 아래로 내리지 않는다
    // (수읽기는 몇 수 앞까지만 보므로, 판 전체의 흐름을 학습한 AI 와 의견이 같으면 사람의 손을 들어 준다).
    public static void ApplyAIChoice(CoachDecision d, QuoridorBoard before, int aiAction)
    {
        if (d == null || aiAction < 0) return;
        d.aiAction = aiAction;
        d.aiLabel = ActionLabel(before, d.player - 1, aiAction);
        d.matchesAI = aiAction == d.action;

        if (d.matchesAI && d.verdict > (int)CoachVerdict.Good && d.Tag != CoachTag.MissedWin && d.Tag != CoachTag.LetWin)
        {
            d.verdict = (int)CoachVerdict.Good;
            d.tag = (int)CoachTag.None;
            d.loss = Math.Min(d.loss, 0.9f);
            d.accuracy = AccuracyOf(d.loss);
            d.note = "강화학습 AI와 같은 선택";
            d.justification = "코치의 계산은 " + d.bestLabel + "을(를) 더 높게 봤지만, 강화학습 AI도 같은 수를 골랐습니다. 충분히 둘 만한 수입니다.";
        }
    }

    // ---------------------------------------------------------
    // 한 게임 복기
    // ---------------------------------------------------------
    public static CoachGameReview ReviewGame(ReplayData data, Func<bool> cancelled = null, Action<float> progress = null)
    {
        CoachGameReview review = new CoachGameReview();
        review.gameId = data.gameId;
        review.date = data.date;
        review.mode = data.mode;
        review.turnCount = data.CompletedTurnCount;

        int[] ordinal = new int[3];
        int total = data.CompletedTurnCount;

        for (int i = 0; i < total; i++)
        {
            if (cancelled != null && cancelled()) return null;
            if (progress != null) progress(i / (float)Math.Max(1, total));

            ReplayTurn turn = data.turns[i];
            if (turn.type != ReplayTurn.PawnMove && turn.type != ReplayTurn.WallPlace) continue;
            if (turn.player < 1 || turn.player > 2 || !IsReviewedPlayer(data, turn.player)) continue;

            BoardSnapshot beforeSnap = (i == 0) ? data.initialBoard : data.turns[i - 1].board;
            QuoridorBoard before = ToBoard(beforeSnap);
            int action = DeriveAction(before, beforeSnap, turn.board, turn.player);
            if (action < 0) continue;

            CoachDecision d = ReviewDecision(before, turn.player, action);
            if (d == null) continue;

            d.turnIndex = i;
            d.turnNumber = turn.turn;
            d.ordinal = ordinal[turn.player]++;
            review.decisions.Add(d);
        }

        if (progress != null) progress(1f);
        return review;
    }

    // 복기한 수가 놓였던 직전 보드 (강화학습 AI 에게 같은 상황을 물어볼 때 사용)
    public static QuoridorBoard BoardBefore(ReplayData data, int turnIndex)
    {
        if (data == null || turnIndex < 0 || turnIndex >= data.turns.Count) return null;
        return ToBoard(turnIndex == 0 ? data.initialBoard : data.turns[turnIndex - 1].board);
    }

    // ---------------------------------------------------------
    // 리포트
    // ---------------------------------------------------------
    static readonly string[] PhaseNames = { "초반", "중반", "후반" };

    static int PhaseOf(CoachDecision d)
    {
        return d.ordinal < 5 ? 0 : (d.ordinal < 12 ? 1 : 2);
    }

    public static CoachReport BuildReport(IList<CoachDecision> all)
    {
        CoachReport r = new CoachReport();
        r.decisions = all.Count;
        r.avgAccuracy = -1f;
        for (int i = 0; i < 3; i++) r.phases.Add(new CoachPhaseStat { name = PhaseNames[i] });
        if (all.Count == 0) return r;

        float accuracySum = 0f;
        CoachTagStat[] tags = new CoachTagStat[8];
        int goodWalls = 0;

        foreach (CoachDecision d in all)
        {
            accuracySum += d.accuracy;
            r.totalLoss += d.loss;
            r.verdictCounts[Clamp(d.verdict, 0, 6)]++;

            CoachPhaseStat phase = r.phases[PhaseOf(d)];
            phase.decisions++;
            phase.loss += d.loss;
            if (d.verdict >= (int)CoachVerdict.Mistake) phase.mistakes++;

            if (d.tag != (int)CoachTag.None)
            {
                int t = Clamp(d.tag, 0, 7);
                if (tags[t] == null)
                    tags[t] = new CoachTagStat { tag = t, title = TagTitle((CoachTag)t), advice = TagAdvice((CoachTag)t) };
                tags[t].count++;
                tags[t].loss += d.loss;
                tags[t].examples.Add(d);
            }

            if (d.aiAction >= 0)
            {
                r.aiCompared++;
                if (d.matchesAI) r.aiAgreed++;
            }

            if (!QuoridorBoard.IsPawnAction(d.action) && d.oppAfter - d.oppBefore >= 2 && d.verdict <= (int)CoachVerdict.Good) goodWalls++;
        }
        r.avgAccuracy = accuracySum / all.Count;

        foreach (CoachTagStat s in tags)
        {
            if (s == null) continue;
            s.share = r.totalLoss > 0f ? s.loss / r.totalLoss : 0f;
            s.examples.Sort((a, b) => b.loss.CompareTo(a.loss));
            if (s.examples.Count > 3) s.examples.RemoveRange(3, s.examples.Count - 3);
            r.byTag.Add(s);
        }
        r.byTag.Sort((a, b) => b.loss.CompareTo(a.loss));
        for (int i = 0; i < r.byTag.Count && i < 3; i++) r.weaknesses.Add(r.byTag[i]);

        List<CoachDecision> sorted = new List<CoachDecision>(all);
        sorted.Sort((a, b) => b.loss.CompareTo(a.loss));
        foreach (CoachDecision d in sorted)
        {
            if (d.loss < 1f || r.worst.Count >= 5) break;
            r.worst.Add(d);
        }

        // 잘한 점
        int brilliant = r.verdictCounts[(int)CoachVerdict.Brilliant];
        if (brilliant >= 1) r.strengths.Add("탁월한 수 " + brilliant + "번");
        if (goodWalls >= 2) r.strengths.Add("상대를 2칸 이상 돌아가게 한 벽 " + goodWalls + "번");
        int solid = r.verdictCounts[0] + r.verdictCounts[1] + r.verdictCounts[2] + r.verdictCounts[3];
        if (all.Count >= 8 && solid * 10 >= all.Count * 8) r.strengths.Add("전체 수의 " + (solid * 100 / all.Count) + "%가 좋음 이상");
        if (r.aiCompared >= 5 && r.aiAgreed * 10 >= r.aiCompared * 6)
            r.strengths.Add("강화학습 AI와 같은 선택 " + (r.aiAgreed * 100 / r.aiCompared) + "%");
        if (all.Count >= 10)
        {
            foreach (CoachTag t in new[] { CoachTag.SelfBlock, CoachTag.NeedlessWall, CoachTag.SlowMove })
                if (tags[(int)t] == null && r.strengths.Count < 4) r.strengths.Add(TagTitle(t) + " 없음");
        }
        if (r.strengths.Count > 4) r.strengths.RemoveRange(4, r.strengths.Count - 4);

        return r;
    }

    static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
}
