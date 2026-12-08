using System.Collections.Generic;
using Unity.MLAgents.Policies;
using UnityEngine;

namespace QuoridorAI
{
    // 한 판의 학습용 게임.
    //  - 셀프플레이 판: 에이전트 2개(Team 0, Team 1, 같은 Behavior 이름)가 서로 둔다.
    //  - 규칙 기반 상대 판: 매 판 무작위로 한쪽을 규칙 기반 봇이 대신 둔다 (그 판에서 그쪽 에이전트는 쉰다).
    //    자기 과거 버전만 상대하면 "벽 낭비 + 버티기" 같은 수순으로 굳어지므로, 직진하는 상대를 섞어 준다.
    public class QuoridorTrainingEnv : MonoBehaviour, IQuoridorAgentHost
    {
        enum BotKind { Runner, Blocker, Opening, Search }

        // 오프닝 봇이 쓰는 정석 (봇이 선공)
        const int OpeningStandard = 0; // 3칸 전진 → 내 말 뒤에 가로벽 → 상대가 돌아가는 쪽으로 가로벽을 이어 붙임
        const int OpeningSidewall = 1; // 1칸 전진 → 상대 옆 세로벽 → 그 벽에 붙여 가로벽 → 전진 → 가장 멀리 돌아가게 하는 벽
        const int OpeningShiller = 2;  // 3칸 전진 → 내 출발선에 닿는 세로벽
        const int OpeningShatranj = 3; // 첫 수로 내 말 옆 세로벽
        const int OpeningRush = 4;     // 3칸 전진 → 상대 말 옆, 상대 진행 방향으로 세로벽
        const int OpeningCount = 5;

        QuoridorTrainingManager manager;
        readonly QuoridorBoard board = new QuoridorBoard();
        readonly QuoridorAgent[] agents = new QuoridorAgent[2];
        readonly List<QuoridorBoard.PawnMove> botMoves = new List<QuoridorBoard.PawnMove>(8);

        readonly QuoridorSearchBot searchBot = new QuoridorSearchBot();
        readonly bool[] legalBuffer = new bool[QuoridorBoard.ActionCount];
        readonly List<int> wallBuffer = new List<int>(128);
        int searchDepth;          // 이번 판에서 수읽기 봇이 읽는 깊이
        bool botFullStrength;     // 이번 판에서 봇이 벽 10개를 다 가지고 시작했는지

        bool useBot;        // 이 판이 규칙 기반 상대 판인지
        int botPlayer = -1; // 이번 게임에서 봇이 맡은 쪽 (-1 이면 셀프플레이)
        BotKind botKind;

        // 오프닝 봇 진행 상태 (좌표는 모두 '봇이 아래에서 위로 올라가는' 정규화 시점)
        int opening;          // 이번 판의 정석
        int openingStep;      // 정석의 몇 번째 수까지 두었는지
        int openingSide;      // +1 / -1 : 좌우 대칭 중 어느 쪽으로 둘지
        bool openingDone;     // 정석이 끝났거나 더 둘 수 없으면 true → 이후는 벽 막기 봇과 같은 규칙으로 둔다
        bool openingDetourUsed;
        int openingWallX, openingWallY; // 정석에서 처음 놓은 벽의 위치
        int openingLeftX, openingRightX;

        int turn;
        int firstPlayer;
        int plies;
        bool waitingForDecision;

        public QuoridorBoard Board { get { return board; } }

        public void Init(QuoridorTrainingManager owner, bool playAgainstBot)
        {
            manager = owner;
            useBot = playAgainstBot;
            for (int p = 0; p < 2; p++)
            {
                // Behavior Type = Default: 파이썬 학습기가 연결되면 학습, 아니면 Heuristic 으로 동작
                agents[p] = QuoridorAgent.Create(transform, $"Agent_P{p + 1}", this, p, p, null,
                    BehaviorType.Default, false);
            }
            ResetGame();
        }

