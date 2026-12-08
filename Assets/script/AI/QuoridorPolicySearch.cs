using System;
using Unity.Sentis;

namespace QuoridorAI
{
    // =========================================================
    // 학습된 모델 + 수읽기
    // 모델(정책)이 유력하다고 본 수 몇 개를 후보로 뽑고, 각 후보를 수읽기 봇으로 몇 수 앞까지 읽어 본다.
    // 기본은 모델이 가장 좋다고 본 수를 두고, 수읽기에서 다른 후보가 overrideMargin 이상 좋게 나올 때만 바꾼다.
    // (모델의 판단을 따르되, 몇 수 안에 드러나는 실수만 걸러 내는 용도)
    // depth 를 0 으로 두면 수읽기 없이 모델이 고른 수를 그대로 둔다.
    // =========================================================
    public class QuoridorPolicySearch : IDisposable
    {
        public int depth = 4;                  // 후보 수를 포함해 몇 수 앞까지 읽을지 (0 이면 수읽기 안 함)
        public int candidateCount = 5;         // 수읽기로 확인할 후보의 최대 개수
        public float minCandidateProb = 0.02f; // 이 확률보다 낮은 수는 후보에서 뺀다 (1순위는 항상 포함)
        public int overrideMargin = 150;       // 다른 후보가 이만큼(최단 거리 한 칸 = 100) 좋아야 바꾼다
        public int wallValue = 140;            // 수읽기 평가에서 남은 벽 하나의 값
        public bool includeSearchMove = false; // 수읽기 봇이 직접 고른 수도 후보에 넣을지

        // 마지막 ChooseAction 의 결과 (디버그/통계용)
        public int lastPolicyAction = -1;
        public bool lastOverridden;

        readonly IWorker worker;
        readonly string probOutput; // 수별 확률(Softmax) 출력 이름. 찾지 못하면 null
        readonly QuoridorSearchBot search = new QuoridorSearchBot();

        readonly float[] obs = new float[QuoridorBoard.ObservationSize];
        readonly bool[] legal = new bool[QuoridorBoard.ActionCount];
        readonly float[] mask = new float[QuoridorBoard.ActionCount];
        readonly float[] probs = new float[QuoridorBoard.ActionCount]; // 실제 행동 번호 기준
        readonly int[] candidates = new int[QuoridorBoard.ActionCount];

        public bool HasProbabilities { get { return probOutput != null; } }

        public QuoridorPolicySearch(ModelAsset asset)
        {
            Model model = ModelLoader.Load(asset);

            // ML-Agents 가 내보낸 모델은 수별 확률을 출력으로 내놓지 않으므로, 내부의 Softmax 층을 출력에 추가한다
            foreach (var layer in model.layers)
            {
                if (layer is Unity.Sentis.Layers.Softmax) probOutput = layer.name;
            }
            if (probOutput != null && !model.outputs.Contains(probOutput)) model.AddOutput(probOutput);

            worker = WorkerFactory.CreateWorker(BackendType.CPU, model);
        }

        public void Dispose()
        {
            if (worker != null) worker.Dispose();
        }

        // 둘 수(실제 행동 번호)를 고른다. 둘 수가 없으면 -1.
        public int ChooseAction(QuoridorBoard board, int player)
        {
            lastOverridden = false;
            lastPolicyAction = -1;

            int legalCount = board.GetLegalActions(player, legal);
            if (legalCount == 0) return -1;

            int policyAction = RunModel(board, player);
            lastPolicyAction = policyAction;
            if (depth <= 0 || probOutput == null) return policyAction;

            // 후보: 확률이 높은 순서로 candidateCount 개 (1순위는 모델이 고른 수)
            int count = 0;
            candidates[count++] = policyAction;
            while (count < candidateCount)
            {
                int best = -1;
                for (int a = 0; a < probs.Length; a++)
                {
                    if (!legal[a] || probs[a] < minCandidateProb || Contains(count, a)) continue;
                    if (best < 0 || probs[a] > probs[best]) best = a;
                }
                if (best < 0) break;
                candidates[count++] = best;
            }

            search.wallValue = wallValue;
            if (includeSearchMove)
            {
                search.depth = depth;
                int searched = search.ChooseAction(board, player);
                if (searched >= 0 && legal[searched] && !Contains(count, searched)) candidates[count++] = searched;
            }
            if (count == 1) return policyAction;

            int policyScore = search.ScoreAction(board, player, policyAction, depth);
            int chosen = policyAction, chosenScore = policyScore;
            for (int i = 1; i < count; i++)
            {
                int score = search.ScoreAction(board, player, candidates[i], depth);
                // 점수가 같으면 확률이 높은(먼저 나온) 후보를 유지한다
                if (score > chosenScore && score - policyScore >= overrideMargin)
                {
                    chosen = candidates[i];
                    chosenScore = score;
                }
            }

            lastOverridden = chosen != policyAction;
            return chosen;
        }

        bool Contains(int count, int action)
        {
            for (int i = 0; i < count; i++) if (candidates[i] == action) return true;
            return false;
        }

        // 모델을 한 번 실행해 probs 를 채우고, 모델이 가장 좋다고 본 합법 수를 돌려준다
        int RunModel(QuoridorBoard board, int player)
        {
            board.WriteObservation(player, obs);
            for (int c = 0; c < mask.Length; c++)
            {
                mask[c] = legal[QuoridorBoard.CanonicalAction(c, player)] ? 1f : 0f;
            }

            int policyAction;
            using (var tObs = new TensorFloat(new TensorShape(1, obs.Length), obs))
            using (var tMask = new TensorFloat(new TensorShape(1, mask.Length), mask))
            {
                worker.SetInput("obs_0", tObs);
                worker.SetInput("action_masks", tMask);
                worker.Execute();

                var actionOut = (TensorInt)worker.PeekOutput("deterministic_discrete_actions");
                actionOut.MakeReadable();
                policyAction = QuoridorBoard.CanonicalAction(actionOut[0], player);

                if (probOutput != null)
                {
                    var probOut = (TensorFloat)worker.PeekOutput(probOutput);
                    probOut.MakeReadable();
                    for (int c = 0; c < probs.Length; c++)
                    {
                        int real = QuoridorBoard.CanonicalAction(c, player);
                        probs[real] = legal[real] ? probOut[c] : 0f;
                    }
                }
            }

            // 만약을 대비: 모델이 고른 수가 합법이 아니면 확률이 가장 높은 합법 수(없으면 첫 합법 수)로 바꾼다
            if (policyAction < 0 || policyAction >= legal.Length || !legal[policyAction])
            {
                policyAction = -1;
                for (int a = 0; a < legal.Length; a++)
                {
                    if (!legal[a]) continue;
                    if (policyAction < 0 || probs[a] > probs[policyAction]) policyAction = a;
                }
            }
            return policyAction;
        }
    }
}
