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
        enum BotKind { Runner, Blocker }

        QuoridorTrainingManager manager;
        readonly QuoridorBoard board = new QuoridorBoard();
        readonly QuoridorAgent[] agents = new QuoridorAgent[2];
        readonly List<QuoridorBoard.PawnMove> botMoves = new List<QuoridorBoard.PawnMove>(8);

        bool useBot;        // 이 판이 규칙 기반 상대 판인지
        int botPlayer = -1; // 이번 게임에서 봇이 맡은 쪽 (-1 이면 셀프플레이)
        BotKind botKind;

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
                botKind = Random.value < manager.blockerBotRate ? BotKind.Blocker : BotKind.Runner;

                // 벽 막기 봇의 벽 개수를 판마다 바꿔 난이도에 단계를 둔다.
                // 항상 10개를 다 쓰는 봇만 상대하면 한 번도 못 이겨서 배울 신호가 없다.
                if (botKind == BotKind.Blocker && Random.value >= manager.fullStrengthBlockerRate)
                    board.wallsLeft[botPlayer] = Random.Range(1, QuoridorBoard.MaxWalls);
            }
            else
            {
                botPlayer = -1;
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
                vsBot && botKind == BotKind.Blocker, vsBot && winner >= 0 && winner != botPlayer);
            ResetGame();
        }

        // ---------------------------------------------------------
        // 규칙 기반 상대
        //  - Runner : 최단 경로로만 전진
        //  - Blocker: 상대가 자기보다 빠르거나 같으면 상대 경로를 가장 많이 늘리는 벽을 놓고, 아니면 전진
        //  둘 다 일정 확률로 무작위 이동을 섞어 매 판이 똑같아지지 않게 한다.
        // ---------------------------------------------------------
        int ChooseBotAction(int p)
        {
            if (Random.value < manager.botRandomMoveRate)
            {
                board.GetPawnMoves(p, botMoves);
                if (botMoves.Count > 0) return botMoves[Random.Range(0, botMoves.Count)].action;
            }

            if (botKind == BotKind.Blocker && board.wallsLeft[p] > 0 &&
                board.ShortestPath(1 - p) <= board.ShortestPath(p))
            {
                int gain;
                int wall = board.GetBestBlockingWallAction(p, out gain);
                if (wall >= 0 && gain > 0) return wall;
            }

            return board.GetGreedyPawnAction(p);
        }
    }
}