        void ResetGame()
        {
            board.Reset();
            plies = 0;
            firstPlayer = Random.Range(0, 2);
            turn = firstPlayer;
            waitingForDecision = false;

            if (useBot)
            {
                botPlayer = Random.Range(0, 2);
                botFullStrength = true;
                if (Random.value < manager.searchBotRate)
                {
                    botKind = BotKind.Search;
                    searchDepth = Random.value < manager.deepSearchRate
                        ? manager.searchBotDeepDepth
                        : Random.Range(1, manager.searchBotMaxDepth + 1);
                    searchBot.wallValue = manager.searchBotWallValue;
                    if (Random.value >= manager.fullStrengthSearchRate)
                    {
                        botFullStrength = false;
                        board.wallsLeft[botPlayer] = Random.Range(1, QuoridorBoard.MaxWalls);
                    }
                }
                else if (Random.value < manager.openingBotRate) botKind = BotKind.Opening;
                else botKind = Random.value < manager.blockerBotRate ? BotKind.Blocker : BotKind.Runner;

                if (botKind == BotKind.Opening)
                {
                    // 정석은 봇이 선공일 때의 수순이다
                    firstPlayer = botPlayer;
                    turn = botPlayer;
                    opening = Random.Range(0, OpeningCount);
                    openingStep = 0;
                    openingSide = Random.value < 0.5f ? 1 : -1;
                    openingDone = false;
                    openingDetourUsed = false;
                }

                // 벽 막기 봇의 벽 개수를 판마다 바꿔 난이도에 단계를 둔다.
                // 항상 10개를 다 쓰는 봇만 상대하면 한 번도 못 이겨서 배울 신호가 없다.
                if (botKind == BotKind.Blocker && Random.value >= manager.fullStrengthBlockerRate)
                    board.wallsLeft[botPlayer] = Random.Range(1, QuoridorBoard.MaxWalls);
            }
            else
            {
                botPlayer = -1;
            }

            // 일부 판은 양쪽이 무작위 수를 몇 개 둔 국면에서 시작한다 (정석을 두는 오프닝 봇 판은 제외)
            if (!(useBot && botKind == BotKind.Opening) && Random.value < manager.randomStartRate)
                PlayRandomStart();
        }

        // 양쪽이 번갈아 무작위 수(말 이동 또는 벽)를 둔다. 짝수 개를 두므로 차례는 그대로다.
        void PlayRandomStart()
        {
            int pairs = Random.Range(1, Mathf.Max(1, manager.randomStartMaxPlies / 2) + 1);
            int p = turn;
            for (int i = 0; i < pairs * 2; i++)
            {
                int action = -1;
                if (Random.value < 0.5f && board.wallsLeft[p] > 1)
                {
                    board.GetLegalActions(p, legalBuffer);
                    wallBuffer.Clear();
                    for (int a = QuoridorBoard.PawnActions; a < legalBuffer.Length; a++)
                        if (legalBuffer[a]) wallBuffer.Add(a);
                    if (wallBuffer.Count > 0) action = wallBuffer[Random.Range(0, wallBuffer.Count)];
                }
                if (action < 0)
                {
                    board.GetPawnMoves(p, botMoves);
                    if (botMoves.Count > 0) action = botMoves[Random.Range(0, botMoves.Count)].action;
                }
                if (action >= 0) board.Apply(p, action);
                p = 1 - p;
            }
        }

        void FixedUpdate()
        {
            if (waitingForDecision) return;

            if (turn == botPlayer)
            {
                PlayMove(turn, ChooseBotAction(turn));
                return;
            }

            waitingForDecision = true;
            agents[turn].RequestDecision();
        }

        public void OnAgentAction(QuoridorAgent agent, int realAction)
        {
            int p = agent.playerIndex;
            if (!waitingForDecision || p != turn || p == botPlayer) return; // 자기 차례가 아닌 결정은 무시

            waitingForDecision = false;
            PlayMove(p, realAction);
        }

        void PlayMove(int p, int action)
        {
            int opp = 1 - p;
            int advantageBefore = board.ShortestPath(opp) - board.ShortestPath(p);

            board.Apply(p, action); // 둘 곳이 없어 실패하면 '패스'
            plies++;

            int winner = board.Winner();
            if (winner >= 0)
            {
                FinishGame(winner, 1f, false);
                return;
            }

            // 보조 보상 (제로섬): 수를 둔 쪽이 얻은 만큼 상대는 잃는다
            if (manager.shapingScale != 0f)
            {
                int delta = (board.ShortestPath(opp) - board.ShortestPath(p)) - advantageBefore;
                if (delta != 0)
                {
                    AddReward(p, manager.shapingScale * delta);
                    AddReward(opp, -manager.shapingScale * delta);
                }
            }

            // 수 제한: 무승부로 두지 않고, 목표에 더 가까운 쪽의 판정승으로 끝낸다
            if (plies >= manager.maxPliesPerGame)
            {
                int d0 = board.ShortestPath(0);
                int d1 = board.ShortestPath(1);
                if (d0 == d1) FinishGame(-1, 0f, true);
                else FinishGame(d0 < d1 ? 0 : 1, manager.adjudicationReward, true);
                return;
            }

            turn = opp;
        }

