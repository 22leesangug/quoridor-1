using System.Collections.Generic;

namespace QuoridorAI
{
    // =========================================================
    // 수읽기(탐색) 봇
    // 몇 수 앞까지 실제로 둬 보고(알파-베타 탐색) 가장 좋은 수를 고른다.
    //  - 말 이동은 전부 따져 본다.
    //  - 벽은 상대의 최단 거리를 늘리는 것만, 효과가 큰 순서로 maxWallCandidates 개까지 따져 본다.
    //  - 끝까지 읽지 못한 국면은 "최단 거리 차이 + 남은 벽 수 차이"로 평가한다.
    // 신경망을 쓰지 않으므로 학습된 모델의 실력을 재는 기준 상대로 쓸 수 있다.
    // =========================================================
    public class QuoridorSearchBot
    {
        const int WinScore = 100000;
        const int StepValue = 100;   // 최단 거리 한 칸의 값
        const int MaxPly = 8;
        const int MaxMoves = 8 + QuoridorBoard.WallActionsPerOrientation * 2;

        public int depth = 3;              // 몇 수 앞까지 읽을지 (나-상대-나 = 3)
        public int maxWallCandidates = 8;  // 한 국면에서 따져 볼 벽의 최대 개수
        public int wallValue = 100;        // 남은 벽 하나의 값 (StepValue 기준). 클수록 벽을 아낀다

        public long nodes;                 // 마지막 ChooseAction 에서 살펴본 국면 수

        struct Move
        {
            public int action;
            public int x, y;   // 말 이동이면 도착 칸, 벽이면 벽 위치
            public bool horizontal;
            public int order;  // 먼저 살펴볼 순서 (클수록 먼저)
        }

        readonly System.Random rng;
        readonly Move[][] moves = new Move[MaxPly + 1][];
        readonly List<QuoridorBoard.PawnMove> pawnBuffer = new List<QuoridorBoard.PawnMove>(8);

        public QuoridorSearchBot(int seed = 0)
        {
            rng = seed == 0 ? new System.Random() : new System.Random(seed);
            for (int i = 0; i < moves.Length; i++) moves[i] = new Move[MaxMoves];
        }

        // 둘 수(실제 행동 번호)를 고른다. 둘 수가 없으면 -1. 보드는 호출 전 상태로 되돌려 놓는다.
        public int ChooseAction(QuoridorBoard board, int player)
        {
            nodes = 0;
            int d = depth < 1 ? 1 : (depth > MaxPly ? MaxPly : depth);

            int n = Generate(board, player, 0);
            if (n == 0) return -1;

            // 점수가 같은 수 중 어느 것을 고를지 매번 달라지도록 순서를 섞는다
            Move[] list = moves[0];
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                Move t = list[i]; list[i] = list[j]; list[j] = t;
            }

            int best = -1;
            int alpha = -WinScore * 2;
            for (int i = 0; i < n; i++)
            {
                Move m = list[i];
                int px = board.pawnX[player], py = board.pawnY[player];
                Make(board, player, m);
                int score = -Search(board, 1 - player, d - 1, -WinScore * 2, -alpha, 1);
                Unmake(board, player, m, px, py);

                if (score > alpha || best < 0)
                {
                    alpha = score;
                    best = m.action;
                }
            }
            return best;
        }

        // ---- 복기(AI 코치)용: 수를 고르지 않고 점수만 알려 준다. 수를 고르는 동작에는 영향이 없다 ----

        public const int ScorePerStep = StepValue; // 점수 100 = 최단 거리 한 칸

        // 탐색 범위 안에서 승리 / 패배가 확정된 점수인가
        public static bool IsWinScore(int score) { return score >= WinScore - MaxPly - 1; }
        public static bool IsLossScore(int score) { return score <= -(WinScore - MaxPly - 1); }

        // 이 국면에서 봇이 따져 보는 수(말 이동 전부 + 효과가 큰 벽)를 buffer 에 채우고 개수를 반환한다
        public int ListCandidates(QuoridorBoard board, int player, int[] buffer)
        {
            int n = Generate(board, player, 0);
            if (n > buffer.Length) n = buffer.Length;
            for (int i = 0; i < n; i++) buffer[i] = moves[0][i].action;
            return n;
        }

        // 봇에 설정된 depth 로 읽는 ScoreAction (AI 코치가 쓴다)
        public int ScoreAction(QuoridorBoard board, int player, int action)
        {
            return ScoreAction(board, player, action, depth);
        }

        // player 가 action 을 뒀을 때의 점수를 player 입장에서 돌려준다 (action 포함 totalDepth 수 앞까지 읽음).
        // action 은 합법 수여야 한다. 보드는 호출 전 상태로 되돌려 놓는다.
        public int ScoreAction(QuoridorBoard board, int player, int action, int totalDepth)
        {
            Move m = new Move { action = action };
            if (QuoridorBoard.IsPawnAction(action))
            {
                int tx, ty;
                if (!board.TryGetPawnTarget(player, action, out tx, out ty)) return -WinScore * 2;
                m.x = tx; m.y = ty;
            }
            else
            {
                bool horizontal; int wx, wy;
                QuoridorBoard.DecodeWall(action, out horizontal, out wx, out wy);
                m.x = wx; m.y = wy; m.horizontal = horizontal;
            }

            int d = totalDepth < 1 ? 1 : (totalDepth > MaxPly ? MaxPly : totalDepth);
            int px = board.pawnX[player], py = board.pawnY[player];
            Make(board, player, m);
            int score = -Search(board, 1 - player, d - 1, -WinScore * 2, WinScore * 2, 1);
            Unmake(board, player, m, px, py);
            return score;
        }

