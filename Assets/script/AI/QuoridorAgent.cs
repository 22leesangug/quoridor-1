using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using Unity.Sentis;
using UnityEngine;

namespace QuoridorAI
{
    // 에이전트에게 보드를 제공하고, 에이전트가 고른 행동을 받아 처리하는 쪽 (학습 환경 / 실제 게임)
    public interface IQuoridorAgentHost
    {
        QuoridorBoard Board { get; }
        void OnAgentAction(QuoridorAgent agent, int realAction);
    }

    // =========================================================
    // 쿼리도 강화학습 에이전트 (ML-Agents)
    //  - 관측: QuoridorBoard.WriteObservation (정규화 시점, 706개)
    //  - 행동: 이산 1개 브랜치, 140가지 (불가능한 수는 Action Mask 로 차단)
    //  - 결정은 호스트가 자기 차례일 때 RequestDecision() 으로 요청한다
    // =========================================================
    public class QuoridorAgent : Agent
    {
        public const string DefaultBehaviorName = "Quoridor";

        [HideInInspector] public int playerIndex;     // 0 = Player 1, 1 = Player 2
        public IQuoridorAgentHost host;

        readonly float[] obsBuffer = new float[QuoridorBoard.ObservationSize];
        readonly bool[] legalBuffer = new bool[QuoridorBoard.ActionCount];

        public override void CollectObservations(VectorSensor sensor)
        {
            if (host == null || host.Board == null)
            {
                for (int i = 0; i < obsBuffer.Length; i++) sensor.AddObservation(0f);
                return;
            }

            host.Board.WriteObservation(playerIndex, obsBuffer);
            sensor.AddObservation(obsBuffer);
        }

        public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
        {
            if (host == null || host.Board == null) return;

            int legalCount = host.Board.GetLegalActions(playerIndex, legalBuffer);
            if (legalCount == 0) return; // 둘 수가 없으면 마스크하지 않음 (호스트가 '패스'로 처리)

            for (int canonical = 0; canonical < QuoridorBoard.ActionCount; canonical++)
            {
                int real = QuoridorBoard.CanonicalAction(canonical, playerIndex);
                if (!legalBuffer[real]) actionMask.SetActionEnabled(0, canonical, false);
            }
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            int canonical = actions.DiscreteActions[0];
            int real = QuoridorBoard.CanonicalAction(canonical, playerIndex);
            host?.OnAgentAction(this, real);
        }

        // Behavior Type 을 Heuristic Only 로 두거나 모델이 없을 때: 최단 경로로 한 칸 이동
        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var discrete = actionsOut.DiscreteActions;
            int real = (host != null && host.Board != null) ? host.Board.GetGreedyPawnAction(playerIndex) : 0;
            discrete[0] = QuoridorBoard.CanonicalAction(real < 0 ? 0 : real, playerIndex);
        }

        // ---------------------------------------------------------
        // 코드에서 에이전트 생성 (BehaviorParameters 를 먼저 설정한 뒤 Agent 를 붙인다)
        // ---------------------------------------------------------
        public static QuoridorAgent Create(Transform parent, string objectName, IQuoridorAgentHost host,
            int playerIndex, int teamId, ModelAsset model, BehaviorType behaviorType, bool deterministic,
            string behaviorName = DefaultBehaviorName)
        {
            var go = new GameObject(objectName);
            go.SetActive(false);
            if (parent != null) go.transform.SetParent(parent, false);

            var bp = go.AddComponent<BehaviorParameters>();
            bp.BehaviorName = behaviorName;
            bp.BrainParameters.VectorObservationSize = QuoridorBoard.ObservationSize;
            bp.BrainParameters.NumStackedVectorObservations = 1;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(QuoridorBoard.ActionCount);
            bp.TeamId = teamId;
            bp.Model = model;
            bp.BehaviorType = behaviorType;
            bp.DeterministicInference = deterministic;

            var agent = go.AddComponent<QuoridorAgent>();
            agent.MaxStep = 0;
            agent.host = host;
            agent.playerIndex = playerIndex;

            go.SetActive(true);
            return agent;
        }
    }
}