        bool IsAgent(int player) { return player != botPlayer; }

        void AddReward(int player, float reward)
        {
            if (IsAgent(player)) agents[player].AddReward(reward);
        }

        // winner = -1 이면 수 제한에 걸린 동점 (양쪽 모두 벌점)
        void FinishGame(int winner, float winReward, bool byPlyLimit)
        {
            for (int i = 0; i < 2; i++)
            {
                if (!IsAgent(i)) continue;

                // SetReward: 마지막 스텝 보상의 부호가 승/패와 일치해야 ELO 가 올바르게 계산된다
                if (winner < 0) agents[i].SetReward(-manager.drawPenalty);
                else agents[i].SetReward(i == winner ? winReward : -winReward);
                agents[i].EndEpisode();
            }

            bool vsBot = botPlayer >= 0;
            manager.ReportGame(plies, byPlyLimit, winner, winner == firstPlayer, vsBot,
                (int)botKind, searchDepth, botFullStrength, vsBot && winner >= 0 && winner != botPlayer);
            ResetGame();
        }

        // ---------------------------------------------------------
        // 규칙 기반 상대
        //  - Runner : 최단 경로로만 전진
        //  - Blocker: 상대가 자기보다 빠르거나 같으면 상대 경로를 가장 많이 늘리는 벽을 놓고, 아니면 전진
        //  - Opening: 정해진 정석(오프닝)을 둔 뒤 Blocker 와 같은 규칙으로 이어서 둔다
        //  - Search : 몇 수 앞까지 읽고 둔다 (QuoridorSearchBot)
        //  Runner / Blocker 는 일정 확률로 무작위 이동을 섞어 매 판이 똑같아지지 않게 한다.
        // ---------------------------------------------------------
        int ChooseBotAction(int p)
        {
            if (botKind == BotKind.Opening && !openingDone)
            {
                int scripted = NextOpeningAction(p);
                if (scripted >= 0) return scripted;
                openingDone = true; // 정석 종료 (또는 상대의 방해로 더 둘 수 없음)
            }

            if (Random.value < manager.botRandomMoveRate)
            {
                board.GetPawnMoves(p, botMoves);
                if (botMoves.Count > 0) return botMoves[Random.Range(0, botMoves.Count)].action;
            }

            if (botKind == BotKind.Search)
            {
                searchBot.depth = searchDepth;
                int searched = searchBot.ChooseAction(board, p);
                return searched >= 0 ? searched : board.GetGreedyPawnAction(p);
            }

            if (botKind != BotKind.Runner && board.wallsLeft[p] > 0 &&
                board.ShortestPath(1 - p) <= board.ShortestPath(p))
            {
                int gain;
                int wall = board.GetBestBlockingWallAction(p, out gain);
                if (wall >= 0 && gain > 0) return wall;
            }

            return board.GetGreedyPawnAction(p);
        }

