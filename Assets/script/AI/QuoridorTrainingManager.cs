using Unity.MLAgents;
using UnityEngine;

namespace QuoridorAI
{
    // =========================================================
    // 강화학습용 셀프플레이 학습 매니저
    // 빈 씬에 이 컴포넌트 하나만 두면, 실행 시 여러 개의 보드(환경)를 만들어 동시에 학습한다.
    // 화면/물리 없이 QuoridorBoard 로직만 사용하므로 매우 빠르다.
    // (메뉴: Quoridor > Create RL Training Scene 으로 자동 생성 가능)
    // =========================================================
    public class QuoridorTrainingManager : MonoBehaviour
    {
        [Tooltip("동시에 돌릴 게임 판 수")]
        public int environmentCount = 32;

        [Tooltip("이 수(양쪽 합계)를 넘기면 목표에 더 가까운 쪽의 판정승으로 끝낸다")]
        public int maxPliesPerGame = 120;

        [Tooltip("내 행동 뒤 (상대 거리 - 내 거리) 변화량에 곱하는 보조 보상. 상대에게는 같은 크기의 벌점. 0이면 승패 보상만 사용")]
        public float shapingScale = 0.01f;

        [Header("수 제한에 걸렸을 때")]
        [Tooltip("판정승/판정패 보상 크기 (실제 승리 +1 보다 작게 두어, 버티지 않고 끝까지 가도록 한다)")]
        public float adjudicationReward = 0.5f;

        [Tooltip("남은 거리가 같아 승부를 가릴 수 없을 때 양쪽 모두에게 주는 벌점")]
        public float drawPenalty = 0.2f;

        [Header("규칙 기반 상대")]
        [Tooltip("전체 판 중 규칙 기반 상대(직진 봇 / 벽 막기 봇)와 두는 판의 비율")]
        [Range(0f, 1f)] public float botEnvironmentRatio = 0.5f;

        [Tooltip("규칙 기반 상대 판 중 오프닝(정석) 봇이 나오는 비율. 나머지 판은 아래 비율로 벽 막기 봇 / 직진 봇")]
        [Range(0f, 1f)] public float openingBotRate = 0.4f;

        [Tooltip("오프닝 봇이 아닌 규칙 기반 상대 판 중 벽 막기 봇이 나오는 비율 (나머지는 직진 봇)")]
        [Range(0f, 1f)] public float blockerBotRate = 0.75f;

        [Tooltip("벽 막기 봇이 벽 10개를 다 가지고 시작하는 비율 (나머지 판은 1~9개 중 무작위)")]
        [Range(0f, 1f)] public float fullStrengthBlockerRate = 0.5f;

        [Header("수읽기 봇 (QuoridorSearchBot)")]
        [Tooltip("규칙 기반 상대 판 중 수읽기 봇이 나오는 비율. 나머지 판은 위의 비율로 오프닝 / 벽 막기 / 직진 봇")]
        [Range(0f, 1f)] public float searchBotRate = 0.5f;

        [Tooltip("수읽기 봇이 읽는 깊이의 최댓값. 판마다 1 ~ 이 값 중 무작위로 정한다 (약한 상대부터 단계적으로 배우도록)")]
        [Range(1, 6)] public int searchBotMaxDepth = 3;

        [Tooltip("수읽기 봇 판 중 깊은 수읽기 봇(searchBotDeepDepth 수)과 두는 비율. 나머지는 1~searchBotMaxDepth 수 중 무작위")]
        [Range(0f, 1f)] public float deepSearchRate = 0.5f;
        [Range(1, 6)] public int searchBotDeepDepth = 5;

        [Tooltip("수읽기 봇이 벽 10개를 다 가지고 시작하는 비율 (나머지 판은 1~9개 중 무작위)")]
        [Range(0f, 1f)] public float fullStrengthSearchRate = 0.5f;

        [Tooltip("수읽기 봇이 남은 벽 하나에 매기는 값 (최단 거리 한 칸 = 100)")]
        public int searchBotWallValue = 140;

        [Header("시작 국면")]
        [Tooltip("판을 시작할 때 양쪽이 무작위 수를 몇 개 두고 시작하는 판의 비율. 늘 같은 수순만 보면 낯선 국면에서 무너진다 (오프닝 봇 판은 제외)")]
        [Range(0f, 1f)] public float randomStartRate = 0.5f;

        [Tooltip("무작위로 두는 수의 최대 개수 (양쪽 합계, 짝수)")]
        public int randomStartMaxPlies = 4;

        [Tooltip("규칙 기반 상대가 무작위로 이동할 확률 (매 판이 똑같아지지 않도록)")]
        [Range(0f, 1f)] public float botRandomMoveRate = 0.1f;

        [Tooltip("몇 판마다 통계를 Console 에 출력할지")]
        public int logEveryGames = 2000;

        // 누적 통계
        [HideInInspector] public int gamesFinished;     // 목표 도달로 끝난 판
        [HideInInspector] public int gamesInterrupted;  // 수 제한에 걸린 판
        [HideInInspector] public long totalPlies;
        [HideInInspector] public int firstPlayerWins;

        // 최근 logEveryGames 판의 통계
        int windowGames, windowPlyLimit, windowRunnerGames, windowRunnerWins, windowBlockerGames, windowBlockerWins, windowOpeningGames, windowOpeningWins;
        // 수읽기 봇 상대 통계 (깊이별, 벽 10개를 다 가진 판만 센다)
        readonly int[] windowSearchGames = new int[7];
        readonly int[] windowSearchWins = new int[7];

