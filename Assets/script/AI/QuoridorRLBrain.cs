using System;
using System.Collections;
using System.Collections.Generic;
using Unity.MLAgents.Policies;
using Unity.Sentis;
using UnityEngine;

namespace QuoridorAI
{
    // =========================================================
    // 실제 게임(PVE)에서 학습된 모델로 AI 수를 고르는 컴포넌트
    // Player 2 오브젝트(PlayerMovement 가 붙은 곳)에 추가하고 .onnx 모델을 연결한다.
    // 모델이 하나도 연결되지 않으면 PlayerMovement 는 기존 AI 를 그대로 사용한다.
    //
    // 난이도
    //  - Hard    : 학습된 모델에서 확률이 가장 높은 수만 둔다 (Deterministic)
    //              useLookaheadOnHard 를 켜면 모델이 유력하다고 본 수들을 몇 수 앞까지 읽어 확인한 뒤 둔다 (QuoridorPolicySearch)
    //              useSearchOnHard 를 켜면 모델 대신 수읽기 봇(QuoridorSearchBot)이 둔다
    //  - Normal  : 정책의 확률 분포대로 수를 뽑는다
    //  - Beginner: 일정 확률로 무작위 수, 나머지는 확률 분포대로
    //  난이도별 모델을 따로 넣으면 그 모델을 쓰고, 비어 있으면 다른 난이도의 모델을 대신 쓴다.
    // =========================================================
    public class QuoridorRLBrain : MonoBehaviour, IQuoridorAgentHost
    {
        [Header("🧠 학습된 모델 (.onnx)")]
        public ModelAsset hardModel;
        public ModelAsset normalModel;
        public ModelAsset beginnerModel;

        [Header("Hard 난이도: 모델 + 수읽기")]
        [Tooltip("켜면 Hard 난이도에서 모델이 고른 후보 수들을 수읽기로 확인한 뒤 둔다")]
        public bool useLookaheadOnHard = false;
        [Tooltip("후보 수를 포함해 몇 수 앞까지 읽을지")]
        [Range(1, 6)] public int hardLookaheadDepth = 4;
        [Tooltip("수읽기로 확인할 후보 수의 최대 개수")]
        [Range(2, 12)] public int hardCandidateCount = 5;
        [Tooltip("다른 후보가 이만큼(최단 거리 한 칸 = 100) 좋게 나와야 모델이 고른 수 대신 둔다")]
        public int hardOverrideMargin = 150;

        [Header("Hard 난이도: 수읽기 봇만 사용")]
        [Tooltip("켜면 Hard 난이도에서 학습된 모델 대신 수읽기 봇이 둔다 (v5 모델은 5수 봇과 비슷하거나 더 강하다)")]
        public bool useSearchOnHard = false;
        [Range(1, 6)] public int hardSearchDepth = 5;
        [Tooltip("남은 벽 하나의 값 (최단 거리 한 칸 = 100). 클수록 벽을 아낀다")]
        public int hardSearchWallValue = 140;

        [Header("난이도 조절")]
        [Range(0f, 1f)] public float beginnerRandomMoveRate = 0.3f;

        [Tooltip("이 시간 안에 결정이 오지 않으면 최단 경로 이동으로 대체")]
        public float decisionTimeoutSeconds = 3f;

        QuoridorAgent agent;
        QuoridorBoard board;
        int pendingAction = -1;
        bool decisionArrived;

        readonly bool[] legalBuffer = new bool[QuoridorBoard.ActionCount];

        public QuoridorBoard Board { get { return board; } }

        bool UseSearch { get { return useSearchOnHard && GameSettings.Difficulty == GameSettings.AIDifficulty.Hard; } }

        // 이 컴포넌트가 수를 고를 수 있는지 (수읽기를 쓰는 Hard 는 모델이 없어도 된다)
        public bool HasModel { get { return UseSearch || SelectModel() != null; } }

        QuoridorSearchBot searchBot;
        QuoridorPolicySearch policySearch;
        bool policySearchFailed;

        bool UseLookahead
        {
            get
            {
                return useLookaheadOnHard && !policySearchFailed &&
                       GameSettings.Difficulty == GameSettings.AIDifficulty.Hard && SelectModel() != null;
            }
        }

        void OnDestroy()
        {
            if (policySearch != null) { policySearch.Dispose(); policySearch = null; }
        }