        int Search(QuoridorBoard board, int player, int depthLeft, int alpha, int beta, int ply)
        {
            nodes++;

            int winner = board.Winner();
            if (winner >= 0) return winner == player ? WinScore - ply : -(WinScore - ply); // 빨리 이기는 쪽을 선호

            if (depthLeft <= 0) return Evaluate(board, player);

            int n = Generate(board, player, ply);
            if (n == 0) return Evaluate(board, player);

            Move[] list = moves[ply];
            int best = -WinScore * 2;
            for (int i = 0; i < n; i++)
            {
                Move m = list[i];
                int px = board.pawnX[player], py = board.pawnY[player];
                Make(board, player, m);
                int score = -Search(board, 1 - player, depthLeft - 1, -beta, -alpha, ply + 1);
                Unmake(board, player, m, px, py);

                if (score > best) best = score;
                if (score > alpha) alpha = score;
                if (alpha >= beta) break;
            }
            return best;
        }

        // 둘 차례인 쪽(player)에서 본 국면 평가
        int Evaluate(QuoridorBoard board, int player)
        {
            int opp = 1 - player;
            int myDist = board.ShortestPath(player);
            int oppDist = board.ShortestPath(opp);
            return (oppDist - myDist) * StepValue
                 + (board.wallsLeft[player] - board.wallsLeft[opp]) * wallValue
                 + StepValue / 2; // 먼저 두는 쪽이 반 칸쯤 유리하다
        }

        static void Make(QuoridorBoard board, int player, Move m)
        {
            if (QuoridorBoard.IsPawnAction(m.action))
            {
                board.pawnX[player] = m.x;
                board.pawnY[player] = m.y;
            }
            else
            {
                board.PlaceWallRaw(player, m.horizontal, m.x, m.y);
            }
        }

        static void Unmake(QuoridorBoard board, int player, Move m, int prevX, int prevY)
        {
            if (QuoridorBoard.IsPawnAction(m.action))
            {
                board.pawnX[player] = prevX;
                board.pawnY[player] = prevY;
            }
            else
            {
                board.RemoveWallRaw(player, m.horizontal, m.x, m.y);
            }
        }

        // 살펴볼 수 목록을 moves[ply] 에 채우고 개수를 반환한다 (order 가 큰 순서로 정렬)
        int Generate(QuoridorBoard board, int player, int ply)
        {
            Move[] list = moves[ply];
            int count = 0;
            int opp = 1 - player;
            int goal = QuoridorBoard.GoalRow(player);
            int myDist = board.ShortestPath(player);
            int oppDist = board.ShortestPath(opp);

            board.GetPawnMoves(player, pawnBuffer);
            foreach (var pm in pawnBuffer)
            {
                int dist = board.ShortestPathFrom(pm.x, pm.y, goal);
                list[count++] = new Move
                {
                    action = pm.action, x = pm.x, y = pm.y,
                    order = dist == 0 ? WinScore : (myDist - dist) * StepValue + StepValue / 2
                };
            }
            int pawnCount = count;

            if (board.wallsLeft[player] > 0)
            {
                for (int ori = 0; ori < 2; ori++)
                {
                    bool horizontal = ori == 0;
                    for (int wy = 0; wy < QuoridorBoard.WallGrid; wy++)
                    {
                        for (int wx = 0; wx < QuoridorBoard.WallGrid; wx++)
                        {
                            if (!board.IsWallSpotFree(horizontal, wx, wy)) continue;

                            board.PlaceWallRaw(player, horizontal, wx, wy);
                            int newOpp = board.ShortestPath(opp);
                            int newMine = newOpp > oppDist && newOpp < QuoridorBoard.NoPath
                                ? board.ShortestPath(player) : QuoridorBoard.NoPath;
                            board.RemoveWallRaw(player, horizontal, wx, wy);

                            // 상대 거리를 늘리지 못하는 벽, 길을 완전히 막는 벽은 살펴보지 않는다
                            if (newMine >= QuoridorBoard.NoPath) continue;

                            list[count++] = new Move
                            {
                                action = QuoridorBoard.EncodeWall(horizontal, wx, wy), x = wx, y = wy,
                                horizontal = horizontal,
                                order = ((newOpp - oppDist) - (newMine - myDist)) * StepValue
                            };
                        }
                    }
                }

                // 벽은 효과가 큰 것부터 maxWallCandidates 개만 남긴다
                SortDescending(list, pawnCount, count);
                if (count - pawnCount > maxWallCandidates) count = pawnCount + maxWallCandidates;
            }

            SortDescending(list, 0, count);
            return count;
        }

        static void SortDescending(Move[] list, int from, int to)
        {
            for (int i = from + 1; i < to; i++)
            {
                Move m = list[i];
                int j = i - 1;
                while (j >= from && list[j].order < m.order)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = m;
            }
        }
    }
}
