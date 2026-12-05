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

        [Tooltip("이 수(양쪽 합계)를 넘기면 무승부로 중단")]
        public int maxPliesPerGame = 200;

        [Tooltip("내 행동 뒤 (상대 거리 - 내 거리) 변화량에 곱하는 보조 보상. 0이면 승패 보상만 사용")]
        public float shapingScale = 0.01f;

        [Tooltip("몇 판마다 통계를 Console 에 출력할지")]
        public int logEveryGames = 2000;

        // 통계
        [HideInInspector] public int gamesFinished;
        [HideInInspector] public int gamesInterrupted;
        [HideInInspector] public long totalPlies;
        [HideInInspector] public int firstPlayerWins;

        void Awake()
        {
            Application.runInBackground = true;
            for (int i = 0; i < environmentCount; i++)
            {
                var envGo = new GameObject($"QuoridorEnv_{i:00}");
                envGo.transform.SetParent(transform, false);
                var env = envGo.AddComponent<QuoridorTrainingEnv>();
                env.Init(this);
            }
        }

        public void ReportGame(int plies, bool interrupted, bool firstPlayerWon)
        {
            if (interrupted) gamesInterrupted++;
            else
            {
                gamesFinished++;
                totalPlies += plies;
                if (firstPlayerWon) firstPlayerWins++;
            }

            int total = gamesFinished + gamesInterrupted;
            if (logEveryGames > 0 && total % logEveryGames == 0)
            {
                float avgLen = gamesFinished > 0 ? totalPlies / (float)gamesFinished : 0f;
                float firstRate = gamesFinished > 0 ? firstPlayerWins / (float)gamesFinished : 0f;
                Debug.Log($"[Quoridor RL] 게임 {total}판 | 무승부(중단) {gamesInterrupted} | 평균 길이 {avgLen:F1}수 | 선공 승률 {firstRate:P0}");
            }
        }

        void OnGUI()
        {
            GUI.Label(new Rect(10, 10, 600, 25),
                $"Quoridor RL 학습 중 - 환경 {environmentCount}개, 끝난 게임 {gamesFinished}, 중단 {gamesInterrupted}");
        }
    }
}