        // ---------------------------------------------------------
        // 오프닝 봇
        // 정석의 다음 수(실제 행동 번호)를 돌려준다. 정석이 끝났거나 둘 수 없으면 -1.
        // 좌표는 '봇이 y=0 에서 출발해 위로 올라간다'고 보는 정규화 시점으로 계산하고, 마지막에 실제 좌표로 바꾼다.
        // ---------------------------------------------------------
        int NextOpeningAction(int p)
        {
            int opp = 1 - p;
            int last = QuoridorBoard.Size - 1;
            int mx = p == 0 ? board.pawnX[p] : last - board.pawnX[p];
            int my = p == 0 ? board.pawnY[p] : last - board.pawnY[p];
            int ox = p == 0 ? board.pawnX[opp] : last - board.pawnX[opp];
            int oy = p == 0 ? board.pawnY[opp] : last - board.pawnY[opp];

            int advances = opening == OpeningSidewall ? 1 : (opening == OpeningShatranj ? 0 : 3);
            if (openingStep < advances)
            {
                openingStep++;
                return board.GetGreedyPawnAction(p);
            }

            int step = openingStep - advances;
            openingStep++;

            switch (opening)
            {
                case OpeningStandard:
                    if (step == 0)
                    {
                        // 내 말 바로 뒤(아래)에 가로벽
                        if (my == 0) return -1;
                        int a = OpeningWallEitherSide(p, true, mx, my - 1);
                        if (a >= 0) { openingLeftX = openingWallX; openingRightX = openingWallX; }
                        return a;
                    }
                    if (step <= 2)
                    {
                        // 상대가 돌아가려는 쪽으로 가로벽을 이어 붙인다
                        bool goLeft = ox * 2 < openingLeftX + openingRightX + 1;
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            int cwx = goLeft ? openingLeftX - 2 : openingRightX + 2;
                            int a = OpeningWall(p, true, cwx, openingWallY);
                            if (a >= 0)
                            {
                                if (goLeft) openingLeftX = cwx; else openingRightX = cwx;
                                return a;
                            }
                            goLeft = !goLeft;
                        }
                    }
                    return -1;

                case OpeningSidewall:
                    // 상대가 내 길을 벽으로 막았으면 벽을 놓는 대신 한 번 전진한다
                    if (step <= 3 && !openingDetourUsed && board.ShortestPath(p) > last - my)
                    {
                        openingDetourUsed = true;
                        openingStep--;
                        return board.GetGreedyPawnAction(p);
                    }
                    if (step == 0)
                    {
                        // 상대 말 옆에, 상대의 한 칸 앞까지 막는 세로벽
                        if (oy == 0) return -1;
                        return OpeningWallEitherSide(p, false, ox, oy - 1);
                    }
                    if (step == 1)
                    {
                        // 그 세로벽 아래 끝에 붙여 상대 앞길을 막는 가로벽 (세로벽 반대쪽으로만 돌아갈 수 있게)
                        int cwx = openingSide > 0 ? openingWallX - 1 : openingWallX + 1;
                        return OpeningWall(p, true, cwx, openingWallY - 1);
                    }
                    if (step == 2) return board.GetGreedyPawnAction(p);
                    if (step == 3)
                    {
                        // 상대가 가장 멀리 돌아가게 하는 벽
                        int gain;
                        int wall = board.GetBestBlockingWallAction(p, out gain);
                        return gain > 0 ? wall : -1;
                    }
                    return -1;

                case OpeningShiller:
                case OpeningShatranj:
                    // 내 출발선에 닿는 세로벽 (Shatranj 는 첫 수로, Shiller 는 3칸 전진 뒤에)
                    return step == 0 ? OpeningWallEitherSide(p, false, mx, 0) : -1;

                case OpeningRush:
                    // 상대 말 옆에, 상대가 가는 방향으로 세로벽
                    if (step == 0 && oy > 0) return OpeningWallEitherSide(p, false, ox, oy - 1);
                    return -1;
            }
            return -1;
        }

        // column 칸 옆(세로벽) 또는 column 칸을 덮는(가로벽) 벽을 openingSide 쪽에 먼저 시도하고, 안 되면 반대쪽에 놓는다
        int OpeningWallEitherSide(int p, bool horizontal, int column, int cwy)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int cwx = openingSide > 0 ? column : column - 1;
                int a = OpeningWall(p, horizontal, cwx, cwy);
                if (a >= 0) return a;
                openingSide = -openingSide;
            }
            return -1;
        }

        // 정규화 좌표의 벽을 실제 행동 번호로 바꾼다. 놓을 수 없으면 -1
        int OpeningWall(int p, bool horizontal, int cwx, int cwy)
        {
            if (cwx < 0 || cwx >= QuoridorBoard.WallGrid || cwy < 0 || cwy >= QuoridorBoard.WallGrid) return -1;

            int real = QuoridorBoard.CanonicalAction(QuoridorBoard.EncodeWall(horizontal, cwx, cwy), p);
            bool h; int wx, wy;
            QuoridorBoard.DecodeWall(real, out h, out wx, out wy);
            if (!board.IsWallLegal(p, h, wx, wy)) return -1;

            openingWallX = cwx;
            openingWallY = cwy;
            return real;
        }
    }
}
