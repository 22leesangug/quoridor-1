using Unity.MLAgents.Policies;
using UnityEngine;

namespace QuoridorAI
{
    // 한 판의 셀프플레이 게임 (에이전트 2개: Team 0, Team 1, 같은 Behavior 이름)
    public class QuoridorTrainingEnv : MonoBehaviour, IQuoridorAgentHost
    {
        QuoridorTrainingManager manager;
        readonly QuoridorBoard board = new QuoridorBoard();
        readonly QuoridorAgent[] agents = new QuoridorAgent[2];

        int turn;
        int firstPlayer;
        int plies;
        bool waitingForDecision;

        public QuoridorBoard Board { get { return board; } }

        public void Init(QuoridorTrainingManager owner)
        {
            manager = owner;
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
        }

        void FixedUpdate()
        {
            if (waitingForDecision) return;
            waitingForDecision = true;
            agents[turn].RequestDecision();
        }

        public void OnAgentAction(QuoridorAgent agent, int realAction)
        {
            int p = agent.playerIndex;
            if (p != turn) return; // 자기 차례가 아닌 결정은 무시

            int opp = 1 - p;
            int advantageBefore = board.ShortestPath(opp) - board.ShortestPath(p);

            board.Apply(p, realAction); // 둘 곳이 없어 실패하면 '패스'
            plies++;

            int winner = board.Winner();
            if (winner >= 0)
            {
                agents[winner].SetReward(1f);
                agents[1 - winner].SetReward(-1f);
                agents[0].EndEpisode();
                agents[1].EndEpisode();
                manager.ReportGame(plies, false, winner == firstPlayer);
                ResetGame();
                return;
            }

            if (manager.shapingScale != 0f)
            {
                int advantageAfter = board.ShortestPath(opp) - board.ShortestPath(p);
                agents[p].AddReward(manager.shapingScale * (advantageAfter - advantageBefore));
            }

            if (plies >= manager.maxPliesPerGame)
            {
                agents[0].EpisodeInterrupted();
                agents[1].EpisodeInterrupted();
                manager.ReportGame(plies, true, false);
                ResetGame();
                return;
            }

            turn = opp;
            waitingForDecision = false;
        }
    }
}