        void Awake()
        {
            Application.runInBackground = true;
            for (int i = 0; i < environmentCount; i++)
            {
                // 판 번호에 고르게 섞어서 botEnvironmentRatio 만큼을 규칙 기반 상대 판으로 만든다
                bool playAgainstBot = Mathf.FloorToInt((i + 1) * botEnvironmentRatio) > Mathf.FloorToInt(i * botEnvironmentRatio);

                var envGo = new GameObject($"QuoridorEnv_{i:00}{(playAgainstBot ? "_Bot" : "")}");
                envGo.transform.SetParent(transform, false);
                var env = envGo.AddComponent<QuoridorTrainingEnv>();
                env.Init(this, playAgainstBot);
            }
        }

        // winner = -1 이면 수 제한에 걸린 동점
        // botType: 0 = 직진 봇, 1 = 벽 막기 봇, 2 = 오프닝 봇, 3 = 수읽기 봇 (vsBot 이 true 일 때만 의미가 있다)
        // botLevel: 수읽기 봇이 읽은 깊이, botFullStrength: 수읽기 봇이 벽 10개를 다 가지고 시작했는지
        public void ReportGame(int plies, bool byPlyLimit, int winner, bool firstPlayerWon, bool vsBot, int botType,
            int botLevel, bool botFullStrength, bool agentBeatBot)
        {
            if (byPlyLimit) gamesInterrupted++;
            else
            {
                gamesFinished++;
                totalPlies += plies;
                if (firstPlayerWon) firstPlayerWins++;
            }

            windowGames++;
            if (byPlyLimit) windowPlyLimit++;
            bool countedSearch = vsBot && botType == 3 && botFullStrength && botLevel >= 1 && botLevel < windowSearchGames.Length;
            if (vsBot && botType == 3)
            {
                if (countedSearch)
                {
                    windowSearchGames[botLevel]++;
                    if (agentBeatBot) windowSearchWins[botLevel]++;
                }
            }
            else if (vsBot && botType == 2)
            {
                windowOpeningGames++;
                if (agentBeatBot) windowOpeningWins++;
            }
            else if (vsBot && botType == 1)
            {
                windowBlockerGames++;
                if (agentBeatBot) windowBlockerWins++;
            }
            else if (vsBot)
            {
                windowRunnerGames++;
                if (agentBeatBot) windowRunnerWins++;
            }

            // TensorBoard (Quoridor/...) 에도 기록. ELO 는 자기 과거 버전 상대 수치라, 실제 실력은 봇 상대 승률로 본다.
            // 직진 봇과 벽 막기 봇은 난이도가 크게 달라서 따로 기록한다 (합치면 100% 와 0% 가 50% 로 보인다).
            if (Academy.IsInitialized)
            {
                var stats = Academy.Instance.StatsRecorder;
                stats.Add("Quoridor/PlyLimitRate", byPlyLimit ? 1f : 0f);
                stats.Add("Quoridor/GameLength", plies);
                if (countedSearch)
                {
                    stats.Add("Quoridor/WinRateVsSearch" + botLevel, agentBeatBot ? 1f : 0f);
                }
                else if (vsBot && botType != 3)
                {
                    string key = botType == 2 ? "Quoridor/WinRateVsOpening" : (botType == 1 ? "Quoridor/WinRateVsBlocker" : "Quoridor/WinRateVsRunner");
                    stats.Add(key, agentBeatBot ? 1f : 0f);
                }
            }

            if (logEveryGames > 0 && windowGames >= logEveryGames)
            {
                int total = gamesFinished + gamesInterrupted;
                float avgLen = gamesFinished > 0 ? totalPlies / (float)gamesFinished : 0f;
                float firstRate = gamesFinished > 0 ? firstPlayerWins / (float)gamesFinished : 0f;
                float limitRate = windowPlyLimit / (float)windowGames;
                string runnerRate = windowRunnerGames > 0 ? (windowRunnerWins / (float)windowRunnerGames).ToString("P0") : "-";
                string blockerRate = windowBlockerGames > 0 ? (windowBlockerWins / (float)windowBlockerGames).ToString("P0") : "-";
                string openingRate = windowOpeningGames > 0 ? (windowOpeningWins / (float)windowOpeningGames).ToString("P0") : "-";
                Debug.Log($"[Quoridor RL] 게임 {total}판 | 평균 길이 {avgLen:F1}수 | 선공 승률 {firstRate:P0} | 최근 {windowGames}판: 수 제한 {limitRate:P0}, 직진 봇 상대 승률 {runnerRate} ({windowRunnerGames}판), 벽 막기 봇 상대 승률 {blockerRate} ({windowBlockerGames}판), 오프닝 봇 상대 승률 {openingRate} ({windowOpeningGames}판){SearchStatsText()}");
                System.Array.Clear(windowSearchGames, 0, windowSearchGames.Length);
                System.Array.Clear(windowSearchWins, 0, windowSearchWins.Length);
                windowGames = windowPlyLimit = windowRunnerGames = windowRunnerWins = windowBlockerGames = windowBlockerWins = windowOpeningGames = windowOpeningWins = 0;
            }
        }

        string SearchStatsText()
        {
            string text = "";
            for (int d = 1; d < windowSearchGames.Length; d++)
            {
                if (windowSearchGames[d] == 0) continue;
                text += $", 수읽기 {d}수 봇 상대 승률 {windowSearchWins[d] / (float)windowSearchGames[d]:P0} ({windowSearchGames[d]}판)";
            }
            return text;
        }

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 700, 25),
                $"Quoridor RL 학습 중 - 환경 {environmentCount}개, 끝난 게임 {gamesFinished}, 수 제한 {gamesInterrupted}");
        }
    }
}