        // Hard: 모델이 고른 후보 수들을 수읽기로 확인해 한 수를 고른다. 실패하면 -1 (이후로는 모델만 사용)
        int DecideWithLookahead(int playerIndex)
        {
            try
            {
                if (policySearch == null) policySearch = new QuoridorPolicySearch(SelectModel());
                policySearch.depth = hardLookaheadDepth;
                policySearch.candidateCount = hardCandidateCount;
                policySearch.overrideMargin = hardOverrideMargin;
                policySearch.wallValue = hardSearchWallValue;
                return policySearch.ChooseAction(board, playerIndex);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[QuoridorRLBrain] 모델 + 수읽기 실패 → 모델만 사용: " + e.Message);
                policySearchFailed = true;
                return -1;
            }
        }

        ModelAsset SelectModel()
        {
            switch (GameSettings.Difficulty)
            {
                case GameSettings.AIDifficulty.Hard: return First(hardModel, normalModel, beginnerModel);
                case GameSettings.AIDifficulty.Normal: return First(normalModel, hardModel, beginnerModel);
                default: return First(beginnerModel, normalModel, hardModel);
            }
        }

        static ModelAsset First(params ModelAsset[] models)
        {
            foreach (var m in models) if (m != null) return m;
            return null;
        }

        void EnsureAgent()
        {
            if (agent != null) return;

            bool deterministic = GameSettings.Difficulty == GameSettings.AIDifficulty.Hard;
            agent = QuoridorAgent.Create(transform, "RL_Agent", this, 1, 0, SelectModel(),
                BehaviorType.InferenceOnly, deterministic);
        }

        // 현재 보드 상태에서 둘 수를 고른다 (실제 행동 번호를 onDone 으로 전달, 실패 시 -1)
        public IEnumerator Decide(QuoridorBoard currentBoard, int playerIndex, Action<int> onDone)
        {
            board = currentBoard;

            // Hard: 수읽기 봇 (한 수에 수십 ms 이므로 그 자리에서 계산한다)
            if (UseSearch)
            {
                if (searchBot == null) searchBot = new QuoridorSearchBot();
                searchBot.depth = hardSearchDepth;
                searchBot.wallValue = hardSearchWallValue;
                int searched = searchBot.ChooseAction(board, playerIndex);
                onDone(searched >= 0 ? searched : board.GetGreedyPawnAction(playerIndex));
                yield break;
            }

            // Hard: 모델 + 수읽기 (한 수에 수십 ms 이므로 그 자리에서 계산한다)
            if (UseLookahead)
            {
                int chosen = DecideWithLookahead(playerIndex);
                if (chosen >= 0)
                {
                    onDone(chosen);
                    yield break;
                }
            }

            // Beginner: 일정 확률로 무작위 수
            if (GameSettings.Difficulty == GameSettings.AIDifficulty.Beginner &&
                UnityEngine.Random.value < beginnerRandomMoveRate)
            {
                onDone(PickRandomLegal(playerIndex));
                yield break;
            }

            EnsureAgent();
            agent.playerIndex = playerIndex;
            decisionArrived = false;
            pendingAction = -1;
            agent.RequestDecision(); // 다음 Academy 스텝(FixedUpdate)에 결정이 도착한다

            float waited = 0f;
            while (!decisionArrived && waited < decisionTimeoutSeconds)
            {
                waited += Time.deltaTime; // 일시정지(timeScale 0) 중에는 시간이 흐르지 않음
                yield return null;
            }

            if (!decisionArrived)
            {
                Debug.LogWarning("[QuoridorRLBrain] 모델 결정 시간 초과 → 최단 경로 이동으로 대체");
                onDone(board.GetGreedyPawnAction(playerIndex));
            }
            else
            {
                onDone(pendingAction);
            }
        }

        public void OnAgentAction(QuoridorAgent from, int realAction)
        {
            pendingAction = realAction;
            decisionArrived = true;
        }

        int PickRandomLegal(int playerIndex)
        {
            int count = board.GetLegalActions(playerIndex, legalBuffer);
            if (count == 0) return -1;

            // 벽 후보가 훨씬 많으므로, 말 이동과 벽 설치를 반반 확률로 먼저 고른다
            var pawn = new List<int>();
            var walls = new List<int>();
            for (int a = 0; a < legalBuffer.Length; a++)
            {
                if (!legalBuffer[a]) continue;
                if (QuoridorBoard.IsPawnAction(a)) pawn.Add(a); else walls.Add(a);
            }

            var pool = (walls.Count > 0 && (pawn.Count == 0 || UnityEngine.Random.value < 0.5f)) ? walls : pawn;
            return pool[UnityEngine.Random.Range(0, pool.Count)];
        }
    }
}
